using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public interface ISessionLifecycleActions
{
    RuntimeSession? Target { get; }
    SessionState State { get; }
    Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, bool hasExplicitConsent,
        CancellationToken cancellationToken);
}

public sealed class OwnedSessionLifecycleActions(SessionObservationFlow observation) : ISessionLifecycleActions
{
    public RuntimeSession? Target => observation.Target;
    public SessionState State => observation.State;

    public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, bool hasExplicitConsent,
        CancellationToken cancellationToken) =>
        observation.ObserveAsync(confirmedTarget, hasExplicitConsent, cancellationToken);
}

public sealed partial class SessionLifecycleViewModel : ObservableObject
{
    private readonly ISessionLifecycleActions actions;
    private readonly IUiStrings strings;
    private bool operationUncertain;

    public SessionLifecycleViewModel(ISessionLifecycleActions actions, IUiStrings strings)
    {
        this.actions = actions;
        this.strings = strings;
    }

    public RuntimeSession? Target => actions.Target;
    public SessionState State => operationUncertain ? SessionState.Unknown : actions.State;
    public bool CanObserve => !IsBusy && Target is not null;

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    public string StatusText => Target is not { } target
        ? strings.GetString("OwnedSessionNoTarget")
        : string.Format(CultureInfo.CurrentCulture, strings.GetString("OwnedSessionStatus"),
            target.Name, target.Id, strings.GetString(State switch
            {
                SessionState.Running => "OwnedSessionStateRunning",
                SessionState.Stopped => "OwnedSessionStateStopped",
                _ => "OwnedSessionStateUnknown"
            }));

    public string ObserveTitle(RuntimeSession target) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("OwnedSessionObserveTitle"),
            target.Name, target.Id);

    public string ObserveMessage(RuntimeSession target) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("OwnedSessionObserveMessage"),
            target.Name, target.Id);

    public async Task<SessionState> ObserveAsync(
        RuntimeSession? confirmedTarget, bool hasExplicitConsent, CancellationToken cancellationToken)
    {
        if (!hasExplicitConsent)
            return State;
        RequireExactTarget(confirmedTarget);
        BeginOperation();
        try
        {
            var state = await actions.ObserveAsync(confirmedTarget, true, cancellationToken);
            operationUncertain = false;
            return state;
        }
        catch
        {
            operationUncertain = true;
            throw;
        }
        finally { EndOperation(); }
    }

    private void RequireExactTarget(RuntimeSession? confirmedTarget)
    {
        if (confirmedTarget is null || confirmedTarget != Target)
            throw new InvalidOperationException("Confirm an action for the exact PodWin-owned session.");
    }

    private void BeginOperation()
    {
        if (IsBusy)
            throw new InvalidOperationException("A PodWin-owned session operation is already in progress.");
        IsBusy = true;
        operationUncertain = true;
        NotifyStatusChanged();
    }

    private void EndOperation()
    {
        IsBusy = false;
        NotifyStatusChanged();
    }

    private void NotifyStatusChanged()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(CanObserve));
    }
}
