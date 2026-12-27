using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

// What is wrong with the reference typed into the pull dialog, before any consent is requested.
public enum ImagePullDraftIssue { None, InvalidReference }

/// <summary>
/// What the pull dialog knows about the reference that it fills in, so the exact-reference review can repeat it. It applies
/// to that exact reference and to no other. A tag can move, so the digest that the registry reported is only what the tag
/// pointed to when the person looked.
/// </summary>
public sealed record ChosenImageFacts(string Reference, string? ArchitectureNotice, string? Digest = null);

public sealed partial class ImagePullViewModel(
    IUiStrings strings, OutcomeBannerViewModel outcome, ImageShortListsKeeper? shortLists = null) : ObservableObject
{
    private CancellationTokenSource? cancellation;
    private ImagePullProgress? latestProgress;

    [ObservableProperty]
    public partial string Reference { get; set; } = "";

    /// <summary>
    /// Notes of the picker about <see cref="Reference"/>. The review shows them, so a person who typed or chose an image
    /// that has no build for this PC hears that once more before anything downloads. The dialog is closed by then.
    /// </summary>
    public ChosenImageFacts? ChosenFacts { get; set; }

    [ObservableProperty]
    public partial bool AllTags { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanPull))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(OpenButtonText))]
    public partial bool IsPulling { get; private set; }

    /// <summary>
    /// The last pull succeeded. A failed, canceled or running pull clears it. A later read of the list does not, so the page
    /// uses it only while the pull is the reason that the list is out of date.
    /// </summary>
    [ObservableProperty]
    public partial bool HasSucceeded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    public partial bool IsCancelRequested { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPull))]
    [NotifyPropertyChangedFor(nameof(LacksRunningOwner))]
    public partial bool HasRunningOwner { get; set; }

    [ObservableProperty]
    public partial bool IsOwnerRunning { get; set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = strings.GetString("ImagePullUnavailable");

    // The status carries a byte count that keeps changing, so assistive technology is told when the step changes
    // and not for every count.
    [ObservableProperty]
    public partial string StatusPhase { get; private set; } = "";

    public bool IsIdle => !IsPulling;
    public bool CanPull => HasRunningOwner && !IsPulling;
    // Why the pull dialog cannot continue: there is no confirmed running owned environment.
    public bool LacksRunningOwner => !HasRunningOwner;
    public bool CanCancel => IsPulling && !IsCancelRequested;
    public string OpenButtonText => strings.GetString(IsPulling
        ? "ImagesPullOpenPullingLabel" : "ImagesPullOpenIdleLabel");

    // A new reference is the start of a new pull, so the previous result must not stay beside it.
    partial void OnReferenceChanged(string value)
    {
        if (!IsPulling && value.Length > 0)
            outcome.Dismiss();
    }
    public string UnavailableMessage => strings.GetString("ImagePullUnavailable");

    // An in-flight pull keeps its request until it settles. Otherwise a session change or disconnect drops the draft,
    // so it can't be sent to another session.
    public void ResetIfIdle()
    {
        if (IsPulling)
            return;
        AllTags = false;
        Reference = "";
    }

    // Checks the draft without requesting consent or starting anything.
    public ImagePullDraftIssue CheckDraft()
    {
        try
        {
            new ImagePullRequest(Reference, AllTags).Validate();
            return ImagePullDraftIssue.None;
        }
        catch (ArgumentException)
        {
            return ImagePullDraftIssue.InvalidReference;
        }
        catch (ImagePullRefusedException)
        {
            return ImagePullDraftIssue.InvalidReference;
        }
    }

    public string DraftIssueMessage(ImagePullDraftIssue issue) => issue switch
    {
        ImagePullDraftIssue.InvalidReference => strings.GetString("ImagePullDialogInvalidReference"),
        _ => "",
    };

    public string OptionsNote => strings.GetString("ImagePullOptionsNote");
    public string ConfirmationTitle => strings.GetString("ImagePullConfirmationTitle");
    public string ConfirmButton => strings.GetString("ImagePullConfirmButton");
    public string CancelButton => strings.GetString("ImagePullCancelButton");

    /// <summary>The title of the review while the pull is step 1 of "Pull &amp; run": "Step 1 of 2: Pull this image?".</summary>
    public string StarterConfirmationTitle => StarterLaunchText.WithStep(strings, 1, ConfirmationTitle);

    /// <param name="startsRun">
    /// True when the pull is step 1 of "Pull &amp; run". The review then says what follows the pull: PodWin reads the list and asks
    /// again before it creates or starts anything. The plain review says that no environment starts and that the list needs a refresh.
    /// </param>
    public string ConfirmationMessage(ImagePullRequest request, RuntimeSession target, bool startsRun = false)
    {
        var message = string.Format(CultureInfo.CurrentCulture,
            strings.GetString(startsRun ? "StarterLaunchPullMessage" : "ImagePullConfirmationMessage"),
            request.Reference, target.Name);
        // What the dialog knows applies to the exact reference that it filled in, and to no other.
        if (ChosenFacts is not { } facts || !string.Equals(facts.Reference, request.Reference, StringComparison.Ordinal))
            return message;
        if (facts.ArchitectureNotice is { Length: > 0 } notice)
            message += "\n\n" + notice;
        if (facts.Digest is { Length: > 0 } digest)
            message += "\n\n" + string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagePullConfirmationDigest"), digest);
        return message;
    }

    /// <param name="continuesOnSuccess">
    /// True when a flow goes on after a pull that finished. Its own result then says what happened to the image, so the pull shows
    /// none. A pull that failed, was canceled or has an unknown outcome still shows its result.
    /// </param>
    /// <returns>What the pull did, whether or not it showed it.</returns>
    public async Task<OperationReport> RunAsync(
        RuntimeSession target,
        Func<IProgress<ImagePullProgress>, CancellationToken, Task> operation,
        CancellationToken lifetime,
        bool continuesOnSuccess = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(operation);
        if (IsPulling)
            throw new InvalidOperationException("An image pull is already in progress.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        cancellation = source;
        latestProgress = null;
        outcome.Dismiss();
        IsCancelRequested = false;
        HasSucceeded = false;
        IsPulling = true;
        Status = strings.GetString("ImagePullStarting");
        // The reference that was confirmed, whatever the text box holds when the pull ends.
        var pulledReference = Reference;
        var finished = false;
        StatusPhase = "Starting";
        // Callbacks only replace one slot. The UI samples it, avoiding an unbounded
        // dispatcher queue if the native SDK reports progress faster than rendering.
        var progress = new LatestProgress(value => Interlocked.Exchange(ref latestProgress, value));
        OperationReport report;
        try
        {
            await operation(progress, source.Token);
            source.Token.ThrowIfCancellationRequested();
            finished = true;
            report = new(OperationResult.Succeeded, strings.GetString("ImagePullOutcomeSucceededTitle"));
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            report = new(OperationResult.Canceled, strings.GetString("ImagePullOutcomeCanceledTitle"),
                strings.GetString("ImagePullCanceled"));
            if (lifetime.IsCancellationRequested)
                throw;
        }
        catch (Exception ex)
        {
            report = FailureReport(ex);
        }
        finally
        {
            cancellation = null;
            IsCancelRequested = false;
            IsPulling = false;
            Status = strings.GetString("ImagePullUnavailable");
            StatusPhase = "";
            HasSucceeded = finished;
        }
        // The pull never reads the list on its own, so the result asks for that read.
        if (!(finished && continuesOnSuccess))
            outcome.Show(report, target);
        // Only a pull that WSLc reported as finished is remembered. A canceled or failed one is not.
        if (finished && shortLists is not null)
            _ = shortLists.RecordPulledAsync(pulledReference, CancellationToken.None);
        return report;
    }

    private OperationReport FailureReport(Exception failure)
    {
        if (WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(failure)) is { } refused)
            return NotPulled(refused, nothingChanged: true);
        return failure switch
        {
            TimeoutException or System.Text.Json.JsonException or FormatException or InvalidDataException or
                WslcCommandException => OperationReport.Unknown(strings, Reference),
            FileNotFoundException or DirectoryNotFoundException => NotPulled("OperationFailedUnavailable"),
            UnauthorizedAccessException => NotPulled("OperationFailedAccessDenied"),
            ImagePullException => NotPulled("ImagePullFailed"),
            IOException => NotPulled("OperationFailedIo"),
            _ => NotPulled("ImagePullFailed")
        };
    }

    private OperationReport NotPulled(string messageKey, bool nothingChanged = false) =>
        new(OperationResult.Failed, strings.GetString("ImagePullOutcomeFailedTitle"),
            strings.GetString(messageKey), nothingChanged);

    public void UpdateProgress()
    {
        if (!IsPulling || cancellation?.IsCancellationRequested == true ||
            Interlocked.Exchange(ref latestProgress, null) is not { } update)
            return;
        update = ImagePullProgress.FromNative((int)update.Stage, update.CurrentBytes, update.TotalBytes ?? 0);
        var stage = strings.GetString("ImagePullStage" + update.Stage);
        Status = update.TotalBytes is { } total
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagePullProgressKnownFormatted"), stage,
                BinarySizeFormatter.Format(update.CurrentBytes, CultureInfo.CurrentCulture),
                BinarySizeFormatter.Format(total, CultureInfo.CurrentCulture))
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagePullProgressUnknownFormatted"), stage,
                BinarySizeFormatter.Format(update.CurrentBytes, CultureInfo.CurrentCulture));
        StatusPhase = "Pulling";
    }

    [RelayCommand]
    private void Cancel()
    {
        if (cancellation is null) return;
        Status = strings.GetString("ImagePullCanceling");
        StatusPhase = "Canceling";
        IsCancelRequested = true;
        cancellation.Cancel();
    }

    private sealed class LatestProgress(Action<ImagePullProgress> report) : IProgress<ImagePullProgress>
    {
        public void Report(ImagePullProgress value) => report(value);
    }
}
