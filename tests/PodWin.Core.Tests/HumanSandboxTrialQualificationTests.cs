using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
    // Re-pointed from the old "passed null observation" expectation: no retained observation is available,
    // even though the reviewed CLI client version is present in discovery.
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
            () => new RuntimeEnvironment("3.0.5", "3.0.5", []), Observed(store), WslcSdk.PackageVersion, 19045,
            RuntimeArchitecture.X64, RuntimeChannelOf(store), true);
        Assert.Equal(EnvironmentCapabilityReason.HostNotQualified, oldBuild.Evaluate()!.Reason);
        var unsupportedChannel = new DiscoveredHumanSandboxTrialAvailability(
            () => new RuntimeEnvironment("3.0.5", "3.0.5", []), Observed(store), WslcSdk.PackageVersion, 26300,
            RuntimeArchitecture.X64, RuntimeChannelOf(store), false);
        Assert.Equal(EnvironmentCapabilityReason.ChannelNotSupported, unsupportedChannel.Evaluate()!.Reason);
    }

    // The trial is on for x64 and ARM64 from the oldest row of each on, between the rows and newer, because the owner's rule lets
    // a newer Windows build run like a newer WSLc version. HumanSandboxTrialGateTests holds every row.
    [Theory]
    [InlineData(RuntimeArchitecture.Arm64, 26000, false)]
    [InlineData(RuntimeArchitecture.Arm64, 26100, true)]
    [InlineData(RuntimeArchitecture.Arm64, 26300, true)]
    [InlineData(RuntimeArchitecture.Arm64, 28000, true)]
    [InlineData(RuntimeArchitecture.X64, 26000, false)]
    [InlineData(RuntimeArchitecture.X64, 26120, true)]
    [InlineData(RuntimeArchitecture.X64, 26220, true)]
    [InlineData(RuntimeArchitecture.X64, 28000, true)]
    [InlineData(RuntimeArchitecture.X64, 26400, true)]
    [InlineData(RuntimeArchitecture.X64, 28100, true)]
    public void TheTrialIsOnFromTheOldestRowOfEachProcessorOn(
        RuntimeArchitecture architecture, int build, bool qualified)
    {
        foreach (var store in new[] { false, true })
        {
            var provider = new DiscoveredHumanSandboxTrialAvailability(
                () => new RuntimeEnvironment("3.0.5", "3.0.5", []), Observed(store), WslcSdk.PackageVersion, build,
                architecture, RuntimeChannelOf(store), true);
            Assert.Equal(qualified, HumanSandboxTrialQualification.IsQualified(provider));
            if (!qualified)
                Assert.Equal(EnvironmentCapabilityReason.HostNotQualified, provider.Evaluate()!.Reason);
        }
    }

    [Theory]
    [InlineData(RuntimeArchitecture.Arm64, 28000)]
    [InlineData(RuntimeArchitecture.X64, 28000)]
    [InlineData(RuntimeArchitecture.X64, 19045)]
    public void UnsupportedChannelIsReportedBeforeAnOutOfSetHost(RuntimeArchitecture architecture, int build)
    {
        foreach (var store in new[] { false, true })
        {
            var provider = new DiscoveredHumanSandboxTrialAvailability(
                () => new RuntimeEnvironment("3.0.5", "3.0.5", []), Observed(store), WslcSdk.PackageVersion, build,
                architecture, RuntimeChannelOf(store), false);
            Assert.Equal(EnvironmentCapabilityReason.ChannelNotSupported, provider.Evaluate()!.Reason);
        }
    }

    [Theory]
    [InlineData(26100)]
    [InlineData(26200)]
    [InlineData(26300)]
    public void TrialStillQualifiesOnX64ForTheOriginallyReviewedBuilds(int build)
    {
        foreach (var store in new[] { false, true })
        {
            var provider = new DiscoveredHumanSandboxTrialAvailability(
                () => new RuntimeEnvironment("3.0.5", "3.0.5", []), Observed(store), WslcSdk.PackageVersion, build,
                RuntimeArchitecture.X64, RuntimeChannelOf(store), true);
            Assert.True(HumanSandboxTrialQualification.IsQualified(provider));
        }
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

    // CF-N1: the only page inspection is the helper's lambda, so an unavailable trial cannot prefetch one (R1b).
    [Fact]
    public void ImagesPageInspectsOnlyInsideTheQualificationHelperLambda()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs").ReplaceLineEndings("\n");
        var run = Between(page, "private async Task TryInSandboxAsync(", "private async void HumanSandboxTrialResult_Click");

        Assert.True(run.IndexOf("InspectIfQualifiedAsync(", StringComparison.Ordinal) <
            run.IndexOf("pages.InspectImageAsync(", StringComparison.Ordinal));
        Assert.Contains("_ => pages.InspectImageAsync(row.Image, lifetime)", run, StringComparison.Ordinal);
        Assert.DoesNotContain("await pages.InspectImageAsync(", run, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.FromResult", run, StringComparison.Ordinal);
    }

    private static string Between(string source, string start, string end)
    {
        var first = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(first >= 0, start);
        var last = source.IndexOf(end, first + start.Length, StringComparison.Ordinal);
        Assert.True(last >= 0, end);
        return source[first..last];
    }

    private static DiscoveredHumanSandboxTrialAvailability Discovered(
        bool store, RuntimeEnvironment? environment, NativeRuntimeObservationState? observation = null) =>
        new(() => environment, observation ?? new(), WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64,
            RuntimeChannelOf(store), true);

    // An observation under the state's current generation; observedChannel defaults to the provider's.
    private static NativeRuntimeObservationState Observed(
        bool store, string version = "3.0.5", string client = "3.0.5", RuntimeChannel? observedChannel = null)
    {
        var state = new NativeRuntimeObservationState();
        state.Accept(new(NativeRuntimeObservationStatus.Observed, state.Generation, new NativeRuntimeObservation(
            version, DateTimeOffset.UnixEpoch, observedChannel ?? RuntimeChannelOf(store), state.Generation, client)));
        return state;
    }

    // D1: the CLI client version, reviewed or not, never stands in for a missing or failed observation.
    [Theory, MemberData(nameof(Channels))]
    public void NoCurrentObservationIsNotCheckedWhateverTheClientVersionOrOutcome(bool store)
    {
        var environment = new RuntimeEnvironment("3.0.5", "3.0.5", []);
        var states = new List<NativeRuntimeObservationState> { new() };
        foreach (var status in new[] { NativeRuntimeObservationStatus.Failed, NativeRuntimeObservationStatus.TimedOut,
                     NativeRuntimeObservationStatus.Incomplete, NativeRuntimeObservationStatus.ReadInProgress })
        {
            var state = new NativeRuntimeObservationState();
            state.Accept(new(status, state.Generation));
            states.Add(state);
        }
        foreach (var state in states)
        {
            var summary = Discovered(store, environment, state).Evaluate();
            Assert.Equal(EnvironmentCapabilityStatus.NotChecked, summary!.Status);
            Assert.Equal(EnvironmentCapabilityReason.RuntimeNotObserved, summary.Reason);
        }
    }

    // D2: only a current observation for this discovery and channel qualifies; each invalidation reverts it.
    [Theory, MemberData(nameof(Channels))]
    public void OnlyACurrentObservationForThisDiscoveryAndChannelQualifies(bool store)
    {
        var environment = new RuntimeEnvironment("3.0.5", "3.0.5", []);
        var state = Observed(store);
        var provider = Discovered(store, environment, state);
        Assert.True(HumanSandboxTrialQualification.IsQualified(provider));
        Assert.Null(HumanSandboxTrialQualification.UnavailableText(LocalizationTests.English, provider));

        Assert.False(HumanSandboxTrialQualification.IsQualified(
            Discovered(store, environment, Observed(store, version: "3.0.2", client: "3.0.5"))));
        Assert.False(HumanSandboxTrialQualification.IsQualified(
            Discovered(store, environment, Observed(store, observedChannel: RuntimeChannelOf(!store)))));
        Assert.False(HumanSandboxTrialQualification.IsQualified(
            Discovered(store, new RuntimeEnvironment("3.0.4", "3.0.4", []), state)));
        state.AdvanceNativeObservationGeneration();
        Assert.False(HumanSandboxTrialQualification.IsQualified(provider));
    }

    // D3 wiring proof with fakes: a real observation reaches the view model through the production provider.
    [Theory, MemberData(nameof(Channels))]
    public async Task ObservedProviderQualifiesTheViewModelAndRunReachesConsent(bool store)
    {
        var rig = new Rig(Channel(store), Discovered(
            store, new RuntimeEnvironment("3.0.5", "3.0.5", []), Observed(store)));

        Assert.True(rig.ViewModel.IsAvailable);
        await rig.ViewModel.RunAsync(CancellationToken.None);
        Assert.Equal(1, rig.Confirmation.Calls);
        Assert.Equal(0, rig.Manager.CreateCalls);
    }

    // D6: reading availability never observes, discovers or reaches a probe.
    [Theory, MemberData(nameof(Channels))]
    public async Task ReadingAvailabilityPerformsNoObservationOrProbeIo(bool store)
    {
        var channel = Channel(store);
        var probe = new CountingProbe();
        var runner = new CountingRunner();
        var prerequisites = new FakeRuntimePrerequisites();
        var client = new WslcClient(runner);
        var observer = new NativeRuntimeObserver(probe, channel,
            new(26300, RuntimeArchitecture.X64, WslcSdk.PackageVersion), TimeProvider.System, TimeSpan.FromSeconds(5));
        var main = new MainViewModel(client, NullLogger<MainViewModel>.Instance, LocalizationTests.English,
            prerequisites, null, observer)
        {
            Environment = new("3.0.5", "3.0.5", [])
        };
        await using var services = new ServiceCollection()
            .AddSingleton(main)
            .AddSingleton(channel)
            .AddSingleton(observer)
            .AddSingleton(client)
            .AddSingleton<ICommandRunner>(runner)
            .AddSingleton<ISdkPrerequisiteProbe>(probe)
            .AddSingleton<IRuntimePrerequisites>(prerequisites)
            .AddHumanSandboxTrialAvailability(WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannelOf(store))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var availability = services.GetRequiredService<IHumanSandboxTrialAvailability>();

        Assert.False(HumanSandboxTrialQualification.IsQualified(availability));
        Assert.Equal((0, 0, 0), (probe.Calls, runner.Calls, prerequisites.Calls.Count));
        var outcome = await main.ObserveNativeRuntimeAsync(CancellationToken.None);
        Assert.Equal(NativeRuntimeObservationStatus.Observed, outcome.Status);
        main.NativeRuntime.Accept(outcome);

        Assert.Equal((1, 0, 0), (probe.Calls, runner.Calls, prerequisites.Calls.Count));
        Assert.True(HumanSandboxTrialQualification.IsQualified(availability));
        for (var i = 0; i < 100; i++)
        {
            _ = availability.Evaluate();
            _ = HumanSandboxTrialQualification.IsQualified(availability);
            _ = HumanSandboxTrialQualification.UnavailableText(LocalizationTests.English, availability);
            _ = new Rig(channel, availability).ViewModel.IsAvailable;
        }

        Assert.Equal((1, 0, 0), (probe.Calls, runner.Calls, prerequisites.Calls.Count));
        var composition = SourceTree.ReadCode(@"src\PodWin.App\HumanSandboxTrialComposition.cs");
        var code = SourceTree.ReadCode(
            @"src\PodWin.Presentation\HumanSandboxTrialAvailability.cs") + "\n" + composition;
        foreach (var forbidden in new[] { "ObserveAsync", "ObserveNativeRuntimeAsync", "ReadAsync", "CheckAsync",
                     "DiscoverAsync", "DiscoverCommand", "RunAsync", "Probe", "Observer", "GetService", "Task.Run",
                     "StartNew", "ThreadPool", "Timer", "Delay", "Yield", "DateTime", "TimeProvider" })
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
        Assert.DoesNotContain("#", composition, StringComparison.Ordinal);
    }

    [Theory, MemberData(nameof(Channels))]
    public async Task ProductionCompositionForwardsAvailabilityNotificationsSynchronously(bool store)
    {
        await using var composition = Compose(store);
        var trial = new Rig(composition.Channel, composition.Availability).ViewModel;
        var changed = new List<(string Name, bool Value)>();
        var commandChanges = 0;
        trial.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(trial.IsAvailable) or nameof(trial.CanRun))
                changed.Add((e.PropertyName!, e.PropertyName == nameof(trial.IsAvailable)
                    ? trial.IsAvailable : trial.CanRun));
        };
        trial.RunCommand.CanExecuteChanged += (_, _) => commandChanges++;
        trial.ActivateAvailability();

        var outcome = await composition.Main.ObserveNativeRuntimeAsync(CancellationToken.None);
        composition.Main.NativeRuntime.Accept(outcome);

        Assert.Equal(new[] { (nameof(trial.IsAvailable), true), (nameof(trial.CanRun), true) }, changed);
        Assert.Equal(1, commandChanges);
        Assert.Equal((1, 0, 0), composition.Counts);
        trial.DeactivateAvailability();
        changed.Clear();
        commandChanges = 0;
        composition.Main.NativeRuntime.Invalidate();
        Assert.Empty(changed);
        Assert.Equal(0, commandChanges);
    }

    [Theory, MemberData(nameof(Channels))]
    public async Task MenuOpenedWhileQualifiedRevalidatesAtClickAndFailsClosedAfterLoss(bool store)
    {
        await using var composition = Compose(store);
        var outcome = await composition.Main.ObserveNativeRuntimeAsync(CancellationToken.None);
        composition.Main.NativeRuntime.Accept(outcome);
        var strings = LocalizationTests.English;
        Assert.Null(HumanSandboxTrialQualification.UnavailableText(strings, composition.Availability));
        Assert.Equal((1, 0, 0), composition.Counts);
        var inspections = 0;
        var resolving = 0;
        async Task ClickAsync()
        {
            var (text, image) = await HumanSandboxTrialLaunchFlow.InspectIfQualifiedAsync(strings,
                composition.Availability, Summary(), () => resolving++,
                _ => { inspections++; return Task.FromResult<ImageInspect>(null!); }, CancellationToken.None);
            Assert.Equal(HumanSandboxTrialQualification.UnavailableText(strings, composition.Availability), text);
            Assert.NotNull(text);
            Assert.Null(image);
            Assert.Equal(0, inspections);
            Assert.Equal(0, resolving);
            Assert.Equal((1, 0, 0), composition.Counts);
        }

        composition.Main.NativeRuntime.AdvanceNativeObservationGeneration();
        composition.Main.Environment = null;
        await ClickAsync();
        composition.Main.Environment = new("3.0.5", "3.0.5", []);
        await ClickAsync();
        composition.Main.NativeRuntime.Invalidate();
        await ClickAsync();

        var rig = new Rig(composition.Channel, composition.Availability);
        await rig.ViewModel.RunAsync(CancellationToken.None);
        Assert.True(rig.ViewModel.HasError);
        Assert.Equal(HumanSandboxTrialQualification.UnavailableText(strings, composition.Availability),
            rig.ViewModel.Status);
        Assert.Equal(0, rig.Confirmation.Calls);
        Assert.Equal(0, rig.Manager.CreateCalls);
        Assert.Equal((1, 0, 0), composition.Counts);
    }

    // CF-N2: Direct and Store both register the production provider over the retained observation.
    [Fact]
    public void ProductionRegistrationUsesTheObservedProviderInBothChannels()
    {
        const string registration = "services.AddHumanSandboxTrialFactory();\n" +
            "        services.AddHumanSandboxTrialAvailability(\n" +
            "            WslcSdk.PackageVersion, Environment.OSVersion.Version.Build, HostArchitecture.Current(), " +
            "DistributionChannel);";
        var app = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var sandboxes = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs").ReplaceLineEndings("\n");
        const string pattern =
            @"<\s*IHumanSandboxTrialAvailability\b|typeof\s*\(\s*IHumanSandboxTrialAvailability\b|" +
            @"\(\s*IHumanSandboxTrialAvailability\s*\)|new\s+DiscoveredHumanSandboxTrialAvailability\b|" +
            @"\bAddHumanSandboxTrialAvailability\s*\(";

        Assert.Contains(registration, sandboxes, StringComparison.Ordinal);
        Assert.Contains("AddSandboxServices(", SourceTree.Read(@"src\PodWin.App\AppServices.cs"),
            StringComparison.Ordinal);
        var registrations = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(file => (File: Path.GetFileName(file), Count: Regex.Count(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(file)), pattern,
                RegexOptions.CultureInvariant)))
            .Where(item => item.Count > 0)
            .Select(item => $"{item.File}:{item.Count}")
            .Order(StringComparer.Ordinal);
        Assert.Equal("AppServices.Sandboxes.cs:1, AppServices.cs:1, HumanSandboxTrialComposition.cs:3",
            string.Join(", ", registrations));
    }

    private sealed class CountingProbe : ISdkPrerequisiteProbe
    {
        public int Calls { get; private set; }
        public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new SdkPrerequisiteSnapshot("3.0.5", []));
        }
    }

    private sealed class CountingRunner : ICommandRunner
    {
        public int Calls { get; private set; }

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromException<CommandResult>(
                new InvalidOperationException("The protected reads must not run commands."));
        }
    }

    private static Composition Compose(bool store)
    {
        var channel = Channel(store);
        var probe = new CountingProbe();
        var runner = new CountingRunner();
        var prerequisites = new FakeRuntimePrerequisites();
        var client = new WslcClient(runner);
        var observer = new NativeRuntimeObserver(probe, channel,
            new(26300, RuntimeArchitecture.X64, WslcSdk.PackageVersion), TimeProvider.System, TimeSpan.FromSeconds(5));
        var main = new MainViewModel(client, NullLogger<MainViewModel>.Instance, LocalizationTests.English,
            prerequisites, null, observer) { Environment = new("3.0.5", "3.0.5", []) };
        var services = new ServiceCollection()
            .AddSingleton(main).AddSingleton(channel).AddSingleton(observer).AddSingleton(client)
            .AddSingleton<ICommandRunner>(runner).AddSingleton<ISdkPrerequisiteProbe>(probe)
            .AddSingleton<IRuntimePrerequisites>(prerequisites)
            .AddHumanSandboxTrialAvailability(WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannelOf(store))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        return new(main, services.GetRequiredService<IHumanSandboxTrialAvailability>(), channel,
            probe, runner, prerequisites, services);
    }

    private sealed record Composition(
        MainViewModel Main, IHumanSandboxTrialAvailability Availability, PodWinChannelCapabilities Channel,
        CountingProbe Probe, CountingRunner Runner, FakeRuntimePrerequisites Prerequisites,
        ServiceProvider Services) : IAsyncDisposable
    {
        public (int Probe, int Runner, int Prerequisites) Counts =>
            (Probe.Calls, Runner.Calls, Prerequisites.Calls.Count);
        public ValueTask DisposeAsync() => Services.DisposeAsync();
    }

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
