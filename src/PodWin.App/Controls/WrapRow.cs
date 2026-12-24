using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App.Controls;

/// <summary>
/// A toolbar that wraps. Items keep their natural size and move to a new line when they don't fit, so large text or a
/// narrow window never squeezes them. An item with <c>FillFrom</c> takes the rest of its line, and at least that width. The
/// last item with <c>AlignEnd</c> sits at the end of its line when other items share it, and starts its line when it is alone.
/// </summary>
public sealed partial class WrapRow : Panel
{
    public static readonly DependencyProperty ColumnSpacingProperty = RegisterSpacing(nameof(ColumnSpacing));
    public static readonly DependencyProperty RowSpacingProperty = RegisterSpacing(nameof(RowSpacing));
    public static readonly DependencyProperty FillFromProperty = DependencyProperty.RegisterAttached(
        "FillFrom", typeof(double), typeof(WrapRow), new PropertyMetadata(double.NaN));
    public static readonly DependencyProperty AlignEndProperty = DependencyProperty.RegisterAttached(
        "AlignEnd", typeof(bool), typeof(WrapRow), new PropertyMetadata(false));
    private readonly List<Item> items = [];
    private readonly List<double> lineTops = [];

    public double ColumnSpacing { get => (double)GetValue(ColumnSpacingProperty); set => SetValue(ColumnSpacingProperty, value); }
    public double RowSpacing { get => (double)GetValue(RowSpacingProperty); set => SetValue(RowSpacingProperty, value); }

    /// <summary>Where the last line starts, or null while nothing is arranged.</summary>
    public double? LastLineTop { get; private set; }

    /// <summary>
    /// Where the first line that holds one of these items starts, or null while nothing is arranged or none of them is
    /// shown. Items wrap with the width of the toolbar, so the line that holds a button is not always the last one.
    /// </summary>
    public double? FirstLineTopOf(IReadOnlyCollection<UIElement> elements) => WrapLayout.FirstLineTop(
        [.. items.Select(item => item.Line)], lineTops,
        items.Select((item, index) => (item, index)).Where(pair => elements.Contains(pair.item.Element)).Select(pair => pair.index));

    public static double GetFillFrom(DependencyObject element) => (double)element.GetValue(FillFromProperty);
    public static void SetFillFrom(DependencyObject element, double value) => element.SetValue(FillFromProperty, value);
    public static bool GetAlignEnd(DependencyObject element) => (bool)element.GetValue(AlignEndProperty);
    public static void SetAlignEnd(DependencyObject element, bool value) => element.SetValue(AlignEndProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        items.Clear();
        foreach (var child in Children)
        {
            var fillFrom = GetFillFrom(child);
            // Every child is measured, a collapsed one too, with the room that it would have. A child that becomes visible is measured again
            // with that room, and the row hears of it only when its size changes from nothing to what it needs. A child that the row skipped
            // while it was collapsed, as Cancel search is until a search runs, was never measured, and it did not show.
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            if (child.Visibility == Visibility.Collapsed)
                continue;
            items.Add(new(
                child, double.IsNaN(fillFrom) ? child.DesiredSize.Width : fillFrom, !double.IsNaN(fillFrom), GetAlignEnd(child)));
        }

        var lines = WrapLayout.Lines([.. items.Select(item => item.Width)], availableSize.Width, ColumnSpacing);
        for (var index = 0; index < items.Count; index++)
            items[index].Line = lines[index];

        var width = 0.0;
        var height = 0.0;
        foreach (var line in items.GroupBy(item => item.Line))
        {
            var used = line.Sum(item => item.Width) + (line.Count() - 1) * ColumnSpacing;
            if (double.IsFinite(availableSize.Width) && line.FirstOrDefault(item => item.Fills) is { } filling)
            {
                filling.Width += Math.Max(0, availableSize.Width - used);
                filling.Element.Measure(new Size(filling.Width, double.PositiveInfinity));
                used = Math.Max(used, availableSize.Width);
            }
            width = Math.Max(width, used);
            height += line.Max(item => item.Element.DesiredSize.Height) + (line.Key == 0 ? 0 : RowSpacing);
        }
        return new Size(Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        double? lastLine = null;
        lineTops.Clear();
        foreach (var line in items.GroupBy(item => item.Line))
        {
            var row = line.ToList();
            var height = row.Max(item => item.Element.DesiredSize.Height);
            var starts = WrapLayout.Starts([.. row.Select(item => item.Width)], finalSize.Width, ColumnSpacing, row[^1].AtEnd);
            for (var index = 0; index < row.Count; index++)
                row[index].Element.Arrange(new Rect(
                    starts[index], top, Math.Min(row[index].Width, Math.Max(0, finalSize.Width - starts[index])), height));
            lastLine = top;
            lineTops.Add(top);
            top += height + RowSpacing;
        }
        LastLineTop = lastLine;
        return finalSize;
    }

    private static DependencyProperty RegisterSpacing(string name) => DependencyProperty.Register(
        name, typeof(double), typeof(WrapRow),
        new PropertyMetadata(0.0, static (sender, _) => ((WrapRow)sender).InvalidateMeasure()));

    private sealed class Item(UIElement element, double width, bool fills, bool atEnd)
    {
        public UIElement Element { get; } = element;
        public double Width { get; set; } = width;
        public bool Fills { get; } = fills;
        public bool AtEnd { get; } = atEnd;
        public int Line { get; set; }
    }
}
