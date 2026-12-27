using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class UserGuideDialog : ContentDialog, IDisposable, IDialogMaxWidth
{
    private enum UserGuideLayoutState
    {
        CompactUserGuide,
        WideUserGuide
    }

    private const int maxSelectedSectionFocusRetryAttempts = 20;
    private readonly CancellationTokenSource lifetime = new();
    private readonly double paragraphSpacing;
    private readonly FontFamily monospaceFont;
    private readonly UISettings uiSettings = new();
    private bool isCompactLayout;
    private bool layoutEventsSubscribed;
    private bool preserveSelectedSectionFocus;
    private bool selectedSectionFocusRetryEnqueued;
    private bool selectedSectionFocusRetryRunning;
    private bool selectedSectionFocusRetryPending;
    private int selectedSectionFocusIndex;
    private int selectedSectionFocusRetryAttempts;

    public UserGuideDialog(IUiStrings strings, string? initialSectionTitle = null)
    {
        ViewModel = new(strings, token => File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "docs", "user-guide.rst"), token), initialSectionTitle);
        InitializeComponent();
        paragraphSpacing = GuideLayout.ColumnSpacing;
        monospaceFont = GuideTextScroll.FontFamily;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        FilterBox.GotFocus += FilterBox_GotFocus;
        GuideLayout.PreviewKeyDown += GuideLayout_InputRequested;
        GuideLayout.PointerPressed += GuideLayout_InputRequested;
        GuideLayout.SizeChanged += GuideLayout_SizeChanged;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        layoutEventsSubscribed = true;
    }

    public UserGuideViewModel ViewModel { get; }

    public double DialogMaxWidth => 760;

    private void SectionList_ContainerContentChanging(
        ListViewBase sender,
        ContainerContentChangingEventArgs args)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is UserGuideSection item
                ? UserGuideViewModel.RowAccessibleName(item)
                : "");
        if (selectedSectionFocusRetryPending && !args.InRecycleQueue &&
            args.ItemIndex == selectedSectionFocusIndex)
            ScheduleSelectedSectionFocusRetry();
    }

    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var token = lifetime.Token;
        try
        {
            await ViewModel.LoadAsync(token);
            if (ViewModel.Sections.Count > 0)
            {
                selectedSectionFocusIndex = ViewModel.SelectedSectionIndex;
                SectionList.SelectedIndex = selectedSectionFocusIndex;
                if (ViewModel.SelectedSection is not null)
                    SectionList.ScrollIntoView(ViewModel.SelectedSection);
                SectionList.UpdateLayout();
                // The dialog's initial focus pass finishes after the async guide load yields.
                await Task.Delay(TimeSpan.FromMilliseconds(50), token);
                SectionList.UpdateLayout();
                ArmSelectedSectionFocusRetry();
                preserveSelectedSectionFocus = true;
                var initialFocus = TryFocusSelectedSectionItem();
                if (!initialFocus)
                    SectionList.LayoutUpdated += SectionList_LayoutUpdated;
                ScheduleSelectedSectionFocusRetry();
                return;
            }

            // The collapsed panes cannot take focus, so land on the footer button.
            (GetTemplateChild("CloseButton") as Control)?.Focus(FocusState.Programmatic);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing the dialog cancels its local file read.
        }
        catch (Exception ex) when (
            ex is COMException or ArgumentException or InvalidOperationException)
        {
            CancelSelectedSectionFocusRetry();
            if (ViewModel.Sections.Count > 0 && !lifetime.IsCancellationRequested)
            {
                selectedSectionFocusIndex = ViewModel.SelectedSectionIndex;
                ArmSelectedSectionFocusRetry();
                preserveSelectedSectionFocus = true;
                SectionList.LayoutUpdated += SectionList_LayoutUpdated;
                ScheduleSelectedSectionFocusRetry();
            }
        }
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        UnsubscribeLayoutEvents();
        preserveSelectedSectionFocus = false;
        CancelSelectedSectionFocusRetry();
        lifetime.Cancel();
    }

    private void SectionList_LayoutUpdated(object? sender, object args) =>
        ScheduleSelectedSectionFocusRetry();

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(UserGuideViewModel.SelectedSection))
            RenderSelectedSection();
    }

    private void Sections_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ViewModel.SelectedSection = SectionList.SelectedItem as UserGuideSection;
        ScheduleSelectedTopicIntoView();
    }

    private void GuideLayout_InputRequested(object sender, RoutedEventArgs args) =>
        preserveSelectedSectionFocus = false;

    private void GuideLayout_SizeChanged(object sender, SizeChangedEventArgs args) =>
        UpdateGuideLayout(args.NewSize.Width);

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (!lifetime.IsCancellationRequested)
                    UpdateGuideLayout(GuideLayout.ActualWidth);
            }
            catch (Exception ex) when (
                ex is COMException or ArgumentException or InvalidOperationException)
            {
                CancelSelectedSectionFocusRetry();
            }
        });

    private void UpdateGuideLayout(double availableWidth)
    {
        var compact = UserGuideLayout.UseCompactLayout(
            availableWidth,
            uiSettings.TextScaleFactor,
            (double)GuideLayout.Tag);
        if (compact == isCompactLayout)
            return;

        var stateChanged = VisualStateManager.GoToState(
            GuideHost,
            compact
                ? nameof(UserGuideLayoutState.CompactUserGuide)
                : nameof(UserGuideLayoutState.WideUserGuide),
            false);
        if (!stateChanged)
            return;

        isCompactLayout = compact;
        ScheduleSelectedTopicIntoView();
    }

    // The strip shows a few topics at a time. The selected one is brought to its middle, where it is whole and the topics on both
    // sides of it show that there are more. The focus stays where it is; the retry above scrolls on its own while it runs.
    private void ScheduleSelectedTopicIntoView()
    {
        if (!isCompactLayout || selectedSectionFocusRetryPending || lifetime.IsCancellationRequested)
            return;
        DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () =>
            {
                try
                {
                    if (isCompactLayout && !lifetime.IsCancellationRequested)
                        BringSelectedTopicIntoView();
                }
                catch (Exception ex) when (
                    ex is COMException or ArgumentException or InvalidOperationException)
                {
                    // The dialog is closing or its strip is being rebuilt. The topic stays selected, and only the scrolling is left out.
                }
            });
    }

    private void BringSelectedTopicIntoView()
    {
        if (ViewModel.SelectedSection is not { } section)
            return;
        SectionList.ScrollIntoView(section);
        SectionList.UpdateLayout();
        (SectionList.ContainerFromItem(section) as ListViewItem)?.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            HorizontalAlignmentRatio = 0.5
        });
    }

    private void FilterBox_GotFocus(object sender, RoutedEventArgs args)
    {
        if (!preserveSelectedSectionFocus)
            return;
        ArmSelectedSectionFocusRetry();
        ScheduleSelectedSectionFocusRetry();
    }

    private void GuideText_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.Menu) || IsKeyDown(VirtualKey.Shift))
            return;
        var direction = args.Key switch
        {
            VirtualKey.Up or VirtualKey.PageUp => -1,
            VirtualKey.Down or VirtualKey.PageDown => 1,
            _ => 0
        };
        if (direction == 0)
            return;

        var distance = args.Key is VirtualKey.PageUp or VirtualKey.PageDown
            ? Math.Max(GuideText.LineHeight, GuideTextScroll.ViewportHeight - GuideText.LineHeight)
            : GuideText.LineHeight;
        GuideTextScroll.ChangeView(
            null, GuideTextScroll.VerticalOffset + direction * distance, null, false);
        args.Handled = true;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private void RenderSelectedSection()
    {
        GuideText.Blocks.Clear();
        foreach (var block in ViewModel.SelectedSection?.Blocks ?? [])
            GuideText.Blocks.Add(CreateParagraph(block));
    }

    private Paragraph CreateParagraph(UserGuideBlock block)
    {
        var left = block.Kind is UserGuideBlockKind.ListItem or UserGuideBlockKind.Literal
            ? paragraphSpacing
            : 0;
        var right = block.Kind == UserGuideBlockKind.Literal ? paragraphSpacing : 0;
        var paragraph = new Paragraph
        {
            Margin = new Thickness(left, 0, right, paragraphSpacing),
            TextIndent = block.Kind == UserGuideBlockKind.ListItem ? -paragraphSpacing : 0
        };
        switch (block.Kind)
        {
            case UserGuideBlockKind.Subheading:
                var bold = new Bold();
                bold.Inlines.Add(new Run { Text = block.Text });
                paragraph.Inlines.Add(bold);
                break;
            case UserGuideBlockKind.Warning:
                var icon = new FontIcon { Glyph = "\uE7BA", FontSize = GuideText.FontSize };
                AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
                paragraph.Inlines.Add(new InlineUIContainer { Child = icon });
                paragraph.Inlines.Add(new Run { Text = " " });
                var colon = block.Text.IndexOf(':');
                var warningLabel = new Bold();
                warningLabel.Inlines.Add(new Run
                {
                    Text = colon >= 0 ? block.Text[..(colon + 1)] : block.Text
                });
                paragraph.Inlines.Add(warningLabel);
                if (colon >= 0)
                    paragraph.Inlines.Add(new Run { Text = block.Text[(colon + 1)..] });
                break;
            case UserGuideBlockKind.Literal:
                paragraph.Inlines.Add(new Run { Text = block.Text, FontFamily = monospaceFont });
                break;
            case UserGuideBlockKind.Paragraph:
            case UserGuideBlockKind.ListItem:
                AppendInlines(paragraph.Inlines, block.Inlines);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(block));
        }
        return paragraph;
    }

    private void AppendInlines(InlineCollection collection, IReadOnlyList<UserGuideInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline.Kind)
            {
                case UserGuideInlineKind.Text:
                    collection.Add(new Run { Text = inline.Text });
                    break;
                case UserGuideInlineKind.Literal:
                    collection.Add(new Run { Text = inline.Text, FontFamily = monospaceFont });
                    break;
                case UserGuideInlineKind.Strong:
                    var strong = new Bold();
                    strong.Inlines.Add(new Run { Text = inline.Text });
                    collection.Add(strong);
                    break;
                case UserGuideInlineKind.Hyperlink:
                    if (UserGuideDocument.TryCreateSafeHttpsUri(inline.Target, out var uri))
                    {
                        var hyperlink = new Hyperlink
                        {
                            UnderlineStyle = UnderlineStyle.Single
                        };
                        hyperlink.Inlines.Add(new Run { Text = inline.Text });
                        hyperlink.Inlines.Add(new Run
                        {
                            Text = " " + UserGuideViewModel.ExternalLinkGlyph,
                            FontFamily = UserGuideErrorIcon.FontFamily
                        });
                        hyperlink.Click += async (_, _) => await LaunchGuideLinkAsync(uri);
                        AutomationProperties.SetName(hyperlink, ViewModel.ExternalLinkAccessibleName(inline.Text));
                        AutomationProperties.SetAutomationId(hyperlink, "UserGuideExternalLink");
                        AutomationProperties.SetAccessibilityView(hyperlink, AccessibilityView.Content);
                        ToolTipService.SetToolTip(hyperlink, uri.AbsoluteUri);
                        collection.Add(hyperlink);
                    }
                    else
                        collection.Add(new Run { Text = inline.Text });
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(inlines));
            }
        }
    }

    private async Task LaunchGuideLinkAsync(Uri uri)
    {
        if (lifetime.IsCancellationRequested ||
            !UserGuideDocument.TryCreateSafeHttpsUri(uri.AbsoluteUri, out var safeUri))
            return;
        try
        {
            var operation = Launcher.LaunchUriAsync(safeUri);
            using var registration = lifetime.Token.Register(operation.Cancel);
            if (!await operation)
                ViewModel.ReportExternalLinkFailure(safeUri);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            ViewModel.ReportExternalLinkFailure(safeUri);
        }
    }

    private bool TryFocusSelectedSectionItem()
    {
        if (ViewModel.SelectedSection is not null)
        {
            SectionList.ScrollIntoView(ViewModel.SelectedSection);
            SectionList.UpdateLayout();
        }
        var item = SectionList.ContainerFromIndex(selectedSectionFocusIndex) as ListViewItem;
        if (item is null || item.ActualWidth <= 0 || item.ActualHeight <= 0 ||
            (isCompactLayout ? SectionList.ActualWidth : SectionList.ActualHeight) <= 0)
            return false;
        item = SectionList.ContainerFromIndex(selectedSectionFocusIndex) as ListViewItem;
        if (item is null || item.XamlRoot is null ||
            item.ActualWidth <= 0 || item.ActualHeight <= 0 ||
            ItemsControl.ItemsControlFromItemContainer(item) != SectionList)
            return false;
        item.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            HorizontalAlignmentRatio = isCompactLayout ? 0.5 : 0,
            VerticalAlignmentRatio = isCompactLayout ? 0 : 0.5
        });
        var focused = item.Focus(FocusState.Programmatic);
        item.UpdateLayout();
        var bounds = item.TransformToVisual(SectionList).TransformBounds(
            new Rect(0, 0, item.ActualWidth, item.ActualHeight));
        var fullyVisible = UserGuideLayout.IsSelectedItemFullyVisible(
            isCompactLayout,
            bounds.Left,
            bounds.Top,
            bounds.Right,
            bounds.Bottom,
            SectionList.ActualWidth,
            SectionList.ActualHeight);
#if PODWIN_UI_SMOKE
        AutomationProperties.SetItemStatus(
            item, focused && fullyVisible ? "NativeSmokeFocusGranted" : "NativeSmokeFocusRequested");
#endif
        return focused && fullyVisible;
    }

    private void ScheduleSelectedSectionFocusRetry()
    {
        if (!selectedSectionFocusRetryPending || selectedSectionFocusRetryEnqueued ||
            lifetime.IsCancellationRequested)
            return;

        selectedSectionFocusRetryEnqueued = true;
        if (DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    selectedSectionFocusRetryEnqueued = false;
                    try
                    {
                        RetrySelectedSectionFocus();
                    }
                    catch (Exception ex) when (
                        ex is COMException or ArgumentException or InvalidOperationException)
                    {
                        CancelSelectedSectionFocusRetry();
                    }
                }))
            return;

        selectedSectionFocusRetryEnqueued = false;
    }

    private void RetrySelectedSectionFocus()
    {
        if (!selectedSectionFocusRetryPending || selectedSectionFocusRetryRunning)
            return;

        selectedSectionFocusRetryRunning = true;
        try
        {
            if (lifetime.IsCancellationRequested || !CanRetrySelectedSectionFocus() ||
                ++selectedSectionFocusRetryAttempts > maxSelectedSectionFocusRetryAttempts)
            {
                CancelSelectedSectionFocusRetry();
                return;
            }
            preserveSelectedSectionFocus = true;
            if (TryFocusSelectedSectionItem())
                CancelSelectedSectionFocusRetry();
        }
        finally
        {
            selectedSectionFocusRetryRunning = false;
        }
    }

    private bool CanRetrySelectedSectionFocus()
    {
        var focusedElement = SectionList.XamlRoot is { } root
            ? FocusManager.GetFocusedElement(root)
            : null;
        return focusedElement is null
            || ReferenceEquals(focusedElement, this)
            || ReferenceEquals(focusedElement, SectionList)
            || ReferenceEquals(focusedElement, SectionList.ContainerFromIndex(selectedSectionFocusIndex))
            || ReferenceEquals(focusedElement, FilterBox);
    }

    private void CancelSelectedSectionFocusRetry()
    {
        if (!selectedSectionFocusRetryPending)
            return;
        selectedSectionFocusRetryPending = false;
        SectionList.LayoutUpdated -= SectionList_LayoutUpdated;
    }

    private void ArmSelectedSectionFocusRetry()
    {
        selectedSectionFocusRetryAttempts = 0;
        selectedSectionFocusRetryPending = true;
    }

    public void Dispose()
    {
        UnsubscribeLayoutEvents();
        CancelSelectedSectionFocusRetry();
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        lifetime.Cancel();
        lifetime.Dispose();
    }

    private void UnsubscribeLayoutEvents()
    {
        if (!layoutEventsSubscribed)
            return;

        layoutEventsSubscribed = false;
        GuideLayout.SizeChanged -= GuideLayout_SizeChanged;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
    }
}
