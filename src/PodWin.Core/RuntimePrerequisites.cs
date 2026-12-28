using System.ComponentModel;
using System.Text.RegularExpressions;

namespace PodWin.Core;

public enum RuntimeComponent { Unknown, VirtualMachinePlatform, WslPackage, SdkNeedsUpdate }
public enum PrerequisiteFailure
{
    Configuration, WslcMissing, WslMissing, WslVersionUnknown, WslTooOld,
    PlatformMissing, WslPackageMissing, SdkNeedsUpdate, UnknownComponent,
    HostProbe, WslProbe, SdkProbe, UnsupportedArchitecture
}

public sealed record RuntimePrerequisiteIssue(PrerequisiteFailure Failure, string? Detail = null, int? HResult = null);
public sealed record RuntimePrerequisiteReport(IReadOnlyList<RuntimePrerequisiteIssue> Issues)
{
    public bool IsReady => Issues.Count == 0;

    public void EnsureReady()
    {
        if (!IsReady)
            throw new RuntimePrerequisiteException(this);
    }
}

public sealed class RuntimePrerequisiteException : IOException
{
    public RuntimePrerequisiteException(RuntimePrerequisiteReport report)
        : base("Runtime prerequisites are unavailable. Review setup guidance and retry.")
    {
        Report = report;
        if (report.Issues.FirstOrDefault(issue => issue.HResult.HasValue)?.HResult is { } code)
            HResult = code;
    }

    public RuntimePrerequisiteReport Report { get; }
}

public sealed record SdkPrerequisiteSnapshot(string RuntimeVersion, IReadOnlyList<RuntimeComponent> MissingComponents);

public interface ISdkPrerequisiteProbe
{
    Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken);
}

public interface IRuntimePrerequisites
{
    Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken);

    /// <summary>The check for a read that a change relies on. It asks WSL for its version each time, like the change itself.</summary>
    Task<RuntimePrerequisiteReport> CheckBeforeChangeAsync(RuntimeOperation operation, CancellationToken cancellationToken) =>
        CheckAsync(operation, cancellationToken);
}

/// <summary>Read-only checks: no session selection, creation, connection, installation, or elevation.</summary>
public sealed partial class RuntimePrerequisites(
    Func<RuntimeCapabilityContext> readContext, ICommandRunner wsl, ISdkPrerequisiteProbe sdk,
    Func<RuntimeArchitecture>? readArchitecture, Func<WslProgramStamp?>? readWslProgram = null) : IRuntimePrerequisites
{
    // The WSL program that last gave a supported version. Reads trust it until that file changes.
    private WslProgramStamp? supportedWsl;

    public RuntimePrerequisites(
        Func<RuntimeCapabilityContext> readContext, ICommandRunner wsl, ISdkPrerequisiteProbe sdk)
        : this(readContext, wsl, sdk, null)
    {
    }

    public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken) =>
        CheckAsync(operation, IsRead(operation), cancellationToken);

    public Task<RuntimePrerequisiteReport> CheckBeforeChangeAsync(RuntimeOperation operation, CancellationToken cancellationToken) =>
        CheckAsync(operation, trustsKnownVersion: false, cancellationToken);

    private async Task<RuntimePrerequisiteReport> CheckAsync(
        RuntimeOperation operation, bool trustsKnownVersion, CancellationToken cancellationToken)
    {
        var stage = PrerequisiteFailure.HostProbe;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (readArchitecture?.Invoke() is RuntimeArchitecture.Unknown)
                return Blocked(PrerequisiteFailure.UnsupportedArchitecture);
            var context = readContext();
            if (context.Architecture is RuntimeArchitecture.Unknown)
                return Blocked(PrerequisiteFailure.UnsupportedArchitecture);
            var requested = RuntimeCapabilities.EvaluateBeforeRuntimeRead(context, operation);
            if (requested.Route != RuntimeRoute.SdkOwner)
            {
                // CLI-route operations are qualified by the CLI cell alone; SDK owner cells, the SDK package and SDK
                // activation are not consulted.
                if (!requested.IsAvailable)
                    return Blocked(PrerequisiteFailure.Configuration, string.Join(" ", requested.UnavailableReasons));
                stage = PrerequisiteFailure.WslProbe;
                return await CheckWslVersionAsync(trustsKnownVersion, cancellationToken).ConfigureAwait(false) ?? new(Array.AsReadOnly(Array.Empty<RuntimePrerequisiteIssue>()));
            }

            // SDK owner operations: qualify discovery and the SDK host before attempting native SDK activation.
            var discovery = RuntimeCapabilities.EvaluateDiscovery(context);
            if (!discovery.IsAvailable)
                return Blocked(PrerequisiteFailure.Configuration, string.Join(" ", discovery.UnavailableReasons));
            if (!RuntimeCapabilities.IsReviewedSdkVersion(context.SdkPackageVersion))
                return Blocked(PrerequisiteFailure.Configuration, $"The SDK package is not reviewed; PodWin requires SDK {WslcSdk.PackageVersion}.");
            if (!requested.IsAvailable)
                return Blocked(PrerequisiteFailure.Configuration, string.Join(" ", requested.UnavailableReasons));

            stage = PrerequisiteFailure.WslProbe;
            if (await CheckWslVersionAsync(trustsKnownVersion: false, cancellationToken).ConfigureAwait(false) is { } wslIssue)
                return wslIssue;

            stage = PrerequisiteFailure.SdkProbe;
            var snapshot = await sdk.ReadAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            List<RuntimePrerequisiteIssue> issues = [];
            foreach (var component in snapshot.MissingComponents.Distinct())
                issues.Add(new(component switch
                {
                    RuntimeComponent.VirtualMachinePlatform => PrerequisiteFailure.PlatformMissing,
                    RuntimeComponent.WslPackage => PrerequisiteFailure.WslPackageMissing,
                    RuntimeComponent.SdkNeedsUpdate => PrerequisiteFailure.SdkNeedsUpdate,
                    _ => PrerequisiteFailure.UnknownComponent
                }));
            if (issues.Count != 0)
                return new(issues.AsReadOnly());
            context = context with { InstalledRuntimeVersion = snapshot.RuntimeVersion };
            if (!RuntimeCapabilities.IsReviewedInstalledRuntimeVersion(snapshot.RuntimeVersion))
                issues.Add(new(PrerequisiteFailure.Configuration, UnreviewedRuntimeDetail(context)));
            var capability = RuntimeCapabilities.Evaluate(context, operation);
            if (!capability.IsAvailable)
                issues.Add(new(PrerequisiteFailure.Configuration, string.Join(" ", capability.UnavailableReasons)));
            return new(issues.AsReadOnly());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            var missing = error is FileNotFoundException or DirectoryNotFoundException or Win32Exception { NativeErrorCode: 2 or 3 };
            return Blocked(missing && stage == PrerequisiteFailure.HostProbe ? PrerequisiteFailure.WslcMissing :
                missing && stage == PrerequisiteFailure.WslProbe ? PrerequisiteFailure.WslMissing : stage,
                hresult: error.HResult);
        }
    }

    private static string UnreviewedRuntimeDetail(RuntimeCapabilityContext context) =>
        RuntimeCapabilities.IsWslc305OnlySdkWindowsBuild(context.WindowsBuild)
            ? "Installed WSLc runtime is missing, malformed, or older than 3.0.3; this OS build requires installed WSLc runtime 3.0.5 or later."
            : "Installed WSLc runtime is missing, malformed, or older than the minimum supported 3.0.3.";

    // Everything else, such as a discovery or a change, asks WSL each time.
    private static bool IsRead(RuntimeOperation operation) => operation is RuntimeOperation.Inventory or RuntimeOperation.Inspect
        or RuntimeOperation.Logs or RuntimeOperation.NetworkInventory or RuntimeOperation.NetworkInspect;

    private async Task<RuntimePrerequisiteReport?> CheckWslVersionAsync(bool trustsKnownVersion, CancellationToken cancellationToken)
    {
        var program = readWslProgram?.Invoke();
        if (trustsKnownVersion && program is not null && program == supportedWsl)
            return null;
        supportedWsl = null;
        var versionResult = await wsl.RunAsync(["--version"], cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (versionResult.ExitCode != 0)
            return Blocked(PrerequisiteFailure.WslProbe, $"WSL version query exited with code {versionResult.ExitCode}.");
        var wslVersion = ParseWslVersion(versionResult.StandardOutput);
        if (wslVersion is null)
            return Blocked(PrerequisiteFailure.WslVersionUnknown);
        if (wslVersion < new Version(2, 9, 3))
            return Blocked(PrerequisiteFailure.WslTooOld);
        // An update during the question leaves open which program answered, so remember nothing then.
        if (program is not null && program == readWslProgram?.Invoke())
            supportedWsl = program;
        return null;
    }

    public static Version? ParseWslVersion(string output)
    {
        // WSL localizes labels; only the first nonempty version line is the WSL package version.
        // Never mistake a subsequent kernel/Windows version for the package version.
        var firstLine = output.TrimStart('\uFEFF', '\r', '\n').Split(['\r', '\n'], 2)[0];
        var match = WslVersionLine().Match(firstLine);
        return match.Success && Version.TryParse(match.Groups[1].Value, out var version) ? version : null;
    }

    private static RuntimePrerequisiteReport Blocked(PrerequisiteFailure failure, string? detail = null, int? hresult = null) =>
        new(Array.AsReadOnly(new[] { new RuntimePrerequisiteIssue(failure, detail, hresult) }));

    [GeneratedRegex(@"^[^:\r\n]+:\s*([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex WslVersionLine();
}
