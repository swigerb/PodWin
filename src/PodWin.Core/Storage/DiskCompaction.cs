namespace PodWin.Core;

public enum DiskCompactionTargetKind { Session, Sandbox }

/// <summary>The disk of the PodWin session, or the disk of one retained sandbox.</summary>
public sealed record DiskCompactionTarget(DiskCompactionTargetKind Kind, Guid? SandboxId = null)
{
    public static DiskCompactionTarget ForSession { get; } = new(DiskCompactionTargetKind.Session);

    public static DiskCompactionTarget ForSandbox(Guid sandboxId) => new(DiskCompactionTargetKind.Sandbox, sandboxId);
}

/// <summary>Why PodWin does not compact a disk. Every refusal leaves the disk as it is.</summary>
public enum DiskCompactionRefusal
{
    None,

    /// <summary>Compaction is off on this PC. <see cref="DiskCompactionAvailability"/> says why.</summary>
    NotQualified,

    /// <summary>PodWin holds the session, or holds what an attempt to open it left, until PodWin closes.</summary>
    SessionHeld,

    /// <summary>The sandbox is active in this launch.</summary>
    Live,

    /// <summary>Something has the disk open, or PodWin is already compacting.</summary>
    InUse,

    /// <summary>WSLc still lists a session that uses the disk.</summary>
    Registered,

    /// <summary>PodWin could not ask WSLc, or could not tell what it lists.</summary>
    RegistrationUnknown,

    /// <summary>The session or the sandbox is not on this PC.</summary>
    NotFound,

    /// <summary>There is no disk to compact.</summary>
    NoDisk,

    /// <summary>PodWin could not prove that the data is its own, or found a link.</summary>
    Unverifiable,

    /// <summary>Windows refused or failed a read. The error code says which.</summary>
    Unreadable,

    /// <summary>PodWin's storage folder is unavailable on this launch.</summary>
    StorageUnavailable,

    /// <summary>The disk is not the one that PodWin showed for review.</summary>
    Changed
}

/// <summary>The disk that a compaction would work on, as PodWin verified it for the review.</summary>
/// <param name="Path">The file that Windows is asked to compact. It is never shown.</param>
/// <param name="VolumeSerial">With <paramref name="FileIndex"/>, which file this is. The compaction checks it again.</param>
/// <param name="AllocatedBytes">The size on disk of the file.</param>
/// <param name="RegisteredName">The name under which WSLc would list a session that uses this disk.</param>
public sealed record DiskCompactionDisk(
    DiskCompactionTarget Target, string Path, uint VolumeSerial, ulong FileIndex, long AllocatedBytes,
    DateTimeOffset? LastUsed, string RegisteredName);

/// <summary>The result of the checks before a compaction. The review shows <see cref="Disk"/> when there is no refusal.</summary>
public sealed record DiskCompactionReview(
    DiskCompactionTarget Target, DiskCompactionRefusal Refusal, int? ErrorCode, DiskCompactionDisk? Disk)
{
    public bool IsReady => Refusal == DiskCompactionRefusal.None && Disk is not null;
}

public enum DiskCompactionOutcome
{
    Freed, NothingFreed, Canceled, Refused, Failed,

    /// <summary>
    /// Windows couldn't report how far the compaction was, so PodWin couldn't tell whether it finished. The disk keeps its
    /// data, and the sizes say nothing.
    /// </summary>
    Unknown
}

/// <summary>
/// What a compaction did. The sizes are the size on disk of the disk file right before and right after. Nothing in the disk
/// is deleted by any outcome, and the disk opens as before.
/// </summary>
public sealed record DiskCompactionResult(
    DiskCompactionOutcome Outcome, DiskCompactionRefusal Refusal, long BytesBefore, long BytesAfter, int? ErrorCode)
{
    public long BytesFreed => Math.Max(0, BytesBefore - BytesAfter);
}

public sealed record DiskCompactionDiskLookup(DiskCompactionRefusal Refusal, DiskCompactionDisk? Disk, int? ErrorCode);

/// <summary>Finds the disks that a compaction could work on. It reads attributes only and opens no virtual disk.</summary>
public interface IDiskCompactionSource
{
    /// <summary>The disk of the PodWin session, verified as PodWin's, or why it is not offered.</summary>
    DiskCompactionDiskLookup FindSessionDisk(CancellationToken token);

    /// <summary>
    /// The file of a retained sandbox's disk. The caller has already verified the sandbox with the checks of its removal and
    /// has its identity from them. Null when the storage is unavailable.
    /// </summary>
    string? SandboxDiskPath(Guid sandboxId);
}

public enum VirtualDiskCompactionOutcome
{
    Completed, Canceled, Refused, Failed,

    /// <summary>The operation's progress couldn't be read, so how it ends is not known. The sizes say nothing.</summary>
    Unknown
}

public sealed record VirtualDiskCompactionResult(
    VirtualDiskCompactionOutcome Outcome, DiskCompactionRefusal Refusal, long BytesBefore, long BytesAfter, int? ErrorCode);

/// <summary>
/// Asks Windows to compact one disk. <see cref="VirtualDiskCompactor"/> is the only class in PodWin that calls
/// CompactVirtualDisk, and nothing in the MCP server reaches it.
/// </summary>
public interface IVirtualDiskCompactor
{
    /// <summary>
    /// Compacts the disk. It reports the percentage that Windows reports and ends the compaction when <paramref name="token"/>
    /// is canceled. It never throws for a failure of the disk or of Windows: the result says what happened.
    /// </summary>
    Task<VirtualDiskCompactionResult> CompactAsync(
        DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token);
}

/// <summary>
/// Checks that a disk may be compacted and runs the compaction. The checks are the ones of the removal of retained data
/// (PodWin created the data, nothing uses it, WSLc no longer lists the sandbox), and for the PodWin session that PodWin
/// itself holds nothing. They run for the review and again right before the call. Nothing here deletes anything.
/// </summary>
public sealed class DiskCompactionService(
    DiskCompactionAvailability availability, RetainedSandboxStorageService sandboxes, IDiskCompactionSource source,
    IVirtualDiskCompactor compactor, WslcClient discovery, IRuntimePrerequisites prerequisites,
    Func<bool> holdsSession)
{
    private int running;

    public DiskCompactionAvailability Availability => availability;

    /// <summary>Runs every check and, when they pass, describes the disk for the review.</summary>
    public async Task<DiskCompactionReview> ReviewAsync(DiskCompactionTarget target, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!availability.IsOn)
            return new(target, DiskCompactionRefusal.NotQualified, null, null);
        return await CheckAsync(target, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the disk again, compares it with the one that the person reviewed, and compacts it. A disk that is not the
    /// reviewed one is refused. Canceling ends the compaction through Windows, and the disk stays as it was.
    /// </summary>
    public async Task<DiskCompactionResult> CompactAsync(
        DiskCompactionReview confirmed, IProgress<int>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        if (!confirmed.IsReady)
            throw new InvalidOperationException("Explicit consent for a disk that passed the checks is required.");
        var reviewed = confirmed.Disk!;
        if (!availability.IsOn)
            return Refused(DiskCompactionRefusal.NotQualified, null, reviewed.AllocatedBytes);
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
            return Refused(DiskCompactionRefusal.InUse, null, reviewed.AllocatedBytes);
        try
        {
            token.ThrowIfCancellationRequested();
            var fresh = await CheckAsync(confirmed.Target, token).ConfigureAwait(false);
            if (!fresh.IsReady)
                return Refused(fresh.Refusal, fresh.ErrorCode, reviewed.AllocatedBytes);
            if (!SameDisk(fresh.Disk!, reviewed))
                return Refused(DiskCompactionRefusal.Changed, null, reviewed.AllocatedBytes);
            token.ThrowIfCancellationRequested();
            var native = await compactor.CompactAsync(fresh.Disk!, progress, token).ConfigureAwait(false);
            return native.Outcome switch
            {
                VirtualDiskCompactionOutcome.Completed => new(
                    native.BytesAfter < native.BytesBefore ? DiskCompactionOutcome.Freed : DiskCompactionOutcome.NothingFreed,
                    DiskCompactionRefusal.None, native.BytesBefore, native.BytesAfter, null),
                VirtualDiskCompactionOutcome.Canceled => new(
                    DiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, native.BytesBefore, native.BytesAfter, null),
                VirtualDiskCompactionOutcome.Refused => new(
                    DiskCompactionOutcome.Refused, native.Refusal, native.BytesBefore, native.BytesAfter, native.ErrorCode),
                VirtualDiskCompactionOutcome.Unknown => new(
                    DiskCompactionOutcome.Unknown, DiskCompactionRefusal.None, native.BytesBefore, native.BytesBefore, null),
                _ => new(DiskCompactionOutcome.Failed, DiskCompactionRefusal.None, native.BytesBefore, native.BytesAfter,
                    native.ErrorCode)
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(DiskCompactionOutcome.Canceled, DiskCompactionRefusal.None,
                reviewed.AllocatedBytes, reviewed.AllocatedBytes, null);
        }
        finally { Volatile.Write(ref running, 0); }
    }

    private async Task<DiskCompactionReview> CheckAsync(DiskCompactionTarget target, CancellationToken token)
    {
        try
        {
            return target.Kind == DiskCompactionTargetKind.Session
                ? await CheckSessionAsync(target, token).ConfigureAwait(false)
                : await CheckSandboxAsync(target, target.SandboxId ?? Guid.Empty, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new(target, DiskCompactionRefusal.Unreadable, ex.HResult, null); }
    }

    private async Task<DiskCompactionReview> CheckSessionAsync(DiskCompactionTarget target, CancellationToken token)
    {
        if (holdsSession())
            return new(target, DiskCompactionRefusal.SessionHeld, null, null);
        var found = await Task.Run(() => source.FindSessionDisk(token), CancellationToken.None).ConfigureAwait(false);
        if (found.Refusal != DiskCompactionRefusal.None || found.Disk is null)
            return new(target, found.Refusal == DiskCompactionRefusal.None ? DiskCompactionRefusal.NoDisk : found.Refusal,
                found.ErrorCode, null);
        var registered = (await RegisteredSessionNames.ReadAsync(prerequisites, discovery, token).ConfigureAwait(false))
            .Check(found.Disk.RegisteredName);
        return registered.Refusal == RetainedSandboxRemovalRefusal.None
            ? new(target, DiskCompactionRefusal.None, null, found.Disk with { Target = target })
            : new(target, Map(registered.Refusal), registered.ErrorCode, null);
    }

    private async Task<DiskCompactionReview> CheckSandboxAsync(
        DiskCompactionTarget target, Guid sandboxId, CancellationToken token)
    {
        var check = await sandboxes.CheckRemovalAsync(sandboxId, token).ConfigureAwait(false);
        if (check.Refusal != RetainedSandboxRemovalRefusal.None || check.Entry is null)
            return new(target, Map(check.Refusal), check.ErrorCode, null);
        var entry = check.Entry;
        // A sandbox that was partly removed has lost something, so PodWin has nothing to work on but the removal.
        if (entry.State != RetainedSandboxStorageState.Removable)
            return new(target, DiskCompactionRefusal.Unverifiable, null, null);
        var disk = entry.Objects.FirstOrDefault(item =>
            !item.IsDirectory && item.RelativePath.Equals(@"storage\storage.vhdx", StringComparison.Ordinal));
        if (disk is null)
            return new(target, DiskCompactionRefusal.NoDisk, null, null);
        var path = source.SandboxDiskPath(sandboxId);
        if (string.IsNullOrEmpty(path))
            return new(target, DiskCompactionRefusal.StorageUnavailable, null, null);
        return new(target, DiskCompactionRefusal.None, null, new(
            target, path, disk.VolumeSerialNumber, disk.FileIndex, disk.AllocatedBytes, disk.LastWriteTime,
            sandboxId.ToString("N")));
    }

    private static bool SameDisk(DiskCompactionDisk fresh, DiskCompactionDisk reviewed) =>
        string.Equals(fresh.Path, reviewed.Path, StringComparison.OrdinalIgnoreCase) &&
        fresh.VolumeSerial == reviewed.VolumeSerial && fresh.FileIndex == reviewed.FileIndex;

    private static DiskCompactionResult Refused(DiskCompactionRefusal refusal, int? errorCode, long bytes) =>
        new(DiskCompactionOutcome.Refused, refusal, bytes, bytes, errorCode);

    private static DiskCompactionRefusal Map(RetainedSandboxRemovalRefusal refusal) => refusal switch
    {
        RetainedSandboxRemovalRefusal.None => DiskCompactionRefusal.None,
        RetainedSandboxRemovalRefusal.StorageUnavailable => DiskCompactionRefusal.StorageUnavailable,
        RetainedSandboxRemovalRefusal.NotFound => DiskCompactionRefusal.NotFound,
        RetainedSandboxRemovalRefusal.Live => DiskCompactionRefusal.Live,
        RetainedSandboxRemovalRefusal.InUse => DiskCompactionRefusal.InUse,
        RetainedSandboxRemovalRefusal.Unverifiable => DiskCompactionRefusal.Unverifiable,
        RetainedSandboxRemovalRefusal.Changed => DiskCompactionRefusal.Changed,
        RetainedSandboxRemovalRefusal.Registered => DiskCompactionRefusal.Registered,
        RetainedSandboxRemovalRefusal.RegistrationUnknown => DiskCompactionRefusal.RegistrationUnknown,
        _ => DiskCompactionRefusal.Unreadable
    };
}
