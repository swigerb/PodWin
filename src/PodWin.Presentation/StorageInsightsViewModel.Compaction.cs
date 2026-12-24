using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// Compacting a disk from the Storage card. A person asks for one disk at a time. PodWin checks that nothing holds it, shows
/// one review (Cancel is the default), runs the compaction off the UI thread with the progress that Windows reports, and
/// shows the size before and after. Compaction is off until it has been proven on a real PC, and the card says why. While it
/// runs, nothing else reads or changes storage, and Cancel asks Windows to end it. The disk never loses data.
/// </summary>
public sealed partial class StorageInsightsViewModel
{
    private IRetainedStorageConfirmation? confirmation;
    private CancellationTokenSource? compactionRequest;
    private CompactionPhase compactionPhase;
    private volatile bool compactionCancelRequested;
    private bool percentKnown;

    /// <summary>Makes the reporter that Windows' progress goes through. The default posts to the UI thread.</summary>
    internal Func<Action<int>, IProgress<int>> ProgressFactory { get; set; } = static report => new Progress<int>(report);

    /// <summary>The card asks for the review through this. Without it, no review can be answered, so nothing is compacted.</summary>
    public void AttachConfirmation(IRetainedStorageConfirmation? value) => confirmation = value;

    /// <summary>Raised with the automation suffix of the row when a compaction and the measurement after it are over.</summary>
    public event Action<string>? CompactionEnded;

    /// <summary>True when this build has compaction at all. A build that has it says whether it is on.</summary>
    public bool HasCompaction => compaction is not null;

    public bool CompactionIsOn => compaction is { Availability.IsOn: true };
    public bool CompactionIsOff => compaction is { Availability.IsOn: false };
    public string CompactionOffText => compaction is null ? "" : DiskCompactionText.Off(strings, compaction.Availability.Reason);

    [ObservableProperty]
    public partial bool IsCompacting { get; private set; }

    /// <summary>True from the moment that Windows is asked to compact until it ends. The review is over by then.</summary>
    [ObservableProperty]
    public partial bool IsCompactionRunning { get; private set; }

    /// <summary>What the compaction does now: checking, the percentage that Windows reports, or that it is ending.</summary>
    [ObservableProperty]
    public partial string CompactionStatus { get; private set; } = "";

    [ObservableProperty]
    public partial int CompactionPercent { get; private set; }

    public bool IsCompactionIndeterminate => !percentKnown;

    partial void OnIsCompactingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsWaitingForOther));
        CancelCompactionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Checks the disk, asks for the review, compacts it and says what happened. The row's button runs this.</summary>
    internal async Task CompactAsync(StorageRowViewModel row)
    {
        if (disposed || compaction is not { Availability.IsOn: true } || IsBusy)
            return;
        var measureAfter = await RunCompactionAsync(row).ConfigureAwait(true);
        if (disposed)
            return;
        // The size of the disk file may have changed, even when the compaction was canceled or stopped.
        if (measureAfter)
            await MeasureAsync().ConfigureAwait(true);
        if (!disposed)
            CompactionEnded?.Invoke(row.AutomationSuffix);
    }

    // Returns true when the disk may be smaller now, so that the card measures again.
    private async Task<bool> RunCompactionAsync(StorageRowViewModel row)
    {
        var target = row.CompactionTarget;
        // The gate says what it is held for, from the first check on, so that nothing starts the PodWin session while PodWin
        // checks or compacts the disk that this session would open.
        using var hold = gate.TryEnter(target.Kind == DiskCompactionTargetKind.Session
            ? StorageOperationKind.SessionDiskCompaction
            : StorageOperationKind.General);
        if (hold is null)
            return false;
        var measureAfter = false;
        var service = compaction!;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        compactionRequest = request;
        compactionCancelRequested = false;
        percentKnown = false;
        CompactionPercent = 0;
        OnPropertyChanged(nameof(IsCompactionIndeterminate));
        compactionPhase = CompactionPhase.Checking;
        // A new operation closes the result of the last one.
        Outcome.Dismiss();
        bannerOrigin = BannerOrigin.None;
        CompactionStatus = DiskCompactionText.Checking(strings, target);
        IsCompacting = true;
        try
        {
            var review = await service.ReviewAsync(target, request.Token).ConfigureAwait(true);
            if (!review.IsReady)
            {
                ShowCompactionReport(DiskCompactionText.Refused(strings, target, review.Refusal, review.ErrorCode));
                return false;
            }

            compactionPhase = CompactionPhase.Reviewing;
            CompactionStatus = "";
            CancelCompactionCommand.NotifyCanExecuteChanged();
            if (confirmation is null || !await confirmation.ConfirmAsync(
                DiskCompactionText.Review(strings, channel, review.Disk!, clock), request.Token).ConfigureAwait(true))
            {
                ShowCompactionReport(DiskCompactionText.Declined(strings));
                return false;
            }

            compactionPhase = CompactionPhase.Running;
            CompactionStatus = DiskCompactionText.Running(strings, target, null);
            IsCompactionRunning = true;
            CancelCompactionCommand.NotifyCanExecuteChanged();
            var progress = ProgressFactory(percent => ApplyPercent(target, percent));
            var result = await service.CompactAsync(review, progress, request.Token).ConfigureAwait(true);
            // PodWin can't tell whether Windows still works on the session's disk, and nothing in PodWin can find out. The
            // gate keeps saying so after this operation frees it, so that nothing starts that session until PodWin closes.
            if (target.Kind == DiskCompactionTargetKind.Session && result.Outcome == DiskCompactionOutcome.Unknown)
                gate.MarkSessionDiskUnknown();
            ShowCompactionReport(DiskCompactionText.Report(strings, target, result));
            return measureAfter = result.Outcome is DiskCompactionOutcome.Freed or DiskCompactionOutcome.NothingFreed
                or DiskCompactionOutcome.Canceled or DiskCompactionOutcome.Failed;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The person canceled while PodWin was checking, or the app is closing. Nothing was opened.
            if (!disposed)
                ShowCompactionReport(DiskCompactionText.Declined(strings));
            return false;
        }
        catch (Exception ex) when (!disposed)
        {
            ShowCompactionReport(new(OperationResult.Failed, strings.GetString("StorageCompactFailedTitle"),
                string.Format(CultureInfo.CurrentCulture, strings.GetString("StorageCompactUnexpectedDetail"),
                    DiskCompactionText.TargetName(strings, target), ex.HResult), NothingChanged: true));
            return false;
        }
        finally
        {
            compactionRequest = null;
            compactionPhase = CompactionPhase.None;
            // A card that opened during the compaction would measure the moment that the gate is free. The caller measures
            // right after this method instead, and it tells the card that the compaction ended only after that.
            if (measureAfter)
                measureWhenFree = false;
            if (!disposed)
            {
                CompactionStatus = "";
                IsCompactionRunning = false;
                IsCompacting = false;
            }
        }
    }

    private void ApplyPercent(DiskCompactionTarget target, int percent)
    {
        if (disposed || compactionPhase != CompactionPhase.Running)
            return;
        percentKnown = true;
        CompactionPercent = Math.Clamp(percent, 0, 100);
        OnPropertyChanged(nameof(IsCompactionIndeterminate));
        if (!compactionCancelRequested)
            CompactionStatus = DiskCompactionText.Running(strings, target, CompactionPercent);
    }

    private bool CanCancelCompaction() =>
        IsCompacting && compactionPhase is CompactionPhase.Checking or CompactionPhase.Running && !compactionCancelRequested;

    /// <summary>
    /// Ends the checks, or asks Windows to end the compaction that runs. Windows ends it safely: the disk keeps its data and
    /// opens as before, and the compaction can be run again. PodWin never ends a thread to stop it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancelCompaction))]
    public void CancelCompaction()
    {
        if (!CanCancelCompaction())
            return;
        compactionCancelRequested = true;
        if (compactionPhase == CompactionPhase.Running)
            CompactionStatus = DiskCompactionText.Canceling(strings);
        try { compactionRequest?.Cancel(); }
        catch (ObjectDisposedException) { }
        CancelCompactionCommand.NotifyCanExecuteChanged();
    }

    private void ShowCompactionReport(OperationReport report)
    {
        bannerOrigin = BannerOrigin.Compaction;
        Outcome.Show(report, null);
    }

    private enum CompactionPhase { None, Checking, Reviewing, Running }
}
