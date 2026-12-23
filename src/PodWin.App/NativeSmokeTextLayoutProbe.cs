#if PODWIN_UI_SMOKE
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace PodWin.App;

internal static class NativeSmokeTextLayoutProbe
{
    public const string ContainerDetailsRevealLabelAutomationId = "ContainerDetailsRevealLabel";
    public const string ContainerDetailsCopyJsonLabelAutomationId = "ContainerDetailsCopyJsonLabel";
    public const string NetworksEndpointsLabelAutomationId = "NetworksEndpointsLabel";
    public const string NetworksCopyIdLabelAutomationId = "NetworksCopyIdLabel";
    public const string AgentMcpBadgeAutomationId = "AgentMcpBadge";

    public static void Attach(FrameworkElement root, string automationId)
    {
        root.LayoutUpdated += TryAttach;
        TryAttach(root, EventArgs.Empty);

        void TryAttach(object? sender, object args)
        {
            var target = FindByAutomationId(root, automationId);
            if (target is null)
                return;
            root.LayoutUpdated -= TryAttach;
            target.LayoutUpdated += (_, _) => Publish(target);
            Publish(target);
        }
    }

    public static void AttachAll(FrameworkElement root, string automationId)
    {
        var attached = new ConditionalWeakTable<TextBlock, object>();
        root.LayoutUpdated += TryAttachAll;
        TryAttachAll(root, EventArgs.Empty);

        void TryAttachAll(object? sender, object args)
        {
            foreach (var target in FindAllByAutomationId(root, automationId))
            {
                if (!attached.TryAdd(target, new object()))
                    continue;
                target.LayoutUpdated += (_, _) => Publish(target);
                Publish(target);
            }
        }
    }

    private static void Publish(TextBlock text)
    {
        if (text.ActualWidth <= 0 || text.ActualHeight <= 0)
            return;

        var natural = new TextBlock
        {
            Text = text.Text,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            FontFamily = text.FontFamily,
            FontSize = text.FontSize,
            FontStretch = text.FontStretch,
            FontStyle = text.FontStyle,
            FontWeight = text.FontWeight,
            CharacterSpacing = text.CharacterSpacing,
            FlowDirection = text.FlowDirection,
            LineHeight = text.LineHeight,
            Padding = text.Padding,
            TextAlignment = text.TextAlignment,
            TextLineBounds = text.TextLineBounds,
            Style = text.Style
        };
        natural.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var naturalSize = natural.DesiredSize;
        var scale = text.XamlRoot?.RasterizationScale ?? 1;
        var automationId = AutomationProperties.GetAutomationId(text);
        var parentSlotWidth = LayoutInformation.GetLayoutSlot(text).Width;
        if (parentSlotWidth <= 0)
            parentSlotWidth = text.ActualWidth;
        var status =
            $"NativeSmokeTextLayout;AutomationId={automationId};" +
            $"ProbeInstance={RuntimeHelpers.GetHashCode(text)};" +
            $"NaturalWidth={Format(naturalSize.Width)};" +
            $"NaturalHeight={Format(naturalSize.Height)};RenderedWidth={Format(text.ActualWidth)};" +
            $"RenderedHeight={Format(text.ActualHeight)};ParentSlotWidth={Format(parentSlotWidth)};" +
            $"IsTextTrimmed={text.IsTextTrimmed};" +
            $"RasterizationScale={Format(scale)}";
        AutomationProperties.SetItemStatus(text, status);
    }

    private static IEnumerable<TextBlock> FindAllByAutomationId(
        DependencyObject parent, string automationId)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TextBlock text &&
                string.Equals(
                    AutomationProperties.GetAutomationId(text),
                    automationId,
                    StringComparison.Ordinal))
                yield return text;
            foreach (var descendant in FindAllByAutomationId(child, automationId))
                yield return descendant;
        }
    }

    private static TextBlock? FindByAutomationId(DependencyObject parent, string automationId)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TextBlock text &&
                string.Equals(
                    AutomationProperties.GetAutomationId(text),
                    automationId,
                    StringComparison.Ordinal))
                return text;
            if (FindByAutomationId(child, automationId) is { } descendant)
                return descendant;
        }
        return null;
    }

    private static string Format(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
#endif
