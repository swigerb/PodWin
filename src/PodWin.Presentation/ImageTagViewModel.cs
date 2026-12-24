using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ImageTagExecutionOutcome
{
    AlreadyTagged,
    SessionUnavailable,
    TagPlanStale,
    NotStarted,
    HeldByAnotherImage
}

public static class ImageTagOutcomeFactory
{
    public static ImageMutationExecutionResult ConsentCanceled(string imageId) => new(
        [new(imageId, ImageMutationItemStatus.NotAttempted)],
        wasCanceled: true);

    public static ImageMutationExecutionResult SessionUnavailable(string imageId) => new(
        [new(imageId, ImageMutationItemStatus.NotAttempted,
            nameof(ImageTagExecutionOutcome.SessionUnavailable))],
        wasCanceled: false);

    public static ImageMutationExecutionResult PlanStale(string imageId) => new(
        [new(imageId, ImageMutationItemStatus.NotAttempted,
            nameof(ImageTagExecutionOutcome.TagPlanStale))],
        wasCanceled: false);

    public static ImageMutationExecutionResult NotStarted(string imageId) => new(
        [new(imageId, ImageMutationItemStatus.NotAttempted,
            nameof(ImageTagExecutionOutcome.NotStarted))],
        wasCanceled: false);

    /// <summary>The list that was read right before the change shows the name on another image. Nothing was sent.</summary>
    public static ImageMutationExecutionResult HeldByAnotherImage(string imageId) => new(
        [new(imageId, ImageMutationItemStatus.NotAttempted,
            nameof(ImageTagExecutionOutcome.HeldByAnotherImage))],
        wasCanceled: false);
}

public enum ImageTagStep { Edit, Review }

/// <param name="stepGuard">
/// How long the first button stays off after a change of step. The window gives the double-click time of Windows. Without one,
/// the double-click time that Windows has by default holds the button.
/// </param>
public sealed partial class ImageTagViewModel(
    IUiStrings strings,
    Inventory inventory,
    ImageSummary source,
    RuntimeSession targetSession,
    bool isAvailable,
    string unavailableReason,
    StepGuard? stepGuard = null) : ObservableObject
{
    private readonly StepGuard guard = stepGuard ?? StepGuard.Standard();

    public ImageSummary Source { get; } = source;
    public RuntimeSession TargetSession { get; } = targetSession;
    public string SourceId => Source.Id;
    public string SourceReference => $"{Source.Repository}:{Source.Tag}";
    public string SessionText => TargetSession.Name;
    public bool IsAvailable => isAvailable;
    public bool IsUnavailable => !isAvailable;
    public string UnavailableReason => unavailableReason;
    public string TargetHelp => strings.GetString("ImageTagTargetHelp");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    [NotifyPropertyChangedFor(nameof(CanPrimary))]
    [NotifyPropertyChangedFor(nameof(Reference))]
    [NotifyPropertyChangedFor(nameof(ReviewMessage))]
    [NotifyPropertyChangedFor(nameof(ListedNote))]
    public partial string TargetReference { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditStep))]
    [NotifyPropertyChangedFor(nameof(IsReviewStep))]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(CanPrimary))]
    [NotifyPropertyChangedFor(nameof(PrimaryIsDefault))]
    [NotifyPropertyChangedFor(nameof(StepTitle))]
    [NotifyPropertyChangedFor(nameof(PrimaryButtonText))]
    [NotifyPropertyChangedFor(nameof(ReviewMessage))]
    [NotifyPropertyChangedFor(nameof(ListedNote))]
    public partial ImageTagStep Step { get; private set; }

    /// <summary>Why the name can't be used. It shows beside the field, in the step where the person can change the name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    public bool HasError => Error.Length > 0;
    public bool IsEditStep => Step == ImageTagStep.Edit;
    public bool IsReviewStep => Step == ImageTagStep.Review;

    /// <summary>
    /// The name that is reviewed, added and listed: what the person typed, without the spaces around it, written the way WSLc
    /// lists it (<see cref="ImageReferenceName"/>). <c>docker.io/library/nginx:mine</c> is <c>nginx:mine</c>. The review shows
    /// this text, the change sends exactly this text, and the list shows it after the change.
    /// </summary>
    public string Reference => ImageReferenceName.Listed(TargetReference.Trim());

    public bool CanReview => IsAvailable && IsEditStep && !string.IsNullOrWhiteSpace(TargetReference);
    public bool CanConfirm => IsAvailable && IsReviewStep;

    /// <summary>
    /// The primary button does the next thing of the step. It is off while there is nothing to do, and for a moment after the
    /// step changed, so that the second click of a double click does not land on the button of the next step.
    /// </summary>
    public bool CanPrimary => (CanReview || CanConfirm) && !guard.IsHolding;

    /// <summary>How long the primary button stays off, from now. The dialog turns it on again after this.</summary>
    public TimeSpan PrimaryHoldRemaining => guard.Remaining;

    /// <summary>The hold ran out, so the primary button is asked again whether it is on.</summary>
    public void PrimaryHoldEnded() => OnPropertyChanged(nameof(CanPrimary));

    /// <summary>
    /// The guard of the first button. The dialog tells it when a pointer presses that button, and asks it before a click acts, so
    /// that the second click of a double click does not confirm the next step also when this thread handles it after the hold.
    /// </summary>
    public StepGuard Guard => guard;

    /// <summary>
    /// Whether Enter presses the first button. In the step that asks for the name it reviews the name, as a person expects, and
    /// it never closes the dialog and loses what was typed. In the consent, and while nothing can be reviewed, Cancel is the
    /// default.
    /// </summary>
    public bool PrimaryIsDefault => IsAvailable && IsEditStep;

    partial void OnStepChanged(ImageTagStep value) => guard.Start();

    /// <summary>
    /// Whether Enter in the name box reviews the name. It does what the first button does, so it does nothing while that button is
    /// off, and it never closes the dialog. A held key repeats, and a repeat is not another press: the first press moves to the
    /// consent, and the repeats would land on Cancel there.
    /// </summary>
    public bool EnterReviews(bool isRepeat) => !isRepeat && CanReview && !guard.IsHolding;

    public string StepTitle => strings.GetString(IsReviewStep ? "ImageTagConfirmationTitle" : "ImageTagStepEditTitle");
    public string PrimaryButtonText => strings.GetString(IsReviewStep ? "ImageTagConfirm" : "ImageTagReviewButton");
    public string BackButtonText => strings.GetString("ImageTagBack");

    /// <summary>The consent: the exact image, the exact name and the session. Adding the tag needs nothing else.</summary>
    public string ReviewMessage => string.Format(System.Globalization.CultureInfo.CurrentCulture,
        strings.GetString("ImageTagConfirmationMessage"), SourceId, Reference, SessionText);

    /// <summary>
    /// One line in the review when the person typed a longer name than the one that WSLc lists, such as the long name of an
    /// official image of Docker Hub. It says what the list will show, which is the name that the review names. Empty in every
    /// other case.
    /// </summary>
    public string ListedNote => IsReviewStep && !string.Equals(Reference, TargetReference.Trim(), StringComparison.Ordinal)
        ? string.Format(System.Globalization.CultureInfo.CurrentCulture, strings.GetString("ImageTagListedAs"), Reference)
        : "";

    partial void OnTargetReferenceChanged(string value) => Error = "";

    public ImageMutationPlan CreatePlan()
    {
        if (!IsAvailable)
            throw new InvalidOperationException(UnavailableReason);
        return ImageMutationPlanner.CreateTagPlan(inventory, Source.Id, TargetReference.Trim());
    }

    /// <summary>
    /// Checks the name against the list that this window has read and moves to the review. A name that another image has is
    /// refused here with the name and the short ID of that image, and so is a name that can't be a tag. Nothing is sent: the
    /// list is read again right before the change, and that read decides.
    /// </summary>
    /// <returns>True when the dialog is now in the review step.</returns>
    public bool TryReview()
    {
        if (!CanReview)
            return false;
        if (ImageTagHolder.Of(inventory, Source.Id, Reference) is { } holder)
        {
            Error = HeldByAnotherImage(Reference, holder.Id, ImageTagHolder.OtherNameOf(inventory, holder, Reference));
            return false;
        }
        try
        {
            CreatePlan();
        }
        catch (Exception error)
        {
            Error = DraftError(error);
            return false;
        }
        Error = "";
        Step = ImageTagStep.Review;
        return true;
    }

    /// <summary>Back to the name, with what was typed, so that it can be changed.</summary>
    public void Back()
    {
        if (IsReviewStep)
            Step = ImageTagStep.Edit;
    }

    public string HeldByAnotherImage(string reference, string holderId, string? otherName) => otherName is null
        ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
            strings.GetString("ImageTagHeldByAnotherUnnamed"), reference, ImageIdText.Shorten(holderId))
        : string.Format(System.Globalization.CultureInfo.CurrentCulture,
            strings.GetString("ImageTagHeldByAnother"), reference, otherName, ImageIdText.Shorten(holderId));

    public string DraftError(Exception error) =>
        strings.GetString(error is ArgumentException
            ? "ImageTagInvalidReference"
            : "ImageTagDraftError");

    /// <summary>
    /// What the page's result banner says about the tag. Everything that stopped before WSLc was asked says that nothing was
    /// changed; what happened after it was asked and can't be confirmed is called unknown, and never asks for a repeat.
    /// </summary>
    public OperationReport Report(ImageTagRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var result = run.Result;
        var item = result.Items.Single();
        var reference = Reference;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        // The texts of the refusals say that nothing was sent or changed.
        OperationReport NotAdded(string detail, OperationResult kind = OperationResult.Failed) =>
            new(kind, strings.GetString("ImageTagTitleNotAdded"), detail, NothingChanged: true);
        return item.ErrorCode switch
        {
            nameof(ImageTagExecutionOutcome.AlreadyTagged) => new(OperationResult.Succeeded,
                strings.GetString("ImageTagTitleAlreadyTagged"),
                string.Format(culture, strings.GetString("ImageTagResultAlreadyTagged"), reference), NothingChanged: true),
            nameof(ImageTagExecutionOutcome.HeldByAnotherImage) => NotAdded(run.Holder is { } holder
                ? HeldByAnotherImage(reference, holder.ImageId, holder.OtherName) + " " + strings.GetString("OutcomeNothingChanged")
                : strings.GetString("ImageTagNotStarted")),
            nameof(ImageTagExecutionOutcome.SessionUnavailable) => NotAdded(strings.GetString("ImageTagSessionUnavailable")),
            nameof(ImageTagExecutionOutcome.TagPlanStale) => NotAdded(strings.GetString("ImageTagPlanStale")),
            nameof(ImageTagExecutionOutcome.NotStarted) => NotAdded(strings.GetString("ImageTagNotStarted")),
            // The ways in which the tag was not sent, as the port and the owner of the SDK route name them. Each says that nothing
            // went to WSLc, so none is an unknown outcome.
            ImageTagNotSentReasons.NoOwner or ImageTagNotSentReasons.OwnerSessionMismatch or ImageTagNotSentReasons.SessionGone =>
                NotAdded(strings.GetString("ImageTagSessionUnavailable")),
            ImageTagNotSentReasons.OwnerBusy => NotAdded(strings.GetString("ImageTagOwnerBusy")),
            ImageTagNotSentReasons.NotSent => NotAdded(strings.GetString("ImageTagNotStarted")),
            _ when result.IsSuccess => new(OperationResult.Succeeded, strings.GetString("ImageTagTitleAdded"),
                string.Format(culture, strings.GetString("ImageTagResultAdded"), reference, ImageIdText.Shorten(SourceId))),
            _ when item.Status == ImageMutationItemStatus.NotAttempted && result.WasCanceled =>
                NotAdded(strings.GetString("ImageTagCanceled"), OperationResult.Canceled),
            _ => OperationReport.Unknown(strings, reference)
        };
    }
}

/// <summary>The image that holds the name that the person asked for, as the list read right before the change showed it.</summary>
/// <param name="OtherName">What else the image is called, or null when the name is its only one.</param>
public sealed record ImageTagHolderInfo(string ImageId, string? OtherName);

/// <summary>What the host did for one reviewed tag: the result of the change and the read of the list that followed it.</summary>
public sealed record ImageTagRun(
    ImageMutationExecutionResult Result, InventoryRefresh Refresh, ImageTagHolderInfo? Holder = null)
{
    /// <summary>
    /// True when the tag can have gone out, so that the list is read once. A change that stopped before WSLc was asked, or found
    /// that the image already had the name, leaves the list as it is.
    /// </summary>
    public bool MayHaveChanged => Result.Items.Any(item =>
        item.Status != ImageMutationItemStatus.NotAttempted &&
        item.ErrorCode != nameof(ImageTagExecutionOutcome.AlreadyTagged));
}
