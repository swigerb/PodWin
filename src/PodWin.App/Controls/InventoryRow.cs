using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App.Controls;

/// <summary>Where a cell goes in a stacked row. A cell without a place becomes a labeled detail.</summary>
public enum StackedPlace
{
    Detail,
    Name,
    Actions,
    Subtitle,
    SubtitleEnd
}

/// <summary>
/// One row of an inventory list. It's a plain grid while the list has room for its columns. In a stacked row the name
/// and actions share the first line, the identifier is below them, and the other cells open on request. Both layouts
/// use the same elements, so focus, menus and automation IDs survive the change.
/// </summary>
public sealed partial class InventoryRow : Grid
{
    // Long names wrap instead of being cut off, but one row can't fill the list.
    private const int stackedTextLines = 3;
    // The list's scroll bar opens over the right edge of its rows. In a stacked row that is where the buttons are.
    private const double scrollBarWidth = 12;
    public static readonly DependencyProperty PlaceProperty = DependencyProperty.RegisterAttached(
        "Place", typeof(StackedPlace), typeof(InventoryRow), new PropertyMetadata(StackedPlace.Detail));
    private readonly List<(TextBlock Label, FrameworkElement Cell)> details = [];
    private FrameworkElement[]? cells;
    private (TextBlock Cell, int MaxLines, TextWrapping Wrapping)[] columnText = [];
    private RowDetailsToggle? toggle;
    private double labelWidth;
    // The last width that the list measured this row with. The list measures a row that it has not realized without a limit
    // right after it measured it at its own width, and the stacked row wraps its text at this width then (MeasureOverride).
    private double? listWidth;

    public static StackedPlace GetPlace(DependencyObject element) => (StackedPlace)element.GetValue(PlaceProperty);
    public static void SetPlace(DependencyObject element, StackedPlace value) => element.SetValue(PlaceProperty, value);

    // Pages set the styles, because resources are looked up in XAML.
    public Style? LabelStyle { get; set; }
    public Style? ToggleStyle { get; set; }

    internal bool IsStacked { get; private set; }

    // The page's own cells in column order, read before this row adds its button and labels.
    private FrameworkElement[] Cells => cells ??= [.. Children.OfType<FrameworkElement>()];

    internal event Action<InventoryRow, bool>? ExpandRequested;

    internal void ShowColumns()
    {
        if (!IsStacked)
            return;
        if (toggle!.FocusState != FocusState.Unfocused && Cell(StackedPlace.Actions) is { } actions)
            ((actions as Control) ?? FocusManager.FindFirstFocusableElement(actions) as Control)?.Focus(toggle.FocusState);
        IsStacked = false;
        toggle.Visibility = Visibility.Collapsed;
        foreach (var (label, _) in details)
            Children.Remove(label);
        details.Clear();
        for (var index = 0; index < Cells.Length; index++)
        {
            MoveChild(Cells[index], index);
            Cells[index].Visibility = Visibility.Visible;
        }
        foreach (var (cell, maxLines, wrapping) in columnText)
            (cell.MaxLines, cell.TextWrapping) = (maxLines, wrapping);
        InvalidateMeasure();
    }

    internal void ShowStacked(InventoryRowIdentity identity, bool expanded, IReadOnlyDictionary<int, string> columnLabels)
    {
        if (toggle is null)
        {
            columnText = [.. Cells.OfType<TextBlock>().Select(cell => (cell, cell.MaxLines, cell.TextWrapping))];
            toggle = new() { Style = ToggleStyle };
            toggle.Requested += expand => ExpandRequested?.Invoke(this, expand);
            Children.Add(toggle);
        }
        if (!IsStacked)
        {
            IsStacked = true;
            foreach (var (cell, _, _) in columnText)
                (cell.MaxLines, cell.TextWrapping) = (stackedTextLines, TextWrapping.Wrap);
        }
        AutomationProperties.SetName(toggle, identity.MoreName);
        AutomationProperties.SetAutomationId(toggle, identity.MoreAutomationId);
        ToolTipService.SetToolTip(toggle, identity.MoreName);
        toggle.Visibility = Visibility.Visible;
        toggle.IsExpanded = expanded;
        if (expanded && details.Count == 0)
            AddLabels(columnLabels);
        foreach (var cell in Cells.Where(cell => GetPlace(cell) == StackedPlace.Detail))
            cell.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (label, _) in details)
            label.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        InvalidateMeasure();
    }

    internal bool HasDetailWith(DependencyObject? focused) =>
        Cells.Any(cell => GetPlace(cell) == StackedPlace.Detail && VisualTree.IsWithin(focused, cell));

    protected override Size MeasureOverride(Size availableSize)
    {
        var limit = InventoryRowLayout.StackedMeasureWidth(availableSize.Width, listWidth);
        if (double.IsFinite(availableSize.Width) && availableSize.Width > 0)
            listWidth = availableSize.Width;
        if (!IsStacked)
            return base.MeasureOverride(availableSize);
        var width = StackedWidth(limit);
        var (nameHeight, nameWidth) = MeasureLine(Cell(StackedPlace.Name), [Cell(StackedPlace.Actions), toggle], width);
        var (subtitleHeight, subtitleWidth) = MeasureLine(Cell(StackedPlace.Subtitle), [Cell(StackedPlace.SubtitleEnd)], width);
        var height = nameHeight + RowSpacing + subtitleHeight;
        var content = Math.Max(nameWidth, subtitleWidth);
        if (toggle!.IsExpanded)
        {
            foreach (var (label, _) in details)
                label.Measure(new Size(width / 2, double.PositiveInfinity));
            labelWidth = InventoryRowLayout.LabelWidth(
                details.Select(detail => detail.Label.DesiredSize.Width), width, ColumnSpacing);
            foreach (var (label, cell) in details)
            {
                cell.Measure(new Size(Math.Max(0, width - labelWidth - ColumnSpacing), double.PositiveInfinity));
                height += RowSpacing + Math.Max(label.DesiredSize.Height, cell.DesiredSize.Height);
                content = Math.Max(content, labelWidth + ColumnSpacing + cell.DesiredSize.Width);
            }
        }
        return new Size(
            InventoryRowLayout.StackedDesiredWidth(limit, content + StackedChrome),
            height + Padding.Top + Padding.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!IsStacked)
            return base.ArrangeOverride(finalSize);
        var width = StackedWidth(finalSize.Width);
        var top = Padding.Top;
        top += ArrangeLine(Cell(StackedPlace.Name), [Cell(StackedPlace.Actions), toggle], top, width) + RowSpacing;
        top += ArrangeLine(Cell(StackedPlace.Subtitle), [Cell(StackedPlace.SubtitleEnd)], top, width);
        if (toggle!.IsExpanded)
        {
            var valueWidth = Math.Max(0, width - labelWidth - ColumnSpacing);
            foreach (var (label, cell) in details)
            {
                top += RowSpacing;
                var height = Math.Max(label.DesiredSize.Height, cell.DesiredSize.Height);
                label.Arrange(new Rect(Padding.Left, top, labelWidth, height));
                cell.Arrange(new Rect(Padding.Left + labelWidth + ColumnSpacing, top,
                    Math.Min(cell.DesiredSize.Width, valueWidth), height));
                top += height;
            }
        }
        return finalSize;
    }

    private double StackedChrome => Padding.Left + Math.Max(Padding.Right, scrollBarWidth);

    private double StackedWidth(double rowWidth) => Math.Max(0, rowWidth - StackedChrome);

    private FrameworkElement? Cell(StackedPlace place) => Cells.FirstOrDefault(cell => GetPlace(cell) == place);

    // Details follow the button that opens them, so assistive technology reads them next.
    private void AddLabels(IReadOnlyDictionary<int, string> columnLabels)
    {
        foreach (var cell in Cells.Where(cell => GetPlace(cell) == StackedPlace.Detail))
        {
            var label = new TextBlock
            {
                Style = LabelStyle,
                Text = columnLabels.GetValueOrDefault(GetColumn(cell), ""),
                VerticalAlignment = VerticalAlignment.Center
            };
            Children.Add(label);
            MoveChild(cell, Children.Count - 1);
            details.Add((label, cell));
        }
    }

    private void MoveChild(FrameworkElement child, int index)
    {
        var current = Children.IndexOf(child);
        if (current != index)
            Children.Move((uint)current, (uint)index);
    }

    // The height of the line, and the width that its cells need side by side.
    private (double Height, double Width) MeasureLine(FrameworkElement? fill, FrameworkElement?[] ends, double width)
    {
        var height = 0.0;
        var needed = 0.0;
        foreach (var end in ends.OfType<FrameworkElement>())
        {
            end.Measure(new Size(width, double.PositiveInfinity));
            needed += end.DesiredSize.Width + ColumnSpacing;
            width = Math.Max(0, width - end.DesiredSize.Width - ColumnSpacing);
            height = Math.Max(height, end.DesiredSize.Height);
        }
        fill?.Measure(new Size(width, double.PositiveInfinity));
        return (Math.Max(height, fill?.DesiredSize.Height ?? 0), needed + (fill?.DesiredSize.Width ?? 0));
    }

    private double ArrangeLine(FrameworkElement? fill, FrameworkElement?[] ends, double top, double width)
    {
        var height = ends.Append(fill).OfType<FrameworkElement>().Select(cell => cell.DesiredSize.Height).DefaultIfEmpty(0).Max();
        foreach (var end in ends.OfType<FrameworkElement>().Reverse())
        {
            width -= end.DesiredSize.Width;
            end.Arrange(new Rect(Padding.Left + Math.Max(0, width), top, end.DesiredSize.Width, height));
            width -= ColumnSpacing;
        }
        fill?.Arrange(new Rect(Padding.Left, top, Math.Max(0, width), height));
        return height;
    }
}
