namespace PodWin.Presentation;

/// <summary>Decides which prerequisite chrome the shared notice shows for the notice actually displayed.</summary>
public readonly record struct PrerequisiteNoticeVisibility(bool ShowChecklist, bool ShowActions, bool ShowHelpLink)
{
    public static PrerequisiteNoticeVisibility For(
        bool displayedIsDiscoveryNotice, bool hasChecklist, bool hasHelpLink) =>
        For(displayedIsDiscoveryNotice, hasChecklist, hasHelpLink, canRetry: true);

    public static PrerequisiteNoticeVisibility For(
        bool displayedIsDiscoveryNotice, bool hasChecklist, bool hasHelpLink, bool canRetry) =>
        new(displayedIsDiscoveryNotice && hasChecklist,
            displayedIsDiscoveryNotice && hasChecklist && canRetry,
            displayedIsDiscoveryNotice && hasHelpLink && !hasChecklist);
}
