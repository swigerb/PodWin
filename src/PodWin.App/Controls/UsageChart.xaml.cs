using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App.Controls;

public enum UsageChartKind
{
    Percent,
    Bytes
}

/// <summary>
/// A small line chart of the last readings of one value. The lines are Polylines in the accent brush of the theme, so
/// it follows light, dark and high contrast. A missing reading ends a line and is never drawn as zero. Nothing animates,
/// so nothing depends on the Windows animation setting. The chart is hidden from UI Automation; the text next to it
/// says the newest, lowest and highest value and the scale in words.
/// </summary>
public sealed partial class UsageChart : UserControl
{
    private const double lineThickness = 2;

    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(UsageSeries), typeof(UsageChart),
        new PropertyMetadata(null, static (sender, _) => ((UsageChart)sender).Redraw()));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(UsageChartKind), typeof(UsageChart),
        new PropertyMetadata(UsageChartKind.Percent, static (sender, _) => ((UsageChart)sender).Redraw()));

    public UsageChart()
    {
        InitializeComponent();
        Plot.SizeChanged += (_, _) => Redraw();
    }

    public UsageSeries? Series
    {
        get => (UsageSeries?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public UsageChartKind Kind
    {
        get => (UsageChartKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private void Redraw()
    {
        Plot.Children.Clear();
        if (Series is not { } series || Plot.ActualWidth <= 0 || Plot.ActualHeight <= 0)
            return;

        var highest = series.Highest ?? 0;
        var scale = Kind == UsageChartKind.Bytes
            ? UsageChartGeometry.BytesScale(highest)
            : UsageChartGeometry.PercentScale(highest);
        // The stroke is as thick as the line, so the lines keep half of it inside the plot at the top and the bottom.
        var inset = lineThickness / 2;
        foreach (var segment in UsageChartGeometry.Segments(series, Plot.ActualWidth, Plot.ActualHeight - lineThickness, scale))
        {
            var points = new PointCollection();
            foreach (var point in segment)
                points.Add(new Point(point.X, point.Y + inset));
            var line = new Polyline
            {
                Points = points,
                StrokeThickness = lineThickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            line.SetBinding(Shape.StrokeProperty, new Binding
            {
                Source = LineBrush,
                Path = new PropertyPath(nameof(Border.Background))
            });
            Plot.Children.Add(line);
        }
    }
}
