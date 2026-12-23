using Microsoft.UI.Xaml;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ConsentLayout
{
    /// <param name="beforeExplanation">A control that belongs between the facts and the explanation, such as a choice.</param>
    public static UIElement Build(ConsentContent content, UIElement? beforeExplanation = null) =>
        new ConsentLayoutView(content, beforeExplanation);
}
