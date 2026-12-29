using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

internal interface IDialogViewport
{
    DialogViewport Viewport { get; }
}

/// <summary>
/// Sizes a tall dialog body between 640 and 820 DIPs, never taller than the window. The ContentDialog itself stays
/// window-sized so its template remains centered; only the template's BackgroundElement is clamped. The body keeps
/// a starred sections row and a scale-aware chrome allowance while the open-time section allowance is retained.
/// </summary>
internal sealed class DialogViewport
{
    public const double MinBodyHeight = DialogBodyLayout.MinBodyHeight;
    public const double MaxBodyHeight = DialogBodyLayout.MaxBodyHeight;

    private readonly ContentDialog dialog;
    private readonly FrameworkElement body;
    private readonly FrameworkElement header;
    private readonly FrameworkElement? sectionBar;
    private readonly RowDefinition? sectionsRow;
    private readonly bool hasDialogButtons;
    private readonly UISettings uiSettings = new();
#if PODWIN_UI_SMOKE
    private FrameworkElement? statusOwner;
#endif
    private XamlRoot? observedRoot;
    private FrameworkElement? observedHost;
    private ScrollViewer? contentHost;
    private FrameworkElement? backgroundElement;
    private double allowance = MaxBodyHeight;
    private double textScaleFactor = 1;
#if PODWIN_UI_SMOKE
    private string viewportStatus = "";
#endif

    public DialogViewport(
        ContentDialog dialog,
        FrameworkElement body,
        FrameworkElement header,
        FrameworkElement? sectionBar,
        RowDefinition? sectionsRow,
        bool hasDialogButtons = true)
    {
        this.dialog = dialog;
        this.body = body;
        this.header = header;
        this.sectionBar = sectionBar;
        this.sectionsRow = sectionsRow;
        this.hasDialogButtons = hasDialogButtons;
        dialog.Opened += Dialog_Opened;
        dialog.Closed += Dialog_Closed;
    }

    public void Fit(XamlRoot xamlRoot)
    {
        textScaleFactor = uiSettings.TextScaleFactor;
        var (min, max) = DialogBodyLayout.Bounds(
            xamlRoot.Size.Height, textScaleFactor, hasDialogButtons: hasDialogButtons);
        ApplyBounds(min, max);
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (observedRoot is not null || dialog.XamlRoot is not { } xamlRoot)
            return;
        observedRoot = xamlRoot;
        observedHost = xamlRoot.Content as FrameworkElement;
        contentHost = FindContentHost(body);
        backgroundElement = FindBackgroundElement(body);
        allowance = body.MaxHeight;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        Clamp(xamlRoot.Size.Height);
        body.SizeChanged += DialogPart_SizeChanged;
        header.SizeChanged += DialogPart_SizeChanged;
        if (sectionBar is not null)
            sectionBar.SizeChanged += DialogPart_SizeChanged;
        if (observedHost is not null)
            observedHost.SizeChanged += RootContent_SizeChanged;
        xamlRoot.Changed += XamlRoot_Changed;
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) =>
        Clamp(sender.Size.Height);

    private void RootContent_SizeChanged(object sender, SizeChangedEventArgs args) =>
        Clamp(args.NewSize.Height);

    private void DialogPart_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (observedRoot is not null)
            Clamp(observedRoot.Size.Height);
    }

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        dialog.DispatcherQueue.TryEnqueue(() =>
        {
            if (observedRoot is null)
                return;
            textScaleFactor = sender.TextScaleFactor;
            Clamp(observedRoot.Size.Height);
        });

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        if (observedRoot is not null)
            observedRoot.Changed -= XamlRoot_Changed;
        if (observedHost is not null)
            observedHost.SizeChanged -= RootContent_SizeChanged;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        body.SizeChanged -= DialogPart_SizeChanged;
        header.SizeChanged -= DialogPart_SizeChanged;
        if (sectionBar is not null)
            sectionBar.SizeChanged -= DialogPart_SizeChanged;
        observedRoot = null;
        observedHost = null;
        contentHost = null;
        backgroundElement = null;
    }

    private void Clamp(double rootHeight)
    {
        var (min, max) = DialogBodyLayout.Clamp(allowance, rootHeight, textScaleFactor, hasDialogButtons);
        ApplyBounds(min, max);
    }

    private void ApplyBounds(double min, double max)
    {
        SetIfChanged(body.MinHeight, min, value => body.MinHeight = value);
        SetIfChanged(body.MaxHeight, max, value => body.MaxHeight = value);
        if (sectionsRow is not null &&
            (sectionsRow.Height.GridUnitType != GridUnitType.Star ||
             Math.Abs(sectionsRow.Height.Value - 1) > 0.0001))
            sectionsRow.Height = new GridLength(1, GridUnitType.Star);
        dialog.ClearValue(FrameworkElement.MaxHeightProperty);
        dialog.Resources.Remove("ContentDialogMaxHeight");
        var total = max + DialogBodyLayout.ChromeAllowance(textScaleFactor, hasDialogButtons);
        if (backgroundElement is not null)
            SetIfChanged(backgroundElement.MaxHeight, total, value => backgroundElement.MaxHeight = value);
#if PODWIN_UI_SMOKE
        var nextStatus =
            $"Pinned=True; Header={header.ActualHeight:0.0}; Tabs={sectionBar?.ActualHeight ?? 0:0.0}; " +
            $"BodyMin={body.MinHeight}; BodyMax={body.MaxHeight}; BodyHeight={body.Height}; " +
            $"BodyActual={body.ActualHeight}; HostMax={contentHost?.MaxHeight}; " +
            $"HostActual={contentHost?.ActualHeight}; BackgroundMax={backgroundElement?.MaxHeight}; " +
            $"DialogMax={dialog.MaxHeight}; TextScale={textScaleFactor}";
        if (!string.Equals(viewportStatus, nextStatus, StringComparison.Ordinal))
        {
            viewportStatus = nextStatus;
            PublishViewportStatus();
        }
#endif
    }

#if PODWIN_UI_SMOKE
    private void PublishViewportStatus()
    {
        if (string.IsNullOrEmpty(viewportStatus))
            return;
        statusOwner ??= FindStatusOwner(header);
        if (statusOwner is not null)
            AutomationProperties.SetItemStatus(statusOwner, viewportStatus);
        if (sectionBar is not null)
            AutomationProperties.SetItemStatus(sectionBar, viewportStatus);
        if (contentHost is not null)
            AutomationProperties.SetItemStatus(contentHost, viewportStatus);
    }
#endif

    private static void SetIfChanged(double current, double value, Action<double> set)
    {
        if (!IsClose(current, value))
            set(value);
    }

    private static bool IsClose(double first, double second) =>
        first.Equals(second) ||
        double.IsPositiveInfinity(first) && double.IsPositiveInfinity(second) ||
        Math.Abs(first - second) < 0.0001;

#if PODWIN_UI_SMOKE
    private static FrameworkElement? FindStatusOwner(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element &&
                AutomationProperties.GetAutomationId(element).EndsWith("HeaderName", StringComparison.Ordinal))
                return element;
            if (FindStatusOwner(child) is { } descendant)
                return descendant;
        }
        return null;
    }
#endif

    private static ScrollViewer? FindContentHost(DependencyObject child)
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent is not null;
            parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer scroll &&
                (scroll.Name == "ContentScrollViewer" ||
                 AutomationProperties.GetAutomationId(scroll) == "ContentScrollViewer"))
                return scroll;
        }
        return null;
    }

    private static FrameworkElement? FindBackgroundElement(DependencyObject child)
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent is not null;
            parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is FrameworkElement element &&
                element.Name == "BackgroundElement")
                return element;
        }
        return null;
    }
}
