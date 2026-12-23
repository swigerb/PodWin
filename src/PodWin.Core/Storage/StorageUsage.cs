using System.Collections.Immutable;

namespace PodWin.Core;

public enum StorageItemKind { Session, Sandbox }

/// <summary>
/// How far one owned folder could be read. Only <see cref="Measured"/> carries a size, so a folder that can't be read is
/// never shown as zero.
/// </summary>
public enum StorageItemState
{
    /// <summary>Every file of the folder was read. A size is known.</summary>
    Measured,

    /// <summary>The folder doesn't exist. Nothing is stored there.</summary>
    NotPresent,

    /// <summary>The storage root is unavailable on this launch, so nothing could be looked at.</summary>
    Unavailable,

    /// <summary>Another program has the data open, so its size can't be read.</summary>
    InUse,

    /// <summary>The folder holds something that PodWin didn't create, or a link. <see cref="StorageItem.Issue"/> says what.</summary>
    Unverifiable,

    /// <summary>Windows refused or failed a read. <see cref="StorageItem.ErrorCode"/> is the HRESULT.</summary>
    Unreadable
}

/// <summary>
/// The size on disk of one owned folder: the PodWin session, or one retained sandbox.
/// </summary>
/// <param name="AllocatedBytes">The space on disk (allocated size) of every file in the folder. Null unless measured.</param>
/// <param name="MaximumBytes">
/// The largest size that the disk can grow to, when PodWin knows it from the session's own settings. PodWin never opens a
/// virtual disk to find out, so this is usually null.
/// </param>
/// <param name="LastUsed">The newest write time of any file. Null unless measured.</param>
/// <param name="IsPartial">A removal that didn't finish left only some of the files.</param>
public sealed record StorageItem(
    StorageItemKind Kind, Guid? SandboxId, StorageItemState State, RetainedSandboxStorageIssue Issue,
    long? AllocatedBytes, long? MaximumBytes, DateTimeOffset? LastUsed, int? ErrorCode, bool IsPartial = false)
{
    public bool IsMeasured => State == StorageItemState.Measured;

    /// <summary>The item holds nothing, or its size is unknown. Neither is a size.</summary>
    public bool HasSize => IsMeasured && AllocatedBytes.HasValue;

    public static StorageItem Failed(
        StorageItemKind kind, Guid? sandboxId, StorageItemState state,
        RetainedSandboxStorageIssue issue = RetainedSandboxStorageIssue.None, int? errorCode = null) =>
        new(kind, sandboxId, state, issue, null, null, null, errorCode);
}

/// <summary>One look at what the PodWin session and the retained sandboxes use.</summary>
/// <param name="SandboxStorageAvailable">False when PodWin's sandbox storage folder is unavailable on this launch.</param>
public sealed record StorageSnapshot(
    DateTimeOffset MeasuredAt, StorageItem Session, ImmutableArray<StorageItem> Sandboxes,
    bool SandboxStorageAvailable = true)
{
    public IEnumerable<StorageItem> Items => Sandboxes.IsDefault ? [Session] : Sandboxes.Insert(0, Session);

    /// <summary>The sum of every size that was read. It leaves out what couldn't be read.</summary>
    public long MeasuredBytes => Items.Where(item => item.HasSize).Sum(item => item.AllocatedBytes!.Value);

    /// <summary>How many items have no size because their folder couldn't be read or checked. A missing folder isn't one.</summary>
    public int UnmeasuredCount => Items.Count(item =>
        item.State is not (StorageItemState.Measured or StorageItemState.NotPresent));
}

/// <summary>Reads the size of the PodWin session's folder. It starts nothing and never opens a virtual disk.</summary>
public interface ISessionStorageMeter
{
    StorageItem MeasureSession(CancellationToken token);
}

/// <summary>
/// Measures the PodWin session and every retained sandbox. It reads file sizes only: no virtual machine starts, no virtual
/// disk opens, and nothing is written.
/// </summary>
public sealed class StorageInsightsService(
    ISessionStorageMeter session, RetainedSandboxStorageService sandboxes, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public async Task<StorageSnapshot> MeasureAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var sessionItem = await Task.Run(() => session.MeasureSession(token), CancellationToken.None)
            .ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!sandboxes.IsAvailable)
            return new(time.GetUtcNow(), sessionItem, [], SandboxStorageAvailable: false);
        var entries = await sandboxes.ListAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return new(time.GetUtcNow(), sessionItem, [.. entries.Select(Describe)]);
    }

    /// <summary>One retained sandbox as the Storage card shows it. The same entry drives the cleanup list.</summary>
    public static StorageItem Describe(RetainedSandboxStorageEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.State switch
        {
            RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved =>
                new(StorageItemKind.Sandbox, entry.SandboxId, StorageItemState.Measured, RetainedSandboxStorageIssue.None,
                    entry.AllocatedBytes, null, entry.LastUsed, null,
                    entry.State == RetainedSandboxStorageState.PartiallyRemoved),
            RetainedSandboxStorageState.InUse =>
                StorageItem.Failed(StorageItemKind.Sandbox, entry.SandboxId, StorageItemState.InUse),
            RetainedSandboxStorageState.Unverifiable =>
                StorageItem.Failed(StorageItemKind.Sandbox, entry.SandboxId, StorageItemState.Unverifiable, entry.Issue),
            _ => StorageItem.Failed(StorageItemKind.Sandbox, entry.SandboxId, StorageItemState.Unreadable,
                errorCode: entry.ErrorCode)
        };
    }
}
