using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerRunDialog : ContentDialog, IAsyncDisposable
{
    private static readonly TimeSpan typingPause = TimeSpan.FromMilliseconds(700);
    private readonly (Control Field, TextBlock Message)[] fieldMessages;
    // The fields of the rows come and go with their rows, so they report here when they load and when they unload.
    private readonly List<(Control Field, TextBlock Message)> rowMessages = [];
    private readonly DispatcherQueueTimer announceTimer;
    private readonly SettledAnnouncement announcement;
    private readonly ScrollReveal reveal;
    private readonly FormDialogViewport viewport;
    private readonly CancellationTokenSource closing = new();

    public ContainerRunDialog(ContainerRunViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Bindings.Update();
        viewport = new(this, DialogBody);
        // The form of step 2 of "Pull & run" says which step it is, in its title and in the name that assistive technology reads.
        if (viewModel.StepTitle is { } stepTitle)
        {
            Title = stepTitle;
            AutomationProperties.SetName(this, viewModel.StepAutomationName ?? stepTitle);
        }
        fieldMessages =
        [
            (NameBox, NameError), (ArgumentsBox, ArgumentsError),
            (HostPortBox, HostPortError), (ContainerPortBox, ContainerPortError),
            (WorkingDirectoryBox, WorkingDirectoryError), (RestartBox, RestartError)
        ];
        foreach (var (field, message) in fieldMessages)
            AutomationProperties.GetDescribedBy(field).Add(message);
        AutomationProperties.GetDescribedBy(HostPortBox).Add(HostPortNoteText);
        AutomationProperties.GetDescribedBy(ArgumentsBox).Add(ArgumentsNoteText);
        AutomationProperties.GetDescribedBy(CommandBox).Add(CommandMessage);
        announcement = new(ViewModel.CurrentMessages);
        announceTimer = DispatcherQueue.CreateTimer();
        announceTimer.Interval = typingPause;
        announceTimer.IsRepeating = false;
        announceTimer.Tick += AnnounceTimer_Tick;
        reveal = new(this, FormScroll);
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ContainerRunViewModel ViewModel { get; }

    // True only when Review was chosen with a valid form; the host decides what happens next.
    public bool Accepted { get; private set; }

    public ValueTask DisposeAsync()
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.ForgetCommand();
        closing.Cancel();
        closing.Dispose();
        reveal.Stop();
        viewport.Dispose();
        announceTimer.Stop();
        announceTimer.Tick -= AnnounceTimer_Tick;
        return ValueTask.CompletedTask;
    }

    public static bool Not(bool value) => !value;

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static string RowId(string part, int number) => RunRowIds.Of(part, number);

    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (GetTemplateChild("PrimaryButton") is Control primary)
            AutomationProperties.SetAutomationId(primary, "ContainerRunReview");
        NameBox.Focus(FocusState.Programmatic);
        // A port that PodWin moved is a change that the person did not make, so it is said once, when the form opens.
        if (ViewModel.StarterNotes is { Count: > 0 } notes)
            Announce(string.Join(' ', notes), "ContainerRunStarterNotes");
        try
        {
            await ViewModel.LoadPresetsAsync(closing.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // The ports in use and the folders can change while the form is open, so they are read again before it is accepted.
        ViewModel.RefreshHostFacts();
        Accepted = ViewModel.IsRunEnabled;
        args.Cancel = !Accepted;
        if (!Accepted)
            RevealFirstMessage();
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ContainerRunViewModel.Messages))
            reveal.Show(FocusedFieldMessage);
        else if (e.PropertyName == nameof(ContainerRunViewModel.Validation))
        {
            // Every edit restarts the wait, so a message is announced after typing stops.
            announceTimer.Stop();
            announceTimer.Start();
        }
        else if (e.PropertyName == nameof(ContainerRunViewModel.PresetMessage))
            AnnouncePresetMessage();
        else if (e.PropertyName == nameof(ContainerRunViewModel.CommandMessage))
            Announce(ViewModel.CommandMessage, "ContainerRunCommandMessage");
        else if (e.PropertyName == nameof(ContainerRunViewModel.HasPresetPrompt) && ViewModel.HasPresetPrompt)
            // A question about a preset starts on Cancel.
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => PresetPromptCancelButton.Focus(FocusState.Programmatic));
    }

    private void AnnounceTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var fresh = announcement.NewAmong(ViewModel.CurrentMessages);
        if (fresh.Count == 0)
            return;
        var peer = FrameworkElementAutomationPeer.FromElement(ReviewHint)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(ReviewHint);
        // The Review hint is the one live region, so it reads out its own messages. The others sit beside their fields.
        var beside = fresh.Where(message => !ViewModel.IsInReviewHint(message)).ToArray();
        if (beside.Length < fresh.Count)
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (beside.Length > 0)
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent,
                string.Join(" ", beside), "ContainerRunFieldMessage");
    }

    // The result of a preset action is not a field message, so it is sent to the same peer when it appears.
    private void Announce(string text, string activityId)
    {
        if (text.Length == 0)
            return;
        var peer = FrameworkElementAutomationPeer.FromElement(ReviewHint)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(ReviewHint);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, activityId);
    }

    // What a preset action did appears below its buttons, which can be at the bottom of the form, so it is brought into view too.
    private void AnnouncePresetMessage()
    {
        Announce(ViewModel.PresetMessage, "ContainerRunPresetMessage");
        if (ViewModel.PresetMessage.Length > 0)
            RevealPresetResult();
    }

    private void RevealPresetResult() => reveal.Show(() => ActionResult(PresetMessage));

    // The result of a preset action, or of filling in from a command, answers the button that was pressed, so it comes into
    // view with the control that has the focus when both fit. It is followed only while the result and the focus stay as they were.
    private ScrollReveal.Target? ActionResult(TextBlock result)
    {
        if (XamlRoot is null || !ScrollReveal.HasText(result))
            return null;
        var text = result.Text;
        var focus = FocusManager.GetFocusedElement(XamlRoot);
        var button = focus is FrameworkElement element && VisualTree.IsWithin(element, FormPanel) ? element : null;
        return new ScrollReveal.Target(
            result, button,
            () => XamlRoot is not null && ScrollReveal.HasText(result) &&
                string.Equals(result.Text, text, StringComparison.Ordinal) &&
                ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus));
    }

    // A message can appear below the visible part of the form. Follow it only while the user is in that field, and show the
    // field with it when both fit.
    private ScrollReveal.Target? FocusedFieldMessage() =>
        ScrollReveal.FocusedFieldMessage(XamlRoot, fieldMessages.Concat(rowMessages));

    // After Review is refused, the first message comes into view, wherever it is. It is followed only while the focus stays
    // where it was, so focus that assistive technology moves is not scrolled away.
    private void RevealFirstMessage() => reveal.Show(FirstMessage);

    private ScrollReveal.Target? FirstMessage()
    {
        var first = fieldMessages.Concat(rowMessages)
            .Select(pair => pair.Message)
            .Append(GeneralError)
            .Where(message => ScrollReveal.HasText(message) && message.ActualHeight > 0)
            .Select(message => (Message: message, Top: TopOf(message)))
            .Where(item => item.Top is not null)
            .OrderBy(item => item.Top)
            .FirstOrDefault();
        if (XamlRoot is null || first.Message is not { } shown)
            return null;
        var focus = FocusManager.GetFocusedElement(XamlRoot);
        return new ScrollReveal.Target(
            shown, null,
            () => XamlRoot is not null && ScrollReveal.HasText(shown) &&
                ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus));
    }

    private double? TopOf(UIElement element)
    {
        try
        {
            return element.TransformToVisual(FormPanel).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void PortRow_Loaded(object sender, RoutedEventArgs e)
    {
        var root = (FrameworkElement)sender;
        Describe(root, "RowHostPortBox", "RowHostPortError", "RowContainerPortBox", "RowContainerPortError");
        // The note says what PodWin did to the port, so it is read with the field.
        if (root.FindName("RowHostPortBox") is Control hostPort && root.FindName("RowHostPortNote") is TextBlock note)
        {
            var describedBy = AutomationProperties.GetDescribedBy(hostPort);
            if (!describedBy.Contains(note))
                describedBy.Add(note);
        }
    }

    private void EnvironmentRow_Loaded(object sender, RoutedEventArgs e)
    {
        var root = (FrameworkElement)sender;
        Describe(root, "VariableNameBox", "VariableNameError", "VariableLicenseBox", "VariableLicenseError");
    }

    private void MountRow_Loaded(object sender, RoutedEventArgs e) =>
        Describe((FrameworkElement)sender, "MountTargetBox", "MountTargetError");

    // A value or a source is loaded and unloaded by its own condition, so it describes itself when it loads.
    private void EnvironmentValue_Loaded(object sender, RoutedEventArgs e) =>
        DescribeLoaded((Control)sender, "VariableValueError");

    private void MountSource_Loaded(object sender, RoutedEventArgs e) =>
        DescribeLoaded((Control)sender, "MountSourceError");

    // The message of the Browse button is the result of the picker, so it is shown while the focus is on the button.
    private void MountBrowse_Loaded(object sender, RoutedEventArgs e) =>
        DescribeLoaded((Control)sender, "MountBrowseError");

    private void Describe(FrameworkElement root, string firstField, string firstMessage, string? secondField = null, string? secondMessage = null)
    {
        Register(root.FindName(firstField) as Control, root.FindName(firstMessage) as TextBlock);
        if (secondField is not null && secondMessage is not null)
            Register(root.FindName(secondField) as Control, root.FindName(secondMessage) as TextBlock);
    }

    private void DescribeLoaded(Control field, string messageName)
    {
        if (RowRoot(field)?.FindName(messageName) is TextBlock message)
            Register(field, message);
    }

    private void Register(Control? field, TextBlock? message)
    {
        if (field is null || message is null)
            return;

        var describedBy = AutomationProperties.GetDescribedBy(field);
        if (!describedBy.Contains(message))
            describedBy.Add(message);
        if (!rowMessages.Any(pair => ReferenceEquals(pair.Field, field)))
            rowMessages.Add((field, message));
    }

    private void Row_Unloaded(object sender, RoutedEventArgs e) =>
        rowMessages.RemoveAll(pair => VisualTree.IsWithin(pair.Field, (DependencyObject)sender));

    // The template of a row has the item container for its parent.
    private static FrameworkElement? RowRoot(DependencyObject start)
    {
        for (var current = start; current is not null; current = VisualTreeHelper.GetParent(current))
            if (VisualTreeHelper.GetParent(current) is ContentPresenter && current is FrameworkElement root)
                return root;
        return null;
    }

    private static T? RowOf<T>(object sender) where T : class =>
        (sender as FrameworkElement)?.DataContext as T;

    private void AddPort_Click(object sender, RoutedEventArgs e) => FocusNewRow(MorePortRows, ViewModel.AddPort());

    private void AddEnvironment_Click(object sender, RoutedEventArgs e) => FocusNewRow(EnvironmentRows, ViewModel.AddEnvironment());

    private void AddFolder_Click(object sender, RoutedEventArgs e) => FocusNewRow(MountRows, ViewModel.AddFolder());

    private void AddVolume_Click(object sender, RoutedEventArgs e) => FocusNewRow(MountRows, ViewModel.AddVolume());

    private void RemovePort_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf<RunPortRow>(sender) is not { } row)
            return;
        var index = ViewModel.MorePorts.IndexOf(row);
        ViewModel.RemovePort(row);
        FocusAfterRemoval(MorePortRows, ViewModel.MorePorts, index, AddPortButton);
    }

    private void RemoveEnvironment_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf<RunEnvironmentRow>(sender) is not { } row)
            return;
        var index = ViewModel.EnvironmentValues.IndexOf(row);
        ViewModel.RemoveEnvironment(row);
        FocusAfterRemoval(EnvironmentRows, ViewModel.EnvironmentValues, index, AddEnvironmentButton);
    }

    private void RemoveMount_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf<RunMountRow>(sender) is not { } row)
            return;
        var index = ViewModel.Mounts.IndexOf(row);
        ViewModel.RemoveMount(row);
        FocusAfterRemoval(MountRows, ViewModel.Mounts, index, AddFolderButton);
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf<RunMountRow>(sender) is not { } row)
            return;
        try
        {
            await ViewModel.BrowseAsync(row, closing.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // A password box tells its row when it changes. The text of a hidden value is never bound to a text box.
    private void ValuePassword_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox box && RowOf<RunEnvironmentRow>(sender) is { } row &&
            !string.Equals(row.Value, box.Password, StringComparison.Ordinal))
            row.Value = box.Password;
    }

    private void CommandFill_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.FillFromCommand().Applied)
        {
            // Undo would bring the command back, with every password in it. The button is off now, so the focus goes to
            // the box above the result.
            CommandBox.ClearUndoRedoHistory();
            CommandBox.Focus(FocusState.Programmatic);
        }
        reveal.Show(() => ActionResult(CommandMessage));
    }

    private void PresetApply_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplySelectedPreset();
        // The answer to Apply is the result below its buttons, also when it says what the last result said.
        RevealPresetResult();
    }

    private async void PresetSave_Click(object sender, RoutedEventArgs e) =>
        await RunPresetAsync(ViewModel.SavePresetAsync);

    private async void PresetRename_Click(object sender, RoutedEventArgs e) =>
        await RunPresetAsync(ViewModel.RenamePresetAsync);

    private void PresetDelete_Click(object sender, RoutedEventArgs e) => ViewModel.AskToDeletePreset();

    private async void PresetPromptConfirm_Click(object sender, RoutedEventArgs e)
    {
        await RunPresetAsync(ViewModel.ConfirmPresetPromptAsync);
        PresetPickBox.Focus(FocusState.Programmatic);
    }

    private void PresetPromptCancel_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelPresetPrompt();
        PresetPickBox.Focus(FocusState.Programmatic);
    }

    private async void PresetStartNew_Click(object sender, RoutedEventArgs e) =>
        await RunPresetAsync(ViewModel.StartNewPresetListAsync);

    private async Task RunPresetAsync(Func<CancellationToken, Task> action)
    {
        try
        {
            await action(closing.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // A row that was just added takes the focus in its first input, so the keyboard continues where the person is working and a
    // screen reader reads the field, not the Remove button.
    private static void FocusNewRow(ItemsControl rows, object? row)
    {
        if (row is null)
            return;
        rows.UpdateLayout();
        FocusFirstInput(rows, row);
    }

    // After a row is removed, the focus goes to the first input of the row that took its place, else of the row before it, else to
    // the button that adds a row of that group. It never lands on a Remove button, so another press of Space removes nothing.
    private static void FocusAfterRemoval<T>(ItemsControl rows, IList<T> items, int removedIndex, Control addButton)
        where T : class
    {
        rows.UpdateLayout();
        if (RunRowFocus.RowAfterRemoval(removedIndex, items.Count) is { } index && FocusFirstInput(rows, items[index]))
            return;
        addButton.Focus(FocusState.Programmatic);
    }

    // The first input of a row is found by its name in the template of the row, not as the first control that takes the focus.
    private static bool FocusFirstInput(ItemsControl rows, object row)
    {
        if (RunRowFocus.FirstInput(row) is not { } name ||
            rows.ContainerFromItem(row) is not { } container ||
            VisualTreeHelper.GetChildrenCount(container) == 0 ||
            VisualTreeHelper.GetChild(container, 0) is not FrameworkElement root ||
            root.FindName(name) is not Control input)
            return false;
        if (input.Focus(FocusState.Programmatic))
            return true;
        // A control that is made of parts, such as a NumberBox, hands the focus to the part that takes it.
        return FocusManager.FindFirstFocusableElement(input) is Control part && part.Focus(FocusState.Programmatic);
    }
}
