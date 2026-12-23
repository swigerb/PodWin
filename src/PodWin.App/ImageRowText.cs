using PodWin.Presentation;

namespace PodWin.App;

// Static x:Bind functions in the image row template cannot reach the page, so the page hands this
// helper its injected strings before it assigns the list's ItemsSource.
public static class ImageRowText
{
    private static IUiStrings? strings;

    private static IUiStrings Strings =>
        strings ?? throw new InvalidOperationException("Image row text has not been initialized.");

    internal static void Use(IUiStrings value) => strings = value;

    public static string ActionName(string? repository, string? tag, string? id) =>
        ImagesViewModel.RowActionName(repository, tag, id, Strings);

    public static string ActionTooltip(string? repository, string? tag) =>
        ImagesViewModel.RowActionTooltip(repository, tag, Strings);

    // The bar on the Images page explains why Pull, Load and Run are unavailable, so an unavailable button has no tooltip.
    public static string? LoadOpenTooltip(bool ownerRunning) =>
        ownerRunning ? Strings.GetString("ImagesLoadOpenAvailableTooltip") : null;

    public static string? PullOpenTooltip(bool ownerRunning) =>
        ownerRunning ? Strings.GetString("ImagesPullOpenAvailableTooltip") : null;
}
