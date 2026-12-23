using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class RuntimeCapabilitiesTests
{
    private const string wslc305RuntimeRequired =
        "SDK execution on this OS build requires the installed WSLc runtime 3.0.5 or later.";

    private static RuntimeCapabilityContext Known => new(
        "3.0.3", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static readonly RuntimeOperation[] cliReadOperations =
        [RuntimeOperation.Discover, RuntimeOperation.Inventory, RuntimeOperation.Inspect, RuntimeOperation.Logs,
         RuntimeOperation.JsonStats, RuntimeOperation.JsonEvents, RuntimeOperation.NetworkInventory,
         RuntimeOperation.NetworkInspect];

    private static readonly RuntimeOperation[] sdkOperations =
        [RuntimeOperation.Gpu, RuntimeOperation.VhdVolumes, RuntimeOperation.CreateStartEnvironment,
         RuntimeOperation.PullImage, RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.NonTtyProcess];

    private static readonly RuntimeOperation[] sandboxOperations =
        [RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage,
         RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.NonTtyProcess];

    [Fact]
    public void StreamProcessCapabilityRequiresRuntime305OrLater()
    {
        RuntimeOperation operation = RuntimeOperation.SandboxStreamProcess;
        var context = Known with
        {
            InstalledRuntimeVersion = "3.0.4", WindowsBuild = 26300,
            Architecture = RuntimeArchitecture.X64, Channel = RuntimeChannel.Direct
        };
        foreach (string runtime in new[] { "3.0.3", "3.0.4" })
        {
            RuntimeCapability unavailable = RuntimeCapabilities.EvaluateSandbox(
                context with { InstalledRuntimeVersion = runtime }, operation);
            Assert.False(unavailable.IsAvailable);
            Assert.Equal(
                ["Stream-mode process IO is qualified only with WSLc runtime 3.0.5 or later."],
                unavailable.UnavailableReasons);
        }
        foreach (var runtime in new[] { "3.0.5", "3.0.5.0", "3.0.6", "3.1.0", "3.1.5", "4.0.0" })
            Assert.True(RuntimeCapabilities.EvaluateSandbox(
                context with { InstalledRuntimeVersion = runtime }, operation).IsAvailable);
        Assert.True(RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(
            context with { InstalledRuntimeVersion = null },
            operation).IsAvailable);
        Assert.True(RuntimeCapabilities.EvaluateSandbox(
            context with
            {
                InstalledRuntimeVersion = "3.0.5",
                Architecture = RuntimeArchitecture.Arm64
            },
            operation).IsAvailable);
        Assert.False(RuntimeCapabilities.EvaluateSandbox(
            context with
            {
                InstalledRuntimeVersion = "3.0.5",
                Architecture = RuntimeArchitecture.Unknown
            },
            operation).IsAvailable);
    }

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.3.0", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.4.0", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.0", true)]
    [InlineData("3.0.5.1", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.1.0", true)]
    [InlineData("4.0.0", true)]
    [InlineData("3.0.2", false)]
    [InlineData("3.0.3.1", true)]
    [InlineData("3.0", false)]
    [InlineData("v3.0.3", false)]
    [InlineData("3.0.3-preview", false)]
    [InlineData(" 3.0.3", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CliReadTableUsesAFloorWithoutAnUpperBound(string? version, bool available)
    {
        var context = Known with { ClientVersion = version };
        foreach (var operation in cliReadOperations)
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.Equal(available, result.IsAvailable);
            Assert.Equal(RuntimeRoute.Cli, result.Route);
            Assert.Equal(!available, result.UnavailableReasons.Count != 0);
        }
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NonTtyProcess).IsAvailable);
    }

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.0", true)]
    [InlineData("3.0.5.1", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.1.0", true)]
    [InlineData("3.0.2", false)]
    public void NetworkRemovalAcceptsTheFloorAndNewer(string version, bool available)
    {
        Assert.Equal(available, RuntimeCapabilities.Evaluate(
            Known with { ClientVersion = version }, RuntimeOperation.NetworkRemove).IsAvailable);
    }

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.1.0", true)]
    [InlineData("3.0.2", false)]
    public void ImageRemovalUsesTheFloorCliGate(string version, bool available) =>
        Assert.Equal(available, RuntimeCapabilities.Evaluate(
            Known with { ClientVersion = version }, RuntimeOperation.ImageRemove).IsAvailable);

    [Theory]
    [InlineData(WslcSdk.PackageVersion, true)]
    [InlineData(WslcSdk.PackageVersion + ".0", true)]
    [InlineData("3.0.3", false)]
    [InlineData("4.0.0", false)]
    [InlineData("invalid", false)]
    [InlineData(null, false)]
    public void PackageGateIsIndependentOfClient(string? version, bool available)
    {
        var context = Known with { SdkPackageVersion = version };
        foreach (var operation in sdkOperations)
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.Equal(available, result.IsAvailable);
            Assert.Equal(RuntimeRoute.SdkOwner, result.Route);
            if (!available)
                Assert.Contains(result.UnavailableReasons, reason => reason.StartsWith("SDK package", StringComparison.Ordinal));
        }
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.JsonStats).IsAvailable);
    }

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.3.0", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.4.0", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.0", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.1.0", true)]
    [InlineData("4.0.0", true)]
    [InlineData("3.0.2", false)]
    [InlineData("3.0.3.1", true)]
    [InlineData("3.0", false)]
    [InlineData("invalid", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RuntimeGateIsIndependentOfClientAndPackage(string? version, bool available)
    {
        var context = Known with { InstalledRuntimeVersion = version };
        foreach (var operation in sdkOperations.Where(operation => !RuntimeCapabilities.IsImagePullOperation(operation)))
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.Equal(available, result.IsAvailable);
            Assert.Equal(RuntimeRoute.SdkOwner, result.Route);
            if (!available)
                Assert.StartsWith("Installed WSLc runtime", Assert.Single(result.UnavailableReasons));
        }
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.JsonStats).IsAvailable);
    }

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.3.0", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.4.0", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.0", true)]
    [InlineData("3.0.5.1", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.1.0", true)]
    [InlineData("4.0.0", true)]
    [InlineData(null, false)]
    public void SandboxRuntimeGateUsesTheFloor(string? version, bool available)
    {
        var context = Known with { InstalledRuntimeVersion = version };
        foreach (var operation in sandboxOperations)
        {
            var result = RuntimeCapabilities.EvaluateSandbox(context, operation);
            Assert.Equal(available, result.IsAvailable);
            Assert.Equal(RuntimeRoute.SdkOwner, result.Route);
            if (!available)
                Assert.StartsWith("Installed WSLc runtime", Assert.Single(result.UnavailableReasons));
        }
    }

    [Theory]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.0", true)]
    [InlineData("3.0.5.1", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.1.0", true)]
    [InlineData("4.0.0", true)]
    [InlineData(null, false)]
    public void RuntimeFloorAppliesToEverySdkOperation(string? version, bool available)
    {
        var context = Known with { InstalledRuntimeVersion = version };
        foreach (var operation in new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage })
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.Equal(available, result.IsAvailable);
            Assert.Equal(RuntimeRoute.SdkOwner, result.Route);
            if (!available)
                Assert.StartsWith("Installed WSLc runtime", Assert.Single(result.UnavailableReasons));
        }
    }

    [Theory]
    [InlineData("3.0.5")]
    [InlineData("3.0.5.0")]
    public void Patch5RuntimeIsAvailableForNonSandboxSdkOperations(string version)
    {
        var context = Known with { InstalledRuntimeVersion = version };
        foreach (var operation in new[] { RuntimeOperation.Gpu, RuntimeOperation.VhdVolumes })
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.True(result.IsAvailable);
        }
    }

    [Theory]
    [InlineData("3.0.3", true, true)]
    [InlineData("3.0.4", true, true)]
    [InlineData("3.0.5", true, true)]
    [InlineData("3.0.5.0", true, true)]
    [InlineData("3.0.5.1", true, true)]
    [InlineData("3.0.6", true, true)]
    [InlineData("3.1.0", true, true)]
    [InlineData("invalid", false, false)]
    [InlineData(null, false, false)]
    public void ClientFloorIsTheSameForSandboxAndGeneralActions(
        string? version, bool sandboxAvailable, bool generalAvailable)
    {
        Assert.Equal(sandboxAvailable, RuntimeCapabilities.IsReviewedSandboxClientVersion(version));
        Assert.Equal(generalAvailable, RuntimeCapabilities.IsReviewedClientVersion(version));
    }

    [Theory]
    [InlineData(RuntimeOperation.Gpu)]
    [InlineData(RuntimeOperation.VhdVolumes)]
    [InlineData(RuntimeOperation.VolumeRemove)]
    [InlineData(RuntimeOperation.NetworkRemove)]
    [InlineData(RuntimeOperation.ImageRemove)]
    [InlineData(RuntimeOperation.Discover)]
    public void SandboxRouteRejectsOperationsOutsideItsExactSdkSet(RuntimeOperation operation)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RuntimeCapabilities.EvaluateSandbox(Known, operation));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(Known, operation));
    }

    [Theory]
    [InlineData(26100)]
    [InlineData(26200)]
    [InlineData(26300)]
    public void BeforeRuntimeReadAdmitsReviewedSdkOwnerAndSandboxOperations(int build)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var context = Known with
            {
                ClientVersion = null,
                InstalledRuntimeVersion = null,
                SdkPackageVersion = WslcSdk.PackageVersion,
                WindowsBuild = build,
                Architecture = RuntimeArchitecture.X64,
                Channel = channel
            };

            Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
                operation => Assert.True(
                    RuntimeCapabilities.EvaluateBeforeRuntimeRead(context, operation).IsAvailable));
            Assert.All(sandboxOperations,
                operation => Assert.True(
                    RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(context, operation).IsAvailable));
        }
    }

    [Theory]
    [InlineData(26099, RuntimeArchitecture.X64, RuntimeChannel.Direct, WslcSdk.PackageVersion)]
    [InlineData(26300, RuntimeArchitecture.Unknown, RuntimeChannel.Direct, WslcSdk.PackageVersion)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Unknown, WslcSdk.PackageVersion)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, "3.0.3")]
    public void BeforeRuntimeReadStillAppliesHostChannelAndSdkPackageGates(
        int build, RuntimeArchitecture architecture, RuntimeChannel channel, string sdkPackage)
    {
        var context = Known with
        {
            InstalledRuntimeVersion = null,
            SdkPackageVersion = sdkPackage,
            WindowsBuild = build,
            Architecture = architecture,
            Channel = channel
        };

        Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
            operation => Assert.False(
                RuntimeCapabilities.EvaluateBeforeRuntimeRead(context, operation).IsAvailable));
        Assert.All(sandboxOperations,
            operation => Assert.False(
                RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(context, operation).IsAvailable));
    }

    [Theory]
    [InlineData(26100, "3.0.5", true, null)]
    [InlineData(26100, "3.0.4", false, wslc305RuntimeRequired)]
    [InlineData(26300, "3.0.4", true, null)]
    public void PreActivationAndPostRuntimeReadComposeOneStrictDecision(
        int build, string installedRuntimeVersion, bool available, string? expectedReason)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var beforeRead = Known with
            {
                InstalledRuntimeVersion = null,
                WindowsBuild = build,
                Architecture = RuntimeArchitecture.X64,
                Channel = channel
            };
            Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
                operation => Assert.True(
                    RuntimeCapabilities.EvaluateBeforeRuntimeRead(beforeRead, operation).IsAvailable));
            Assert.All(sandboxOperations,
                operation => Assert.True(
                    RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(beforeRead, operation).IsAvailable));

            var afterRead = beforeRead with { InstalledRuntimeVersion = installedRuntimeVersion };
            var results = new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage }
                .Select(operation => RuntimeCapabilities.Evaluate(afterRead, operation))
                .Concat(sandboxOperations.Select(
                    operation => RuntimeCapabilities.EvaluateSandbox(afterRead, operation)));
            Assert.All(results, result =>
            {
                Assert.Equal(available, result.IsAvailable);
                if (expectedReason is null)
                    Assert.Empty(result.UnavailableReasons);
                else
                    Assert.Equal([expectedReason], result.UnavailableReasons);
            });
        }
    }

    [Theory]
    [InlineData("3.0.5")]
    [InlineData("3.0.5.0")]
    public void Patch5ClientIsAcceptedForCliReadsAndVolumeRemoval(string version)
    {
        var context = Known with { ClientVersion = version };
        foreach (var operation in cliReadOperations)
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.True(result.IsAvailable);
            Assert.Equal(RuntimeRoute.Cli, result.Route);
        }
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.VolumeRemove).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkRemove).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.ImageRemove).IsAvailable);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void QualifiedWslc305SupportsReadsSandboxAndOrdinaryMutations(
        RuntimeChannel channel)
    {
        var context = Known with
        {
            ClientVersion = "3.0.5",
            InstalledRuntimeVersion = "3.0.5",
            WindowsBuild = 26100,
            Architecture = RuntimeArchitecture.X64,
            Channel = channel
        };

        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.Inventory).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.Logs).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.PullImage).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(
            context, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable);
        Assert.True(RuntimeCapabilities.EvaluateSandbox(
            context, RuntimeOperation.CreateStartEnvironment).IsAvailable);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void UnknownArchitectureAndUnknownVersionsFailEveryUserFacingActionWhileArm64Passes(RuntimeChannel channel)
    {
        var arm64 = Known with
        {
            ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5",
            Architecture = RuntimeArchitecture.Arm64, Channel = channel
        };
        var unknownArchitecture = arm64 with { Architecture = RuntimeArchitecture.Unknown };
        var unknown = Known with
        {
            ClientVersion = null, InstalledRuntimeVersion = null, Channel = channel
        };
        var actions = new[]
        {
            RuntimeOperation.Inventory, RuntimeOperation.Logs, RuntimeOperation.PullImage,
            RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.CreateStartEnvironment
        };

        Assert.All(actions, operation =>
        {
            Assert.True(RuntimeCapabilities.Evaluate(arm64, operation).IsAvailable);
            Assert.False(RuntimeCapabilities.Evaluate(unknownArchitecture, operation).IsAvailable);
            Assert.False((operation is RuntimeOperation.CreateStartEnvironment
                ? RuntimeCapabilities.EvaluateSandbox(unknown, operation)
                : RuntimeCapabilities.Evaluate(unknown, operation)).IsAvailable);
        });
    }

    [Theory]
    [InlineData(26100, "3.0.3")]
    [InlineData(26100, "3.0.4")]
    [InlineData(26200, "3.0.3")]
    [InlineData(26200, "3.0.4")]
    public void Builds26100And26200RequireRuntime305OrLaterForSdkOwnerOperations(int build, string runtime)
    {
        var context = Known with { WindowsBuild = build, InstalledRuntimeVersion = runtime };
        Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
            operation =>
            {
                var result = RuntimeCapabilities.Evaluate(context, operation);
                Assert.False(result.IsAvailable);
                Assert.Equal([wslc305RuntimeRequired], result.UnavailableReasons);
            });
        Assert.All(sandboxOperations,
            operation =>
            {
                var result = RuntimeCapabilities.EvaluateSandbox(context, operation);
                Assert.False(result.IsAvailable);
                Assert.Equal([wslc305RuntimeRequired], result.UnavailableReasons);
            });
    }

    [Theory]
    [InlineData(26100)]
    [InlineData(26200)]
    public void Builds26100And26200AdmitRuntime305OrLaterForEverySdkOwnerOperation(int build)
    {
        foreach (var runtime in new[] { "3.0.5", "3.0.6", "3.1.0", "4.0.0" })
        {
            var context = Known with { WindowsBuild = build, InstalledRuntimeVersion = runtime };
            Assert.All(sdkOperations.Append(RuntimeOperation.SandboxStreamProcess),
                operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
            Assert.All(sandboxOperations.Append(RuntimeOperation.SandboxStreamProcess),
                operation => Assert.True(RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable));
        }
    }

    [Theory]
    [InlineData("3.0.3")]
    [InlineData("3.0.4")]
    [InlineData("3.0.6")]
    [InlineData("3.1.0")]
    public void Build26300KeepsEarlierReviewedSdkRuntimesAvailable(string runtime)
    {
        var context = Known with { WindowsBuild = 26300, InstalledRuntimeVersion = runtime };
        Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
            operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
        Assert.All(sandboxOperations,
            operation => Assert.True(RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("3.0.2")]
    public void Patch5OnlyBuildsDoNotDuplicateMissingOrMalformedRuntimeReasons(string? runtime)
    {
        var result = RuntimeCapabilities.Evaluate(
            Known with { WindowsBuild = 26100, InstalledRuntimeVersion = runtime },
            RuntimeOperation.CreateStartEnvironment);

        var reason = Assert.Single(result.UnavailableReasons);
        Assert.Contains(runtime == "3.0.2" ? "older than the minimum supported 3.0.3"
            : "missing or malformed", reason);
        Assert.DoesNotContain(wslc305RuntimeRequired, result.UnavailableReasons);
    }

    [Theory]
    [InlineData("3.0.3", 26100)]
    [InlineData("3.0.4", 26100)]
    [InlineData("3.0.3", 26200)]
    [InlineData("3.0.4", 26200)]
    public void CliReadsKeepPatch3And4OnBuilds26100And26200(string version, int build)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var context = Known with
            {
                ClientVersion = version, WindowsBuild = build, Channel = channel
            };
            Assert.All(cliReadOperations,
                operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
        }
    }

    [Theory]
    [InlineData(26100, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26100, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(26200, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26200, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(22000, RuntimeArchitecture.X64, RuntimeChannel.Direct, false)]
    [InlineData(22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(26099, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(26101, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(26199, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26201, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26301, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(26301, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(27000, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(27000, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26300, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, true)]
    [InlineData(28000, RuntimeArchitecture.Arm64, RuntimeChannel.Store, true)]
    [InlineData(26300, RuntimeArchitecture.Unknown, RuntimeChannel.Direct, false)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Unknown, false)]
    public void ClientFloorRequiresOnlyTheExistingCliHostGates(int build, RuntimeArchitecture architecture,
        RuntimeChannel channel, bool available)
    {
        var context = Known with { ClientVersion = "3.0.5", WindowsBuild = build, Architecture = architecture, Channel = channel };
        foreach (var operation in cliReadOperations)
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.Equal(available, result.IsAvailable);
            Assert.Equal(RuntimeRoute.Cli, result.Route);
            if (!available)
                Assert.NotEmpty(result.UnavailableReasons);
        }
    }

    [Theory]
    [InlineData(22000, false)]
    [InlineData(22621, true)]
    [InlineData(22631, true)]
    [InlineData(26400, true)]
    public void CliOperationsRemainAvailableAtOrAboveTheHostFloor(int build, bool available)
    {
        foreach (var version in new[] { "3.0.5", "3.0.6", "3.1.0" })
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var context = Known with
            {
                ClientVersion = version, WindowsBuild = build, Architecture = RuntimeArchitecture.X64, Channel = channel
            };
            Assert.All(cliReadOperations.Append(RuntimeOperation.VolumeRemove)
                    .Append(RuntimeOperation.NetworkRemove).Append(RuntimeOperation.ImageRemove),
                operation => Assert.Equal(available,
                    RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
        }
    }

    [Fact]
    public void Patch5AllowsEveryReviewedOperationOnArm64AndRefusesUnknownArchitecture()
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var context = Known with
            {
                ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5",
                Architecture = RuntimeArchitecture.Arm64, Channel = channel
            };
            var operations = cliReadOperations.Concat(sdkOperations).Append(RuntimeOperation.VolumeRemove)
                .Append(RuntimeOperation.NetworkRemove).ToArray();
            Assert.All(operations,
                operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
            Assert.All(operations, operation => Assert.False(RuntimeCapabilities.Evaluate(
                context with { Architecture = RuntimeArchitecture.Unknown }, operation).IsAvailable));
        }
    }

    [Theory]
    [InlineData(RuntimeArchitecture.X64)]
    [InlineData(RuntimeArchitecture.Arm64)]
    public void SdkBuildsFrom26300OnAcceptRuntime303And304WhileOnly26100And26200NeedPatch5(
        RuntimeArchitecture architecture)
    {
        foreach (var runtime in new[] { "3.0.3", "3.0.4" })
        {
            foreach (var build in new[] { 26300, 26400, 27000, 28000, 28001, 28100, 29999 })
            {
                var context = Known with
                {
                    InstalledRuntimeVersion = runtime, WindowsBuild = build, Architecture = architecture
                };
                Assert.All(sandboxOperations, operation =>
                    Assert.True(RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable,
                        $"{build} {runtime} {operation}"));
                Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.PullImage).IsAvailable);
                Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable);
            }
            foreach (var build in new[] { 26100, 26200 })
                Assert.Equal([wslc305RuntimeRequired], RuntimeCapabilities.Evaluate(
                    Known with { InstalledRuntimeVersion = runtime, WindowsBuild = build, Architecture = architecture },
                    RuntimeOperation.PullImage).UnavailableReasons);
        }
        foreach (var version in new[] { "3.0.5", "3.1.0", "9.0.0" })
            foreach (var build in new[] { 26100, 26200, 26300, 28000, 28100 })
                Assert.True(RuntimeCapabilities.Evaluate(
                    Known with
                    {
                        ClientVersion = version, InstalledRuntimeVersion = version,
                        WindowsBuild = build, Architecture = architecture
                    }, RuntimeOperation.PullImage).IsAvailable);
    }

    [Theory]
    [InlineData(26100, false)]
    [InlineData(26200, false)]
    [InlineData(26300, false)]
    [InlineData(28000, false)]
    [InlineData(26099, false)]
    [InlineData(22621, false)]
    [InlineData(null, false)]
    [InlineData(26101, true)]
    [InlineData(26400, true)]
    [InlineData(27000, true)]
    [InlineData(28001, true)]
    [InlineData(28100, true)]
    [InlineData(29999, true)]
    public void NewerWindowsBuildThanTestedIsTrueOnlyForUnreviewedBuildsFrom26100(int? build, bool expected)
    {
        Assert.Equal(expected, RuntimeCapabilities.IsNewerWindowsBuildThanTested(build));
        foreach (var architecture in new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64 })
        {
            var codes = RuntimeCapabilities.HostUnavailableReasonCodes(
                Known with { WindowsBuild = build, Architecture = architecture }, RuntimeRoute.SdkOwner);
            Assert.Equal(build is null or < 22621, codes.Contains(RuntimeHostUnavailableReason.UnsupportedWindowsBuild));
            Assert.Equal(build is >= 22621 and < 26100, codes.Contains(RuntimeHostUnavailableReason.UnreviewedSdkWindowsBuild));
            Assert.DoesNotContain(RuntimeHostUnavailableReason.UnsupportedArchitecture, codes);
        }
        Assert.Contains(RuntimeHostUnavailableReason.UnsupportedArchitecture,
            RuntimeCapabilities.HostUnavailableReasonCodes(
                Known with { WindowsBuild = build, Architecture = RuntimeArchitecture.Unknown }, RuntimeRoute.Cli));
    }

    [Fact]
    public void Patch5VolumeRemovalIsAvailableOnAHostAboveTheMinimum()
    {
        var capability = RuntimeCapabilities.Evaluate(
            Known with { ClientVersion = "3.0.5", WindowsBuild = 22631 },
            RuntimeOperation.VolumeRemove);

        Assert.True(capability.IsAvailable);
    }

    [Fact]
    public void Patch5CliReadsAreAvailableOnAHostAboveTheMinimum()
    {
        var context = Known with
        {
            ClientVersion = "3.0.5",
            WindowsBuild = 22631,
            Architecture = RuntimeArchitecture.X64
        };

        foreach (var operation in new[] { RuntimeOperation.Inventory, RuntimeOperation.NetworkInventory })
        {
            var capability = RuntimeCapabilities.Evaluate(context, operation);

            Assert.True(capability.IsAvailable);
        }
    }

    [Theory]
    [InlineData(26100, RuntimeChannel.Direct)]
    [InlineData(26200, RuntimeChannel.Direct)]
    [InlineData(26300, RuntimeChannel.Direct)]
    [InlineData(26100, RuntimeChannel.Store)]
    [InlineData(26200, RuntimeChannel.Store)]
    [InlineData(26300, RuntimeChannel.Store)]
    public void Patch5VolumeRemovalIsAvailableOnQualifiedX64Builds(
        int build, RuntimeChannel channel)
    {
        var context = Known with
        {
            ClientVersion = "3.0.5", WindowsBuild = build, Channel = channel
        };

        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.VolumeRemove).IsAvailable);
    }

    [Theory]
    [InlineData(26100)]
    [InlineData(26200)]
    [InlineData(26300)]
    public void Patch5DirectAndStoreShareTheReviewedCapabilityCells(int build)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var context = Known with
            {
                ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5",
                WindowsBuild = build, Channel = channel
            };
            Assert.All(cliReadOperations,
                operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
            Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.VolumeRemove).IsAvailable);
            Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkRemove).IsAvailable);
            Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.ImageRemove).IsAvailable);
            Assert.All(new[] { RuntimeOperation.Gpu, RuntimeOperation.VhdVolumes,
                RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.NonTtyProcess },
                operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
            Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
                operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
            Assert.All(sandboxOperations,
                operation => Assert.True(RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable));
        }
    }

    [Fact]
    public void SandboxEvaluationHasDirectAndStoreParityAcrossVersionBuildAndArchitectureCells()
    {
        string?[] versions =
        [
            null, "", "invalid", "3.0.2", "3.0.3", "3.0.3.0", "3.0.4", "3.0.5",
            "3.0.5.0", "3.0.5.1", "3.0.6", "3.1.0", "4.0.0"
        ];
        int?[] builds =
        [
            null, 22000, 22621, 26099, 26100, 26101, 26199, 26200, 26201, 26300, 26301, 27000
        ];
        RuntimeArchitecture[] architectures =
        [
            RuntimeArchitecture.Unknown, RuntimeArchitecture.X64, RuntimeArchitecture.Arm64
        ];

        foreach (var version in versions)
        foreach (var build in builds)
        foreach (var architecture in architectures)
        foreach (var operation in sandboxOperations)
        {
            var direct = RuntimeCapabilities.EvaluateSandbox(
                Known with { InstalledRuntimeVersion = version, WindowsBuild = build, Architecture = architecture },
                operation);
            var store = RuntimeCapabilities.EvaluateSandbox(
                Known with
                {
                    InstalledRuntimeVersion = version,
                    WindowsBuild = build,
                    Architecture = architecture,
                    Channel = RuntimeChannel.Store
                },
                operation);
            Assert.Equal(direct.Route, store.Route);
            Assert.Equal(direct.IsAvailable, store.IsAvailable);
            Assert.Equal(direct.UnavailableReasons, store.UnavailableReasons);
        }
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("3.0.3-preview")]
    [InlineData("")]
    public void MalformedVersionsRefuseEveryOperation(string version)
    {
        var context = Known with { ClientVersion = version, InstalledRuntimeVersion = version };
        Assert.All(Enum.GetValues<RuntimeOperation>(),
            operation => Assert.False(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
    }

    [Theory]
    [InlineData("3.0.3")]
    [InlineData("3.0.4")]
    public void Patch3And4DirectAndStoreShareTheReviewedCapabilityCells(string version)
    {
        var direct = Known with { ClientVersion = version, InstalledRuntimeVersion = version };
        Assert.All(cliReadOperations.Append(RuntimeOperation.VolumeRemove)
                .Append(RuntimeOperation.NetworkRemove).Concat(sdkOperations),
            operation => Assert.True(RuntimeCapabilities.Evaluate(direct, operation).IsAvailable));

        var store = direct with { Channel = RuntimeChannel.Store };
        Assert.All(cliReadOperations.Append(RuntimeOperation.VolumeRemove)
                .Append(RuntimeOperation.NetworkRemove).Concat(sdkOperations),
            operation => Assert.True(RuntimeCapabilities.Evaluate(store, operation).IsAvailable));
    }

    [Theory]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Store)]
    [InlineData(22621, RuntimeArchitecture.X64, RuntimeChannel.Direct)]
    public void Patch4ClientDiscoveryIsNotNarrowedByTheSdkQualifiedHost(int build, RuntimeArchitecture architecture,
        RuntimeChannel channel)
    {
        var context = Known with { ClientVersion = "3.0.4", WindowsBuild = build, Architecture = architecture, Channel = channel };
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.Discover).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.Inventory).IsAvailable);
    }

    [Theory]
    [InlineData(null, RuntimeArchitecture.X64, RuntimeChannel.Direct, false, false, "OS build")]
    [InlineData(22000, RuntimeArchitecture.X64, RuntimeChannel.Direct, false, false, "OS build")]
    [InlineData(22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, false, "OS build")]
    [InlineData(26100, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, false,
        "requires the installed WSLc runtime 3.0.5 or later")]
    [InlineData(26200, RuntimeArchitecture.X64, RuntimeChannel.Store, true, false,
        "requires the installed WSLc runtime 3.0.5 or later")]
    [InlineData(26099, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, false, "OS build")]
    [InlineData(26101, RuntimeArchitecture.X64, RuntimeChannel.Store, true, true, null)]
    [InlineData(26301, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, true, null)]
    [InlineData(28000, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, true, null)]
    [InlineData(28100, RuntimeArchitecture.Arm64, RuntimeChannel.Store, true, true, null)]
    [InlineData(26300, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, true, true, null)]
    [InlineData(26300, RuntimeArchitecture.Unknown, RuntimeChannel.Direct, false, false, "architecture")]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Store, true, true, null)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Unknown, false, false, "channel")]
    public void HostAxesDoNotSilentlySubstituteRoutes(int? build, RuntimeArchitecture architecture,
        RuntimeChannel channel, bool cliAvailable, bool sdkAvailable, string? reasonFragment)
    {
        var context = Known with { WindowsBuild = build, Architecture = architecture, Channel = channel };
        var cli = RuntimeCapabilities.Evaluate(context, RuntimeOperation.Inventory);
        var sdk = RuntimeCapabilities.Evaluate(context, RuntimeOperation.NonTtyProcess);
        Assert.Equal(cliAvailable, cli.IsAvailable);
        Assert.Equal(sdkAvailable, sdk.IsAvailable);
        Assert.Equal(RuntimeRoute.Cli, cli.Route);
        Assert.Equal(RuntimeRoute.SdkOwner, sdk.Route);
        if (reasonFragment is not null)
            Assert.Contains(sdk.UnavailableReasons, reason => reason.Contains(reasonFragment));
        else
            Assert.Empty(sdk.UnavailableReasons);
    }

    [Fact]
    public void ChannelParityExceptForImageLoad()
    {
        RuntimeCapabilityContext[] directCells =
        [
            Known,
            Known with { WindowsBuild = 26100 },
            Known with { WindowsBuild = 26200 },
            Known with { ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5" },
            Known with { ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5", WindowsBuild = 26301 },
            Known with
            {
                ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5", WindowsBuild = 27000
            },
            Known with { WindowsBuild = 22621 },
            Known with { WindowsBuild = 26301 },
            Known with { WindowsBuild = 27000 },
            Known with { Architecture = RuntimeArchitecture.Arm64 },
            Known with { Architecture = RuntimeArchitecture.Unknown },
            Known with { ClientVersion = "3.0.6", InstalledRuntimeVersion = "3.0.6" },
            Known with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" },
            Known with { InstalledRuntimeVersion = null, SdkPackageVersion = null }
        ];

        foreach (var direct in directCells)
        {
            var store = direct with { Channel = RuntimeChannel.Store };
            foreach (var operation in Enum.GetValues<RuntimeOperation>())
            {
                var directResult = RuntimeCapabilities.Evaluate(direct, operation);
                var storeResult = RuntimeCapabilities.Evaluate(store, operation);
                if (operation == RuntimeOperation.LoadImage)
                {
                    // Store only. ImageLoadTests covers the one configuration that allows it.
                    Assert.False(directResult.IsAvailable);
                    Assert.Equal(RuntimeRoute.None, directResult.Route);
                    continue;
                }
                Assert.Equal(directResult.Route, storeResult.Route);
                Assert.Equal(directResult.IsAvailable, storeResult.IsAvailable);
                Assert.Equal(directResult.UnavailableReasons, storeResult.UnavailableReasons);
            }
        }
    }

    [Theory]
    [InlineData(RuntimeOperation.RestartPolicies)]
    [InlineData(RuntimeOperation.HostLoopback)]
    [InlineData(RuntimeOperation.SdkNetworkInventory)]
    [InlineData(RuntimeOperation.SdkTty)]
    [InlineData(RuntimeOperation.ExternalTerminal)]
    public void UnsupportedOperationsNeverBecomeAvailable(RuntimeOperation operation)
    {
        foreach (var client in new[] { "3.0.3", "3.0.4", "4.0.0" })
        {
            var result = RuntimeCapabilities.Evaluate(Known with { ClientVersion = client }, operation);
            Assert.False(result.IsAvailable);
            Assert.Equal(RuntimeRoute.None, result.Route);
            Assert.NotEmpty(result.UnavailableReasons);
        }
    }

    [Fact]
    public async Task NetworkCliGatesAreIndependentOfAbsentSdkAndBlockInvocationWhenUnavailable()
    {
        var cliOnly = Known with { SdkPackageVersion = null, InstalledRuntimeVersion = null };
        Assert.True(RuntimeCapabilities.Evaluate(cliOnly, RuntimeOperation.NetworkInventory).IsAvailable);
        Assert.False(RuntimeCapabilities.Evaluate(Known, RuntimeOperation.SdkNetworkInventory).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(Known with { ClientVersion = "3.0.5" }, RuntimeOperation.NetworkInventory).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(Known with { ClientVersion = "3.0.5.1" }, RuntimeOperation.NetworkInventory).IsAvailable);
        var client = new WslcClient(new NeverRunner());
        foreach (var context in new[]
        {
            Known with { ClientVersion = "3.0.2" }, Known with { ClientVersion = "malformed" },
            Known with { ClientVersion = null }, Known with { WindowsBuild = null },
            Known with { WindowsBuild = 22000 },
            Known with { Architecture = RuntimeArchitecture.Unknown }, Known with { Channel = RuntimeChannel.Unknown }
        })
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => client.ReadNetworksAsync(new(1, "test"), context, CancellationToken.None));
            await Assert.ThrowsAsync<NotSupportedException>(() => client.InspectNetworkAsync(new(1, "test"), "fixture", context, CancellationToken.None));
        }
    }

    private sealed class NeverRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unavailable network reads must not invoke a runtime.");
    }

    [Fact]
    public void CompleteTableAndAllFailureReasonsAreConsumableWithoutRuntimeCalls()
    {
        var results = RuntimeCapabilities.Evaluate(Known with
        {
            InstalledRuntimeVersion = null, SdkPackageVersion = null, WindowsBuild = null,
            Architecture = RuntimeArchitecture.Unknown, Channel = RuntimeChannel.Unknown
        });
        Assert.Equal(Enum.GetValues<RuntimeOperation>(), results.Select(result => result.Operation));
        var sdkReasons = results.Single(result => result.Operation == RuntimeOperation.Gpu).UnavailableReasons;
        Assert.Equal(5, sdkReasons.Count);
        Assert.Contains(sdkReasons, reason => reason.StartsWith("Installed WSLc runtime", StringComparison.Ordinal));
        Assert.Contains(sdkReasons, reason => reason.StartsWith("SDK package", StringComparison.Ordinal));
        Assert.All(results, result => Assert.False(result.IsAvailable));
    }

    [Fact]
    public void NewerClientVersionsAreAcceptedForEveryCliOperation()
    {
        foreach (var version in new[] { "3.0.6", "3.1.0", "3.1.0.0", "3.0.5.1", "4.0.0", "10.2.7" })
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        foreach (var build in new[] { 26100, 26200, 26300, 22631 })
        foreach (var operation in Enum.GetValues<RuntimeOperation>().Where(IsCliOperation))
        {
            var result = RuntimeCapabilities.Evaluate(Known with
            {
                ClientVersion = version, WindowsBuild = build, Channel = channel
            }, operation);
            Assert.True(result.IsAvailable, $"{operation} {version} {build} {channel}");
        }
    }

    [Fact]
    public void NewerInstalledRuntimesAreAcceptedForEverySdkOperation()
    {
        foreach (var version in new[] { "3.0.6", "3.1.0", "4.0.0" })
        foreach (var build in new[] { 26100, 26200, 26300 })
        foreach (var operation in Enum.GetValues<RuntimeOperation>().Where(IsSdkOperation))
        {
            var context = Known with
            {
                ClientVersion = "3.1.0", InstalledRuntimeVersion = version, WindowsBuild = build
            };
            Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable, $"{operation} {version} {build}");
            if (RuntimeCapabilities.IsSandboxOperation(operation))
                Assert.True(RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable,
                    $"Sandbox {operation} {version} {build}");
        }
    }

    [Fact]
    public void VersionsBelowTheFloorFailClosed()
    {
        foreach (var version in new[] { "3.0.2", "3.0.2.9", "2.9.9", "0.0.0" })
        {
            Assert.All(Enum.GetValues<RuntimeOperation>().Where(IsCliOperation), operation =>
                Assert.Equal(["WSLc client version is older than the minimum supported 3.0.3."],
                    RuntimeCapabilities.Evaluate(Known with { ClientVersion = version }, operation).UnavailableReasons));
            Assert.All(Enum.GetValues<RuntimeOperation>().Where(IsSdkOperation), operation =>
                Assert.Equal(["Installed WSLc runtime version is older than the minimum supported 3.0.3."],
                    RuntimeCapabilities.Evaluate(Known with { InstalledRuntimeVersion = version }, operation).UnavailableReasons));
        }
    }

    [Fact]
    public void MissingMalformedAndPrereleaseVersionsFailClosed()
    {
        string?[] versions =
            [null, "", " 3.0.3", "3.0.3 ", "3.0", "v3.0.3", "03.0.3",
                "3.0.3-preview", "3.1.0-rc.1", "3.1.0.0-beta"];
        foreach (var version in versions)
        {
            Assert.All(Enum.GetValues<RuntimeOperation>().Where(IsCliOperation), operation =>
                Assert.Equal(["WSLc client version is missing or malformed."],
                    RuntimeCapabilities.Evaluate(Known with { ClientVersion = version }, operation).UnavailableReasons));
            Assert.All(Enum.GetValues<RuntimeOperation>().Where(IsSdkOperation), operation =>
                Assert.Equal(["Installed WSLc runtime version is missing or malformed."],
                    RuntimeCapabilities.Evaluate(Known with { InstalledRuntimeVersion = version }, operation).UnavailableReasons));
        }
    }

    [Fact]
    public void FloorAcceptsBothZeroRevisionForms()
    {
        foreach (var version in new[] { "3.0.3", "3.0.3.0" })
        {
            Assert.True(RuntimeCapabilities.IsReviewedClientVersion(version));
            Assert.True(RuntimeCapabilities.Evaluate(Known with
                { InstalledRuntimeVersion = version, WindowsBuild = 26300 },
                RuntimeOperation.PullImage).IsAvailable);
        }
    }

    [Fact]
    public void IsAtLeast305IgnoresBuildOnlyMatches()
    {
        Assert.True(RuntimeCapabilities.Evaluate(Known with
        {
            ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0", WindowsBuild = 26100
        }, RuntimeOperation.PullImage).IsAvailable);
        Assert.Contains("older than the minimum supported 3.0.3",
            Assert.Single(RuntimeCapabilities.Evaluate(Known with
            {
                ClientVersion = "2.0.5", InstalledRuntimeVersion = "2.0.5", WindowsBuild = 26100
            }, RuntimeOperation.PullImage).UnavailableReasons));
    }

    [Fact]
    public void SdkPackageMustBeTheBundledVersion()
    {
        var context = Known with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" };
        foreach (var version in new[] { WslcSdk.PackageVersion, WslcSdk.PackageVersion + ".0" })
            Assert.True(RuntimeCapabilities.Evaluate(
                context with { SdkPackageVersion = version }, RuntimeOperation.PullImage).IsAvailable);
        foreach (var version in new string?[] { "3.0.3", WslcSdk.PackageVersion + ".1", "4.0.0", null })
        {
            var reason = Assert.Single(RuntimeCapabilities.Evaluate(
                context with { SdkPackageVersion = version }, RuntimeOperation.PullImage).UnavailableReasons);
            Assert.StartsWith("SDK package version", reason);
        }
    }

    [Fact]
    public void IsNewerThanTestedIsInformationalOnly()
    {
        foreach (var version in new[] { "3.1.0.1", "3.1.1", "3.2.0", "4.0.0" })
            Assert.True(RuntimeCapabilities.IsNewerThanTested(version));
        foreach (var version in new string?[] { "3.0.2", "3.0.3", "3.0.4", "3.0.5", "3.0.5.0",
                     "3.0.5.1", "3.0.6", "3.1.0", "3.1.0.0", "3.1.1-preview", "invalid", null })
            Assert.False(RuntimeCapabilities.IsNewerThanTested(version));
    }

    [Fact]
    public void HostGatesAreUnchangedForNewerVersions()
    {
        var newer = Known with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" };
        Assert.Equal([RuntimeHostUnavailableReason.UnsupportedWindowsBuild],
            RuntimeCapabilities.HostUnavailableReasonCodes(
                newer with { WindowsBuild = 22000 }, RuntimeRoute.Cli));
        Assert.Equal(["Windows 11 build 22621 or later is required; the OS build is missing or unsupported."],
            RuntimeCapabilities.Evaluate(newer with { WindowsBuild = 22000 },
                RuntimeOperation.Discover).UnavailableReasons);
        Assert.Equal(["The processor architecture could not be recognized."],
            RuntimeCapabilities.Evaluate(newer with { Architecture = RuntimeArchitecture.Unknown },
                RuntimeOperation.Discover).UnavailableReasons);
        Assert.True(RuntimeCapabilities.Evaluate(newer with { Architecture = RuntimeArchitecture.Arm64 },
            RuntimeOperation.Discover).IsAvailable);
        Assert.Equal(["The distribution channel is unknown."],
            RuntimeCapabilities.Evaluate(newer with { Channel = RuntimeChannel.Unknown },
                RuntimeOperation.Discover).UnavailableReasons);
        foreach (var build in new[] { 22621, 22631, 26099 })
            Assert.Equal(
                ["SDK execution requires Windows build 26100 or later; this OS build is older."],
                RuntimeCapabilities.Evaluate(newer with { WindowsBuild = build },
                    RuntimeOperation.PullImage).UnavailableReasons);
        foreach (var build in new[] { 26400, 28000, 28100 })
            Assert.True(RuntimeCapabilities.Evaluate(newer with { WindowsBuild = build },
                RuntimeOperation.PullImage).IsAvailable);
    }

    [Fact]
    public void StoreCapabilityAvailabilityIsMonotonic() =>
        AssertVersionGrid(RuntimeChannel.Store);

    [Fact]
    public void DirectCapabilityAvailabilityIsMonotonic() =>
        AssertVersionGrid(RuntimeChannel.Direct);

    private static void AssertVersionGrid(RuntimeChannel channel)
    {
        string[] versionGrid =
            ["3.0.2", "3.0.3", "3.0.4", "3.0.5", "3.0.5.1", "3.0.6",
                "3.1.0", "3.1.0.0", "4.0.0", "10.2.7"];
        var ordered = versionGrid
            .Select(value => (Text: value, Version: NormalizeForTest(value)))
            .OrderBy(pair => pair.Version)
            .ThenBy(pair => pair.Text, StringComparer.Ordinal)
            .ToArray();
        int[] builds = [22621, 26100, 26200, 26300, 26301];
        string[] axes = ["client", "runtime", "both"];

        foreach (var build in builds)
        foreach (var operation in Enum.GetValues<RuntimeOperation>())
        {
            var entryPoints = new List<(string Name, Func<RuntimeCapabilityContext, RuntimeCapability>)>
            {
                ("Evaluate", context => RuntimeCapabilities.Evaluate(context, operation))
            };
            if (RuntimeCapabilities.IsSandboxOperation(operation))
                entryPoints.Add(("EvaluateSandbox",
                    context => RuntimeCapabilities.EvaluateSandbox(context, operation)));

            foreach (var entryPoint in entryPoints)
            foreach (var axis in axes)
            {
                var results = ordered.Select(pair =>
                {
                    var context = Known with
                    {
                        ClientVersion = axis is "runtime" ? "3.0.5" : pair.Text,
                        InstalledRuntimeVersion = axis is "client" ? "3.0.5" : pair.Text,
                        SdkPackageVersion = WslcSdk.PackageVersion, WindowsBuild = build, Channel = channel
                    };
                    return (pair.Text, pair.Version, Result: entryPoint.Item2(context));
                }).ToArray();

                foreach (var left in results)
                foreach (var right in results.Where(right => right.Version >= left.Version))
                {
                    if (operation == RuntimeOperation.LoadImage)
                        Assert.Equal(ImageLoadQualification.QualifiedSdkVersion == WslcSdk.PackageVersion &&
                            build == 26300 && channel == RuntimeChannel.Store && axis == "both" &&
                            left.Version >= new Version(3, 1, 0, 0), left.Result.IsAvailable);
                    if (left.Result.IsAvailable)
                        Assert.True(right.Result.IsAvailable,
                            $"{operation} {entryPoint.Name} build {build} channel {channel} axis {axis} {left.Text} -> {right.Text}");
                    if (left.Version == right.Version)
                    {
                        Assert.Equal(left.Result.IsAvailable, right.Result.IsAvailable);
                        Assert.Equal(left.Result.UnavailableReasons, right.Result.UnavailableReasons);
                    }
                }
            }
        }

        foreach (var build in builds)
        foreach (var operation in Enum.GetValues<RuntimeOperation>())
            Assert.False(RuntimeCapabilities.Evaluate(Known with
            {
                ClientVersion = "3.0.2", InstalledRuntimeVersion = "3.0.2",
                WindowsBuild = build, Channel = channel
            }, operation).IsAvailable, $"{operation} {build} {channel} is below the floor.");
        Assert.True(RuntimeCapabilities.Evaluate(Known with
        {
            ClientVersion = "10.2.7", InstalledRuntimeVersion = "10.2.7",
            WindowsBuild = 26300, Channel = channel
        }, RuntimeOperation.Discover).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(Known with
        {
            ClientVersion = "10.2.7", InstalledRuntimeVersion = "10.2.7",
            WindowsBuild = 26100, Channel = channel
        }, RuntimeOperation.PullImage).IsAvailable);
    }

    private static Version NormalizeForTest(string value)
    {
        var parsed = Version.Parse(value);
        return new(parsed.Major, parsed.Minor, parsed.Build, Math.Max(parsed.Revision, 0));
    }

    private static bool IsCliOperation(RuntimeOperation operation) =>
        RuntimeCapabilities.Evaluate(Known, operation).Route == RuntimeRoute.Cli;

    private static bool IsSdkOperation(RuntimeOperation operation) =>
        RuntimeCapabilities.Evaluate(Known, operation).Route == RuntimeRoute.SdkOwner;
}
