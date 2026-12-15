using PodWin.Core;

namespace PodWin.Presentation;

public sealed record NativeRuntimeObservation(
    string Version, DateTimeOffset ObservedAt, RuntimeChannel Channel, long Generation, string ClientVersion);

public enum NativeRuntimeObservationStatus { Observed, NotAttempted, Incomplete, Failed, TimedOut, ReadInProgress }

/// <summary>Every outcome carries the generation it started under, so a late one can be discarded safely.</summary>
public sealed record NativeRuntimeObservationOutcome(
    NativeRuntimeObservationStatus Status, long Generation, NativeRuntimeObservation? Observation = null);

public sealed record NativeRuntimeHostFacts(int? WindowsBuild, RuntimeArchitecture Architecture, string? SdkPackageVersion);

/// <summary>
/// Retains the observed native runtime version for one observation generation. It is separate from session
/// discovery state and never reads the runtime. UI-thread only.
/// </summary>
public sealed class NativeRuntimeObservationState
{
    /// <summary>Raised synchronously on the caller's UI thread after a reset or accepted outcome.</summary>
    public event EventHandler? Changed;

    public long Generation { get; private set; }
    public NativeRuntimeObservation? Current { get; private set; }
    public NativeRuntimeObservationStatus Status { get; private set; } = NativeRuntimeObservationStatus.NotAttempted;

    /// <summary>Advances only this state's own generation and clears its observation.</summary>
    public void AdvanceNativeObservationGeneration()
    {
        Generation++;
        Invalidate();
    }

    public void Invalidate()
    {
        Current = null;
        Status = NativeRuntimeObservationStatus.NotAttempted;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Any late outcome, success or failure, from an older generation is ignored.</summary>
    public void Accept(NativeRuntimeObservationOutcome outcome)
    {
        if (outcome.Generation != Generation)
            return;
        Status = outcome.Status;
        Current = outcome.Status == NativeRuntimeObservationStatus.Observed ? outcome.Observation : null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string? VersionFor(RuntimeEnvironment? environment, RuntimeChannel channel) =>
        Current is { } current && environment is not null && current.Generation == Generation &&
        current.ClientVersion == environment.ClientVersion && current.Channel == channel
            ? current.Version
            : null;
}

/// <summary>
/// Reads the native runtime version only from <see cref="ObserveAsync"/>. At most one native read is outstanding; a
/// timed-out or canceled read is abandoned, not canceled, and its late result is discarded. Only cancellation throws.
/// </summary>
public sealed class NativeRuntimeObserver(
    ISdkPrerequisiteProbe probe, PodWinChannelCapabilities channelCapabilities,
    NativeRuntimeHostFacts hostFacts, TimeProvider time, TimeSpan timeout)
{
    private readonly RuntimeChannel channel = channelCapabilities.Channel;
    private readonly object gate = new();
    private Task<SdkPrerequisiteSnapshot>? outstanding;

    public async Task<NativeRuntimeObservationOutcome> ObserveAsync(
        RuntimeEnvironment? environment, long generation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        NativeRuntimeObservationOutcome Outcome(NativeRuntimeObservationStatus status) => new(status, generation);
        if (environment is null || !channelCapabilities.SupportsAgentSandboxes)
            return Outcome(NativeRuntimeObservationStatus.NotAttempted);
        var context = new RuntimeCapabilityContext(environment.ClientVersion, null, hostFacts.SdkPackageVersion,
            hostFacts.WindowsBuild, hostFacts.Architecture, channel);
        if (!RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(context, RuntimeOperation.CreateStartEnvironment).IsAvailable)
            return Outcome(NativeRuntimeObservationStatus.NotAttempted);

        Task<SdkPrerequisiteSnapshot> read;
        lock (gate)
        {
            if (outstanding is { IsCompleted: false })
                return Outcome(NativeRuntimeObservationStatus.ReadInProgress);
            try
            {
                outstanding = read = probe.ReadAsync(cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                outstanding = null;
                return Outcome(NativeRuntimeObservationStatus.Failed);
            }
        }

        _ = read.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        try
        {
            var snapshot = await read.WaitAsync(timeout, time, cancellationToken).ConfigureAwait(true);
            return snapshot.MissingComponents.Count == 0 && RuntimeCapabilities.IsVersionObserved(snapshot.RuntimeVersion)
                ? new(NativeRuntimeObservationStatus.Observed, generation, new NativeRuntimeObservation(
                    snapshot.RuntimeVersion, time.GetUtcNow(), channel, generation, environment.ClientVersion))
                : Outcome(NativeRuntimeObservationStatus.Incomplete);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            return Outcome(NativeRuntimeObservationStatus.TimedOut);
        }
        catch (Exception)
        {
            // Probe exceptions may carry native text; only the privacy-safe status is surfaced.
            return Outcome(NativeRuntimeObservationStatus.Failed);
        }
    }
}
