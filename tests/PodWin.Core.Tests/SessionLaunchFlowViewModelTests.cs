using System.Globalization;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionLaunchFlowViewModelTests
{
    private static readonly string outcomeUnknownRecovery =
        LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecovery");

    private static readonly SessionCreationRequest request = new("PodWin Exact & owned", 4, 4096);
    private static readonly RuntimeSession target = new(29, request.Name);
    private const string ownedAttentionSentence = "The PodWin session needs attention; see the session panel.";

    [Fact]
    public async Task FailedConsolidatedConnectRetainsCreatedOwnership()
    {
        var calls = new List<string>();
        var connectFailure = new IOException("connect failed");

        var completion = await OwnedSessionCreateCompletionPolicy.CompleteAsync(
            SessionLaunchFlowState.ReadyForObservation,
            shouldConnect: true,
            persistOwnership: () =>
            {
                calls.Add("persist");
                return Task.FromResult(true);
            },
            connect: () =>
            {
                calls.Add("connect");
                throw connectFailure;
            },
            connected: () => calls.Add("connected"),
            CancellationToken.None);

        Assert.Equal(["persist", "connect"], calls);
        Assert.Same(connectFailure, completion.ConnectionFailure);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, completion.State);
    }

    [Fact]
    public void ExistingStoppedTargetIsProjectedDuringConstruction()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Stopped };

        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionLaunchFlowState.Stopped, viewModel.FlowState);
        Assert.Equal(SessionState.Stopped, viewModel.State);
    }

    [Fact]
    public void ConstructionSubscribesBeforeReadingStateWithoutLosingARacingStop()
    {
        var actions = new FakeActions { Target = target };
        actions.OnStateRead = () =>
        {
            actions.OnStateRead = null;
            actions.SignalStateChanged(SessionState.Stopped);
        };

        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionLaunchFlowState.Stopped, viewModel.FlowState);
        Assert.Equal(SessionState.Stopped, viewModel.State);
        var notifications = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(viewModel.State) or nameof(viewModel.FlowState))
                notifications++;
        };

        actions.SignalStateChanged(SessionState.Stopped);

        Assert.Equal(0, notifications);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaunchRequiresExactSettingsConsentAndDoesNotAssumeRunning(bool reconnect)
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var viewModel = CreateViewModel(actions);
        SessionLaunchConfirmation? confirmation = null;

        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>((value, _) =>
        {
            confirmation = value;
            return Task.FromResult(true);
        });
        var result = reconnect
            ? await viewModel.ReconnectAsync(request, confirm, default)
            : await viewModel.CreateAsync(request, confirm, default);

        Assert.Equal(reconnect ? SessionLaunchAction.Reconnect : SessionLaunchAction.Create, confirmation?.Action);
        Assert.Same(request, confirmation?.Request);
        Assert.Contains(confirmation!.Content.Fields, field => field.Value == request.Name);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, result);
        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal(
            [new Call(reconnect ? "reconnect" : "create", request, request, null)],
            actions.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConsolidatedLaunchVerifiesTheExactTargetUnderOneConsent(bool reconnect)
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var viewModel = CreateViewModel(actions);
        var confirmations = 0;
        viewModel.AuthorizeConsolidatedConnect();

        var result = reconnect
            ? await viewModel.ReconnectAsync(
                request, (_, _) => { confirmations++; return Task.FromResult(true); }, default)
            : await viewModel.CreateAsync(
                request, (_, _) => { confirmations++; return Task.FromResult(true); }, default);

        Assert.Equal(1, confirmations);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, result);
        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Equal(
        [
            new Call(reconnect ? "reconnect" : "create", request, request, null),
            new Call("observe", null, null, target)
        ], actions.Calls);
    }

    [Theory]
    [InlineData(SessionState.Stopped, SessionLaunchFlowState.Stopped)]
    [InlineData(SessionState.Unknown, SessionLaunchFlowState.OutcomeUnknown)]
    public async Task LaunchStopsAfterVerificationDoesNotProveRunning(
        SessionState observation, SessionLaunchFlowState expected)
    {
        var actions = new FakeActions
        {
            LaunchOutcome = Success(target),
            Observation = observation
        };
        var viewModel = CreateViewModel(actions);

        viewModel.AuthorizeConsolidatedConnect();
        var state = await viewModel.CreateAsync(
            request, (_, _) => Task.FromResult(true), default);

        Assert.Equal(expected, state);
        Assert.Equal(
        [
            new Call("create", request, request, null),
            new Call("observe", null, null, target)
        ], actions.Calls);
    }

    [Fact]
    public async Task ConsentedConnectionCompletionProjectsTheExactRunningTarget()
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var viewModel = CreateViewModel(actions);

        viewModel.AuthorizeConsolidatedConnect();
        await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default);
        viewModel.ConsentedConnectionCompleted(target);

        Assert.Equal(SessionLaunchFlowState.Running, viewModel.FlowState);
        Assert.Equal(SessionState.Running, viewModel.State);
    }

    [Fact]
    public async Task CapabilityRefusalShowsNotQualifiedAndRecordsOnlyAFixedDiagnosticEvent()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWin-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var diagnostics = new LocalDiagnostics(directory);
            var actions = new FakeActions
            {
                LaunchOutcome = new(SessionLaunchFailureKind.CapabilityUnavailable, null,
                    "Not displayed: secret-reason-text")
            };
            var viewModel = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics);

            var result = await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default);

            Assert.Equal(SessionLaunchFlowState.Failed, result);
            Assert.Equal(LocalizationTests.English.GetString("SessionLaunchNotQualified"), viewModel.StatusText);
            Assert.Contains("Not qualified", viewModel.StatusText, StringComparison.Ordinal);
            Assert.DoesNotContain("unknown", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Null(viewModel.RecoveryText);
            Assert.Equal(SessionState.Unknown, viewModel.State);
            var log = File.ReadAllText(Path.Combine(directory, "diagnostics.log"));
            Assert.Contains("SessionCreateRefused HResult=none", log, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-reason-text", log, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task UnqualifiedHostIsRefusedBeforeConsentAndNothingIsCalled()
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var viewModel = new SessionLaunchFlowViewModel(
            actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, null, () => false);
        var states = new List<SessionLaunchFlowState>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.FlowState))
                states.Add(viewModel.FlowState);
        };
        var confirmations = 0;

        viewModel.AuthorizeConsolidatedConnect();
        var result = await viewModel.CreateAsync(
            request, (_, _) => { confirmations++; return Task.FromResult(true); }, default);

        Assert.Equal(SessionLaunchFlowState.Failed, result);
        Assert.Equal(0, confirmations);
        Assert.Empty(actions.Calls);
        Assert.DoesNotContain(SessionLaunchFlowState.AwaitingConsent, states);
        Assert.False(viewModel.IsAwaitingConsent);
        Assert.False(viewModel.IsBusy);
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchNotQualified"), viewModel.StatusText);
        Assert.Null(viewModel.RecoveryText);
        Assert.Null(viewModel.RepairableStoragePath);
        Assert.Null(viewModel.Target);
        Assert.Equal(SessionState.Unknown, viewModel.State);
    }

    [Fact]
    public async Task UnqualifiedHostRefusalRecordsTheFixedEventExactlyOncePerAttempt()
    {
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var actions = new FakeActions();
            var viewModel = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics, () => false);

            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default);
            Assert.Equal(1, CountRefusals(log()));

            Assert.Equal(SessionLaunchFlowState.Failed, viewModel.RefuseUnqualifiedCreate());
            Assert.Equal(2, CountRefusals(log()));
            Assert.Empty(actions.Calls);
        });
    }

    [Fact]
    public async Task PresenterEntryRefusalShowsNotQualifiedWithoutBeginningAFlow()
    {
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var actions = new FakeActions();
            var unqualified = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics, () => false);

            var refused = unqualified.RefuseUnqualifiedCreate();

            Assert.Equal(SessionLaunchFlowState.Failed, refused);
            Assert.Equal(SessionLaunchFlowState.Failed, unqualified.FlowState);
            Assert.False(unqualified.IsBusy);
            Assert.Equal(
                LocalizationTests.English.GetString("SessionLaunchNotQualified"), unqualified.StatusText);
            Assert.Equal(1, CountRefusals(log()));
            Assert.Empty(actions.Calls);

            var qualified = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics, () => true);
            var unwired = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics);
            Assert.Null(qualified.RefuseUnqualifiedCreate());
            Assert.Null(unwired.RefuseUnqualifiedCreate());
            Assert.Equal(SessionLaunchFlowState.Ready, qualified.FlowState);
            Assert.Equal(1, CountRefusals(log()));
        });
    }

    [Fact]
    public async Task QualifiedHostCreateIsUnchangedAndAsksForConsentExactlyOnce()
    {
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var actions = new FakeActions { LaunchOutcome = Success(target) };
            var viewModel = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics, () => true);
            var confirmations = 0;

            var result = await viewModel.CreateAsync(
                request, (_, _) => { confirmations++; return Task.FromResult(true); }, default);

            Assert.Equal(SessionLaunchFlowState.ReadyForObservation, result);
            Assert.Equal(1, confirmations);
            Assert.Equal([new Call("create", request, request, null)], actions.Calls);
            Assert.Equal(0, CountRefusals(log()));
        });
    }

    [Fact]
    public async Task ReconnectIsNeverGatedByTheCreateHostCheck()
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var viewModel = new SessionLaunchFlowViewModel(
            actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, null, () => false);
        var confirmations = 0;

        var result = await viewModel.ReconnectAsync(
            request, (_, _) => { confirmations++; return Task.FromResult(true); }, default);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, result);
        Assert.Equal(1, confirmations);
        Assert.Equal([new Call("reconnect", request, request, null)], actions.Calls);
    }

    [Fact]
    public async Task MutantR5CreateHostSignalIsEvaluatedForEveryAttempt()
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var qualified = false;
        var viewModel = new SessionLaunchFlowViewModel(
            actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, null, () => qualified);

        Assert.Equal(SessionLaunchFlowState.Failed,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));
        Assert.Empty(actions.Calls);

        qualified = true;
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));
        Assert.Equal([new Call("create", request, request, null)], actions.Calls);
    }

    [Fact]
    public async Task MutantR7R8StorageUnavailableRefusalClearsRepairPathAndUnknownState()
    {
        var actions = new FakeActions
        {
            LaunchOutcome = new(
                SessionLaunchFailureKind.StorageUnavailable,
                null,
                "storage repair required",
                @"C:\synthetic\repair")
        };
        var qualified = true;
        var viewModel = new SessionLaunchFlowViewModel(
            actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, null, () => qualified);

        Assert.Equal(SessionLaunchFlowState.Failed,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));
        Assert.Equal(@"C:\synthetic\repair", viewModel.RepairableStoragePath);

        qualified = false;
        Assert.Equal(SessionLaunchFlowState.Failed, viewModel.RefuseUnqualifiedCreate());
        Assert.Null(viewModel.RepairableStoragePath);
        Assert.Equal(SessionState.Unknown, viewModel.State);
    }

    [Fact]
    public async Task MutantR11RefusalWhileOperationIsInFlightReturnsNoReplacement()
    {
        var actions = new FakeActions { LaunchOutcome = Success(target) };
        var qualified = true;
        var viewModel = new SessionLaunchFlowViewModel(
            actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, null, () => qualified);
        var confirmationEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConfirmation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var create = viewModel.CreateAsync(
            request,
            async (_, _) =>
            {
                confirmationEntered.TrySetResult();
                await releaseConfirmation.Task;
                return true;
            },
            default);

        await confirmationEntered.Task;
        qualified = false;
        Assert.Null(viewModel.RefuseUnqualifiedCreate());
        Assert.True(viewModel.IsBusy);

        releaseConfirmation.TrySetResult();
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await create);
    }

    [Theory]
    [InlineData(SessionLaunchFailureKind.StorageUnavailable)]
    [InlineData(SessionLaunchFailureKind.RetainedSessionExists)]
    [InlineData(SessionLaunchFailureKind.RetainedSessionUnusable)]
    [InlineData(SessionLaunchFailureKind.Failed)]
    public async Task StorageGroupFailuresRecordNoSessionCreateRefusedEvent(SessionLaunchFailureKind kind)
    {
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var actions = new FakeActions { LaunchOutcome = new(kind, null, "storage text") };
            var viewModel = new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics, () => true);

            var result = await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default);

            Assert.Equal(SessionLaunchFlowState.Failed, result);
            Assert.NotEqual(
                LocalizationTests.English.GetString("SessionLaunchNotQualified"), viewModel.StatusText);
            Assert.Equal(0, CountRefusals(log()));
        });
    }

    private static int CountRefusals(string log) =>
        log.Split("SessionCreateRefused", StringSplitOptions.None).Length - 1;

    private static async Task WithDiagnosticsAsync(Func<LocalDiagnostics, Func<string>, Task> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWin-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var diagnostics = new LocalDiagnostics(directory);
            await body(diagnostics, () =>
            {
                var path = Path.Combine(directory, "diagnostics.log");
                return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            });
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, @"%LOCALAPPDATA%\PodWin.Sessions.Direct")]
    [InlineData(RuntimeChannel.Store, @"%USERPROFILE%\.podwin\PodWin.Sessions.Store")]
    public async Task CreateConsentUsesTheConfiguredDistributionChannel(
        RuntimeChannel channel, string expectedPath)
    {
        var viewModel = new SessionLaunchFlowViewModel(
            new FakeActions(), LocalizationTests.English, new PodWinChannelCapabilities(channel));
        SessionLaunchConfirmation? confirmation = null;

        await viewModel.CreateAsync(request, (value, _) =>
        {
            confirmation = value;
            return Task.FromResult(false);
        }, default);

        Assert.NotNull(confirmation);
        Assert.Contains(expectedPath, confirmation.Content.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(channel == RuntimeChannel.Direct
            ? @"%USERPROFILE%\.podwin\PodWin.Sessions.Store"
            : @"%LOCALAPPDATA%\PodWin.Sessions.Direct",
            confirmation.Content.Explanation,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SessionLaunchAction.Create)]
    [InlineData(SessionLaunchAction.Reconnect)]
    [InlineData(SessionLaunchAction.Observe)]
    [InlineData(SessionLaunchAction.Terminate)]
    public async Task DecliningActionsPreservesCachedStateWithoutRuntimeWork(SessionLaunchAction action)
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running };
        var viewModel = CreateViewModel(actions);
        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>((_, _) => Task.FromResult(false));
        if (action is SessionLaunchAction.Create or SessionLaunchAction.Reconnect)
            viewModel.AuthorizeConsolidatedConnect();

        var result = action switch
        {
            SessionLaunchAction.Create => await viewModel.CreateAsync(request, confirm, default),
            SessionLaunchAction.Reconnect => await viewModel.ReconnectAsync(request, confirm, default),
            SessionLaunchAction.Observe => await viewModel.ObserveAsync(confirm, default),
            _ => await viewModel.TerminateAsync(confirm, default)
        };

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, result);
        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Empty(actions.Calls);
    }

    [Theory]
    [InlineData(SessionLaunchAction.Create)]
    [InlineData(SessionLaunchAction.Reconnect)]
    [InlineData(SessionLaunchAction.Observe)]
    [InlineData(SessionLaunchAction.Terminate)]
    public async Task CancellationAfterConsentDispatchesNothingAndKeepsCachedState(SessionLaunchAction action)
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running };
        var viewModel = CreateViewModel(actions);
        using var cancellation = new CancellationTokenSource();
        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>((_, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(true);
        });
        if (action is SessionLaunchAction.Create or SessionLaunchAction.Reconnect)
            viewModel.AuthorizeConsolidatedConnect();

        var result = action switch
        {
            SessionLaunchAction.Create => await viewModel.CreateAsync(request, confirm, cancellation.Token),
            SessionLaunchAction.Reconnect => await viewModel.ReconnectAsync(request, confirm, cancellation.Token),
            SessionLaunchAction.Observe => await viewModel.ObserveAsync(confirm, cancellation.Token),
            _ => await viewModel.TerminateAsync(confirm, cancellation.Token)
        };

        Assert.Equal(SessionLaunchFlowState.Canceled, result);
        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Equal(target, viewModel.Target);
        Assert.Empty(actions.Calls);
    }

    [Fact]
    public async Task ObserveConfirmsExactSessionAndPublishesOnlyItsObservation()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Unknown, Observation = SessionState.Running };
        var viewModel = CreateViewModel(actions);
        SessionLaunchConfirmation? confirmation = null;

        Assert.Equal(SessionLaunchFlowState.Running, await viewModel.ObserveAsync((value, _) =>
        {
            confirmation = value;
            return Task.FromResult(true);
        }, default));

        Assert.Equal(target, confirmation?.Target);
        Assert.Contains(target.Name, confirmation!.Title);
        Assert.Contains($"ID {target.Id}", confirmation.Title);
        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Equal([new Call("observe", null, null, target)], actions.Calls);
    }

    [Fact]
    public async Task ChangedTargetAfterConfirmationFailsClosed()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running };
        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, await viewModel.ObserveAsync((_, _) =>
        {
            actions.Target = new(30, target.Name);
            return Task.FromResult(true);
        }, default));

        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Empty(actions.Calls);
        Assert.NotNull(viewModel.RecoveryText);
    }

    [Fact]
    public async Task VmUnavailableFlagClearsBeforeChangedTargetCheck()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Failure = new WslcCommandException(
                31, "HCS_E_SERVICE_NOT_AVAILABLE")
        };
        var viewModel = CreateViewModel(actions);
        viewModel.AuthorizeConsolidatedConnect();

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchVmUnavailable"),
            viewModel.StatusText);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.ObserveAsync((_, _) =>
            {
                actions.Target = new RuntimeSession(30, target.Name);
                return Task.FromResult(true);
            }, default));

        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchOutcomeUnknown"),
            viewModel.StatusText);
        Assert.Equal(outcomeUnknownRecovery, viewModel.RecoveryText);
    }

    [Fact]
    public async Task LaunchStartClearsVmUnavailableBeforeGenericOutcome()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            LaunchOutcome = Success(target),
            ObservationFactory = _ => Task.FromException<SessionState>(
                new WslcCommandException(31, "HCS_E_SERVICE_NOT_AVAILABLE"))
        };
        var viewModel = CreateViewModel(actions);
        viewModel.AuthorizeConsolidatedConnect();

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchVmUnavailable"),
            viewModel.StatusText);

        actions.LaunchOutcome = new(
            SessionLaunchFailureKind.OutcomeUnknown, null, "generic");
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchOutcomeUnknown"),
            viewModel.StatusText);
        Assert.Equal(outcomeUnknownRecovery, viewModel.RecoveryText);
    }

    [Fact]
    public async Task VmUnavailableTextSurvivesDeclinedRetry()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Failure = new WslcCommandException(31, "HCS_E_SERVICE_NOT_AVAILABLE")
        };
        var viewModel = CreateViewModel(actions);
        viewModel.AuthorizeConsolidatedConnect();

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));
        var unavailable = LocalizationTests.English.GetString("SessionLaunchVmUnavailable");
        Assert.Equal(unavailable, viewModel.StatusText);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(false), default));
        Assert.Equal(unavailable, viewModel.StatusText);
    }

    [Fact]
    public async Task SuccessfulRetryClearsVmUnavailableBeforeLaterGenericOutcome()
    {
        var source = SourceTree.Read(@"src\PodWin.App\SessionLaunchFlowViewModel.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "orSessionLaunchFlowState.ReadyForObservation:sessionVmUnavailable=false;",
            string.Concat(source.Where(character => !char.IsWhiteSpace(character))),
            StringComparison.Ordinal);

        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Failure = new WslcCommandException(
                31, "HCS_E_SERVICE_NOT_AVAILABLE")
        };
        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchVmUnavailable"),
            viewModel.StatusText);

        actions.Failure = null;
        actions.Observation = SessionState.Running;
        Assert.Equal(SessionLaunchFlowState.Running,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));
        Assert.Null(viewModel.RecoveryText);

        actions.Observation = SessionState.Unknown;
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchOutcomeUnknown"),
            viewModel.StatusText);
        Assert.Equal(outcomeUnknownRecovery, viewModel.RecoveryText);
        Assert.Equal(
            ["observe", "observe", "observe"],
            actions.Calls.Select(call => call.Operation));
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("io")]
    [InlineData("canceled")]
    [InlineData("unknown")]
    public async Task UnknownObservationAndCoreRefusalsHaveRecovery(string failure)
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Failure = failure switch
            {
                "refused" => new InvalidOperationException(),
                "io" => new IOException(),
                "canceled" => new OperationCanceledException(),
                _ => null
            }
        };
        if (failure == "unknown")
            actions.Observation = SessionState.Unknown;
        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));

        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal(outcomeUnknownRecovery, viewModel.RecoveryText);
        Assert.Equal([new Call("observe", null, null, target)], actions.Calls);
    }

    [Fact]
    public async Task InFlightObservationCannotDisplayCachedRunning()
    {
        var completion = new TaskCompletionSource<SessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new FakeActions { Target = target, State = SessionState.Running, ObservationTask = completion.Task };
        var viewModel = CreateViewModel(actions);
        var pending = viewModel.ObserveAsync((_, _) => Task.FromResult(true), default);

        Assert.Equal(SessionState.Unknown, viewModel.State);
        completion.SetResult(SessionState.Running);
        Assert.Equal(SessionLaunchFlowState.Running, await pending);
    }

    [Fact]
    public async Task TerminationRequiresExactConfirmationAndNeverPromotesRunning()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running, Termination = SessionState.Running };
        var viewModel = CreateViewModel(actions);
        SessionLaunchConfirmation? confirmation = null;

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, await viewModel.TerminateAsync((value, _) =>
        {
            confirmation = value;
            return Task.FromResult(true);
        }, default));

        Assert.Equal(SessionLaunchAction.Terminate, confirmation?.Action);
        Assert.Equal(target, confirmation?.Target);
        Assert.Contains(target.Name, confirmation!.Title);
        Assert.Contains($"ID {target.Id}", confirmation.Title);
        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);
    }

    [Theory]
    [InlineData(SessionLaunchFailureKind.OutcomeUnknown, SessionLaunchFlowState.OutcomeUnknown)]
    [InlineData(SessionLaunchFailureKind.Failed, SessionLaunchFlowState.Failed)]
    public async Task LaunchFailureIsNeverReportedAsSuccess(
        SessionLaunchFailureKind failure, SessionLaunchFlowState expected)
    {
        var actions = new FakeActions
        {
            State = SessionState.Running,
            LaunchOutcome = new(failure, null, "must not be displayed")
        };
        var viewModel = CreateViewModel(actions);

        Assert.Equal(expected,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));

        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal(failure == SessionLaunchFailureKind.OutcomeUnknown
            ? outcomeUnknownRecovery : null, viewModel.RecoveryText);
        Assert.DoesNotContain("must not be displayed", viewModel.StatusText);
    }

    [Fact]
    public async Task UnresolvedStorageFailureIsShownAsAnActionableMessage()
    {
        const string message =
            "The Windows user profile path needed for retained Store session storage could not be resolved.";
        var actions = new FakeActions
        {
            LaunchOutcome = new(SessionLaunchFailureKind.StorageUnavailable, null, message)
        };
        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionLaunchFlowState.Failed,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));

        Assert.Equal(message, viewModel.StatusText);
        Assert.Null(viewModel.RecoveryText);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(false), default));
        Assert.Equal(message, viewModel.StatusText);
    }

    [Fact]
    public async Task RetainedCollisionMessageSurvivesPseudoLocalizationAndDeclinedRetry()
    {
        var pseudo = LocalizationTests.resources.ToDictionary(
            pair => pair.Key, pair => LocalizationTests.PseudoLocalize(pair.Value));
        var message = pseudo["SessionStorageRetainedSessionExists"];
        var actions = new FakeActions
        {
            LaunchOutcome = new(SessionLaunchFailureKind.RetainedSessionExists, null, message)
        };
        var viewModel = new SessionLaunchFlowViewModel(
            actions, new ResourceStrings(key => pseudo[key]), new PodWinChannelCapabilities(RuntimeChannel.Direct));

        Assert.Equal(SessionLaunchFlowState.Failed,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));
        Assert.Equal(message, viewModel.StatusText);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(false), default));
        Assert.Equal(message, viewModel.StatusText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnusableRetainedStorageUsesLocalizedGuidanceForCreateAndReconnect(bool reconnect)
    {
        var pseudo = LocalizationTests.resources.ToDictionary(
            pair => pair.Key, pair => LocalizationTests.PseudoLocalize(pair.Value));
        var actions = new FakeActions
        {
            LaunchOutcome = new(SessionLaunchFailureKind.RetainedSessionUnusable, null, string.Empty)
        };
        var viewModel = new SessionLaunchFlowViewModel(
            actions, new ResourceStrings(key => pseudo[key]), new PodWinChannelCapabilities(RuntimeChannel.Direct));
        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>(
            (_, _) => Task.FromResult(true));

        var state = reconnect
            ? await viewModel.ReconnectAsync(request, confirm, default)
            : await viewModel.CreateAsync(request, confirm, default);

        Assert.Equal(SessionLaunchFlowState.Failed, state);
        Assert.Equal(pseudo["SessionStorageRetainedSessionUnusable"], viewModel.StatusText);
    }

    [Fact]
    public async Task FreshCreateStorageFailureUsesNeutralLocalizedText()
    {
        var pseudo = LocalizationTests.resources.ToDictionary(
            pair => pair.Key, pair => LocalizationTests.PseudoLocalize(pair.Value));
        var actions = new FakeActions
        {
            LaunchOutcome = new(SessionLaunchFailureKind.StorageUnavailable, null, string.Empty)
        };
        var viewModel = new SessionLaunchFlowViewModel(
            actions, new ResourceStrings(key => pseudo[key]), new PodWinChannelCapabilities(RuntimeChannel.Direct));

        Assert.Equal(SessionLaunchFlowState.Failed,
            await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default));

        Assert.Equal(pseudo["SessionStorageUnavailable"], viewModel.StatusText);
        Assert.DoesNotContain("retained", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SuccessfulLaunchWithoutTheExactOwnedTargetIsOutcomeUnknown(bool reconnect, bool otherTarget)
    {
        var actions = new FakeActions
        {
            Target = otherTarget ? target : null,
            AdoptLaunchTarget = !otherTarget,
            LaunchOutcome = new(SessionLaunchFailureKind.None,
                otherTarget ? new RuntimeSession(30, request.Name) : null, "not displayed")
        };
        var viewModel = CreateViewModel(actions);
        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>((_, _) => Task.FromResult(true));

        var result = reconnect
            ? await viewModel.ReconnectAsync(request, confirm, default)
            : await viewModel.CreateAsync(request, confirm, default);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, result);
        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal(outcomeUnknownRecovery, viewModel.RecoveryText);
        Assert.Single(actions.Calls);
    }

    [Fact]
    public async Task BusyFlowDoesNotStartASecondConfirmedAction()
    {
        var completion = new TaskCompletionSource<SessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new FakeActions { Target = target, ObservationTask = completion.Task };
        var viewModel = CreateViewModel(actions);
        var pending = viewModel.ObserveAsync((_, _) => Task.FromResult(true), default);

        Assert.Equal(SessionLaunchFlowState.Busy,
            await viewModel.TerminateAsync((_, _) => Task.FromResult(true), default));
        completion.SetResult(SessionState.Stopped);
        await pending;
        Assert.Single(actions.Calls);
    }

    [Theory]
    [InlineData(false, SessionLaunchFlowState.ConsentDeclined)]
    [InlineData(true, SessionLaunchFlowState.Canceled)]
    public async Task DeclinedOrCanceledCheckAfterUnknownTerminationIsNotGreen(
        bool cancelBeforeDispatch, SessionLaunchFlowState expected)
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running, Termination = SessionState.Unknown };
        var viewModel = await TerminateToUnknownAsync(actions);
        using var cancellation = new CancellationTokenSource();
        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>((_, _) =>
        {
            if (cancelBeforeDispatch)
                cancellation.Cancel();
            return Task.FromResult(cancelBeforeDispatch);
        });

        Assert.Equal(expected, await viewModel.ObserveAsync(confirm, cancellation.Token));

        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);
        var status = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Caution, status.Tone);
        Assert.Equal(OwnedUnknownText, status.Text);
    }

    [Fact]
    public async Task SameNameDifferentIdAfterUnknownTerminationIsNotProjectedAsOwned()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running, Termination = SessionState.Unknown };
        var viewModel = await TerminateToUnknownAsync(actions);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(false), default));
        var sameName = new RuntimeSession(30, target.Name);

        var status = ProjectConnected(viewModel, sameName);

        Assert.Equal(SessionStatusTone.Success, status.Tone);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("SessionStatusConnected"), sameName.Name), status.Text);
        Assert.DoesNotContain(ownedAttentionSentence, status.AutomationName);
    }

    [Fact]
    public async Task ConsentedObserveAfterUnknownTerminationRecoversRunningWithOneObserve()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Termination = SessionState.Unknown,
            Observation = SessionState.Running
        };
        var viewModel = await TerminateToUnknownAsync(actions);

        Assert.Equal(SessionLaunchFlowState.Running,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));

        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Null(viewModel.RecoveryText);
        Assert.Equal(
            [new Call("terminate", null, null, target), new Call("observe", null, null, target)],
            actions.Calls);
        var status = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Success, status.Tone);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("SessionStatusConnected"),
            LocalizationTests.English.GetString("SessionStatusOwnedName")), status.Text);
        Assert.DoesNotContain(ownedAttentionSentence, status.AutomationName);
    }

    [Fact]
    public async Task DeclineThenConfirmCheckOnSameViewModelReadsOnceOnlyAfterConsent()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Termination = SessionState.Unknown,
            Observation = SessionState.Running
        };
        var viewModel = await TerminateToUnknownAsync(actions);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(false), default));

        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);
        var declined = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Caution, declined.Tone);
        Assert.Equal(OwnedUnknownText, declined.Text);

        Assert.Equal(SessionLaunchFlowState.Running,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));

        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Equal(
            [new Call("terminate", null, null, target), new Call("observe", null, null, target)],
            actions.Calls);
        var confirmed = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Success, confirmed.Tone);
        Assert.DoesNotContain(ownedAttentionSentence, confirmed.AutomationName);
    }

    [Fact]
    public async Task UnknownOutcomeStaysCautionWhileCheckConsentIsOpen()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running, Termination = SessionState.Unknown };
        var viewModel = await TerminateToUnknownAsync(actions);
        SessionStatusSummary? whileOpen = null;

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await viewModel.ObserveAsync((_, _) =>
        {
            whileOpen = ProjectConnected(viewModel, target);
            return Task.FromResult(false);
        }, default));

        Assert.NotNull(whileOpen);
        Assert.Equal(SessionStatusTone.Caution, whileOpen.Tone);
        Assert.Equal(OwnedUnknownText, whileOpen.Text);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);
    }

    [Fact]
    public async Task BusyNoOpDuringOpenConsentKeepsUnknownOutcomeCaution()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Termination = SessionState.Unknown,
            Observation = SessionState.Running
        };
        var viewModel = await TerminateToUnknownAsync(actions);
        var dialog = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = viewModel.ObserveAsync((_, _) => dialog.Task, default);

        Assert.Equal(SessionLaunchFlowState.Busy,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(true), default));

        var whileBusy = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Caution, whileBusy.Tone);
        Assert.Equal(OwnedUnknownText, whileBusy.Text);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);

        dialog.SetResult(false);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await pending);
        var afterDecline = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Caution, afterDecline.Tone);
        Assert.Equal(OwnedUnknownText, afterDecline.Text);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);
    }

    [Theory]
    [InlineData(SessionLaunchFlowState.Failed, "approve")]
    [InlineData(SessionLaunchFlowState.Failed, "cancel")]
    [InlineData(SessionLaunchFlowState.Failed, "throw")]
    [InlineData(SessionLaunchFlowState.OutcomeUnknown, "approve")]
    [InlineData(SessionLaunchFlowState.OutcomeUnknown, "cancel")]
    [InlineData(SessionLaunchFlowState.OutcomeUnknown, "throw")]
    [InlineData(SessionLaunchFlowState.Stopped, "approve")]
    [InlineData(SessionLaunchFlowState.Stopped, "cancel")]
    [InlineData(SessionLaunchFlowState.Stopped, "throw")]
    public async Task PendingConsentIsIndependentOfPreservedFlowAndAlwaysClears(
        SessionLaunchFlowState priorFlow, string completion)
    {
        var actions = new FakeActions
        {
            Target = target,
            State = priorFlow == SessionLaunchFlowState.Stopped
                ? SessionState.Stopped
                : SessionState.Running,
            LaunchOutcome = new(
                priorFlow == SessionLaunchFlowState.OutcomeUnknown
                    ? SessionLaunchFailureKind.OutcomeUnknown
                    : SessionLaunchFailureKind.Failed,
                null,
                "not displayed")
        };
        var viewModel = CreateViewModel(actions);
        if (priorFlow != SessionLaunchFlowState.Stopped)
            Assert.Equal(priorFlow, await viewModel.CreateAsync(
                request, (_, _) => Task.FromResult(true), default));
        Assert.Equal(priorFlow, viewModel.FlowState);

        var awaitingNotifications = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.IsAwaitingConsent))
                awaitingNotifications++;
        };
        var dialog = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = viewModel.CreateAsync(request, (_, _) => dialog.Task, default);

        Assert.True(viewModel.IsAwaitingConsent);
        Assert.Equal(priorFlow, viewModel.FlowState);
        Assert.Equal(1, awaitingNotifications);

        switch (completion)
        {
            case "approve":
                dialog.SetResult(true);
                await pending;
                break;
            case "cancel":
                dialog.SetResult(false);
                Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await pending);
                break;
            case "throw":
                dialog.SetException(new InvalidOperationException("dialog failed"));
                await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
                break;
            default:
                throw new InvalidOperationException("Unknown test completion.");
        }

        Assert.False(viewModel.IsAwaitingConsent);
        Assert.Equal(2, awaitingNotifications);
    }

    [Theory]
    [InlineData(SessionLaunchAction.Observe)]
    [InlineData(SessionLaunchAction.Terminate)]
    public async Task ObserveAndTerminateRaiseAndClearPendingConsent(
        SessionLaunchAction action)
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running };
        var viewModel = CreateViewModel(actions);
        var awaitingNotifications = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.IsAwaitingConsent))
                awaitingNotifications++;
        };
        var dialog = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = action == SessionLaunchAction.Observe
            ? viewModel.ObserveAsync((_, _) => dialog.Task, default)
            : viewModel.TerminateAsync((_, _) => dialog.Task, default);

        Assert.True(viewModel.IsAwaitingConsent);
        Assert.Equal(SessionLaunchFlowState.AwaitingConsent, viewModel.FlowState);
        Assert.Equal(1, awaitingNotifications);
        Assert.Empty(actions.Calls);

        dialog.SetResult(false);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await pending);
        Assert.False(viewModel.IsAwaitingConsent);
        Assert.Equal(2, awaitingNotifications);
        Assert.Empty(actions.Calls);
    }

    [Theory]
    [InlineData(SessionState.Running, SessionLaunchFlowState.Running, SessionStatusTone.Success)]
    [InlineData(SessionState.Unknown, SessionLaunchFlowState.OutcomeUnknown, SessionStatusTone.Caution)]
    public async Task PendingOwnedReadProjectsNeutralUntilItResolves(
        SessionState observed, SessionLaunchFlowState expectedFlow, SessionStatusTone expectedTone)
    {
        var read = new TaskCompletionSource<SessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Termination = SessionState.Unknown,
            ObservationTask = read.Task
        };
        var viewModel = await TerminateToUnknownAsync(actions);
        Assert.Equal(SessionStatusTone.Caution, ProjectConnected(viewModel, target).Tone);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await viewModel.ObserveAsync((_, _) => Task.FromResult(false), default));
        Assert.Equal(SessionStatusTone.Caution, ProjectConnected(viewModel, target).Tone);
        Assert.Equal([new Call("terminate", null, null, target)], actions.Calls);

        var pending = viewModel.ObserveAsync((_, _) => Task.FromResult(true), default);
        Assert.False(pending.IsCompleted);
        Assert.Equal(SessionLaunchFlowState.Observing, viewModel.FlowState);
        Assert.Equal(SessionStatusTone.Neutral, ProjectConnected(viewModel, target).Tone);
        Assert.Equal(
            [new Call("terminate", null, null, target), new Call("observe", null, null, target)],
            actions.Calls);

        read.SetResult(observed);

        Assert.Equal(expectedFlow, await pending);
        Assert.Equal(expectedTone, ProjectConnected(viewModel, target).Tone);
        Assert.Equal(
            [new Call("terminate", null, null, target), new Call("observe", null, null, target)],
            actions.Calls);
    }

    [Fact]
    public async Task CancelledPendingReadAfterUnknownOutcomeStaysCaution()
    {
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            Termination = SessionState.Unknown,
            ObservationFactory = async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return SessionState.Running;
            }
        };
        var viewModel = await TerminateToUnknownAsync(actions);
        using var cancellation = new CancellationTokenSource();

        var pending = viewModel.ObserveAsync((_, _) => Task.FromResult(true), cancellation.Token);
        Assert.False(pending.IsCompleted);
        Assert.Equal(SessionStatusTone.Neutral, ProjectConnected(viewModel, target).Tone);

        cancellation.Cancel();

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, await pending);
        Assert.Equal(SessionStatusTone.Caution, ProjectConnected(viewModel, target).Tone);
        Assert.Equal(
            [new Call("terminate", null, null, target), new Call("observe", null, null, target)],
            actions.Calls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CancelledLaunchAfterUnknownOutcomeStaysOutcomeUnknown(bool reconnect, bool throwCancellation)
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running, Termination = SessionState.Unknown };
        if (throwCancellation)
            actions.LaunchFailure = new OperationCanceledException();
        else
            actions.LaunchOutcome = new(SessionLaunchFailureKind.Canceled, null, "not displayed");
        var viewModel = await TerminateToUnknownAsync(actions);
        var confirm = new Func<SessionLaunchConfirmation, CancellationToken, Task<bool>>((_, _) => Task.FromResult(true));

        var result = reconnect
            ? await viewModel.ReconnectAsync(request, confirm, default)
            : await viewModel.CreateAsync(request, confirm, default);

        Assert.Equal(SessionLaunchFlowState.Canceled, result);
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, viewModel.FlowState);
        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal(outcomeUnknownRecovery, viewModel.RecoveryText);
        var status = ProjectConnected(viewModel, target);
        Assert.Equal(SessionStatusTone.Caution, status.Tone);
        Assert.Equal(OwnedUnknownText, status.Text);
        Assert.Equal(
            [new Call("terminate", null, null, target),
             new Call(reconnect ? "reconnect" : "create", request, request, null)],
            actions.Calls);
    }

    [Fact]
    public async Task SameNameDifferentIdConnectionIsNotAffectedByPendingOwnerRead()
    {
        var read = new TaskCompletionSource<SessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new FakeActions { Target = target, State = SessionState.Running, ObservationTask = read.Task };
        var viewModel = CreateViewModel(actions);

        var pending = viewModel.ObserveAsync((_, _) => Task.FromResult(true), default);
        Assert.False(pending.IsCompleted);
        Assert.Equal(SessionLaunchFlowState.Observing, viewModel.FlowState);

        var unrelated = ProjectConnected(viewModel, new RuntimeSession(30, target.Name));
        // A pending owned operation takes precedence in the state table, so the unrelated session reads as checking.
        Assert.Equal(SessionStatusTone.Neutral, unrelated.Tone);
        Assert.DoesNotContain(ownedAttentionSentence, unrelated.AutomationName);

        read.SetResult(SessionState.Running);
        Assert.Equal(SessionLaunchFlowState.Running, await pending);
    }

    private static async Task<SessionLaunchFlowViewModel> TerminateToUnknownAsync(FakeActions actions)
    {
        var viewModel = CreateViewModel(actions);
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await viewModel.TerminateAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(SessionState.Unknown, viewModel.State);
        return viewModel;
    }

    [Fact]
    public void SessionPickerProjectsVisibleAccessibleEmptyState()
    {
        var viewModel = CreateViewModel(new FakeActions());

        viewModel.ApplyDiscoveredSessions([]);

        Assert.Empty(viewModel.ExternalSessions);
        Assert.False(viewModel.HasExternalSessions);
        Assert.False(viewModel.SessionPickerIsEnabled);
        Assert.True(viewModel.SessionPickerShowsEmptyState);
        Assert.Equal("No external WSLc sessions discovered", viewModel.SessionPickerName);
        Assert.Equal("No external WSLc sessions discovered", viewModel.SessionPickerHelpText);
        Assert.Equal("No external WSLc sessions discovered", viewModel.SessionPickerPlaceholderText);
    }

    [Fact]
    public void SessionPickerProjectsNotStartedAndInProgressDiscoveryStates()
    {
        var viewModel = CreateViewModel(new FakeActions());

        Assert.Equal(SessionDiscoveryState.NotStarted, viewModel.SessionDiscoveryState);
        Assert.False(viewModel.SessionPickerIsEnabled);
        Assert.Equal("Session discovery has not started", viewModel.SessionPickerPlaceholderText);

        viewModel.BeginDiscovery();

        Assert.Equal(SessionDiscoveryState.Discovering, viewModel.SessionDiscoveryState);
        Assert.False(viewModel.SessionPickerIsEnabled);
        Assert.Equal("Discovering sessions…", viewModel.SessionPickerName);
        Assert.Equal("Discovering sessions…", viewModel.SessionPickerHelpText);
        Assert.Equal("Discovering sessions…", viewModel.SessionPickerPlaceholderText);
    }

    [Fact]
    public void FailedDiscoveryRetainsLastKnownPickerProjectionButRejectsStaleConnection()
    {
        var viewModel = CreateViewModel(new FakeActions());
        var external = new RuntimeSession(41, "external");
        viewModel.ApplyDiscoveredSessions([external]);
        Assert.True(viewModel.SessionPickerIsEnabled);
        Assert.Equal([external], viewModel.ExternalSessions);

        viewModel.FailDiscovery();

        Assert.Equal(SessionDiscoveryState.Failed, viewModel.SessionDiscoveryState);
        Assert.Equal([external], viewModel.ExternalSessions);
        Assert.True(viewModel.HasExternalSessions);
        Assert.False(viewModel.SessionPickerIsEnabled);
        Assert.True(viewModel.SessionPickerShowsEmptyState);
        Assert.Equal("Couldn't discover sessions", viewModel.SessionPickerName);
        Assert.Equal("Couldn't discover sessions", viewModel.SessionPickerHelpText);
        Assert.Equal("Couldn't discover sessions", viewModel.SessionPickerPlaceholderText);
        Assert.False(viewModel.IsAwaitingConsent);
        Assert.Equal(SessionPickerConnectionTarget.Invalid,
            viewModel.ResolveConnectionTarget(external));
    }

    [Fact]
    public void BeginDiscoveryRetainsLastKnownPickerProjectionButRejectsStaleConnection()
    {
        var viewModel = CreateViewModel(new FakeActions());
        var external = new RuntimeSession(41, "external");
        viewModel.ApplyDiscoveredSessions([external]);
        Assert.True(viewModel.SessionPickerIsEnabled);

        viewModel.BeginDiscovery();

        Assert.Equal(SessionDiscoveryState.Discovering, viewModel.SessionDiscoveryState);
        Assert.Equal([external], viewModel.ExternalSessions);
        Assert.True(viewModel.HasExternalSessions);
        Assert.False(viewModel.SessionPickerIsEnabled);
        Assert.True(viewModel.SessionPickerShowsEmptyState);
        Assert.Equal("Discovering sessions…", viewModel.SessionPickerName);
        Assert.Equal("Discovering sessions…", viewModel.SessionPickerHelpText);
        Assert.Equal("Discovering sessions…", viewModel.SessionPickerPlaceholderText);
        Assert.False(viewModel.IsAwaitingConsent);
        Assert.Equal(SessionPickerConnectionTarget.Invalid,
            viewModel.ResolveConnectionTarget(external));
    }

    [Fact]
    public void SessionPickerExcludesTheOwnedTargetAndKeepsExternalTargets()
    {
        var viewModel = CreateViewModel(new FakeActions { Target = target, State = SessionState.Running });
        var external = new RuntimeSession(41, "external");

        viewModel.ApplyDiscoveredSessions([target, external]);

        Assert.Equal([external], viewModel.ExternalSessions);
        Assert.True(viewModel.HasExternalSessions);
        Assert.True(viewModel.SessionPickerIsEnabled);
        Assert.False(viewModel.SessionPickerShowsEmptyState);
        Assert.Equal("Existing WSLc session", viewModel.SessionPickerName);
        Assert.Equal("Choose an external WSLc session to connect to.", viewModel.SessionPickerHelpText);

        viewModel.ApplyDiscoveredSessions([target]);

        Assert.Empty(viewModel.ExternalSessions);
        Assert.False(viewModel.HasExternalSessions);
    }

    [Theory]
    [InlineData("connecting")]
    [InlineData("closing")]
    [InlineData("busy")]
    [InlineData("updating")]
    public void SessionPickerIsDisabledWhileTheShellCannotUseTheRuntime(string shellState)
    {
        var viewModel = CreateViewModel(new FakeActions());
        viewModel.ApplyDiscoveredSessions([new RuntimeSession(41, "external")]);

        viewModel.SetCanUseRuntime(false);

        Assert.False(viewModel.CanUseRuntime, shellState);
        Assert.False(viewModel.SessionPickerIsEnabled, shellState);
        Assert.True(viewModel.HasExternalSessions, shellState);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SessionPickerRequiresExternalSessionsAndRuntimeAvailability(
        bool hasExternalSessions, bool canUseRuntime)
    {
        var viewModel = CreateViewModel(new FakeActions());
        viewModel.ApplyDiscoveredSessions(
            hasExternalSessions ? [new RuntimeSession(41, "external")] : []);
        viewModel.SetCanUseRuntime(canUseRuntime);

        Assert.Equal(hasExternalSessions && canUseRuntime, viewModel.SessionPickerIsEnabled);
    }

    [Fact]
    public void OwnedTargetChangeRefreshesTheFilteredPicker()
    {
        var actions = new FakeActions();
        var viewModel = CreateViewModel(actions);
        var external = new RuntimeSession(41, "external");
        viewModel.ApplyDiscoveredSessions([target, external]);
        Assert.Equal([target, external], viewModel.ExternalSessions);

        actions.Target = target;
        actions.SignalStateChanged(SessionState.Running);

        Assert.Equal([external], viewModel.ExternalSessions);
    }

    [Fact]
    public void UnchangedDiscoveredSessionsDoNotProjectAnotherPickerChange()
    {
        var viewModel = CreateViewModel(new FakeActions { Target = target });
        var sessions = new RuntimeSession[] { target, new(41, "external") };
        viewModel.ApplyDiscoveredSessions(sessions);
        var changes = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.ExternalSessions))
                changes++;
        };

        viewModel.RefreshExternalSessions();

        Assert.Equal(0, changes);
        Assert.Equal([new RuntimeSession(41, "external")], viewModel.ExternalSessions);
    }

    [Fact]
    public async Task ConnectionTargetResolutionRejectsExternalSessionsWhileBusy()
    {
        var observation = new TaskCompletionSource<SessionState>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new FakeActions
        {
            Target = target,
            State = SessionState.Running,
            ObservationTask = observation.Task
        };
        var viewModel = CreateViewModel(actions);
        var external = new RuntimeSession(41, "external");
        viewModel.ApplyDiscoveredSessions([target, external]);

        var pending = viewModel.ObserveAsync((_, _) => Task.FromResult(true), default);

        Assert.True(viewModel.IsBusy);
        Assert.Equal(SessionPickerConnectionTarget.Invalid, viewModel.ResolveConnectionTarget(external));

        observation.SetResult(SessionState.Running);
        await pending;
    }

    [Fact]
    public async Task FlowStateChangeRefreshesTheOwnedSessionPickerFilter()
    {
        var actions = new FakeActions
        {
            LaunchOutcome = Success(target)
        };
        var viewModel = CreateViewModel(actions);
        var external = new RuntimeSession(41, "external");
        viewModel.ApplyDiscoveredSessions([target, external]);
        Assert.Equal([target, external], viewModel.ExternalSessions);

        await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default);

        Assert.Equal([external], viewModel.ExternalSessions);
    }

    [Fact]
    public void PostedOwnedTargetChangesRefreshTheFilteredPicker()
    {
        var source = SourceTree.Read(@"src\PodWin.App\SessionLaunchFlowViewModel.cs")
            .ReplaceLineEndings("\n");
        var start = source.IndexOf(
            "private void OnActionsStateChanged", StringComparison.Ordinal);
        var end = source.IndexOf("private void ApplyAuthoritativeStopped", start, StringComparison.Ordinal);
        var method = source[start..end];

        Assert.Contains("synchronizationContext.Post", method, StringComparison.Ordinal);
        var post = method[
            method.IndexOf("synchronizationContext.Post", StringComparison.Ordinal)..
            method.IndexOf("}, null);", StringComparison.Ordinal)];
        Assert.Contains("RefreshExternalSessions();", post, StringComparison.Ordinal);
        Assert.Contains("ApplyAuthoritativeStopped();", method, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedConnectionRequestUsesOwnedPathWhileExternalRequestsUsePicker()
    {
        var actions = new FakeActions { Target = target, State = SessionState.Running };
        var viewModel = CreateViewModel(actions);
        var external = new RuntimeSession(41, "external");
        viewModel.ApplyDiscoveredSessions([target, external]);

        Assert.Equal(SessionPickerConnectionTarget.Owned, viewModel.ResolveConnectionTarget(target));
        Assert.Equal(SessionPickerConnectionTarget.External, viewModel.ResolveConnectionTarget(external));
        Assert.Equal(SessionPickerConnectionTarget.Invalid,
            viewModel.ResolveConnectionTarget(new RuntimeSession(42, "stale")));
    }

    // Mirrors MainWindow.ApplySessionStatus so the projection tests exercise the production mapping.
    private static SessionStatusSummary ProjectConnected(SessionLaunchFlowViewModel viewModel, RuntimeSession connected) =>
        SessionStatusViewModel.Calculate(new SessionStatusInput(
            ConnectedSessionName: connected.Name,
            ConnectedIsOwned: viewModel.Target == connected,
            Inventory: ContainerInventoryState.Ready,
            SelectedSessionName: connected.Name,
            HasOwnedTarget: viewModel.Target is not null,
            OwnedState: viewModel.State,
            OwnedOperation: viewModel.FlowState switch
            {
                SessionLaunchFlowState.Launching => SessionStatusOperation.Starting,
                SessionLaunchFlowState.Observing => SessionStatusOperation.Checking,
                SessionLaunchFlowState.Terminating => SessionStatusOperation.Terminating,
                _ => SessionStatusOperation.None
            },
            OwnedOutcomeUnknown: viewModel.FlowState == SessionLaunchFlowState.OutcomeUnknown,
            OwnedFlowFailed: viewModel.FlowState == SessionLaunchFlowState.Failed,
            DiscoveryInProgress: false,
            DiscoveryFailed: false,
            RuntimeReady: true,
            HasSuccessfulDiscovery: true,
            OwnedSessionsSupported: true), LocalizationTests.English);

    private static string OwnedUnknownText => string.Format(CultureInfo.CurrentCulture,
        LocalizationTests.English.GetString("SessionStatusConnectedUnknown"),
        LocalizationTests.English.GetString("SessionStatusOwnedName"));

    private static SessionLaunchFlowViewModel CreateViewModel(FakeActions actions) =>
        new(actions, LocalizationTests.English, PodWinChannelCapabilities.Direct);

    private static SessionLaunchOutcome Success(RuntimeSession value) =>
        new(SessionLaunchFailureKind.None, value, "not displayed");

    private sealed record Call(
        string Operation, SessionCreationRequest? Request, SessionCreationRequest? ConfirmedRequest, RuntimeSession? Target);

    private sealed class FakeActions : ISessionLaunchFlowActions
    {
        private Action<SessionState>? stateChanged;
        private SessionState state;
        public event Action<SessionState>? StateChanged
        {
            add => stateChanged += value;
            remove => stateChanged -= value;
        }

        public RuntimeSession? Target { get; set; }
        public bool HoldsUnfinishedAttempt { get; set; }
        public SessionState State
        {
            get
            {
                var observed = state;
                OnStateRead?.Invoke();
                return observed;
            }
            set => state = value;
        }
        public Action? OnStateRead { get; set; }
        public SessionState Observation { get; set; } = SessionState.Running;
        public SessionState Termination { get; set; }
        public Task<SessionState>? ObservationTask { get; set; }
        public Func<CancellationToken, Task<SessionState>>? ObservationFactory { get; set; }
        public Exception? Failure { get; set; }
        public Exception? LaunchFailure { get; set; }
        public bool AdoptLaunchTarget { get; set; } = true;
        public SessionLaunchOutcome LaunchOutcome { get; set; } =
            new(SessionLaunchFailureKind.Failed, null, "not displayed");
        public List<Call> Calls { get; } = [];

        public void SignalStateChanged(SessionState value)
        {
            state = value;
            stateChanged?.Invoke(value);
        }

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken token)
        {
            Calls.Add(new("create", request, confirmedRequest, null));
            if (LaunchFailure is not null)
                return Task.FromException<SessionLaunchOutcome>(LaunchFailure);
            if (LaunchOutcome.Succeeded && AdoptLaunchTarget)
                Target = LaunchOutcome.Target;
            return Task.FromResult(LaunchOutcome);
        }

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken token)
        {
            Calls.Add(new("reconnect", request, confirmedRequest, null));
            if (LaunchFailure is not null)
                return Task.FromException<SessionLaunchOutcome>(LaunchFailure);
            if (LaunchOutcome.Succeeded && AdoptLaunchTarget)
                Target = LaunchOutcome.Target;
            return Task.FromResult(LaunchOutcome);
        }

        public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add(new("observe", null, null, confirmedTarget));
            if (Failure is not null)
                return Task.FromException<SessionState>(Failure);
            if (ObservationFactory is not null)
                return ObservationFactory(token);
            return ObservationTask ?? Task.FromResult(Observation);
        }

        public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add(new("terminate", null, null, confirmedTarget));
            if (Failure is not null)
                return Task.FromException<SessionState>(Failure);
            return Task.FromResult(Termination);
        }
    }
}
