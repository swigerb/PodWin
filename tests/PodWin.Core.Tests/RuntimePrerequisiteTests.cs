using System.ComponentModel;
using System.Runtime.InteropServices;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RuntimePrerequisiteTests
{
    private static readonly string[] approvedHelpHosts = ["learn.microsoft.com", "github.com", "apps.microsoft.com"];
    private static readonly RuntimeCapabilityContext qualified = new(
        "3.0.4.0", null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData("WSL version: 2.9.3.0\r\nKernel version: 6.6.1", "2.9.3.0")]
    [InlineData("\uFEFFWSL-Version: 3.0.4.0\r\nKernel-Version: 6.6.1", "3.0.4.0")]
    [InlineData("Version WSL : 2.9.3", "2.9.3")]
    [InlineData("old WSL\r\nKernel version: 6.6.1", null)]
    [InlineData("WSL version: unknown\r\nKernel version: 6.6.1", null)]
    [InlineData("WSL version: 2.9.3-preview", null)]
    [InlineData("WSL version: 99999999999.0.0", null)]
    [InlineData("", null)]
    public void ParsesOnlyTheFirstPackageVersionLine(string text, string? expected) =>
        Assert.Equal(expected, RuntimePrerequisites.ParseWslVersion(text)?.ToString());

    [Theory]
    [InlineData("3.1.0.0", 26300, "3.1.0", true, true)]
    [InlineData("3.1.1", 26300, "3.1.0.1", true, true)]
    [InlineData("3.1.0", 26300, "3.0.5", true, false)]
    [InlineData("3.0.5", 26300, "3.1.0", false, false)]
    [InlineData("3.1.0", 26100, "3.1.0", true, true)]
    [InlineData("3.1.0", 28000, "3.1.0", true, true)]
    [InlineData("3.1.0", 26099, "3.1.0", false, false)]
    public async Task StoreLoadDefersOnlyTheInstalledRuntimeCheck(
        string client, int build, string runtime, bool readsTheRuntime, bool ready)
    {
        // Load reads nothing from the runtime until it is proven with the bundled SDK.
        var proven = ImageLoadQualification.IsProvenWith(WslcSdk.PackageVersion);
        var context = new RuntimeCapabilityContext(client, null, WslcSdk.PackageVersion, build, RuntimeArchitecture.X64, RuntimeChannel.Store);
        var sdk = new FakeSdk { Version = runtime };
        var report = await new RuntimePrerequisites(() => context, new FakeWsl(), sdk)
            .CheckAsync(RuntimeOperation.LoadImage, default);
        Assert.Equal(proven && readsTheRuntime ? 1 : 0, sdk.Calls);
        Assert.Equal(proven && ready, report.IsReady);
    }

    [Theory]
    [InlineData("2.9.2", PrerequisiteFailure.WslTooOld)]
    [InlineData("unknown", PrerequisiteFailure.WslVersionUnknown)]
    public async Task WslFeatureMinimumIsSeparateFromReviewedRuntime(string version, PrerequisiteFailure failure)
    {
        var sdk = new FakeSdk();
        var report = await Checker(new FakeWsl($"WSL version: {version}"), sdk).CheckAsync(RuntimeOperation.Discover, default);
        Assert.Equal(failure, Assert.Single(report.Issues).Failure);
        Assert.Equal(0, sdk.Calls);
        AssertActionable(report);
    }

    [Theory]
    [InlineData(RuntimeComponent.VirtualMachinePlatform, PrerequisiteFailure.PlatformMissing)]
    [InlineData(RuntimeComponent.WslPackage, PrerequisiteFailure.WslPackageMissing)]
    [InlineData(RuntimeComponent.SdkNeedsUpdate, PrerequisiteFailure.SdkNeedsUpdate)]
    [InlineData(RuntimeComponent.Unknown, PrerequisiteFailure.UnknownComponent)]
    [InlineData((RuntimeComponent)99, PrerequisiteFailure.UnknownComponent)]
    public async Task EachComponentBlocksAndHasDistinctSafeHelp(RuntimeComponent component, PrerequisiteFailure failure)
    {
        var report = await Checker(new FakeWsl(), new FakeSdk { Components = [component] })
            .CheckAsync(RuntimeOperation.CreateStartEnvironment, default);
        Assert.Equal(failure, Assert.Single(report.Issues).Failure);
        AssertActionable(report);
    }

    [Theory]
    [InlineData(PrerequisiteFailure.Configuration, "reviewed requirements")]
    [InlineData(PrerequisiteFailure.WslcMissing, "WSLc executable was not found")]
    [InlineData(PrerequisiteFailure.WslMissing, "Windows WSL executable was not found")]
    [InlineData(PrerequisiteFailure.WslVersionUnknown, "WSL package version could not be read")]
    [InlineData(PrerequisiteFailure.WslTooOld, "2.9.3 minimum")]
    [InlineData(PrerequisiteFailure.PlatformMissing, "Virtual Machine Platform")]
    [InlineData(PrerequisiteFailure.WslPackageMissing, "Microsoft WSL package is missing")]
    [InlineData(PrerequisiteFailure.SdkNeedsUpdate, "Check the Microsoft Store for a PodWin update")]
    [InlineData(PrerequisiteFailure.UnknownComponent, "missing component PodWin does not recognize")]
    [InlineData(PrerequisiteFailure.HostProbe, "could not read Windows or WSLc system details")]
    [InlineData(PrerequisiteFailure.WslProbe, "version query failed or timed out")]
    [InlineData(PrerequisiteFailure.SdkProbe, "component check could not complete")]
    public void EveryFailureHasSpecificMessageAndRecovery(PrerequisiteFailure failure, string expected)
    {
        var report = new RuntimePrerequisiteReport([new(failure)]);
        var notice = DiscoveryNotice.FromPrerequisites(LocalizationTests.English, report);
        Assert.Contains(expected, Assert.Single(notice.Checklist).Detail);
        AssertActionable(report);
    }

    [Fact]
    public async Task MultipleMissingComponentsRemainACollectionNotFlags()
    {
        var report = await Checker(new FakeWsl(), new FakeSdk
        {
            Components = [RuntimeComponent.VirtualMachinePlatform, RuntimeComponent.WslPackage, RuntimeComponent.SdkNeedsUpdate]
        }).CheckAsync(RuntimeOperation.CreateStartEnvironment, default);
        Assert.Equal([PrerequisiteFailure.PlatformMissing, PrerequisiteFailure.WslPackageMissing, PrerequisiteFailure.SdkNeedsUpdate],
            report.Issues.Select(issue => issue.Failure));
        var notice = DiscoveryNotice.FromPrerequisites(LocalizationTests.English, report);
        Assert.Equal(3, notice.Checklist.Count);
        Assert.Contains(notice.Checklist, item => item.Detail.Contains("Virtual Machine Platform", StringComparison.Ordinal));
        Assert.Contains(notice.Checklist, item => item.Detail.Contains("Microsoft WSL package", StringComparison.Ordinal));
        Assert.Contains(notice.Checklist, item => item.Detail.Contains("PodWin update", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Inventory, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.CreateStartEnvironment, true)]
    [InlineData("3.0.5", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Inventory, true)]
    [InlineData("3.0.6", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Inventory, true)]
    [InlineData("3.1.0", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Inventory, true)]
    [InlineData("3.0.2", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Inventory, false)]
    [InlineData(null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Discover, false)]
    [InlineData("3.0.4", 22000, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Discover, false)]
    [InlineData("3.0.4", null, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Discover, false)]
    [InlineData("3.0.4", 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.CreateStartEnvironment, false)]
    [InlineData("3.0.4", 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Discover, true)]
    [InlineData("3.0.4", 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Inventory, true)]
    [InlineData("3.0.4", 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.Logs, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, RuntimeOperation.Inventory, true)]
    [InlineData("3.0.4", 28000, RuntimeArchitecture.Arm64, RuntimeChannel.Store, RuntimeOperation.CreateStartEnvironment, true)]
    [InlineData("3.0.4", 28100, RuntimeArchitecture.X64, RuntimeChannel.Direct, RuntimeOperation.CreateStartEnvironment, true)]
    [InlineData("3.0.4", 26400, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, RuntimeOperation.CreateStartEnvironment, true)]
    [InlineData("3.0.4", 26099, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, RuntimeOperation.CreateStartEnvironment, false)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.Unknown, RuntimeChannel.Direct, RuntimeOperation.Inventory, false)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, RuntimeChannel.Unknown, RuntimeOperation.Discover, false)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, RuntimeChannel.Store, RuntimeOperation.CreateStartEnvironment, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, RuntimeChannel.Store, RuntimeOperation.Discover, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, RuntimeChannel.Store, RuntimeOperation.Inventory, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.X64, RuntimeChannel.Store, RuntimeOperation.Logs, true)]
    public async Task QualificationUsesAVersionFloorAndKeepsHostGates(
        string? version, int? build, RuntimeArchitecture architecture, RuntimeChannel channel, RuntimeOperation operation, bool ready)
    {
        var wsl = new FakeWsl();
        var sdk = new FakeSdk();
        var checker = new RuntimePrerequisites(() => qualified with
        {
            ClientVersion = version, WindowsBuild = build, Architecture = architecture, Channel = channel
        }, wsl, sdk);
        var report = await checker.CheckAsync(operation, default);
        Assert.Equal(ready, report.IsReady);
        if (!ready)
        {
            var expectedFailure = architecture == RuntimeArchitecture.Unknown
                ? PrerequisiteFailure.UnsupportedArchitecture
                : PrerequisiteFailure.Configuration;
            Assert.All(report.Issues, issue => Assert.Equal(expectedFailure, issue.Failure));
            if (expectedFailure == PrerequisiteFailure.Configuration)
                AssertActionable(report);
            Assert.Empty(wsl.Calls);
            Assert.Equal(0, sdk.Calls);
        }
        else
        {
            Assert.Equal(["--version"], Assert.Single(wsl.Calls));
            Assert.Equal(RuntimeCapabilities.Evaluate(qualified, operation).Route == RuntimeRoute.SdkOwner ? 1 : 0, sdk.Calls);
        }
    }

    [Theory]
    [InlineData(Architecture.X86, Architecture.X86)]
    [InlineData(Architecture.Arm, Architecture.Arm)]
    [InlineData(Architecture.X64, Architecture.X86)]
    public async Task UnrecognizedArchitectureReturnsTheNoticeBeforeReadingTheWslcContextOrProbing(
        Architecture osArchitecture, Architecture processArchitecture)
    {
        var contextRead = false;
        var wsl = new FakeWsl();
        var sdk = new FakeSdk();
        var architecture = HostArchitecture.Map(osArchitecture, processArchitecture);
        Assert.Equal(RuntimeArchitecture.Unknown, architecture);
        var checker = new RuntimePrerequisites(
            () =>
            {
                contextRead = true;
                throw new FileNotFoundException("private WSLc path");
            },
            wsl,
            sdk,
            () => architecture);

        foreach (var operation in new[] { RuntimeOperation.Discover, RuntimeOperation.CreateStartEnvironment })
        {
            var report = await checker.CheckAsync(operation, default);
            var issue = Assert.Single(report.Issues);
            Assert.Equal(PrerequisiteFailure.UnsupportedArchitecture, issue.Failure);
            Assert.Null(issue.Detail);
            Assert.Null(issue.HResult);

            var notice = DiscoveryNotice.FromPrerequisites(LocalizationTests.English, report);
            var item = Assert.Single(notice.Checklist);
            Assert.Equal("Container features are unavailable on this processor architecture", item.Title);
            Assert.Equal(
                "PodWin could not recognize this PC's processor architecture, so container features that use " +
                "the WSLc runtime are unavailable. PodWin has not changed anything on this PC. " +
                "You can still review PodWin settings and local diagnostics, and read the offline user guide.",
                item.Detail);
            Assert.Equal("Unavailable in this version", item.Status);
            Assert.Equal("Discover", notice.ActionLabel);
            Assert.False(notice.CanRetryPrerequisites);
            Assert.False(notice.HasHelpLink);
            Assert.False(item.HasHelpLink);
            Assert.DoesNotContain("Arm64", item.Title + item.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Check again", item.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("setup", item.Detail, StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(contextRead);
        Assert.Empty(wsl.Calls);
        Assert.Equal(0, sdk.Calls);
    }

    [Theory]
    [InlineData(Architecture.Arm64, Architecture.Arm64)]
    [InlineData(Architecture.Arm64, Architecture.X64)]
    public async Task Arm64HostsAreNotRefusedByTheArchitecturePrecheck(
        Architecture osArchitecture, Architecture processArchitecture)
    {
        var contextRead = false;
        var wsl = new FakeWsl();
        var architecture = HostArchitecture.Map(osArchitecture, processArchitecture);
        var checker = new RuntimePrerequisites(
            () =>
            {
                contextRead = true;
                return qualified with { Architecture = architecture };
            },
            wsl,
            new FakeSdk(),
            () => architecture);

        var report = await checker.CheckAsync(RuntimeOperation.Discover, default);
        Assert.True(report.IsReady);
        Assert.True(contextRead);
        Assert.Equal(["--version"], Assert.Single(wsl.Calls));
    }

    [Fact]
    public async Task X64KeepsTheExistingConfigurationFailureAndRetryText()
    {
        var wsl = new FakeWsl();
        var sdk = new FakeSdk();
        var checker = new RuntimePrerequisites(
            () => qualified with { ClientVersion = "3.0.2" }, wsl, sdk, () => RuntimeArchitecture.X64);

        var report = await checker.CheckAsync(RuntimeOperation.Discover, default);
        var issue = Assert.Single(report.Issues);
        Assert.Equal(PrerequisiteFailure.Configuration, issue.Failure);
        Assert.Equal(
            "WSLc client version is older than the minimum supported 3.0.3.",
            issue.Detail);

        var notice = DiscoveryNotice.FromPrerequisites(LocalizationTests.English, report);
        var item = Assert.Single(notice.Checklist);
        Assert.Equal("Runtime configuration is not qualified", item.Title);
        Assert.Equal(
            "WSLc client version is older than the minimum supported 3.0.3. " +
            "Review Microsoft WSLc setup guidance and choose Check again; make any environment changes outside PodWin.",
            item.Detail);
        Assert.Equal("Retry discovery", notice.ActionLabel);
        Assert.True(notice.CanRetryPrerequisites);
        Assert.True(notice.HasHelpLink);
        Assert.Empty(wsl.Calls);
        Assert.Equal(0, sdk.Calls);
    }

    [Theory]
    [InlineData("3.0.2", "3.0.3")]
    [InlineData("unknown", "3.0.3")]
    [InlineData("3.0.4", "3.0.4")]
    [InlineData("3.0.4", null)]
    public async Task RuntimeAndSdkVersionsAreIndependentlyQualified(string runtime, string? package)
    {
        var checker = new RuntimePrerequisites(() => qualified with { SdkPackageVersion = package },
            new FakeWsl(), new FakeSdk { Version = runtime });
        var report = await checker.CheckAsync(RuntimeOperation.CreateStartEnvironment, default);
        Assert.False(report.IsReady);
        Assert.Contains(report.Issues, issue => issue.Failure == PrerequisiteFailure.Configuration);
        AssertActionable(report);
    }

    [Fact]
    public async Task DuplicateConfigurationFailuresKeepDistinctDetailsAndHelpIds()
    {
        var checker = new RuntimePrerequisites(() => qualified, new FakeWsl(), new FakeSdk { Version = "3.0.2" });
        var report = await checker.CheckAsync(RuntimeOperation.CreateStartEnvironment, default);
        var configuration = report.Issues.Where(issue => issue.Failure == PrerequisiteFailure.Configuration).ToArray();
        Assert.Equal(2, configuration.Length);
        Assert.Equal(configuration.Length, configuration.Select(issue => issue.Detail).Distinct().Count());

        var notice = DiscoveryNotice.FromPrerequisites(LocalizationTests.English, report);
        var items = notice.Checklist.Where(item => item.Failure == PrerequisiteFailure.Configuration).ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(configuration, issue =>
            Assert.Single(items, item => item.Detail.Contains(issue.Detail!, StringComparison.Ordinal)));
        Assert.Equal(["PrerequisiteHelpConfiguration", "PrerequisiteHelpConfiguration2"], items.Select(item => item.HelpAutomationId));
        Assert.Equal(notice.Checklist.Count, notice.Checklist.Select(item => item.HelpAutomationId).Distinct().Count());
    }

    [Theory]
    [InlineData(RuntimeOperation.Discover)]
    [InlineData(RuntimeOperation.Inventory)]
    [InlineData(RuntimeOperation.Inspect)]
    [InlineData(RuntimeOperation.Logs)]
    [InlineData(RuntimeOperation.JsonStats)]
    [InlineData(RuntimeOperation.JsonEvents)]
    [InlineData(RuntimeOperation.NetworkInventory)]
    [InlineData(RuntimeOperation.NetworkInspect)]
    [InlineData(RuntimeOperation.VolumeRemove)]
    [InlineData(RuntimeOperation.NetworkRemove)]
    public async Task CliRouteIgnoresSdkOwnerCellsAndNeverActivatesTheSdk(RuntimeOperation operation)
    {
        var wsl = new FakeWsl();
        var sdk = new FakeSdk { Error = new InvalidOperationException("must not run") };
        var checker = new RuntimePrerequisites(() => qualified with
        {
            SdkPackageVersion = null, InstalledRuntimeVersion = null, WindowsBuild = 22621, Channel = RuntimeChannel.Store
        }, wsl, sdk);
        var report = await checker.CheckAsync(operation, default);
        Assert.True(report.IsReady);
        Assert.Equal(["--version"], Assert.Single(wsl.Calls));
        Assert.Equal(0, sdk.Calls);
    }

    [Theory]
    [InlineData(RuntimeOperation.CreateStartEnvironment)]
    [InlineData(RuntimeOperation.PullImage)]
    [InlineData(RuntimeOperation.ContainerCreateStartStopDelete)]
    [InlineData(RuntimeOperation.NonTtyProcess)]
    [InlineData(RuntimeOperation.Gpu)]
    [InlineData(RuntimeOperation.VhdVolumes)]
    public async Task SdkOwnerRouteKeepsEveryNonChannelSdkGateOnTheQualifiedHost(RuntimeOperation operation)
    {
        RuntimeCapabilityContext[] cells =
        [
            qualified with { WindowsBuild = 22621 },
            qualified with { SdkPackageVersion = null }
        ];
        foreach (var cell in cells)
        {
            var wsl = new FakeWsl();
            var sdk = new FakeSdk();
            var report = await new RuntimePrerequisites(() => cell, wsl, sdk).CheckAsync(operation, default);
            Assert.False(report.IsReady);
            Assert.All(report.Issues, issue => Assert.Equal(PrerequisiteFailure.Configuration, issue.Failure));
            Assert.Empty(wsl.Calls);
            Assert.Equal(0, sdk.Calls);
        }
    }

    [Fact]
    public async Task ComponentHealthIsReportedOnTheSdkRouteOnly()
    {
        var sdk = new FakeSdk { Components = [RuntimeComponent.WslPackage] };
        Assert.True((await Checker(new FakeWsl(), sdk).CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.Equal(0, sdk.Calls);
        var owner = await Checker(new FakeWsl(), sdk).CheckAsync(RuntimeOperation.CreateStartEnvironment, default);
        Assert.Equal(PrerequisiteFailure.WslPackageMissing, Assert.Single(owner.Issues).Failure);
        Assert.Equal(1, sdk.Calls);
    }

    [Fact]
    public async Task NewerClientReachesTheWslProbeAndIsReady()
    {
        var wsl = new FakeWsl();
        var sdk = new FakeSdk();
        var report = await new RuntimePrerequisites(() => qualified with
            { ClientVersion = "3.1.0.0", Channel = RuntimeChannel.Store }, wsl, sdk)
            .CheckAsync(RuntimeOperation.Discover, default);
        Assert.True(report.IsReady);
        Assert.Equal(["--version"], Assert.Single(wsl.Calls));
        Assert.Equal(0, sdk.Calls);
    }

    [Fact]
    public async Task NewerRuntimeIsReadyForSdkOperations()
    {
        foreach (var build in new[] { 26100, 26200, 26300 })
        foreach (var operation in new[]
                 {
                     RuntimeOperation.PullImage, RuntimeOperation.CreateStartEnvironment,
                     RuntimeOperation.SandboxStreamProcess
                 })
        {
            var report = await new RuntimePrerequisites(
                () => qualified with
                {
                    ClientVersion = "3.1.0", WindowsBuild = build, Channel = RuntimeChannel.Store
                },
                new FakeWsl(), new FakeSdk { Version = "3.1.0" }).CheckAsync(operation, default);
            Assert.True(report.IsReady, $"{operation} {build}");
        }
    }

    [Fact]
    public async Task BelowFloorRuntimeReportsTheFloorDetail()
    {
        const string host305 =
            "Installed WSLc runtime is missing, malformed, or older than 3.0.3; this OS build requires installed WSLc runtime 3.0.5 or later.";
        const string general =
            "Installed WSLc runtime is missing, malformed, or older than the minimum supported 3.0.3.";
        foreach (var (build, expected) in new[] { (26100, host305), (26300, general) })
        {
            var report = await new RuntimePrerequisites(
                () => qualified with { WindowsBuild = build }, new FakeWsl(),
                new FakeSdk { Version = "3.0.2" }).CheckAsync(RuntimeOperation.PullImage, default);
            Assert.Contains(report.Issues, issue =>
                issue.Failure == PrerequisiteFailure.Configuration && issue.Detail == expected);
        }
    }

    [Fact]
    public async Task Patch5RuntimeIsReadyForGpuWhileTheSdkPinStaysExact()
    {
        var gpuRuntime = await new RuntimePrerequisites(() => qualified, new FakeWsl(), new FakeSdk { Version = "3.0.5" })
            .CheckAsync(RuntimeOperation.Gpu, default);
        Assert.True(gpuRuntime.IsReady);

        var sdkPatch5 = await new RuntimePrerequisites(() => qualified with { SdkPackageVersion = "3.0.5" },
            new FakeWsl(), new FakeSdk { Version = "3.0.4" }).CheckAsync(RuntimeOperation.CreateStartEnvironment, default);
        Assert.False(sdkPatch5.IsReady);
        Assert.Contains(sdkPatch5.Issues, issue => issue.Failure == PrerequisiteFailure.Configuration);
        AssertActionable(sdkPatch5);
    }

    [Theory]
    [InlineData(RuntimeOperation.Gpu, true)]
    [InlineData(RuntimeOperation.VhdVolumes, true)]
    [InlineData(RuntimeOperation.ContainerCreateStartStopDelete, true)]
    [InlineData(RuntimeOperation.NonTtyProcess, true)]
    [InlineData(RuntimeOperation.CreateStartEnvironment, true)]
    [InlineData(RuntimeOperation.PullImage, true)]
    public async Task Patch5ClientReachesEverySdkOperationInBothChannels(
        RuntimeOperation operation, bool ready)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var wsl = new FakeWsl();
            var sdk = new FakeSdk();
            var report = await new RuntimePrerequisites(
                () => Patch5Client with { Channel = channel }, wsl, sdk).CheckAsync(operation, default);
            Assert.Equal(ready, report.IsReady);
            if (ready)
            {
                Assert.Equal(["--version"], Assert.Single(wsl.Calls));
                Assert.Equal(1, sdk.Calls);
            }
            else
            {
                Assert.All(report.Issues, issue => Assert.Equal(PrerequisiteFailure.Configuration, issue.Failure));
                AssertActionable(report);
                Assert.Empty(wsl.Calls);
                Assert.Equal(0, sdk.Calls);
            }
        }
    }

    [Theory]
    [InlineData(26100, "3.0.4", false)]
    [InlineData(26100, "3.0.5", true)]
    [InlineData(26100, "3.1.0", true)]
    [InlineData(26200, "3.0.4", false)]
    [InlineData(26200, "3.0.5", true)]
    [InlineData(26200, "3.1.0", true)]
    public async Task Builds26100And26200RequireRuntime305OrLaterFromTheSdkSnapshot(
        int build, string runtime, bool ready)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var wsl = new FakeWsl();
            var sdk = new FakeSdk { Version = runtime };
            var report = await new RuntimePrerequisites(
                () => Patch5Client with { WindowsBuild = build, Channel = channel },
                wsl,
                sdk).CheckAsync(RuntimeOperation.CreateStartEnvironment, default);

            Assert.Equal(ready, report.IsReady);
            Assert.Equal(["--version"], Assert.Single(wsl.Calls));
            Assert.Equal(1, sdk.Calls);
            if (ready)
            {
                Assert.Empty(report.Issues);
            }
            else
            {
                var issue = Assert.Single(report.Issues);
                Assert.Equal(PrerequisiteFailure.Configuration, issue.Failure);
                Assert.Equal(
                    "SDK execution on this OS build requires the installed WSLc runtime 3.0.5 or later.",
                    issue.Detail);
            }
        }
    }

    [Theory]
    [InlineData(26100, RuntimeOperation.CreateStartEnvironment,
        "Installed WSLc runtime is missing, malformed, or older than 3.0.3; this OS build requires installed WSLc runtime 3.0.5 or later.")]
    [InlineData(26200, RuntimeOperation.ContainerCreateStartStopDelete,
        "Installed WSLc runtime is missing, malformed, or older than 3.0.3; this OS build requires installed WSLc runtime 3.0.5 or later.")]
    [InlineData(26300, RuntimeOperation.PullImage,
        "Installed WSLc runtime is missing, malformed, or older than the minimum supported 3.0.3.")]
    [InlineData(26300, RuntimeOperation.NonTtyProcess,
        "Installed WSLc runtime is missing, malformed, or older than the minimum supported 3.0.3.")]
    public async Task BelowFloorRuntimeGuidanceMatchesTheHostBuild(
        int build, RuntimeOperation operation, string expected)
    {
        var wsl = new FakeWsl();
        var sdk = new FakeSdk { Version = "3.0.2" };
        var report = await new RuntimePrerequisites(
            () => qualified with { WindowsBuild = build }, wsl, sdk).CheckAsync(operation, default);

        Assert.False(report.IsReady);
        Assert.Contains(report.Issues, issue =>
            issue.Failure == PrerequisiteFailure.Configuration && issue.Detail == expected);
        Assert.Equal(["--version"], Assert.Single(wsl.Calls));
        Assert.Equal(1, sdk.Calls);
    }

    [Theory]
    [InlineData(RuntimeChannel.Store, 26300, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 26300, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Store, 26100, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Store, 26200, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 26100, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 26200, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 22000, RuntimeArchitecture.X64, false)]
    [InlineData(RuntimeChannel.Direct, 22621, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Store, 26099, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 26101, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Store, 26199, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 26201, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Store, 26301, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 27000, RuntimeArchitecture.X64, true)]
    [InlineData(RuntimeChannel.Direct, 26300, RuntimeArchitecture.Arm64, true)]
    [InlineData(RuntimeChannel.Store, 28000, RuntimeArchitecture.Arm64, true)]
    [InlineData(RuntimeChannel.Direct, 26300, RuntimeArchitecture.Unknown, false)]
    public async Task Patch5ClientCliReadsRequireAReviewedBuildKnownArchitectureAndAKnownChannel(
        RuntimeChannel channel, int build, RuntimeArchitecture architecture, bool ready)
    {
        RuntimeOperation[] operations =
            [RuntimeOperation.Discover, RuntimeOperation.Inventory, RuntimeOperation.Inspect, RuntimeOperation.Logs,
             RuntimeOperation.JsonStats, RuntimeOperation.JsonEvents, RuntimeOperation.NetworkInventory,
             RuntimeOperation.NetworkInspect];
        foreach (var operation in operations)
        {
            var wsl = new FakeWsl();
            var sdk = new FakeSdk();
            var report = await new RuntimePrerequisites(() => Patch5Client with
            {
                WindowsBuild = build, Architecture = architecture, Channel = channel
            }, wsl, sdk).CheckAsync(operation, default);
            Assert.Equal(ready, report.IsReady);
            if (ready)
            {
                Assert.Equal(["--version"], Assert.Single(wsl.Calls));
            }
            else
            {
                var expectedFailure = architecture == RuntimeArchitecture.Unknown
                    ? PrerequisiteFailure.UnsupportedArchitecture
                    : PrerequisiteFailure.Configuration;
                Assert.All(report.Issues, issue => Assert.Equal(expectedFailure, issue.Failure));
                if (expectedFailure == PrerequisiteFailure.Configuration)
                    AssertActionable(report);
                Assert.Empty(wsl.Calls);
            }
            Assert.Equal(0, sdk.Calls);
        }
    }

    [Fact]
    public async Task Patch5VolumeNetworkAndImageRemovalReachTheProbe()
    {
        var direct = Patch5Client;
        var volumeWsl = new FakeWsl();
        var volume = await new RuntimePrerequisites(() => direct, volumeWsl, new FakeSdk())
            .CheckAsync(RuntimeOperation.VolumeRemove, default);
        Assert.True(volume.IsReady);
        Assert.Equal(["--version"], Assert.Single(volumeWsl.Calls));
        var networkWsl = new FakeWsl();
        var network = await new RuntimePrerequisites(() => direct, networkWsl, new FakeSdk())
            .CheckAsync(RuntimeOperation.NetworkRemove, default);
        Assert.True(network.IsReady);
        Assert.Equal(["--version"], Assert.Single(networkWsl.Calls));
        var imageWsl = new FakeWsl();
        var image = await new RuntimePrerequisites(() => direct, imageWsl, new FakeSdk())
            .CheckAsync(RuntimeOperation.ImageRemove, default);
        Assert.True(image.IsReady);
        Assert.Equal(["--version"], Assert.Single(imageWsl.Calls));
    }

    [Theory]
    [InlineData("3.0.2")]
    [InlineData("3.0.3-preview")]
    [InlineData("")]
    [InlineData("malformed")]
    public async Task BelowFloorAndMalformedClientsNeverReachAProbe(string version)
    {
        RuntimeOperation[] operations =
            [RuntimeOperation.Discover, RuntimeOperation.Inventory, RuntimeOperation.Inspect, RuntimeOperation.Logs,
             RuntimeOperation.JsonStats, RuntimeOperation.JsonEvents, RuntimeOperation.NetworkInventory,
             RuntimeOperation.NetworkInspect, RuntimeOperation.VolumeRemove, RuntimeOperation.NetworkRemove,
             RuntimeOperation.ImageRemove,
             RuntimeOperation.CreateStartEnvironment,
             RuntimeOperation.PullImage, RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.NonTtyProcess,
             RuntimeOperation.Gpu, RuntimeOperation.VhdVolumes];
        foreach (var operation in operations)
        {
            var wsl = new FakeWsl();
            var sdk = new FakeSdk();
            var report = await new RuntimePrerequisites(
                () => qualified with { ClientVersion = version }, wsl, sdk).CheckAsync(operation, default);
            Assert.False(report.IsReady);
            Assert.Empty(wsl.Calls);
            Assert.Equal(0, sdk.Calls);
        }
    }

    private static RuntimeCapabilityContext Patch5Client => qualified with { ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.4" };

    [Fact]
    public async Task CliRouteStillRejectsAFailedOrTooOldWslVersionWithoutTheSdk()
    {
        var sdk = new FakeSdk();
        var failed = await Checker(new FakeWsl { ExitCode = 7 }, sdk).CheckAsync(RuntimeOperation.Logs, default);
        Assert.Equal(PrerequisiteFailure.WslProbe, Assert.Single(failed.Issues).Failure);
        var old = await Checker(new FakeWsl("WSL version: 2.9.2"), sdk).CheckAsync(RuntimeOperation.Logs, default);
        Assert.Equal(PrerequisiteFailure.WslTooOld, Assert.Single(old.Issues).Failure);
        Assert.Equal(0, sdk.Calls);
    }

    [Theory]
    [InlineData(0, PrerequisiteFailure.WslcMissing)]
    [InlineData(1, PrerequisiteFailure.WslMissing)]
    [InlineData(2, PrerequisiteFailure.SdkProbe)]
    [InlineData(3, PrerequisiteFailure.HostProbe)]
    [InlineData(4, PrerequisiteFailure.WslProbe)]
    public async Task ProbeErrorsPreserveNumericHResultWithoutPayloads(int stage, PrerequisiteFailure failure)
    {
        Exception error = stage <= 1 ? new Win32Exception(2, "private payload") : new ProbeException();
        var wsl = new FakeWsl { Error = stage is 1 or 4 ? error : null };
        var sdk = new FakeSdk { Error = stage == 2 ? error : null };
        var checker = new RuntimePrerequisites(() => stage is 0 or 3 ? throw error : qualified, wsl, sdk);
        var operation = stage == 2 ? RuntimeOperation.CreateStartEnvironment : RuntimeOperation.Discover;
        var report = await checker.CheckAsync(operation, default);
        var issue = Assert.Single(report.Issues);
        Assert.Equal(failure, issue.Failure);
        Assert.Equal(error.HResult, issue.HResult);
        var raised = Assert.Throws<RuntimePrerequisiteException>(report.EnsureReady);
        Assert.Equal(error.HResult, raised.HResult);
        var notice = DiscoveryNotice.FromFailure(LocalizationTests.English, raised);
        var item = Assert.Single(notice.Checklist);
        Assert.Contains($"HResult={error.HResult} (0x{error.HResult:X8}).", item.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("private payload", notice.Message + item.Title + item.Detail, StringComparison.Ordinal);
        AssertActionable(report);
    }

    [Fact]
    public async Task FailedVersionCommandIsNotAnEmptySuccessAndDoesNotActivateSdk()
    {
        var sdk = new FakeSdk();
        var report = await Checker(new FakeWsl { ExitCode = 7 }, sdk).CheckAsync(RuntimeOperation.Discover, default);
        var issue = Assert.Single(report.Issues);
        Assert.Equal(PrerequisiteFailure.WslProbe, issue.Failure);
        Assert.Contains("7", issue.Detail);
        Assert.Equal(0, sdk.Calls);
        AssertActionable(report);
    }

    [Fact]
    public async Task CancellationIsNotConvertedToReadiness()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var wsl = new FakeWsl();
        var sdk = new FakeSdk();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Checker(wsl, sdk).CheckAsync(RuntimeOperation.Discover, cancellation.Token));
        Assert.Empty(wsl.Calls);
        Assert.Equal(0, sdk.Calls);
    }

    private static RuntimePrerequisites Checker(FakeWsl wsl, FakeSdk sdk) => new(() => qualified, wsl, sdk);

    private sealed class ProbeException : Exception
    {
        public ProbeException() : base("private payload") => HResult = unchecked((int)0x8004060B);
    }

    private static void AssertActionable(RuntimePrerequisiteReport report)
    {
        Assert.False(report.IsReady);
        var notice = DiscoveryNotice.FromPrerequisites(LocalizationTests.English, report);
        Assert.True(notice.IsError);
        Assert.Equal("Retry discovery", notice.ActionLabel);
        Assert.NotEmpty(notice.Checklist);
        Assert.All(notice.Checklist, item =>
            Assert.Contains("choose Check again", item.Detail, StringComparison.OrdinalIgnoreCase));
        Assert.True(notice.HasHelpLink);
        Assert.NotNull(notice.HelpUri);
        Assert.Equal(Uri.UriSchemeHttps, notice.HelpUri.Scheme);
        Assert.Contains(notice.HelpUri.Host, approvedHelpHosts);
        Assert.Equal("https://learn.microsoft.com/windows/wsl/wsl-container", DiscoveryNotice.SetupUri.AbsoluteUri);
    }

    private static readonly WslProgramStamp program = new(
        @"C:\Program Files\WSL\wsl.exe", "3.0.4.0", 1000, DateTime.UnixEpoch, DateTime.UnixEpoch);

    private static ScriptedRunner Versions(params string[] versions)
    {
        var answers = new Queue<string>(versions);
        return new(_ => Task.FromResult(new CommandResult(0, $"WSL version: {answers.Dequeue()}", "")));
    }

    [Theory]
    [InlineData(RuntimeOperation.Inventory, 1)]
    [InlineData(RuntimeOperation.Inspect, 1)]
    [InlineData(RuntimeOperation.Logs, 1)]
    [InlineData(RuntimeOperation.NetworkInventory, 1)]
    [InlineData(RuntimeOperation.NetworkInspect, 1)]
    [InlineData(RuntimeOperation.Discover, 3)]
    [InlineData(RuntimeOperation.ContainerCreateStartStopDelete, 3)]
    [InlineData(RuntimeOperation.ContainerCopy, 3)]
    [InlineData(RuntimeOperation.ImageRemove, 3)]
    [InlineData(RuntimeOperation.VolumeRemove, 3)]
    [InlineData(RuntimeOperation.NetworkRemove, 3)]
    public async Task OnlyRepeatedReadsTrustTheVersionOfAnUnchangedWslProgram(RuntimeOperation operation, int calls)
    {
        var wsl = Versions("3.0.4", "3.0.4", "3.0.4");
        var checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => program);
        for (var i = 0; i < 3; i++)
            Assert.True((await checker.CheckAsync(operation, default)).IsReady);
        Assert.Equal(calls, wsl.Calls.Count);
        Assert.All(wsl.Calls, call => Assert.Equal(["--version"], call));
    }

    public static TheoryData<WslProgramStamp> ChangedPrograms => new(
        program with { Path = @"D:\WSL\wsl.exe" }, program with { Version = "3.0.5.0" }, program with { Length = 1001 },
        program with { CreatedUtc = DateTime.UnixEpoch.AddTicks(1) }, program with { ModifiedUtc = DateTime.UnixEpoch.AddTicks(1) });

    [Theory]
    [MemberData(nameof(ChangedPrograms))]
    public async Task AChangedWslProgramIsAskedAgainAndRefusedWhenItIsTooOld(WslProgramStamp changed)
    {
        var current = program;
        var wsl = Versions("3.0.4", "2.9.2", "2.9.2", "3.0.5");
        var checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => current);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);

        current = changed;
        for (var i = 0; i < 2; i++)
            Assert.Equal(PrerequisiteFailure.WslTooOld,
                Assert.Single((await checker.CheckAsync(RuntimeOperation.Inventory, default)).Issues).Failure);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.Equal(4, wsl.Calls.Count);
    }

    [Theory]
    [InlineData("exit code")]
    [InlineData("unknown version")]
    [InlineData("exception")]
    [InlineData("canceled")]
    public async Task AFailedOrCanceledVersionCheckIsNeverRemembered(string kind)
    {
        using var source = new CancellationTokenSource();
        var failing = false;
        var wsl = new ScriptedRunner(_ =>
        {
            if (failing && kind == "exception")
                throw new IOException("private payload");
            if (failing && kind == "canceled")
                source.Cancel();
            return Task.FromResult(new CommandResult(
                failing && kind == "exit code" ? 1 : 0, failing && kind == "unknown version" ? "unknown" : "WSL version: 3.0.4", ""));
        });
        var checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => program);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);

        // A change asks again. Its failure must also end what the reads remember.
        failing = true;
        if (kind == "canceled")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => checker.CheckAsync(RuntimeOperation.ImageRemove, source.Token));
        else
            Assert.False((await checker.CheckAsync(RuntimeOperation.ImageRemove, default)).IsReady);
        failing = false;
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.Equal(3, wsl.Calls.Count);
    }

    [Fact]
    public async Task AnUnreadableProgramIsNeverRemembered()
    {
        var wsl = Versions("3.0.4", "3.0.4");
        var checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => null);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.Equal(2, wsl.Calls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateDuringTheCheckLeavesNothingRememberedForEitherProgram(bool rolledBack)
    {
        var current = program;
        var wsl = new ScriptedRunner(_ =>
        {
            current = program with { Length = 1001 };
            return Task.FromResult(new CommandResult(0, "WSL version: 3.0.4", ""));
        });
        var checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => current);
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        if (rolledBack)
            current = program;
        Assert.True((await checker.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
        Assert.Equal(2, wsl.Calls.Count);
    }

    [Fact]
    public async Task TheReadsBeforeARunACopyOrAShellAskWslEachTime()
    {
        var wsl = Versions("3.0.4", "3.0.4", "2.9.2");
        IRuntimePrerequisites checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => program);
        var runtime = new ScriptedRunner(arguments => Task.FromResult(new CommandResult(0,
            arguments.Contains("info") ? """{"Client":{"Version":"3.0.4"},"Server":{"SessionManagerVersion":"3.0.4","Sessions":[{"ID":4,"Name":"work"}]}}""" : "", "")));
        var service = new ConnectionService(new(runtime), new AcceptingDialogs(), checker);
        var session = new RuntimeSession(4, "work");
        Assert.NotNull(await service.ConnectAsync(session, default));
        await service.RefreshAsync(session, default);
        Assert.Single(wsl.Calls);

        await service.RefreshBeforeChangeAsync(session, default);
        Assert.Equal(2, wsl.Calls.Count);
        var reads = runtime.Calls.Count;
        var refused = await Assert.ThrowsAsync<RuntimePrerequisiteException>(
            () => service.ReadInspectJsonBeforeChangeAsync(session, "container", default));
        Assert.Equal(PrerequisiteFailure.WslTooOld, Assert.Single(refused.Report.Issues).Failure);
        Assert.Equal(reads, runtime.Calls.Count);
    }

    [Fact]
    public async Task AReplacedSessionIsCaughtAlthoughTheWslVersionIsRemembered()
    {
        var wsl = Versions("3.0.4");
        var checker = new RuntimePrerequisites(() => qualified, wsl, new FakeSdk(), null, () => program);
        var id = 4;
        var runtime = new ScriptedRunner(arguments => Task.FromResult(new CommandResult(0, arguments.Contains("info")
            ? $$$"""{"Client":{"Version":"3.0.4"},"Server":{"SessionManagerVersion":"3.0.4","Sessions":[{"ID":{{{id}}},"Name":"work"}]}}""" : "", "")));
        var service = new ConnectionService(new(runtime), new AcceptingDialogs(), checker);
        var session = new RuntimeSession(4, "work");
        Assert.NotNull(await service.ConnectAsync(session, default));
        await service.RefreshAsync(session, default);

        id = 5;
        var reads = runtime.Calls.Count;
        await Assert.ThrowsAsync<IOException>(() => service.RefreshAsync(session, default));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runtime.Calls.Skip(reads)));
        Assert.Single(wsl.Calls);
    }

    [Fact]
    public void TheStampSeesAReplacedFileAndNoMissingOne()
    {
        var path = Path.GetTempFileName();
        try
        {
            var before = WslProgramStamp.Read(path);
            Assert.NotNull(before);
            Assert.Equal(before, WslProgramStamp.Read(path));
            File.WriteAllText(path, "changed");
            Assert.NotEqual(before, WslProgramStamp.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Null(WslProgramStamp.Read(path));
    }

    private sealed class ScriptedRunner(Func<IReadOnlyList<string>, Task<CommandResult>> run) : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return run(arguments);
        }
    }

    private sealed class AcceptingDialogs : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class FakeWsl(string output = "WSL version: 2.9.3.0") : ICommandRunner
    {
        public Exception? Error { get; init; }
        public int ExitCode { get; init; }
        public List<string[]> Calls { get; } = [];
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return Error is { } error ? Task.FromException<CommandResult>(error) :
                Task.FromResult(new CommandResult(ExitCode, output, "private payload"));
        }
    }

    private sealed class FakeSdk : ISdkPrerequisiteProbe
    {
        public Exception? Error { get; init; }
        public string Version { get; init; } = "3.0.4";
        public IReadOnlyList<RuntimeComponent> Components { get; init; } = [];
        public int Calls { get; private set; }
        public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Error is { } error ? Task.FromException<SdkPrerequisiteSnapshot>(error) :
                Task.FromResult(new SdkPrerequisiteSnapshot(Version, Components));
        }
    }
}
