using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// Keeps room for one whole row in a dialog that has explanations above a table. While everything fits, the content is as
/// high as the dialog leaves room for and only the table scrolls. When the text above the table takes too much, the content
/// gets higher than its scroll viewer, so the person scrolls down to a row that is whole. The table is never squeezed out.
/// </summary>
/// <remarks>
/// The content is a grid with the status in the first row, the heading in the second, the lists in the third and, in a
/// dialog that has it, what can wait in the fourth. Its height limit follows the window, the text above and below the
/// table and the height of the first data row, and never the height that it has now, so it can't chase itself.
/// </remarks>
internal sealed class DialogRowRoom
{
    private readonly Grid body;
    private readonly Grid content;
    private readonly FrameworkElement? below;
    private readonly ListView[] lists;
    private double rowHeight;

    /// <param name="body">The body of the dialog, whose height limit follows the window.</param>
    /// <param name="content">The grid inside the scroll viewer.</param>
    /// <param name="below">What the body shows under the scroll viewer, or null.</param>
    /// <param name="details">The disclosure under the table, or null. What it shows when it opens comes into view.</param>
    /// <param name="lists">The lists that share the third row. One of them shows at a time.</param>
    public DialogRowRoom(Grid body, Grid content, FrameworkElement? below, Expander? details, params ListView[] lists)
    {
        this.body = body;
        this.content = content;
        this.below = below;
        this.lists = lists;
        content.MaxHeight = DialogBodyLayout.MaxBodyHeight;
        body.RegisterPropertyChangedCallback(FrameworkElement.MaxHeightProperty, (_, _) => Update());
        content.LayoutUpdated += (_, _) => Update();
        if (details is not null)
            ShowWhenOpened(details);
        foreach (var list in lists)
        {
            // An empty table takes the focus when a dialog opens, and that must not scroll the explanation out of view.
            list.BringIntoViewRequested += (sender, args) =>
                args.Handled |= ReferenceEquals(args.TargetElement, sender) && ((ListView)sender).Items.Count == 0;
        }
    }

    private static void ShowWhenOpened(Expander details)
    {
        var opening = false;
        details.Expanding += (_, _) => opening = true;
        details.Collapsed += (_, _) => opening = false;
        details.SizeChanged += (_, _) =>
        {
            if (!opening)
                return;
            opening = false;
            // The content gets its new height in the layout pass after this one, and only then is there somewhere to scroll.
            details.DispatcherQueue.TryEnqueue(() => details.StartBringIntoView(new() { AnimationDesired = false }));
        };
    }

    private void Update()
    {
        var list = lists.FirstOrDefault(candidate => candidate.Visibility == Visibility.Visible);
        if (list is null || list.Items.Count == 0)
            rowHeight = 0;
        else if (list.ContainerFromIndex(0) is FrameworkElement { ActualHeight: > 0 } row)
            rowHeight = row.ActualHeight;
        else if (rowHeight <= 0)
            rowHeight = DialogBodyLayout.UnmeasuredRowHeight;

        var under = below is null ? 0 : below.ActualHeight + body.RowSpacing;
        var rows = content.RowDefinitions;
        var aroundRow = rows.Where((_, index) => index != 2).Sum(row => row.ActualHeight) + (rows.Count - 1) * content.RowSpacing;
        var limit = DialogBodyLayout.ContentWithRowRoom(body.MaxHeight, under, aroundRow, rowHeight);
        if (Math.Abs(content.MaxHeight - limit) > 0.5)
            content.MaxHeight = limit;
    }
}
