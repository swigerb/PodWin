using System.Collections.Immutable;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// An image that is not built for this PC has no trial: the notice comes before the review, and nothing is created or asked.
public sealed class HumanSandboxTrialArchitectureTests
{
    private const string localId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private const string armOnX64Notice =
        "This image supports ARM64 only. This PC uses x64, so the image may not run. PodWin doesn't offer a sandbox trial for it.";

    private const string x64OnArmNotice =
        "This image supports x64 only. This PC uses ARM64, so the image may not run. PodWin doesn't offer a sandbox trial for it.";

    private const string noBuildOnArmNotice =
        "This image has no Linux build for ARM64, the architecture of this PC, so it may not run. PodWin doesn't offer a sandbox trial for it.";

    [Theory]
    [InlineData("linux", "amd64", RuntimeArchitecture.X64, null)]
    [InlineData("linux", "arm64", RuntimeArchitecture.Arm64, null)]
    [InlineData("linux", "amd64", RuntimeArchitecture.Arm64, x64OnArmNotice)]
    [InlineData("linux", "arm64", RuntimeArchitecture.X64, armOnX64Notice)]
    [InlineData("linux", "386", RuntimeArchitecture.Arm64, noBuildOnArmNotice)]
    [InlineData("linux", "arm", RuntimeArchitecture.Arm64, noBuildOnArmNotice)]
    [InlineData("windows", "amd64", RuntimeArchitecture.X64, "This image has no Linux build for x64, the architecture of this PC, so it may not run. PodWin doesn't offer a sandbox trial for it.")]
    [InlineData("LINUX", "AMD64", RuntimeArchitecture.X64, null)]
    // Nothing is claimed when the image or the PC does not say.
    [InlineData("", "", RuntimeArchitecture.Arm64, null)]
    [InlineData("linux", "", RuntimeArchitecture.Arm64, null)]
    [InlineData("linux", "amd64", RuntimeArchitecture.Unknown, null)]
    public void TheNoticeNamesTheProcessorsOnlyWhenTheImageIsNotBuiltForThisPc(
        string os, string architecture, RuntimeArchitecture host, string? expected)
    {
        var image = new HumanSandboxTrialImage(localId, "registry.example/pod", "latest", []) { Os = os, Architecture = architecture };

        Assert.Equal(expected, HumanSandboxTrialText.ArchitectureNotice(LocalizationTests.English, image, host));
    }

    [Fact]
    public void AnImageThatSaidNothingHasNoNotice()
    {
        var image = new HumanSandboxTrialImage(localId, "registry.example/pod", "latest", []);

        Assert.Null(image.Os);
        Assert.Null(HumanSandboxTrialText.ArchitectureNotice(LocalizationTests.English, image, RuntimeArchitecture.Arm64));
    }

    [Fact]
    public void TheImageTakesItsPlatformOnlyFromTheInspectionOfThatSameImage()
    {
        var summary = new ImageSummary(localId, "registry.example/pod", "latest", "1 MB");

        var same = HumanSandboxTrialImage.From(summary, Inspect(localId, "linux", "amd64"));
        var other = HumanSandboxTrialImage.From(summary, Inspect("sha256:" + new string('b', 64), "linux", "amd64"));

        Assert.Equal(("linux", "amd64"), (same.Os, same.Architecture));
        Assert.Equal((null, null), (other.Os, other.Architecture));
        Assert.Equal((null, null), (HumanSandboxTrialImage.From(summary).Os, HumanSandboxTrialImage.From(summary).Architecture));
    }

    // The list entry: the notice is the answer, nothing is created, and nothing is asked. The inspection runs once, because the
    // notice needs what it reads.
    [Fact]
    public async Task TheListEntryShowsTheNoticeBeforeTheReviewForAnImageForAnotherProcessor()
    {
        var provider = new ProviderWithPc(RuntimeArchitecture.Arm64);
        var inspections = 0;

        var (text, image) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(
            LocalizationTests.English, provider, Summary(), () => { },
            _ => { inspections++; return Task.FromResult(Inspect(localId, "linux", "amd64")); }, CancellationToken.None);

        Assert.Equal(x64OnArmNotice, text);
        Assert.Null(image);
        Assert.Equal(1, inspections);
    }

    [Theory]
    [InlineData("linux", "arm64")]
    [InlineData("", "")]
    public async Task TheListEntryGoesOnForAnImageThatRunsHereOrSaysNothing(string os, string architecture)
    {
        var (text, image) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(
            LocalizationTests.English, new ProviderWithPc(RuntimeArchitecture.Arm64), Summary(), () => { },
            _ => Task.FromResult(Inspect(localId, os, architecture)), CancellationToken.None);

        Assert.Null(text);
        Assert.NotNull(image);
        Assert.Equal((os, architecture), (image.Os, image.Architecture));
    }

    [Fact]
    public async Task AProviderWithoutAPcMakesNoArchitectureClaim()
    {
        var (text, image) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(
            LocalizationTests.English, FakeQualifiedHumanSandboxTrialAvailability.Instance, Summary(), () => { },
            _ => Task.FromResult(Inspect(localId, "linux", "amd64")), CancellationToken.None);

        Assert.Null(text);
        Assert.NotNull(image);
    }

    // However the trial is started, the view model refuses an image for another processor before the review.
    [Fact]
    public async Task TheTrialRefusesAnImageForAnotherProcessorBeforeAnyReviewOrSandbox()
    {
        var manager = new NeverManager();
        var confirmation = new CountingConfirmation();
        var consent = new AgentSandboxConsent(new AgentSandboxSession(), new RefusingDialogs(), new InlineDispatcher());
        var vm = new HumanSandboxTrialViewModel(manager, consent, LocalizationTests.English, PodWinChannelCapabilities.Direct,
            confirmation, new ProviderWithPc(RuntimeArchitecture.Arm64))
        {
            SelectedImage = new(localId, "registry.example/pod", "latest", []) { Os = "linux", Architecture = "amd64" }
        };

        await vm.RunAsync(CancellationToken.None);

        Assert.True(vm.HasError);
        Assert.Equal(x64OnArmNotice, vm.Status);
        Assert.Equal(0, confirmation.Calls);
        Assert.Equal((0, 0), (manager.ListCalls, manager.CreateCalls));
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Sandbox);

        // The same image on a PC that it is built for goes on to the review.
        vm.SelectedImage = new(localId, "registry.example/pod", "latest", []) { Os = "linux", Architecture = "arm64" };
        await vm.RunAsync(CancellationToken.None);
        Assert.Equal(1, confirmation.Calls);
    }

    private static ImageSummary Summary() => new(localId, "registry.example/pod", "latest", "1 MB");

    private static ImageInspect Inspect(string id, string os, string architecture) => new()
    {
        Id = id, RepoTags = ["registry.example/pod:latest"], RepoDigests = [],
        Parent = "", Comment = "", Created = "", Author = "", Architecture = architecture, Os = os, Size = 1,
    };

    // A provider that is qualified and has a PC of its own, as the production provider has on a PC that a table covers.
    private sealed class ProviderWithPc(RuntimeArchitecture architecture) : IHumanSandboxTrialAvailability
    {
        public HumanSandboxTrialPc? Pc => new(architecture, 28000);

        public EnvironmentCapabilitySummary? Evaluate() => new(
            EnvironmentCapabilityAction.AgentSandboxCreation, EnvironmentCapabilityStatus.Supported,
            EnvironmentCapabilityReason.Reviewed);
    }

    private sealed class CountingConfirmation : IHumanSandboxTrialConfirmation
    {
        public int Calls { get; private set; }

        public Task<HumanSandboxTrialProposal?> ConfirmAsync(HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Calls++;
            return Task.FromResult<HumanSandboxTrialProposal?>(null);
        }
    }

    private sealed class NeverManager : ISandboxManager, ISandboxUserOperations
    {
        public event EventHandler? Changed { add { } remove { } }
        public int ListCalls { get; private set; }
        public int CreateCalls { get; private set; }

        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token)
        {
            CreateCalls++;
            throw new NotSupportedException();
        }
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            ListCalls++;
            return Task.FromResult(ImmutableArray<SandboxInstance>.Empty);
        }
        public Task KillAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.CompletedTask;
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
    {
        public bool TryEnqueue(Action action)
        {
            action();
            return true;
        }
    }
}
