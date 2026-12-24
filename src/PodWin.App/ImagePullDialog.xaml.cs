using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.Core.Catalog;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

// Chooses a reference and fills it in. Reviewing never starts a pull: the page then asks the shell for the separate,
// safe-default consent dialog, which stays the only place a pull is authorized.
public sealed partial class ImagePullDialog : ContentDialog, IAsyncDisposable
{
    // The template of a content dialog stops at this height, whatever the window allows. DialogViewport knows it too.
    private const double templateMaxHeight = 756;
    // The gap between the reference and the note in the line above the buttons: the spacing of the panel that holds them.
    private const double noticeGap = 4;
    // How many of the first rows of a list are measured for one whole row. Every row of a short list, and enough of a long one.
    private const int maximumRowsMeasured = 30;
    private static readonly TimeSpan typingPause = TimeSpan.FromMilliseconds(700);

    private readonly UISettings uiSettings = new();
    private readonly DispatcherQueueTimer announceTimer;
    private readonly ImagePickerAnnouncer announcer;
    private readonly DialogFirstFocus firstFocus = new();
    private readonly double bodyAllowance;
    // What the first button says while only a review is on offer. The resource file gives it, so a translation is the one place for it.
    private readonly string reviewPullText;
    private XamlRoot? observedRoot;
    private KeyEventHandler? dialogKeys;
    private FrameworkElement? buttonRow;
    private NoticePlace noticePlace = NoticePlace.LineAboveTheButtons;
    private bool noticeQueued;
    private bool fitQueued;
    private bool noticeLayoutAttached;
    private bool firstUseShown;
    private bool disposed;
#if PODWIN_UI_SMOKE
    private string stages = "";
#endif

    public ImagePullDialog(ImagePullViewModel viewModel, ImagePickerViewModel picker, SessionSwitchViewModel sessionSwitch)
    {
        ViewModel = viewModel;
        Picker = picker;
        SessionSwitch = sessionSwitch;
        InitializeComponent();
        reviewPullText = PrimaryButtonText;
        Bindings.Update();
        bodyAllowance = DialogBody.MaxHeight;
        announcer = new ImagePickerAnnouncer(picker.ResultAnnouncement, picker.ReviewAnnouncement);
        announceTimer = DispatcherQueue.CreateTimer();
        announceTimer.Interval = typingPause;
        announceTimer.IsRepeating = false;
        announceTimer.Tick += AnnounceTimer_Tick;
        Picker.PropertyChanged += Picker_PropertyChanged;
        Picker.RowChanged += Picker_RowChanged;
        Picker.TagRowChanged += Picker_TagRowChanged;
#if PODWIN_UI_SMOKE
        NoteStage("created");
        DialogBody.Loaded += (_, _) => NoteStage("loaded");
#endif
    }

#if PODWIN_UI_SMOKE
    // How far the opening of the dialog got, for the scenarios: the dialog was made, its popup opened, its content was laid out and loaded,
    // and it closed. A dialog that is in the tree and never came says which of them it never reached.
    private void NoteStage(string stage)
    {
        if (stages.Split('+').Contains(stage))
            return;
        stages = stages.Length == 0 ? stage : stages + "+" + stage;
        AutomationProperties.SetItemStatus(this, stages);
    }
#endif

    public ImagePullViewModel ViewModel { get; }

    // The unavailable bar offers the same switch as the Images page, so the dialog never says anything else about it.
    public SessionSwitchViewModel SessionSwitch { get; }

    public ImagePickerViewModel Picker { get; }

    // The person chose the action of the unavailable bar. The page decides between the switch and the session controls.
    public bool OpenSessionControlsRequested { get; private set; }

    // The person chose the link to the sandbox trial of a starter whose image is already on this PC: the image that the page starts
    // the trial from. The dialog closes without a pull, and the page starts the trial after it.
    public ImageListItem? TrialRequested { get; private set; }

    // True only when the user chose Review pull, Pull & run or Pull only with a reference that passed the same validation the
    // shell applies. Closing, Escape and any refused attempt leave it false.
    public bool Accepted { get; private set; }

    /// <summary>
    /// The starter that Pull &amp; run… was chosen for. Null when the person chose Review pull… or Pull only…, which are the same review
    /// and have no second step. The page starts the flow only for a starter.
    /// </summary>
    public StarterImageItem? StarterToRun { get; private set; }

    public static Visibility VisibleWithText(string text) =>
        text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    // A blocked row stays readable, so the person can see that it is there and why they can't choose it.
    public static double RowOpacity(bool blocked) => blocked ? 0.6 : 1;

    public static string PinGlyph(bool pinned) => pinned ? "\uE77A" : "\uE718";

    public ValueTask DisposeAsync()
    {
        if (disposed)
            return ValueTask.CompletedTask;
        disposed = true;
        Detach();
        announceTimer.Stop();
        announceTimer.Tick -= AnnounceTimer_Tick;
        Picker.PropertyChanged -= Picker_PropertyChanged;
        Picker.RowChanged -= Picker_RowChanged;
        Picker.TagRowChanged -= Picker_TagRowChanged;
        Picker.Dispose();
        return ValueTask.CompletedTask;
    }

    // Sizes the body to the window before the dialog shows and again when the window or the text size changes, so the line
    // above the buttons stays in view: DialogViewport does the same for the detail dialogs. Safe starters and the registries
    // keep one height while their lists change; a typed reference needs only what it takes. The row of buttons can be higher than
    // one line, because its buttons wrap, and what it takes beyond that comes out of the body.
    internal void FitToWindow()
    {
        if (disposed || XamlRoot is not { } root)
            return;
        var keepsHeight = ViewModel.HasRunningOwner && (Picker.IsStartersVisible || Picker.IsLiveVisible);
        var (min, max) = DialogBodyLayout.Fit(
            root.Size.Height, uiSettings.TextScaleFactor, bodyAllowance, templateMaxHeight, keepsHeight, ButtonRowExtra());
        if (Math.Abs(DialogBody.MaxHeight - max) > 0.0001)
            DialogBody.MaxHeight = max;
        if (Math.Abs(DialogBody.MinHeight - min) > 0.0001)
            DialogBody.MinHeight = min;
    }

    // The buttons share one row, and the row is as high as its highest button. Cancel is one line, and Review pull…, Pull & run… and
    // Pull only… wrap. Each reports the height that it asked for at the width that it has, so the extra is what the highest asks
    // beyond Cancel's one line. A button that is not shown asks for nothing.
    private double ButtonRowExtra()
    {
        if (GetTemplateChild("CloseButton") is not FrameworkElement close || close.DesiredSize.Height <= 0)
            return 0;
        var highest = 0.0;
        foreach (var name in new[] { "PrimaryButton", "SecondaryButton" })
        {
            if (GetTemplateChild(name) is FrameworkElement button)
                highest = Math.Max(highest, button.DesiredSize.Height);
        }
        return Math.Max(0, highest - close.DesiredSize.Height);
    }

    // The row may be higher after a layout pass than the pass before it: a label that was one line wraps, or a label changes. The body
    // is fitted again once that pass is over, and a fit that changes nothing stops there.
    private void QueueFit()
    {
        if (disposed || fitQueued)
            return;
        fitQueued = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            fitQueued = false;
            AppShutdown.Run(DialogBody, FitToWindow);
        });
    }

    private void ButtonRow_SizeChanged(object sender, SizeChangedEventArgs args) => QueueFit();

    // What the buttons say and which one does what. While a starter that keeps running is chosen, the first button is Pull & run… and
    // the second is Pull only…, and while anything else is, the first is Review pull… and there is no second. The identifier follows
    // what the button does, so one identifier is never two different things. Each button says what it does in a tooltip and in its help.
    private void ApplyActionButtons()
    {
        var runs = ViewModel.HasRunningOwner && Picker.CanPullAndRun;
        PrimaryButtonText = runs ? Picker.PullAndRunText : reviewPullText;
        SecondaryButtonText = runs ? Picker.PullOnlyText : "";
        // Distinguish this dialog's review buttons from the consent dialog's PrimaryButton.
        if (GetTemplateChild("PrimaryButton") is Control primary)
        {
            AutomationProperties.SetAutomationId(primary, runs ? "ImagePullAndRun" : "ImagePullStart");
            primary.Visibility = ViewModel.HasRunningOwner ? Visibility.Visible : Visibility.Collapsed;
            Describe(primary, runs ? Picker.PullAndRunHelp : "");
        }
        if (GetTemplateChild("SecondaryButton") is Control secondary)
        {
            AutomationProperties.SetAutomationId(secondary, "ImagePullStart");
            Describe(secondary, runs ? Picker.PullOnlyHelp : "");
        }
        QueueFit();
    }

    private static void Describe(Control button, string help)
    {
        AutomationProperties.SetHelpText(button, help);
        ToolTipService.SetToolTip(button, help.Length == 0 ? null : help);
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
#if PODWIN_UI_SMOKE
        NoteStage("opened");
#endif
        ApplyActionButtons();
        if (GetTemplateChild("CommandSpace") is FrameworkElement row && buttonRow is null)
        {
            buttonRow = row;
            row.SizeChanged += ButtonRow_SizeChanged;
        }
        if (observedRoot is null && XamlRoot is { } root)
        {
            observedRoot = root;
            root.Changed += XamlRoot_Changed;
            uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        }
        AttachDialogKeys();
        AttachNoticeLayout();
        FitToWindow();
        ShowNotice();
        QueueNoticePlacement();
        // Without a session there is no box to start in, and the focus that From gets after the session starts is the person's.
        firstFocus.Opened(hasControlToStartIn: FirstControl() is not null);
        FocusFirstControl();
        AnnounceOpeningNotices();
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
#if PODWIN_UI_SMOKE
        NoteStage("closed");
#endif
        Detach();
        announceTimer.Stop();
    }

    private void Detach()
    {
        DetachDialogKeys();
        DetachNoticeLayout();
        if (buttonRow is not null)
        {
            buttonRow.SizeChanged -= ButtonRow_SizeChanged;
            buttonRow = null;
        }
        if (observedRoot is null)
            return;
        observedRoot.Changed -= XamlRoot_Changed;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        observedRoot = null;
    }

    // Keys that mean the same wherever the focus is in the dialog. The handler is on the dialog, so it sees a key before the
    // part that has the focus does.
    private void AttachDialogKeys()
    {
        if (dialogKeys is not null)
            return;
        dialogKeys = Dialog_PreviewKeyDown;
        AddHandler(PreviewKeyDownEvent, dialogKeys, handledEventsToo: false);
    }

    private void DetachDialogKeys()
    {
        if (dialogKeys is null)
            return;
        RemoveHandler(PreviewKeyDownEvent, dialogKeys);
        dialogKeys = null;
    }

    // Keys that mean the same wherever the focus is in the dialog. The handler is on the dialog, so it sees a key before the
    // part that has the focus does.
    //
    // Escape: while a lookup runs, the first Escape stops it, wherever the focus is, and the next one closes the dialog. An open
    // drop-down takes the first Escape before that.
    //
    // A button is pressed by Enter or Space, and Windows reports a held key again and again. The first report is the person's
    // press. A repeat is taken, so a held key presses a button once: Search, Look up and Show more each send one request, and a
    // button that the focus moves to while the key is down, as Not now does after Search, is not pressed by a key that was pressed
    // somewhere else.
    private void Dialog_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        // From here on, what has the focus is the person's choice.
        firstFocus.Settle();
        var target = args.OriginalSource is Button ? ImagePickerKeyTarget.Button : ImagePickerKeyTarget.Dialog;
        var onCancelSearch = LiveCancelButton.FocusState != FocusState.Unfocused;
        switch (ImagePickerKeyboard.Decide(
            target, KeyOf(args), Picker.Live.IsWorking, isRepeat: IsRepeat(args), dropDownOpen: SourceBox.IsDropDownOpen))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.CancelLookup:
                args.Handled = true;
                Picker.CancelLookup();
                // Cancel search goes with the lookup, and the focus would go with it.
                if (onCancelSearch)
                    FocusAfterLayout(LiveSearchButton);
                break;
        }
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => FitToWindow();

    private void TextScaleFactor_Changed(UISettings sender, object args) => DispatcherQueue.TryEnqueue(FitToWindow);

    // The one short note about the chosen image sits in the line above the buttons, under the reference. When the window and the text
    // size leave the list less than one whole row, it sits at the top of the scrolling area instead, so the line holds the reference
    // and the buttons, and the list keeps its row. DialogBodyLayout decides where it goes from what is on screen, so a longer
    // reference, a longer language and a larger text each get the answer that fits them. Only this code shows or hides the two copies.
    private IEnumerable<FrameworkElement> NoticeLayoutElements() => [ContentScroll, NoticeLine, NoticeInList, StarterList, RepositoryList, TagList];

    private void AttachNoticeLayout()
    {
        if (noticeLayoutAttached)
            return;
        noticeLayoutAttached = true;
        foreach (var element in NoticeLayoutElements())
            element.SizeChanged += NoticeLayout_SizeChanged;
    }

    private void DetachNoticeLayout()
    {
        if (!noticeLayoutAttached)
            return;
        noticeLayoutAttached = false;
        foreach (var element in NoticeLayoutElements())
            element.SizeChanged -= NoticeLayout_SizeChanged;
    }

    private void NoticeLayout_SizeChanged(object sender, SizeChangedEventArgs args) => QueueNoticePlacement();

    private void ShowNotice()
    {
        var has = Picker.HasReviewNotice;
        NoticeLine.Visibility = has && noticePlace == NoticePlace.LineAboveTheButtons ? Visibility.Visible : Visibility.Collapsed;
        NoticeInList.Visibility = has && noticePlace == NoticePlace.TopOfTheList ? Visibility.Visible : Visibility.Collapsed;
    }

    // Decided after the layout pass that changed a height, from the heights that pass left. One pass at a time: a change that the
    // move itself makes comes back here and finds the same answer.
    private void QueueNoticePlacement()
    {
        if (disposed || noticeQueued)
            return;
        noticeQueued = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            noticeQueued = false;
            AppShutdown.Run(DialogBody, PlaceNotice);
        });
    }

    private void PlaceNotice()
    {
        if (disposed)
            return;
        // The heights are those of the layout as it is now, not of the pass before the last change.
        DialogBody.UpdateLayout();
        var shown = noticePlace == NoticePlace.LineAboveTheButtons ? NoticeLine : NoticeInList;
        var space = Picker.HasReviewNotice && shown.Visibility == Visibility.Visible && shown.ActualHeight > 0
            ? shown.ActualHeight + noticeGap
            : 0;
        noticePlace = DialogBodyLayout.PlaceNotice(noticePlace, ContentScroll.ActualHeight, space, WholeRowHeight());
        ShowNotice();
    }

    // One whole row of the list that the dialog shows: the least high of its first rows, as they are laid out, because a person needs
    // to see one whole row, not a particular one. There is none while no list is shown.
    private double WholeRowHeight()
    {
        ListViewBase? list = null;
        if (Picker.IsStartersVisible && Picker.HasRows)
            list = StarterList;
        else if (Picker.IsLiveVisible && Picker.Live.ShowTags)
            list = TagList;
        else if (Picker.IsLiveVisible && Picker.Live.ShowRepositories)
            list = RepositoryList;
        if (list is null)
            return 0;
        var least = 0.0;
        for (var index = 0; index < Math.Min(list.Items.Count, maximumRowsMeasured); index++)
        {
            if (list.ContainerFromIndex(index) is FrameworkElement { ActualHeight: > 0 } row && (least == 0 || row.ActualHeight < least))
                least = row.ActualHeight;
        }
        return least;
    }

    // Where the person starts: the filter box on Safe starters and the reference box under Type a reference. Not From, which is the
    // first control. There is none while the dialog has no session to pull with.
    private TextBox? FirstControl()
    {
        if (!ViewModel.HasRunningOwner)
            return null;
        if (!Picker.IsDirectVisible)
            return FilterBox;
        return ReferenceBox.IsEnabled ? ReferenceBox : null;
    }

    private void FocusFirstControl()
    {
        if (FirstControl() is not { } first)
            return;
        if (!TryFocusFirstControl(first))
            FocusFirstControlAfterLayout(first);
    }

    private bool TryFocusFirstControl(TextBox first)
    {
        if (!first.Focus(FocusState.Programmatic))
            return false;
        if (ReferenceEquals(first, ReferenceBox))
            ReferenceBox.SelectAll();
        return true;
    }

    // A box can't take the focus before its content has had its first layout, and the dialog may open before that on a slow PC.
    private void FocusFirstControlAfterLayout(TextBox first) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (!disposed)
            TryFocusFirstControl(first);
    });

    // The dialog gives its first focus to its first control, From, when its content is first laid out, and its own code runs before or
    // after that. The person starts in the filter box, so From hands that focus on before it has it, and a screen reader does not say
    // From first, whichever of the two comes first. DialogFirstFocus knows which move is the dialog's own.
    private void SourceBox_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (disposed || FirstControl() is not { } first)
            return;
        if (!firstFocus.TakeHandOn(args.FocusState == FocusState.Programmatic, IsInside(args.OldFocusedElement, SourceBox)))
            return;
        // A box that can't take the focus yet is asked again after the layout, and From has the focus until then.
        if (!args.TrySetNewFocusedElement(first))
            FocusFirstControlAfterLayout(first);
    }

    // What the dialog says when it opens that the person needs to hear once: a catalog or a list that can't be used.
    private void AnnounceOpeningNotices()
    {
        var notices = new[] { Picker.CatalogMessage, Picker.ListsNotice }.Where(notice => notice.Length > 0).ToArray();
        if (notices.Length > 0 && ViewModel.HasRunningOwner)
            Announce(string.Join(' ', notices), "ImagePickerNotice");
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Review is off until the reference is valid, so this only guards a click that raced a change. The line above the
        // buttons says why. Nothing is dispatched from here.
        Accepted = Picker.CanAccept(ViewModel.CheckDraft());
        // While Pull & run… is on offer this is its button, and the reference is the one of the starter. Anything else is the review.
        StarterToRun = Accepted ? Picker.ServiceStarter : null;
        args.Cancel = !Accepted;
    }

    // Pull only…: the review of the pull that Review pull… opens, and no second step.
    private void Dialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Accepted = Picker.CanAccept(ViewModel.CheckDraft());
        StarterToRun = null;
        args.Cancel = !Accepted;
    }

    private void OpenSessionControls_Click(object sender, RoutedEventArgs args)
    {
        OpenSessionControlsRequested = true;
        Accepted = false;
        Hide();
    }

    private void TryInSandbox_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: ImagePickerRow row } || Picker.TrialImageFor(row) is not { } image)
            return;
        TrialRequested = image;
        Accepted = false;
        Hide();
    }

    private void Picker_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(ImagePickerViewModel.ReviewAnnouncement):
            case nameof(ImagePickerViewModel.ResultAnnouncement):
                // Every change restarts the wait, so typing is announced once, after it stops.
                announceTimer.Stop();
                announceTimer.Start();
                break;
            case nameof(ImagePickerViewModel.ReviewNotice):
                ShowNotice();
                QueueNoticePlacement();
                break;
            case nameof(ImagePickerViewModel.ListsNotice):
                if (Picker.HasListsNotice)
                    Announce(Picker.ListsNotice, "ImagePickerNotice");
                break;
            case nameof(ImagePickerViewModel.LiveAnnouncement):
                // What a lookup started, found, or why it failed is said once, as it happens.
                if (Picker.LiveAnnouncement.Length > 0)
                    Announce(Picker.LiveAnnouncement, "ImagePickerLive");
                break;
            case nameof(ImagePickerViewModel.Live):
                MoveFocusWithTheNotice();
                break;
            case nameof(ImagePickerViewModel.SourceIndex):
                FitToWindow();
                break;
            case nameof(ImagePickerViewModel.ServiceStarter):
                ApplyActionButtons();
                break;
        }
    }

    // The first-use notice takes the focus, on Not now, when it appears, and gives it back to the search box when it goes.
    private void MoveFocusWithTheNotice()
    {
        var visible = Picker.Live.IsFirstUseVisible;
        if (visible == firstUseShown)
            return;
        firstUseShown = visible;
        FocusAfterLayout(visible ? NotNowButton : LiveQueryBox);
    }

    private void FocusAfterLayout(Control target) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (disposed)
            return;
        LivePanel.UpdateLayout();
        target.Focus(FocusState.Programmatic);
    });

    private void AnnounceTimer_Tick(DispatcherQueueTimer sender, object args) => AnnounceChanges();

    private void AnnounceNow()
    {
        announceTimer.Stop();
        AnnounceChanges();
    }

    private void AnnounceChanges()
    {
        if (announcer.Take(Picker.ResultAnnouncement, Picker.ReviewAnnouncement) is { } text)
            Announce(text, "ImagePickerStatus");
    }

    private void Announce(string text, string activityId)
    {
        var peer = FrameworkElementAutomationPeer.FromElement(ReviewLine)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(ReviewLine);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, activityId);
    }

    private void Picker_RowChanged(object? sender, ImagePickerRow row)
    {
        if (StarterList.ContainerFromItem(row) is { } container)
            ApplyRowAutomation(container, row);
    }

    private void StarterList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (disposed)
            return;
        if (args.InRecycleQueue || args.Item is not ImagePickerRow row)
        {
            AutomationProperties.SetName(args.ItemContainer, "");
            AutomationProperties.SetAutomationId(args.ItemContainer, "");
            AutomationProperties.SetFullDescription(args.ItemContainer, "");
            return;
        }
        ApplyRowAutomation(args.ItemContainer, row);
    }

    // The container is what a screen reader reads, so it carries the name, the identifier and the longer description.
    private static void ApplyRowAutomation(DependencyObject container, ImagePickerRow row)
    {
        AutomationProperties.SetName(container, row.AccessibleName);
        AutomationProperties.SetAutomationId(container, row.AutomationId);
        AutomationProperties.SetFullDescription(container, row.Description);
    }

    private void StarterList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is ImagePickerRow row)
            ChooseRow(row);
    }

    // Enter on a row chooses it and nothing else. Handled here, the dialog's default button never sees it. A repeat of a held key
    // is taken, and it chooses nothing again.
    private void StarterList_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not ListViewItem { Content: ImagePickerRow row })
            return;
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.StarterRow, KeyOf(args), isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.ChooseRow:
                args.Handled = true;
                ChooseRow(row);
                break;
        }
    }

    // What the window reports for a key, as the dialog's own decisions know it.
    private static ImagePickerKey KeyOf(KeyRoutedEventArgs args) => ImagePickerKeyboard.KeyOf((int)args.Key);

    // A key that is held down is reported again and again. The first report is the press, and the rest are repeats.
    private static bool IsRepeat(KeyRoutedEventArgs args) => args.KeyStatus.WasKeyDown;

    private void ChooseRow(ImagePickerRow row)
    {
        if (Picker.Choose(row))
            AnnounceNow();
        else
            Announce(Picker.BlockedReason(row), "ImagePickerBlocked");
    }

    private async void Pin_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: ImagePickerRow row } button)
            return;
        var keyboard = button.FocusState != FocusState.Unfocused;
        await Picker.TogglePinAsync(row);
        // A list that was rebuilt took the focus with it.
        if (keyboard)
            RestoreFocusAfterListChange(row.Key);
    }

    private void RestoreFocusAfterListChange(string key)
    {
        StarterList.UpdateLayout();
        var row = Picker.Rows.FirstOrDefault(candidate => candidate.Key == key);
        if (row is not null && StarterList.ContainerFromItem(row) is { } container &&
            FocusManager.FindLastFocusableElement(container) is Control pin && pin.Focus(FocusState.Keyboard))
            return;
        if (!Picker.HasRows || !FocusFirstRow())
            FilterBox.Focus(FocusState.Programmatic);
    }

    private bool FocusFirstRow() => StarterList.ContainerFromIndex(0) is Control first && first.Focus(FocusState.Keyboard);

    private void Filter_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.StarterFilter, KeyOf(args), hasRows: Picker.HasRows, isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.FocusFirstRow:
                args.Handled = FocusFirstRow();
                break;
        }
    }

    private void Pill_Checked(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: ImagePickerPill pill })
            Picker.SelectPill(pill);
    }

    // The pills are one group: the arrow keys move to the next pill and choose it, as they do between radio buttons.
    private void Pills_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not FrameworkElement { Tag: ImagePickerPill current })
            return;
        var pills = Picker.Pills;
        var index = pills.IndexOf(current);
        if (ImagePickerKeyboard.MovePill(KeyOf(args), index, pills.Count) is not { } next)
            return;
        args.Handled = true;
        if (next == index)
            return;
        Picker.SelectPill(pills[next]);
        if (PillList.ContainerFromItem(pills[next]) is { } container &&
            FocusManager.FindFirstFocusableElement(container) is Control pill)
            pill.Focus(FocusState.Keyboard);
    }

    private async void StartNewList_Click(object sender, RoutedEventArgs args)
    {
        if (!await Picker.StartNewListAsync())
            return;
        // The button went away with the notice, so the focus goes back to the first control and the dialog says what happened.
        Announce(Picker.ListsStartedText, "ImagePickerNotice");
        FocusAfterLayout(FilterBox);
    }

    // The registries: Microsoft Artifact Registry, Docker Hub and Quay.io. Every lookup starts from a button or Enter in a field
    // of this panel, and the view model asks before the first one for a registry. Nothing here starts one on its own.

    private async void LiveSearch_Click(object sender, RoutedEventArgs args) => await Picker.SearchAsync();

    private async void Allow_Click(object sender, RoutedEventArgs args) => await Picker.AllowAndSearchAsync();

    private void NotNow_Click(object sender, RoutedEventArgs args) => Picker.DeclineFirstUse();

    private async void TakeBack_Click(object sender, RoutedEventArgs args)
    {
        await Picker.TakeBackAsync();
        // The button went away with the permission.
        FocusAfterLayout(LiveQueryBox);
    }

    private void LiveCancel_Click(object sender, RoutedEventArgs args)
    {
        Picker.CancelLookup();
        FocusAfterLayout(LiveSearchButton);
    }

    private async void LiveQuery_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var list = ShownLiveList();
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.LiveQuery, KeyOf(args), hasRows: list is not null, isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.Search:
                args.Handled = true;
                await Picker.SearchAsync();
                break;
            case ImagePickerKeyAction.FocusFirstRow:
                args.Handled = FocusFirstRowOf(list);
                break;
        }
    }

    private ListView? ShownLiveList() =>
        Picker.Live is { ShowTags: true, Tags.Count: > 0 } ? TagList
        : Picker.Live is { ShowRepositories: true, Repositories.Count: > 0 } ? RepositoryList
        : null;

    private static bool FocusFirstRowOf(ListView? list) =>
        list?.ContainerFromIndex(0) is Control first && first.Focus(FocusState.Keyboard);

    private async void RepositoryList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is ImagePickerRepositoryRow row)
            await OpenRepositoryAsync(row);
    }

    // Enter on a repository opens it, as a click does. It never reaches the dialog's default button. A repeat of a held key is
    // taken, and it opens nothing again: opening a repository is a request.
    private async void RepositoryList_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not ListViewItem { Content: ImagePickerRepositoryRow row })
            return;
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.RepositoryRow, KeyOf(args), isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.OpenRepository:
                args.Handled = true;
                await OpenRepositoryAsync(row);
                break;
        }
    }

    private async Task OpenRepositoryAsync(ImagePickerRepositoryRow row)
    {
        await Picker.OpenRepositoryAsync(row);
        // The list that held the focus is gone once the tags show, unless the person moved on while PodWin waited.
        if (Picker.Live.ShowTags && FocusIsLostOrIn(RepositoryList))
        {
            LivePanel.UpdateLayout();
            if (!FocusFirstRowOf(TagList))
                LiveBackButton.Focus(FocusState.Programmatic);
        }
    }

    private bool FocusIsLostOrIn(DependencyObject container)
    {
        if (XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject focused)
            return true;
        return IsInside(focused, container);
    }

    private static bool IsInside(DependencyObject? element, DependencyObject container)
    {
        for (var parent = element; parent is not null; parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
        {
            if (ReferenceEquals(parent, container))
                return true;
        }
        return false;
    }

    private void RepositoryList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (disposed)
            return;
        if (args.InRecycleQueue || args.Item is not ImagePickerRepositoryRow row)
        {
            ClearLiveRowAutomation(args.ItemContainer);
            return;
        }
        AutomationProperties.SetName(args.ItemContainer, row.AccessibleName);
        AutomationProperties.SetAutomationId(args.ItemContainer, row.AutomationId);
    }

    private void TagList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (disposed)
            return;
        if (args.InRecycleQueue || args.Item is not ImagePickerTagRow row)
        {
            ClearLiveRowAutomation(args.ItemContainer);
            return;
        }
        ApplyTagAutomation(args.ItemContainer, row);
    }

    private static void ClearLiveRowAutomation(DependencyObject container)
    {
        AutomationProperties.SetName(container, "");
        AutomationProperties.SetAutomationId(container, "");
    }

    private static void ApplyTagAutomation(DependencyObject container, ImagePickerTagRow row)
    {
        AutomationProperties.SetName(container, row.AccessibleName);
        AutomationProperties.SetAutomationId(container, row.AutomationId);
    }

    private void Picker_TagRowChanged(object? sender, ImagePickerTagRow row)
    {
        if (TagList.ContainerFromItem(row) is { } container)
            ApplyTagAutomation(container, row);
    }

    private void TagList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is ImagePickerTagRow row)
            ChooseTagRow(row);
    }

    // Enter on a tag chooses it and nothing else, as it does on a starter. A repeat of a held key is taken.
    private void TagList_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not ListViewItem { Content: ImagePickerTagRow row })
            return;
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.TagRow, KeyOf(args), isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.ChooseRow:
                args.Handled = true;
                ChooseTagRow(row);
                break;
        }
    }

    private void ChooseTagRow(ImagePickerTagRow row)
    {
        if (Picker.ChooseTag(row))
            AnnounceNow();
    }

    private async void ShowMore_Click(object sender, RoutedEventArgs args)
    {
        await Picker.ShowMoreAsync();
        // The button goes when nothing more is left, and the focus goes with it: the last row is where the person was reading.
        if (sender is Button { Visibility: Visibility.Collapsed })
        {
            LivePanel.UpdateLayout();
            var list = ReferenceEquals(sender, RepositoriesMoreButton) ? RepositoryList : TagList;
            if (list.Items.Count > 0 && list.ContainerFromIndex(list.Items.Count - 1) is Control last)
                last.Focus(FocusState.Keyboard);
        }
    }

    private void LiveBack_Click(object sender, RoutedEventArgs args)
    {
        Picker.BackToResults();
        LivePanel.UpdateLayout();
        if (!FocusFirstRowOf(RepositoryList))
            LiveQueryBox.Focus(FocusState.Programmatic);
    }

    private async void ApplyFilter_Click(object sender, RoutedEventArgs args) => await Picker.ApplyTagFilterAsync();

    private async void TagFilter_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.TagFilter, KeyOf(args), isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.ApplyTagFilter:
                args.Handled = true;
                await Picker.ApplyTagFilterAsync();
                break;
        }
    }

    private async void LookUpTag_Click(object sender, RoutedEventArgs args) => await Picker.LookUpTagAsync();

    private async void ExactTag_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        switch (ImagePickerKeyboard.Decide(ImagePickerKeyTarget.ExactTag, KeyOf(args), isRepeat: IsRepeat(args)))
        {
            case ImagePickerKeyAction.Swallow:
                args.Handled = true;
                break;
            case ImagePickerKeyAction.LookUpTag:
                args.Handled = true;
                await Picker.LookUpTagAsync();
                break;
        }
    }
}
