using System.Text.RegularExpressions;
using PodWin.App.DirectStartup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DirectStartupViewModelTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void ConstructionCannotReadOrWriteWindows()
    {
        var fixture = new Fixture();
        Assert.Null(fixture.Model.State);
        Assert.Equal("DirectStartupUnknown", fixture.Model.Status);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        Assert.Equal(
            "Start PodWin automatically when you sign in to Windows.",
            LocalizationTests.English.GetString(fixture.Model.Description));
        Assert.Equal((0, 0, 0, 0), fixture.Calls);
    }

    [Theory]
    [InlineData(DirectStartupStatus.Enabled, false, true, true)]
    [InlineData(DirectStartupStatus.Disabled, true, false, false)]
    [InlineData(DirectStartupStatus.Stale, true, true, true)]
    [InlineData(DirectStartupStatus.DisabledInWindowsSettings, false, false, false)]
    [InlineData(DirectStartupStatus.Unavailable, false, false, false)]
    public async Task ReadReportsExactStateAndOnlySafeActions(DirectStartupStatus state, bool enable, bool disable, bool on)
    {
        var fixture = new Fixture
        {
            Registered = state == DirectStartupStatus.Disabled ? null :
                state == DirectStartupStatus.Stale ? "old-command" : Fixture.Command,
            Approval = state == DirectStartupStatus.DisabledInWindowsSettings ? WindowsStartupApprovalState.Disabled :
                state == DirectStartupStatus.Unavailable ? WindowsStartupApprovalState.Unknown : WindowsStartupApprovalState.Enabled
        };
        await fixture.ReadAsync();
        Assert.Equal(state, fixture.Model.State);
        Assert.Equal($"DirectStartupStatus{state}", fixture.Model.Status);
        Assert.Equal(
            LocalizationTests.English.GetString($"DirectStartupStatus{state}"),
            LocalizationTests.English.GetString(fixture.Model.Status));
        Assert.DoesNotContain(
            "portable, development, and folder",
            LocalizationTests.English.GetString(fixture.Model.Status));
        Assert.Equal(enable, fixture.Model.EnableCommand.CanExecute(null));
        Assert.Equal(disable, fixture.Model.DisableCommand.CanExecute(null));
        Assert.Equal(on, fixture.Model.IsOn);
        Assert.Equal(on ? disable : enable, fixture.Model.CanToggle);
        Assert.Equal((1, 0, 0, 0), fixture.Calls);
    }

    [Fact]
    public void EveryResolvedStartupStateAndFailureAvoidsRepeatedSentences()
    {
        var description = LocalizationTests.English.GetString("DirectStartupDescription");
        foreach (var state in Enum.GetValues<DirectStartupStatus>())
        foreach (var failure in Enum.GetValues<DirectStartupFailure>())
        {
            var status = LocalizationTests.English.GetString($"DirectStartupStatus{state}");
            var notices = new[]
            {
                failure == DirectStartupFailure.None
                    ? null
                    : LocalizationTests.English.GetString($"DirectStartupFailure{failure}"),
                LocalizationTests.English.GetString("LaunchAtSignInNotApplied"),
                LocalizationTests.English.GetString("DirectStartupConsentFailed")
            };

            foreach (var notice in notices.Distinct())
            {
                var sentences = Sentences(description).Concat(Sentences(status)).Concat(Sentences(notice)).ToArray();
                Assert.Equal(sentences.Distinct(StringComparer.OrdinalIgnoreCase).Count(), sentences.Length);
                if (notice is not null)
                    Assert.InRange(Sentences(notice).Length, 1, 2);
            }
        }
    }

    [Fact]
    public async Task NoticeSuppressesTheStatusLine()
    {
        var fixture = new Fixture { FailRead = true };

        await fixture.ReadAsync();

        Assert.True(fixture.Model.HasNotice);
        Assert.False(fixture.Model.HasStatus);
    }

    private static string[] Sentences(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : Regex.Split(text.Trim(), @"(?<=[.!?])\s+")
                .Where(sentence => sentence.Length > 0).ToArray();

    [Fact]
    public async Task SwitchShowsTheRequestWhileItRunsAndReturnsOffWhenConsentIsDeclined()
    {
        var fixture = new Fixture { ConsentGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await fixture.ReadAsync();
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var bound = BindCanToggle(fixture.Model);

        var pending = fixture.Model.SetOnAsync(true);
        await fixture.Asked.Task.WaitAsync(timeout);
        Assert.True(fixture.Model.IsOn);
        Assert.False(bound[^1]);
        changed.Clear();
        fixture.ConsentGate.SetResult(false);
        await pending.WaitAsync(timeout);

        // The switch already moved to on, so it must be told to return even though Windows did not change,
        // and must be left enabled so the user can try again.
        Assert.False(fixture.Model.IsOn);
        Assert.Contains(nameof(StartupViewModel.IsOn), changed);
        Assert.True(bound[^1]);
        Assert.Null(fixture.Registered);
        Assert.Equal((1, 0, 0, 1), fixture.Calls);
    }

    [Fact]
    public async Task SwitchStaysUsableAfterTheConsentDialogFails()
    {
        var fixture = new Fixture { OnConfirm = () => throw new InvalidOperationException("private dialog detail") };
        await fixture.ReadAsync();
        var bound = BindCanToggle(fixture.Model);
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await fixture.Model.SetOnAsync(true);

        Assert.Equal("DirectStartupConsentFailed", fixture.Model.Notice);
        Assert.Contains(nameof(StartupViewModel.HasStatus), changed);
        Assert.False(fixture.Model.HasStatus);
        Assert.False(fixture.Model.IsOn);
        Assert.True(bound[^1]);
        Assert.Equal((1, 0, 0, 1), fixture.Calls);
    }

    // Records CanToggle the way a one-way binding sees it: only when it is notified.
    private static List<bool> BindCanToggle(StartupViewModel model)
    {
        var bound = new List<bool>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StartupViewModel.CanToggle))
                bound.Add(model.CanToggle);
        };
        return bound;
    }

    [Fact]
    public async Task StaleSwitchTurnsOffWithoutConsentAndBackOnOnlyWithConsent()
    {
        var fixture = new Fixture { Registered = "old-command" };
        await fixture.ReadAsync();

        await fixture.Model.SetOnAsync(false);
        Assert.Null(fixture.Registered);
        Assert.False(fixture.Model.IsOn);
        Assert.Equal((0, 1, 0), (fixture.Writes, fixture.Deletes, fixture.Prompts));

        await fixture.Model.SetOnAsync(true);
        Assert.Equal(Fixture.Command, fixture.Registered);
        Assert.True(fixture.Model.IsOn);
        Assert.Equal((1, 1, 1), (fixture.Writes, fixture.Deletes, fixture.Prompts));
    }

    [Theory]
    [InlineData(WindowsStartupApprovalState.Disabled, DirectStartupStatus.DisabledInWindowsSettings)]
    [InlineData(WindowsStartupApprovalState.Unknown, DirectStartupStatus.Unavailable)]
    public async Task SwitchCannotTurnOnWhatWindowsBlocksAndIsToldToReturn(
        WindowsStartupApprovalState approval, DirectStartupStatus state)
    {
        var fixture = new Fixture { Registered = Fixture.Command, Approval = approval };
        await fixture.ReadAsync();
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await fixture.Model.SetOnAsync(true);

        Assert.Equal(state, fixture.Model.State);
        Assert.False(fixture.Model.IsOn);
        Assert.Equal([nameof(StartupViewModel.IsOn)], changed);
        Assert.Equal((1, 0, 0, 0), fixture.Calls);
    }

    [Fact]
    public async Task SwitchFollowsARegistrationRemovedOutsidePodWin()
    {
        var fixture = new Fixture { Registered = Fixture.Command };
        await fixture.ReadAsync();
        Assert.True(fixture.Model.IsOn);
        var changed = new List<string?>();
        fixture.Model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        fixture.Registered = null;
        await fixture.ReadAsync();

        Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.IsOn);
        Assert.Contains(nameof(StartupViewModel.IsOn), changed);
    }

    [Fact]
    public async Task EnableBindsConsentToExactCommandAndDisableNeedsNoSecondConsent()
    {
        var fixture = new Fixture();
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal(Fixture.Command, fixture.ConfirmedCommand);
        Assert.Equal(Fixture.Command, fixture.Registered);
        Assert.Equal(DirectStartupStatus.Enabled, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
        await fixture.Model.DisableCommand.ExecuteAsync(null);
        Assert.Null(fixture.Registered);
        Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
        Assert.Equal((3, 1, 1, 1), fixture.Calls);
    }

    [Fact]
    public async Task DeclinedConsentNeverWritesRegistration()
    {
        var fixture = new Fixture { Answer = false };
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal((1, 0, 0, 1), fixture.Calls);
        Assert.Null(fixture.Registered);
        Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
    }

    [Fact]
    public async Task DeclinedEnableRaisesConsentDeclinedOnceAfterTheRunSettles()
    {
        var fixture = new Fixture { Answer = false };
        await fixture.ReadAsync();
        var seen = new List<bool>();
        fixture.Model.ConsentDeclined += () => seen.Add(fixture.Model.CanToggle);
        await fixture.Model.SetOnAsync(true);
        Assert.Equal([true], seen);
        Assert.Null(fixture.Registered);
        Assert.Equal((1, 0, 0, 1), fixture.Calls);
    }

    [Fact]
    public async Task RefreshDoesNotRaiseConsentDeclined()
    {
        var fixture = new Fixture { Answer = false };
        var raised = 0;
        fixture.Model.ConsentDeclined += () => raised++;
        await fixture.ReadAsync();
        await fixture.ReadAsync();
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task AcceptedEnableDoesNotRaiseConsentDeclined()
    {
        var fixture = new Fixture { Answer = true };
        var raised = 0;
        fixture.Model.ConsentDeclined += () => raised++;
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal(0, raised);
        Assert.NotNull(fixture.Registered);
    }

    [Fact]
    public async Task FailedConsentDialogDoesNotRaiseConsentDeclined()
    {
        var fixture = new Fixture { OnConfirm = () => throw new InvalidOperationException("dialog") };
        var raised = 0;
        fixture.Model.ConsentDeclined += () => raised++;
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal(0, raised);
        Assert.Equal("DirectStartupConsentFailed", fixture.Model.Notice);
    }

    [Fact]
    public async Task CancellingThePendingConsentDoesNotRaiseConsentDeclined()
    {
        var fixture = new Fixture { ConsentGate = new TaskCompletionSource<bool>() };
        var raised = 0;
        fixture.Model.ConsentDeclined += () => raised++;
        await fixture.ReadAsync();
        var pending = fixture.Model.SetOnAsync(true);
        await fixture.Asked.Task;
        fixture.Model.Cancel();
        fixture.ConsentGate.SetResult(false);
        await pending;
        Assert.Equal(0, raised);
        Assert.Null(fixture.Registered);
    }

    [Fact]
    public async Task ChangedCommandRejectsOldConsentWithoutWriting()
    {
        var fixture = new Fixture();
        fixture.OnConfirm = () => fixture.CurrentCommand = "\"C:\\different\\PodWin.exe\"";
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal(0, fixture.Writes);
        Assert.Null(fixture.Model.State);
        Assert.Equal("DirectStartupFailureConsentMismatch", fixture.Model.Notice);
    }

    [Fact]
    public async Task FreshInstallationWithMissingWindowsApprovalCannotEnable()
    {
        var fixture = new Fixture { Approval = WindowsStartupApprovalState.Unknown };
        await fixture.ReadAsync();
        Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
        await fixture.EnableAsync();
        Assert.Equal((1, 0, 0, 1), fixture.Calls);
        Assert.Null(fixture.Registered);
        Assert.Equal(DirectStartupStatus.Unavailable, fixture.Model.State);
        Assert.Equal("DirectStartupFailureStartupApprovalUnavailable", fixture.Model.Notice);
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        Assert.Contains("even on a new installation",
            LocalizationTests.English.GetString("DirectStartupFailureStartupApprovalUnavailable"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaleRegistrationCanBeReplacedWithConsentOrRemoved(bool replace)
    {
        var fixture = new Fixture { Registered = "old-command" };
        await fixture.ReadAsync();
        await (replace ? fixture.EnableAsync() : fixture.Model.DisableCommand.ExecuteAsync(null));
        Assert.Equal(replace ? Fixture.Command : null, fixture.Registered);
        Assert.Equal(replace ? 1 : 0, fixture.Prompts);
        Assert.Equal(replace ? DirectStartupStatus.Enabled : DirectStartupStatus.Disabled, fixture.Model.State);
        Assert.False(fixture.Model.HasNotice);
    }

    [Theory]
    [InlineData(WindowsStartupApprovalState.Disabled, DirectStartupStatus.DisabledInWindowsSettings, "LaunchAtSignInNotApplied", true)]
    [InlineData(WindowsStartupApprovalState.Unknown, DirectStartupStatus.Unavailable, "DirectStartupFailureStartupApprovalUnavailable", false)]
    public async Task WindowsRefusalAfterConsentNeverWritesOrClaimsEnabled(
        WindowsStartupApprovalState approval, DirectStartupStatus state, string notice, bool hasStatus)
    {
        var fixture = new Fixture();
        fixture.OnConfirm = () => fixture.Approval = approval;
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal(0, fixture.Writes);
        Assert.Null(fixture.Registered);
        Assert.Equal(state, fixture.Model.State);
        Assert.Equal(notice, fixture.Model.Notice);
        Assert.Equal(hasStatus, fixture.Model.HasStatus);
        Assert.Equal(
            LocalizationTests.English.GetString($"DirectStartupStatus{state}"),
            LocalizationTests.English.GetString(fixture.Model.Status));
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedChangeNeverClaimsSuccessOrLeaksExceptionDetails(bool enabling)
    {
        var fixture = new Fixture { Registered = enabling ? null : Fixture.Command, FailChange = true };
        await fixture.ReadAsync();
        await (enabling ? fixture.EnableAsync() : fixture.Model.DisableCommand.ExecuteAsync(null));
        Assert.Equal(DirectStartupStatus.Unavailable, fixture.Model.State);
        Assert.Equal("DirectStartupFailureRegistryAccess", fixture.Model.Notice);
        Assert.Equal(enabling ? null : Fixture.Command, fixture.Registered);
    }

    [Fact]
    public async Task ReadFailureRecoversOnNextVisitAndUnavailableCommandNeverReachesStore()
    {
        var fixture = new Fixture { FailRead = true };
        await fixture.ReadAsync();
        Assert.Equal("DirectStartupFailureRegistryAccess", fixture.Model.Notice);
        fixture.FailRead = false;
        await fixture.ReadAsync();
        Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
        Assert.Null(fixture.Model.Notice);
        fixture.CommandUnavailable = true;
        await fixture.ReadAsync();
        Assert.Equal(2, fixture.Reads);
        Assert.Equal("DirectStartupFailureCommandUnavailable", fixture.Model.Notice);
        Assert.Equal(DirectStartupStatus.Unavailable, fixture.Model.State);
    }

    [Fact]
    public async Task WriteAcceptedButReadbackFailedLeavesOutcomeUnconfirmed()
    {
        var fixture = new Fixture();
        fixture.BeforeWrite = () => fixture.FailRead = true;
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal(Fixture.Command, fixture.Registered);
        Assert.Equal(DirectStartupStatus.Unavailable, fixture.Model.State);
        Assert.Equal("DirectStartupFailureRegistryAccess", fixture.Model.Notice);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
    }

    [Fact]
    public async Task FailedConsentDialogIsVisibleAndDoesNotWrite()
    {
        var fixture = new Fixture();
        fixture.OnConfirm = () => throw new InvalidOperationException("private dialog detail");
        await fixture.ReadAsync();
        await fixture.EnableAsync();
        Assert.Equal("DirectStartupConsentFailed", fixture.Model.Notice);
        Assert.Equal((1, 0, 0, 1), fixture.Calls);
    }

    [Fact]
    public async Task LeavingDuringConsentPreventsWriteAndNewVisitWaitsForOldOperation()
    {
        var fixture = new Fixture { ConsentGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await fixture.ReadAsync();
        var enabling = fixture.EnableAsync();
        await fixture.Asked.Task.WaitAsync(timeout);
        Assert.Equal("DirectStartupLoading", fixture.Model.Status);
        Assert.False(fixture.Model.EnableCommand.CanExecute(null));
        Assert.False(fixture.Model.DisableCommand.CanExecute(null));
        fixture.Model.Cancel();
        var refresh = fixture.ReadAsync();
        Assert.Equal(1, fixture.Reads);
        fixture.ConsentGate.SetResult(true); // Deliberately ignores cancellation: the model must still reject it.
        await Task.WhenAll(enabling, refresh).WaitAsync(timeout);
        Assert.Equal((2, 0, 0, 1), fixture.Calls);
        Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
    }

    [Fact]
    public async Task CancelledReadCannotOverwriteTheNextVisit()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture { Registered = Fixture.Command };
        fixture.BeforeRead = () =>
        {
            if (fixture.Reads != 1) return;
            entered.SetResult();
            Assert.True(release.Wait(timeout));
        };
        var oldRead = fixture.ReadAsync();
        try
        {
            await entered.Task.WaitAsync(timeout);
            fixture.Model.Cancel();
            fixture.Registered = null;
            var newRead = fixture.ReadAsync();
            Assert.False(newRead.IsCompleted);
            release.Set();
            await Task.WhenAll(oldRead, newRead).WaitAsync(timeout);
            Assert.Equal(DirectStartupStatus.Disabled, fixture.Model.State);
            Assert.Null(fixture.Model.Notice);
            Assert.True(fixture.Model.EnableCommand.CanExecute(null));
            Assert.Equal((2, 0, 0, 0), fixture.Calls);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task CancelledQueuedFacadeWriteNeverEntersStoreButAcceptedWriteSettlesBeforeRefresh()
    {
        using var release = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture();
        fixture.BeforeWrite = () => { entered.SetResult(); Assert.True(release.Wait(timeout)); };
        await fixture.ReadAsync();
        var enabling = fixture.EnableAsync();
        try
        {
            await entered.Task.WaitAsync(timeout);
            var disable = fixture.Facade.DisableAsync(cancel.Token);
            cancel.Cancel();
            fixture.Model.Cancel();
            var refresh = fixture.ReadAsync();
            Assert.False(refresh.IsCompleted);
            Assert.Equal(0, fixture.Deletes);
            release.Set();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => disable);
            await Task.WhenAll(enabling, refresh).WaitAsync(timeout);
            Assert.Equal(Fixture.Command, fixture.Registered);
            Assert.Equal(DirectStartupStatus.Enabled, fixture.Model.State);
            Assert.Equal((3, 1, 0, 1), fixture.Calls);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task AlreadyCancelledReadAndSmokeCompositionCannotReachWindows()
    {
        var fixture = new Fixture();
        await fixture.Model.RefreshAsync(new CancellationToken(true));
        Assert.Equal((0, 0, 0, 0), fixture.Calls);
        Assert.Null(fixture.Model.State);
        var smoke = new NativeSmokeStartup();
        var facade = new DirectStartupRegistrationFacade(new(smoke, smoke, smoke));
        var status = await facade.GetStatusAsync(default);
        Assert.Equal(DirectStartupStatus.Unavailable, status.Status);
        Assert.Equal(DirectStartupFailure.CommandUnavailable, status.Failure);
        Assert.Throws<NotSupportedException>(() => smoke.WriteCommand(Fixture.Command));
        Assert.Throws<NotSupportedException>(smoke.DeleteCommand);
    }

    private sealed class Fixture : IDirectStartupStore, IDirectStartupCommandProvider,
        IWindowsStartupApprovalReader, IDirectStartupConfirmation
    {
        public const string Command = "\"C:\\PodWin\\PodWin.exe\"";
        public string CurrentCommand = Command;
        public string? Registered;
        public string? ConfirmedCommand;
        public bool Answer = true, FailRead, FailChange, CommandUnavailable;
        public WindowsStartupApprovalState Approval = WindowsStartupApprovalState.Enabled;
        public int Reads, Writes, Deletes, Prompts;
        public Action? OnConfirm, BeforeRead, BeforeWrite;
        public TaskCompletionSource<bool>? ConsentGate;
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DirectStartupRegistrationFacade Facade { get; }
        public StartupViewModel Model { get; }
        public (int, int, int, int) Calls => (Reads, Writes, Deletes, Prompts);
        public Fixture()
        {
            Facade = new(new(this, this, this));
            Model = new(new ResourceStrings(key => key), Facade, this, this);
        }
        public Task ReadAsync() => Model.RefreshAsync(default);
        public Task EnableAsync() => Model.EnableCommand.ExecuteAsync(null);
        public string GetCommand() => CommandUnavailable ? throw new InvalidOperationException("private path") : CurrentCommand;
        public WindowsStartupApprovalState ReadState() => Approval;
        public string? ReadCommand()
        {
            Reads++;
            var snapshot = Registered;
            BeforeRead?.Invoke();
            return FailRead ? throw new IOException("private read detail") : snapshot;
        }
        public void WriteCommand(string command)
        {
            Writes++;
            BeforeWrite?.Invoke();
            if (FailChange) throw new IOException("private write detail");
            Registered = command;
        }
        public void DeleteCommand()
        {
            Deletes++;
            if (FailChange) throw new IOException("private delete detail");
            Registered = null;
        }
        public async Task<bool> ConfirmEnableAsync(string command, CancellationToken cancellationToken)
        {
            Prompts++;
            ConfirmedCommand = command;
            OnConfirm?.Invoke();
            Asked.TrySetResult();
            return ConsentGate is { } gate ? await gate.Task : Answer;
        }
    }
}
