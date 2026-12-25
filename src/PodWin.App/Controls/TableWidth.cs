using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App.Controls;

/// <summary>
/// Keeps the rows of a table in a dialog as wide as its heading. A dialog measures its content at the widest size that it may
/// take, and then shows it at the size that the content needs. A long text without a break, such as an ID, keeps the width
/// that it was measured with, so its column took room from the others and stood beside its name.
/// </summary>
internal static class TableWidth
{
    public static void FollowHeading(FrameworkElement heading, params ListView[] lists) =>
        heading.SizeChanged += (_, args) =>
        {
            foreach (var list in lists)
                list.Width = args.NewSize.Width;
        };
}