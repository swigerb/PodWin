using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

public enum RetainedSandboxStorageState { Removable, PartiallyRemoved, InUse, Unverifiable, Unreadable }
public enum RetainedSandboxStorageIssue { None, Link, Permissions, UnexpectedContent, OwnershipRecord, DiskIdentity }
public sealed record RetainedSandboxStorageObject(
    string RelativePath, bool IsDirectory, uint VolumeSerialNumber, ulong FileIndex,
    long AllocatedBytes, DateTimeOffset LastWriteTime);
public sealed record RetainedSandboxStorageEntry(
    Guid SandboxId, RetainedSandboxStorageState State, RetainedSandboxStorageIssue Issue,
    ImmutableArray<RetainedSandboxStorageObject> Objects, int? ErrorCode)
{
    public long? AllocatedBytes => Objects.IsDefaultOrEmpty ? null : Objects.Sum(item => item.AllocatedBytes);
    public DateTimeOffset? LastUsed => Objects.Where(item => !item.IsDirectory)
        .Select(item => (DateTimeOffset?)item.LastWriteTime).DefaultIfEmpty(null).Max();
}
public enum RetainedSandboxRemovalPhase { Checking, Removing }
public enum RetainedSandboxRemovalOutcome { Removed, Incomplete, Failed, Refused, Canceled }
public enum RetainedSandboxRemovalRefusal
{
    None, StorageUnavailable, NotFound, Live, InUse, Unverifiable, Unreadable,
    Changed, Registered, RegistrationUnknown
}
public sealed record RetainedSandboxRemovalCheck(
    RetainedSandboxStorageEntry? Entry, RetainedSandboxRemovalRefusal Refusal, int? ErrorCode);
public sealed record RetainedSandboxRemovalResult(
    Guid SandboxId, RetainedSandboxRemovalOutcome Outcome, RetainedSandboxRemovalRefusal Refusal,
    long BytesRemoved, long? BytesRemaining, int? ErrorCode);
public sealed class RetainedSandboxStorageRefusedException(
    RetainedSandboxRemovalRefusal refusal, RetainedSandboxStorageIssue issue =
        RetainedSandboxStorageIssue.None, int? errorCode = null)
    : IOException("Retained sandbox storage was refused; nothing was deleted.")
{
    public RetainedSandboxRemovalRefusal Refusal { get; } = refusal;
    public RetainedSandboxStorageIssue Issue { get; } = issue;
    public int? ErrorCode { get; } = errorCode;
}
public interface IRetainedSandboxStore
{
    bool IsAvailable { get; }
    ImmutableArray<RetainedSandboxStorageEntry> Read(Guid? sandboxId, CancellationToken token);
    IRetainedSandboxRemovalLock Acquire(RetainedSandboxStorageEntry confirmed);
}
public interface IRetainedSandboxRemovalLock : IDisposable
{
    RetainedSandboxRemovalResult DeleteAndVerify();
}
public enum RetainedSandboxStorageEvent { InventoryFailed, Removed, RemovalIncomplete, RemovalFailed }
public interface IRetainedSandboxStorageReporter
{
    void Report(RetainedSandboxStorageEvent storageEvent, int? errorCode);
}

#pragma warning disable CA1001
public sealed class RetainedSandboxStorageService(
    IRetainedSandboxStore store, ISandboxManager manager, WslcClient discovery,
    IRuntimePrerequisites prerequisites, IRetainedSandboxStorageReporter? reporter = null)
{
    private static readonly ImmutableArray<int> transientMissingHResults =
        [unchecked((int)0x80070002), unchecked((int)0x80070003)];
    private static readonly ImmutableArray<TimeSpan> settlingDelays =
        [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(2)];
    private readonly SemaphoreSlim gate = new(1, 1);
    internal Func<TimeSpan, CancellationToken, Task> DelayAsync { get; set; } =
        static (delay, token) => Task.Delay(delay, token);
    public bool IsAvailable => store.IsAvailable;

    public Task<ImmutableArray<RetainedSandboxStorageEntry>> ListAsync(CancellationToken token) =>
        GateAsync(async () =>
        {
            if (!store.IsAvailable) return [];
            try
            {
                var live = (await manager.ListAsync(token).ConfigureAwait(false))
                    .Select(item => item.Id).ToHashSet();
                var snapshot = (await Task.Run(() => store.Read(null, token), CancellationToken.None)
                    .ConfigureAwait(false)).Where(item => !live.Contains(item.SandboxId)).ToImmutableArray();
                var settled = await Task.WhenAll(snapshot.Select(
                    entry => SettleAsync(entry, token))).ConfigureAwait(false);
                return settled.Where(entry => entry is not null).Select(entry => entry!)
                    .OrderBy(StateOrder).ThenByDescending(item => item.LastUsed ?? DateTimeOffset.MinValue)
                    .ThenBy(item => item.SandboxId.ToString("N"), StringComparer.Ordinal).ToImmutableArray();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                reporter?.Report(RetainedSandboxStorageEvent.InventoryFailed, ex.HResult);
                throw;
            }
        }, token);

    public Task<RetainedSandboxRemovalCheck> CheckRemovalAsync(Guid id, CancellationToken token) =>
        GateAsync<RetainedSandboxRemovalCheck>(async () =>
        {
            if (!store.IsAvailable)
                return new(null, RetainedSandboxRemovalRefusal.StorageUnavailable, null);
            try
            {
                if (await IsLiveAsync(id, token).ConfigureAwait(false))
                    return new(null, RetainedSandboxRemovalRefusal.Live, null);
                var entry = (await Task.Run(() => store.Read(id, token), CancellationToken.None)
                    .ConfigureAwait(false)).FirstOrDefault();
                if (entry is null) return new(null, RetainedSandboxRemovalRefusal.NotFound, null);
                var refusal = RefusalOf(entry);
                if (refusal != RetainedSandboxRemovalRefusal.None) return new(entry, refusal, entry.ErrorCode);
                var registration = await CheckRegistrationAsync(id, token).ConfigureAwait(false);
                return new(entry, registration.Refusal, registration.ErrorCode);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                return new(null, RetainedSandboxRemovalRefusal.Unreadable, ex.HResult);
            }
        }, token);

    /// <summary>
    /// Runs the checks of <see cref="CheckRemovalAsync"/> for several sandboxes in one pass: one read of the live
    /// sandboxes, one fresh read of every folder, and one question to WSLc. The results are in the order of the IDs.
    /// </summary>
    public Task<ImmutableArray<RetainedSandboxRemovalCheck>> CheckRemovalsAsync(
        IReadOnlyList<Guid> ids, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var requested = ids.ToArray();
        return GateAsync<ImmutableArray<RetainedSandboxRemovalCheck>>(async () =>
        {
            if (!store.IsAvailable)
                return [.. requested.Select(_ => new RetainedSandboxRemovalCheck(
                    null, RetainedSandboxRemovalRefusal.StorageUnavailable, null))];
            var results = new RetainedSandboxRemovalCheck?[requested.Length];
            try
            {
                var live = (await manager.ListAsync(token).ConfigureAwait(false)).Select(item => item.Id).ToHashSet();
                List<int> passed = [];
                for (var index = 0; index < requested.Length; index++)
                {
                    var id = requested[index];
                    if (live.Contains(id))
                    {
                        results[index] = new(null, RetainedSandboxRemovalRefusal.Live, null);
                        continue;
                    }
                    var entry = (await Task.Run(() => store.Read(id, token), CancellationToken.None)
                        .ConfigureAwait(false)).FirstOrDefault();
                    if (entry is null)
                    {
                        results[index] = new(null, RetainedSandboxRemovalRefusal.NotFound, null);
                        continue;
                    }
                    var refusal = RefusalOf(entry);
                    results[index] = new(entry, refusal, refusal == RetainedSandboxRemovalRefusal.None ? null : entry.ErrorCode);
                    if (refusal == RetainedSandboxRemovalRefusal.None)
                        passed.Add(index);
                }
                if (passed.Count > 0)
                {
                    var registered = await ReadRegisteredNamesAsync(token).ConfigureAwait(false);
                    foreach (var index in passed)
                    {
                        var registration = registered.Check(requested[index]);
                        results[index] = new(results[index]!.Entry, registration.Refusal, registration.ErrorCode);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                for (var index = 0; index < results.Length; index++)
                    results[index] ??= new(null, RetainedSandboxRemovalRefusal.Unreadable, ex.HResult);
            }
            return [.. results.Select(result => result!)];
        }, token);
    }

    private static RetainedSandboxRemovalRefusal RefusalOf(RetainedSandboxStorageEntry entry) => entry.State switch
    {
        RetainedSandboxStorageState.InUse => RetainedSandboxRemovalRefusal.InUse,
        RetainedSandboxStorageState.Unverifiable => RetainedSandboxRemovalRefusal.Unverifiable,
        RetainedSandboxStorageState.Unreadable => RetainedSandboxRemovalRefusal.Unreadable,
        _ => RetainedSandboxRemovalRefusal.None
    };

    public async Task<RetainedSandboxRemovalResult> RemoveConfirmedAsync(
        RetainedSandboxStorageEntry entry, RetainedSandboxStorageEntry? confirmed,
        IProgress<RetainedSandboxRemovalPhase>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!ReferenceEquals(entry, confirmed))
            throw new InvalidOperationException("Explicit consent for this exact retained storage is required.");
        try { return await GateAsync(() => RemoveCoreAsync(entry, progress, token), token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Canceled(entry.SandboxId); }
    }

    private async Task<RetainedSandboxRemovalResult> RemoveCoreAsync(
        RetainedSandboxStorageEntry entry, IProgress<RetainedSandboxRemovalPhase>? progress,
        CancellationToken token)
    {
        progress?.Report(RetainedSandboxRemovalPhase.Checking);
        if (!store.IsAvailable) return Refused(entry.SandboxId, RetainedSandboxRemovalRefusal.StorageUnavailable, null);
        try
        {
            if (await IsLiveAsync(entry.SandboxId, token).ConfigureAwait(false))
                return Refused(entry.SandboxId, RetainedSandboxRemovalRefusal.Live, null);
        }
        catch (Exception ex) when (token.IsCancellationRequested && ex is OperationCanceledException) { throw; }
        catch (Exception ex) { return Failed(entry.SandboxId, ex.HResult); }

        IRetainedSandboxRemovalLock? held = null;
        try
        {
            try { held = await Task.Run(() => store.Acquire(entry), CancellationToken.None).ConfigureAwait(false); }
            catch (RetainedSandboxStorageRefusedException ex) { return Refused(entry.SandboxId, ex.Refusal, ex.ErrorCode); }
            catch (Exception ex) { return Failed(entry.SandboxId, ex.HResult); }
            var registration = await CheckRegistrationAsync(entry.SandboxId, token).ConfigureAwait(false);
            if (registration.Refusal != RetainedSandboxRemovalRefusal.None)
                return Refused(entry.SandboxId, registration.Refusal, registration.ErrorCode);
            token.ThrowIfCancellationRequested();
            progress?.Report(RetainedSandboxRemovalPhase.Removing);
            RetainedSandboxRemovalResult result;
            try { result = await Task.Run(held.DeleteAndVerify, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex)
            {
                result = new(entry.SandboxId, RetainedSandboxRemovalOutcome.Incomplete,
                    RetainedSandboxRemovalRefusal.None, 0, null, ex.HResult);
            }
            reporter?.Report(result.Outcome switch
            {
                RetainedSandboxRemovalOutcome.Removed => RetainedSandboxStorageEvent.Removed,
                RetainedSandboxRemovalOutcome.Incomplete => RetainedSandboxStorageEvent.RemovalIncomplete,
                _ => RetainedSandboxStorageEvent.RemovalFailed
            }, result.ErrorCode);
            return result;
        }
        finally { held?.Dispose(); }
    }

    private async Task<RetainedSandboxRemovalCheck> CheckRegistrationAsync(Guid id, CancellationToken token) =>
        (await ReadRegisteredNamesAsync(token).ConfigureAwait(false)).Check(id);

    // What WSLc lists right now, or why that is not known. One read answers the question for any number of sandboxes.
    private readonly record struct RegisteredNames(
        ImmutableArray<string?> Names, RetainedSandboxRemovalRefusal Failure, int? FailureCode)
    {
        public RetainedSandboxRemovalCheck Check(Guid id)
        {
            if (Failure != RetainedSandboxRemovalRefusal.None)
                return new(null, Failure, FailureCode);
            var name = id.ToString("N");
            var count = Names.Count(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
            return new(null, count switch
            {
                0 => RetainedSandboxRemovalRefusal.None,
                1 => RetainedSandboxRemovalRefusal.Registered,
                _ => RetainedSandboxRemovalRefusal.RegistrationUnknown
            }, null);
        }
    }

    private async Task<RegisteredNames> ReadRegisteredNamesAsync(CancellationToken token)
    {
        try
        {
            var prerequisite = await prerequisites.CheckAsync(RuntimeOperation.Discover, token).ConfigureAwait(false);
            if (!prerequisite.IsReady)
                return new([], RetainedSandboxRemovalRefusal.RegistrationUnknown,
                    prerequisite.Issues.FirstOrDefault(issue => issue.HResult.HasValue)?.HResult);
            var environment = await discovery.DiscoverAsync(token).ConfigureAwait(false);
            if (!RuntimeCapabilities.IsReviewedSandboxClientVersion(environment.ClientVersion))
                return new([], RetainedSandboxRemovalRefusal.RegistrationUnknown, null);
            return new([.. environment.Sessions.Select(item => item.Name)], RetainedSandboxRemovalRefusal.None, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new([], RetainedSandboxRemovalRefusal.RegistrationUnknown, ex.HResult); }
    }

    private async Task<bool> IsLiveAsync(Guid id, CancellationToken token) =>
        (await manager.ListAsync(token).ConfigureAwait(false)).Any(item => item.Id == id);

    private async Task<RetainedSandboxStorageEntry?> SettleAsync(
        RetainedSandboxStorageEntry entry, CancellationToken token)
    {
        // Only an existing root can reach this path. Give the SDK's post-destroy
        // release a bounded window to stop renaming or removing transient files.
        var current = entry;
        foreach (var delay in settlingDelays)
        {
            if (!IsTransientMissing(current))
                return current;
            await DelayAsync(delay, token).ConfigureAwait(false);
            var reread = (await Task.Run(() => store.Read(current.SandboxId, token), CancellationToken.None)
                .ConfigureAwait(false)).FirstOrDefault(item => item.SandboxId == current.SandboxId);
            if (reread is null)
                return null;
            current = reread;
        }
        return current;
    }

    private static bool IsTransientMissing(RetainedSandboxStorageEntry entry) =>
        entry.State == RetainedSandboxStorageState.Unreadable &&
        entry.Issue == RetainedSandboxStorageIssue.None &&
        entry.ErrorCode is { } code && transientMissingHResults.Contains(code);

    private async Task<T> GateAsync<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { return await operation().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private static int StateOrder(RetainedSandboxStorageEntry item) => item.State switch
    {
        RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved => 0,
        RetainedSandboxStorageState.InUse => 1,
        RetainedSandboxStorageState.Unverifiable => 2,
        _ => 3
    };
    private static RetainedSandboxRemovalResult Canceled(Guid id) =>
        new(id, RetainedSandboxRemovalOutcome.Canceled, RetainedSandboxRemovalRefusal.None, 0, null, null);
    private static RetainedSandboxRemovalResult Refused(Guid id, RetainedSandboxRemovalRefusal refusal, int? code) =>
        new(id, RetainedSandboxRemovalOutcome.Refused, refusal, 0, null, code);
    private static RetainedSandboxRemovalResult Failed(Guid id, int code) =>
        new(id, RetainedSandboxRemovalOutcome.Failed, RetainedSandboxRemovalRefusal.None, 0, null, code);
}
#pragma warning restore CA1001
