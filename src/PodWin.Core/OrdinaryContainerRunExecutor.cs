using System.Collections.Immutable;

namespace PodWin.Core;

public enum OrdinaryContainerRunOutcome
{
    NotStarted,
    Refused,
    NotQualified,
    ImageChanged,
    CreateFailed,
    CreatedStartFailed,
    Running,
    ExitedQuickly,
    Unknown
}

public enum OrdinaryContainerRunFailure
{
    None,
    SessionUnavailable,
    OwnerBusy,
    StalePlan,
    CapabilityUnavailable,
    ImageMissing,
    ImageChanged,
    NameConflict,
    PortConflict,
    SessionLost,
    Unclassified,
    /// <summary>A Windows folder that the review showed was not safe to share right before the run, so nothing was created.</summary>
    MountRefused,
    /// <summary>The private file for the environment values could not be made, so nothing was created.</summary>
    PrivateFileUnavailable,
    /// <summary>A host port that the review showed is now in use, or Windows doesn't let PodWin use it, so nothing was created.</summary>
    PortRefused,
    /// <summary>The reviewed settings could not be turned into a request, so WSLc was never asked to create anything.</summary>
    SettingsRefused
}

/// <summary>What the Run was doing when it failed.</summary>
public enum OrdinaryContainerRunStep { ListImages, Create, ReadId, Start, Observe }

public sealed record OrdinaryContainerRunResult(
    OrdinaryContainerRunOutcome Outcome,
    OrdinaryContainerRunFailure Failure,
    string? ContainerId,
    int? ExitCode,
    int? NativeHResult)
{
    /// <summary>What WSLc said about the failure, without private parts (<see cref="WslcErrorText"/>), or nothing.</summary>
    public string? WslcMessage { get; init; }

    /// <summary>The step that failed with an error, or nothing when no step did.</summary>
    public OrdinaryContainerRunStep? FailedStep { get; init; }
}

public enum OrdinaryRunQualification
{
    NotQualified,
    Qualified
}

public static class OrdinaryRunRelease
{
    public static OrdinaryRunQualification Production => OrdinaryRunQualification.Qualified;
}

public interface IOrdinaryRunNativeSession
{
    bool IsCapabilityAvailable();
    IReadOnlyList<OrdinaryNativeImage> ListImages();
    IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec);
}

public interface IOrdinaryRunNativeContainer : IDisposable
{
    string Id { get; }
    void Start();
    OrdinaryNativeObservation Observe();
}

public sealed record OrdinaryNativeImage(string Name, string Sha256Hex);

/// <summary>
/// The reviewed create request, in the terms of a route. <see cref="Port"/> is the first of <see cref="Ports"/>.
/// Equality compares every list element by element, because the plan and the spec hold different arrays.
/// </summary>
public sealed record OrdinaryNativeCreateSpec(
    string ImageName,
    string Name,
    ImmutableArray<string> Command,
    ImmutableArray<OrdinaryRunPort> Ports)
{
    public OrdinaryNativeCreateSpec(string imageName, string name, ImmutableArray<string> command, OrdinaryRunPort? port)
        : this(imageName, name, command, port is null ? ImmutableArray<OrdinaryRunPort>.Empty : [port])
    {
    }

    public OrdinaryRunPort? Port => Ports.IsDefaultOrEmpty ? null : Ports[0];
    public OrdinaryRunRoute Route { get; init; }
    public string WorkingDirectory { get; init; } = "";
    public ImmutableArray<OrdinaryRunEnvironmentValue> Environment { get; init; } = [];
    public ImmutableArray<OrdinaryRunMount> Mounts { get; init; } = [];
    public OrdinaryRestartPolicy Restart { get; init; }

    public bool Equals(OrdinaryNativeCreateSpec? other) =>
        other is not null &&
        string.Equals(ImageName, other.ImageName, StringComparison.Ordinal) &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        Command.AsSpan().SequenceEqual(other.Command.AsSpan()) &&
        Ports.AsSpan().SequenceEqual(other.Ports.AsSpan()) &&
        Route == other.Route &&
        string.Equals(WorkingDirectory, other.WorkingDirectory, StringComparison.Ordinal) &&
        Environment.AsSpan().SequenceEqual(other.Environment.AsSpan()) &&
        Mounts.AsSpan().SequenceEqual(other.Mounts.AsSpan()) &&
        Restart == other.Restart;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ImageName, StringComparer.Ordinal);
        hash.Add(Name, StringComparer.Ordinal);
        foreach (var argument in Command)
            hash.Add(argument, StringComparer.Ordinal);
        foreach (var port in Ports)
            hash.Add(port);
        hash.Add(Route);
        hash.Add(WorkingDirectory, StringComparer.Ordinal);
        foreach (var variable in Environment)
            hash.Add(variable);
        foreach (var mount in Mounts)
            hash.Add(mount);
        hash.Add(Restart);
        return hash.ToHashCode();
    }
}

public enum OrdinaryNativeState
{
    Created,
    Running,
    Exited,
    Deleted,
    Unknown
}

public sealed record OrdinaryNativeObservation(OrdinaryNativeState State, int? ExitCode);

public sealed class OrdinaryRunNativeException : Exception
{
    /// <param name="cause">The error of WSLc. Its message can repeat private parts of the request, so use it only through <see cref="WslcErrorText"/>.</param>
    public OrdinaryRunNativeException(OrdinaryContainerRunFailure failure, int hresult, Exception? cause = null)
        : base(message: null, cause)
    {
        Failure = failure;
        HResult = hresult;
    }

    public OrdinaryContainerRunFailure Failure { get; }
}

public static class OrdinaryContainerRunExecutor
{
    public static readonly TimeSpan ObservationWindow = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan ObservationInterval = TimeSpan.FromMilliseconds(250);

    public static async Task<OrdinaryContainerRunResult> RunAsync(
        OrdinaryContainerRunPlan plan,
        OrdinaryRunQualification qualification,
        Func<IOrdinaryRunNativeSession> nativeFactory,
        TimeProvider timeProvider,
        CancellationToken cancellationToken,
        IRunFolderChecker? folders = null,
        IHostPortReader? ports = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(nativeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (qualification == OrdinaryRunQualification.NotQualified)
            return Result(OrdinaryContainerRunOutcome.NotQualified);
        if (cancellationToken.IsCancellationRequested)
            return Result(OrdinaryContainerRunOutcome.NotStarted);

        IOrdinaryRunNativeSession native = nativeFactory();
        if (!native.IsCapabilityAvailable())
            return Result(
                OrdinaryContainerRunOutcome.Refused,
                OrdinaryContainerRunFailure.CapabilityUnavailable);

        var errors = WslcErrorText.For(plan);
        string digest;
        try
        {
            digest = plan.ImageId["sha256:".Length..];
            var matchingNames = native.ListImages()
                .Where(image => string.Equals(image.Name, plan.ImageReference, StringComparison.Ordinal))
                .ToArray();
            if (matchingNames.Length == 0)
                return Result(
                    OrdinaryContainerRunOutcome.ImageChanged,
                    OrdinaryContainerRunFailure.ImageMissing);
            if (matchingNames.Length != 1 ||
                !string.Equals(matchingNames[0].Sha256Hex, digest, StringComparison.Ordinal))
                return Result(
                    OrdinaryContainerRunOutcome.ImageChanged,
                    OrdinaryContainerRunFailure.ImageChanged);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Result(
                OrdinaryContainerRunOutcome.Refused,
                OrdinaryContainerRunFailure.Unclassified,
                nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                failedStep: OrdinaryContainerRunStep.ListImages);
        }

        if (cancellationToken.IsCancellationRequested)
            return Result(OrdinaryContainerRunOutcome.NotStarted);

        // A folder can change after the review, so each one is looked at again right before the container is created.
        if (!FoldersAreStillSafe(plan, folders))
            return Result(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.MountRefused);

        // A port can be taken after the review too, by a program or by a reservation of Windows. Each one is asked about again
        // the same way, and a port that is now in use or reserved is not published.
        if (!PortsAreStillFree(plan, ports))
            return Result(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.PortRefused);

        var spec = new OrdinaryNativeCreateSpec(
            plan.ImageReference, plan.Name, plan.Command, plan.Ports)
        {
            Route = plan.Route,
            WorkingDirectory = plan.WorkingDirectory,
            Environment = plan.Environment,
            Mounts = plan.Mounts,
            Restart = plan.Restart
        };
        IOrdinaryRunNativeContainer container;
        try
        {
            container = native.Create(spec);
        }
        catch (OrdinaryRunNativeException exception)
        {
            return Result(
                exception.Failure switch
                {
                    OrdinaryContainerRunFailure.SettingsRefused => OrdinaryContainerRunOutcome.Refused,
                    OrdinaryContainerRunFailure.SessionLost => OrdinaryContainerRunOutcome.Unknown,
                    _ when OrdinaryRunFailureCodes.LeavesCreateUnknown(exception.HResult) => OrdinaryContainerRunOutcome.Unknown,
                    _ => OrdinaryContainerRunOutcome.CreateFailed
                },
                exception.Failure,
                nativeHResult: exception.HResult == OrdinaryRunFailureCodes.NoCode ? null : exception.HResult,
                wslcMessage: WslcMessageOf(exception, errors),
                failedStep: OrdinaryContainerRunStep.Create);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Result(
                OrdinaryContainerRunOutcome.Unknown,
                OrdinaryContainerRunFailure.Unclassified,
                nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                failedStep: OrdinaryContainerRunStep.Create);
        }

        using (container)
        {
            string containerId;
            try
            {
                containerId = container.Id;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return Result(
                    OrdinaryContainerRunOutcome.Unknown,
                    OrdinaryContainerRunFailure.Unclassified,
                    nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                    failedStep: OrdinaryContainerRunStep.ReadId);
            }

            try
            {
                container.Start();
            }
            catch (OrdinaryRunNativeException exception)
            {
                return exception.Failure == OrdinaryContainerRunFailure.SessionLost
                    ? Result(
                        OrdinaryContainerRunOutcome.Unknown,
                        OrdinaryContainerRunFailure.SessionLost,
                        containerId,
                        nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                        failedStep: OrdinaryContainerRunStep.Start)
                    : Result(
                        OrdinaryContainerRunOutcome.CreatedStartFailed,
                        exception.Failure,
                        containerId,
                        nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                        failedStep: OrdinaryContainerRunStep.Start);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return Result(
                    OrdinaryContainerRunOutcome.Unknown,
                    OrdinaryContainerRunFailure.Unclassified,
                    containerId,
                    nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                    failedStep: OrdinaryContainerRunStep.Start);
            }

            var started = timeProvider.GetTimestamp();
            while (true)
            {
                var remaining = ObservationWindow - timeProvider.GetElapsedTime(started);
                await Task.Delay(
                        remaining <= TimeSpan.Zero
                            ? TimeSpan.Zero
                            : remaining < ObservationInterval
                                ? remaining
                                : ObservationInterval,
                        timeProvider,
                        CancellationToken.None)
                    .ConfigureAwait(false);
                OrdinaryNativeObservation observation;
                try
                {
                    observation = container.Observe();
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    return Result(
                        OrdinaryContainerRunOutcome.Unknown,
                        OrdinaryContainerRunFailure.Unclassified,
                        containerId,
                        nativeHResult: exception.HResult, wslcMessage: WslcMessageOf(exception, errors),
                        failedStep: OrdinaryContainerRunStep.Observe);
                }

                if (observation.State == OrdinaryNativeState.Exited)
                    return Result(
                        OrdinaryContainerRunOutcome.ExitedQuickly,
                        containerId: containerId,
                        exitCode: observation.ExitCode);

                if (timeProvider.GetElapsedTime(started) >= ObservationWindow)
                    return observation.State == OrdinaryNativeState.Running
                        ? Result(OrdinaryContainerRunOutcome.Running, containerId: containerId)
                        : Result(
                            OrdinaryContainerRunOutcome.Unknown,
                            OrdinaryContainerRunFailure.Unclassified,
                            containerId);
            }
        }
    }

    // A folder can change after the review, so each one is asked about again, the same way as in the review. It must still be
    // fine, and Windows must still give the path that the review showed. A folder that is not there, went through a link, or now
    // is somewhere else is not shared.
    private static bool FoldersAreStillSafe(OrdinaryContainerRunPlan plan, IRunFolderChecker? folders)
    {
        var shared = plan.Mounts.Where(mount => mount.Kind == OrdinaryRunMountKind.WindowsFolder).ToArray();
        if (shared.Length == 0)
            return true;
        if (folders is null)
            return false;

        try
        {
            return shared.All(mount =>
                folders.Check(mount.Source) is { IsShareable: true, RealPath: { } real } &&
                string.Equals(real, mount.Source, StringComparison.Ordinal));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    // Only a port that is known to be in use or reserved stops the Run. A port that can't be checked now was not known to be
    // taken when it was reviewed either, and the create reports a conflict if there is one.
    private static bool PortsAreStillFree(OrdinaryContainerRunPlan plan, IHostPortReader? reader)
    {
        if (plan.Ports.IsEmpty || reader is null)
            return true;

        try
        {
            var snapshot = reader.Read();
            return plan.Ports.All(port => snapshot.StateOf(port.HostPort) is not (HostPortState.InUse or HostPortState.Reserved));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return true;
        }
    }

    /// <summary>The cleaned words of WSLc for an exception of a Run. An exception of PodWin itself has none.</summary>
    public static string? WslcMessageOf(Exception exception, WslcErrorText errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return exception is OrdinaryRunNativeException { InnerException: { } cause } ? errors.Clean(cause.Message) : null;
    }

    private static OrdinaryContainerRunResult Result(
        OrdinaryContainerRunOutcome outcome,
        OrdinaryContainerRunFailure failure = OrdinaryContainerRunFailure.None,
        string? containerId = null,
        int? exitCode = null,
        int? nativeHResult = null,
        string? wslcMessage = null,
        OrdinaryContainerRunStep? failedStep = null) =>
        new(outcome, failure, containerId, exitCode, nativeHResult) { WslcMessage = wslcMessage, FailedStep = failedStep };
}
