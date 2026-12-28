using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class HumanSandboxTrialViewModelTests
{
    private static readonly Guid sandboxId = Guid.Parse("12345678-1234-1234-1234-1234567890ab");
    private static readonly Guid returnedSandboxId =
        Guid.Parse("abcdefab-cdef-cdef-cdef-abcdefabcdef");
    private static readonly string localId = "sha256:" + new string('a', 64);
    private static readonly string digest =
        "registry.example/pod@sha256:" + new string('b', 64);

    [Fact]
    public async Task ConfirmedProposalUsesExactDigestConfigAndFixedTrialBoundaries()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image(digest: digest);
        var stopCanExecuteChanges = new List<bool>();
        h.Vm.StopCommand.CanExecuteChanged += (_, _) =>
            stopCanExecuteChanges.Add(h.Vm.IsBusy);

        await h.Vm.RunAsync(CancellationToken.None);

        var proposal = Assert.Single(h.Confirmation.Proposals);
        Assert.Same(proposal.Config, h.Manager.CreateApproval!.Config);
        Assert.Equal(digest, proposal.Reference);
        Assert.Empty(proposal.Config.NetworkPolicy.AllowedHosts);
        Assert.Equal(600, proposal.Config.Limits.RuntimeTtlSeconds);
        Assert.Equal(60, proposal.Config.Limits.CommandTimeoutSeconds);
        Assert.Equal(16384, proposal.Config.Limits.OutputLimitBytes);
        Assert.Equal(16384, proposal.Config.Limits.CumulativeOutputBudgetBytes);
        Assert.Equal(["cat", "/etc/os-release"], proposal.Argv.ToArray());
        Assert.Same(proposal.Config, h.Manager.ExecuteApproval!.Config);
        Assert.NotEqual(h.Manager.CreateApproval.Id, returnedSandboxId);
        Assert.Equal(returnedSandboxId, h.Manager.ExecuteApproval.Id);
        Assert.Equal(proposal.Argv, h.Manager.ExecuteApproval.Argv);
        Assert.Equal(1, h.Manager.CreateCalls);
        Assert.Equal(1, h.Manager.ExecuteCalls);
        Assert.Equal(0, h.Manager.OrdinaryCreateCalls);
        Assert.False(h.Vm.HasError);
        Assert.True(h.Vm.StopCommand.CanExecute(null));
        Assert.Contains(false, stopCanExecuteChanges);
    }

    [Fact]
    public async Task TheProposalSaysWhatHappensToTheLinuxPrivileges()
    {
        var h = Harness.Create(privileges: new SandboxPrivileges(() => "3.1.0"));
        h.Vm.SelectedImage = Image(digest: digest);

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Contains(new ConsentField("Linux privileges (capabilities)", "All removed"),
            Assert.Single(h.Confirmation.Proposals).Confirmation.Fields);
    }

    [Fact]
    public async Task DifferentEqualConfirmedProposalIsRejectedBeforeDispatch()
    {
        var h = Harness.Create();
        var proposal = Proposal(digest);
        var equal = proposal with { };

        Assert.Equal(proposal, equal);
        Assert.NotSame(proposal, equal);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Vm.RunConfirmedAsync(proposal, equal, CancellationToken.None));
        Assert.Equal(0, h.Manager.ListCalls);
        Assert.Equal(0, h.Manager.CreateCalls);
        Assert.Equal(0, h.Manager.ExecuteCalls);
    }

    [Fact]
    public async Task StaleAndDifferentConfirmationsCannotDispatch()
    {
        foreach (var different in new[] { Proposal(digest), Proposal("registry.example/other:latest") })
        {
            var h = Harness.Create();
            h.Vm.SelectedImage = Image(digest: digest);
            h.Confirmation.Confirmed = _ => different;

            await h.Vm.RunAsync(CancellationToken.None);

            // Only the slot was read, before the review. A confirmation that is not this trial's reads and dispatches nothing more.
            Assert.Equal(1, h.Manager.ListCalls);
            Assert.Equal(0, h.Manager.CreateCalls);
            Assert.Equal(0, h.Manager.ExecuteCalls);
            Assert.True(h.Vm.HasError);
        }
    }

    public static TheoryData<bool, string> LossPoints()
    {
        var data = new TheoryData<bool, string>();
        foreach (var duringInventory in new[] { false, true })
            foreach (var sequence in new[] { "discovering", "discovery-failed",
                "rediscovered-unobserved", "observation-failed", "observation-timed-out",
                "late-stale-accept" })
                data.Add(duringInventory, sequence);
        return data;
    }

    [Theory, MemberData(nameof(LossPoints))]
    public async Task AvailabilityLostAfterConsentOrDuringInventoryRefusesWithoutApprovalOrDispatch(
        bool duringInventory, string sequence)
    {
        var live = new LiveAvailability();
        var h = Harness.Create(live.Provider, gateInventory: duringInventory);
        h.Vm.SelectedImage = Image();
        Assert.True(h.Vm.IsAvailable);
        var ready = h.Vm.Status;
        if (!duringInventory)
            h.Confirmation.OnConfirm = () => live.Lose(sequence);

        var run = h.Vm.RunAsync(CancellationToken.None);
        if (duringInventory)
        {
            var gate = h.Gate!;
            await Task.WhenAny(gate.Entered.Task, run).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(run.IsCompleted);
            Assert.True(h.Vm.IsBusy);
            Assert.Equal((2, 0), (h.Manager.ListCalls, h.Manager.CreateCalls));
            live.Lose(sequence);
            gate.Release.TrySetResult();
        }
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("registry.example/pod:latest",
            Assert.Single(h.Confirmation.Proposals).Config.Image);
        Assert.Equal(HumanSandboxTrialQualification.UnavailableText(
            LocalizationTests.English, live.Provider), h.Vm.Status);
        Assert.NotEqual(ready, h.Vm.Status);
        Assert.True(h.Vm.HasError);
        Assert.Equal((duringInventory ? 2 : 1, 0, 0, 0),
            (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls,
                h.Manager.OrdinaryCreateCalls));
        Assert.Null(h.Manager.CreateApproval);
        Assert.Null(h.Manager.ExecuteApproval);
        Assert.Null(h.Vm.Sandbox);
        Assert.Null(h.Vm.Result);
        Assert.False(h.Vm.IsBusy);
        Assert.False(h.Vm.CanRun);
        Assert.False(h.Vm.CanStop);
        Assert.False(h.Vm.RunCommand.CanExecute(null));
    }

    [Theory, InlineData(null), InlineData("discovering")]
    public async Task AvailabilityHeldOrRestoredThroughInventoryRunsTheSelectedImageOnce(string? loss)
    {
        var live = new LiveAvailability();
        var h = Harness.Create(live.Provider, gateInventory: true);
        h.Vm.SelectedImage = Image();
        var run = h.Vm.RunAsync(CancellationToken.None);
        var gate = h.Gate!;
        await Task.WhenAny(gate.Entered.Task, run).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(run.IsCompleted);
        Assert.True(h.Vm.IsBusy);
        if (loss is not null)
        {
            live.Lose(loss);
            Assert.False(h.Vm.IsAvailable);
            live.Heal();
        }
        gate.Release.TrySetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("registry.example/pod:latest",
            Assert.Single(h.Confirmation.Proposals).Config.Image);
        Assert.Equal((2, 1, 1), (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls));
        var create = h.Manager.CreateApproval;
        Assert.NotNull(create);
        Assert.Equal("registry.example/pod:latest", create.Config.Image);
        Assert.True(create.IsConsumed);
        var execute = h.Manager.ExecuteApproval;
        Assert.NotNull(execute);
        Assert.True(execute.IsConsumed);
        Assert.False(h.Vm.HasError);
        var result = h.Vm.Result;
        Assert.NotNull(result);
        Assert.Equal(HumanSandboxTrialText.Result(LocalizationTests.English, result), h.Vm.Status);
    }

    [Theory]
    [InlineData("decline-consent")]
    [InlineData("cancel-consent")]
    [InlineData("busy-inventory")]
    [InlineData("cancel-inventory")]
    public async Task DeclineCancellationAndBusyOutrankAvailabilityLossAfterConsent(string point)
    {
        var live = new LiveAvailability();
        var duringInventory = point.EndsWith("-inventory", StringComparison.Ordinal);
        var h = Harness.Create(live.Provider, gateInventory: duringInventory);
        h.Vm.SelectedImage = Image();
        h.Confirmation.HonorsCancellation = false;
        using var cts = new CancellationTokenSource();
        if (!duringInventory)
        {
            h.Confirmation.OnConfirm = () =>
            {
                live.Lose("discovering");
                if (point == "decline-consent") h.Confirmation.Result = false;
                else cts.Cancel();
            };
        }
        // Another holder appears while the review is open, so only the read after the confirmation sees it.
        if (point == "busy-inventory")
            h.Manager.OnList = call =>
            {
                if (call == 2)
                    h.Manager.Snapshot.Add(Instance(SandboxState.Running));
            };

        var run = h.Vm.RunAsync(cts.Token);
        if (duringInventory)
        {
            var gate = h.Gate!;
            await Task.WhenAny(gate.Entered.Task, run).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(run.IsCompleted);
            live.Lose("discovering");
            if (point == "cancel-inventory") cts.Cancel();
            gate.Release.TrySetResult();
        }
        if (point.StartsWith("cancel-", StringComparison.Ordinal))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                run.WaitAsync(TimeSpan.FromSeconds(5)));
        else
            await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("registry.example/pod:latest",
            Assert.Single(h.Confirmation.Proposals).Config.Image);
        Assert.False(h.Vm.IsAvailable);
        if (point == "decline-consent")
            Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialCanceled"), h.Vm.Status);
        else if (point == "busy-inventory")
            Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialBusy"), h.Vm.Status);
        else
            Assert.Equal(HumanSandboxTrialText.Canceled(
                LocalizationTests.English, false, false, false), h.Vm.Status);
        Assert.Equal(point == "busy-inventory", h.Vm.HasError);
        Assert.Equal((duringInventory ? 2 : 1, 0, 0, 0),
            (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls,
                h.Manager.OrdinaryCreateCalls));
        Assert.Null(h.Manager.CreateApproval);
        Assert.Null(h.Manager.ExecuteApproval);
        Assert.False(h.Vm.IsBusy);
    }

    [Fact]
    public async Task PostConsentRefusalIsRetainedUnstoppableAndNotRewrittenByRequalification()
    {
        var live = new LiveAvailability();
        var h = Harness.Create(live.Provider);
        h.Vm.SelectedImage = Image();
        var ready = h.Vm.Status;
        (string Status, bool HasError) duringConsent = default;
        h.Confirmation.OnConfirm = () =>
        {
            live.Lose("discovering");
            duringConsent = (h.Vm.Status, h.Vm.HasError);
        };
        var retained = new HumanSandboxTrialResultState();

        var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            h.Vm, "registry.example/pod:latest", retained, () => false,
            (_, _) => Task.FromResult(true), CancellationToken.None);
        var expected = HumanSandboxTrialQualification.UnavailableText(
            LocalizationTests.English, live.Provider);
        var refusal = (h.Vm.Status, h.Vm.HasError);
        live.Heal();

        Assert.Equal(HumanSandboxTrialLaunchOutcome.Presented, outcome);
        Assert.Equal((ready, false), duringConsent);
        Assert.Equal((expected, true), refusal);
        Assert.True(retained.HasTrial);
        Assert.False(retained.CanStop);
        Assert.Equal("registry.example/pod:latest",
            Assert.Single(h.Confirmation.Proposals).Config.Image);
        Assert.Equal((1, 0, 0),
            (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls));
        Assert.Null(h.Manager.CreateApproval);
        Assert.Null(h.Manager.ExecuteApproval);
        Assert.True(h.Vm.IsAvailable);
        Assert.True(h.Vm.CanRun);
        Assert.Equal(refusal, (h.Vm.Status, h.Vm.HasError));
    }

    [Fact]
    public async Task AvailabilityRestoredBeforeConsentReturnsRunsThroughTheFlow()
    {
        var live = new LiveAvailability();
        var h = Harness.Create(live.Provider);
        h.Vm.SelectedImage = Image();
        h.Confirmation.OnConfirm = () =>
        {
            live.Lose("discovering");
            live.Heal();
        };
        var retained = new HumanSandboxTrialResultState();

        var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            h.Vm, "registry.example/pod:latest", retained, () => false,
            (_, _) => Task.FromResult(true), CancellationToken.None);

        Assert.Equal(HumanSandboxTrialLaunchOutcome.Presented, outcome);
        Assert.Equal("registry.example/pod:latest",
            Assert.Single(h.Confirmation.Proposals).Config.Image);
        Assert.Equal((2, 1, 1),
            (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls));
        var create = h.Manager.CreateApproval;
        Assert.NotNull(create);
        Assert.Equal("registry.example/pod:latest", create.Config.Image);
        Assert.False(h.Vm.HasError);
        Assert.True(retained.HasTrial);
        Assert.True(retained.CanStop);
    }

    [Fact]
    public async Task IdOnlyImageIsRejectedWithoutConfirmationOrManagerReads()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = new(localId, "", "<none>", []);

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Contains("local image ID", h.Vm.Status, StringComparison.Ordinal);
        Assert.True(h.Vm.HasError);
        Assert.Empty(h.Confirmation.Proposals);
        Assert.Equal(0, h.Manager.ListCalls);
        Assert.Equal(0, h.Manager.CreateCalls);
    }

    [Fact]
    public void MissingHumanRouteReportsCapabilityWithoutInventory()
    {
        var manager = new OrdinaryManager();
        var consent = StopConsent(manager);
        var vm = new HumanSandboxTrialViewModel(
            manager, consent, LocalizationTests.English, PodWinChannelCapabilities.Direct);

        Assert.False(vm.CanRun);
        Assert.Contains("explicit human admission route", vm.Status, StringComparison.Ordinal);
        Assert.Equal(0, manager.ListCalls);
    }

    [Fact]
    public async Task MissingConfirmationReportsUnavailableRatherThanDecline()
    {
        var manager = new FakeManager();
        var vm = new HumanSandboxTrialViewModel(manager, StopConsent(manager),
            LocalizationTests.English, PodWinChannelCapabilities.Direct);
        vm.SelectedImage = Image();

        Assert.False(vm.IsAvailable);
        Assert.Contains("specific human trial confirmation is unavailable", vm.Status,
            StringComparison.Ordinal);
        await vm.RunAsync(CancellationToken.None);

        Assert.Contains("specific human trial confirmation is unavailable", vm.Status,
            StringComparison.Ordinal);
        Assert.DoesNotContain("trial was canceled", vm.Status, StringComparison.Ordinal);
        Assert.Equal(0, manager.ListCalls);
        Assert.True(vm.HasError);
    }

    [Fact]
    public void RepositoryDigestIsPreferredAndMismatchedInspectIsIgnored()
    {
        var digestInspect = Inspect(localId, [digest]);
        var mismatchedInspect = Inspect("sha256:" + new string('c', 64), [digest]);
        var bareDigestInspect = Inspect(localId,
            ["sha256:" + new string('d', 64)]);
        var preferred = HumanSandboxTrialImage.From(
            new ImageSummary(localId, "registry.example/pod", "latest", "1 B"), digestInspect);
        var ignored = HumanSandboxTrialImage.From(
            new ImageSummary(localId, "registry.example/pod", "latest", "1 B"), mismatchedInspect);
        var bareDigest = HumanSandboxTrialImage.From(
            new ImageSummary(localId, "registry.example/pod", "latest", "1 B"), bareDigestInspect);

        Assert.True(preferred.TrySelectReference(out var preferredReference));
        Assert.Equal(digest, preferredReference);
        Assert.True(ignored.TrySelectReference(out var ignoredReference));
        Assert.Equal("registry.example/pod:latest", ignoredReference);
        Assert.True(bareDigest.TrySelectReference(out var bareDigestReference));
        Assert.Equal("registry.example/pod:latest", bareDigestReference);
    }

    [Fact]
    public async Task ConfirmationDeclineAndPreCreateCancellationDispatchNothing()
    {
        var declined = Harness.Create();
        declined.Confirmation.Result = false;
        declined.Vm.SelectedImage = Image();

        await declined.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(1, declined.Manager.ListCalls);
        Assert.Equal(0, declined.Manager.CreateCalls);
        Assert.Equal("The sandbox trial was canceled. Nothing was created or run.",
            declined.Vm.Status);

        using var cancellation = new CancellationTokenSource();
        var canceled = Harness.Create();
        canceled.Confirmation.OnConfirm = () => cancellation.Cancel();
        canceled.Vm.SelectedImage = Image();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => canceled.Vm.RunAsync(cancellation.Token));

        Assert.Equal(1, canceled.Manager.ListCalls);
        Assert.Equal(0, canceled.Manager.CreateCalls);
        Assert.Contains("before creation", canceled.Vm.Status, StringComparison.Ordinal);

        declined.Manager.CreateError = new IOException("Synthetic first-run failure");
        declined.Confirmation.Result = true;
        await declined.Vm.RunAsync(CancellationToken.None);
        Assert.True(declined.Vm.HasError);
        declined.Confirmation.Result = false;
        await declined.Vm.RunAsync(CancellationToken.None);
        Assert.False(declined.Vm.HasError);

        canceled.Manager.CreateError = new IOException("Synthetic first-run failure");
        canceled.Confirmation.OnConfirm = null;
        await canceled.Vm.RunAsync(CancellationToken.None);
        Assert.True(canceled.Vm.HasError);
        using var postErrorCancellation = new CancellationTokenSource();
        canceled.Confirmation.OnConfirm = () => postErrorCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => canceled.Vm.RunAsync(postErrorCancellation.Token));
        Assert.False(canceled.Vm.HasError);
    }

    [Fact]
    public async Task BusyIsObservableDuringConfirmationAndCommandsCannotExecuteAgain()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.OnConfirmAsync = async token =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
        };
        var changed = 0;
        h.Vm.RunCommand.CanExecuteChanged += (_, _) => changed++;

        var operation = h.Vm.RunAsync(CancellationToken.None);
        await entered.Task;
        Assert.True(h.Vm.IsBusy);
        Assert.False(h.Vm.RunCommand.CanExecute(null));
        // The slot was read before the review. Nothing more is read or created while the review is open.
        Assert.Equal(1, h.Manager.ListCalls);
        Assert.Equal(0, h.Manager.CreateCalls);
        release.TrySetResult();
        await operation;

        Assert.False(h.Vm.IsBusy);
        Assert.False(h.Vm.RunCommand.CanExecute(null));
        Assert.True(changed >= 2);
    }

    [Fact]
    public async Task LiveOwnedSandboxBlocksRerunButLeavesStopReachable()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        var sandbox = h.Vm.Sandbox;

        Assert.False(h.Vm.CanRun);
        Assert.True(h.Vm.CanStop);
        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Same(sandbox, h.Vm.Sandbox);
        Assert.Single(h.Confirmation.Proposals);
        Assert.Equal(1, h.Manager.CreateCalls);
        Assert.True(h.Vm.StopCommand.CanExecute(null));
    }

    [Fact]
    public async Task AvailabilityAndCommandPropertiesNotifyFromTheirInputs()
    {
        var manager = new FakeManager();
        var vm = new HumanSandboxTrialViewModel(manager, StopConsent(manager),
            LocalizationTests.English, PodWinChannelCapabilities.Direct,
            availability: FakeQualifiedHumanSandboxTrialAvailability.Instance);
        var changed = new List<string>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName!);

        vm.AttachConfirmation(new Confirmation());
        vm.SelectedImage = Image();
        var run = vm.RunAsync(CancellationToken.None);
        await run;

        Assert.Contains(nameof(vm.IsAvailable), changed);
        Assert.Contains(nameof(vm.CanRun), changed);
        Assert.Contains(nameof(vm.CanStop), changed);
    }

    [Fact]
    public async Task AttachingConfirmationReplacesStaleUnavailableStatus()
    {
        var manager = new FakeManager();
        var vm = new HumanSandboxTrialViewModel(manager, StopConsent(manager),
            LocalizationTests.English, PodWinChannelCapabilities.Direct,
            availability: FakeQualifiedHumanSandboxTrialAvailability.Instance);
        vm.SelectedImage = Image();

        Assert.Contains("specific human trial confirmation is unavailable",
            vm.Status, StringComparison.Ordinal);
        await vm.RunAsync(CancellationToken.None);
        Assert.True(vm.HasError);

        vm.AttachConfirmation(new Confirmation());

        Assert.Equal("Ready to run the bounded sandbox trial.", vm.Status);
        Assert.False(vm.HasError);
        Assert.True(vm.IsAvailable);
    }

    [Fact]
    public async Task UnavailableConfirmationServiceIsNotReportedAsUserDecline()
    {
        var h = Harness.Create();
        h.Confirmation.Thrown = new SandboxCapabilityUnavailableException(
            "Synthetic missing confirmation window");
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(1, h.Manager.ListCalls);
        Assert.Equal(0, h.Manager.CreateCalls);
        Assert.True(h.Vm.HasError);
        Assert.Contains("specific human trial confirmation is unavailable", h.Vm.Status,
            StringComparison.Ordinal);
        Assert.DoesNotContain("trial was canceled", h.Vm.Status, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RuntimeCapabilityUnavailableRemainsARuntimeFailure(bool duringCreate)
    {
        var h = Harness.Create();
        var error = new SandboxCapabilityUnavailableException("Synthetic runtime capability");
        if (duringCreate)
            h.Manager.CreateError = error;
        else
            h.Manager.ExecuteError = error;
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.True(h.Vm.HasError);
        Assert.Contains("required runtime or network-enforcement capability is not qualified",
            h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("specific human trial confirmation is unavailable",
            h.Vm.Status, StringComparison.Ordinal);
        Assert.Equal(duringCreate ? 0 : 1, h.Manager.ExecuteCalls);
    }

    [Fact]
    public async Task AttachAfterSuccessfulResultKeepsResultStatus()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        var status = h.Vm.Status;

        h.Vm.AttachConfirmation(new Confirmation());

        Assert.Equal(status, h.Vm.Status);
        Assert.NotNull(h.Vm.Result);
        Assert.False(h.Vm.HasError);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AttachAfterDispatchedErrorKeepsStatusAndError(bool ttl)
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        if (ttl)
        {
            h.Manager.OnExecute = () => h.Manager.Snapshot.Clear();
            h.Manager.ExecuteError = new SandboxTtlExpiredException("Synthetic expired handle");
        }
        else
        {
            h.Manager.ExecuteError = new SandboxNotFoundException(returnedSandboxId);
        }
        await h.Vm.RunAsync(CancellationToken.None);
        var status = h.Vm.Status;

        h.Vm.AttachConfirmation(new Confirmation());

        Assert.Equal(status, h.Vm.Status);
        Assert.True(h.Vm.HasError);
    }

    [Fact]
    public async Task BusyHandlerRaisesCanStopNotification()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Confirmation.OnConfirmAsync = async token =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
        };
        var notifications = new List<string>();
        h.Vm.PropertyChanged += (_, args) => notifications.Add(args.PropertyName!);

        var run = h.Vm.RunAsync(CancellationToken.None);
        await entered.Task;
        Assert.Contains(nameof(h.Vm.CanStop), notifications);
        release.TrySetResult();
        await run;
    }

    [Fact]
    public void SandboxHandlerRaisesCanRunNotification()
    {
        var h = Harness.Create();
        var notifications = new List<string>();
        h.Vm.PropertyChanged += (_, args) => notifications.Add(args.PropertyName!);

        SetSandboxForHandlerTest(h.Vm, Instance(SandboxState.Running));

        Assert.Contains(nameof(h.Vm.CanRun), notifications);
    }

    [Fact]
    public void SandboxHandlerNotifiesRunCommand()
    {
        var h = Harness.Create();
        var changed = 0;
        h.Vm.RunCommand.CanExecuteChanged += (_, _) => changed++;

        SetSandboxForHandlerTest(h.Vm, Instance(SandboxState.Running));

        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task CachedFreeSlotDoesNotHideAuthoritativeBusyFailure()
    {
        var h = Harness.Create();
        h.Manager.CreateError = new SandboxBusyException("Synthetic retained cleanup");
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        // Once before the review and once after the confirmation: both found the slot free, and the create refused anyway.
        Assert.Equal(2, h.Manager.ListCalls);
        Assert.True(h.Vm.HasError);
        Assert.Contains("single sandbox slot", h.Vm.Status, StringComparison.Ordinal);
        Assert.Equal(1, h.Manager.CreateCalls);
        Assert.Equal(0, h.Manager.ExecuteCalls);
        Assert.Null(h.Vm.Result);
    }

    // A holder that is not a trial's sandbox, such as an agent's, can end, so "try again later" is true for it, in every state.
    // Nobody is asked to confirm a trial that cannot start: the slot is read before the review.
    [Theory]
    [InlineData(SandboxState.Running)]
    [InlineData(SandboxState.Stopping)]
    [InlineData(SandboxState.Stopped)]
    [InlineData(SandboxState.Unknown)]
    public async Task ASandboxThatNoTrialCreatedKeepsTheBusyTextAndIsReadBeforeTheReview(SandboxState state)
    {
        var h = Harness.Create();
        h.Manager.Snapshot.Add(Instance(state));
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialBusy"), h.Vm.Status);
        Assert.Contains("single sandbox slot", h.Vm.Status, StringComparison.Ordinal);
        Assert.True(h.Vm.HasError);
        Assert.Empty(h.Confirmation.Proposals);
        Assert.Equal((1, 0, 0), (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls));
        Assert.Null(h.Vm.Sandbox);
    }

    // The sandbox of an earlier trial of this launch in a state that is not "stopped" keeps the slot until PodWin closes: PodWin
    // can't tell that nothing uses it, so it does not let go of it, and waiting does not help. The text says what to do and the
    // person is not asked to confirm anything first.
    [Theory]
    [InlineData(SandboxState.Unknown)]
    [InlineData(SandboxState.Destroyed)]
    public async Task TheSandboxOfAnEarlierTrialThatIsNeitherRunningNorStoppedHoldsTheSlotAndTheTextSaysSoBeforeTheReview(
        SandboxState state)
    {
        var memory = new HumanSandboxTrialMemory();
        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        var h = Harness.Create(memory);
        h.Manager.Snapshot.Add(Instance(state, returnedSandboxId));
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialSlotHeld"), h.Vm.Status);
        // Closing PodWin is the only way out that the text gives, so the text has to say it.
        Assert.Contains("Close PodWin to release it, then start the trial again.", h.Vm.Status, StringComparison.Ordinal);
        Assert.True(h.Vm.HasError);
        Assert.Empty(h.Confirmation.Proposals);
        Assert.Equal((1, 0, 0), (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls));
        Assert.Null(h.Vm.Sandbox);
    }

    // A trial's sandbox that still runs is the person's to stop, so the text sends them to Stop and not to a wait.
    [Fact]
    public async Task TheSandboxOfAnEarlierTrialThatRunsSendsThePersonToStopBeforeTheReview()
    {
        var memory = new HumanSandboxTrialMemory();
        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        var h = Harness.Create(memory);
        h.Manager.Snapshot.Add(Instance(SandboxState.Running, returnedSandboxId));
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(LocalizationTests.English.GetString("ImagesTrialResultStillLive"), h.Vm.Status);
        Assert.True(h.Vm.HasError);
        Assert.Empty(h.Confirmation.Proposals);
        Assert.Equal(0, h.Manager.CreateCalls);
    }

    // The registry does not say who made a sandbox, so a list that holds anything besides the trial's sandbox is not the trial's.
    [Fact]
    public async Task ATrialSandboxBesideAnotherSandboxKeepsTheBusyText()
    {
        var memory = new HumanSandboxTrialMemory();
        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        var h = Harness.Create(memory);
        h.Manager.Snapshot.Add(Instance(SandboxState.Stopped, returnedSandboxId));
        h.Manager.Snapshot.Add(Instance(SandboxState.Running));
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialBusy"), h.Vm.Status);
        Assert.Empty(h.Confirmation.Proposals);
    }

    // A stop that was requested and not confirmed leaves the sandbox Stopping. The review of the next trial
    // names that sandbox as the one that closes first, and nothing is let go of until the person confirms that review: declining
    // it leaves the sandbox where it is, and the next review names it again.
    [Fact]
    public async Task AfterAnUnconfirmedStopTheReviewOfASecondTrialNamesTheStoppedSandboxAndDecliningLetsGoOfNothing()
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Manager.KillState = SandboxState.Stopping;
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        await first.Vm.StopAsync(CancellationToken.None);
        Assert.Equal(SandboxState.Stopping, first.Manager.Snapshot.Single().State);
        Assert.Contains("not been confirmed", first.Vm.Status, StringComparison.Ordinal);
        // What was observed is kept, so the result of the first trial no longer says that it runs.
        Assert.Equal(SandboxState.Stopping, first.Vm.Sandbox!.State);
        Assert.False(first.Vm.IsSandboxRunning);
        var earlier = memory.Sandbox;

        var second = Harness.Create(memory, first.Manager);
        second.Vm.SelectedImage = Image();
        second.Confirmation.Result = false;
        await second.Vm.RunAsync(CancellationToken.None);

        var proposal = Assert.Single(second.Confirmation.Proposals);
        Assert.Same(earlier, proposal.Closes);
        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialCanceled"), second.Vm.Status);
        Assert.False(second.Vm.HasError);
        Assert.Equal(0, first.Manager.ReleaseCalls);
        Assert.Equal(["create", "execute", "kill"], first.Manager.Calls);
        Assert.Equal(returnedSandboxId, first.Manager.Snapshot.Single().Id);
        Assert.Same(earlier, memory.Sandbox);

        // Canceling the review is no different, and the next review names the same sandbox.
        var third = Harness.Create(memory, first.Manager);
        third.Vm.SelectedImage = Image();
        third.Confirmation.Result = false;
        await third.Vm.RunAsync(CancellationToken.None);
        Assert.Same(earlier, Assert.Single(third.Confirmation.Proposals).Closes);
        Assert.Equal(0, first.Manager.ReleaseCalls);
    }

    // The review says what closes before the person confirms: a last field, after the eight of every review, in every choice, as each
    // choice is a whole proposal. It gives the short ID that the list of retained sandbox data shows, and where the storage stays.
    [Fact]
    public async Task EveryChoiceOfTheReviewNamesTheStoppedSandboxThatClosesFirstInItsLastField()
    {
        var memory = new HumanSandboxTrialMemory();
        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        var h = Harness.Create(memory);
        h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, returnedSandboxId));
        h.Vm.SelectedImage = Image();
        h.Confirmation.Result = false;

        await h.Vm.RunAsync(CancellationToken.None);

        var proposal = Assert.Single(h.Confirmation.Proposals);
        Assert.Equal(SandboxTrialProbes.All.Length, proposal.Choices.Length);
        foreach (var choice in proposal.Choices)
        {
            Assert.Same(proposal.Closes, choice.Closes);
            Assert.Equal(10, choice.Confirmation.Fields.Length);
            var last = choice.Confirmation.Fields[^1];
            Assert.Equal("Closes first", last.Label);
            Assert.Equal("Stopped sandbox abcdefab. Its storage stays on this PC. You can remove it under " +
                "Agent Sandboxes > Retained sandbox data.", last.Value);
            Assert.False(last.Monospace);
            // The nine fields before it are the ones of every review, in their places.
            Assert.Equal(
                HumanSandboxTrialText.Consent(LocalizationTests.English, choice.Config, choice.Argv).Fields.ToArray(),
                choice.Confirmation.Fields.Take(9).ToArray());
        }
    }

    // A confirmed review lets go of the stopped sandbox, so the slot is free, and only then creates the new one. The trial of a
    // person's launch remembers the new sandbox, and the old one is no longer anybody's to close.
    [Fact]
    public async Task AConfirmedReviewLetsGoOfTheStoppedSandboxBeforeTheNewOneIsCreatedAndRemembersTheNewOne()
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        await first.Vm.StopAsync(CancellationToken.None);
        var earlier = memory.Sandbox!;
        var newerId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        first.Manager.ReturnedId = newerId;

        var second = Harness.Create(memory, first.Manager);
        second.Vm.SelectedImage = Image();
        await second.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(["create", "execute", "kill", "release", "create", "execute"], first.Manager.Calls);
        var release = first.Manager.ReleaseApproval!;
        Assert.Equal(SandboxOperation.Release, release.Operation);
        Assert.Equal(returnedSandboxId, release.Id);
        Assert.Same(earlier.Config, release.Config);
        Assert.True(release.IsConsumed);
        Assert.False(second.Vm.HasError);
        Assert.Equal(newerId, second.Vm.Sandbox!.Id);
        Assert.Equal(newerId, memory.Sandbox!.Id);
        Assert.Equal(newerId, first.Manager.Snapshot.Single().Id);
        Assert.Equal(HumanSandboxTrialText.Result(LocalizationTests.English, second.Vm.Result!, SandboxTrialProbes.Default),
            second.Vm.Status);
    }

    // The same holds for a stop that was confirmed, and for a second trial of the same view model.
    [Fact]
    public async Task AfterAConfirmedStopASecondTrialOfTheSameViewModelClosesTheStoppedSandboxFirst()
    {
        var h = Harness.Create();
        h.Manager.KillState = SandboxState.Stopped;
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        await h.Vm.StopAsync(CancellationToken.None);
        Assert.Equal(SandboxState.Stopped, h.Vm.Sandbox!.State);
        Assert.True(h.Vm.CanRun);
        var newerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
        h.Manager.ReturnedId = newerId;

        await h.Vm.RunAsync(CancellationToken.None);

        // The first review had nothing to close, and the second names the sandbox of the first trial.
        Assert.Equal(2, h.Confirmation.Proposals.Count);
        Assert.Null(h.Confirmation.Proposals[0].Closes);
        Assert.Equal(returnedSandboxId, h.Confirmation.Proposals[1].Closes!.Id);
        Assert.Equal(["create", "execute", "kill", "release", "create", "execute"], h.Manager.Calls);
        Assert.False(h.Vm.HasError);
        Assert.Equal(newerId, h.Vm.Sandbox!.Id);
    }

    // PodWin could not let go of the stopped sandbox, so it still holds the slot: the new trial does not start, nothing is created,
    // and the text says why without any detail of the failure. The sandbox stays remembered, so a later trial tries again.
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(SandboxBusyException))]
    [InlineData(typeof(SandboxCapabilityUnavailableException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task WhenTheStoppedSandboxCannotBeLetGoOfTheNewTrialDoesNotStartAndASecondTryReleasesIt(Type errorType)
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        await first.Vm.StopAsync(CancellationToken.None);
        var earlier = memory.Sandbox;
        first.Manager.ReleaseError = (Exception)Activator.CreateInstance(errorType, "Sensitive synthetic detail")!;

        var second = Harness.Create(memory, first.Manager);
        second.Vm.SelectedImage = Image();
        await second.Vm.RunAsync(CancellationToken.None);

        var english = LocalizationTests.English;
        Assert.Equal(english.GetString("HumanSandboxTrialReleaseFailed") + " " + english.GetString("HumanSandboxTrialSlotHeld"),
            second.Vm.Status);
        Assert.True(second.Vm.HasError);
        Assert.DoesNotContain("Sensitive synthetic detail", second.Vm.Status, StringComparison.Ordinal);
        Assert.Equal(["create", "execute", "kill", "release"], first.Manager.Calls);
        Assert.Null(second.Vm.Sandbox);
        Assert.Null(second.Vm.Result);
        Assert.False(second.Vm.CanStop);
        Assert.False(second.Vm.IsBusy);
        Assert.Same(earlier, memory.Sandbox);
        Assert.Equal(returnedSandboxId, first.Manager.Snapshot.Single().Id);

        first.Manager.ReleaseError = null;
        var third = Harness.Create(memory, first.Manager);
        third.Vm.SelectedImage = Image();
        await third.Vm.RunAsync(CancellationToken.None);

        Assert.False(third.Vm.HasError);
        Assert.Equal(["create", "execute", "kill", "release", "release", "create", "execute"], first.Manager.Calls);
    }

    // A sandbox that the manager no longer knows was let go of already, so the trial goes on.
    [Fact]
    public async Task AStoppedSandboxThatTheManagerNoLongerKnowsIsLetGoOfAlreadyAndTheTrialGoesOn()
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        await first.Vm.StopAsync(CancellationToken.None);
        first.Manager.ReleaseError = new SandboxNotFoundException(returnedSandboxId);
        first.Manager.ReturnedId = Guid.Parse("44444444-4444-4444-8444-444444444444");

        var second = Harness.Create(memory, first.Manager);
        second.Vm.SelectedImage = Image();
        await second.Vm.RunAsync(CancellationToken.None);

        Assert.False(second.Vm.HasError);
        Assert.Equal(["create", "execute", "kill", "release", "create", "execute"], first.Manager.Calls);
        Assert.Equal(first.Manager.ReturnedId, memory.Sandbox!.Id);
    }

    // The sandbox that was let go of is no longer the launch's to name, even when the new trial then fails to create its own: a later
    // trial finds nothing remembered and the registry lists nothing.
    [Fact]
    public async Task AfterTheStoppedSandboxWasLetGoOfTheLaunchForgetsItEvenWhenTheNewCreateFails()
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        await first.Vm.StopAsync(CancellationToken.None);
        first.Manager.CreateError = new IOException("Synthetic create failure");

        var second = Harness.Create(memory, first.Manager);
        second.Vm.SelectedImage = Image();
        await second.Vm.RunAsync(CancellationToken.None);

        Assert.True(second.Vm.HasError);
        Assert.Equal(["create", "execute", "kill", "release", "create"], first.Manager.Calls);
        Assert.Null(memory.Sandbox);
        Assert.Empty(first.Manager.Snapshot);
    }

    // Canceling while PodWin lets go of the sandbox is a cancellation of the whole trial: nothing new is created, and the sandbox
    // stays remembered, as nothing says that it was let go of.
    [Fact]
    public async Task CancellationWhileTheStoppedSandboxIsLetGoOfCreatesNothingAndKeepsItRemembered()
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        await first.Vm.StopAsync(CancellationToken.None);
        var earlier = memory.Sandbox;
        first.Manager.ReleaseError = new OperationCanceledException();

        var second = Harness.Create(memory, first.Manager);
        second.Vm.SelectedImage = Image();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.Vm.RunAsync(CancellationToken.None));

        Assert.Equal(HumanSandboxTrialText.Canceled(LocalizationTests.English, false, false, false), second.Vm.Status);
        Assert.Equal(["create", "execute", "kill", "release"], first.Manager.Calls);
        Assert.Same(earlier, memory.Sandbox);
        Assert.False(second.Vm.IsBusy);
    }

    // The review named one sandbox, and the person agreed to let go of that one. If the holder of the slot is another one, or a
    // sandbox appeared that the review did not name, or the sandbox runs again, nothing is let go of and nothing is created.
    [Theory]
    [InlineData("a-sandbox-appears")]
    [InlineData("another-sandbox")]
    [InlineData("runs-again")]
    public async Task AHolderThatTheReviewDidNotNameIsNeverLetGoOf(string change)
    {
        var memory = new HumanSandboxTrialMemory();
        var other = Guid.Parse("55555555-5555-4555-8555-555555555555");
        var h = Harness.Create(memory);
        h.Vm.SelectedImage = Image();
        if (change != "a-sandbox-appears")
        {
            memory.RememberSandbox(returnedSandboxId, TrialConfig());
            h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, returnedSandboxId));
        }
        h.Confirmation.OnConfirm = () =>
        {
            switch (change)
            {
                case "a-sandbox-appears":
                    memory.RememberSandbox(other, TrialConfig());
                    h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, other));
                    break;
                case "another-sandbox":
                    memory.RememberSandbox(other, TrialConfig());
                    h.Manager.Snapshot.Clear();
                    h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, other));
                    break;
                default:
                    h.Manager.Snapshot.Clear();
                    h.Manager.Snapshot.Add(Instance(SandboxState.Running, returnedSandboxId));
                    break;
            }
        };

        await h.Vm.RunAsync(CancellationToken.None);

        var expected = change == "runs-again" ? "ImagesTrialResultStillLive" : "HumanSandboxTrialSlotHeld";
        Assert.Equal(LocalizationTests.English.GetString(expected), h.Vm.Status);
        Assert.True(h.Vm.HasError);
        Assert.Single(h.Confirmation.Proposals);
        Assert.Empty(h.Manager.Calls);
        Assert.Null(h.Vm.Sandbox);
    }

    // A sandbox that the manager does not list any more after the review leaves the slot free: nothing is let go of, and the
    // trial goes on.
    [Fact]
    public async Task AStoppedSandboxThatIsGoneWhenTheReviewIsConfirmedNeedsNoRelease()
    {
        var memory = new HumanSandboxTrialMemory();
        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        var h = Harness.Create(memory);
        h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, returnedSandboxId));
        h.Vm.SelectedImage = Image();
        h.Confirmation.OnConfirm = () => h.Manager.Snapshot.Clear();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(returnedSandboxId, Assert.Single(h.Confirmation.Proposals).Closes!.Id);
        Assert.Equal(["create", "execute"], h.Manager.Calls);
        Assert.False(h.Vm.HasError);
    }

    // The confirmation does not outlast the qualification of this PC: when that is lost after the review, whether while the review is
    // open or while the registry is read after it, nothing is let go of.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AvailabilityLostAfterTheReviewThatNamedTheStoppedSandboxLetsGoOfNothing(bool duringInventory)
    {
        var live = new LiveAvailability();
        var memory = new HumanSandboxTrialMemory();
        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        var h = Harness.Create(live.Provider, gateInventory: duringInventory, memory: memory);
        h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, returnedSandboxId));
        h.Vm.SelectedImage = Image();
        if (!duringInventory)
            h.Confirmation.OnConfirm = () => live.Lose("discovering");

        var run = h.Vm.RunAsync(CancellationToken.None);
        if (duringInventory)
        {
            var gate = h.Gate!;
            await Task.WhenAny(gate.Entered.Task, run).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(run.IsCompleted);
            live.Lose("discovering");
            gate.Release.TrySetResult();
        }
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(returnedSandboxId, Assert.Single(h.Confirmation.Proposals).Closes!.Id);
        Assert.Equal(HumanSandboxTrialQualification.UnavailableText(LocalizationTests.English, live.Provider), h.Vm.Status);
        Assert.True(h.Vm.HasError);
        Assert.Empty(h.Manager.Calls);
        Assert.Equal(returnedSandboxId, memory.Sandbox!.Id);
        Assert.Equal(returnedSandboxId, h.Manager.Snapshot.Single().Id);
    }

    // Only the sandbox that was let go of is forgotten: a sandbox that a trial has created since stays the one that holds the slot.
    [Fact]
    public void TheLaunchForgetsTheSandboxThatWasLetGoOfAndNoOtherOne()
    {
        var memory = new HumanSandboxTrialMemory();
        var newer = Guid.Parse("66666666-6666-4666-8666-666666666666");
        memory.ForgetSandbox(returnedSandboxId);
        Assert.Null(memory.Sandbox);

        memory.RememberSandbox(returnedSandboxId, TrialConfig());
        memory.ForgetSandbox(newer);
        Assert.Equal(returnedSandboxId, memory.Sandbox!.Id);
        memory.ForgetSandbox(returnedSandboxId);
        Assert.Null(memory.Sandbox);

        memory.RememberSandbox(newer, TrialConfig());
        memory.ForgetSandbox(returnedSandboxId);
        Assert.Equal(newer, memory.Sandbox!.Id);
    }

    // The sandbox of a trial remembers itself for the whole launch as soon as it exists, and a create that failed leaves
    // nothing to remember.
    [Fact]
    public async Task TheLaunchRemembersTheSandboxThatATrialCreatedAndNothingElse()
    {
        var memory = new HumanSandboxTrialMemory();
        var failed = Harness.Create(memory);
        failed.Manager.CreateError = new IOException("Synthetic create failure");
        failed.Vm.SelectedImage = Image();
        await failed.Vm.RunAsync(CancellationToken.None);
        Assert.Null(memory.Sandbox);

        var h = Harness.Create(memory);
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);

        var remembered = Assert.IsType<HumanSandboxTrialSandbox>(memory.Sandbox);
        Assert.Equal(returnedSandboxId, remembered.Id);
        Assert.Same(h.Confirmation.Proposals.Single().Config, remembered.Config);
    }

    // A sandbox stops by itself when its lifetime ends, and nothing tells the view model. Before a person is told that the
    // sandbox of the last trial runs, the registry is read again.
    [Fact]
    public async Task ASandboxThatStoppedByItselfIsNoLongerReportedAsRunning()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        Assert.True(h.Vm.IsSandboxRunning);
        var listed = h.Manager.ListCalls;
        h.Manager.Snapshot.Clear();
        h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, returnedSandboxId));

        await h.Vm.RefreshSandboxAsync(CancellationToken.None);

        Assert.Equal(listed + 1, h.Manager.ListCalls);
        Assert.Equal(SandboxState.Stopping, h.Vm.Sandbox!.State);
        Assert.False(h.Vm.IsSandboxRunning);

        h.Manager.Snapshot.Clear();
        await h.Vm.RefreshSandboxAsync(CancellationToken.None);

        Assert.Null(h.Vm.Sandbox);
        Assert.False(h.Vm.IsSandboxRunning);
        Assert.False(h.Vm.CanStop);

        // Without a sandbox there is nothing to ask.
        listed = h.Manager.ListCalls;
        await h.Vm.RefreshSandboxAsync(CancellationToken.None);
        Assert.Equal(listed, h.Manager.ListCalls);
    }

    [Fact]
    public async Task TheResultThatThePageKeepsAsksTheRegistryAndAStoppingSandboxIsNotRunning()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        var retained = new HumanSandboxTrialResultState();

        // Nothing is kept yet, so there is nothing to ask and nothing runs.
        await retained.RefreshAsync(CancellationToken.None);
        Assert.False(retained.IsRunning);
        Assert.Equal(0, h.Manager.ListCalls);

        await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            h.Vm, "registry.example/pod:latest", retained, () => false,
            (_, _) => Task.FromResult(true), CancellationToken.None);
        Assert.True(retained.IsRunning);
        Assert.True(retained.CanStop);

        h.Manager.Snapshot.Clear();
        h.Manager.Snapshot.Add(Instance(SandboxState.Stopping, returnedSandboxId));
        await retained.RefreshAsync(CancellationToken.None);

        Assert.False(retained.IsRunning);
        Assert.True(retained.CanStop);
    }

    // The registry does not say who made a sandbox, so only the sandbox that the last trial created is a trial's. A list that
    // holds nothing else is one that a person can stop while it runs, and can agree to let go of when it stopped or is stopping.
    [Theory]
    [InlineData(new SandboxState[0], false, HumanSandboxTrialSlotHolder.Nobody)]
    [InlineData(new[] { SandboxState.Running }, true, HumanSandboxTrialSlotHolder.TrialRunning)]
    [InlineData(new[] { SandboxState.Stopping }, true, HumanSandboxTrialSlotHolder.TrialStopped)]
    [InlineData(new[] { SandboxState.Stopped }, true, HumanSandboxTrialSlotHolder.TrialStopped)]
    [InlineData(new[] { SandboxState.Unknown }, true, HumanSandboxTrialSlotHolder.TrialEnded)]
    [InlineData(new[] { SandboxState.Destroyed }, true, HumanSandboxTrialSlotHolder.TrialEnded)]
    [InlineData(new[] { SandboxState.Running }, false, HumanSandboxTrialSlotHolder.Other)]
    [InlineData(new[] { SandboxState.Stopped }, false, HumanSandboxTrialSlotHolder.Other)]
    [InlineData(new[] { SandboxState.Stopped, SandboxState.Running }, true, HumanSandboxTrialSlotHolder.Other)]
    public void OnlyTheSandboxOfTheLastTrialIsTheTrialsAndOnlyAStoppedOneCanBeLetGoOf(
        SandboxState[] states, bool trialsOwn, HumanSandboxTrialSlotHolder expected)
    {
        // The first listed sandbox is the one that the trial created, when the case says so. Any other one is somebody else's.
        var listed = states.Select((state, index) => Instance(
            state, index == 0 && trialsOwn ? returnedSandboxId : Guid.NewGuid())).ToImmutableArray();

        Assert.Equal(expected, HumanSandboxTrialSlot.HolderOf(listed, returnedSandboxId));
    }

    // Every holder but the stopped sandbox of the last trial is a refusal with its own words: a stopped one is no refusal, as the
    // review names it.
    [Theory]
    [InlineData(HumanSandboxTrialSlotHolder.Nobody, null)]
    [InlineData(HumanSandboxTrialSlotHolder.TrialStopped, null)]
    [InlineData(HumanSandboxTrialSlotHolder.TrialRunning, "ImagesTrialResultStillLive")]
    [InlineData(HumanSandboxTrialSlotHolder.TrialEnded, "HumanSandboxTrialSlotHeld")]
    [InlineData(HumanSandboxTrialSlotHolder.Other, "HumanSandboxTrialBusy")]
    public void OnlyAStoppedSandboxOfTheLastTrialAndAFreeSlotAreNoRefusal(
        HumanSandboxTrialSlotHolder holder, string? key) =>
        Assert.Equal(key is null ? null : LocalizationTests.English.GetString(key),
            HumanSandboxTrialText.SlotRefusal(LocalizationTests.English, holder));

    [Fact]
    public void WithoutASandboxThatATrialCreatedEveryListedSandboxIsAnotherHolder()
    {
        Assert.Equal(HumanSandboxTrialSlotHolder.Other,
            HumanSandboxTrialSlot.HolderOf([Instance(SandboxState.Stopped, returnedSandboxId)], null));
        Assert.Equal(HumanSandboxTrialSlotHolder.Nobody, HumanSandboxTrialSlot.HolderOf([], null));
        Assert.Equal(HumanSandboxTrialSlotHolder.Nobody, HumanSandboxTrialSlot.HolderOf(default, returnedSandboxId));
    }

    [Fact]
    public async Task CancellationAfterCreatePreventsExecuteAndExplainsRetainedStorage()
    {
        using var cancellation = new CancellationTokenSource();
        var h = Harness.Create();
        h.Manager.AfterCreate = () => cancellation.Cancel();
        h.Vm.SelectedImage = Image();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Vm.RunAsync(cancellation.Token));

        Assert.Equal(1, h.Manager.CreateCalls);
        Assert.Equal(0, h.Manager.ExecuteCalls);
        Assert.Contains("before the command was dispatched", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationBeforeAdmissionIsCheckedWhenConfirmationIgnoresToken()
    {
        using var cancellation = new CancellationTokenSource();
        var h = Harness.Create();
        h.Confirmation.HonorsCancellation = false;
        h.Confirmation.OnConfirm = cancellation.Cancel;
        h.Vm.SelectedImage = Image();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Vm.RunAsync(cancellation.Token));

        Assert.Equal(1, h.Manager.ListCalls);
        Assert.Equal(0, h.Manager.CreateCalls);
        Assert.Equal(0, h.Manager.ExecuteCalls);
    }

    [Fact]
    public async Task CreateApprovalIdIsNotProofOfACommittedSandbox()
    {
        var h = Harness.Create();
        h.Manager.CreateError = new IOException("Synthetic late create failure");
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.NotNull(h.Manager.CreateApproval!.Id);
        Assert.Null(h.Vm.Sandbox);
        Assert.Null(h.Vm.Result);
        Assert.Contains("unexpected visible failure", h.Vm.Status, StringComparison.Ordinal);
        Assert.False(h.Vm.Status.Contains("completed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CanceledCreateDoesNotProveStorageWasAbsent()
    {
        var h = Harness.Create();
        h.Manager.CreateError = new OperationCanceledException("Synthetic create cancellation");
        h.Vm.SelectedImage = Image();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Vm.RunAsync(CancellationToken.None));

        Assert.NotNull(h.Manager.CreateApproval!.Id);
        Assert.Null(h.Vm.Sandbox);
        Assert.Equal(0, h.Manager.ExecuteCalls);
        Assert.Contains("cannot prove that no partial storage remains", h.Vm.Status,
            StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LateCancellationDoesNotEraseReturnedExecutionResult()
    {
        using var cancellation = new CancellationTokenSource();
        var h = Harness.Create();
        h.Manager.OnExecute = () => cancellation.Cancel();
        h.Manager.ExecutionResult = new(0, "NAME=PodWin", "", false);
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Same(h.Manager.ExecutionResult, h.Vm.Result);
        Assert.False(h.Vm.HasError);
        Assert.Equal("The command completed with exit code 0.", h.Vm.Status);
    }

    [Fact]
    public async Task CanceledExecuteNeverClaimsNothingRan()
    {
        var h = Harness.Create();
        using var cancellation = new CancellationTokenSource();
        h.Manager.OnExecute = () => cancellation.Cancel();
        h.Manager.ExecuteError = new OperationCanceledException(cancellation.Token);
        h.Vm.SelectedImage = Image();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Vm.RunAsync(cancellation.Token));

        Assert.Contains("after dispatch; it may have run", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing was created or run", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonzeroExitAndBoundedOutputAreObservedWithoutFallback()
    {
        var h = Harness.Create();
        h.Manager.ExecutionResult = new(2, "", "cat: read error", true);
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Same(h.Manager.ExecutionResult, h.Vm.Result);
        Assert.Equal(2, h.Vm.Result!.ExitCode);
        Assert.True(h.Vm.HasError);
        Assert.True(h.Vm.Result.OutputTruncated);
        Assert.Equal(1, h.Manager.ExecuteCalls);
        Assert.Equal(["cat", "/etc/os-release"],
            h.Manager.ExecuteApproval!.Argv.ToArray());
        Assert.Contains("observed exit code 2", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("bounded and truncated", h.Vm.Status, StringComparison.Ordinal);
    }

    // The image does not have the program, or its engine could not start it: that is an answer about the image, so it reads as one
    // and is not an error. An image with a shell answers 127 in the words of the shell. An image without one runs the command
    // directly, and its engine records 126 in its own words. Each keeps its exit code and its message for the person to read.
    [Theory]
    [InlineData(SandboxTrialProbeId.LinuxRelease, "cat", 127)]
    [InlineData(SandboxTrialProbeId.KernelAndArchitecture, "uname", 127)]
    [InlineData(SandboxTrialProbeId.CurrentUser, "id", 127)]
    [InlineData(SandboxTrialProbeId.DiskSpace, "df", 127)]
    [InlineData(SandboxTrialProbeId.TopLevelFolders, "ls", 127)]
    [InlineData(SandboxTrialProbeId.LinuxRelease, "cat", 126)]
    [InlineData(SandboxTrialProbeId.KernelAndArchitecture, "uname", 126)]
    [InlineData(SandboxTrialProbeId.CurrentUser, "id", 126)]
    [InlineData(SandboxTrialProbeId.DiskSpace, "df", 126)]
    [InlineData(SandboxTrialProbeId.TopLevelFolders, "ls", 126)]
    public async Task AnImageWithoutTheProgramIsAResultNotAnErrorAndNothingIsRetried(
        SandboxTrialProbeId id, string program, int exitCode)
    {
        var h = Harness.Create();
        h.Manager.ExecutionResult = exitCode == SandboxTrialProbes.ProgramCouldNotStartExitCode
            ? new(exitCode, $"OCI runtime exec failed: exec: \"{program}\": executable file not found\r\n", "", false)
            : new(exitCode, "", $"podwin-command: line 29: exec: {program}: not found\n", false);
        h.Confirmation.Confirmed = offered => offered.Choices.Single(choice => choice.Probe!.Id == id);
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(exitCode == SandboxTrialProbes.ProgramNotFoundExitCode
            ? $"This image doesn't have {program}."
            : $"This image couldn't start {program}. It may not have it.", h.Vm.Status);
        Assert.False(h.Vm.HasError);
        // The exit code and the output stay in the result for the person to read, and the sandbox is still the person's to stop.
        Assert.Equal(exitCode, h.Vm.Result!.ExitCode);
        Assert.Contains("not found", h.Vm.Result.StandardOutput + h.Vm.Result.StandardError, StringComparison.Ordinal);
        Assert.True(h.Vm.CanStop);
        Assert.Equal(1, h.Manager.CreateCalls);
        Assert.Equal(1, h.Manager.ExecuteCalls);
        Assert.Equal(SandboxTrialProbes.Find(id)!.Argv.ToArray(), h.Manager.ExecuteApproval!.Argv.ToArray());
    }

    // Only those two codes are answers about the image. A code next to them is the program's own, so it stays an error that
    // names the code.
    [Theory]
    [InlineData(1)]
    [InlineData(125)]
    [InlineData(128)]
    [InlineData(255)]
    public async Task AnExitCodeNextToTheTwoAnswersAboutTheImageStaysAnError(int exitCode)
    {
        var h = Harness.Create();
        h.Manager.ExecutionResult = new(exitCode, "", "permission denied", false);
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.True(h.Vm.HasError);
        Assert.Contains($"observed exit code {exitCode}", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("This image", h.Vm.Status, StringComparison.Ordinal);
    }

    // Choosing a probe is the first control of the review, and what the review shows is what runs.
    [Theory]
    [InlineData(SandboxTrialProbeId.LinuxRelease, "cat /etc/os-release")]
    [InlineData(SandboxTrialProbeId.KernelAndArchitecture, "uname -a")]
    [InlineData(SandboxTrialProbeId.CurrentUser, "id")]
    [InlineData(SandboxTrialProbeId.DiskSpace, "df -h")]
    [InlineData(SandboxTrialProbeId.TopLevelFolders, "ls -la /")]
    public async Task TheReviewShowsTheExactCommandOfTheProbeThatRuns(SandboxTrialProbeId id, string command)
    {
        var h = Harness.Create();
        HumanSandboxTrialProposal? shown = null;
        h.Confirmation.Confirmed = offered =>
        {
            shown = offered.Choices.Single(choice => choice.Probe!.Id == id);
            return shown;
        };
        h.Vm.SelectedImage = Image(digest: digest);

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(command, shown!.Confirmation.Fields.Single(field => field.Label == "Fixed command").Value);
        Assert.Equal(command, string.Join(' ', h.Manager.ExecuteApproval!.Argv));
        // The same image, the same limits and no network for every probe.
        Assert.Same(shown.Config, h.Manager.CreateApproval!.Config);
        Assert.Equal(digest, shown.Config.Image);
        Assert.Empty(shown.Config.NetworkPolicy.AllowedHosts);
        Assert.Equal((600, 60, 16384, 16384), (shown.Config.Limits.RuntimeTtlSeconds, shown.Config.Limits.CommandTimeoutSeconds,
            shown.Config.Limits.OutputLimitBytes, shown.Config.Limits.CumulativeOutputBudgetBytes));
    }

    [Fact]
    public async Task TheReviewOffersEveryProbeInOrderAndStartsWithTheDefault()
    {
        var h = Harness.Create();
        h.Confirmation.Result = false;
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        var offered = Assert.Single(h.Confirmation.Proposals);
        Assert.Equal(SandboxTrialProbes.All.Select(probe => probe.Id).ToArray(), offered.Choices.Select(choice => choice.Probe!.Id).ToArray());
        Assert.Equal(SandboxTrialProbeId.LinuxRelease, offered.Probe!.Id);
        Assert.Equal(["cat", "/etc/os-release"], offered.Argv.ToArray());
        Assert.Equal(SandboxTrialProbes.All.Length - 1, offered.Alternatives.Length);
        Assert.All(offered.Choices, choice =>
        {
            Assert.Same(offered.Config, choice.Config);
            Assert.Equal(choice.Probe!.Argv.ToArray(), choice.Argv.ToArray());
            Assert.Equal(choice.Probe.Command,
                choice.Confirmation.Fields.Single(field => field.Label == "Fixed command").Value);
            // The review says what PodWin runs, the helper included, and what the workload can't do. Each sentence is a promise.
            Assert.Contains("PodWin runs the command shown here, and a small helper that tracks it.",
                choice.Confirmation.Explanation, StringComparison.Ordinal);
            Assert.Contains("gives the workload no network access", choice.Confirmation.Explanation, StringComparison.Ordinal);
            Assert.Contains("stores output in memory only", choice.Confirmation.Explanation, StringComparison.Ordinal);
            Assert.DoesNotContain("only the command", choice.Confirmation.Explanation, StringComparison.Ordinal);
        });
        Assert.Equal(0, h.Manager.CreateCalls);
    }

    // It keeps the last choice while PodWin runs. A launch that has no memory of it starts with the default again.
    [Fact]
    public async Task TheReviewStartsWithTheProbeThatRanLastAndAnotherLaunchStartsWithTheDefault()
    {
        var memory = new HumanSandboxTrialMemory();
        var first = Harness.Create(memory);
        first.Confirmation.Confirmed = offered => offered.Choices.Single(choice => choice.Probe!.Id == SandboxTrialProbeId.DiskSpace);
        first.Vm.SelectedImage = Image();
        await first.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(SandboxTrialProbeId.DiskSpace, memory.Selected.Id);

        var second = Harness.Create(memory);
        second.Confirmation.Result = false;
        second.Vm.SelectedImage = Image();
        await second.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(SandboxTrialProbeId.DiskSpace, Assert.Single(second.Confirmation.Proposals).Probe!.Id);
        Assert.Equal(["df", "-h"], Assert.Single(second.Confirmation.Proposals).Argv.ToArray());

        var restarted = Harness.Create(new HumanSandboxTrialMemory());
        restarted.Confirmation.Result = false;
        restarted.Vm.SelectedImage = Image();
        await restarted.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(SandboxTrialProbeId.LinuxRelease, Assert.Single(restarted.Confirmation.Proposals).Probe!.Id);
    }

    // The review tells the trial each choice that the person makes, so the next review starts there even after Cancel. A review
    // that is opened and canceled without a choice leaves the memory as it was.
    [Fact]
    public async Task EveryChoiceInAReviewIsRememberedAlsoWhenTheReviewIsCanceled()
    {
        var memory = new HumanSandboxTrialMemory();
        var h = Harness.Create(memory);
        h.Vm.SelectedImage = Image();
        h.Confirmation.Result = false;

        await h.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(SandboxTrialProbeId.LinuxRelease, memory.Selected.Id);

        h.Confirmation.OnConfirm = () => Assert.True(new HumanSandboxTrialReviewChoice(h.Confirmation.Proposals[^1]).TrySelect(3));
        await h.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(SandboxTrialProbeId.DiskSpace, memory.Selected.Id);
        Assert.Equal(0, h.Manager.CreateCalls);
        Assert.Equal(SandboxTrialProbeId.LinuxRelease, h.Confirmation.Proposals[0].Probe!.Id);

        h.Confirmation.OnConfirm = null;
        await h.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(SandboxTrialProbeId.DiskSpace, h.Confirmation.Proposals[^1].Probe!.Id);
        Assert.Equal(["df", "-h"], h.Confirmation.Proposals[^1].Argv.ToArray());
    }

    // The trial remembers the probe that is about to run. Another sandbox operation holds the slot, so nothing starts and the
    // probe that was not run is not remembered.
    [Fact]
    public async Task TheTrialRemembersTheProbeThatRanAndARefusedTrialRemembersNothing()
    {
        var memory = new HumanSandboxTrialMemory();
        memory.Remember(SandboxTrialProbes.Find(SandboxTrialProbeId.CurrentUser)!);
        var h = Harness.Create(memory);
        h.Vm.SelectedImage = Image();
        h.Manager.Snapshot.Add(Instance(SandboxState.Running));
        h.Confirmation.Confirmed = offered => offered.Choices.Single(choice => choice.Probe!.Id == SandboxTrialProbeId.DiskSpace);

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(SandboxTrialProbeId.CurrentUser, memory.Selected.Id);
        Assert.Equal(0, h.Manager.CreateCalls);

        h.Manager.Snapshot.Clear();
        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Equal(SandboxTrialProbeId.DiskSpace, memory.Selected.Id);
        Assert.Equal(1, h.Manager.CreateCalls);
    }

    // Nothing that is not a probe of this trial can run: not a proposal that another run made, and not an argument list that
    // is not one of the fixed lists, even when the review offered it.
    [Fact]
    public async Task OnlyAProposalOfThisTrialWithAFixedListCanRunAndAnythingElseDispatchesNothing()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        var config = new SandboxConfig(digest, new NetworkPolicy([]), SandboxTrialProbes.CreateLimits());
        var made = HumanSandboxTrialText.Proposal(LocalizationTests.English, config, SandboxTrialProbes.Default);
        var other = HumanSandboxTrialText.Proposal(LocalizationTests.English, config, SandboxTrialProbes.Default);
        var shell = made.Alternatives[0] with { Argv = ["sh", "-c", "id"] };
        var plausible = made.Alternatives[0] with { };

        foreach (var forged in new[] { other, other.Alternatives[0], shell, plausible })
            await Assert.ThrowsAsync<InvalidOperationException>(() => h.Vm.RunConfirmedAsync(made, forged, CancellationToken.None));
        var withShell = made with { Alternatives = made.Alternatives.Add(shell) };
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Vm.RunConfirmedAsync(withShell, shell, CancellationToken.None));

        Assert.Equal((0, 0, 0), (h.Manager.ListCalls, h.Manager.CreateCalls, h.Manager.ExecuteCalls));
    }

    [Theory]
    [InlineData(typeof(TimeoutException), "timed out after dispatch")]
    [InlineData(typeof(SandboxTtlExpiredException), "lifetime expired")]
    [InlineData(typeof(SandboxExecutionUnconfirmedException), "stop could not be confirmed")]
    public async Task TimeoutTtlAndUnconfirmedStopRemainDistinct(Type errorType, string expected)
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = errorType == typeof(SandboxTtlExpiredException)
            ? new SandboxTtlExpiredException("Synthetic TTL")
            : errorType == typeof(SandboxExecutionUnconfirmedException)
                ? new SandboxExecutionUnconfirmedException("Synthetic stop")
                : new TimeoutException();
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.True(h.Vm.HasError);
        Assert.Contains(expected, h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task StopRequestedIsNotReportedAsStoppedUntilStateConfirmsIt()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        var stopBusyChanges = new List<bool>();
        h.Vm.StopCommand.CanExecuteChanged += (_, _) =>
            stopBusyChanges.Add(h.Vm.IsBusy);
        h.Manager.KillState = SandboxState.Stopping;

        await h.Vm.StopAsync(CancellationToken.None);

        Assert.Contains(true, stopBusyChanges);
        Assert.Contains(false, stopBusyChanges);
        Assert.Equal(1, h.Manager.KillCalls);
        Assert.Contains("not been confirmed", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("stop was confirmed", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
        Assert.True(h.Vm.HasError);
        Assert.False(h.Session.IsEnabled);

        h.Manager.OnKill = () => { };
        h.Manager.KillState = SandboxState.Stopped;
        await h.Vm.StopAsync(CancellationToken.None);

        Assert.Contains("stop was confirmed", h.Vm.Status, StringComparison.Ordinal);
        Assert.Equal(SandboxState.Stopped, h.Vm.Sandbox!.State);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
        Assert.False(h.Vm.HasError);
    }

    [Fact]
    public async Task StopWithoutObservedInstanceIsNotReportedAsStopped()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        h.Manager.DropKillResult = true;

        await h.Vm.StopAsync(CancellationToken.None);

        Assert.Contains("not been confirmed", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("stop was confirmed", h.Vm.Status, StringComparison.Ordinal);
        Assert.True(h.Vm.HasError);
        Assert.NotNull(h.Vm.Sandbox);
    }

    [Fact]
    public async Task ConfirmedStopSurvivesLateCancellationAndClearsPriorError()
    {
        using var cancellation = new CancellationTokenSource();
        var h = Harness.Create();
        h.Manager.ExecutionResult = new(9, "", "", false);
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        Assert.True(h.Vm.HasError);
        h.Manager.KillState = SandboxState.Stopped;
        h.Manager.OnKill = cancellation.Cancel;

        await h.Vm.StopAsync(cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Contains("stop was confirmed", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("canceled before its outcome", h.Vm.Status, StringComparison.Ordinal);
        Assert.False(h.Vm.HasError);
    }

    [Theory]
    [InlineData(typeof(SandboxNotFoundException), "owned sandbox target was no longer found")]
    [InlineData(typeof(SandboxConsentRequiredException),
        "required sandbox consent was not granted for this exact operation")]
    public async Task StopCoreRefusalUsesItsSpecificStatus(
        Type errorType, string expected)
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        h.Manager.KillError = errorType == typeof(SandboxNotFoundException)
            ? new SandboxNotFoundException(returnedSandboxId)
            : new SandboxConsentRequiredException("Sensitive stop consent detail");

        await h.Vm.StopAsync(CancellationToken.None);

        Assert.Contains(expected, h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
        Assert.DoesNotContain("unexpected visible failure", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("Sensitive", h.Vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StopCancellationIsNeverReportedAsStopRequested()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        h.Manager.OnKill = () => throw new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.Vm.StopAsync(CancellationToken.None));

        Assert.Contains("canceled before its outcome could be confirmed",
            h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("stop was requested, but stopping has not been confirmed",
            h.Vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StopNotFoundReconcilesStaleHandleAndAllowsAnotherRun()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        h.Manager.KillError = new SandboxNotFoundException(returnedSandboxId);

        await h.Vm.StopAsync(CancellationToken.None);

        Assert.Null(h.Vm.Sandbox);
        Assert.True(h.Vm.CanRun);
        Assert.Contains("no longer found", h.Vm.Status, StringComparison.Ordinal);
        h.Manager.Snapshot.Clear();
        h.Manager.KillError = null;
        await h.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(2, h.Manager.CreateCalls);
    }

    [Fact]
    public async Task RunNotFoundReconcilesStaleHandleAndAllowsAnotherRun()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        h.Manager.ExecuteError = new SandboxNotFoundException(returnedSandboxId);

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Null(h.Vm.Sandbox);
        Assert.False(h.Vm.CanStop);
        Assert.True(h.Vm.CanRun);
        Assert.True(h.Vm.HasError);
        Assert.Contains("no longer found", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TtlExpiryKeepsRunningObservedHandle()
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = new SandboxTtlExpiredException("Synthetic expired handle");
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.NotNull(h.Vm.Sandbox);
        Assert.Equal(returnedSandboxId, h.Vm.Sandbox.Id);
        Assert.Equal(SandboxState.Running, h.Vm.Sandbox.State);
        Assert.True(h.Vm.CanStop);
        Assert.True(h.Vm.HasError);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TtlExpiryAdoptsStoppedObservedHandle()
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = new SandboxTtlExpiredException("Synthetic expired handle");
        h.Manager.OnExecute = () =>
        {
            h.Manager.Snapshot.Clear();
            h.Manager.Snapshot.Add(Instance(SandboxState.Stopped, returnedSandboxId));
        };
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.NotNull(h.Vm.Sandbox);
        Assert.Equal(returnedSandboxId, h.Vm.Sandbox.Id);
        Assert.Equal(SandboxState.Stopped, h.Vm.Sandbox.State);
        Assert.False(h.Vm.CanStop);
        Assert.True(h.Vm.HasError);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TtlExpiryDropsOnlyAbsentHandleAndAllowsAnotherRun()
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = new SandboxTtlExpiredException("Synthetic expired handle");
        h.Manager.OnExecute = () => h.Manager.Snapshot.Clear();
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.Null(h.Vm.Sandbox);
        Assert.True(h.Vm.CanRun);
        Assert.True(h.Vm.HasError);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
        h.Manager.ExecuteError = null;
        await h.Vm.RunAsync(CancellationToken.None);
        Assert.Equal(2, h.Manager.CreateCalls);
    }

    [Fact]
    public async Task TtlExpiryKeepsHandleWhenObservationFails()
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = new SandboxTtlExpiredException("Synthetic expired handle");
        h.Manager.OnList = call => {
            if (call == 3) throw new IOException("Synthetic list failure");
        };
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.NotNull(h.Vm.Sandbox);
        Assert.Equal(returnedSandboxId, h.Vm.Sandbox.Id);
        Assert.True(h.Vm.CanStop);
        Assert.True(h.Vm.HasError);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task StopUnexpectedFailureDoesNotExposeExceptionPayload()
    {
        var h = Harness.Create();
        h.Vm.SelectedImage = Image();
        await h.Vm.RunAsync(CancellationToken.None);
        h.Manager.KillError = new IOException("Sensitive stop payload");

        await h.Vm.StopAsync(CancellationToken.None);

        Assert.Contains("unexpected visible failure", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("Sensitive stop payload", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("does not delete retained sandbox storage", h.Vm.Status,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(SandboxConsentRequiredException))]
    [InlineData(typeof(SandboxOutputBudgetExhaustedException))]
    [InlineData(typeof(SandboxTokenBudgetException))]
    [InlineData(typeof(SandboxNotFoundException))]
    public async Task CoreRefusalsStayVisibleWithoutExceptionPayload(Type errorType)
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = errorType == typeof(SandboxConsentRequiredException)
            ? new SandboxConsentRequiredException("Sensitive consent detail")
            : errorType == typeof(SandboxOutputBudgetExhaustedException)
                ? new SandboxOutputBudgetExhaustedException(1, 2)
                : errorType == typeof(SandboxTokenBudgetException)
                    ? new SandboxTokenBudgetException("Sensitive token detail")
                    : new SandboxNotFoundException(returnedSandboxId);
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.True(h.Vm.HasError);
        Assert.DoesNotContain("Sensitive", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("unexpected visible failure", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain(returnedSandboxId.ToString(), h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("retained sandbox storage", h.Vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnexpectedFailureUsesVisibleNoticeWithoutFallback()
    {
        var h = Harness.Create();
        h.Manager.ExecuteError = new IOException("Sensitive synthetic detail");
        h.Vm.SelectedImage = Image();

        await h.Vm.RunAsync(CancellationToken.None);

        Assert.True(h.Vm.HasError);
        Assert.Contains("unexpected visible failure", h.Vm.Status, StringComparison.Ordinal);
        Assert.Contains("No fallback operation was attempted", h.Vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("Sensitive synthetic detail", h.Vm.Status, StringComparison.Ordinal);
        Assert.Equal(1, h.Manager.ExecuteCalls);
    }

    [Fact]
    public void ConsentShowsTheExactBoundedHumanTrial()
    {
        var proposal = Proposal(digest);

        var fields = proposal.Confirmation.Fields
            .Select(field => $"{field.Label}|{field.Value}|{field.Monospace}").ToArray();
        Assert.Equal([
            $"Image pull reference|{digest}|True",
            "Separate session|Network pull into a new sandbox session; the Images cache is not reused for this trial.|False",
            "Fixed command|cat /etc/os-release|True",
            "Workload network|Deny all|False",
            "Linux privileges (capabilities)|Removed only with WSLc 3.1.0 or later. PodWin doesn't know the version on this PC yet.|False",
            "Sandbox lifetime|600 seconds|False",
            "Command timeout|60 seconds|False",
            "Command output limit|16,384 UTF-8 bytes|False",
            "Cumulative output limit|16,384 UTF-8 bytes|False",
        ], fields);
        Assert.Contains("pull the exact image reference over the network", proposal.Confirmation.Explanation);
        Assert.Contains("does not delete retained sandbox storage", proposal.Confirmation.Explanation);
        Assert.Equal("Run trial", proposal.Confirmation.PrimaryButton);
        Assert.Equal("Cancel", proposal.Confirmation.CloseButton);
    }

    private static HumanSandboxTrialImage Image(string? digest = null) => new(
        localId, "registry.example/pod", "latest", digest is null ? [] : [digest]);

    private static SandboxConfig TrialConfig() =>
        new("registry.example/pod:latest", new NetworkPolicy([]), SandboxTrialProbes.CreateLimits());

    private static HumanSandboxTrialProposal Proposal(string reference)
    {
        var config = new SandboxConfig(reference, new NetworkPolicy([]), new SandboxLimits(
            600, 60, 16384, cumulativeOutputBudgetBytes: 16384));
        return new(config, HumanSandboxTrialViewModel.Command,
            HumanSandboxTrialText.Consent(LocalizationTests.English, config,
                HumanSandboxTrialViewModel.Command));
    }

    private static SandboxInstance Instance(SandboxState state, Guid? id = null)
    {
        var instanceId = id ?? sandboxId;
        return new(instanceId, "container-" + instanceId.ToString("N"), state,
            DateTimeOffset.Parse("2026-01-01T00:00:00Z", CultureInfo.InvariantCulture),
            DateTimeOffset.Parse("2026-01-01T00:10:00Z", CultureInfo.InvariantCulture), null);
    }

    private static void SetSandboxForHandlerTest(
        HumanSandboxTrialViewModel viewModel, SandboxInstance sandbox) =>
        typeof(HumanSandboxTrialViewModel).GetProperty(nameof(viewModel.Sandbox))!
            .SetValue(viewModel, sandbox);

    private static ImageInspect Inspect(string id, string[]? digests) => new()
    {
        Id = id, RepoTags = ["registry.example/pod:latest"], RepoDigests = digests,
        Parent = "", Comment = "", Created = "", Author = "", Architecture = "amd64",
        Os = "linux", Size = 1,
    };

    private static AgentSandboxConsent StopConsent(ISandboxManager manager) =>
        new(new AgentSandboxSession(), new Dialogs(), new ImmediateSandboxDispatcher());

    private sealed class Harness
    {
        public required FakeManager Manager { get; init; }
        public required AgentSandboxSession Session { get; init; }
        public required Confirmation Confirmation { get; init; }
        public required HumanSandboxTrialViewModel Vm { get; init; }
        public GatedListManager? Gate { get; init; }

        public static Harness Create(HumanSandboxTrialMemory? memory = null, FakeManager? manager = null,
            SandboxPrivileges? privileges = null)
        {
            manager ??= new FakeManager();
            var session = new AgentSandboxSession();
            var consent = new AgentSandboxConsent(
                session, new Dialogs(), new ImmediateSandboxDispatcher());
            manager.Authorizer = consent;
            var confirmation = new Confirmation();
            var vm = new HumanSandboxTrialViewModel(
                manager, consent, LocalizationTests.English, PodWinChannelCapabilities.Direct,
                availability: FakeQualifiedHumanSandboxTrialAvailability.Instance, memory: memory,
                privileges: privileges);
            vm.AttachConfirmation(confirmation);
            return new() { Manager = manager, Session = session, Confirmation = confirmation, Vm = vm };
        }

        public static Harness Create(
            IHumanSandboxTrialAvailability availability, bool gateInventory = false,
            HumanSandboxTrialMemory? memory = null)
        {
            var manager = new FakeManager();
            var session = new AgentSandboxSession();
            var consent = new AgentSandboxConsent(
                session, new Dialogs(), new ImmediateSandboxDispatcher());
            manager.Authorizer = consent;
            var confirmation = new Confirmation();
            var gate = gateInventory ? new GatedListManager(manager) : null;
            ISandboxManager runtime = gate is null ? manager : gate;
            var vm = new HumanSandboxTrialViewModel(
                runtime, consent, LocalizationTests.English, PodWinChannelCapabilities.Direct,
                availability: availability, memory: memory);
            vm.AttachConfirmation(confirmation);
            return new() { Manager = manager, Session = session, Confirmation = confirmation,
                Vm = vm, Gate = gate };
        }
    }

    private sealed class Confirmation : IHumanSandboxTrialConfirmation
    {
        public bool Result { get; set; } = true;
        public List<HumanSandboxTrialProposal> Proposals { get; } = [];
        public Action? OnConfirm { get; set; }
        public Func<CancellationToken, Task>? OnConfirmAsync { get; set; }
        public Func<HumanSandboxTrialProposal, HumanSandboxTrialProposal?>? Confirmed { get; set; }
        public Exception? Thrown { get; set; }
        public bool HonorsCancellation { get; set; } = true;

        public async Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Proposals.Add(proposal);
            if (Thrown is not null) throw Thrown;
            OnConfirm?.Invoke();
            if (OnConfirmAsync is not null)
                await OnConfirmAsync(token);
            if (HonorsCancellation)
                token.ThrowIfCancellationRequested();
            return Confirmed?.Invoke(proposal) ?? (Result ? proposal : null);
        }
    }

    private sealed class Dialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config,
            Guid id, ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class FakeManager : ISandboxManager, ISandboxUserOperations
    {
        public event EventHandler? Changed;
        public List<SandboxInstance> Snapshot { get; } = [];
        public int ListCalls { get; private set; }
        public int CreateCalls { get; private set; }
        public int OrdinaryCreateCalls { get; private set; }
        public int ExecuteCalls { get; private set; }
        public int KillCalls { get; private set; }
        public SandboxUserApproval? CreateApproval { get; private set; }
        public SandboxUserApproval? ExecuteApproval { get; private set; }
        public SandboxUserApproval? ReleaseApproval { get; private set; }
        public int ReleaseCalls { get; private set; }
        // What was asked of the manager and changed something, in order.
        public List<string> Calls { get; } = [];
        // The sandbox that a create returns, so that a second trial can create another one.
        public Guid ReturnedId { get; set; } = returnedSandboxId;
        public Exception? CreateError { get; set; }
        public Exception? ExecuteError { get; set; }
        public Exception? ReleaseError { get; set; }
        public Action? AfterCreate { get; set; }
        public Action<int>? OnList { get; set; }
        public Action? OnExecute { get; set; }
        public Action? OnKill { get; set; }
        public Action? OnRelease { get; set; }
        public Exception? KillError { get; set; }
        public AgentSandboxConsent? Authorizer { get; set; }
        public ExecResult ExecutionResult { get; set; } = new(0, "NAME=PodWin", "", false);
        // Like the manager: a kill returns only with the proof that the container ended.
        public SandboxState KillState { get; set; } = SandboxState.Stopped;
        public bool DropKillResult { get; set; }

        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token)
        {
            OrdinaryCreateCalls++;
            throw new InvalidOperationException("Ordinary sandbox admission must not be used.");
        }
        public async Task<SandboxInstance> CreateAsync(
            SandboxUserApproval approval, CancellationToken token)
        {
            CreateCalls++;
            Calls.Add("create");
            CreateApproval = approval;
            await using var lease = approval.Consume(
                SandboxOperation.Create, approval.Config, sandboxId, [], token);
            AfterCreate?.Invoke();
            if (CreateError is not null) throw CreateError;
            var instance = Instance(SandboxState.Running, ReturnedId);
            Snapshot.Clear();
            Snapshot.Add(instance);
            return instance;
        }
        public Task<ExecResult> ExecuteAsync(
            Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new InvalidOperationException("Ordinary sandbox admission must not be used.");
        public async Task<ExecResult> ExecuteAsync(
            SandboxUserApproval approval, CancellationToken token)
        {
            ExecuteCalls++;
            Calls.Add("execute");
            ExecuteApproval = approval;
            await using var lease = approval.Consume(
                SandboxOperation.Execute, approval.Config, approval.Id!.Value,
                approval.Argv, token);
            OnExecute?.Invoke();
            if (ExecuteError is not null) throw ExecuteError;
            return ExecutionResult;
        }
        // Like the manager: the approval is consumed, and a sandbox that was let go of is no longer listed.
        public async Task ReleaseAsync(SandboxUserApproval approval, CancellationToken token)
        {
            ReleaseCalls++;
            Calls.Add("release");
            ReleaseApproval = approval;
            await using var lease = approval.Consume(
                SandboxOperation.Release, approval.Config, approval.Id!.Value, [], token);
            OnRelease?.Invoke();
            if (ReleaseError is not null) throw ReleaseError;
            Snapshot.RemoveAll(item => item.Id == approval.Id);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            ListCalls++;
            OnList?.Invoke(ListCalls);
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Snapshot.ToImmutableArray());
        }
        public async Task KillAsync(Guid id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            KillCalls++;
            Calls.Add("kill");
            var config = CreateApproval?.Config ??
                throw new InvalidOperationException("A created trial is required for kill.");
            var authorization = await Authorizer!.AuthorizeAsync(
                SandboxOperation.Kill, config, id, [], token) ??
                throw new SandboxConsentRequiredException("Consent was not granted.");
            await using var authorizationLease = authorization;
            OnKill?.Invoke();
            if (KillError is not null) throw KillError;
            Snapshot.RemoveAll(item => item.Id == id);
            if (!DropKillResult)
                Snapshot.Add(Instance(KillState, id));
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public Task DestroyAsync(Guid id, CancellationToken token) =>
            throw new InvalidOperationException("The trial must not destroy or delete storage.");
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) =>
            throw new InvalidOperationException("The trial must not destroy or delete storage.");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class OrdinaryManager : ISandboxManager
    {
        public event EventHandler? Changed { add { } remove { } }
        public int ListCalls { get; private set; }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            ListCalls++;
            return Task.FromResult(ImmutableArray<SandboxInstance>.Empty);
        }
        public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class GatedListManager(FakeManager inner, int gatedCall = 2) : ISandboxManager, ISandboxUserOperations
    {
        public TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public event EventHandler? Changed { add => inner.Changed += value; remove => inner.Changed -= value; }
        // The first read of the registry comes before the review, so only the one after the confirmation waits by default.
        public async Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            var snapshot = await inner.ListAsync(token);
            if (inner.ListCalls != gatedCall)
                return snapshot;
            Entered.TrySetResult();
            await Release.Task;
            return snapshot;
        }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            inner.CreateAsync(config, token);
        public Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token) =>
            inner.CreateAsync(approval, token);
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            inner.ExecuteAsync(id, command, token);
        public Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token) =>
            inner.ExecuteAsync(approval, token);
        public Task KillAsync(Guid id, CancellationToken token) => inner.KillAsync(id, token);
        public Task DestroyAsync(Guid id, CancellationToken token) => inner.DestroyAsync(id, token);
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) =>
            inner.DestroyAsync(approval, token);
        public Task ReleaseAsync(SandboxUserApproval approval, CancellationToken token) =>
            inner.ReleaseAsync(approval, token);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class LiveAvailability
    {
        private const string clientVersion = "3.0.5";
        private readonly NativeRuntimeObservationState state = new();
        private RuntimeEnvironment? environment = new(clientVersion, clientVersion, []);

        public LiveAvailability()
        {
            Provider = new(() => environment, state, WslcSdk.PackageVersion, 26300,
                RuntimeArchitecture.X64, RuntimeChannel.Direct, true);
            Observe(state.Generation);
        }

        public DiscoveredHumanSandboxTrialAvailability Provider { get; }

        public void Lose(string sequence)
        {
            var previous = state.Generation;
            state.AdvanceNativeObservationGeneration();
            environment = null;
            if (sequence == "discovery-failed") state.Invalidate();
            if (sequence is "discovering" or "discovery-failed") return;
            environment = new(clientVersion, clientVersion, []);
            switch (sequence)
            {
                case "observation-failed":
                    state.Accept(new(NativeRuntimeObservationStatus.Failed, state.Generation)); break;
                case "observation-timed-out":
                    state.Accept(new(NativeRuntimeObservationStatus.TimedOut, state.Generation)); break;
                case "late-stale-accept": Observe(previous); break;
                default: Assert.Equal("rediscovered-unobserved", sequence); break;
            }
        }

        public void Heal()
        {
            environment = new(clientVersion, clientVersion, []);
            Observe(state.Generation);
        }

        private void Observe(long generation) =>
            state.Accept(new(NativeRuntimeObservationStatus.Observed, generation,
                new NativeRuntimeObservation(clientVersion, DateTimeOffset.UnixEpoch,
                    RuntimeChannel.Direct, generation, clientVersion)));
    }
}
