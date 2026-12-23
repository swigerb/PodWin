using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Archives;

namespace PodWin.Presentation;

public enum ImageLoadViewOutcome { None, Succeeded, Canceled, Failed }

public sealed partial class ImageLoadViewModel(IUiStrings strings) : ObservableObject
{
    private CancellationTokenSource? cancellation;
    private ImageLoadProgress? latestProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(IsActivityVisible))]
    [NotifyPropertyChangedFor(nameof(CleanupWarningVisible))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOutcomeBannerVisible))]
    [NotifyPropertyChangedFor(nameof(IsActivityVisible))]
    public partial ImageLoadViewOutcome Outcome { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    public partial bool IsCancelRequested { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CleanupWarningVisible))]
    public partial bool HasCleanupFailure { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    public bool IsIdle => !IsLoading;
    // True only when the native load was provably dispatched; refusals, staging failures and teardown stay false.
    public bool DispatchSettled { get; private set; }
    private bool refreshNoted;
    public bool IsOutcomeBannerVisible => Outcome != ImageLoadViewOutcome.None;
    public bool IsActivityVisible => IsLoading || IsOutcomeBannerVisible;
    public bool CanCancel => IsLoading && !IsCancelRequested;
    public bool CleanupWarningVisible => HasCleanupFailure && !IsLoading;
    public string CleanupWarning => strings.GetString("ImageLoadCleanupFailed");
    public string ConfirmationTitle => strings.GetString("ImageLoadConfirmTitle");
    public string ConfirmButton => strings.GetString("ImageLoadConfirmButton");
    public string CancelButton => strings.GetString("ImageLoadCancelButton");
    public string TooLargeMessage => strings.GetString("ImageLoadTooLarge");
    public string UnavailableMessage => strings.GetString("ImageLoadUnavailable");
    public string StaleMessage => strings.GetString("ImageLoadRefusedStale");

    public void ShowRefusal(string message)
    {
        if (IsLoading)
            return;
        Status = message;
        HasCleanupFailure = false;
        Outcome = ImageLoadViewOutcome.Failed;
    }

    public string ConfirmationMessage(ImageArchivePick pick, RuntimeSession target) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadConfirmMessage"),
            pick.FileName, BinarySizeFormatter.Format(pick.Length, CultureInfo.CurrentCulture), target.Name);

    public async Task RunAsync(
        Func<IProgress<ImageLoadProgress>, CancellationToken, Task<ImageLoadResult>> operation,
        CancellationToken lifetime)
    {
        if (IsLoading)
            throw new InvalidOperationException("An image load is already in progress.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        cancellation = source;
        latestProgress = null;
        Outcome = ImageLoadViewOutcome.None;
        HasCleanupFailure = false;
        IsCancelRequested = false;
        DispatchSettled = false;
        refreshNoted = false;
        IsLoading = true;
        Status = CopyingText(0);
        // Callbacks only replace one slot; the UI samples it so a fast native reporter cannot flood the dispatcher.
        var progress = new LatestProgress(value => Interlocked.Exchange(ref latestProgress, value));
        try
        {
            var result = await operation(progress, source.Token);
            Status = Message(result);
            DispatchSettled = result.Dispatched;
            HasCleanupFailure = result.Cleanup.State == ArchiveCleanupState.Failed;
            Outcome = result.Outcome switch
            {
                ImageLoadOutcome.Succeeded => ImageLoadViewOutcome.Succeeded,
                ImageLoadOutcome.Canceled => ImageLoadViewOutcome.Canceled,
                _ => ImageLoadViewOutcome.Failed,
            };
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            Status = strings.GetString("ImageLoadCanceled");
            Outcome = ImageLoadViewOutcome.Canceled;
            if (lifetime.IsCancellationRequested)
                throw;
        }
        catch (Exception ex)
        {
            Status = FailedText(ex.HResult);
            Outcome = ImageLoadViewOutcome.Failed;
        }
        finally
        {
            cancellation = null;
            IsCancelRequested = false;
            IsLoading = false;
        }
    }

    public static string FailureMessageKey(ImageLoadResult result) => result.Outcome switch
    {
        ImageLoadOutcome.Succeeded => "ImageLoadSucceeded",
        ImageLoadOutcome.Canceled => result.Dispatched ? "ImageLoadCanceled" : "ImageLoadCanceledBeforeDispatch",
        ImageLoadOutcome.Refused => result.Refusal switch
        {
            ImageLoadRefusal.OwnerBusy => "ImageLoadRefusedBusy",
            ImageLoadRefusal.StalePlan => "ImageLoadRefusedStale",
            _ => "ImageLoadUnavailable",
        },
        _ => result.StageFailure switch
        {
            ArchiveStageFailure.Missing or ArchiveStageFailure.AccessDenied or
                ArchiveStageFailure.SharingViolation => "ImageLoadSourceUnreadable",
            ArchiveStageFailure.InvalidPath or ArchiveStageFailure.ReparsePoint or
                ArchiveStageFailure.NotFile or ArchiveStageFailure.NotDisk => "ImageLoadSourceRejected",
            ArchiveStageFailure.TooLarge => "ImageLoadTooLarge",
            ArchiveStageFailure.UnsupportedFormat => "ImageLoadUnsupportedFormat",
            ArchiveStageFailure.Canceled => "ImageLoadCanceledBeforeDispatch",
            _ => "ImageLoadFailed",
        },
    };

    public string Message(ImageLoadResult result)
    {
        string key = FailureMessageKey(result);
        return key == "ImageLoadFailed"
            ? FailedText(result.HResult ?? unchecked((int)0x80004005))
            : strings.GetString(key);
    }

    private string FailedText(int hresult) =>
        WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(hresult)) is { } known
            ? strings.GetString(known)
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadFailed"), HResultText(hresult));

    // A finished result belongs to one session; a disconnect or session change drops it unless a load is in flight.
    public void ResetIfIdle()
    {
        if (IsLoading)
            return;
        Outcome = ImageLoadViewOutcome.None;
        HasCleanupFailure = false;
        DispatchSettled = false;
        refreshNoted = false;
        Status = "";
    }

    public void DismissOutcome() => ResetIfIdle();

    /// <summary>Appends the separate post-settlement inventory read result; it never changes the load outcome or cleanup state.</summary>
    public void NoteRefresh(ImageTagComparison comparison)
    {
        if (IsLoading || Outcome == ImageLoadViewOutcome.None || refreshNoted)
            return;
        refreshNoted = true;
        Status += " " + (comparison.Kind switch
        {
            ImageTagComparisonKind.Changed => string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ImageLoadRefreshedChanged"), comparison.Count),
            ImageTagComparisonKind.NoChange => strings.GetString("ImageLoadRefreshedNoChange"),
            _ => strings.GetString("ImageLoadRefreshedUnverified"),
        });
    }

    public void NoteRefreshFailed()
    {
        if (IsLoading || Outcome == ImageLoadViewOutcome.None || refreshNoted)
            return;
        refreshNoted = true;
        Status += " " + strings.GetString("ImageLoadRefreshFailed");
    }

    public void UpdateProgress()
    {
        if (!IsLoading || cancellation?.IsCancellationRequested == true ||
            Interlocked.Exchange(ref latestProgress, null) is not { } update)
            return;
        Status = update.Phase == ImageLoadPhase.Staging
            ? CopyingText(update.CopiedBytes)
            : strings.GetString("ImageLoadProgressLoading");
    }

    [RelayCommand]
    private void Cancel()
    {
        if (cancellation is null)
            return;
        IsCancelRequested = true;
        Status = strings.GetString("ImageLoadCanceling");
        cancellation.Cancel();
    }

    private string CopyingText(long copied) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadProgressCopying"),
            BinarySizeFormatter.Format(copied, CultureInfo.CurrentCulture));

    private static string HResultText(int hresult) =>
        "0x" + hresult.ToString("X8", CultureInfo.InvariantCulture);

    private sealed class LatestProgress(Action<ImageLoadProgress> report) : IProgress<ImageLoadProgress>
    {
        public void Report(ImageLoadProgress value) => report(value);
    }
}
