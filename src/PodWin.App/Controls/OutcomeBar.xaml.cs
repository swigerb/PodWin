using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// Shows one result: what an operation did, whether the list was read again, and that read when it's still needed.
/// </summary>
public sealed partial class OutcomeBar : UserControl
{
    public static readonly DependencyProperty CanReadProperty = DependencyProperty.Register(
        nameof(CanRead), typeof(bool), typeof(OutcomeBar),
        new PropertyMetadata(false, static (sender, _) => ((OutcomeBar)sender).ApplyRefreshState()));

    private OutcomeBannerViewModel? outcome;
    private bool wrapsLongWords;

    public OutcomeBar()
    {
        InitializeComponent();
        RefreshFocusReturn.Attach(RefreshButton);
        // InfoBar announces that it opened only if its automation peer already exists.
        FrameworkElementAutomationPeer.CreatePeerForElement(Bar);
        Bar.Loaded += (_, _) => WrapLongWords();
    }

    /// <summary>Raised by <b>Refresh inventory</b>. The page reads its list. It must never repeat the operation.</summary>
    public event EventHandler? RefreshRequested;

    public OutcomeBannerViewModel? Outcome
    {
        get => outcome;
        set
        {
            if (ReferenceEquals(outcome, value))
                return;
            if (outcome is not null)
            {
                outcome.PropertyChanged -= Outcome_PropertyChanged;
                outcome.OpenResultChanged -= Outcome_OpenResultChanged;
            }
            outcome = value;
            if (outcome is not null)
            {
                outcome.PropertyChanged += Outcome_PropertyChanged;
                outcome.OpenResultChanged += Outcome_OpenResultChanged;
            }
            Apply();
        }
    }

    /// <summary>The page can read its list right now.</summary>
    public bool CanRead
    {
        get => (bool)GetValue(CanReadProperty);
        set => SetValue(CanReadProperty, value);
    }

    /// <summary>The automation ID of the banner. The button's ID adds "Refresh".</summary>
    public string OutcomeId
    {
        get => AutomationProperties.GetAutomationId(Bar);
        set
        {
            AutomationProperties.SetAutomationId(Bar, value);
            AutomationProperties.SetAutomationId(RefreshButton, value + "Refresh");
        }
    }

    public bool IsClosable
    {
        get => Bar.IsClosable;
        set => Bar.IsClosable = value;
    }

    /// <summary>False when the owner already shows the title, such as a dialog.</summary>
    public bool ShowsTitle { get; set; } = true;

    /// <summary>
    /// For a page whose list closed with the focused row. Focus would land on the search box above and scroll this
    /// result out of view, and its button is the only next step. Focus moves only while <paramref name="isStillWanted"/>
    /// says that the person hasn't chosen another place since the operation began.
    /// </summary>
    public void FocusRefresh(Func<bool> isStillWanted) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (IsLoaded && isStillWanted() && RefreshButton is { Visibility: Visibility.Visible, IsEnabled: true })
            RefreshButton.Focus(FocusState.Programmatic);
    });

    private void Outcome_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OutcomeBannerViewModel.Current))
            Apply();
        else if (e.PropertyName == nameof(OutcomeBannerViewModel.CanReadSession))
            ApplyRefreshState();
    }

    private void Apply()
    {
        if (outcome?.Current is not { } current)
        {
            Bar.IsOpen = false;
            Visibility = Visibility.Collapsed;
            return;
        }
        // InfoBar reads its title and message aloud when it opens, so they must be set first.
        Bar.Severity = current.Severity switch
        {
            OutcomeSeverity.Success => InfoBarSeverity.Success,
            OutcomeSeverity.Warning => InfoBarSeverity.Warning,
            OutcomeSeverity.Error => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational
        };
        Bar.Title = ShowsTitle ? current.Title : "";
        Bar.Message = current.Message;
        RefreshButton.Visibility = current.OffersRefresh ? Visibility.Visible : Visibility.Collapsed;
        ApplyRefreshState();
        Visibility = Visibility.Visible;
        WrapLongWords();
        if (Bar.IsOpen)
            return;
        Bar.IsOpen = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (IsLoaded && Bar.IsOpen)
                Bar.StartBringIntoView();
        });
    }

    private void ApplyRefreshState() => RefreshButton.IsEnabled = CanRead && outcome?.CanReadSession == true;

    // InfoBar breaks its title and message only between words, so a container ID or a long image reference is cut off at
    // the edge. Both let a word that doesn't fit wrap anywhere. The text parts exist once the template is applied.
    private void WrapLongWords()
    {
        if (wrapsLongWords)
            return;
        Bar.ApplyTemplate();
        var wrapped = 0;
        foreach (var text in TextBlocks(Bar).Where(text => text.Name is "Title" or "Message"))
        {
            text.TextWrapping = TextWrapping.Wrap;
            wrapped++;
        }
        wrapsLongWords = wrapped == 2;
    }

    private static IEnumerable<TextBlock> TextBlocks(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TextBlock text)
                yield return text;
            foreach (var descendant in TextBlocks(child))
                yield return descendant;
        }
    }

    private void Outcome_OpenResultChanged(object? sender, EventArgs e)
    {
        // A page that isn't on screen stays silent.
        if (IsLoaded && outcome?.Current is { } current)
            FrameworkElementAutomationPeer.FromElement(Bar)?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.ImportantMostRecent,
                current.Title + Environment.NewLine + current.Message,
                "PodWinOperationOutcome");
    }

    // Outcome changes close the bar too. Only the close button is the user's own choice.
    private void Bar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
            outcome?.Dismiss();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);
}
