using System.Text.RegularExpressions;

namespace PodWin.Core;

/// <summary>
/// The command line route of a Run. WSLc 3.1.0 can give a container a restart policy only when it is created, and only its
/// command line can ask for one, so this session creates the container with <c>wslc container create</c>. The SDK session
/// then opens the container by its ID, so that starting and watching it work as they do on the SDK route.
/// </summary>
/// <remarks>
/// No value is ever on the command line: the environment values go to a private file that WSLc reads, and the file is gone
/// when the command returns, whatever the outcome. A failure to read the file could echo a line of it, so the text that
/// WSLc prints leaves this class only through <see cref="WslcErrorText"/>, which knows the values and takes them out.
/// </remarks>
public sealed partial class CliOrdinaryRunNativeSession(
    IOrdinaryRunNativeSession sdk,
    Func<string, IOrdinaryRunNativeContainer> open,
    ICommandRunner runner,
    IRunEnvironmentFileStore files,
    RuntimeSession target,
    Func<RuntimeCapabilityContext> readContext) : IOrdinaryRunNativeSession
{
    private const int unspecifiedFailure = unchecked((int)0x80004005);
    private const int containersBlockedByPolicy = unchecked((int)0x8004060C);
    private RuntimeCapabilityContext? context;

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerId();

    [GeneratedRegex(@"Error code:\s*([A-Z][A-Z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCode();

    public bool IsCapabilityAvailable()
    {
        if (!sdk.IsCapabilityAvailable())
            return false;
        try
        {
            context = readContext();
            return OrdinaryRunRouter.IsCliRouteAvailable(context);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    public IReadOnlyList<OrdinaryNativeImage> ListImages() => sdk.ListImages();

    public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Route != OrdinaryRunRoute.Cli || spec.Restart == OrdinaryRestartPolicy.No)
            throw new InvalidOperationException("This session carries only a Run that needs the command line.");

        IRunEnvironmentFile? file = null;
        try
        {
            file = CreateEnvironmentFile(spec);
            var preview = ContainerRunCommandBuilder.BuildPreview(
                ToConfiguration(spec, file), target,
                context ?? throw new InvalidOperationException("The capability check comes first."),
                ContainerCreationMode.Create);
            // The arguments hold the file's path and no value, and they were checked by the same builder as the preview.
            if (preview.CliArguments is not { } arguments)
                throw new OrdinaryRunNativeException(OrdinaryContainerRunFailure.Unclassified, unspecifiedFailure);

            var result = runner.RunAsync(arguments, CancellationToken.None).GetAwaiter().GetResult();
            if (result.ExitCode != 0)
                throw new OrdinaryRunNativeException(
                    OrdinaryContainerRunFailure.Unclassified, FailureCode(result.StandardError),
                    new WslcCommandException(result.ExitCode, WslcErrorText.For(spec).Clean(result.StandardError) ?? ""));

            // A command that succeeded without an ID may still have created a container, so this is not a failed create.
            var id = ReadContainerId(result.StandardOutput)
                ?? throw new InvalidDataException("WSLc did not report the ID of the new container.");
            return new CreatedContainer(id, open);
        }
        finally
        {
            file?.Dispose();
        }
    }

    private IRunEnvironmentFile? CreateEnvironmentFile(OrdinaryNativeCreateSpec spec)
    {
        if (spec.Environment.IsDefaultOrEmpty)
            return null;
        try
        {
            return files.Create(spec.Environment);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or
                System.ComponentModel.Win32Exception or ArgumentException)
        {
            throw new OrdinaryRunNativeException(OrdinaryContainerRunFailure.PrivateFileUnavailable, unspecifiedFailure);
        }
    }

    private static ContainerRunConfiguration ToConfiguration(OrdinaryNativeCreateSpec spec, IRunEnvironmentFile? file) =>
        new()
        {
            Image = spec.ImageName,
            Name = spec.Name,
            Command = [.. spec.Command],
            Ports = [.. spec.Ports.Select(port => new ContainerPortMapping
            {
                HostAddress = port.HostAddress,
                HostPort = port.HostPort,
                ContainerPort = port.ContainerPort,
                Protocol = ContainerPortProtocol.Tcp
            })],
            EnvironmentFiles = file is null ? [] : [file.Path],
            Mounts = [.. spec.Mounts.Select(mount => new ContainerMount
            {
                Kind = mount.Kind == OrdinaryRunMountKind.WindowsFolder ? ContainerMountKind.Bind : ContainerMountKind.NamedVolume,
                Source = mount.Source,
                Target = mount.ContainerPath,
                ReadOnly = mount.ReadOnly
            })],
            WorkingDirectory = spec.WorkingDirectory.Length == 0 ? null : spec.WorkingDirectory,
            // The image is already on the PC, and the Run has checked it. The command line would otherwise pull a missing one.
            PullPolicy = ContainerPullPolicy.Never,
            RestartPolicy = OrdinaryRestartPolicyNames.ToName(spec.Restart)
        };

    private static string? ReadContainerId(string output)
    {
        var last = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return last is not null && ContainerId().IsMatch(last) ? last : null;
    }

    // The code comes only from a name that PodWin knows.
    private static int FailureCode(string standardError) =>
        ErrorCode().Match(standardError) is { Success: true } match && match.Groups[1].Value == "WSLC_E_CONTAINER_DISABLED"
            ? containersBlockedByPolicy
            : unspecifiedFailure;

    // Starting and watching go through the SDK. A container that was created and then can't be opened is a container that
    // exists, so that failure comes from Start and the Run says that the container was created.
    private sealed class CreatedContainer(string id, Func<string, IOrdinaryRunNativeContainer> open) : IOrdinaryRunNativeContainer
    {
        private IOrdinaryRunNativeContainer? opened;

        public string Id => id;

        public void Start()
        {
            opened ??= open(id);
            opened.Start();
        }

        public OrdinaryNativeObservation Observe() =>
            (opened ?? throw new InvalidOperationException("The container was not started.")).Observe();

        public void Dispose() => opened?.Dispose();
    }
}
