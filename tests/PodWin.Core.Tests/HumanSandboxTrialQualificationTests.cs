using System.Collections.Immutable;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class HumanSandboxTrialQualificationTests
{
    public static TheoryData<bool> Channels => new() { false, true };

    private static PodWinChannelCapabilities Channel(bool store) =>
        store ? PodWinChannelCapabilities.Store : PodWinChannelCapabilities.Direct;

    private static RuntimeChannel RuntimeChannelOf(bool store) =>
        store ? RuntimeChannel.Store : RuntimeChannel.Direct;

    // Wiring proof only: an injected provider that reports qualified. It is not host qualification.
    [Theory, MemberData(nameof(Channels))]
    public async Task ViewModelIsAvailableOnlyWhenTheInjectedProviderReportsSupported(bool store)
    {
        var rig = new Rig(Channel(store), FakeQualifiedHumanSandboxTrialAvailability.Instance);

        Assert.True(rig.ViewModel.IsAvailable);
        Assert.True(rig.ViewModel.CanRun);
        await rig.ViewModel.RunAsync(CancellationToken.None);
        Assert.Equal(1, rig.Confirmation.Calls);
        Assert.Equal(0, rig.Manager.CreateCalls);
    }

    [Theory, MemberData(nameof(Channels))]
    public async Task ViewModelIsUnavailableWithAReasonAndNeverConsentsOrCreates(bool store)
    {
        var providers = new IHumanSandboxTrialAvailability?[]
        {
            null,
            new FakeQualifiedHumanSandboxTrialAvailability(unknown: true),
            new FakeQualifiedHumanSandboxTrialAvailability(
                EnvironmentCapabilityStatus.NotQualified, EnvironmentCapabilityReason.VersionNotQualified),
            new FakeQualifiedHumanSandboxTrialAvailability(
                EnvironmentCapabilityStatus.NotChecked, EnvironmentCapabilityReason.RuntimeNotObserved),
            new FakeQualifiedHumanSandboxTrialAvailability(
                EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner,
                EnvironmentCapabilityReason.RunningOwnerRequired)
        };
        foreach (var provider in providers)
        {
            var rig = new Rig(Channel(store), provider);

            Assert.False(rig.ViewModel.IsAvailable);
            Assert.False(rig.ViewModel.CanRun);
            Assert.Contains("not qualified", rig.ViewModel.Status, StringComparison.Ordinal);
            await rig.ViewModel.RunAsync(CancellationToken.None);
            Assert.True(rig.ViewModel.HasError);
            Assert.Contains("not qualified", rig.ViewModel.Status, StringComparison.Ordinal);
            Assert.Equal(0, rig.Confirmation.Calls);
            Assert.Equal(0, rig.Manager.CreateCalls);
        }
    }

    // A reviewed CLI client version must not stand in for the unobserved native runtime version.
    [Theory, MemberData(nameof(Channels))]
    public async Task ProductionProviderIsUnavailableEvenWhenTheClientVersionIsReviewed(bool store)
    {
        var provider = Discovered(store, new RuntimeEnvironment("3.0.5", "3.0.5", []));

        var summary = provider.Evaluate();
        Assert.NotNull(summary);
        Assert.Equal(EnvironmentCapabilityStatus.NotChecked, summary.Status);
        Assert.Equal(EnvironmentCapabilityReason.RuntimeNotObserved, summary.Reason);
        var rig = new Rig(Channel(store), provider);
        Assert.False(rig.ViewModel.IsAvailable);
        Assert.Contains("version observation is not available yet", rig.ViewModel.Status,
            StringComparison.Ordinal);
        await rig.ViewModel.RunAsync(CancellationToken.None);
        Assert.Equal(0, rig.Confirmation.Calls);
        Assert.Equal(0, rig.Manager.CreateCalls);
    }

    [Theory, MemberData(nameof(Channels))]
    public void ProductionProviderTreatsMissingDiscoveryAsUnknownAndHostMismatchAsHost(bool store)
    {
        Assert.Null(Discovered(store, null).Evaluate());
        Assert.False(HumanSandboxTrialQualification.IsQualified(Discovered(store, null)));

        var oldBuild = new DiscoveredHumanSandboxTrialAvailability(
            () => new RuntimeEnvironment("3.0.5", "3.0.5", []), "3.0.3", 19045,
            RuntimeArchitecture.X64, RuntimeChannelOf(store), true);
        Assert.Equal(EnvironmentCapabilityReason.HostNotQualified, oldBuild.Evaluate()!.Reason);
        var unsupportedChannel = new DiscoveredHumanSandboxTrialAvailability(
            () => new RuntimeEnvironment("3.0.5", "3.0.5", []), "3.0.3", 26300,
            RuntimeArchitecture.X64, RuntimeChannelOf(store), false);
        Assert.Equal(EnvironmentCapabilityReason.ChannelNotSupported, unsupportedChannel.Evaluate()!.Reason);
    }

    [Fact]
    public void SmokeProviderIsAnExplicitFakeAndTheUnqualifiedFakeIsDisabledWithAReason()
    {
        var strings = LocalizationTests.English;

        Assert.True(HumanSandboxTrialQualification.IsQualified(
            NativeSmokeHumanSandboxTrialAvailability.FakeQualified));
        Assert.Null(HumanSandboxTrialQualification.UnavailableText(
            strings, NativeSmokeHumanSandboxTrialAvailability.FakeQualified));
        var reason = HumanSandboxTrialQualification.UnavailableText(
            strings, NativeSmokeHumanSandboxTrialAvailability.FakeUnqualified);
        Assert.NotNull(reason);
        Assert.Contains("version observation is not available yet", reason, StringComparison.Ordinal);
        var rig = new Rig(PodWinChannelCapabilities.Direct, NativeSmokeHumanSandboxTrialAvailability.FakeUnqualified);
        Assert.False(rig.ViewModel.IsAvailable);

        var source = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs");
        var provider = source[source.IndexOf("class NativeSmokeHumanSandboxTrialAvailability",
            StringComparison.Ordinal)..];
        Assert.DoesNotContain("OSVersion", provider, StringComparison.Ordinal);
        Assert.DoesNotContain("HostArchitecture", provider, StringComparison.Ordinal);
        Assert.DoesNotContain("DistributionChannel", provider, StringComparison.Ordinal);
        Assert.DoesNotContain("Environment", provider.Replace("EnvironmentCapability", ""),
            StringComparison.Ordinal);
    }

    [Theory, MemberData(nameof(Channels))]
    public async Task UnavailableTrialRefusesWithoutAnyImageInspection(bool store)
    {
        var providers = new IHumanSandboxTrialAvailability?[]
        {
            null,
            new FakeQualifiedHumanSandboxTrialAvailability(unknown: true),
            Discovered(store, new RuntimeEnvironment("3.0.5", "3.0.5", [])),
            NativeSmokeHumanSandboxTrialAvailability.FakeUnqualified
        };
        foreach (var provider in providers)
        {
            var inspections = 0;
            var resolving = 0;

            var (text, image) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(
                LocalizationTests.English, provider, Summary(), () => resolving++,
                _ => { inspections++; return Task.FromResult<ImageInspect>(null!); }, CancellationToken.None);

            Assert.NotNull(text);
            Assert.Contains("not qualified", text, StringComparison.Ordinal);
            Assert.Null(image);
            Assert.Equal(0, inspections);
            Assert.Equal(0, resolving);
        }
    }

    [Fact]
    public async Task QualifiedTrialInspectsExactlyOnce()
    {
        var inspections = 0;
        var (text, image) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(
            LocalizationTests.English, FakeQualifiedHumanSandboxTrialAvailability.Instance, Summary(), () => { },
            _ => { inspections++; return Task.FromResult<ImageInspect>(null!); }, CancellationToken.None);

        Assert.Null(text);
        Assert.NotNull(image);
        Assert.Equal(1, inspections);
    }

    private static ImageSummary Summary() => new("sha256:" + new string('a', 64), "registry.example/pod", "latest", "1 MB");

    [Fact]
    public void ImagesPageRechecksAvailabilityBeforeInspectionAndGatesTheMenuItem()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs").ReplaceLineEndings("\n");
        var run = Between(page, "private async Task TryInSandboxAsync(", "private async void HumanSandboxTrialResult_Click");
        Assert.Contains("InspectIfQualifiedAsync(", run, StringComparison.Ordinal);
        Assert.Equal(1, run.Split("pages.InspectImageAsync(", StringSplitOptions.None).Length - 1);

        var opening = Between(page, "private void RowActions_Opening(", "private async void Details_Click");
        Assert.Contains("row.TryInSandboxAutomationId => TrialUnavailableReason() is null", opening,
            StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetHelpText(item, reason ?? \"\")", opening,
            StringComparison.Ordinal);
        Assert.Contains("ToolTipService.SetToolTip(item, reason)", opening, StringComparison.Ordinal);
    }

    private static string Between(string source, string start, string end)
    {
        var first = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(first >= 0, start);
        var last = source.IndexOf(end, first + start.Length, StringComparison.Ordinal);
        Assert.True(last >= 0, end);
        return source[first..last];
    }

    private static DiscoveredHumanSandboxTrialAvailability Discovered(bool store, RuntimeEnvironment? environment) =>
        new(() => environment, "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannelOf(store), true);

    private sealed class Rig
    {
        public Rig(PodWinChannelCapabilities channel, IHumanSandboxTrialAvailability? availability)
        {
            Manager = new TrialManager();
            Confirmation = new TrialConfirmation();
            var consent = new AgentSandboxConsent(
                new AgentSandboxSession(), new RefusingDialogs(), new InlineDispatcher());
            ViewModel = new HumanSandboxTrialViewModel(
                Manager, consent, LocalizationTests.English, channel, Confirmation, availability)
            {
                SelectedImage = new("sha256:" + new string('a', 64), "registry.example/pod", "latest", [])
            };
        }

        public TrialManager Manager { get; }
        public TrialConfirmation Confirmation { get; }
        public HumanSandboxTrialViewModel ViewModel { get; }
    }

    private sealed class TrialConfirmation : IHumanSandboxTrialConfirmation
    {
        public int Calls { get; private set; }

        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Calls++;
            return Task.FromResult<HumanSandboxTrialProposal?>(null);
        }
    }

    private sealed class TrialManager : ISandboxManager, ISandboxUserOperations
    {
        public event EventHandler? Changed { add { } remove { } }
        public int CreateCalls { get; private set; }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromResult(ImmutableArray<SandboxInstance>.Empty);
        public Task KillAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token)
        {
            CreateCalls++;
            throw new NotSupportedException();
        }
        public Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token) =>
            throw new NotSupportedException();
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RefusingDialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class InlineDispatcher : IAgentSandboxDispatcher
    { public bool TryEnqueue(Action action) { action(); return true; } }
}
