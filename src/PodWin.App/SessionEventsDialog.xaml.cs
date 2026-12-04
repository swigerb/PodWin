using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class SessionEventsDialog : ContentDialog, IAsyncDisposable
{
    private readonly IUiStrings strings;
    private readonly RuntimeSession target;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer refreshRowsTimer;
    private bool disposed;
    public SessionEventsViewModel ViewModel { get; }
    public string CapNote => strings.GetString("SessionEventsCapNote");
    public SessionEventsDialog(
        XamlRoot xamlRoot, RuntimeSession target, IRuntimeEventSource source, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        this.target = target;
        this.strings = strings;
        ViewModel = new(target, source, strings, action =>
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => action()));
        InitializeComponent();
        PrimaryButtonClick += PrimaryButton_Click;
        refreshRowsTimer = DispatcherQueue.CreateTimer();
        refreshRowsTimer.Interval = TimeSpan.FromMilliseconds(50);
        refreshRowsTimer.Tick += (_, _) =>
        {
            refreshRowsTimer.Stop();
            RefreshRows();
        };
        XamlRoot = xamlRoot;
        RequestedTheme = DialogTheme.Of(xamlRoot);
        Title = string.Format(System.Globalization.CultureInfo.CurrentCulture,
            strings.GetString("SessionEventsTitle"), target.Name);
        PrimaryButtonText = strings.GetString("SessionEventsStart");
        CloseButtonText = strings.GetString("SessionEventsClose");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(this, "SessionEventsDialog");
        TargetNameText.Text = ViewModel.TargetName;
        TargetIdText.Text = ViewModel.TargetId;
        UpdateControls();
        EventList.ItemsSource = FormatRows();
        ViewModel.Events.CollectionChanged += (_, _) => refreshRowsTimer.Start();
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SessionEventsViewModel.EmptyMessage))
                EmptyMessageText.Text = ViewModel.EmptyMessage;
            if (args.PropertyName == nameof(SessionEventsViewModel.Status))
                StatusText.Text = ViewModel.Status;
            if (args.PropertyName == nameof(SessionEventsViewModel.DiscardedOlderEvents))
                CapNoticeText.Visibility = Visible(ViewModel.DiscardedOlderEvents);
            if (args.PropertyName == nameof(SessionEventsViewModel.HasNoEvents))
                EmptyMessageText.Visibility = Visible(ViewModel.HasNoEvents);
            PrimaryButtonText = ViewModel.IsRunning
                ? strings.GetString("SessionEventsStop")
                : strings.GetString("SessionEventsStart");
        };
    }

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        await Task.Delay(50);
        UpdateControls();
        RefreshRows();
        DispatcherQueue.TryEnqueue(() =>
        {
            DependencyObject root = this;
            while (VisualTreeHelper.GetParent(root) is { } parent)
                root = parent;
            FindCloseButton(root)?.Focus(FocusState.Programmatic);
        });
    }

    private void UpdateControls()
    {
        StatusText.Text = ViewModel.Status;
        CapNoticeText.Text = CapNote;
        EmptyMessageText.Text = ViewModel.EmptyMessage;
        EmptyMessageText.Visibility = Visible(ViewModel.HasNoEvents);
        CapNoticeText.Visibility = Visible(ViewModel.DiscardedOlderEvents);
    }

    private static FrameworkElement? FindCloseButton(DependencyObject parent)
    {
        if (parent is FrameworkElement element &&
            AutomationProperties.GetAutomationId(element) == "CloseButton")
            return element;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            if (FindCloseButton(VisualTreeHelper.GetChild(parent, index)) is { } match)
                return match;
        return null;
    }

    private async void PrimaryButton_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        try
        {
            if (ViewModel.IsRunning)
                await ViewModel.StopAsync();
            else
                await ViewModel.StartAsync(target);
        }
        catch (Exception)
        {
            ViewModel.ReportStoppedAfterTeardownFailure();
        }
        PrimaryButtonText = ViewModel.IsRunning
            ? strings.GetString("SessionEventsStop")
            : strings.GetString("SessionEventsStart");
    }

    private void RefreshRows()
    {
        EventList.ItemsSource = FormatRows();
    }

    private string[] FormatRows() => ViewModel.Events
        .Select(item => $"{item.Timestamp} | {item.ResourceType} | {item.Action} | {item.Identifier}")
        .ToArray();

    public async Task TargetChangedAsync() => await ViewModel.TargetChangedAsync();

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        await ViewModel.DisposeAsync();
    }
}
