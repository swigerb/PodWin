using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PodWin.Presentation;

public enum SessionSwitchAction
{
    None,
    Switch,
    OpenSessionControls
}

/// <summary>
/// What every entry point shows when Pull, Load, or Run can't use the connection: one reason that names the real cause,
/// and one action with one label and one accessible name. While the connected session belongs to another program, the
/// action switches to the PodWin session when the switch is offered. Otherwise it opens the session controls, where the
/// flyout already has the text and action for that case. While PodWin is working on its session there is nothing to
/// choose, so there is no action. A state with no action shows no button at all, so a button never has an empty label
/// or name.
/// </summary>
public sealed partial class SessionSwitchViewModel(IUiStrings strings) : ObservableObject
{
    private SessionStatusInput? input;

    public SessionSwitchPlan Plan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBarVisible))]
    [NotifyPropertyChangedFor(nameof(ConnectedToExternal))]
    [NotifyPropertyChangedFor(nameof(Reason))]
    [NotifyPropertyChangedFor(nameof(BarMessage))]
    [NotifyPropertyChangedFor(nameof(PullMessage))]
    [NotifyPropertyChangedFor(nameof(PullName))]
    [NotifyPropertyChangedFor(nameof(Action))]
    [NotifyPropertyChangedFor(nameof(HasAction))]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial SessionNeed Need { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Action))]
    [NotifyPropertyChangedFor(nameof(HasAction))]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial bool IsOffered { get; private set; }

    /// <summary>True from the moment the person accepts the review until the switch ends.</summary>
    public bool IsSwitching { get; private set; }

    public bool ConnectedToExternal => Need == SessionNeed.AnotherProgram;

    /// <summary>The Images page shows its explanation while the connection can't serve Pull, Load, and Run.</summary>
    public bool IsBarVisible => Need != SessionNeed.None;

    /// <summary>The cause, in one text. Empty when nothing stands in the way.</summary>
    public string Reason => Need switch
    {
        SessionNeed.AnotherProgram => strings.GetString("SessionNeedAnotherProgram"),
        SessionNeed.NotConfirmed => strings.GetString("SessionNeedNotConfirmed"),
        SessionNeed.Working => strings.GetString("SessionNeedWorking"),
        _ => string.Empty
    };

    public string BarMessage => Reason;

    /// <summary>
    /// What the Pull dialog says when it can't pull. With nothing to explain, PodWin is busy with another operation.
    /// </summary>
    public string PullMessage => Need == SessionNeed.None ? strings.GetString("ImagePullPodWinBusy") : Reason;

    /// <summary>
    /// The accessible name of the Pull dialog's unavailable bar: its title and the reason. The bar opens together with the
    /// dialog, so WinUI never says it, and a screen reader hears only what the focus is on. A name that held just the
    /// title left the reason unread, so the reason is part of the name. The action button carries it as help text too.
    /// </summary>
    public string PullName => string.Format(
        CultureInfo.CurrentCulture, strings.GetString("ImagePullUnavailableName"), PullMessage);

    public SessionSwitchAction Action => Need switch
    {
        SessionNeed.AnotherProgram => IsOffered ? SessionSwitchAction.Switch : SessionSwitchAction.OpenSessionControls,
        SessionNeed.NotConfirmed => SessionSwitchAction.OpenSessionControls,
        _ => SessionSwitchAction.None
    };

    public bool HasAction => Action != SessionSwitchAction.None;

    public string ActionText => Action switch
    {
        SessionSwitchAction.Switch => strings.GetString("SessionSwitchActionText"),
        SessionSwitchAction.OpenSessionControls => strings.GetString("SessionSwitchOpenControlsText"),
        _ => string.Empty
    };

    public string ActionName => Action switch
    {
        SessionSwitchAction.Switch => strings.GetString("SessionSwitchActionName"),
        SessionSwitchAction.OpenSessionControls => strings.GetString("SessionSwitchOpenControlsName"),
        _ => string.Empty
    };

    public void Update(SessionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        this.input = input;
        Plan = SessionSwitchPlanner.For(input);
        Need = SessionSwitchPlanner.NeedFor(input, IsSwitching);
        IsOffered = Plan != SessionSwitchPlan.None;
    }

    /// <summary>
    /// Marks the switch as running, so every entry point waits for its result instead of starting something that the
    /// switch is about to change.
    /// </summary>
    public void SetSwitching(bool switching)
    {
        if (IsSwitching == switching)
            return;
        IsSwitching = switching;
        if (input is not null)
            Update(input);
    }
}
