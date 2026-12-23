using CommunityToolkit.Mvvm.ComponentModel;

namespace PodWin.Presentation;

public enum SessionSwitchAction
{
    None,
    Switch,
    OpenSessionControls
}

/// <summary>
/// What every entry point shows for <b>Switch to PodWin session</b>: one label, one accessible name, and the explanation
/// for pages that need the PodWin session. While the connection is external, the button switches when the switch is
/// offered. Otherwise it opens the session controls, where the flyout already has the text and action for that case.
/// </summary>
public sealed partial class SessionSwitchViewModel(IUiStrings strings) : ObservableObject
{
    public SessionSwitchPlan Plan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBarVisible))]
    [NotifyPropertyChangedFor(nameof(Action))]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial bool ConnectedToExternal { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Action))]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial bool IsOffered { get; private set; }

    /// <summary>The Images page shows its explanation while the connection is not the PodWin session.</summary>
    public bool IsBarVisible => ConnectedToExternal;

    public SessionSwitchAction Action => !ConnectedToExternal
        ? SessionSwitchAction.None
        : IsOffered ? SessionSwitchAction.Switch : SessionSwitchAction.OpenSessionControls;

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

    public string BarMessage => strings.GetString("SessionSwitchImagesBar");

    public void Update(SessionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Plan = SessionSwitchPlanner.For(input);
        ConnectedToExternal = input.ConnectedSessionName is not null && !input.ConnectedIsOwned;
        IsOffered = Plan != SessionSwitchPlan.None;
    }
}
