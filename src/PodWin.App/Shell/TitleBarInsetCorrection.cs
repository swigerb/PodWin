using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;
using Windows.Foundation;
using Windows.Graphics;

namespace PodWin.App.Shell;

internal sealed class TitleBarInsetCorrection
{
    private const double widthToleranceDip = 0.5;
    private readonly TitleBar titleBar;
    private readonly AppWindowTitleBar captionBar;
    private readonly WindowId windowId;
    private readonly nint windowHandle;
    private FrameworkElement? interactiveContent;
    private FrameworkElement? interactiveRightHeader;
    private XamlRoot? xamlRoot;

    public TitleBarInsetCorrection(
        TitleBar titleBar,
        AppWindowTitleBar captionBar,
        WindowId windowId,
        nint windowHandle)
    {
        this.titleBar = titleBar;
        this.captionBar = captionBar;
        this.windowId = windowId;
        this.windowHandle = windowHandle;
        titleBar.Loaded += TitleBar_Loaded;
        titleBar.SizeChanged += TitleBar_SizeChanged;
        _ = titleBar.RegisterPropertyChangedCallback(
            FrameworkElement.FlowDirectionProperty,
            (_, _) => Apply());
    }

    public void SetInteractiveElements(
        FrameworkElement content,
        FrameworkElement rightHeader)
    {
        interactiveContent = content;
        interactiveRightHeader = rightHeader;
        RefreshPassthroughRegions();
    }

    public void Apply()
    {
        AttachToXamlRoot();
        var root = xamlRoot;
        var layoutRoot = FindLayoutRoot(titleBar);
        var scale = root?.RasterizationScale ?? 0;
        if (scale <= 0 || !double.IsFinite(scale) || layoutRoot is null)
            return;

        var leftPadding = layoutRoot.FindName("LeftPaddingColumn") as ColumnDefinition;
        var rightPadding = layoutRoot.FindName("RightPaddingColumn") as ColumnDefinition;
        if (leftPadding is null || rightPadding is null)
            return;

        var (left, right) = TitleBarLayout.CorrectedInsets(
            captionBar.LeftInset,
            captionBar.RightInset,
            scale,
            titleBar.FlowDirection == FlowDirection.RightToLeft);
        SetWidth(leftPadding, left);
        SetWidth(rightPadding, right);
    }

    public void RefreshPassthroughRegions()
    {
        if (!titleBar.IsLoaded ||
            titleBar.XamlRoot is not { Content: UIElement coordinateRoot } root)
            return;

        var layoutRoot = FindLayoutRoot(titleBar);
        if (layoutRoot is null)
            return;

        var scale = root.RasterizationScale;
        if (!double.IsFinite(scale) || scale <= 0)
            return;

        var elements = InteractiveElements(layoutRoot).ToArray();
        var content = coordinateRoot as FrameworkElement;
        var width = Math.Max(1, (int)Math.Ceiling((content?.ActualWidth ?? titleBar.ActualWidth) * scale));
        var height = Math.Max(1, (int)Math.Ceiling((content?.ActualHeight ?? titleBar.ActualHeight) * scale));
        var regions = elements.Select(element =>
                ToPhysicalRect(
                    element,
                    coordinateRoot,
                    scale,
                    width,
                    height,
                    titleBar.FlowDirection == FlowDirection.RightToLeft))
            .Where(rect => rect.Width > 0 && rect.Height > 0)
            .ToArray();
        if (regions.Length == 0)
            return;

        InputNonClientPointerSource.GetForWindowId(windowId)
            .SetRegionRects(NonClientRegionKind.Passthrough, regions);
    }

    public void RestoreActiveStates()
    {
        var layoutRoot = FindLayoutRoot(titleBar);
        if (layoutRoot is null)
            return;

        RestoreVisibleState(layoutRoot, "PART_BackButton", "BackButtonVisible");
        RestoreVisibleState(layoutRoot, "PART_PaneToggleButton", "PaneToggleButtonVisible");
        RestoreVisibleState(layoutRoot, "PART_LeftHeaderPresenter", "LeftHeaderVisible");
        RestoreVisibleState(layoutRoot, "PART_Icon", "IconVisible");
        RestoreVisibleState(layoutRoot, "PART_TitleText", "TitleTextVisible");
        RestoreVisibleState(layoutRoot, "PART_SubtitleText", "SubtitleTextVisible");
        RestoreVisibleState(layoutRoot, "PART_ContentPresenterGrid", "ContentVisible");
        RestoreVisibleState(layoutRoot, "PART_RightHeaderPresenter", "RightHeaderVisible");
    }

    public void ApplyDeactivatedStates()
    {
        var layoutRoot = FindLayoutRoot(titleBar);
        if (layoutRoot is null)
            return;

        RestoreVisibleState(layoutRoot, "PART_BackButton", "BackButtonDeactivated");
        RestoreVisibleState(layoutRoot, "PART_PaneToggleButton", "PaneToggleButtonDeactivated");
        RestoreVisibleState(layoutRoot, "PART_LeftHeaderPresenter", "LeftHeaderDeactivated");
        RestoreVisibleState(layoutRoot, "PART_Icon", "IconDeactivated");
        RestoreVisibleState(layoutRoot, "PART_TitleText", "TitleTextDeactivated");
        RestoreVisibleState(layoutRoot, "PART_SubtitleText", "SubtitleTextDeactivated");
        RestoreVisibleState(layoutRoot, "PART_ContentPresenterGrid", "ContentDeactivated");
        RestoreVisibleState(layoutRoot, "PART_RightHeaderPresenter", "RightHeaderDeactivated");
    }

    public void RefreshActivationState() =>
        ApplyActivationState(GetForegroundWindow() == windowHandle);

    public void ApplyActivationState(bool active)
    {
        if (active)
            RestoreActiveStates();
        else
            ApplyDeactivatedStates();
    }

    private void TitleBar_Loaded(object sender, RoutedEventArgs args) => Apply();

    private void TitleBar_SizeChanged(object sender, SizeChangedEventArgs args) => Apply();

    private void AttachToXamlRoot()
    {
        var next = titleBar.XamlRoot;
        if (ReferenceEquals(xamlRoot, next))
            return;
        if (xamlRoot is not null)
            xamlRoot.Changed -= XamlRoot_Changed;
        xamlRoot = next;
        if (xamlRoot is not null)
            xamlRoot.Changed += XamlRoot_Changed;
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => Apply();

    private static void SetWidth(ColumnDefinition column, double widthDip)
    {
        // Work around microsoft/microsoft-ui-xaml#10344. The guard becomes a no-op once WinUI scales the insets.
        if (column.Width.GridUnitType != GridUnitType.Pixel ||
            Math.Abs(column.Width.Value - widthDip) > widthToleranceDip)
        {
            column.Width = new GridLength(widthDip, GridUnitType.Pixel);
        }
    }

    private void RestoreVisibleState(Grid layoutRoot, string elementName, string state)
    {
        if (layoutRoot.FindName(elementName) is UIElement { Visibility: Visibility.Visible })
            _ = VisualStateManager.GoToState(titleBar, state, useTransitions: false);
    }

    private IEnumerable<FrameworkElement> InteractiveElements(Grid layoutRoot)
    {
        foreach (var name in new[] { "PART_BackButton", "PART_PaneToggleButton" })
        {
            if (layoutRoot.FindName(name) is FrameworkElement element)
                yield return element;
        }
        if (interactiveContent is not null)
            yield return interactiveContent;
        if (titleBar.LeftHeader is FrameworkElement leftHeader)
            yield return leftHeader;
        if (interactiveRightHeader is not null)
            yield return interactiveRightHeader;
    }

    private static RectInt32 ToPhysicalRect(
        FrameworkElement element,
        UIElement coordinateRoot,
        double scale,
        int contentWidth,
        int contentHeight,
        bool rightToLeft)
    {
        var transform = element.TransformToVisual(coordinateRoot);
        var topLeft = transform.TransformPoint(new Point(0, 0));
        var bottomRight = transform.TransformPoint(
            new Point(element.ActualWidth, element.ActualHeight));
        var left = Math.Clamp(
            (int)Math.Floor(Math.Min(topLeft.X, bottomRight.X) * scale),
            0,
            contentWidth);
        var top = Math.Clamp(
            (int)Math.Floor(Math.Min(topLeft.Y, bottomRight.Y) * scale),
            0,
            contentHeight);
        var right = Math.Clamp(
            (int)Math.Ceiling(Math.Max(topLeft.X, bottomRight.X) * scale),
            0,
            contentWidth);
        var bottom = Math.Clamp(
            (int)Math.Ceiling(Math.Max(topLeft.Y, bottomRight.Y) * scale),
            0,
            contentHeight);
        var width = Math.Max(0, right - left);
        var mirroredLeft = TitleBarLayout.MirrorRegionLeft(
            left,
            width,
            contentWidth,
            rightToLeft);
        return new RectInt32(mirroredLeft, top, width, Math.Max(0, bottom - top));
    }
    private static Grid? FindLayoutRoot(DependencyObject parent)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Grid { Name: "PART_LayoutRoot" })
                return (Grid)child;
            var descendant = FindLayoutRoot(child);
            if (descendant is not null)
                return descendant;
        }
        return null;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetForegroundWindow();
}
