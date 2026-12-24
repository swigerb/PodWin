using System.Collections.Immutable;
using System.ComponentModel;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private static readonly (string Argument, NativeSmokeHumanSandboxTrialScenario Scenario)[]
        humanSandboxTrialArguments =
        [
            (NativeSmokeRuntime.HumanSandboxTrialFullFlowArgument,
                NativeSmokeHumanSandboxTrialScenario.FullFlow),
            (NativeSmokeRuntime.HumanSandboxTrialDeclineArgument,
                NativeSmokeHumanSandboxTrialScenario.Decline),
            (NativeSmokeRuntime.HumanSandboxTrialBusyArgument,
                NativeSmokeHumanSandboxTrialScenario.Busy),
            (NativeSmokeRuntime.HumanSandboxTrialTimeoutArgument,
                NativeSmokeHumanSandboxTrialScenario.Timeout),
            (NativeSmokeRuntime.HumanSandboxTrialStopArgument,
                NativeSmokeHumanSandboxTrialScenario.Stop),
            (NativeSmokeRuntime.HumanSandboxTrialListenerOffArgument,
                NativeSmokeHumanSandboxTrialScenario.AgentListenerOff),
            (NativeSmokeRuntime.HumanSandboxTrialProbesArgument,
                NativeSmokeHumanSandboxTrialScenario.Probes)
        ];

    [Fact]
    public void HumanSandboxTrialArgumentsSelectExclusiveOptInScenarios()
    {
        foreach (var (argument, scenario) in humanSandboxTrialArguments)
        {
            var runtime = NativeSmokeRuntime.FromArguments(["PodWin.exe", argument]);
            Assert.Equal(scenario, runtime.HumanSandboxTrialScenario);
            Assert.Throws<ArgumentException>(() =>
                NativeSmokeRuntime.FromArguments([argument, NativeSmokeRuntime.VolumesArgument]));
            Assert.Throws<ArgumentException>(() =>
                NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument, argument]));
        }

        Assert.Equal(NativeSmokeHumanSandboxTrialScenario.None,
            NativeSmokeRuntime.FromArguments(["PodWin.exe"]).HumanSandboxTrialScenario);
        Assert.Equal(NativeSmokeHumanSandboxTrialScenario.None,
            new NativeSmokeRuntime().HumanSandboxTrialScenario);
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.HumanSandboxTrialFullFlowArgument,
                NativeSmokeRuntime.HumanSandboxTrialStopArgument]));
    }

    [Theory]
    [InlineData(false, RuntimeChannel.Direct)]
    [InlineData(true, RuntimeChannel.Store)]
    public async Task HumanSandboxTrialFullFlowIsObservableInBothChannels(
        bool store, RuntimeChannel expectedChannel)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialFullFlowArgument, store);

        await fixture.ViewModel.RunAsync(CancellationToken.None);

        Assert.NotNull(fixture.ViewModel.Sandbox);
        var result = Assert.IsType<ExecResult>(fixture.ViewModel.Result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("NAME=NativeSmoke\n", result.StandardOutput);
        Assert.False(result.OutputTruncated);
        Assert.Equal(1, fixture.Services.HumanExecuteDispatches);
        Assert.False(fixture.ViewModel.HasError);
        Assert.Equal(expectedChannel, fixture.Channel.Channel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HumanSandboxTrialDeclineConsumesNoAdmission(bool store)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialDeclineArgument, store);

        await fixture.ViewModel.RunAsync(CancellationToken.None);

        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialCanceled"),
            fixture.ViewModel.Status);
        Assert.Null(fixture.ViewModel.Sandbox);
        Assert.Null(fixture.ViewModel.Result);
        Assert.Equal(0, fixture.Services.HumanExecuteDispatches);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HumanSandboxTrialBusyPreservesCrossOwnerSlotOwnership(bool store)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialBusyArgument, store);
        fixture.Session.SetEnabled(true);
        var agent = await fixture.Services.CreateAsync(
            NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);

        await fixture.ViewModel.RunAsync(CancellationToken.None);

        Assert.Equal(NativeSmokeRuntime.AgentOperationCreateId, agent.Id);
        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialBusy"),
            fixture.ViewModel.Status);
        Assert.Null(fixture.ViewModel.Sandbox);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            ((ISandboxUserOperations)fixture.Services).CreateAsync(
                SandboxUserApproval.ForCreate(TrialConfig()), CancellationToken.None));

        await fixture.Services.DestroyAsync(
            NativeSmokeRuntime.AgentOperationExistingId, CancellationToken.None);
        var created = await ((ISandboxUserOperations)fixture.Services).CreateAsync(
            SandboxUserApproval.ForCreate(TrialConfig()), CancellationToken.None);
        Assert.NotEqual(agent.Id, created.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HumanSandboxTrialTimeoutRetainsTheLiveHandle(bool store)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialTimeoutArgument, store);

        await fixture.ViewModel.RunAsync(CancellationToken.None);

        Assert.Null(fixture.ViewModel.Result);
        Assert.NotNull(fixture.ViewModel.Sandbox);
        Assert.Contains(LocalizationTests.English.GetString("HumanSandboxTrialTimedOut"),
            fixture.ViewModel.Status);
        Assert.Contains(LocalizationTests.English.GetString("HumanSandboxTrialStorageRetained"),
            fixture.ViewModel.Status);
        Assert.Equal(1, fixture.Services.HumanExecuteDispatches);
        Assert.True(fixture.ViewModel.CanStop);
    }

    // As on a real PC with WSLc 3.1.0, the stop is requested and never confirmed: the registry keeps the sandbox as Stopping.
    // The status says so and keeps the sandbox's storage in view, and the person can still ask again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HumanSandboxTrialStopIsRequestedAndNotConfirmedAsOnARealPc(bool store)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialStopArgument, store);
        await fixture.ViewModel.RunAsync(CancellationToken.None);
        var statuses = new List<string>();
        PropertyChangedEventHandler observe = (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(fixture.ViewModel.Status))
                statuses.Add(fixture.ViewModel.Status);
        };
        fixture.ViewModel.PropertyChanged += observe;

        await fixture.ViewModel.StopAsync(CancellationToken.None);

        fixture.ViewModel.PropertyChanged -= observe;
        Assert.Contains(statuses, status => status.StartsWith(
            LocalizationTests.English.GetString("HumanSandboxTrialStopRequested"),
            StringComparison.Ordinal));
        Assert.Contains(LocalizationTests.English.GetString("HumanSandboxTrialStorageRetained"),
            fixture.ViewModel.Status);
        Assert.Equal(LocalizationTests.English.GetString("HumanSandboxTrialStopRequested") + " " +
            LocalizationTests.English.GetString("HumanSandboxTrialStorageRetained"),
            fixture.ViewModel.Status);
        Assert.True(fixture.ViewModel.HasError);
        Assert.Equal(SandboxState.Stopping, fixture.ViewModel.Sandbox!.State);
        Assert.False(fixture.ViewModel.IsSandboxRunning);
        Assert.True(fixture.ViewModel.CanStop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HumanSandboxTrialListenerOffRejectsEveryAgentMutation(bool store)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialListenerOffArgument, store);
        var services = new NativeSmokeSandboxServices(
            fixture.Session, () => alwaysGranted, fixture.Runtime);
        Assert.False(fixture.Runtime.IsAgentOperationConsent);
        Assert.False(services.IsEnabled);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            services.CreateAsync(
                NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            services.ExecuteAsync(NativeSmokeRuntime.AgentOperationExistingId,
                NativeSmokeRuntime.AgentOperationArgv, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            services.DestroyAsync(
                NativeSmokeRuntime.AgentOperationExistingId, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            services.KillAsync(
                NativeSmokeRuntime.AgentSandboxKillSuccessId, CancellationToken.None));
        Assert.Equal(0, fixture.Runtime.AgentSandboxOperations);
        Assert.Empty(fixture.Runtime.Trace);
    }

    // The fake answers each fixed command the way a real image would, and its image has no shell and no df: the command runs
    // directly, and the engine answers 126 with its own message. That comes back as an ordinary result, so that the journey can
    // see what a person sees.
    [Theory]
    [InlineData(false, SandboxTrialProbeId.LinuxRelease, 0, "NAME=NativeSmoke\n", "The command completed with exit code 0.")]
    [InlineData(true, SandboxTrialProbeId.LinuxRelease, 0, "NAME=NativeSmoke\n", "The command completed with exit code 0.")]
    [InlineData(false, SandboxTrialProbeId.KernelAndArchitecture, 0,
        "Linux native-smoke 6.6.0-smoke #1 SMP x86_64 GNU/Linux\n", "The command completed with exit code 0.")]
    [InlineData(false, SandboxTrialProbeId.CurrentUser, 0, "uid=0(root) gid=0(root) groups=0(root)\n",
        "The command completed with exit code 0.")]
    [InlineData(false, SandboxTrialProbeId.TopLevelFolders, 0, "total 8\ndrwxr-xr-x 2 root root 4096 etc\n",
        "The command completed with exit code 0.")]
    [InlineData(false, SandboxTrialProbeId.DiskSpace, 126,
        "OCI runtime exec failed: exec failed: unable to start container process: exec: \"df\": executable file not found in $PATH: unknown\r\n",
        "This image couldn't start df. It may not have it.")]
    [InlineData(true, SandboxTrialProbeId.DiskSpace, 126,
        "OCI runtime exec failed: exec failed: unable to start container process: exec: \"df\": executable file not found in $PATH: unknown\r\n",
        "This image couldn't start df. It may not have it.")]
    public async Task HumanSandboxTrialProbesAnswerEveryFixedCommandAndAMissingProgramIsAResult(
        bool store, SandboxTrialProbeId id, int exitCode, string output, string status)
    {
        var fixture = CreateHumanTrialFixture(
            NativeSmokeRuntime.HumanSandboxTrialProbesArgument, store, new HumanTrialProbeConfirmation(id));

        await fixture.ViewModel.RunAsync(CancellationToken.None);

        var result = Assert.IsType<ExecResult>(fixture.ViewModel.Result);
        Assert.Equal((exitCode, output), (result.ExitCode, result.StandardOutput));
        Assert.Equal(status, fixture.ViewModel.Status);
        Assert.False(fixture.ViewModel.HasError);
        Assert.Equal(1, fixture.Services.HumanExecuteDispatches);
        Assert.NotNull(fixture.ViewModel.Sandbox);
        Assert.True(fixture.ViewModel.CanStop);
    }

    // The fake only answers the fixed lists. Anything else is refused, as a real approval would be.
    [Fact]
    public async Task HumanSandboxTrialProbesFakeRefusesAnyListThatIsNotAProbe()
    {
        var fixture = CreateHumanTrialFixture(NativeSmokeRuntime.HumanSandboxTrialProbesArgument, store: false);
        var operations = (ISandboxUserOperations)fixture.Services;
        var config = TrialConfig();
        var created = await operations.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => operations.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["sh", "-c", "id"]), CancellationToken.None));
        Assert.Equal(0, fixture.Services.HumanExecuteDispatches);
    }

    private static HumanTrialFixture CreateHumanTrialFixture(
        string argument, bool store, IHumanSandboxTrialConfirmation? confirmation = null)
    {
        var runtime = NativeSmokeRuntime.FromArguments([argument]);
        var session = new AgentSandboxSession();
        var consent = new AgentSandboxConsent(
            session, new HumanTrialDialogs(), new HumanTrialDispatcher());
        var services = new NativeSmokeSandboxServices(session, () => consent, runtime);
        var channel = HumanSandboxTrialScenarioChannel(store);
        var viewModel = new HumanSandboxTrialViewModel(
            services, consent, LocalizationTests.English, channel,
            confirmation ?? new HumanTrialConfirmation(
                runtime.HumanSandboxTrialScenario != NativeSmokeHumanSandboxTrialScenario.Decline),
            NativeSmokeHumanSandboxTrialAvailability.FakeQualified);
        viewModel.SelectedImage = new(
            "sha256:" + new string('a', 64), "registry.example/trial", "latest", []);
        return new(runtime, session, services, channel, viewModel);
    }

    private static PodWinChannelCapabilities HumanSandboxTrialScenarioChannel(bool store) =>
        store ? PodWinChannelCapabilities.Store : PodWinChannelCapabilities.Direct;

    private static SandboxConfig TrialConfig() =>
        new("registry.example/trial:latest", new NetworkPolicy([]), new SandboxLimits());

    private sealed record HumanTrialFixture(
        NativeSmokeRuntime Runtime, AgentSandboxSession Session,
        NativeSmokeSandboxServices Services, PodWinChannelCapabilities Channel,
        HumanSandboxTrialViewModel ViewModel);

    private sealed class HumanTrialConfirmation(bool accept) : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(accept ? proposal : null);
    }

    // The review with one of its choices picked, as the person does with the first control of the dialog.
    private sealed class HumanTrialProbeConfirmation(SandboxTrialProbeId id) : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(proposal.Choices.Single(choice => choice.Probe!.Id == id));
    }

    private sealed class HumanTrialDialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config,
            Guid id, ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(true);
    }

    private sealed class HumanTrialDispatcher : IAgentSandboxDispatcher
    {
        public bool TryEnqueue(Action action) { action(); return true; }
    }

    private static readonly ISandboxAuthorizer alwaysGranted = new GrantedAuthorizer();

    private sealed class GrantedAuthorizer : ISandboxAuthorizer
    {
        public Task<ISandboxAuthorizationLease?> AuthorizeAsync(
            SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token) =>
            Task.FromResult<ISandboxAuthorizationLease?>(new GrantedLease());
    }

    private sealed class GrantedLease : ISandboxAuthorizationLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
