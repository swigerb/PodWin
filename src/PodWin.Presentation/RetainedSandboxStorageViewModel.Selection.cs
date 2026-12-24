using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// Selecting retained sandboxes and removing several of them after one review. A sandbox can be selected only after the
/// checks of the removal of one sandbox passed for it (ownership, nothing is using it, WSLc no longer lists it). The
/// removal itself is the removal of one sandbox, run once for each selected sandbox after the one review.
/// </summary>
public sealed partial class RetainedSandboxStorageViewModel
{
    private CancellationTokenSource? batchRequest;
    private CancellationTokenSource? batchItemRequest;
    private RetainedSandboxStorageItemViewModel? batchItem;
    private BatchPhase batchPhase;
    private volatile bool stopAfterCurrent;

    /// <summary>
    /// Raised when a check of a selection ends: with the sandbox that was ticked, or with <see cref="Guid.Empty"/> after
    /// Select all. The page puts the keyboard focus back, because the check turns the check boxes off while it runs.
    /// </summary>
    public event Action<Guid>? SelectionEnded;

    /// <summary>One line for every selected sandbox of the last removal: what happened to it, or why it was left out.</summary>
    public ObservableCollection<RetainedBatchResultViewModel> BatchResults { get; } = [];

    [ObservableProperty]
    public partial string SelectionText { get; private set; } = "";

    /// <summary>What a running removal does now: checking, which sandbox is next, or that it stops.</summary>
    [ObservableProperty]
    public partial string BatchStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsBatchRunning { get; private set; }

    public bool HasSelectionText => SelectionText.Length > 0;
    public bool HasBatchStatus => BatchStatus.Length > 0;
    public bool HasBatchResults => BatchResults.Count > 0;
    public int SelectedCount => Items.Count(item => item.IsSelected);
    public bool HasSelection => SelectedCount > 0;

    /// <summary>The one line that says what Remove selected does. It stays under the button, as under Remove retained data.</summary>
    public string RemoveSelectedTag => strings.GetString("RetainedSandboxRemoveTag");

    partial void OnSelectionTextChanged(string value) => OnPropertyChanged(nameof(HasSelectionText));
    partial void OnBatchStatusChanged(string value) => OnPropertyChanged(nameof(HasBatchStatus));
    partial void OnIsBatchRunningChanged(bool value) => NotifySelectionCommands();

    private bool CanSelectAll() => IsAvailable && !IsBlocked && !disposed && Items.Any(item => item.CanRemove);

    [RelayCommand(CanExecute = nameof(CanSelectAll))]
    public async Task SelectAllAsync()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsBlocked) return;
        var candidates = Items.Where(item => item.CanRemove).ToArray();
        if (candidates.Length == 0) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        SetBusy(true);
        foreach (var item in candidates) item.SetPhase(RetainedSandboxRemovalPhase.Checking);
        try
        {
            var checks = await service.CheckRemovalsAsync([.. candidates.Select(item => item.Id)], request.Token);
            foreach (var item in Items.Where(item => !item.CanRemove)) item.ApplySelection(false, "");
            for (var index = 0; index < candidates.Length; index++)
                ApplyCheck(candidates[index], checks[index]);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            foreach (var item in candidates) item.ApplySelection(false, "");
        }
        catch (Exception ex) when (!disposed)
        {
            foreach (var item in candidates)
                item.ApplySelection(false, Format("RetainedSandboxCheckFailed", item.ShortIdText, ex.HResult));
        }
        finally
        {
            foreach (var item in candidates) item.SetPhase(null);
            if (!disposed)
            {
                SetBusy(false);
                SelectionChanged(Items.Count - SelectedCount);
                SelectionEnded?.Invoke(Guid.Empty);
            }
        }
    }

    private bool CanClearSelection() => !IsBlocked && HasSelection;

    [RelayCommand(CanExecute = nameof(CanClearSelection))]
    public void ClearSelection()
    {
        foreach (var item in Items) item.ApplySelection(false, "");
        SelectionChanged(0);
    }

    // Ticking one box runs the checks for that sandbox; unticking needs none.
    internal async Task SetSelectionAsync(RetainedSandboxStorageItemViewModel item, bool selected)
    {
        if (disposed) return;
        if (IsBlocked || !item.CanRemove)
        {
            item.ApplySelection(item.IsSelected, item.SelectionNote);
            return;
        }
        if (!selected)
        {
            item.ApplySelection(false, "");
            SelectionChanged(0);
            return;
        }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        SetBusy(true);
        item.SetPhase(RetainedSandboxRemovalPhase.Checking);
        try
        {
            var checks = await service.CheckRemovalsAsync([item.Id], request.Token);
            ApplyCheck(item, checks[0]);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            item.ApplySelection(false, "");
        }
        catch (Exception ex) when (!disposed)
        {
            item.ApplySelection(false, Format("RetainedSandboxCheckFailed", item.ShortIdText, ex.HResult));
        }
        finally
        {
            item.SetPhase(null);
            if (!disposed)
            {
                SetBusy(false);
                SelectionChanged(0);
                SelectionEnded?.Invoke(item.Id);
            }
        }
    }

    // A sandbox is selected only when every check passed. Otherwise it stays unselected, and the reason stays beside it.
    private void ApplyCheck(RetainedSandboxStorageItemViewModel item, RetainedSandboxRemovalCheck check)
    {
        if (check.Refusal == RetainedSandboxRemovalRefusal.None && check.Entry is not null)
        {
            item.ApplySelection(true, "");
            return;
        }
        item.ApplySelection(false,
            RetainedSandboxStorageText.Refusal(strings, item.Id, check.Refusal, check.ErrorCode).Text);
    }

    internal void SelectionChanged(int leftOut)
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        SelectionText = RetainedSandboxBatchText.Selection(strings, SelectedCount, leftOut);
        NotifySelectionCommands();
    }

    private void NotifySelectionCommands()
    {
        SelectAllCommand.NotifyCanExecuteChanged();
        ClearSelectionCommand.NotifyCanExecuteChanged();
        RemoveSelectedCommand.NotifyCanExecuteChanged();
        CancelBatchCommand.NotifyCanExecuteChanged();
    }

    private bool CanRemoveSelected() => IsAvailable && !IsBlocked && !disposed && HasSelection;

    /// <summary>
    /// Checks every selected sandbox again, opens one review for those that pass, and then removes them one after the
    /// other. The removal of one sandbox checks again, right before it deletes anything, so a sandbox that changed after
    /// the review is refused alone and the others go on. Each sandbox has its own result.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
    public async Task RemoveSelectedAsync()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsBlocked) return;
        var selected = Items.Where(item => item.IsSelected && item.CanRemove).ToArray();
        if (selected.Length == 0) return;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        batchRequest = request; batchItemRequest = null; batchItem = null;
        stopAfterCurrent = false; batchPhase = BatchPhase.Checking;
        ClearBatchResults();
        SetNotice("", RetainedStorageNoticeKind.None, NoticeOrigin.None);
        SetBusy(true);
        IsBatchRunning = true;
        BatchStatus = strings.GetString("RetainedSandboxBatchChecking");
        List<RetainedSandboxRemovalResult> results = [];
        try
        {
            ImmutableArray<RetainedSandboxRemovalCheck> checks;
            foreach (var item in selected) item.SetPhase(RetainedSandboxRemovalPhase.Checking);
            try { checks = await service.CheckRemovalsAsync([.. selected.Select(item => item.Id)], request.Token); }
            finally { foreach (var item in selected) item.SetPhase(null); }

            List<(RetainedSandboxStorageItemViewModel Item, RetainedSandboxStorageEntry Entry)> ready = [];
            for (var index = 0; index < selected.Length; index++)
            {
                var check = checks[index];
                if (check.Refusal == RetainedSandboxRemovalRefusal.None && check.Entry is not null)
                {
                    ready.Add((selected[index], check.Entry));
                    continue;
                }
                var refused = RetainedSandboxStorageText.Refusal(strings, selected[index].Id, check.Refusal, check.ErrorCode);
                selected[index].ApplySelection(false, "");
                AddResult(selected[index].Id, refused.Text, refused.Kind);
            }
            SelectionChanged(0);
            if (ready.Count == 0)
            {
                SetNotice(strings.GetString("RetainedSandboxBatchNothingToRemove"),
                    RetainedStorageNoticeKind.Warning, NoticeOrigin.Operation);
                return;
            }

            batchPhase = BatchPhase.Reviewing;
            BatchStatus = "";
            if (confirmation is null || !await confirmation.ConfirmAsync(
                RetainedSandboxBatchText.Review(strings, channel, [.. ready.Select(pair => pair.Entry)], clock),
                request.Token))
            {
                SetNotice(strings.GetString("RetainedSandboxResultCanceled"),
                    RetainedStorageNoticeKind.Informational, NoticeOrigin.Operation);
                return;
            }

            batchPhase = BatchPhase.Removing;
            for (var index = 0; index < ready.Count; index++)
            {
                if (stopAfterCurrent || request.IsCancellationRequested)
                {
                    for (var rest = index; rest < ready.Count; rest++)
                        AddResult(ready[rest].Item.Id, RetainedSandboxBatchText.Skipped(strings, ready[rest].Item.Id),
                            RetainedStorageNoticeKind.Informational);
                    break;
                }
                if (!stopAfterCurrent)
                    BatchStatus = RetainedSandboxBatchText.Progress(strings, index + 1, ready.Count);
                results.Add(await RemoveOneOfBatchAsync(ready[index].Item, ready[index].Entry, request.Token));
            }
            var summary = RetainedSandboxBatchText.Summary(strings, selected.Length, results);
            SetNotice(summary.Text, summary.Kind, NoticeOrigin.Operation);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!disposed)
            {
                var summary = results.Count > 0
                    ? RetainedSandboxBatchText.Summary(strings, selected.Length, results)
                    : (strings.GetString("RetainedSandboxResultCanceled"), RetainedStorageNoticeKind.Informational);
                SetNotice(summary.Item1, summary.Item2, NoticeOrigin.Operation);
            }
        }
        catch (Exception ex) when (!disposed)
        {
            SetNotice(Format("RetainedSandboxBatchFailed", ex.HResult), RetainedStorageNoticeKind.Error, NoticeOrigin.Operation);
        }
        finally
        {
            try
            {
                if (!disposed)
                {
                    try { await RefreshCoreAsync(false, lifetime.Token); }
                    catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                }
            }
            finally
            {
                batchRequest = null; batchItemRequest = null; batchItem = null; batchPhase = BatchPhase.None;
                if (!disposed)
                {
                    foreach (var item in selected) item.SetPhase(null);
                    BatchStatus = "";
                    IsBatchRunning = false;
                    SetBusy(false);
                    SelectionChanged(0);
                    OperationEnded?.Invoke(Guid.Empty);
                }
            }
        }
    }

    // One sandbox of the batch: its own cancel source, its own phase text and its own result line.
    private async Task<RetainedSandboxRemovalResult> RemoveOneOfBatchAsync(
        RetainedSandboxStorageItemViewModel item, RetainedSandboxStorageEntry entry, CancellationToken token)
    {
        using var itemRequest = CancellationTokenSource.CreateLinkedTokenSource(token);
        batchItem = item; batchItemRequest = itemRequest;
        var removing = false;
        var progress = new InlineProgress(phase =>
        {
            if (phase == RetainedSandboxRemovalPhase.Removing) Volatile.Write(ref removing, true);
            dispatcher.TryEnqueue(() => item.SetPhase(phase));
        });
        item.SetPhase(RetainedSandboxRemovalPhase.Checking);
        RetainedSandboxRemovalResult result;
        try
        {
            result = await service.RemoveConfirmedAsync(entry, entry, progress, itemRequest.Token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (!disposed)
        {
            result = new(item.Id, Volatile.Read(ref removing)
                ? RetainedSandboxRemovalOutcome.Incomplete : RetainedSandboxRemovalOutcome.Failed,
                RetainedSandboxRemovalRefusal.None, 0, null, ex.HResult);
        }
        finally
        {
            batchItem = null; batchItemRequest = null;
            item.SetPhase(null);
        }
        var line = result.Outcome == RetainedSandboxRemovalOutcome.Canceled
            ? (RetainedSandboxBatchText.Skipped(strings, item.Id), RetainedStorageNoticeKind.Informational)
            : RetainedSandboxStorageText.Notice(strings, result);
        AddResult(item.Id, line.Item1, line.Item2);
        // Whatever happened, a person decides again after reading the result.
        item.ApplySelection(false, "");
        return result;
    }

    private bool CanCancelBatch() => IsBatchRunning && !stopAfterCurrent && batchPhase != BatchPhase.Reviewing;

    /// <summary>
    /// Before the review it ends the checks. While sandboxes are removed it stops after the one that is being removed, and
    /// ends that one too when it is still checking. Deleting can't be interrupted, so a sandbox that is deleting finishes.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancelBatch))]
    public void CancelBatch()
    {
        if (!CanCancelBatch()) return;
        if (batchPhase == BatchPhase.Checking)
        {
            stopAfterCurrent = true;
            CancelSafely(batchRequest);
        }
        else
        {
            stopAfterCurrent = true;
            BatchStatus = strings.GetString("RetainedSandboxBatchStopping");
            if (batchItem is { IsCancelable: true }) CancelSafely(batchItemRequest);
        }
        CancelBatchCommand.NotifyCanExecuteChanged();
    }

    private static void CancelSafely(CancellationTokenSource? source)
    {
        try { source?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void AddResult(Guid id, string text, RetainedStorageNoticeKind kind)
    {
        BatchResults.Add(new(id, text, kind));
        OnPropertyChanged(nameof(HasBatchResults));
    }

    private void ClearBatchResults()
    {
        if (BatchResults.Count == 0) return;
        BatchResults.Clear();
        OnPropertyChanged(nameof(HasBatchResults));
    }

    private enum BatchPhase { None, Checking, Reviewing, Removing }
}

public sealed partial class RetainedSandboxStorageItemViewModel
{
    /// <summary>True after the checks passed for this sandbox. Only a sandbox that PodWin offers to remove can be selected.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; private set; }

    /// <summary>Why the last attempt to select this sandbox failed. Empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectionNote))]
    public partial string SelectionNote { get; private set; } = "";

    public bool HasSelectionNote => SelectionNote.Length > 0;
    public bool CanSelect => CanRemove && !parent.IsBlocked;
    public string SelectName => Format("RetainedSandboxSelectName", IdText);

    /// <summary>The check box was ticked or cleared. Ticking runs the checks first, and a failed check clears the box again.</summary>
    internal Task RequestSelectionAsync(bool selected) => parent.SetSelectionAsync(this, selected);

    // Always announces the value, so that a check box that toggled itself shows what is true again.
    internal void ApplySelection(bool selected, string note)
    {
        IsSelected = selected;
        SelectionNote = note;
        OnPropertyChanged(nameof(IsSelected));
    }

    // A sandbox that PodWin no longer offers to remove is no longer selected, and an old reason would be stale.
    private void ReconcileSelection()
    {
        var wasSelected = IsSelected;
        if (!CanRemove) IsSelected = false;
        SelectionNote = "";
        if (wasSelected && !IsSelected) parent.SelectionChanged(0);
    }

    public static string SelectAutomationId(Guid id) => "RetainedSandboxSelect_" + id.ToString("N");
    public static string SelectionNoteAutomationId(Guid id) => "RetainedSandboxSelectionNote_" + id.ToString("N");
}

/// <summary>One line of the results of removing several sandboxes.</summary>
public sealed class RetainedBatchResultViewModel(Guid id, string text, RetainedStorageNoticeKind kind)
{
    public Guid Id { get; } = id;
    public string Text { get; } = text;
    public RetainedStorageNoticeKind Kind { get; } = kind;
    public string ResultAutomationId => AutomationId(Id);
    public static string AutomationId(Guid id) => "RetainedBatchResult_" + id.ToString("N");
}
