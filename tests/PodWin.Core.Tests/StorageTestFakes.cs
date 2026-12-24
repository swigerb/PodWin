using System.Collections.Immutable;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Fakes for the storage tests. They behave like the real thing where that matters: the store reads lag behind what the
// disk holds only when a test says so, a read can fail, and every call is counted so that a test can prove what ran.
internal sealed class StorageFakeMeter : ISessionStorageMeter
{
    public StorageItem Item { get; set; } = Measured(1_000_000);
    public Func<CancellationToken, StorageItem>? Action { get; set; }
    public int Calls { get; private set; }

    public static StorageItem Measured(long bytes, long? maximum = null) =>
        new(StorageItemKind.Session, null, StorageItemState.Measured, RetainedSandboxStorageIssue.None, bytes, maximum,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), null);

    public StorageItem MeasureSession(CancellationToken token)
    {
        Calls++;
        token.ThrowIfCancellationRequested();
        return Action?.Invoke(token) ?? Item;
    }
}

internal sealed class StorageFakeStore : IRetainedSandboxStore
{
    public bool IsAvailable { get; set; } = true;
    public ImmutableArray<RetainedSandboxStorageEntry> Entries { get; set; } = [];
    public Func<Guid?, ImmutableArray<RetainedSandboxStorageEntry>>? ReadAction { get; set; }
    public Exception? ReadException { get; set; }
    public Func<RetainedSandboxStorageEntry, IRetainedSandboxRemovalLock>? AcquireAction { get; set; }
    public List<Guid> Acquired { get; } = [];
    public int ReadCalls { get; private set; }
    public int AcquireCalls { get; private set; }

    public ImmutableArray<RetainedSandboxStorageEntry> Read(Guid? sandboxId, CancellationToken token)
    {
        ReadCalls++;
        token.ThrowIfCancellationRequested();
        if (ReadException is not null)
            throw ReadException;
        if (ReadAction is not null)
            return ReadAction(sandboxId);
        return sandboxId is null ? Entries : [.. Entries.Where(entry => entry.SandboxId == sandboxId)];
    }

    public IRetainedSandboxRemovalLock Acquire(RetainedSandboxStorageEntry confirmed)
    {
        AcquireCalls++;
        Acquired.Add(confirmed.SandboxId);
        // Like the real store, which reads the sandbox again while it takes its locks: an entry whose objects are not the ones
        // that the store finds now is refused, whatever the ID. What was reviewed is what runs, or nothing runs.
        var current = Entries.FirstOrDefault(entry => entry.SandboxId == confirmed.SandboxId);
        if (current is null || !SameObjects(confirmed.Objects, current.Objects))
            throw new RetainedSandboxStorageRefusedException(RetainedSandboxRemovalRefusal.Changed);
        return AcquireAction?.Invoke(confirmed) ?? new StorageFakeRemovalLock(new(
            confirmed.SandboxId, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None,
            confirmed.AllocatedBytes ?? 0, 0, null));
    }

    // The comparison of the real store: the name, the kind and the identity of every object, and for a file its size on disk
    // and its last write.
    private static bool SameObjects(
        ImmutableArray<RetainedSandboxStorageObject> expected, ImmutableArray<RetainedSandboxStorageObject> actual)
    {
        if (expected.IsDefault || actual.IsDefault || expected.Length != actual.Length)
            return false;
        for (var index = 0; index < actual.Length; index++)
        {
            var left = expected[index];
            var right = actual[index];
            if (left.RelativePath != right.RelativePath || left.IsDirectory != right.IsDirectory ||
                left.VolumeSerialNumber != right.VolumeSerialNumber || left.FileIndex != right.FileIndex ||
                !left.IsDirectory && (left.AllocatedBytes != right.AllocatedBytes || left.LastWriteTime != right.LastWriteTime))
                return false;
        }
        return true;
    }
}

internal sealed class StorageFakeRemovalLock(RetainedSandboxRemovalResult result, Action? onDelete = null)
    : IRetainedSandboxRemovalLock
{
    public int DeleteCalls { get; private set; }

    public RetainedSandboxRemovalResult DeleteAndVerify()
    {
        DeleteCalls++;
        onDelete?.Invoke();
        return result;
    }

    public void Dispose() { }
}

internal sealed class StorageFakeManager : ISandboxManager
{
    public event EventHandler? Changed;
    public HashSet<Guid> Live { get; } = [];
    public int ListCalls { get; private set; }

    public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
    {
        ListCalls++;
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Live.Select(id => new SandboxInstance(
            id, new string('a', 64), SandboxState.Running, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null))
            .ToImmutableArray());
    }

    public void Notify() => Changed?.Invoke(this, EventArgs.Empty);
    public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
    public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
        throw new NotSupportedException();
    public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
    public Task DestroyAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// Answers "wslc info" with the sessions that a test lists. Any other call is a mistake, so it fails the test.
internal sealed class StorageFakeRunner : ICommandRunner
{
    public HashSet<string> RegisteredSessions { get; } = new(StringComparer.OrdinalIgnoreCase);
    // WSLc could list the same name twice. A set can't hold that, so a test names the duplicates here.
    public List<string> Duplicates { get; } = [];
    public Func<CancellationToken, Task>? Action { get; set; }
    public Exception? Failure { get; set; }
    public List<string> Commands { get; } = [];
    public int Calls => Commands.Count;

    public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        Commands.Add(string.Join(' ', arguments));
        if (Action is not null)
            await Action(cancellationToken);
        if (Failure is not null)
            throw Failure;
        Assert.Equal(["info", "--format", "json"], arguments);
        var sessions = string.Join(",", RegisteredSessions.Concat(Duplicates)
            .Select((name, index) => $"{{\"ID\":{index + 17},\"Name\":\"{name}\"}}"));
        return new(0, "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.4\"," +
            "\"Sessions\":[" + sessions + "]}}", "");
    }
}

internal sealed class StorageFakePrerequisites : IRuntimePrerequisites
{
    public bool Ready { get; set; } = true;

    public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken) =>
        Task.FromResult(new RuntimePrerequisiteReport(Ready ? [] : [new RuntimePrerequisiteIssue(
            PrerequisiteFailure.PlatformMissing, null, unchecked((int)0x80070002))]));
}

internal sealed class StorageImmediateDispatcher : IAgentSandboxDispatcher
{
    public int Calls { get; private set; }

    public bool TryEnqueue(Action action)
    {
        Calls++;
        action();
        return true;
    }
}

internal sealed class StorageRecordingConfirmation : IRetainedStorageConfirmation
{
    public bool Accept { get; set; }
    public Func<ConsentContent, CancellationToken, Task<bool>>? Action { get; set; }
    public Exception? Failure { get; set; }
    public List<ConsentContent> Contents { get; } = [];
    public int Calls => Contents.Count;
    public ConsentContent? Content => Contents.LastOrDefault();

    public Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token)
    {
        Contents.Add(content);
        if (Failure is not null)
            return Task.FromException<bool>(Failure);
        return Action is not null ? Action(content, token) : Task.FromResult(Accept);
    }
}

// Disks for the compaction tests. The source says where the disks are without touching a file, and the compactor records
// what it was asked to compact and answers as a test says.
internal sealed class StorageFakeDiskSource : IDiskCompactionSource
{
    public static readonly DateTimeOffset Used = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    public DiskCompactionDiskLookup Session { get; set; } = new(DiskCompactionRefusal.None,
        new(DiskCompactionTarget.ForSession, @"C:\fake\session\storage\storage.vhdx", 1, 100, 5_000_000, Used, "PodWin"),
        null);
    public string? SandboxFolder { get; set; } = @"C:\fake\sandboxes";
    public int SessionCalls { get; private set; }

    public DiskCompactionDiskLookup FindSessionDisk(CancellationToken token)
    {
        SessionCalls++;
        token.ThrowIfCancellationRequested();
        return Session;
    }

    public string? SandboxDiskPath(Guid sandboxId) =>
        SandboxFolder is null ? null : Path.Combine(SandboxFolder, sandboxId.ToString("N"), "storage", "storage.vhdx");
}

internal sealed class StorageFakeCompactor : IVirtualDiskCompactor
{
    public VirtualDiskCompactionResult Result { get; set; } =
        new(VirtualDiskCompactionOutcome.Completed, DiskCompactionRefusal.None, 5_000_000, 3_000_000, null);
    public Func<DiskCompactionDisk, IProgress<int>?, CancellationToken, Task<VirtualDiskCompactionResult>>? Action { get; set; }
    public List<DiskCompactionDisk> Disks { get; } = [];

    public Task<VirtualDiskCompactionResult> CompactAsync(
        DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token)
    {
        Disks.Add(disk);
        return Action is null ? Task.FromResult(Result) : Action(disk, percent, token);
    }
}

internal sealed class StorageImmediateProgress(Action<int> report) : IProgress<int>
{
    public void Report(int value) => report(value);
}

// A limit on every wait of the storage tests. A regression that keeps an operation from ending fails the test with a timeout,
// and a hosted runner isn't held until the job's own limit.
internal static class StorageTestWait
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static Task Within(this Task task) => task.WaitAsync(Limit);

    public static Task<T> Within<T>(this Task<T> task) => task.WaitAsync(Limit);

    // Waits for a state, not for a call that was counted in the middle of an operation: the continuation after that call may
    // not have run yet.
    public static async Task UntilAsync(Func<bool> state, string what)
    {
        using var timeout = new CancellationTokenSource(Limit);
        try
        {
            while (!state())
                await Task.Delay(10, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"Waited {Limit.TotalSeconds:0} seconds for: {what}.");
        }
    }
}

internal static class StorageEntries
{
    public static readonly DateTimeOffset Used = new(2026, 11, 20, 15, 30, 0, TimeSpan.Zero);

    public static Guid Id(int number) => Guid.Parse($"{number:x8}-0000-4000-8000-{number:D12}");

    // A removable sandbox keeps a record, a disk and a swap file; the disk holds what is left of the size.
    public static RetainedSandboxStorageEntry Removable(
        Guid id, long bytes = 8192, DateTimeOffset? lastUsed = null, bool partial = false)
    {
        var used = lastUsed ?? Used;
        ImmutableArray<RetainedSandboxStorageObject> objects =
        [
            new(@"storage\storage.vhdx", false, 1, 10, Math.Max(0, bytes - 4096), used),
            new("storage", true, 1, 11, 0, used),
            new("owner-v2.json", false, 1, 12, Math.Min(4096, bytes), used),
            new("", true, 1, 13, 0, used)
        ];
        return new(id, partial ? RetainedSandboxStorageState.PartiallyRemoved : RetainedSandboxStorageState.Removable,
            RetainedSandboxStorageIssue.None, objects, null);
    }

    public static RetainedSandboxStorageEntry Other(
        Guid id, RetainedSandboxStorageState state,
        RetainedSandboxStorageIssue issue = RetainedSandboxStorageIssue.None, int? errorCode = null) =>
        new(id, state, issue, [], errorCode);
}
