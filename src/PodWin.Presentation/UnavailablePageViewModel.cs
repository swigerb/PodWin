using CommunityToolkit.Mvvm.ComponentModel;

namespace PodWin.Presentation;

public abstract partial class UnavailablePageViewModel(
    IUiStrings strings, string title, string message) : ObservableObject
{
    private readonly string unavailableTitle = title;
    private readonly string unavailableMessage = message;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(Message))]
    [NotifyPropertyChangedFor(nameof(EmptyStateLinkText))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    public partial RuntimeAvailability RuntimeAvailability { get; set; }

    public string Title => RuntimeAvailability != RuntimeAvailability.Available
        ? RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability)
        : unavailableTitle;
    public string Message => RuntimeAvailability != RuntimeAvailability.Available
        ? RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability)
        : unavailableMessage;
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsEmptyStateVisible => RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
}
