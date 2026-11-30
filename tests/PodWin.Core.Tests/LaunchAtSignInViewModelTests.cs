using PodWin.App.StoreStartup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class LaunchAtSignInViewModelTests
{
    private const int accessDenied = unchecked((int)0x80070005);
    private const string innerDetail = "inner-detail-that-must-not-reach-the-screen";
    private static readonly TimeSpan hangGuard = TimeSpan.FromSeconds(30);

    [Fact]
    public void NothingIsOfferedOrRequestedBeforeWindowsIsRead()
    {
        var fixture = new Fixture();

        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        Assert.False(fixture.Model.HasNotice);
        Assert.Empty(fixture.Events);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Unknown, false, false, false, "LaunchAtSignInStatusUnknown")]
    [InlineData(LaunchAtSignInState.Disabled, true, false, false, "LaunchAtSignInStatusDisabled")]
    [InlineData(LaunchAtSignInState.DisabledByUser, false, false, false, "LaunchAtSignInStatusDisabledByUser")]
    [InlineData(LaunchAtSignInState.DisabledByPolicy, false, false, false, "LaunchAtSignInStatusDisabledByPolicy")]
    [InlineData(LaunchAtSignInState.Enabled, false, true, true, "LaunchAtSignInStatusEnabled")]
    [InlineData(LaunchAtSignInState.EnabledByPolicy, false, true, true, "LaunchAtSignInStatusEnabledByPolicy")]
    public async Task ReadingShowsWhatWindowsReportsAndOffersOnlyTheAllowedChange(
        LaunchAtSignInState reported, bool canEnable, bool canDisable, bool on, string statusKey)
    {
        var fixture = new Fixture(reported, new ResourceStrings(key => key));

        await fixture.ReadAsync();

        Assert.Equal(["get"], fixture.Events);
        Assert.Equal(reported, fixture.Model.State);
        Assert.Equal(statusKey, fixture.Model.Status);
        Assert.Equal(canEnable, fixture.Model.EnableCommand.CanExecute(null));
        Assert.Equal(canDisable, fixture.Model.DisableCommand.CanExecute(null));
        Assert.Equal(on, fixture.Model.IsOn);
        Assert.Equal(on ? canDisable : canEnable, fixture.Model.CanToggle);
        Assert.False(fixture.Model.HasNotice);
    }

    [Fact]
    public async Task EveryReportedStateHasItsOwnStatusText()
    {
        var texts = new List<string>();
        foreach (var state in Enum.GetValues<LaunchAtSignInState>())
        {
            var fixture = new Fixture(state);
            await fixture.ReadAsync();
            texts.Add(fixture.Model.Status);
        }

        Assert.Equal(Enum.GetValues<LaunchAtSignInState>().Length, texts.Distinct().Count());
        Assert.All(texts, text => Assert.False(string.IsNullOrWhiteSpace(text)));
    }

    [Fact]
    public async Task TextComesFromTheLocalizedResourcesByKey()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled, new ResourceStrings(key => key));

        Assert.Equal("LaunchAtSignInHeading", fixture.Model.Heading);
        Assert.Equal("LaunchAtSignInDescription", fixture.Model.Description);
        Assert.Equal("LaunchAtSignInStatusTitle", fixture.Model.StatusTitle);

        fixture.Service.EnableOutcome = LaunchAtSignInState.DisabledByUser;
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal("LaunchAtSignInNotApplied", fixture.Model.Notice);

        fixture.Service.ReadFault = _ => Failure();
        await fixture.ReadAsync();
        Assert.Equal("LaunchAtSignInFailed", fixture.Model.Notice);
    }

    [Fact]
    public async Task StateChangedInWindowsIsPickedUpOnTheNextRead()
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        await fixture.ReadAsync();
        Assert.True(fixture.Model.DisableCommand.CanExecute(null));
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        fixture.Service.Windows = LaunchAtSignInState.DisabledByUser;
        await fixture.ReadAsync();

        Assert.Equal(["get", "get"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.DisabledByUser, fixture.Model.State);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        Assert.False(fixture.Model.IsOn);
        Assert.Contains(nameof(LaunchAtSignInViewModel.IsOn), changed);
    }

    [Fact]
    public async Task EnablingAsksForConsentFirstThenRequestsWindowsOnce()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(["get", "consent", "enable"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Enabled, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.True(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Fact]
    public async Task DecliningConsentNeverReachesWindows()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Consent.Answer = false;
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(["get", "consent"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Fact]
    public async Task SwitchShowsTheRequestWhileItRunsAndReturnsOffWhenConsentIsDeclined()
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Consent.Gate = answer;
        await fixture.ReadAsync();
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var bound = BindCanToggle(fixture.Model);

        var request = fixture.Model.SetOnAsync(true);
        await AwaitWithinAsync(
            fixture.Consent.Asked.Task, hangGuard,
            $"The consent request did not start within {hangGuard.TotalSeconds:0} seconds.");
        Assert.True(fixture.Model.IsOn);
        Assert.False(bound[^1]);
        changed.Clear();
        answer.SetResult(false);
        await AwaitWithinAsync(
            request, hangGuard,
            SwitchRequestTimeoutMessage);

        // The switch returns and is left enabled so the user can try again.
        Assert.Equal(["get", "consent"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.IsOn);
        Assert.Contains(nameof(LaunchAtSignInViewModel.IsOn), changed);
        Assert.True(bound[^1]);
    }

    [Fact]
    public async Task SwitchStaysUsableWhenWindowsRefusesToTurnItOff()
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        fixture.Service.DisableOutcome = LaunchAtSignInState.Enabled;
        await fixture.ReadAsync();
        var bound = BindCanToggle(fixture.Model);

        await fixture.Model.SetOnAsync(false);

        Assert.Equal(["get", "disable"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Enabled, fixture.Model.State);
        Assert.True(fixture.Model.IsOn);
        Assert.True(bound[^1]);
    }

    // Records CanToggle the way a one-way binding sees it: only when it is notified.
    private static List<bool> BindCanToggle(LaunchAtSignInViewModel model)
    {
        var bound = new List<bool>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LaunchAtSignInViewModel.CanToggle))
                bound.Add(model.CanToggle);
        };
        return bound;
    }

    [Fact]
    public async Task SwitchTurnsOnWithConsentAndOffWithout()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        await fixture.ReadAsync();

        await fixture.Model.SetOnAsync(true);
        Assert.Equal(LaunchAtSignInState.Enabled, fixture.Model.State);
        Assert.True(fixture.Model.IsOn);
        await fixture.Model.SetOnAsync(false);

        Assert.Equal(["get", "consent", "enable", "disable"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.IsOn);
    }

    [Fact]
    public async Task SwitchCanRequestOffWhenWindowsReportsEnabledByPolicyWithoutConsent()
    {
        var fixture = new Fixture(LaunchAtSignInState.EnabledByPolicy);
        await fixture.ReadAsync();

        await fixture.Model.SetOnAsync(false);

        Assert.Equal(["get", "disable"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.IsOn);
        Assert.False(fixture.Model.HasNotice);
    }

    [Fact]
    public async Task DisableRefusedByPolicyShowsTheNoticeAndKeepsReportingOnByPolicy()
    {
        const string status =
            "On by policy. An administrator policy can start PodWin when you sign in. " +
            "You can ask Windows to turn it off; if the policy requires it, Windows keeps it on " +
            "and PodWin shows what Windows reports.";
        var fixture = new Fixture(LaunchAtSignInState.EnabledByPolicy);
        fixture.Service.DisableOutcome = LaunchAtSignInState.EnabledByPolicy;
        await fixture.ReadAsync();

        await fixture.Model.SetOnAsync(false);

        Assert.Equal(["get", "disable"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.EnabledByPolicy, fixture.Model.State);
        Assert.Equal(status, fixture.Model.Status);
        Assert.True(fixture.Model.IsOn);
        Assert.True(fixture.Model.DisableCommand.CanExecute(null));
        Assert.Equal(
            LocalizationTests.English.GetString("LaunchAtSignInNotApplied"),
            fixture.Model.Notice);
        Assert.True(fixture.Model.HasNotice);
    }

    // A switch moved where Windows does not allow is told to return, without asking or calling Windows.
    [Theory]
    [InlineData(LaunchAtSignInState.DisabledByUser, true, false)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy, true, false)]
    [InlineData(LaunchAtSignInState.Unknown, true, false)]
    public async Task SwitchCannotMoveWhatWindowsLocksAndIsToldToReturn(LaunchAtSignInState reported, bool request, bool on)
    {
        var fixture = new Fixture(reported);
        await fixture.ReadAsync();
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await fixture.Model.SetOnAsync(request);

        Assert.Equal(["get"], fixture.Events);
        Assert.Equal(reported, fixture.Model.State);
        Assert.Equal(on, fixture.Model.IsOn);
        Assert.Equal([nameof(LaunchAtSignInViewModel.IsOn)], changed);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Disabled)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    [InlineData(LaunchAtSignInState.Unknown)]
    public async Task WindowsMayRefuseTheRequestAndTheScreenSaysSo(LaunchAtSignInState outcome)
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.EnableOutcome = outcome;
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(outcome, fixture.Model.State);
        Assert.Equal(LocalizationTests.English.GetString("LaunchAtSignInNotApplied"), fixture.Model.Notice);
        Assert.True(fixture.Model.HasNotice);
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.EnabledByPolicy)]
    public async Task WindowsAcceptingTheRequestShowsNoWarning(LaunchAtSignInState outcome)
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.EnableOutcome = outcome;
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(outcome, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.True(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Disabled)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    public async Task TurningItOffNeedsNoConsentAndShowsWhatWindowsReports(LaunchAtSignInState outcome)
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        fixture.Service.DisableOutcome = outcome;
        await fixture.ReadAsync();

        await fixture.DisableAsync();

        Assert.Equal(["get", "disable"], fixture.Events);
        Assert.Equal(outcome, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.EnabledByPolicy)]
    [InlineData(LaunchAtSignInState.Unknown)]
    public async Task WindowsMayRefuseToTurnItOffAndTheScreenSaysSo(LaunchAtSignInState outcome)
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        fixture.Service.DisableOutcome = outcome;
        await fixture.ReadAsync();

        await fixture.DisableAsync();

        Assert.Equal(outcome, fixture.Model.State);
        Assert.Equal(LocalizationTests.English.GetString("LaunchAtSignInNotApplied"), fixture.Model.Notice);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Disabled)]
    [InlineData(LaunchAtSignInState.Enabled)]
    public async Task FailedEnableShowsTheErrorCodeAndWhatWindowsReportsNow(LaunchAtSignInState windowsAfterFailure)
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.EnableFault = Failure();
        fixture.Service.WindowsAfterFault = windowsAfterFailure;
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(["get", "consent", "enable", "get"], fixture.Events);
        Assert.Equal(windowsAfterFailure, fixture.Model.State);
        Assert.Equal(FailureText("80070005"), fixture.Model.Notice);
        Assert.DoesNotContain(innerDetail, fixture.Model.Notice);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.Disabled)]
    public async Task FailedDisableShowsTheErrorCodeAndWhatWindowsReportsNow(LaunchAtSignInState windowsAfterFailure)
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        fixture.Service.DisableFault = Failure();
        fixture.Service.WindowsAfterFault = windowsAfterFailure;
        await fixture.ReadAsync();

        await fixture.DisableAsync();

        Assert.Equal(["get", "disable", "get"], fixture.Events);
        Assert.Equal(windowsAfterFailure, fixture.Model.State);
        Assert.Equal(FailureText("80070005"), fixture.Model.Notice);
        Assert.DoesNotContain(innerDetail, fixture.Model.Notice);
    }

    [Fact]
    public async Task FailedReadAfterFailedChangeShowsUnknownAndKeepsTheFailureNotice()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.EnableFault = Failure();
        fixture.Service.ReadFault = call => call == 2 ? Failure() : null;
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.Equal(FailureText("80070005"), fixture.Model.Notice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(accessDenied, "80070005")]
    [InlineData(unchecked((int)0x80004005), "80004005")]
    [InlineData(10, "0000000A")]
    public async Task FailedReadShowsUnknownWithTheErrorCodeAndRecoversOnTheNextRead(int hresult, string code)
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.ReadFault = call => call == 1 ? Failure(hresult) : null;

        await fixture.ReadAsync();

        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.Equal(FailureText(code), fixture.Model.Notice);
        Assert.DoesNotContain(innerDetail, fixture.Model.Notice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));

        await fixture.ReadAsync();

        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.Null(fixture.Model.Notice);
        Assert.False(fixture.Model.HasNotice);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Fact]
    public async Task LeavingSettingsWhileAskingCancelsWithoutChangingWindows()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Consent.Gate = answer;
        await fixture.ReadAsync();

        var enabling = fixture.EnableAsync();
        await fixture.Consent.Asked.Task.WaitAsync(hangGuard);
        fixture.Model.Cancel();
        await enabling.WaitAsync(hangGuard);

        Assert.Equal(["get", "consent"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
    }

    [Fact]
    public async Task LeavingSettingsAfterConsentStillDoesNotRequestTheChange()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Consent.OnAsk = fixture.Model.Cancel;
        await fixture.ReadAsync();

        await fixture.EnableAsync();

        Assert.Equal(["get", "consent"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
    }

    [Fact]
    public async Task LeavingSettingsWhenNothingIsRunningIsHarmless()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);

        Assert.Null(Record.Exception(fixture.Model.Cancel));
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Null(Record.Exception(fixture.Model.Cancel));

        Assert.Equal(LaunchAtSignInState.Enabled, fixture.Model.State);
    }

    [Fact]
    public async Task CancelledReadLeavesStateUnknownWithoutAnError()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();

        var reading = fixture.Model.RefreshAsync(cancellation.Token);
        cancellation.Cancel();
        await reading.WaitAsync(hangGuard);

        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Fact]
    public async Task OnlyOneStartupOperationRunsAtATime()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Consent.Gate = answer;
        await fixture.ReadAsync();

        var enabling = fixture.EnableAsync();
        await fixture.Consent.Asked.Task.WaitAsync(hangGuard);

        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        await fixture.ReadAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(fixture.DisableAsync);
        Assert.Equal(["get", "consent"], fixture.Events);

        answer.SetResult(true);
        await enabling.WaitAsync(hangGuard);

        Assert.Equal(["get", "consent", "enable"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Enabled, fixture.Model.State);
    }

    [Fact]
    public async Task ReadInFlightHoldsBothCommandsAndIgnoresRepeatedReads()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Service.ReadGate = gate;

        var first = fixture.ReadAsync();
        await AwaitWithinAsync(
            fixture.Service.ReadWaiting.Task, hangGuard,
            $"The first read did not start within {hangGuard.TotalSeconds:0} seconds.");
        await AwaitWithinAsync(
            fixture.ReadAsync(), hangGuard,
            RepeatedReadTimeoutMessage);

        Assert.False(first.IsCompleted);
        Assert.Equal(["get"], fixture.Events);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));

        gate.SetResult();
        await AwaitWithinAsync(
            first, hangGuard,
            $"The first read did not finish within {hangGuard.TotalSeconds:0} seconds after its answer became available.");

        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
    }

    // Unloaded calls Cancel and the next Loaded calls RefreshAsync; Windows is read only after the earlier change ends.
    [Fact]
    public async Task ReturningToSettingsWhileTheEarlierChangeUnwindsStillReadsWindows()
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        await fixture.ReadAsync();
        var change = new TaskCompletionSource<LaunchAtSignInState>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Service.DisableGate = change;

        var disabling = fixture.DisableAsync();
        fixture.Model.Cancel();
        fixture.Service.Windows = LaunchAtSignInState.DisabledByUser;
        var reading = fixture.ReadAsync();

        Assert.Equal(["get", "disable"], fixture.Events);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));

        change.SetCanceled();
        await disabling.WaitAsync(hangGuard);
        await reading.WaitAsync(hangGuard);

        Assert.Equal(["get", "disable", "get"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.DisabledByUser, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);

        fixture.Service.Windows = LaunchAtSignInState.Disabled;
        await fixture.ReadAsync().WaitAsync(hangGuard);

        Assert.Equal(["get", "disable", "get", "get"], fixture.Events);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Fact]
    public async Task LeavingSettingsCancelsTheReadStartedWhenItWasShown()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reading = fixture.ReadAsync();
        fixture.Model.Cancel();
        await reading.WaitAsync(hangGuard);

        Assert.Equal(["get"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));

        fixture.Service.ReadGate = null;
        await fixture.ReadAsync().WaitAsync(hangGuard);

        Assert.Equal(["get", "get"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Fact]
    public async Task WorkFromAnEarlierVisitDoesNotReplaceWhatTheNextVisitShows()
    {
        var fixture = new Fixture(LaunchAtSignInState.Enabled);
        await fixture.ReadAsync();
        var change = new TaskCompletionSource<LaunchAtSignInState>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Service.DisableGate = change;
        var disabling = fixture.DisableAsync();
        fixture.Model.Cancel();

        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Service.ReadGate = read;
        fixture.Service.Windows = LaunchAtSignInState.Disabled;
        var reading = fixture.ReadAsync();
        change.SetResult(LaunchAtSignInState.Enabled);
        await disabling.WaitAsync(hangGuard);
        await fixture.Service.ReadWaiting.Task.WaitAsync(hangGuard);

        Assert.Equal(["get", "disable", "get"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Unknown, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        Assert.True(fixture.ReadAsync().IsCompleted);

        read.SetResult();
        await reading.WaitAsync(hangGuard);

        Assert.Equal(["get", "disable", "get"], fixture.Events);
        Assert.Equal(LaunchAtSignInState.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Fact]
    public async Task AReadAnsweredAfterLeavingSettingsIsNeverShown()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        var shown = new List<LaunchAtSignInState>();
        fixture.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LaunchAtSignInViewModel.State))
                shown.Add(fixture.Model.State);
        };
        await fixture.ReadAsync();

        var answer = new TaskCompletionSource<LaunchAtSignInState>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Service.ReadAnswered = answer;
        var leftBehind = fixture.ReadAsync();
        await fixture.Service.ReadWaiting.Task.WaitAsync(hangGuard);
        fixture.Model.Cancel();

        fixture.Service.Windows = LaunchAtSignInState.DisabledByUser;
        var reading = fixture.ReadAsync();
        answer.SetResult(LaunchAtSignInState.Enabled);
        await leftBehind.WaitAsync(hangGuard);
        await reading.WaitAsync(hangGuard);

        Assert.Equal(["get", "get", "get"], fixture.Events);
        Assert.Equal(
            [LaunchAtSignInState.Disabled, LaunchAtSignInState.Unknown, LaunchAtSignInState.DisabledByUser],
            shown);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Unknown)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.EnabledByPolicy)]
    public async Task EnableIsRefusedUnlessWindowsReportsItOff(LaunchAtSignInState reported)
    {
        var fixture = new Fixture(reported);
        await fixture.ReadAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(fixture.EnableAsync);

        Assert.Equal(["get"], fixture.Events);
        Assert.Equal(reported, fixture.Model.State);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Unknown)]
    [InlineData(LaunchAtSignInState.Disabled)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    public async Task DisableIsRefusedUnlessWindowsReportsItOn(LaunchAtSignInState reported)
    {
        var fixture = new Fixture(reported);
        await fixture.ReadAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(fixture.DisableAsync);

        Assert.Equal(["get"], fixture.Events);
        Assert.Equal(reported, fixture.Model.State);
    }

    [Fact]
    public async Task UnexpectedFailuresAreNotHiddenAndDoNotLeaveTheButtonsStuck()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        fixture.Service.EnableFault = new FormatException("not a Windows startup failure");
        await fixture.ReadAsync();

        await Assert.ThrowsAsync<FormatException>(fixture.EnableAsync);

        Assert.False(fixture.Model.HasNotice);
        Assert.True(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChangesRaiseTheNotificationsTheSectionBindsTo()
    {
        var fixture = new Fixture(LaunchAtSignInState.Disabled);
        var changed = new List<string?>();
        var enableChanges = 0;
        var disableChanges = 0;
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        fixture.Model.EnableCommand.CanExecuteChanged += (_, _) => enableChanges++;
        fixture.Model.DisableCommand.CanExecuteChanged += (_, _) => disableChanges++;

        await fixture.ReadAsync();

        Assert.Contains(nameof(LaunchAtSignInViewModel.State), changed);
        Assert.Contains(nameof(LaunchAtSignInViewModel.Status), changed);
        Assert.True(enableChanges > 0);
        Assert.True(disableChanges > 0);
        Assert.DoesNotContain(nameof(LaunchAtSignInViewModel.Notice), changed);

        fixture.Service.EnableFault = Failure();
        await fixture.EnableAsync();

        Assert.Contains(nameof(LaunchAtSignInViewModel.Notice), changed);
        Assert.Contains(nameof(LaunchAtSignInViewModel.HasNotice), changed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InProcessHangGuardsKeepTheirSpecificMessages(bool switchRequest)
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        var message = switchRequest ? SwitchRequestTimeoutMessage : RepeatedReadTimeoutMessage;

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => AwaitWithinAsync(never, TimeSpan.FromMilliseconds(50), message));

        Assert.Equal(message, error.Message);
    }

    private static string SwitchRequestTimeoutMessage =>
        $"The switch request did not finish within {hangGuard.TotalSeconds:0} seconds after consent was declined.";

    private static string RepeatedReadTimeoutMessage =>
        $"A repeated read did not return within {hangGuard.TotalSeconds:0} seconds while the first read was in flight.";

    private static LaunchAtSignInException Failure(int hresult = accessDenied) =>
        new(hresult, new InvalidOperationException(innerDetail));

    private static async Task AwaitWithinAsync(Task task, TimeSpan bound, string timeoutMessage)
    {
        try
        {
            await task.WaitAsync(bound);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private static string FailureText(string code) =>
        LocalizationTests.English.GetString("LaunchAtSignInFailed").Replace("{0}", code, StringComparison.Ordinal);

    private sealed class Fixture
    {
        public Fixture(LaunchAtSignInState windows = LaunchAtSignInState.Disabled, IUiStrings? strings = null)
        {
            Service = new FakeService(Events) { Windows = windows };
            Consent = new FakeConsent(Events);
            Model = new LaunchAtSignInViewModel(strings ?? LocalizationTests.English, Service, Consent);
        }

        public List<string> Events { get; } = [];
        public FakeService Service { get; }
        public FakeConsent Consent { get; }
        public LaunchAtSignInViewModel Model { get; }

        public Task ReadAsync() => Model.RefreshAsync(CancellationToken.None);

        public Task EnableAsync() => Model.EnableCommand.ExecuteAsync(null);

        public Task DisableAsync() => Model.DisableCommand.ExecuteAsync(null);
    }

    private sealed class FakeService(List<string> events) : ILaunchAtSignInService
    {
        private int reads;

        public LaunchAtSignInState Windows { get; set; }
        public LaunchAtSignInState? EnableOutcome { get; set; }
        public LaunchAtSignInState? DisableOutcome { get; set; }
        public LaunchAtSignInState? WindowsAfterFault { get; set; }
        public Func<int, Exception?>? ReadFault { get; set; }
        public Exception? EnableFault { get; set; }
        public Exception? DisableFault { get; set; }
        public TaskCompletionSource? ReadGate { get; set; }
        public TaskCompletionSource ReadWaiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Models a request Windows has already accepted: it finishes when the gate does, whatever the token says.
        public TaskCompletionSource<LaunchAtSignInState>? DisableGate { get; set; }

        // Models one read Windows has already answered: its answer arrives when the gate does, whatever the token says.
        public TaskCompletionSource<LaunchAtSignInState>? ReadAnswered { get; set; }

        public async Task<LaunchAtSignInState> GetStateAsync(CancellationToken cancellationToken)
        {
            events.Add("get");
            reads++;
            if (ReadAnswered is { } answered)
            {
                ReadAnswered = null;
                ReadWaiting.TrySetResult();
                return await answered.Task;
            }
            if (ReadGate is { } gate)
            {
                ReadWaiting.TrySetResult();
                await gate.Task.WaitAsync(cancellationToken);
            }
            if (ReadFault?.Invoke(reads) is { } fault)
                throw fault;
            return Windows;
        }

        public Task<LaunchAtSignInState> EnableAsync(CancellationToken cancellationToken)
        {
            events.Add("enable");
            if (EnableFault is { } fault)
                return Fail(fault);
            Windows = EnableOutcome ?? LaunchAtSignInState.Enabled;
            return Task.FromResult(Windows);
        }

        public Task<LaunchAtSignInState> DisableAsync(CancellationToken cancellationToken)
        {
            events.Add("disable");
            if (DisableGate is { } pending)
                return pending.Task;
            if (DisableFault is { } fault)
                return Fail(fault);
            Windows = DisableOutcome ?? LaunchAtSignInState.Disabled;
            return Task.FromResult(Windows);
        }

        private Task<LaunchAtSignInState> Fail(Exception fault)
        {
            Windows = WindowsAfterFault ?? Windows;
            return Task.FromException<LaunchAtSignInState>(fault);
        }
    }

    private sealed class FakeConsent(List<string> events) : ILaunchAtSignInConsent
    {
        public bool Answer { get; set; } = true;
        public Action? OnAsk { get; set; }
        public TaskCompletionSource<bool>? Gate { get; set; }
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<bool> ConfirmEnableAsync(CancellationToken cancellationToken)
        {
            events.Add("consent");
            Asked.TrySetResult();
            OnAsk?.Invoke();
            return Gate is { } gate ? await gate.Task.WaitAsync(cancellationToken) : Answer;
        }
    }
}
