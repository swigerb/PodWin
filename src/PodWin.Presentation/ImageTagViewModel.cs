using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ImageTagExecutionOutcome
{
    AlreadyTagged,
    SessionUnavailable,
    TagPlanStale,
    NotStarted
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
}

public sealed partial class ImageTagViewModel(
    IUiStrings strings,
    Inventory inventory,
    ImageSummary source,
    RuntimeSession targetSession,
    bool isAvailable,
    string unavailableReason) : ObservableObject
{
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
    public partial string TargetReference { get; set; } = "";

    public bool CanReview => IsAvailable && !string.IsNullOrWhiteSpace(TargetReference);

    public ImageMutationPlan CreatePlan()
    {
        if (!IsAvailable)
            throw new InvalidOperationException(UnavailableReason);
        return ImageMutationPlanner.CreateTagPlan(inventory, Source.Id, TargetReference.Trim());
    }

    public string DraftError(Exception error) =>
        strings.GetString(error is ArgumentException
            ? "ImageTagInvalidReference"
            : "ImageTagDraftError");

    public string OutcomeText(ImageMutationExecutionResult result)
    {
        var item = result.Items.Single();
        return item.ErrorCode switch
        {
            nameof(ImageTagExecutionOutcome.AlreadyTagged) => strings.GetString("ImageTagAlreadyTagged"),
            nameof(ImageTagExecutionOutcome.SessionUnavailable) => strings.GetString("ImageTagSessionUnavailable"),
            nameof(ImageTagExecutionOutcome.TagPlanStale) => strings.GetString("ImageTagPlanStale"),
            nameof(ImageTagExecutionOutcome.NotStarted) => strings.GetString("ImageTagNotStarted"),
            _ when result.IsSuccess => strings.GetString("ImageTagSucceeded"),
            _ when item.Status == ImageMutationItemStatus.NotAttempted && result.WasCanceled =>
                strings.GetString("ImageTagCanceled"),
            _ => strings.GetString("ImageTagUnknownOutcome")
        };
    }
}
