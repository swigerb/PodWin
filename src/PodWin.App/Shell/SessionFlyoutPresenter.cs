using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App.Shell;

internal sealed record SessionFlyoutParts(
    Grid Root,
    Flyout Flyout,
    DropDownButton Trigger,
    TextBlock Heading,
    ScrollViewer Scroll,
    ComboBox Picker,
    TextBlock BadgeText,
    FontIcon BadgeNeutralGlyph,
    FontIcon BadgeSuccessGlyph,
    FontIcon BadgeCautionGlyph,
    FontIcon BadgeCriticalGlyph,
    Border CapabilityPill,
    TextBlock CapabilityText,
    StackPanel GuidancePanel,
    TextBlock GuidanceText,
    Button SwitchToPodWinSessionButton,
    TextBlock RetainedStatusText,
    TextBlock OwnedStatusText,
    StackPanel OwnedStatusPanel,
    TextBlock OwnedRecoveryText,
    Grid PrimaryActions,
    StackPanel SecondaryActions,
    Button ConnectButton,
    Button SwitchSessionButton,
    Button ObserveOwnedSessionButton,
    Button DisconnectButton,
    Button CreateOwnedSessionButton,
    Button RemoveEmptySessionRootButton,
    Button ReconnectOwnedSessionButton,
    Button CheckAgainButton,
    Button DiscoverButton,
    Button TerminateOwnedSessionButton);

internal sealed record SessionFlyoutCallbacks(
    Func<bool> IsClosing,
    Func<bool> IsBusy,
    Func<RuntimeSession?> ConnectedSession,
    Func<bool> CanUseRuntime,
    Func<IReadOnlyList<RuntimeSession>?> DiscoveredSessions,
    Func<Task> ConnectSelectedAsync,
    Action Disconnect,
    Action InvalidSelection,
    Action ClearConnection,
    Action CloseConnectionForSwitch,
    Action<SessionSwitchResult> ReportSwitch,
    Action<bool> SwitchingChanged,
    Action ShowDisconnectedSelectionNotice,
    Func<Task> DiscoverAsync,
    Func<Func<CancellationToken, Task>, Task> RunOperationAsync,
    Func<RuntimeSession, CancellationToken, Task> ConnectOwnedAfterConsentAsync,
    Action<Exception> ReportOwnedConnectFailure,
    Action<SessionLaunchFlowState> ReportSessionFlow,
    Action<SessionLaunchFlowState> ReportObservedSessionFlow,
    Action ApplySessionStatus,
    Action UpdateControls,
    Action NotifyCloseIdle,
    CancellationToken LifetimeToken,
    Func<RuntimeSession, Task<bool>?>? DisconnectQuestion = null);

public sealed class SessionFlyoutPresenterFactory(
    IUiStrings strings,
    SessionLaunchFlowViewModel sessionFlow,
    SessionStatusViewModel sessionStatus,
    ISessionStorage sessionStorage,
    OwnedSessionRequestDefaults requestDefaults,
    SettingsViewModel settings)
{
    internal SessionFlyoutPresenter Create(SessionFlyoutParts parts, SessionFlyoutCallbacks callbacks) =>
        new(parts, strings, sessionFlow, sessionStatus, sessionStorage,
            requestDefaults, settings, callbacks);
}

internal sealed class SessionFlyoutPresenter : IDisposable
{
    private readonly SessionFlyoutParts parts;
    private readonly IUiStrings strings;
    private readonly SessionLaunchFlowViewModel sessionFlow;
    private readonly SessionStatusViewModel sessionStatus;
    private readonly ISessionStorage sessionStorage;
    private readonly OwnedSessionRequestDefaults requestDefaults;
    private readonly SettingsViewModel settings;
    private readonly SessionFlyoutCallbacks callbacks;
    private readonly double primaryRowSpacing;
    private readonly RetainedSessionProbeCoordinator retainedSessionProbeCoordinator;
    private bool isSelectingSession;
    private bool disposed;
    // The latest status the shell applied. The switch reads its plan from it, so the review and the flyout agree.
    private SessionStatusInput? latestInput;

    public RetainedSessionProbeResult RetainedSessionState =>
        retainedSessionProbeCoordinator.State;
    public bool IsRetainedSessionProbeInFlight =>
        retainedSessionProbeCoordinator.IsInFlight;
    public bool RetainedSessionProbeExhausted =>
        retainedSessionProbeCoordinator.Exhausted;
    public string? RetainedSessionRepairPath =>
        retainedSessionProbeCoordinator.RepairPath;
    public string? RetainedSessionBlockingPath =>
        RetainedSessionState == RetainedSessionProbeResult.Unusable &&
        sessionStorage is IEmptyPrivateSessionRootRemover remover
            ? remover.GetEmptyPrivateSessionRootPath()
            : null;

    public SessionFlyoutPresenter(
        SessionFlyoutParts parts,
        IUiStrings strings,
        SessionLaunchFlowViewModel sessionFlow,
        SessionStatusViewModel sessionStatus,
        ISessionStorage sessionStorage,
        OwnedSessionRequestDefaults requestDefaults,
        SettingsViewModel settings,
        SessionFlyoutCallbacks callbacks)
    {
        this.parts = parts;
        this.strings = strings;
        this.sessionFlow = sessionFlow;
        this.sessionStatus = sessionStatus;
        this.sessionStorage = sessionStorage;
        this.requestDefaults = requestDefaults;
        this.settings = settings;
        this.callbacks = callbacks;
        primaryRowSpacing = parts.PrimaryActions.RowSpacing;
        retainedSessionProbeCoordinator = new(
            token => Task.Run(() =>
            {
                var resolution = RetainedSessionRequestResolver.ResolveWithStatus(
                    sessionStorage, settings, requestDefaults.LegacyRequest);
                var outcome = RetainedSessionProbePolicy.Probe(sessionStorage, resolution.Request);
                return RetainedSessionRequestResolver.NormalizeProbeOutcome(
                    outcome, resolution.StorageReadFailed);
            }, token),
            ApplyRetainedProbeStatus,
            () => disposed || callbacks.IsClosing(),
            action => parts.Root.DispatcherQueue.TryEnqueue(() => action()),
            () => RetainedSessionProbePolicy.ShouldProbe(
                sessionFlow.IsBusy, sessionFlow.Target is not null));
        AutomationProperties.SetName(parts.Scroll, parts.Heading.Text);
        ToolTipService.SetToolTip(parts.DisconnectButton, strings.GetString("ShellDisconnectHelp"));
        parts.Flyout.Opened += Flyout_Opened;
        parts.Picker.SelectionChanged += Picker_SelectionChanged;
        parts.ConnectButton.Click += Connect_Click;
        parts.SwitchSessionButton.Click += Connect_Click;
        parts.DisconnectButton.Click += Disconnect_Click;
        parts.DiscoverButton.Click += Discover_Click;
        parts.CreateOwnedSessionButton.Click += CreateOwnedSession_Click;
        parts.RemoveEmptySessionRootButton.Click += RemoveEmptySessionRoot_Click;
        parts.ReconnectOwnedSessionButton.Click += ReconnectOwnedSession_Click;
        parts.CheckAgainButton.Click += CheckAgain_Click;
        parts.ObserveOwnedSessionButton.Click += ObserveOwnedSession_Click;
        parts.TerminateOwnedSessionButton.Click += TerminateOwnedSession_Click;
        parts.SwitchToPodWinSessionButton.Click += SwitchToPodWinSession_Click;
        sessionFlow.PropertyChanged += SessionFlow_PropertyChanged;
    }

    public bool IsSelectingSession => isSelectingSession;

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        parts.Flyout.Opened -= Flyout_Opened;
        parts.Picker.SelectionChanged -= Picker_SelectionChanged;
        parts.ConnectButton.Click -= Connect_Click;
        parts.SwitchSessionButton.Click -= Connect_Click;
        parts.DisconnectButton.Click -= Disconnect_Click;
        parts.DiscoverButton.Click -= Discover_Click;
        parts.CreateOwnedSessionButton.Click -= CreateOwnedSession_Click;
        parts.RemoveEmptySessionRootButton.Click -= RemoveEmptySessionRoot_Click;
        parts.ReconnectOwnedSessionButton.Click -= ReconnectOwnedSession_Click;
        parts.CheckAgainButton.Click -= CheckAgain_Click;
        parts.ObserveOwnedSessionButton.Click -= ObserveOwnedSession_Click;
        parts.TerminateOwnedSessionButton.Click -= TerminateOwnedSession_Click;
        parts.SwitchToPodWinSessionButton.Click -= SwitchToPodWinSession_Click;
        sessionFlow.PropertyChanged -= SessionFlow_PropertyChanged;
        GC.SuppressFinalize(this);
    }

    private void Flyout_Opened(object? sender, object e)
    {
        if (disposed)
            return;
        _ = RefreshRetainedSessionAsync(callbacks.LifetimeToken);
        callbacks.ApplySessionStatus();
        ApplyAccent();
        KeepFocus();
    }

    private void Picker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (disposed || isSelectingSession || parts.Picker.SelectedItem is not SessionPickerItem)
            return;
        if (callbacks.ConnectedSession() is null && !callbacks.IsBusy())
        {
            callbacks.ClearConnection();
            callbacks.ShowDisconnectedSelectionNotice();
        }
        callbacks.UpdateControls();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) =>
        await callbacks.ConnectSelectedAsync();

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        DisconnectFromFlyout();
    }

    private async void Discover_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        await callbacks.DiscoverAsync();
        RestoreFocus();
    }

    private async void CheckAgain_Click(object sender, RoutedEventArgs e) =>
        await CheckAgainAsync();

    private async void SwitchToPodWinSession_Click(object sender, RoutedEventArgs e) =>
        await SwitchToPodWinSessionAsync();

    /// <summary>
    /// The card's and the flyout's <b>Check again</b>. It reads the kept-session folders. While an unknown result or a
    /// taken name holds Create session back, it also runs discovery, and only then can the hold lift. Neither read
    /// starts a VM. The flow decides what a check proves and reports what it found.
    /// </summary>
    public async Task CheckAgainAsync()
    {
        if (disposed || callbacks.IsClosing())
            return;
        await sessionFlow.CheckAgainAsync(new CheckPorts(this), callbacks.LifetimeToken);
        callbacks.ApplySessionStatus();
    }

    // What Check again reads. A folder read counts only when it finished after the check began, because a refresh that
    // finds a read already running does nothing and leaves an older answer behind.
    private sealed class CheckPorts(SessionFlyoutPresenter presenter) : ISetupCheckPorts
    {
        public bool IsClosing => presenter.disposed || presenter.callbacks.IsClosing();

        public IReadOnlyList<RuntimeSession>? DiscoveredSessions() => presenter.callbacks.DiscoveredSessions();

        public Task DiscoverAsync() => presenter.callbacks.DiscoverAsync();

        public async Task<FolderRead> ReadFoldersAsync(CancellationToken cancellationToken)
        {
            var coordinator = presenter.retainedSessionProbeCoordinator;
            var before = coordinator.State;
            var completed = coordinator.Completed;
            await presenter.RefreshRetainedSessionAsync(cancellationToken);
            var answered = coordinator.Completed != completed && !coordinator.IsInFlight && !coordinator.Exhausted;
            return new(before, answered ? coordinator.State : null);
        }
    }

    private async void CreateOwnedSession_Click(object sender, RoutedEventArgs e) =>
        await CreateOwnedSessionAsync();

    public async Task CreateOwnedSessionAsync()
    {
        if (disposed || callbacks.IsClosing())
            return;
        if (sessionFlow.RefuseUnqualifiedCreate() is { } refused)
        {
            await RunOwnedOperationAsync(_ => Task.FromResult(refused));
            return;
        }
        var request = await ConfigureOwnedSessionAsync();
        if (request is null)
            return;
        Exception? connectFailure = null;
        await RunOwnedOperationAsync(async token =>
        {
            sessionFlow.AuthorizeConsolidatedConnect();
            var state = await sessionFlow.CreateAsync(request, ConfirmOwnedSession, token);
            var target = sessionFlow.Target;
            var completion = await OwnedSessionCreateCompletionPolicy.CompleteAsync(
                state,
                state == SessionLaunchFlowState.ReadyForObservation &&
                    sessionFlow.State == SessionState.Running &&
                    target is not null,
                () => settings.SetOwnedSessionAsync(request, token),
                () => callbacks.ConnectOwnedAfterConsentAsync(target!, token),
                () =>
                {
                    sessionFlow.ConsentedConnectionCompleted(target!);
                    SelectConnectedSession(target);
                },
                token);
            connectFailure = completion.ConnectionFailure;
            // Step 3 ends here, whether the read worked, failed, or never began.
            if (sessionFlow.SetupStep == SessionSetupStep.Reading)
                sessionFlow.EndReadingLists(failed: connectFailure is not null);
            return completion.State;
        });
        if (connectFailure is not null)
        {
            callbacks.ReportOwnedConnectFailure(connectFailure);
            callbacks.ApplySessionStatus();
        }
    }

    private async void ReconnectOwnedSession_Click(object sender, RoutedEventArgs e) =>
        await ReconnectOwnedSessionAsync();

    private async void RemoveEmptySessionRoot_Click(object sender, RoutedEventArgs e) =>
        await RemoveEmptySessionRootAsync();

    public async Task RemoveEmptySessionRootAsync()
    {
        if (sessionStorage is not IEmptyPrivateSessionRootRemover remover ||
            RetainedSessionState != RetainedSessionProbeResult.EmptyPrivateRoot ||
            disposed || callbacks.IsClosing())
            return;
        Dismiss();
        var accepted = await ContentDialogPresenter.ConfirmAsync(
            parts.Root.XamlRoot,
            SessionConsentText.RemoveEmptySessionRoot(
                strings, remover.GetEmptyPrivateSessionRootPath()),
            callbacks.LifetimeToken);
        RestoreFocus();
        if (!accepted)
            return;
        try
        {
            await callbacks.RunOperationAsync(token =>
            {
                token.ThrowIfCancellationRequested();
                remover.RemoveEmptyPrivateSessionRoot();
                return Task.CompletedTask;
            });
        }
        finally
        {
            await RefreshRetainedSessionAsync(callbacks.LifetimeToken);
        }
    }

    public Task ReconnectOwnedSessionAsync() =>
        RunConnectingOperationAsync(async token =>
        {
            sessionFlow.AuthorizeConsolidatedConnect();
            return await sessionFlow.ReconnectAsync(
                RetainedSessionRequestResolver.Resolve(
                    sessionStorage, settings, requestDefaults.LegacyRequest),
                ConfirmOwnedSession, token);
        }, callbacks.ReportSessionFlow);

    private async void ObserveOwnedSession_Click(object sender, RoutedEventArgs e) =>
        await ObserveOwnedSessionAsync();

    public Task ObserveOwnedSessionAsync() =>
        RunOwnedOperationAsync(token =>
            sessionFlow.ObserveAsync(ConfirmOwnedSession, token),
            callbacks.ReportObservedSessionFlow);

    /// <summary>
    /// The card's <b>Check &amp; connect</b>: one consent for the state check and the connection, with the same
    /// consolidated authorization as Create &amp; connect.
    /// </summary>
    public Task CheckAndConnectOwnedSessionAsync() =>
        RunConnectingOperationAsync(async token =>
        {
            sessionFlow.AuthorizeConsolidatedConnect();
            return await sessionFlow.ObserveAsync(ConfirmOwnedSession, token);
        }, callbacks.ReportObservedSessionFlow);

    // Reopen and check run the flow, then step 3 reads the lists of the session that the flow proved to run. A failed
    // read is reported after the flow's own notice, so the person sees what failed. Step 3 ends here either way.
    private async Task RunConnectingOperationAsync(
        Func<CancellationToken, Task<SessionLaunchFlowState>> launch,
        Action<SessionLaunchFlowState> report)
    {
        Exception? connectFailure = null;
        await RunOwnedOperationAsync(async token =>
        {
            var state = await launch(token);
            if (state is SessionLaunchFlowState.ReadyForObservation or SessionLaunchFlowState.Running &&
                sessionFlow.State == SessionState.Running && sessionFlow.Target is { } target)
            {
                try
                {
                    await callbacks.ConnectOwnedAfterConsentAsync(target, token);
                    sessionFlow.ConsentedConnectionCompleted(target);
                    SelectConnectedSession(target);
                    state = SessionLaunchFlowState.Running;
                }
                catch (Exception failure) when (failure is not OperationCanceledException)
                {
                    connectFailure = failure;
                }
            }
            if (sessionFlow.SetupStep == SessionSetupStep.Reading)
                sessionFlow.EndReadingLists(failed: connectFailure is not null);
            return state;
        }, report);
        if (connectFailure is not null)
        {
            callbacks.ReportOwnedConnectFailure(connectFailure);
            callbacks.ApplySessionStatus();
        }
    }

    /// <summary>
    /// Switch to PodWin session. Every entry point calls this one command. Order: the settings form when a session is
    /// created, then one review, then create, reopen, or check the PodWin session while the current connection stays
    /// open, then close that connection, then connect to the PodWin session. <b>Cancel</b> changes nothing.
    /// </summary>
    public async Task SwitchToPodWinSessionAsync()
    {
        if (disposed || callbacks.IsClosing())
            return;
        Dismiss();
        await callbacks.RunOperationAsync(async token =>
        {
            SessionSwitchResult? result = null;
            try
            {
                result = await SessionSwitchFlow.RunAsync(new SwitchPorts(this), token);
            }
            finally
            {
                // The pages wait only while the switch really runs, whatever way it ends.
                callbacks.SwitchingChanged(false);
                // Step 3 ends here, whatever happened to the connection.
                if (sessionFlow.SetupStep == SessionSetupStep.Reading)
                    sessionFlow.EndReadingLists(failed: result?.Outcome == SessionSwitchOutcome.FailedAfterClose);
            }
            callbacks.ReportSwitch(result!);
        });
        RestoreFocus();
    }

    private sealed class SwitchPorts(SessionFlyoutPresenter presenter) : ISessionSwitchPorts
    {
        public RuntimeSession? Connection =>
            presenter.callbacks.ConnectedSession() is { } connected && connected != presenter.sessionFlow.Target
                ? connected
                : null;

        public SessionSwitchPlan CurrentPlan() =>
            presenter.latestInput is { } input ? SessionSwitchPlanner.For(input) : SessionSwitchPlan.None;

        public string? WhyCreateIsRefused() =>
            presenter.sessionFlow.RefuseUnqualifiedCreate() is not null ? presenter.sessionFlow.StatusText : null;

        public Task<SessionCreationRequest?> ChooseSettingsAsync(CancellationToken cancellationToken) =>
            presenter.ConfigureOwnedSessionAsync();

        public SessionSwitchReview Describe(
            SessionSwitchPlan plan, RuntimeSession connection, SessionCreationRequest? chosen) =>
            SessionSwitchRules.Review(
                plan,
                connection,
                chosen,
                plan == SessionSwitchPlan.Reopen
                    ? RetainedSessionRequestResolver.Resolve(
                        presenter.sessionStorage, presenter.settings, presenter.requestDefaults.LegacyRequest)
                    : null,
                presenter.sessionFlow.Target);

        public async Task<bool> ReviewAsync(SessionSwitchReview review, CancellationToken cancellationToken)
        {
            presenter.Dismiss();
            var accepted = await ContentDialogPresenter.ConfirmAsync(
                presenter.parts.Root.XamlRoot, presenter.sessionFlow.SwitchReview(review), cancellationToken,
                dialog => AutomationProperties.SetAutomationId(dialog, "SessionSwitchReviewDialog"));
            presenter.RestoreFocus();
            return accepted;
        }

        public Task<RuntimeSession> PrepareAsync(SessionSwitchReview review, CancellationToken cancellationToken)
        {
            // From here on the person has agreed, and the pages that need the PodWin session wait for the result.
            presenter.callbacks.SwitchingChanged(true);
            return presenter.PrepareSwitchTargetAsync(review, cancellationToken);
        }

        public void CloseConnection(RuntimeSession connection)
        {
            // The old connection must not stay picked, or Connect would reopen it instead of the PodWin session.
            presenter.Select(null);
            presenter.callbacks.CloseConnectionForSwitch();
        }

        public async Task ConnectToPodWinSessionAsync(RuntimeSession target, CancellationToken cancellationToken)
        {
            presenter.sessionFlow.BeginReadingLists();
            await presenter.callbacks.ConnectOwnedAfterConsentAsync(target, cancellationToken);
            presenter.sessionFlow.ConsentedConnectionCompleted(target);
            presenter.SelectConnectedSession(target);
        }
    }

    // The review already covered the exact session and its settings, so the flow's own dialogs answer yes at once, and
    // the settings are exactly the ones that the review showed. The flow still proves that the session runs, and that it
    // is the session that the review named, before the current connection closes.
    private async Task<RuntimeSession> PrepareSwitchTargetAsync(
        SessionSwitchReview review, CancellationToken cancellationToken)
    {
        static Task<bool> Reviewed(SessionLaunchConfirmation confirmation, CancellationToken token) =>
            Task.FromResult(true);

        switch (review.Plan)
        {
            case SessionSwitchPlan.Create:
                var request = review.Settings ?? throw new InvalidOperationException();
                if (sessionFlow.RefuseUnqualifiedCreate() is not null)
                    throw new SessionSwitchPrepareException(sessionFlow.StatusText);
                sessionFlow.AuthorizeConsolidatedConnect();
                var created = await sessionFlow.CreateAsync(request, Reviewed, cancellationToken);
                await OwnedSessionCreateCompletionPolicy.CompleteAsync(
                    created, false, () => settings.SetOwnedSessionAsync(request, cancellationToken),
                    () => Task.CompletedTask, () => { }, cancellationToken);
                break;
            case SessionSwitchPlan.Reopen:
                sessionFlow.AuthorizeConsolidatedConnect();
                await sessionFlow.ReconnectAsync(
                    review.Settings ?? throw new InvalidOperationException(), Reviewed, cancellationToken);
                break;
            case SessionSwitchPlan.Check:
                sessionFlow.AuthorizeConsolidatedConnect();
                await sessionFlow.ObserveAsync(Reviewed, cancellationToken);
                break;
        }

        return SessionSwitchRules.ProvenTarget(
                review, sessionFlow.Target, sessionFlow.State,
                sessionFlow.FlowState is SessionLaunchFlowState.ReadyForObservation or SessionLaunchFlowState.Running)
            ?? throw new SessionSwitchPrepareException(sessionFlow.StatusText);
    }

    private async void TerminateOwnedSession_Click(object sender, RoutedEventArgs e) =>
        await RunOwnedOperationAsync(token =>
            sessionFlow.TerminateAsync(ConfirmOwnedSession, token));

    private async Task RunOwnedOperationAsync(
        Func<CancellationToken, Task<SessionLaunchFlowState>> operation,
        Action<SessionLaunchFlowState>? report = null)
    {
        Dismiss();
        await callbacks.RunOperationAsync(async token =>
            (report ?? callbacks.ReportSessionFlow)(await operation(token)));
    }

    private async Task<bool> ConfirmOwnedSession(
        SessionLaunchConfirmation confirmation, CancellationToken cancellationToken)
    {
        Dismiss();
        var accepted = await ContentDialogPresenter.ConfirmAsync(
            parts.Root.XamlRoot, confirmation.Content, cancellationToken);
        RestoreFocus();
        return accepted;
    }

    private void SessionFlow_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (disposed || callbacks.IsClosing())
            return;

        if (args.PropertyName == nameof(SessionLaunchFlowViewModel.FlowState))
            sessionFlow.RefreshExternalSessions();
        else if (args.PropertyName == nameof(SessionLaunchFlowViewModel.ExternalSessions))
            SynchronizePicker();

        if (args.PropertyName == nameof(SessionLaunchFlowViewModel.FlowState) &&
            sessionFlow is { IsBusy: false, FlowState: SessionLaunchFlowState.Stopped })
            callbacks.ReportSessionFlow(SessionLaunchFlowState.Stopped);

        if (args.PropertyName == nameof(SessionLaunchFlowViewModel.StatusText))
        {
            var statusLine = SessionFlyoutState.OwnedStatusLine(
                sessionFlow.FlowState == SessionLaunchFlowState.Ready,
                sessionFlow.State,
                sessionFlow.StatusText,
                strings);
            parts.OwnedStatusText.Text = statusLine ?? string.Empty;
            AutomationProperties.SetName(parts.OwnedStatusText, statusLine ?? string.Empty);
            if (statusLine is not null)
            {
                var peer = FrameworkElementAutomationPeer.FromElement(parts.OwnedStatusText)
                    ?? FrameworkElementAutomationPeer.CreatePeerForElement(parts.OwnedStatusText);
                peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }
        else if (args.PropertyName == nameof(SessionLaunchFlowViewModel.RecoveryText))
        {
            var recovery = sessionFlow.RecoveryText;
            parts.OwnedRecoveryText.Text = recovery ?? string.Empty;
            parts.OwnedRecoveryText.Visibility =
                string.IsNullOrEmpty(recovery) ? Visibility.Collapsed : Visibility.Visible;
            if (!string.IsNullOrEmpty(recovery))
            {
                var peer = FrameworkElementAutomationPeer.FromElement(parts.OwnedRecoveryText)
                    ?? FrameworkElementAutomationPeer.CreatePeerForElement(parts.OwnedRecoveryText);
                peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }
        if (args.PropertyName == nameof(SessionLaunchFlowViewModel.IsBusy) && !sessionFlow.IsBusy)
        {
            _ = RefreshRetainedSessionAsync(callbacks.LifetimeToken);
            callbacks.NotifyCloseIdle();
        }

        switch (SessionFlyoutPresenterPolicy.ReactionFor(args.PropertyName))
        {
            case SessionFlowPropertyReaction.ApplySessionStatus:
                callbacks.ApplySessionStatus();
                break;
            case SessionFlowPropertyReaction.UpdateControls:
                callbacks.UpdateControls();
                break;
        }
    }

    public Task RefreshRetainedSessionAsync(CancellationToken cancellationToken) =>
        retainedSessionProbeCoordinator.RefreshAsync(cancellationToken);

    private void ApplyRetainedProbeStatus()
    {
        callbacks.UpdateControls();
        ApplyAccent();
        KeepFocus();
    }

    private async Task<SessionCreationRequest?> ConfigureOwnedSessionAsync()
    {
        if (disposed || callbacks.IsClosing())
            return null;
        Dismiss();
        var sessions = callbacks.DiscoveredSessions() ?? [];
        var dialog = new SessionSetupDialog(
            strings, SessionResourceLimits.Current, sessions.Select(session => session.Name))
        {
            XamlRoot = parts.Root.XamlRoot,
            RequestedTheme = DialogTheme.Of(parts.Root.XamlRoot)
        };
        var result = await ContentDialogPresenter.ShowAsync(
            dialog, ContentDialogPresentationKind.SessionSetup, callbacks.LifetimeToken);
        RestoreFocus();
        return result == ContentDialogResult.Primary &&
            dialog.ViewModel.TryCreateRequest(out var request)
            ? request
            : null;
    }

    // Only reveals the title-bar session controls; it never discovers, connects, or creates anything.
    public void Open()
    {
        if (!callbacks.IsClosing())
            parts.Flyout.ShowAt(parts.Trigger);
    }

    public void Dismiss() => parts.Flyout.Hide();

    public async Task DismissAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!parts.Flyout.IsOpen)
            return;

        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<object> onClosed = (_, _) => closed.TrySetResult(true);
        var animationsEnabled = parts.Flyout.AreOpenCloseAnimationsEnabled;
        parts.Flyout.Closed += onClosed;
        parts.Flyout.AreOpenCloseAnimationsEnabled = false;
        try
        {
            parts.Flyout.Hide();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                await closed.Task.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
        }
        finally
        {
            parts.Flyout.Closed -= onClosed;
            parts.Flyout.AreOpenCloseAnimationsEnabled = animationsEnabled;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var tick = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() =>
            tick.TrySetCanceled(cancellationToken));
        if (parts.Flyout.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                tick.TrySetResult(true)))
            await tick.Task;
    }

    public async Task ConnectAsync(RuntimeSession requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        // A page-level connection action must still resolve to the exact session from the latest discovery and then use
        // the shell's explicit consent path. The guard keeps the resulting picker update from looking user-driven.
        if (!callbacks.CanUseRuntime() || callbacks.ConnectedSession() is not null)
            return;
        var target = sessionFlow.ResolveConnectionTarget(requested);
        if (target == SessionPickerConnectionTarget.Invalid)
        {
            callbacks.InvalidSelection();
            return;
        }

        Select(target == SessionPickerConnectionTarget.Owned ? null : requested);
        await callbacks.ConnectSelectedAsync();
    }

    public void DisconnectFromFlyout()
    {
        Dismiss();
        if (DisconnectQuestion() is { } question)
        {
            _ = DisconnectAfterQuestionAsync(question, restoreFocus: true);
            return;
        }
        Disconnect();
        RestoreFocus();
    }

    public void DisconnectFromPage()
    {
        Dismiss();
        if (DisconnectQuestion() is { } question)
        {
            _ = DisconnectAfterQuestionAsync(question, restoreFocus: false);
            return;
        }
        Disconnect();
    }

    // Disconnecting has no question, except while a shell is open or opening: an open shell stays open and keeps the session
    // running, and a shell that is still opening may not open.
    private Task<bool>? DisconnectQuestion() =>
        callbacks.ConnectedSession() is { } session ? callbacks.DisconnectQuestion?.Invoke(session) : null;

    private async Task DisconnectAfterQuestionAsync(Task<bool> question, bool restoreFocus)
    {
        var confirmed = false;
        try
        {
            confirmed = await question;
        }
        catch (OperationCanceledException) when (callbacks.IsClosing())
        {
            return;
        }
        if (confirmed)
            Disconnect();
        if (restoreFocus)
            RestoreFocus();
    }

    // Moves focus back to the title-bar button after a dialog closes. It never pulls focus out of a flyout that was
    // reopened while the operation was still finishing; doing that would light-dismiss the popup.
    public void RestoreFocus()
    {
        if (callbacks.IsClosing())
            return;
        if (parts.Flyout.IsOpen)
            KeepFocus();
        else
            parts.Trigger.Focus(FocusState.Programmatic);
    }

    // An open light-dismiss flyout closes itself when focus has nowhere to live inside it. While an operation is busy,
    // every action can be disabled or collapsed, so the scroll viewer becomes the focus anchor until one is usable.
    public void KeepFocus()
    {
        if (callbacks.IsClosing() || !parts.Flyout.IsOpen || parts.Picker.IsDropDownOpen)
            return;
        Control[] candidates =
        [
            parts.Picker, parts.ConnectButton, parts.SwitchSessionButton,
            parts.SwitchToPodWinSessionButton,
            parts.ObserveOwnedSessionButton, parts.DisconnectButton,
            parts.CreateOwnedSessionButton, parts.RemoveEmptySessionRootButton,
            parts.ReconnectOwnedSessionButton, parts.CheckAgainButton,
            parts.DiscoverButton,
            parts.TerminateOwnedSessionButton
        ];
        var target = candidates.FirstOrDefault(control => control.IsEnabled && IsShownInSessionFlyout(control));
        SetValueIfChanged(parts.Scroll.IsTabStop, target is null, value => parts.Scroll.IsTabStop = value);
        var focused = parts.Root.XamlRoot is null
            ? null
            : FocusManager.GetFocusedElement(parts.Root.XamlRoot) as Control;
        var focusIsUsable = focused is not null && focused.IsEnabled && IsShownInSessionFlyout(focused) &&
            (focused != parts.Scroll || target is null);
        if (!focusIsUsable)
            (target ?? parts.Scroll).Focus(FocusState.Programmatic);
    }

    // Applies the pure SessionFlyoutState: the badge, applicable (collapsed, never disabled) actions, and their
    // two-column placement. Enabled state remains owned by MainWindow.
    public void ApplyState(SessionStatusInput input)
    {
        latestInput = input;
        // The PodWin session is a picker entry only while it is the connection.
        if (input.ConnectedSessionName is null &&
            parts.Picker.SelectedItem is SessionPickerItem { IsPodWinSession: true })
            Select(null);
        var state = SessionFlyoutState.Calculate(input, strings);
        parts.BadgeText.Text = state.Badge.Text;
        AutomationProperties.SetName(parts.BadgeText, state.BadgeAutomationName);
        parts.BadgeNeutralGlyph.Glyph = state.Badge.Glyph;
        SetVisibility(parts.BadgeNeutralGlyph, state.Badge.Tone == SessionStatusTone.Neutral);
        SetVisibility(parts.BadgeSuccessGlyph, state.Badge.Tone == SessionStatusTone.Success);
        SetVisibility(parts.BadgeCautionGlyph, state.Badge.Tone == SessionStatusTone.Caution);
        SetVisibility(parts.BadgeCriticalGlyph, state.Badge.Tone == SessionStatusTone.Critical);
        parts.CapabilityText.Text = state.CapabilityText ?? string.Empty;
        AutomationProperties.SetName(parts.CapabilityText, state.CapabilityText ?? string.Empty);
        SetVisibility(parts.CapabilityPill, state.Capability != SessionCapability.None);
        parts.GuidanceText.Text = state.Guidance ?? string.Empty;
        AutomationProperties.SetName(parts.GuidanceText, state.Guidance ?? string.Empty);
        SetVisibility(parts.GuidancePanel, state.Guidance is not null);
        // Same label and accessible name as every other entry point; it comes from the plan, not from the text.
        SetVisibility(parts.SwitchToPodWinSessionButton, state.SwitchPlan != SessionSwitchPlan.None);
        parts.RetainedStatusText.Text = state.StatusText ?? string.Empty;
        AutomationProperties.SetName(parts.RetainedStatusText, state.StatusText ?? string.Empty);
        SetVisibility(parts.RetainedStatusText, state.StatusText is not null);

        var buttons = new (SessionFlyoutAction Action, Button Button)[]
        {
            (SessionFlyoutAction.Connect, parts.ConnectButton),
            (SessionFlyoutAction.Switch, parts.SwitchSessionButton),
            (SessionFlyoutAction.CheckState, parts.ObserveOwnedSessionButton),
            (SessionFlyoutAction.Disconnect, parts.DisconnectButton),
            (SessionFlyoutAction.Create, parts.CreateOwnedSessionButton),
            (SessionFlyoutAction.RemoveEmptyRoot, parts.RemoveEmptySessionRootButton),
            (SessionFlyoutAction.Reconnect, parts.ReconnectOwnedSessionButton),
            (SessionFlyoutAction.CheckAgain, parts.CheckAgainButton),
            (SessionFlyoutAction.Discover, parts.DiscoverButton)
        };
        foreach (var (action, button) in buttons)
            SetVisibility(button, state.Actions.IsVisible(action));

        var visible = state.Actions.Primary.Count;
        for (var index = 0; index < visible; index++)
        {
            var button = buttons.First(pair => pair.Action == state.Actions.Primary[index]).Button;
            var span = index == visible - 1 && visible % 2 == 1 ? 2 : 1;
            SetValueIfChanged(Grid.GetRow(button), index / 2, value => Grid.SetRow(button, value));
            SetValueIfChanged(Grid.GetColumn(button), index % 2, value => Grid.SetColumn(button, value));
            SetValueIfChanged(Grid.GetColumnSpan(button), span, value => Grid.SetColumnSpan(button, value));
        }
        SetValueIfChanged(parts.PrimaryActions.RowSpacing, visible > 2 ? primaryRowSpacing : 0,
            value => parts.PrimaryActions.RowSpacing = value);
        SetVisibility(parts.SecondaryActions, state.Actions.Secondary.Count > 0);
        // Collapsing or disabling the focused action must not leave the open flyout without focus inside it.
        KeepFocus();
    }

    // Exactly one enabled button is accent; disabled buttons and the destructive action never are.
    public void ApplyAccent()
    {
        var idle = sessionFlow.FlowState == SessionLaunchFlowState.Ready;
        var ownedStatusLine = SessionFlyoutState.OwnedStatusLine(
            idle, sessionFlow.State, sessionFlow.StatusText, strings);
        parts.OwnedStatusText.Text = ownedStatusLine ?? string.Empty;
        AutomationProperties.SetName(parts.OwnedStatusText, ownedStatusLine ?? string.Empty);
        SetVisibility(parts.OwnedStatusText, ownedStatusLine is not null);
        SetVisibility(
            parts.OwnedStatusPanel,
            ownedStatusLine is not null ||
            parts.OwnedRecoveryText.Visibility != Visibility.Collapsed ||
            parts.RetainedStatusText.Visibility != Visibility.Collapsed);

        var notConnected = callbacks.ConnectedSession() is null;
        var primary = sessionStatus.Summary.PrimaryAction;
        var connectAccent = notConnected && parts.ConnectButton.IsEnabled &&
            primary == SessionStatusPrimaryAction.Connect;
        var switchAccent = parts.SwitchSessionButton.IsEnabled &&
            primary == SessionStatusPrimaryAction.Switch;
        var createAccent = notConnected && parts.CreateOwnedSessionButton.IsEnabled &&
            primary == SessionStatusPrimaryAction.Create;
        var removeAccent = notConnected && parts.RemoveEmptySessionRootButton.IsEnabled &&
            primary == SessionStatusPrimaryAction.RemoveEmptyRoot;
        var reconnectAccent = notConnected && parts.ReconnectOwnedSessionButton.IsEnabled &&
            primary == SessionStatusPrimaryAction.Reconnect;
        SetAccent(parts.ConnectButton, connectAccent);
        SetAccent(parts.SwitchSessionButton, switchAccent);
        SetAccent(parts.CreateOwnedSessionButton, createAccent);
        SetAccent(parts.RemoveEmptySessionRootButton, removeAccent);
        SetAccent(parts.DiscoverButton, false);
        SetAccent(parts.ReconnectOwnedSessionButton, reconnectAccent);
        SetAccent(parts.CheckAgainButton, false);
        SetAccent(parts.ObserveOwnedSessionButton, false);
    }

    private bool IsShownInSessionFlyout(UIElement element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
                return false;
            if (current == parts.Scroll)
                return true;
        }
        return false;
    }

    private void SetAccent(Button button, bool accent)
    {
        var style = accent ? (Style)parts.Root.Resources["FlyoutAccentButtonStyle"] : null;
        if (!ReferenceEquals(button.Style, style))
            button.Style = style;
    }

    private void Disconnect()
    {
        if (callbacks.CanUseRuntime() && callbacks.ConnectedSession() is not null)
        {
            callbacks.Disconnect();
            Select(null);
        }
    }

    public void SelectConnectedSession(RuntimeSession? selected) => Select(selected);

    /// <summary>The session that the person picked, or null when nothing is picked.</summary>
    public RuntimeSession? SelectedSession => (parts.Picker.SelectedItem as SessionPickerItem)?.Session;

    private void SynchronizePicker()
    {
        var selected = SelectedSession;
        var connected = callbacks.ConnectedSession();
        // The PodWin session stays in the picker only while it is the connection.
        Select(selected is not null && selected == sessionFlow.Target && connected == selected
            ? selected
            : sessionFlow.ExternalSessions.FirstOrDefault(session => session == selected));
    }

    private void Select(RuntimeSession? selectedItem)
    {
        isSelectingSession = true;
        try
        {
            var items = SessionPickerItem.Build(
                sessionFlow.ExternalSessions,
                selectedItem is not null && selectedItem == sessionFlow.Target ? selectedItem : null,
                strings);
            parts.Picker.ItemsSource = items;
            parts.Picker.PlaceholderText = sessionFlow.SessionPickerPlaceholderText;
            parts.Picker.SelectedItem = selectedItem is null
                ? null
                : items.FirstOrDefault(item => item.Session == selectedItem);
        }
        finally
        {
            isSelectingSession = false;
        }
    }

    private static void SetValueIfChanged<T>(T current, T value, Action<T> apply)
    {
        if (!EqualityComparer<T>.Default.Equals(current, value))
            apply(value);
    }

    private static void SetVisibility(UIElement element, bool visible) =>
        SetValueIfChanged(element.Visibility, visible ? Visibility.Visible : Visibility.Collapsed,
            value => element.Visibility = value);
}
