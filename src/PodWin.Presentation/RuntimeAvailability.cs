namespace PodWin.Presentation;

public enum RuntimeAvailability
{
    Available,
    PrerequisitesBlocked,
    UnavailableOnThisPc
}

public static class RuntimeAvailabilityText
{
    public static string EmptyTitle(IUiStrings strings, RuntimeAvailability availability) =>
        strings.GetString(availability == RuntimeAvailability.UnavailableOnThisPc
            ? "RuntimeUnavailableEmptyTitle"
            : "PrerequisiteBlockedEmptyTitle");

    public static string EmptySubtitle(IUiStrings strings, RuntimeAvailability availability) =>
        strings.GetString(availability == RuntimeAvailability.UnavailableOnThisPc
            ? "RuntimeUnavailableEmptySubtitle"
            : "PrerequisiteBlockedEmptySubtitle");

    public static string GuideLink(IUiStrings strings, RuntimeAvailability availability) =>
        availability == RuntimeAvailability.UnavailableOnThisPc
            ? strings.GetString("RuntimeUnavailableGuideLink")
            : "";
}
