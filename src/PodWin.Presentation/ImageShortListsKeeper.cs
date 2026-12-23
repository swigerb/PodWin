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
/// the person asks for a new list, and a failed save never undoes a change: the lists stay until PodWin closes.
/// </summary>
public sealed class ImageShortListsKeeper(IImageShortListsStore store, TimeProvider? timeProvider = null) : IDisposable
{
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim reading = new(1, 1);
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly Lock gate = new();
    private ImageShortLists lists = ImageShortLists.Empty;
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
        if (Change(current => current.CanPin ? current.Pin(reference) : current))
            await RequestSave().ConfigureAwait(false);
    }

    public async Task UnpinAsync(string reference, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        if (Change(current => current.Unpin(reference)))
            await RequestSave().ConfigureAwait(false);
    }

    /// <summary>A pull that WSLc reported as finished goes first in the recent list. A reference that fails the pull validator is never listed.</summary>
    public async Task RecordPulledAsync(string reference, CancellationToken cancellationToken)
    {
        if (!ImageReferenceValidator.IsValid(reference))
            return;
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (Change(current => current.AddRecent(reference, now)))
            await RequestSave().ConfigureAwait(false);
    }

    public async Task AllowLookupAsync(string host, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        if (Change(current => current.AllowLookup(host)))
            await RequestSave().ConfigureAwait(false);
    }

    public async Task RevokeLookupAsync(string host, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        if (Change(current => current.RevokeLookup(host)))
            await RequestSave().ConfigureAwait(false);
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
                else if (notice == ImageShortListsNotice.SaveFailed)
                    notice = ImageShortListsNotice.None;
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
