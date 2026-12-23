using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Archives;

namespace PodWin.Presentation;

/// <summary>The list read that follows a load, and what it shows about the image tags.</summary>
public sealed record ImageLoadRefresh(InventoryRefresh Result, ImageTagComparison Comparison = default);

public sealed partial class ImageLoadViewModel(IUiStrings strings, OutcomeBannerViewModel outcome) : ObservableObject
{
    private const string checkingPhase = "Checking";
    private const string copyingPhase = "Copying";
    private const string verifyingPhase = "Verifying";
    private const string loadingPhase = "Loading";
    private CancellationTokenSource? cancellation;
    private ImageLoadProgress? latestProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(IsActivityVisible))]
    [NotifyPropertyChangedFor(nameof(CleanupWarningVisible))]
    public partial bool IsLoading { get; private set; }

    // WSLc has finished. Only the list read is left, and there is nothing to cancel.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    public partial bool IsRefreshing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    public partial bool IsCancelRequested { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivityVisible))]
    [NotifyPropertyChangedFor(nameof(CleanupWarningVisible))]
    public partial bool HasCleanupFailure { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    // The status carries a byte count that keeps changing, so assistive technology is told when the step changes
    // and not for every count.
    [ObservableProperty]
    public partial string StatusPhase { get; private set; } = "";

    public bool IsIdle => !IsLoading;
    public bool IsActivityVisible => IsLoading || CleanupWarningVisible;
    public bool CanCancel => IsLoading && !IsRefreshing && !IsCancelRequested;
    public bool CleanupWarningVisible => HasCleanupFailure && !IsLoading;
    public string CleanupWarning => strings.GetString("ImageLoadCleanupFailed");
    public string ConfirmationTitle => strings.GetString("ImageLoadConfirmTitle");
    public string ConfirmButton => strings.GetString("ImageLoadConfirmButton");
    public string CancelButton => strings.GetString("ImageLoadCancelButton");
    public string TooLargeMessage => strings.GetString("ImageLoadTooLarge");
    public string UnavailableMessage => strings.GetString("ImageLoadUnavailable");
    public string StaleMessage => strings.GetString("ImageLoadRefusedStale");

    // Refused before anything was copied or loaded.
    public void ShowRefusal(string message, RuntimeSession? session)
    {
        if (IsLoading)
            return;
        HasCleanupFailure = false;
        outcome.Show(NotLoaded(message), session);
    }

    public string ConfirmationMessage(ImageArchivePick pick, RuntimeSession target) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadConfirmMessage"),
            pick.FileName, BinarySizeFormatter.Format(pick.Length, CultureInfo.CurrentCulture), target.Name);

    /// <summary>Runs the load, then reads the list once if WSLc started the load, then shows one result for both.</summary>
    public async Task RunAsync(
        RuntimeSession target,
        Func<IProgress<ImageLoadProgress>, CancellationToken, Task<ImageLoadResult>> operation,
        Func<CancellationToken, Task<ImageLoadRefresh>> refresh,
        CancellationToken lifetime)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(refresh);
        if (IsLoading)
            throw new InvalidOperationException("An image load is already in progress.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        cancellation = source;
        latestProgress = null;
        outcome.Dismiss();
        HasCleanupFailure = false;
        IsCancelRequested = false;
        IsRefreshing = false;
        IsLoading = true;
        Status = CheckingText(0);
        StatusPhase = checkingPhase;
        // Callbacks only replace one slot; the UI samples it so a fast native reporter cannot flood the dispatcher.
        var progress = new LatestProgress(value => Interlocked.Exchange(ref latestProgress, value));
        OperationReport report;
        var read = new ImageLoadRefresh(InventoryRefresh.NotRun);
        try
        {
            try
            {
                var result = await operation(progress, source.Token);
                report = Report(result);
                HasCleanupFailure = result.Cleanup.State == ArchiveCleanupState.Failed;
                if (result.Dispatched)
                {
                    IsRefreshing = true;
                    Status = strings.GetString("ImagesLoadingRefresh");
                    StatusPhase = "Refreshing";
                    read = await ReadAsync(refresh, lifetime);
                }
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested)
            {
                report = Canceled("ImageLoadCanceled");
                if (lifetime.IsCancellationRequested)
                    throw;
            }
            catch (Exception ex)
            {
                report = LoadFailed(ex.HResult);
            }
        }
        finally
        {
            cancellation = null;
            IsCancelRequested = false;
            IsRefreshing = false;
            IsLoading = false;
            Status = "";
            StatusPhase = "";
        }
        outcome.Show(report, target, read.Result, RefreshedText(read));
    }

    // The load is over, so whatever goes wrong here is a failed read and never a failed load.
    private static async Task<ImageLoadRefresh> ReadAsync(
        Func<CancellationToken, Task<ImageLoadRefresh>> refresh, CancellationToken lifetime)
    {
        try
        {
            return await refresh(lifetime);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new(InventoryRefresh.Failed);
        }
    }

    public OperationReport Report(ImageLoadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result switch
        {
            { Outcome: ImageLoadOutcome.Succeeded } =>
                new(OperationResult.Succeeded, strings.GetString("ImageLoadSucceeded")),
            // Stopped while PodWin was still copying the archive, so WSLc was never asked.
            { StageFailure: ArchiveStageFailure.Canceled } => Canceled("ImageLoadNothingLoaded", nothingChanged: true),
            { Outcome: ImageLoadOutcome.Canceled } =>
                Canceled(result.Dispatched ? "ImageLoadCanceled" : "ImageLoadCanceledBeforeDispatch"),
            { Outcome: ImageLoadOutcome.Refused, Refusal: ImageLoadRefusal.NotEnoughSpace } =>
                NotLoaded(NotEnoughSpaceText(result.Space)),
            { Outcome: ImageLoadOutcome.Refused } => NotLoaded(strings.GetString(result.Refusal switch
            {
                ImageLoadRefusal.OwnerBusy => "ImageLoadRefusedBusy",
                ImageLoadRefusal.StalePlan => "ImageLoadRefusedStale",
                _ => "ImageLoadUnavailable"
            })),
            { StageFailure: ArchiveStageFailure.NotEnoughSpace } => NotLoaded(NotEnoughSpaceText(null)),
            { StageFailure: ArchiveStageFailure.SpaceUnknown } => NotLoaded(strings.GetString("ImageLoadSpaceUnknown")),
            { StageFailure: not ArchiveStageFailure.None } => NotLoaded(strings.GetString(result.StageFailure switch
            {
                ArchiveStageFailure.Missing or ArchiveStageFailure.AccessDenied or
                    ArchiveStageFailure.SharingViolation => "ImageLoadSourceUnreadable",
                ArchiveStageFailure.InvalidPath or ArchiveStageFailure.ReparsePoint or
                    ArchiveStageFailure.NotFile or ArchiveStageFailure.NotDisk => "ImageLoadSourceRejected",
                ArchiveStageFailure.TooLarge => "ImageLoadTooLarge",
                ArchiveStageFailure.UnsupportedFormat => "ImageLoadUnsupportedFormat",
                _ => "ImageLoadCopyFailed"
            })),
            _ => LoadFailed(result.HResult ?? unchecked((int)0x80004005))
        };
    }

    // Before WSLc is asked, the session can't have changed.
    private OperationReport NotLoaded(string message) =>
        new(OperationResult.Failed, strings.GetString("ImageLoadFailedTitle"), message, NothingChanged: true);

    // What each drive that is short needs and has, so that a person knows how much to free up and where.
    private string NotEnoughSpaceText(ImageLoadDiskSpace? space)
    {
        var text = strings.GetString("ImageLoadNotEnoughSpace");
        if (space is null)
            return text;
        var culture = CultureInfo.CurrentCulture;
        var drives = space.Volumes.Where(volume => !volume.IsEnough).Select(volume => string.Format(
            culture, strings.GetString("ImageLoadNotEnoughSpaceDrive"), volume.Root,
            BinarySizeFormatter.Format(volume.NeededBytes, culture), BinarySizeFormatter.Format(volume.FreeBytes, culture)));
        return string.Join(" ", [text, .. drives]);
    }

    private OperationReport LoadFailed(int hresult) =>
        WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(hresult)) is { } known
            ? NotLoaded(strings.GetString(known))
            : new(OperationResult.Failed, strings.GetString("ImageLoadFailedTitle"),
                string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadFailed"), HResultText(hresult)));

    private OperationReport Canceled(string messageKey, bool nothingChanged = false) => new(
        OperationResult.Canceled, strings.GetString("ImageLoadCanceledTitle"), strings.GetString(messageKey), nothingChanged);

    private string? RefreshedText(ImageLoadRefresh read) => read.Result != InventoryRefresh.Succeeded
        ? null
        : read.Comparison.Kind switch
        {
            ImageTagComparisonKind.Changed => string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ImageLoadRefreshedChanged"), read.Comparison.Count),
            ImageTagComparisonKind.NoChange => strings.GetString("ImageLoadRefreshedNoChange"),
            _ => strings.GetString("ImageLoadRefreshedUnverified")
        };

    public void DismissCleanupWarning() => HasCleanupFailure = false;

    public void UpdateProgress()
    {
        if (!IsLoading || IsRefreshing || cancellation?.IsCancellationRequested == true ||
            Interlocked.Exchange(ref latestProgress, null) is not { } update)
            return;
        // Reading and writing the archive is preparation. Only the phase of WSLc says that images are loading. The check only
        // reads, so it does not say copied, and neither does the read of the finished copy, which is a step of its own with a
        // count of its own. None of the texts says how large the file is.
        (Status, StatusPhase) = update.Phase switch
        {
            ImageLoadPhase.Loading => (strings.GetString("ImageLoadProgressLoading"), loadingPhase),
            ImageLoadPhase.Checking => (CheckingText(update.CopiedBytes), checkingPhase),
            ImageLoadPhase.Verifying => (VerifyingText(update.CopiedBytes), verifyingPhase),
            _ => (CopyingText(update.CopiedBytes), copyingPhase)
        };
    }

    [RelayCommand]
    private void Cancel()
    {
        if (cancellation is null || !CanCancel)
            return;
        IsCancelRequested = true;
        Status = strings.GetString("ImageLoadCanceling");
        StatusPhase = "Canceling";
        cancellation.Cancel();
    }

    private string CheckingText(long read) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadProgressChecking"),
            BinarySizeFormatter.Format(read, CultureInfo.CurrentCulture));

    private string CopyingText(long copied) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadProgressCopying"),
            BinarySizeFormatter.Format(copied, CultureInfo.CurrentCulture));

    private string VerifyingText(long read) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadProgressVerifying"),
            BinarySizeFormatter.Format(read, CultureInfo.CurrentCulture));

    private static string HResultText(int hresult) =>
        "0x" + hresult.ToString("X8", CultureInfo.InvariantCulture);

    private sealed class LatestProgress(Action<ImageLoadProgress> report) : IProgress<ImageLoadProgress>
    {
        public void Report(ImageLoadProgress value) => report(value);
    }
}
