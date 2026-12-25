using PodWin.Core.Contracts;
using PodWin.Core.Archives;

namespace PodWin.Core;

public sealed record SessionCreationRequest(string Name, uint CpuCount, uint MemorySizeInMB);

public enum RetainedSessionProbeResult
{
    None,
    Reusable,
    EmptyPrivateRoot,
    Unusable,
    Unknown
}

public interface ISessionStorageLease : IDisposable
{
    string StoragePath { get; }
    RuntimeSession? ExpectedSession { get; }
    void MarkReady(RuntimeSession session);

    /// <summary>Records a new runtime session ID for the same ready retained storage and name.</summary>
    void Rebind(RuntimeSession session);
}

public interface ISessionStorage
{
    ISessionStorageLease CreateNew(SessionCreationRequest request);
    ISessionStorageLease OpenExisting(SessionCreationRequest request);
    SessionCreationRequest? ReadRetainedSessionRequest() => null;
    RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request) =>
        RetainedSessionProbeResult.Unknown;
}

public interface ISessionOwner : IDisposable
{
    /// <summary>Start a new owner or restart one only after an authoritative Terminated signal.</summary>
    void Start();

    /// <summary>Observe without connecting. Only the Terminated event establishes Stopped.</summary>
    SessionState ObserveState() => SessionState.Unknown;

    void Terminate();
    event Action? Terminated;
}

public interface ISessionOwnerFactory
{
    ISessionOwner Create(SessionCreationRequest request, string storagePath);

    /// <summary>
    /// Throws <see cref="SessionCapabilityUnavailableException"/> when this host cannot create an owned session.
    /// Called strictly before any storage is touched.
    /// </summary>
    void EnsureCreateCapability() { }

    /// <summary>
    /// Pure host-only answer (no runtime read) used to refuse an owned-session create before any dialog.
    /// The installed runtime version is still checked by <see cref="EnsureCreateCapability"/>.
    /// </summary>
    bool IsCreateQualifiedOnHost() => true;
}

/// <summary>
/// The host is not qualified to create an owned session. Raised before storage is touched, so nothing was
/// started or retained; it is deliberately not an <see cref="IOException"/> (those mean the outcome is unknown).
/// </summary>
public sealed class SessionCapabilityUnavailableException(IReadOnlyList<string> unavailableReasons)
    : InvalidOperationException(string.Join(" ", unavailableReasons))
{
    public IReadOnlyList<string> UnavailableReasons { get; } = unavailableReasons;
}

public interface IContainerRunOwner
{
    Task<OrdinaryContainerRunResult> RunContainerAsync(
        OrdinaryContainerRunPlan plan, CancellationToken cancellationToken);
}

public sealed class SessionOwnerException(string operation, Exception innerException, bool startingSession = false)
    : IOException($"SDK session operation '{operation}' failed; the outcome is unknown.", innerException)
{
    public string Operation { get; } = operation;
    public int NativeHResult { get; } = innerException.HResult;

    /// <summary>True only when the failed call was the one that starts the session.</summary>
    public bool StartingSession { get; } = startingSession;
}

/// <summary>
/// A storage failure with a caller-provided message that is safe to surface in the owned-session UI.
/// </summary>
public sealed class SessionStorageUnavailableException(
    string message, string? repairablePath = null) : IOException(message)
{
    public string? RepairablePath { get; } = repairablePath;
}

/// <summary>
/// A retained, validated owner already occupies the channel-specific session storage.
/// </summary>
public sealed class RetainedSessionStorageExistsException(string message) : IOException(message);

/// <summary>A retained storage root exists, but its contents cannot be validated for reuse.</summary>
public sealed class RetainedSessionStorageUnusableException(Exception innerException)
    : IOException("Retained session storage could not be reused.", innerException);

public sealed class SessionStorageOperationException(
    Exception innerException, string? message = null)
    : IOException(message ?? "The session storage operation failed.", innerException);

public sealed class SessionOperationBusyException()
    : InvalidOperationException("An owner operation is already in progress.");

/// <summary>
/// Another program's session holds the name that PodWin asked for. Raised before storage is locked and before anything
/// starts, so nothing was created and PodWin holds nothing. The cause is known and a person can fix it, so it is not an
/// unknown outcome.
/// </summary>
public sealed class SessionNameInUseException()
    : InvalidOperationException("A registered session already has the requested name.");

/// <summary>
/// Holds one SDK owner and consented exact-session helper leases. Disposal releases but never deletes storage.
/// </summary>
public sealed class OwnedSessionService(
    ISessionStorage storage, ISessionOwnerFactory factory, WslcClient discovery,
    bool requireReviewedClient = false) : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim disposalGate = new(1, 1);
    private readonly object helperLeaseLock = new();
    private readonly object stateLock = new();
    private ISessionStorageLease? lease;
    private ISessionOwner? owner;
    private SessionCreationRequest? ownerRequest;
    private readonly HashSet<OwnedSessionHelperLease> helperLeases = [];
    private readonly HashSet<OwnedSandboxOwnerLease> sandboxLeases = [];
    private SessionState observedState = SessionState.Unknown;
    private CancellationTokenSource? runningObservationEnded = new();
    private bool startSucceeded;
    private volatile bool shuttingDown;
    private bool disposed;
    private TaskCompletionSource? terminationWaiter;

    internal static readonly TimeSpan DefaultTerminationConfirmationTimeout = TimeSpan.FromSeconds(10);

    internal TimeSpan TerminationConfirmationTimeout { get; set; } = DefaultTerminationConfirmationTimeout;

    private bool MeetsClientBaseline(RuntimeEnvironment environment) => requireReviewedClient
        ? RuntimeCapabilities.IsReviewedSandboxClientVersion(environment.ClientVersion)
        : environment.MeetsBaseline;

    public event Action<SessionState>? StateChanged;

    public SessionLifecycle? Lifecycle { get; private set; }

    /// <summary>
    /// True while this service still holds the storage lease or the owner of a create or reopen that produced no session.
    /// PodWin lets go of both only when it closes, because nothing proves that WSLc has finished with the disk. While
    /// this is true, PodWin itself keeps the kept-session folder locked, so a read of that folder says nothing and a
    /// second create or reopen can't work.
    /// </summary>
    public bool HoldsUnfinishedAttempt =>
        !Volatile.Read(ref disposed) && Lifecycle is null &&
        (Volatile.Read(ref lease) is not null || Volatile.Read(ref owner) is not null);

    public async Task<SessionLifecycle> CreateAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request != confirmedRequest)
            throw new InvalidOperationException("Explicit consent for these exact creation settings is required.");
        ValidateRequest(request);
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new SessionOperationBusyException();
        try
        {
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            if (lease is not null || owner is not null)
                throw new InvalidOperationException("This owner cannot be recreated or retried.");
            var before = await discovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            // Strictly before storage.CreateNew. Only the sandbox scope (reviewed client required) maps an
            // unreviewed client to a qualification refusal; a name collision is not one and stays unchanged.
            if (requireReviewedClient && !MeetsClientBaseline(before))
            {
                const string reason = "The installed runtime client is not reviewed for sandboxes.";
                throw new SandboxCapabilityUnavailableException(reason)
                {
                    IsPreStorageRefusal = true,
                    UnavailableReasons = [reason]
                };
            }
            if (!MeetsClientBaseline(before))
                throw new InvalidOperationException("Unsupported runtime; the session was not created.");
            if (before.Sessions.Any(s => string.Equals(s.Name, request.Name, StringComparison.OrdinalIgnoreCase)))
                throw new SessionNameInUseException();
            factory.EnsureCreateCapability();
            cancellationToken.ThrowIfCancellationRequested();
            lease = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return AccessStorage(request, () => storage.CreateNew(request));
            }, CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            // Once dispatched, cancellation must not abandon the owner or its storage lock.
            owner = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { return factory.Create(request, lease.StoragePath); }
                catch (Exception ex) { throw new SessionOwnerException("create", ex); }
            }, CancellationToken.None)
                .ConfigureAwait(false);
            ownerRequest = request;
            AttachOwnerCallbacks();
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { owner.Start(); }
                catch (Exception ex) { throw new SessionOwnerException("start", ex, startingSession: true); }
            }, CancellationToken.None).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var after = await discovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
                var target = after.Sessions.SingleOrDefault(s => s.Name == request.Name)
                    ?? throw new InvalidOperationException("The created registration could not be identified.");
                cancellationToken.ThrowIfCancellationRequested();
                lease.MarkReady(target);
                cancellationToken.ThrowIfCancellationRequested();
                MarkStartSucceeded();
                Lifecycle = new SessionLifecycle(new Runtime(this, target), () => State, InvalidateStartEvidence);
                return Lifecycle;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not SessionOwnerException)
            {
                throw new SessionOwnerException("create", ex);
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Reopens only a validated retained owner. Matching settings confirmation authorizes Start;
    /// the resulting state remains Unknown until a separately consented runtime read succeeds.
    /// </summary>
    public async Task<SessionLifecycle> ReconnectAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request != confirmedRequest)
            throw new InvalidOperationException("Explicit consent for these exact reconnect settings is required.");
        ValidateRequest(request);
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new SessionOperationBusyException();
        try
        {
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            if (lease is not null || owner is not null)
                throw new InvalidOperationException("This owner already holds a session.");

            var before = await discovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            if (!MeetsClientBaseline(before))
                throw new InvalidOperationException("Unsupported runtime; retained session was not opened.");

            ISessionStorageLease? recoveredLease = await Task.Run(
                () => AccessStorage(request, () => storage.OpenExisting(request)),
                CancellationToken.None).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = recoveredLease.ExpectedSession
                    ?? throw new IOException("Retained storage has no validated session identity.");
                // Owner exit removes the registration but keeps the disk. With no name or ID holder, the retained
                // disk is reopened under a new session ID; any collision falls through to the exact (refusing) check.
                var retainedDisk = !before.Sessions.Any(s => s.Id == target.Id ||
                    string.Equals(s.Name, request.Name, StringComparison.OrdinalIgnoreCase));
                if (!retainedDisk)
                {
                    // PodWin's own ID is not registered, so the session that holds the name is another program's.
                    if (!before.Sessions.Any(s => s.Id == target.Id))
                        throw new SessionNameInUseException();
                    RequireExactRegistration(before, target);
                }

                var storagePath = recoveredLease.StoragePath;
                lease = recoveredLease;
                recoveredLease = null;
                owner = await Task.Run(() =>
                {
                    try { return factory.Create(request, storagePath); }
                    catch (Exception ex) { throw new SessionOwnerException("reconnect", ex); }
                }, CancellationToken.None).ConfigureAwait(false);
                ownerRequest = request;
                AttachOwnerCallbacks();
                cancellationToken.ThrowIfCancellationRequested();

                // This explicit settings confirmation authorizes reconnect's potentially VM-starting action.
                await Task.Run(() =>
                {
                    try { owner.Start(); }
                    catch (Exception ex) { throw new SessionOwnerException("reconnect", ex, startingSession: true); }
                }, CancellationToken.None).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var after = await discovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
                    var registered = target;
                    if (retainedDisk)
                    {
                        if (!MeetsClientBaseline(after))
                            throw new InvalidOperationException("Unsupported runtime; session identity cannot be validated.");
                        var named = after.Sessions.Where(s =>
                            string.Equals(s.Name, request.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (named.Length != 1 || !string.Equals(named[0].Name, request.Name, StringComparison.Ordinal))
                            throw new InvalidOperationException("The reopened registration could not be identified.");
                        cancellationToken.ThrowIfCancellationRequested();
                        lease!.Rebind(named[0]);
                        registered = named[0];
                    }
                    else
                        RequireExactRegistration(after, target);
                    cancellationToken.ThrowIfCancellationRequested();
                    MarkStartSucceeded();
                    // The session counts as PodWin's only now that its registration is proven again, as after a create.
                    // A reopen that fails before this point leaves an attempt that PodWin holds and no session: no check
                    // can succeed on a session whose start was never validated.
                    var lifecycle = new SessionLifecycle(
                        new Runtime(this, registered), () => State, InvalidateStartEvidence);
                    Lifecycle = lifecycle;
                    return lifecycle;
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not SessionOwnerException)
                {
                    throw new SessionOwnerException("reconnect", ex);
                }
            }
            finally
            {
                recoveredLease?.Dispose();
            }
        }
        finally { gate.Release(); }
    }

    public async Task PullImageAsync(ImagePullRequest request, ImagePullRequest? confirmedRequest,
        RuntimeSession? confirmedTarget, IProgress<ImagePullProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        if (request != confirmedRequest || confirmedTarget is null || confirmedTarget != Lifecycle?.Target)
            throw new ImagePullRefusedException("Explicit consent for this exact image and owned environment is required.");
        request.Validate();
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new ImagePullRefusedException("An owner operation is already in progress.");
        try
        {
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (confirmedTarget != Lifecycle?.Target || Lifecycle.State != SessionState.Running ||
                State == SessionState.Stopped)
                throw new ImagePullRefusedException("A confirmed running PodWin-owned environment is required. Pull will not create or start one.");
            if (owner is not IImagePullOwner pullOwner)
                throw new ImagePullRefusedException("This owner does not support image pulls.");
            await pullOwner.PullImageAsync(request, progress, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally { gate.Release(); }
    }

    private static ImageLoadResult Refused(ImageLoadRefusal refusal) =>
        new(ImageLoadOutcome.Refused, refusal, ArchiveStageFailure.None, null, new(ArchiveCleanupState.NotNeeded));

    /// <summary>The folder that holds the data of the session that PodWin owns, or null while PodWin owns none.</summary>
    public string? SessionDataFolder => lease?.StoragePath;

    /// <summary>
    /// The second step of a load, after the check of the file: measures the free space of the drive of PodWin's private folder and
    /// of the drive of the data of the session that PodWin owns, and says what loading this archive needs on each.
    /// </summary>
    /// <returns>The result, or null when PodWin owns no session any more: there is no folder to measure then.</returns>
    /// <exception cref="IOException">Windows cannot say which drive a folder is on, or how much space is free on it.</exception>
    public async Task<ImageLoadDiskSpace?> MeasureDiskSpaceAsync(
        IImageLoadStaging staging, IImageArchiveCheck check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staging);
        ArgumentNullException.ThrowIfNull(check);
        if (SessionDataFolder is not { } sessionDataFolder)
            return null;
        return await staging.MeasureDiskSpaceAsync(check, sessionDataFolder, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Refuses. A request alone is not a way to load an archive: PodWin checks the file first and measures the disk space, and
    /// loads only with both results, through the call that takes them. Nothing is checked, written or loaded here.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static",
        Justification = "It is the call of a caller that has only a request, and it sits beside the call that loads.")]
    public Task<ImageLoadResult> LoadImageAsync(ImageLoadRequest request, ImageLoadRequest? confirmedRequest,
        RuntimeSession? confirmedTarget, IImageLoadStaging? staging, IProgress<ImageLoadProgress> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        return Task.FromResult(Refused(ImageLoadRefusal.NotChecked));
    }

    /// <summary>
    /// The only way to write PodWin's copy of an archive and to load it: with the check of the file and the disk-space result
    /// that was measured for that check, which the dialog of Load shows to the person before it hands them over. The caller
    /// keeps the check, and with it the open source file, and disposes it when the load is over. Nothing is written unless the
    /// result is for this check and says that every drive has what the load needs.
    /// </summary>
    public async Task<ImageLoadResult> LoadImageAsync(IImageArchiveCheck check, ImageLoadDiskSpace diskSpace,
        ImageLoadRequest? confirmedRequest, RuntimeSession? confirmedTarget, IImageLoadStaging? staging,
        IProgress<ImageLoadProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(diskSpace);
        ArgumentNullException.ThrowIfNull(progress);
        var request = check.Request;
        if (staging is null)
            return Refused(ImageLoadRefusal.Unavailable);
        var lifecycle = Lifecycle;
        if (request != confirmedRequest || confirmedTarget is null || lifecycle?.Target != confirmedTarget)
            return Refused(ImageLoadRefusal.StalePlan);
        if (diskSpace.UnpackedBytes != check.Facts.UnpackedBytes)
            return Refused(ImageLoadRefusal.NotChecked);
        if (!diskSpace.IsEnough)
            return Refused(ImageLoadRefusal.NotEnoughSpace) with { Space = diskSpace };
        if (cancellationToken.IsCancellationRequested)
            return new(ImageLoadOutcome.Canceled, ImageLoadRefusal.None, ArchiveStageFailure.Canceled, null,
                new(ArchiveCleanupState.NotNeeded));
        if (!await gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
            return Refused(ImageLoadRefusal.OwnerBusy);
        try
        {
            bool StillCurrent() =>
                !disposed && !shuttingDown && ReferenceEquals(lifecycle, Lifecycle) &&
                lifecycle.Target == confirmedTarget && lifecycle.State == SessionState.Running;
            if (!StillCurrent())
                return Refused(ImageLoadRefusal.StalePlan);
            if (owner is not IImageLoadOwner loadOwner)
                return Refused(ImageLoadRefusal.Unavailable);
            // The copy is made from the same open file that the check read, so the file cannot change in between. Reading the
            // copy back to compare it is a step of its own, and its count starts from nothing.
            var stage = await staging.StageAsync(check, diskSpace,
                new InlineProgress<ArchiveCopyProgress>(p => progress.Report(
                    new(p.ReadingBack ? ImageLoadPhase.Verifying : ImageLoadPhase.Staging, p.BytesCopied, p.TotalBytes, null))),
                cancellationToken)
                .ConfigureAwait(false);
            var notNeeded = new ArchiveCleanupResult(ArchiveCleanupState.NotNeeded);
            if (stage.StalePlan)
                return Refused(ImageLoadRefusal.StalePlan) with { Cleanup = stage.Cleanup ?? notNeeded };
            if (stage.Failure != ArchiveStageFailure.None || stage.Staged is not { } staged)
                return new(stage.Failure == ArchiveStageFailure.Canceled ? ImageLoadOutcome.Canceled : ImageLoadOutcome.Failed,
                    ImageLoadRefusal.None, stage.Failure, null, stage.Cleanup ?? notNeeded, Archive: stage.Refusal);
            ArchiveCleanupResult cleanup;
            ImageLoadNativeResult native;
            try
            {
                // Staging can take minutes. The gate excludes competing owners but not a native Terminated event.
                if (cancellationToken.IsCancellationRequested)
                    native = ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Canceled);
                else if (!StillCurrent())
                    native = ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Refused);
                else
                {
                    // WSLc 3.1.0 reports no progress of a load, so the step is named here. Without this the page said that the
                    // copy is being checked for as long as the load took.
                    progress.Report(new(ImageLoadPhase.Loading, 0, 0, null));
                    native = await loadOwner.LoadImageAsync(staged.Path,
                        new InlineProgress<ImagePullProgress>(p => progress.Report(
                            new(ImageLoadPhase.Loading, 0, 0, p))), StillCurrent, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (IsNonFatal(ex))
            {
                // An owner must not throw; if one does, keep the cleanup result and surface only the HResult.
                var failed = ImageLoadCompletion.FromException(ex, cancellationToken);
                native = ImageLoadNativeResult.NotDispatched(failed.Outcome, failed.HResult);
            }
            finally
            {
                cleanup = staged.Cleanup();
                staged.Dispose();
            }
            if (native is { Outcome: ImageLoadOutcome.Refused, Dispatched: false })
                return Refused(StillCurrent() ? ImageLoadRefusal.Unavailable : ImageLoadRefusal.StalePlan)
                    with { Cleanup = cleanup };
            return new(native.Outcome, ImageLoadRefusal.None, ArchiveStageFailure.None, native.HResult, cleanup,
                native.Dispatched);
        }
        finally { gate.Release(); }
    }

    public async Task<OrdinaryContainerRunResult> RunContainerAsync(
        OrdinaryContainerRunPlan plan,
        OrdinaryContainerRunPlan? confirmedPlan,
        RuntimeSession? confirmedTarget,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.Equals(confirmedPlan) ||
            confirmedTarget is null ||
            confirmedTarget != Lifecycle?.Target ||
            plan.Target != confirmedTarget)
            return new(
                OrdinaryContainerRunOutcome.Refused,
                OrdinaryContainerRunFailure.StalePlan,
                null, null, null);
        if (cancellationToken.IsCancellationRequested)
            return new(
                OrdinaryContainerRunOutcome.NotStarted,
                OrdinaryContainerRunFailure.None,
                null, null, null);
        if (!await gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
            return cancellationToken.IsCancellationRequested
                ? new(
                    OrdinaryContainerRunOutcome.NotStarted,
                    OrdinaryContainerRunFailure.None,
                    null, null, null)
                : new(
                    OrdinaryContainerRunOutcome.Refused,
                    OrdinaryContainerRunFailure.OwnerBusy,
                    null, null, null);
        try
        {
            if (cancellationToken.IsCancellationRequested)
                return new(
                    OrdinaryContainerRunOutcome.NotStarted,
                    OrdinaryContainerRunFailure.None,
                    null, null, null);
            if (disposed || shuttingDown ||
                confirmedTarget != Lifecycle?.Target ||
                Lifecycle.State != SessionState.Running ||
                State == SessionState.Stopped)
                return new(
                    OrdinaryContainerRunOutcome.Refused,
                    OrdinaryContainerRunFailure.SessionUnavailable,
                    null, null, null);
            if (owner is not IContainerRunOwner runOwner)
                return new(
                    OrdinaryContainerRunOutcome.Refused,
                    OrdinaryContainerRunFailure.CapabilityUnavailable,
                    null, null, null);

            var result = await runOwner.RunContainerAsync(plan, cancellationToken).ConfigureAwait(false);
            if (State == SessionState.Stopped &&
                result.Outcome is OrdinaryContainerRunOutcome.Running or OrdinaryContainerRunOutcome.ExitedQuickly)
                return result with
                {
                    Outcome = OrdinaryContainerRunOutcome.Unknown,
                    Failure = OrdinaryContainerRunFailure.SessionLost
                };
            return result;
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// The way to send a tag to the session that PodWin owns, or null. There is none for any other session, for a session that is
    /// not running, and for an owner that has no SDK route to tag (the PC has no row in <see cref="ImageTagQualification"/>). The
    /// owner that it gives looks at the session again at the moment of sending, under the owner gate: when that session is gone,
    /// stopped or replaced, or when another operation holds the owner, it sends nothing and says so with
    /// <see cref="ImageTagNotSentException"/>, which is never an unknown outcome.
    /// </summary>
    public IImageTagOwner? ImageTagOwnerFor(RuntimeSession? target)
    {
        if (target is null || disposed || shuttingDown || Lifecycle is not { } lifecycle || lifecycle.Target != target ||
            lifecycle.State != SessionState.Running || owner is not IImageTagRoute route)
            return null;
        return route.CreateImageTagOwner(target) is { } inner ? new GuardedImageTagOwner(this, lifecycle, inner) : null;
    }

    public async Task<OwnedSessionHelperLease> AcquireHelperLeaseAsync(
        RuntimeSession? confirmedTarget, CancellationToken cancellationToken)
    {
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new SessionOperationBusyException();
        try
        {
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            var lifecycle = Lifecycle ?? throw new InvalidOperationException("No owned session is available.");
            if (confirmedTarget != lifecycle.Target)
                throw new InvalidOperationException("Explicit consent for this exact session is required.");
            if (State == SessionState.Stopped)
                throw new InvalidOperationException("Start the stopped session with explicit consent before reading it.");
            cancellationToken.ThrowIfCancellationRequested();
            var helper = new OwnedSessionHelperLease(discovery, lifecycle.Target, ReleaseHelperLease, gate, () => State,
                () => disposed || shuttingDown, InvalidateRunningObservation, () =>
                {
                    lock (stateLock)
                        return runningObservationEnded?.Token
                            ?? throw new ObjectDisposedException(nameof(OwnedSessionService));
                });
            lock (helperLeaseLock)
                helperLeases.Add(helper);
            return helper;
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Acquires a sandbox owner lease for an agent-owned session. The owner must be a
    /// sandbox-capable owner; the lease exposes only the typed owner and pins the exact
    /// identity and gate. It never exposes native SDK handles through Core.
    /// </summary>
    public async Task<OwnedSandboxOwnerLease> AcquireSandboxOwnerLeaseAsync(
        RuntimeSession? confirmedTarget, CancellationToken cancellationToken)
    {
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("An owner operation is already in progress.");
        try
        {
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            var lifecycle = Lifecycle ?? throw new InvalidOperationException("No owned session is available.");
            if (confirmedTarget != lifecycle.Target)
                throw new InvalidOperationException("Explicit consent for this exact session is required.");
            if (State == SessionState.Stopped)
                throw new InvalidOperationException("Start the stopped session with explicit consent before using it.");
            if (owner is not ISandboxSessionOwner sandboxOwner)
                throw new InvalidOperationException("This owner does not support sandbox workloads.");
            cancellationToken.ThrowIfCancellationRequested();
            var sandboxLease = new OwnedSandboxOwnerLease(sandboxOwner, lifecycle.Target,
                ReleaseSandboxOwnerLease, () => shuttingDown || disposed);
            lock (helperLeaseLock)
                sandboxLeases.Add(sandboxLease);
            return sandboxLease;
        }
        finally { gate.Release(); }
    }

    internal Task<SessionState> ObserveWithReadAsync(RuntimeSession? confirmedTarget, CancellationToken token)
    {
        var lifecycle = Lifecycle ?? throw new InvalidOperationException("No owned session is available.");
        if (confirmedTarget != lifecycle.Target)
            throw new InvalidOperationException("Explicit consent for this exact session read is required.");
        return lifecycle.ObserveConsentedAsync(ObserveWithReadCoreAsync, token);
    }

    private async Task<SessionState> ObserveWithReadCoreAsync(Action admitted, CancellationToken token)
    {
        if (!await gate.WaitAsync(0, token).ConfigureAwait(false))
            throw new InvalidOperationException("An owner operation is already in progress.");
        try
        {
            admitted();
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            var target = Lifecycle?.Target ?? throw new InvalidOperationException("No owned session is available.");
            lock (stateLock)
            {
                if (observedState == SessionState.Stopped)
                    return SessionState.Stopped;
                if (!startSucceeded)
                    throw new InvalidOperationException("A validated start is required before a session read.");
            }
            RequireExactRegistration(await discovery.DiscoverAsync(token).ConfigureAwait(false), target);
            if (State == SessionState.Stopped)
                return SessionState.Stopped;
            // Authoritative termination can arrive between commands; never dispatch into a Stopped session.
            if (await discovery.ReadInventoryAsync(target, () => State != SessionState.Stopped, token)
                    .ConfigureAwait(false) is null || State == SessionState.Stopped)
                return SessionState.Stopped;
            RequireExactRegistration(await discovery.DiscoverAsync(token).ConfigureAwait(false), target);
            token.ThrowIfCancellationRequested();
            return ApplyObservation(SessionState.Running);
        }
        catch
        {
            InvalidateRunningObservation();
            throw;
        }
        finally { gate.Release(); }
    }

    public async Task ShutdownAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken,
        SessionCreationRequest? confirmedUnknownRequest = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (owner is not null)
            {
                var target = Lifecycle?.Target;
                if (target is not null)
                {
                    if (confirmedUnknownRequest is not null)
                        throw new InvalidOperationException("Unknown-request consent cannot substitute for exact-target consent.");
                    if (confirmedTarget != target)
                        throw new InvalidOperationException("Explicit consent for this exact session is required before owner exit.");
                }
                else if (ownerRequest is null || confirmedTarget is not null || confirmedUnknownRequest != ownerRequest)
                {
                    throw new InvalidOperationException("The owned session target is unknown; owner exit cannot be confirmed safely.");
                }
            }
            shuttingDown = true;
        }
        finally { gate.Release(); }
        await DisposeAsync().ConfigureAwait(false);
    }

    public async Task<SessionCreationRequest?> GetUnconfirmedOwnerRequestAsync(
        CancellationToken cancellationToken)
    {
        // A close waits so its consent covers the owner left behind by an in-flight owner operation.
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (owner is null || Lifecycle?.Target is not null)
                return null;
            return ownerRequest;
        }
        finally { gate.Release(); }
    }

    private static void ValidateRequest(SessionCreationRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        if (request.Name.StartsWith('-') || request.Name.Equals("default", StringComparison.OrdinalIgnoreCase) ||
            request.CpuCount == 0 || request.MemorySizeInMB == 0)
            throw new ArgumentException("Explicit nondefault name and resource limits are required.", nameof(request));
    }

    private T AccessStorage<T>(SessionCreationRequest request, Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (Exception exception) when (exception is RetainedSessionStorageExistsException or
               RetainedSessionStorageUnusableException or SessionStorageUnavailableException or
               SessionStorageOperationException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsNonFatal(exception))
        {
            RetainedSessionProbeResult probe;
            try
            {
                probe = storage.ProbeRetainedSession(request);
            }
            catch (Exception probeException) when (IsNonFatal(probeException))
            {
                probe = RetainedSessionProbeResult.Unknown;
            }

            if (probe == RetainedSessionProbeResult.Unusable)
                throw new RetainedSessionStorageUnusableException(exception);
            if (probe == RetainedSessionProbeResult.EmptyPrivateRoot)
                throw new SessionStorageOperationException(
                    exception,
                    "The empty private session root must be removed before creating a session.");
            throw new SessionStorageOperationException(exception);
        }
    }

    private static bool IsNonFatal(Exception exception) =>
        exception is not OutOfMemoryException and not AccessViolationException and not StackOverflowException;

    private void RequireExactRegistration(RuntimeEnvironment environment, RuntimeSession expected)
    {
        if (!MeetsClientBaseline(environment))
            throw new InvalidOperationException("Unsupported runtime; session identity cannot be validated.");
        var matches = environment.Sessions.Where(session => session.Id == expected.Id ||
            string.Equals(session.Name, expected.Name, StringComparison.Ordinal)).ToArray();
        if (matches.Length != 1 || matches[0] != expected)
            throw new InvalidOperationException("The registered session does not match the retained owner identity.");
    }

    private async Task<SessionState> ExecuteAsync(
        string context, Action<ISessionOwner>? operation, CancellationToken token)
    {
        if (!await gate.WaitAsync(0, token).ConfigureAwait(false))
            throw new SessionOperationBusyException();
        try
        {
            ObjectDisposedException.ThrowIf(disposed || shuttingDown, this);
            token.ThrowIfCancellationRequested();
            if (context == "start")
            {
                if (State != SessionState.Stopped)
                    throw new InvalidOperationException("A fresh authoritative stopped observation is required before Start.");
                PrepareForStart();
                operation = o => o.Start();
            }
            else if (context == "terminate")
            {
                InvalidateRunningObservation();
                // The SDK raises Terminated asynchronously from a thread-pool wait, possibly after
                // Terminate() returns. Arm the waiter first so an early or synchronous event counts.
                lock (stateLock)
                    terminationWaiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            if (context == "observe")
            {
                try
                {
                    var observation = await Task.Run(() =>
                    {
                        try { return (owner ?? throw new InvalidOperationException("No owner is held.")).ObserveState(); }
                        catch (Exception ex) { throw new SessionOwnerException(context, ex); }
                    }, CancellationToken.None).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return ApplyObservation(observation);
                }
                catch
                {
                    InvalidateRunningObservation();
                    throw;
                }
            }

            if (operation is not null)
                await Task.Run(() =>
                {
                    try { operation(owner ?? throw new InvalidOperationException("No owner is held.")); }
                    catch (Exception ex) { throw new SessionOwnerException(context, ex); }
                }, CancellationToken.None).ConfigureAwait(false);
            if (context == "start")
            {
                token.ThrowIfCancellationRequested();
                var target = Lifecycle?.Target ?? throw new InvalidOperationException("No owned session is available.");
                RequireExactRegistration(await discovery.DiscoverAsync(token).ConfigureAwait(false), target);
                token.ThrowIfCancellationRequested();
                MarkStartSucceeded();
            }
            token.ThrowIfCancellationRequested();
            if (context == "terminate" && State != SessionState.Stopped)
            {
                Task? waiter;
                lock (stateLock)
                    waiter = terminationWaiter?.Task;
                if (waiter is not null)
                {
                    // Stopped is never inferred; only the SDK Terminated event may set it.
                    try { await waiter.WaitAsync(TerminationConfirmationTimeout, token).ConfigureAwait(false); }
                    catch (TimeoutException) { }
                }
            }
            token.ThrowIfCancellationRequested();
            return State;
        }
        catch
        {
            if (context == "start")
                InvalidateStartEvidence();
            throw;
        }
        finally
        {
            if (context == "terminate")
                lock (stateLock)
                    terminationWaiter = null;
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        shuttingDown = true;
        await disposalGate.WaitAsync().ConfigureAwait(false);
        try
        {
            OwnedSessionHelperLease[] helpers;
            OwnedSandboxOwnerLease[] sandboxes;
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (disposed)
                    return;
                shuttingDown = true;
                InvalidateRunningObservation();
                lock (helperLeaseLock)
                {
                    helpers = [.. helperLeases];
                    sandboxes = [.. sandboxLeases];
                }
            }
            finally { gate.Release(); }

            // A helper may hold its own gate while waiting for the owner gate. Never drain it
            // under the owner gate: close admission first, then let queued reads fail and unwind.
            foreach (var helper in helpers)
                await helper.DisposeAsync().ConfigureAwait(false);
            foreach (var sandbox in sandboxes)
                await sandbox.DisposeAsync().ConfigureAwait(false);

            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (owner is not null)
                {
                    await Task.Run(() =>
                    {
                        try { owner.Dispose(); }
                        catch (Exception ex) { throw new SessionOwnerException("release", ex); }
                    }, CancellationToken.None).ConfigureAwait(false);
                    owner.Terminated -= OnOwnerTerminated;
                    owner = null;
                    ownerRequest = null;
                }
                lease?.Dispose();
                lease = null;
                DisposeRunningObservation();
                disposed = true;
            }
            finally { gate.Release(); }
        }
        finally { disposalGate.Release(); }
    }

    private SessionState State
    {
        get
        {
            lock (stateLock)
                return observedState;
        }
    }

    private void AttachOwnerCallbacks()
    {
        if (owner is null)
            throw new InvalidOperationException("No SDK owner is held.");
        lock (stateLock)
        {
            startSucceeded = false;
            observedState = SessionState.Unknown;
            runningObservationEnded?.Cancel();
        }
        owner.Terminated += OnOwnerTerminated;
    }

    private void PrepareForStart()
    {
        lock (stateLock)
        {
            startSucceeded = false;
            observedState = SessionState.Unknown;
        }
    }

    private void MarkStartSucceeded()
    {
        lock (stateLock)
        {
            if (observedState != SessionState.Stopped)
                startSucceeded = true;
        }
    }

    private SessionState ApplyObservation(SessionState observation)
    {
        lock (stateLock)
        {
            if (observedState == SessionState.Stopped)
                return SessionState.Stopped;

            if (observation == SessionState.Running && startSucceeded)
            {
                var lifetime = runningObservationEnded
                    ?? throw new ObjectDisposedException(nameof(OwnedSessionService));
                if (lifetime.IsCancellationRequested)
                {
                    lifetime.Dispose();
                    runningObservationEnded = new();
                }
                observedState = SessionState.Running;
            }
            else if (observedState == SessionState.Running)
            {
                observedState = SessionState.Unknown;
                runningObservationEnded?.Cancel();
            }

            return observedState;
        }
    }

    private void InvalidateRunningObservation()
    {
        lock (stateLock)
        {
            if (observedState == SessionState.Running)
                observedState = SessionState.Unknown;
            runningObservationEnded?.Cancel();
        }
    }

    private void InvalidateStartEvidence()
    {
        lock (stateLock)
        {
            startSucceeded = false;
            if (observedState != SessionState.Stopped)
                observedState = SessionState.Unknown;
            runningObservationEnded?.Cancel();
        }
    }

    private void OnOwnerTerminated()
    {
        bool changed;
        lock (stateLock)
        {
            changed = observedState != SessionState.Stopped;
            startSucceeded = false;
            observedState = SessionState.Stopped;
            runningObservationEnded?.Cancel();
            terminationWaiter?.TrySetResult();
        }
        if (changed)
            StateChanged?.Invoke(SessionState.Stopped);
    }

    private void DisposeRunningObservation()
    {
        lock (stateLock)
        {
            runningObservationEnded?.Dispose();
            runningObservationEnded = null;
        }
    }

    private void ReleaseHelperLease(OwnedSessionHelperLease helper)
    {
        lock (helperLeaseLock)
            helperLeases.Remove(helper);
    }

    private void ReleaseSandboxOwnerLease(OwnedSandboxOwnerLease sandboxLease)
    {
        lock (helperLeaseLock)
            sandboxLeases.Remove(sandboxLease);
    }

    private sealed class Runtime(OwnedSessionService service, RuntimeSession target) : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; } = target;
        public Task<SessionState> ObserveAsync(CancellationToken token) => service.ExecuteAsync("observe", null, token);
        public Task<SessionState> StartAsync(CancellationToken token) => service.ExecuteAsync("start", null, token);
        public Task<SessionState> TerminateAsync(CancellationToken token) =>
            service.ExecuteAsync("terminate", o => o.Terminate(), token);
    }

    // The owner of the SDK route, held to the session that it was made for. The session is looked at again at the moment of
    // sending, with the owner gate held, so the owner is not released while the blocking SDK call is in flight.
    private sealed class GuardedImageTagOwner(
        OwnedSessionService service, SessionLifecycle lifecycle, IImageTagOwner inner) : IImageTagOwner
    {
        public RuntimeSession Target => lifecycle.Target;

        public async Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId, string targetReference, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Nothing waits for the gate: an operation that holds it is a reason to send nothing, and to say so.
            if (!await service.gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
                throw new ImageTagNotSentException(ImageTagNotSentReasons.OwnerBusy);
            try
            {
                if (service.disposed || service.shuttingDown || !ReferenceEquals(lifecycle, service.Lifecycle) ||
                    lifecycle.State != SessionState.Running || service.owner is not IImageTagRoute)
                    throw new ImageTagNotSentException(ImageTagNotSentReasons.SessionGone);
                return await inner.TagImageAsync(exactImageId, targetReference, cancellationToken).ConfigureAwait(false);
            }
            finally { service.gate.Release(); }
        }
    }
}
