using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>What the dialog has to say about the file of recent and pinned images.</summary>
public enum ImageShortListsNotice
{
    None,
    /// <summary>The file could not be read. PodWin leaves it as it is and saves nothing.</summary>
    Unreadable,
    /// <summary>The file is damaged. PodWin leaves it as it is and saves nothing.</summary>
    Damaged,
    /// <summary>A newer PodWin wrote the file. PodWin leaves it as it is and saves nothing.</summary>
    NewerVersion,
    /// <summary>The file could be read, but the last save failed. The lists stay until PodWin closes.</summary>
    SaveFailed,
    /// <summary>The person asked for a new list and PodWin could not replace the file.</summary>
    StartNewListFailed
}

/// <summary>
/// The one owner of the recent and pinned images and of the registries that the person allowed. It keeps them in memory,
/// changes them at once, and saves all of them through the store, one save at a time. A change made before the file was
/// read waits for that read, so it can't replace what the file holds. A file that could not be read is never written until
/// the person asks for a new list, and a failed save never undoes a change: the lists stay until PodWin closes. What the
/// file holds is known too (<see cref="OnDisk"/>). While a save runs, the file differs from the lists, and that is no failure.
/// Once a save failed (<see cref="Notice"/>), a screen can say that a change is not in the file, and the next thing the person
/// does saves it again, even when that changes nothing in memory. Closing PodWin gives a save that runs a moment to end
/// (<see cref="DisposeAsync"/>).
/// </summary>
public sealed class ImageShortListsKeeper(IImageShortListsStore store, TimeProvider? timeProvider = null) : IDisposable, IAsyncDisposable
{
    /// <summary>How long closing PodWin waits for a save that is running. It never waits longer, and it never fails.</summary>
    public static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(2);

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim reading = new(1, 1);
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly Lock gate = new();
    private ImageShortLists lists = ImageShortLists.Empty;
    private ImageShortLists onDisk = ImageShortLists.Empty;
    private ImageShortListsNotice notice;
    private bool canSave = true;
    private bool readCompleted;
    private bool unreadable;
    private bool dirty;
    private bool saving;
    private Task saves = Task.CompletedTask;

    /// <summary>Raised after any change of <see cref="Lists"/> or <see cref="Notice"/>, on whatever thread made it.</summary>
    public event EventHandler? Changed;

    public ImageShortLists Lists
    {
        get { lock (gate) return lists; }
    }

    /// <summary>
    /// What the file holds, as far as PodWin knows: what it read, or what the last save wrote. It is empty while the file can't
    /// be used. After a save failed it differs from <see cref="Lists"/>, which is what the person did.
    /// </summary>
    public ImageShortLists OnDisk
    {
        get { lock (gate) return onDisk; }
    }

    public ImageShortListsNotice Notice
    {
        get { lock (gate) return notice; }
    }

    /// <summary>False while the file is damaged, unreadable or newer: nothing is saved, and the lists are not the person's.</summary>
    public bool CanSave
    {
        get { lock (gate) return canSave; }
    }

    /// <summary>
    /// Reads the file the first time, and again while the last read failed, so that opening the dialog again tries again. A
    /// file that was read stays in memory, because the keeper is the only writer.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (gate)
            {
                if (readCompleted && !unreadable)
                    return;
            }
            var result = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
            lock (gate)
            {
                lists = result.Lists;
                onDisk = result.Lists;
                canSave = result.CanSave;
                unreadable = !result.CanSave;
                readCompleted = true;
                notice = NoticeFor(result);
            }
        }
        finally
        {
            reading.Release();
        }
        RaiseChanged();
    }

    public async Task PinAsync(string reference, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        await SaveAsync(Change(current => current.CanPin ? current.Pin(reference) : current)).ConfigureAwait(false);
    }

    public async Task UnpinAsync(string reference, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        await SaveAsync(Change(current => current.Unpin(reference))).ConfigureAwait(false);
    }

    /// <summary>A pull that WSLc reported as finished goes first in the recent list. A reference that fails the pull validator is never listed.</summary>
    public async Task RecordPulledAsync(string reference, CancellationToken cancellationToken)
    {
        if (!ImageReferenceValidator.IsValid(reference))
            return;
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        await SaveAsync(Change(current => current.AddRecent(reference, now))).ConfigureAwait(false);
    }

    public async Task AllowLookupAsync(string host, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        await SaveAsync(Change(current => current.AllowLookup(host))).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes a permission back. When an earlier save failed, asking again saves it, although nothing changes in memory: the
    /// file still allows the registry until a save succeeds.
    /// </summary>
    public async Task RevokeLookupAsync(string host, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        await SaveAsync(Change(current => current.RevokeLookup(host))).ConfigureAwait(false);
    }

    /// <summary>
    /// The explicit request of the person to replace a file that could not be read with an empty list. It forgets the pins,
    /// the recent images and the registries that the person allowed.
    /// </summary>
    public async Task StartNewListAsync(CancellationToken cancellationToken)
    {
        await writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await store.StartNewListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lock (gate)
                notice = ImageShortListsNotice.StartNewListFailed;
            RaiseChanged();
            return;
        }
        finally
        {
            writing.Release();
        }
        lock (gate)
        {
            lists = ImageShortLists.Empty;
            onDisk = ImageShortLists.Empty;
            canSave = true;
            unreadable = false;
            readCompleted = true;
            dirty = false;
            notice = ImageShortListsNotice.None;
        }
        RaiseChanged();
    }

    /// <summary>Completes when every save that was asked for so far has ended. For closing and for tests.</summary>
    public Task WhenSavedAsync()
    {
        lock (gate)
            return saves;
    }

    public void Dispose()
    {
        reading.Dispose();
        writing.Dispose();
    }

    /// <summary>
    /// Closing PodWin: a save that runs gets up to <see cref="ShutdownWait"/> to end, so what the person just did is in the file.
    /// It never waits longer, and whatever happens to that save, closing goes on.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await WhenSavedAsync().WaitAsync(ShutdownWait, time).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Too long, or a save that failed: the person's lists are still in memory, and the screen already said so.
        }
        Dispose();
    }

    // Applies a change in memory. Nothing changes, and nothing is saved, while the file can't be written.
    private bool Change(Func<ImageShortLists, ImageShortLists> change)
    {
        lock (gate)
        {
            if (!canSave)
                return false;
            var next = change(lists);
            if (Same(lists, next))
                return false;
            lists = next;
        }
        RaiseChanged();
        return true;
    }

    // What every action of the person ends with. A change is saved. A person who asks again after a save failed is asking for
    // that save too, so it is tried again whenever the file does not hold what the person sees and no save is running.
    private Task SaveAsync(bool changed)
    {
        lock (gate)
        {
            if (!canSave || !changed && (saving || Same(lists, onDisk)))
                return Task.CompletedTask;
        }
        return RequestSave();
    }

    // One worker saves at a time. A change that arrives while it saves marks the lists dirty, and the worker saves the latest
    // lists once more before it ends, so a burst of changes costs at most one more write.
    private Task RequestSave()
    {
        lock (gate)
        {
            dirty = true;
            if (!saving)
            {
                saving = true;
                saves = Task.Run(SaveWorkerAsync);
            }
            return saves;
        }
    }

    private async Task SaveWorkerAsync()
    {
        try
        {
            await SaveUntilCleanAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // PodWin closed while the save waited for its turn. Nobody is left to tell.
        }
    }

    private async Task SaveUntilCleanAsync()
    {
        while (true)
        {
            ImageShortLists snapshot;
            lock (gate)
            {
                if (!dirty || !canSave)
                {
                    dirty = false;
                    saving = false;
                    return;
                }
                dirty = false;
                snapshot = lists;
            }

            var failed = false;
            await writing.WaitAsync().ConfigureAwait(false);
            try
            {
                await store.SaveAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Whatever the store throws, the person's lists stay in memory and the dialog says that they are not saved.
                failed = true;
            }
            finally
            {
                writing.Release();
            }

            lock (gate)
            {
                if (failed)
                    notice = ImageShortListsNotice.SaveFailed;
                else
                {
                    onDisk = snapshot;
                    if (notice == ImageShortListsNotice.SaveFailed)
                        notice = ImageShortListsNotice.None;
                }
            }
            RaiseChanged();
        }
    }

    private static bool Same(ImageShortLists first, ImageShortLists second) =>
        ReferenceEquals(first, second) ||
        first.Recent.SequenceEqual(second.Recent) &&
        first.Pinned.SequenceEqual(second.Pinned) &&
        first.AllowedLookups.SequenceEqual(second.AllowedLookups);

    private static ImageShortListsNotice NoticeFor(ImageShortListsLoadResult result)
    {
        if (result.CanSave)
            return ImageShortListsNotice.None;
        if ((result.Notice & ImageShortListsLoadNotice.NewerVersion) != 0)
            return ImageShortListsNotice.NewerVersion;
        if ((result.Notice & ImageShortListsLoadNotice.Damaged) != 0)
            return ImageShortListsNotice.Damaged;
        return ImageShortListsNotice.Unreadable;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
