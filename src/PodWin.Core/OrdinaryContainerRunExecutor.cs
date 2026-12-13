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
    Unclassified
}

public sealed record OrdinaryContainerRunResult(
    OrdinaryContainerRunOutcome Outcome,
    OrdinaryContainerRunFailure Failure,
    string? ContainerId,
    int? ExitCode,
    int? NativeHResult);

public enum OrdinaryRunQualification
{
    NotQualified,
    Qualified
}

public static class OrdinaryRunRelease
{
    public static OrdinaryRunQualification Production => OrdinaryRunQualification.NotQualified;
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

public sealed record OrdinaryNativeCreateSpec(
    string ImageName,
    string Name,
    ImmutableArray<string> Command,
    OrdinaryRunPort? Port);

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
    public OrdinaryRunNativeException(OrdinaryContainerRunFailure failure, int hresult)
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
        CancellationToken cancellationToken)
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
                OrdinaryContainerRunOutcome.ImageChanged,
                OrdinaryContainerRunFailure.ImageChanged,
                nativeHResult: exception.HResult);
        }

        if (cancellationToken.IsCancellationRequested)
            return Result(OrdinaryContainerRunOutcome.NotStarted);

        var spec = new OrdinaryNativeCreateSpec(
            plan.ImageReference, plan.Name, plan.Command, plan.Port);
        IOrdinaryRunNativeContainer container;
        try
        {
            container = native.Create(spec);
        }
        catch (OrdinaryRunNativeException exception)
        {
            return exception.Failure == OrdinaryContainerRunFailure.SessionLost
                ? Result(
                    OrdinaryContainerRunOutcome.Unknown,
                    OrdinaryContainerRunFailure.SessionLost,
                    nativeHResult: exception.HResult)
                : Result(
                    OrdinaryContainerRunOutcome.CreateFailed,
                    exception.Failure,
                    nativeHResult: exception.HResult);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Result(
                OrdinaryContainerRunOutcome.Unknown,
                OrdinaryContainerRunFailure.Unclassified,
                nativeHResult: exception.HResult);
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
                    nativeHResult: exception.HResult);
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
                        nativeHResult: exception.HResult)
                    : Result(
                        OrdinaryContainerRunOutcome.CreatedStartFailed,
                        exception.Failure,
                        containerId,
                        nativeHResult: exception.HResult);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return Result(
                    OrdinaryContainerRunOutcome.Unknown,
                    OrdinaryContainerRunFailure.Unclassified,
                    containerId,
                    nativeHResult: exception.HResult);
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
                        nativeHResult: exception.HResult);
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

    private static OrdinaryContainerRunResult Result(
        OrdinaryContainerRunOutcome outcome,
        OrdinaryContainerRunFailure failure = OrdinaryContainerRunFailure.None,
        string? containerId = null,
        int? exitCode = null,
        int? nativeHResult = null) =>
        new(outcome, failure, containerId, exitCode, nativeHResult);
}
