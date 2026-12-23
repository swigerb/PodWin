using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App;

/// <summary>
/// The content of a review that is only text. The template of a ContentDialog does not scroll its content, so a message that is
/// taller than the window (900 x 640, 200% text, the longest language) would be cut off, and a person who can't see the rest
/// would confirm what they could not read. A scroll viewer as the content gets the height that the template leaves for it, scrolls
/// what does not fit, and takes the keyboard like the shared consent layout does.
/// </summary>
internal static class ScrollingReviewText
{
    public const string AutomationId = "ReviewTextScroll";

    public static ScrollViewer Build(string text, string name)
    {
        var scroll = new ScrollViewer
        {
            IsTabStop = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
        };
        AutomationProperties.SetAutomationId(scroll, AutomationId);
        AutomationProperties.SetName(scroll, name);
        return scroll;
    }
}
