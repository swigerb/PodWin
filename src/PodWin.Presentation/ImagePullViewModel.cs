using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ImagePullOutcome { None, Succeeded, Canceled, Failed }

// What is wrong with the reference typed into the pull dialog, before any consent is requested.
public enum ImagePullDraftIssue { None, InvalidReference }

public sealed partial class ImagePullViewModel(IUiStrings strings, TimeProvider? timeProvider = null) : ObservableObject
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private DateTimeOffset? succeededAt;
    private CancellationTokenSource? cancellation;
    private ImagePullProgress? latestProgress;

    [ObservableProperty]
    public partial string Reference { get; set; } = "";

    [ObservableProperty]
    public partial bool AllTags { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanPull))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(IsActivityVisible))]
    [NotifyPropertyChangedFor(nameof(OpenButtonText))]
    public partial bool IsPulling { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutcome))]
    [NotifyPropertyChangedFor(nameof(IsOutcomeBannerVisible))]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsActivityVisible))]
    [NotifyPropertyChangedFor(nameof(OutcomeTitle))]
    public partial ImagePullOutcome Outcome { get; private set; }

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

    public bool IsIdle => !IsPulling;
    public bool CanPull => HasRunningOwner && !IsPulling;
    // Why the pull dialog cannot continue: there is no confirmed running owned environment.
    public bool LacksRunningOwner => !HasRunningOwner;
    public bool HasOutcome => Outcome != ImagePullOutcome.None;
    public bool IsOutcomeBannerVisible => Outcome is
        ImagePullOutcome.Succeeded or ImagePullOutcome.Canceled or ImagePullOutcome.Failed;
    public bool IsStatusVisible => !HasOutcome;
    // The page shows pull activity only while a pull runs or its result is still current.
    public bool IsActivityVisible => IsPulling || IsOutcomeBannerVisible;
    public bool CanCancel => IsPulling && !IsCancelRequested;
    public string OpenButtonText => strings.GetString(IsPulling
        ? "ImagesPullOpenPullingLabel" : "ImagesPullOpenIdleLabel");
    public string OutcomeTitle => Outcome switch
    {
        ImagePullOutcome.Succeeded => strings.GetString("ImagePullOutcomeSucceededTitle"),
        ImagePullOutcome.Canceled => strings.GetString("ImagePullOutcomeCanceledTitle"),
        ImagePullOutcome.Failed => strings.GetString("OperationFailedTitle"),
        _ => "",
    };

    // An idle edit must not leave the previous reference's result beside the new reference.
    partial void OnReferenceChanged(string value)
    {
        DismissOutcome();
    }
    public string UnavailableMessage => strings.GetString("ImagePullUnavailable");

    // The success card's only ask is "Refresh inventory". An inventory read that finished after the
    // pull settled satisfies it. Canceled and Failed cards carry information a refresh does not
    // replace, so only the user (or a later pull or reset) clears them.
    public void NoteInventory(DateTimeOffset? capturedAt)
    {
        if (IsPulling || Outcome != ImagePullOutcome.Succeeded ||
            succeededAt is not { } settled || capturedAt is not { } captured || captured <= settled)
            return;
        ClearOutcome();
    }

    // Closing the outcome card clears it. A pull in flight owns the status, so it is left alone.
    public void DismissOutcome()
    {
        if (IsPulling || Outcome == ImagePullOutcome.None)
            return;
        ClearOutcome();
    }

    private void ClearOutcome()
    {
        succeededAt = null;
        Outcome = ImagePullOutcome.None;
        Status = strings.GetString("ImagePullUnavailable");
    }

    // An in-flight pull owns its state until it settles. Otherwise a session change or disconnect
    // drops the draft request and any finished result so neither is shown against another session.
    public void ResetIfIdle()
    {
        if (IsPulling)
            return;
        // Clear the outcome first: editing the reference while an outcome is shown would reset it anyway.
        succeededAt = null;
        Outcome = ImagePullOutcome.None;
        AllTags = false;
        Reference = "";
        Status = strings.GetString("ImagePullUnavailable");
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

    public string ConfirmationMessage(ImagePullRequest request, RuntimeSession target) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagePullConfirmationMessage"),
            request.Reference, target.Name);

    public async Task RunAsync(Func<IProgress<ImagePullProgress>, CancellationToken, Task> operation,
        CancellationToken lifetime)
    {
        if (IsPulling)
            throw new InvalidOperationException("An image pull is already in progress.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        cancellation = source;
        latestProgress = null;
        succeededAt = null;
        Outcome = ImagePullOutcome.None;
        IsCancelRequested = false;
        IsPulling = true;
        Status = strings.GetString("ImagePullStarting");
        // Callbacks only replace one slot. The UI samples it, avoiding an unbounded
        // dispatcher queue if the native SDK reports progress faster than rendering.
        var progress = new LatestProgress(value => Interlocked.Exchange(ref latestProgress, value));
        try
        {
            await operation(progress, source.Token);
            source.Token.ThrowIfCancellationRequested();
            Status = strings.GetString("ImagePullSucceeded");
            succeededAt = clock.GetUtcNow();
            Outcome = ImagePullOutcome.Succeeded;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            Status = strings.GetString("ImagePullCanceled");
            Outcome = ImagePullOutcome.Canceled;
            if (lifetime.IsCancellationRequested)
                throw;
        }
        catch (Exception ex)
        {
            Status = strings.GetString(FailureMessageKey(ex));
            Outcome = ImagePullOutcome.Failed;
        }
        finally
        {
            cancellation = null;
            IsCancelRequested = false;
            IsPulling = false;
        }
    }

    private static string FailureMessageKey(Exception failure) =>
        WslcSdkFailureText.MessageKey(WslcSdkFailures.Classify(failure)) ?? failure switch
    {
        FileNotFoundException or DirectoryNotFoundException => "OperationFailedUnavailable",
        UnauthorizedAccessException => "OperationFailedAccessDenied",
        TimeoutException => "OperationFailedTimeout",
        System.Text.Json.JsonException or FormatException or InvalidDataException => "OperationFailedResponse",
        WslcCommandException => "OperationFailedRuntime",
        ImagePullException => "OperationFailedImagePull",
        IOException => "OperationFailedIo",
        _ => "OperationFailedImagePull",
    };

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
    }

    [RelayCommand]
    private void Cancel()
    {
        if (cancellation is null) return;
        Status = strings.GetString("ImagePullCanceling");
        IsCancelRequested = true;
        cancellation.Cancel();
    }

    private sealed class LatestProgress(Action<ImagePullProgress> report) : IProgress<ImagePullProgress>
    {
        public void Report(ImagePullProgress value) => report(value);
    }
}
