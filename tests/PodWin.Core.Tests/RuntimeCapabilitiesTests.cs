using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class RuntimeCapabilitiesTests
{
    private const string wslc305RuntimeRequired =
        "SDK execution on this OS build is verified only with the installed WSLc 3.0.5 runtime.";

    private static RuntimeCapabilityContext Known => new(
        "3.0.3", "3.0.4", "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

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
    public void StreamProcessCapabilityRequiresRuntime305()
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
                ["Stream-mode process IO is qualified only with WSLc runtime 3.0.5."],
                unavailable.UnavailableReasons);
        }
        Assert.True(RuntimeCapabilities.EvaluateSandbox(
            context with { InstalledRuntimeVersion = "3.0.5" },
            operation).IsAvailable);
        Assert.True(RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead(
            context with { InstalledRuntimeVersion = null },
            operation).IsAvailable);
        Assert.False(RuntimeCapabilities.EvaluateSandbox(
            context with
            {
                InstalledRuntimeVersion = "3.0.5",
                Architecture = RuntimeArchitecture.Arm64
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
    [InlineData("3.0.5.1", false)]
    [InlineData("3.0.6", false)]
    [InlineData("4.0.0", false)]
    [InlineData("3.0.2", false)]
    [InlineData("3.0.3.1", false)]
    [InlineData("3.0", false)]
    [InlineData("v3.0.3", false)]
    [InlineData("3.0.3-preview", false)]
    [InlineData(" 3.0.3", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CliReadTableDoesNotAssumeForwardCompatibility(string? version, bool available)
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
    [InlineData("3.0.5", false)]
    [InlineData("3.0.5.0", false)]
    [InlineData("3.0.5.1", false)]
    [InlineData("3.0.6", false)]
    public void NetworkRemovalRemainsBoundAtPatch4(string version, bool available)
    {
        Assert.Equal(available, RuntimeCapabilities.Evaluate(
            Known with { ClientVersion = version }, RuntimeOperation.NetworkRemove).IsAvailable);
    }

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.4", true)]
#if PODWIN_QUAL_IMAGE305
    [InlineData("3.0.5", true)]
#else
    [InlineData("3.0.5", false)]
#endif
    public void ImageRemovalUsesTheReviewedPatch4CliGate(string version, bool available) =>
        Assert.Equal(available, RuntimeCapabilities.Evaluate(
            Known with { ClientVersion = version }, RuntimeOperation.ImageRemove).IsAvailable);

    [Theory]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.3.0", true)]
    [InlineData("3.0.4", false)]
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
    [InlineData("3.0.5", false)]
    [InlineData("3.0.5.0", false)]
    [InlineData("4.0.0", false)]
    [InlineData("3.0.2", false)]
    [InlineData("3.0.3.1", false)]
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
    [InlineData("3.0.5.1", false)]
    [InlineData("3.0.6", false)]
    [InlineData("4.0.0", false)]
    [InlineData(null, false)]
    public void SandboxRuntimeGateAcceptsOnlyTheReviewedPatchRange(string? version, bool available)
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
    [InlineData("3.0.5.1", false)]
    [InlineData("3.0.6", false)]
    [InlineData("4.0.0", false)]
    [InlineData(null, false)]
    public void ImagePullRuntimeGateAcceptsPatch5OnlyForImagePullOperations(string? version, bool available)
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
    public void Patch5RuntimeStillRefusedForNonSandboxSdkOperations(string version)
    {
        var context = Known with { InstalledRuntimeVersion = version };
        foreach (var operation in new[] { RuntimeOperation.Gpu, RuntimeOperation.VhdVolumes })
        {
            var result = RuntimeCapabilities.Evaluate(context, operation);
            Assert.False(result.IsAvailable);
            Assert.StartsWith("Installed WSLc runtime", Assert.Single(result.UnavailableReasons));
        }
    }

    [Theory]
    [InlineData("3.0.3", true, true)]
    [InlineData("3.0.4", true, true)]
    [InlineData("3.0.5", true, false)]
    [InlineData("3.0.5.0", true, false)]
    [InlineData("3.0.5.1", false, false)]
    [InlineData("3.0.6", false, false)]
    [InlineData("invalid", false, false)]
    [InlineData(null, false, false)]
    public void SandboxClientReviewIsSeparateFromTheGeneralClientReview(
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
                SdkPackageVersion = "3.0.3",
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
    [InlineData(26099, RuntimeArchitecture.X64, RuntimeChannel.Direct, "3.0.3")]
    [InlineData(26300, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, "3.0.3")]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Unknown, "3.0.3")]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, "3.0.4")]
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
        Assert.False(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkRemove).IsAvailable);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void QualifiedWslc305SupportsReadsAndOwnedSandboxButNotOrdinaryMutations(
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
        Assert.False(RuntimeCapabilities.Evaluate(
            context, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable);
        Assert.True(RuntimeCapabilities.EvaluateSandbox(
            context, RuntimeOperation.CreateStartEnvironment).IsAvailable);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void Arm64AndUnknownVersionsFailEveryUserFacingAction(RuntimeChannel channel)
    {
        var arm64 = Known with
        {
            ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5",
            Architecture = RuntimeArchitecture.Arm64, Channel = channel
        };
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
            Assert.False(RuntimeCapabilities.Evaluate(arm64, operation).IsAvailable);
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
    public void Builds26100And26200RequirePatch5RuntimeForSdkOwnerOperations(int build, string runtime)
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
    public void Builds26100And26200AdmitPatch5RuntimeForReviewedSdkOwnerOperations(int build)
    {
        var context = Known with { WindowsBuild = build, InstalledRuntimeVersion = "3.0.5" };
        Assert.All(new[] { RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage },
            operation => Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
        Assert.All(sandboxOperations,
            operation => Assert.True(RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable));
    }

    [Theory]
    [InlineData("3.0.3")]
    [InlineData("3.0.4")]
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
    public void Patch5OnlyBuildsDoNotDuplicateMissingOrMalformedRuntimeReasons(string? runtime)
    {
        var result = RuntimeCapabilities.Evaluate(
            Known with { WindowsBuild = 26100, InstalledRuntimeVersion = runtime },
            RuntimeOperation.CreateStartEnvironment);

        var reason = Assert.Single(result.UnavailableReasons);
        Assert.Contains("Installed WSLc runtime version is missing or malformed", reason);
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
    [InlineData(22621, RuntimeArchitecture.X64, RuntimeChannel.Direct, false)]
    [InlineData(26099, RuntimeArchitecture.X64, RuntimeChannel.Direct, false)]
    [InlineData(26101, RuntimeArchitecture.X64, RuntimeChannel.Direct, false)]
    [InlineData(26199, RuntimeArchitecture.X64, RuntimeChannel.Store, false)]
    [InlineData(26201, RuntimeArchitecture.X64, RuntimeChannel.Store, false)]
    [InlineData(26301, RuntimeArchitecture.X64, RuntimeChannel.Direct, false)]
    [InlineData(26301, RuntimeArchitecture.X64, RuntimeChannel.Store, false)]
    [InlineData(27000, RuntimeArchitecture.X64, RuntimeChannel.Direct, false)]
    [InlineData(27000, RuntimeArchitecture.X64, RuntimeChannel.Store, false)]
    [InlineData(26300, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, false)]
    [InlineData(26300, RuntimeArchitecture.X64, RuntimeChannel.Unknown, false)]
    public void Patch5CliReadsRequireAReviewedBuildX64AndAKnownChannel(int build, RuntimeArchitecture architecture,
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
    [InlineData(22000, RuntimeChannel.Direct)]
    [InlineData(22621, RuntimeChannel.Store)]
    [InlineData(26099, RuntimeChannel.Direct)]
    [InlineData(26101, RuntimeChannel.Store)]
    [InlineData(26199, RuntimeChannel.Direct)]
    [InlineData(26201, RuntimeChannel.Store)]
    [InlineData(26301, RuntimeChannel.Direct)]
    [InlineData(26301, RuntimeChannel.Store)]
    [InlineData(27000, RuntimeChannel.Direct)]
    [InlineData(27000, RuntimeChannel.Store)]
    public void Patch5RefusesEveryReviewedOperationOutsideTheReviewedBuildSet(int build, RuntimeChannel channel)
    {
        var context = Known with
        {
            ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5",
            WindowsBuild = build, Architecture = RuntimeArchitecture.X64, Channel = channel
        };
        Assert.All(cliReadOperations.Concat(sdkOperations).Append(RuntimeOperation.VolumeRemove)
                .Append(RuntimeOperation.NetworkRemove),
            operation =>
            {
                var result = RuntimeCapabilities.Evaluate(context, operation);
                Assert.False(result.IsAvailable);
                Assert.NotEmpty(result.UnavailableReasons);
            });
        Assert.All(sandboxOperations,
            operation =>
            {
                var result = RuntimeCapabilities.EvaluateSandbox(context, operation);
                Assert.False(result.IsAvailable);
                Assert.NotEmpty(result.UnavailableReasons);
            });
    }

    [Fact]
    public void Patch5RefusesEveryReviewedOperationOnArm64()
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var context = Known with
            {
                ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5",
                Architecture = RuntimeArchitecture.Arm64, Channel = channel
            };
            Assert.All(cliReadOperations.Concat(sdkOperations).Append(RuntimeOperation.VolumeRemove)
                    .Append(RuntimeOperation.NetworkRemove),
                operation => Assert.False(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
        }
    }

    [Fact]
    public void Patch5VolumeRemovalUsesASpecificReasonOnUnreviewedBuild()
    {
        var capability = RuntimeCapabilities.Evaluate(
            Known with { ClientVersion = "3.0.5", WindowsBuild = 22631 },
            RuntimeOperation.VolumeRemove);

        Assert.False(capability.IsAvailable);
        Assert.Equal(
            ["WSLc 3.0.5 volume removal is unverified on this OS build; only builds 26100, 26200 and 26300 have reviewed evidence."],
            capability.UnavailableReasons);
    }

    [Fact]
    public void Patch5CliReadsUseASpecificReasonOnUnreviewedBuild()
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

            Assert.False(capability.IsAvailable);
            Assert.Equal(
                ["WSLc 3.0.5 CLI reads are unverified on this OS build; only builds 26100, 26200 and 26300 have reviewed evidence."],
                capability.UnavailableReasons);
        }
    }

    [Theory]
    [InlineData(26100, RuntimeChannel.Direct)]
    [InlineData(26200, RuntimeChannel.Direct)]
    [InlineData(26300, RuntimeChannel.Direct)]
    [InlineData(26100, RuntimeChannel.Store)]
    [InlineData(26200, RuntimeChannel.Store)]
    [InlineData(26300, RuntimeChannel.Store)]
    public void Patch5VolumeRemovalIsAvailableOnlyOnReviewedX64Builds(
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
            Assert.False(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkRemove).IsAvailable);
            Assert.All(new[] { RuntimeOperation.Gpu, RuntimeOperation.VhdVolumes,
                RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.NonTtyProcess },
                operation => Assert.False(RuntimeCapabilities.Evaluate(context, operation).IsAvailable));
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
            "3.0.5.0", "3.0.5.1", "3.0.6", "4.0.0"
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
    [InlineData("3.0.6")]
    [InlineData("3.0.5.1")]
    [InlineData("malformed")]
    public void NewerAndMalformedPatch5VersionsRefuseEveryReviewedOperation(string version)
    {
        var context = Known with { ClientVersion = version, InstalledRuntimeVersion = version };
        Assert.All(cliReadOperations.Concat(sdkOperations).Append(RuntimeOperation.VolumeRemove)
                .Append(RuntimeOperation.NetworkRemove),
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
    [InlineData(26100, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, false, "3.0.5 runtime")]
    [InlineData(26200, RuntimeArchitecture.X64, RuntimeChannel.Store, true, false, "3.0.5 runtime")]
    [InlineData(26099, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, false, "OS build")]
    [InlineData(26101, RuntimeArchitecture.X64, RuntimeChannel.Store, true, false, "OS build")]
    [InlineData(26301, RuntimeArchitecture.X64, RuntimeChannel.Direct, true, false, "OS build")]
    [InlineData(26300, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, false, false, "ARM64")]
    [InlineData(26300, RuntimeArchitecture.Unknown, RuntimeChannel.Direct, false, false, "architectures")]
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
    public void DirectAndStoreHaveIdenticalDecisionsForEveryOperationAndHostMatrixCell()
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
            Known with { InstalledRuntimeVersion = null, SdkPackageVersion = null }
        ];

        foreach (var direct in directCells)
        {
            var store = direct with { Channel = RuntimeChannel.Store };
            foreach (var operation in Enum.GetValues<RuntimeOperation>())
            {
                var directResult = RuntimeCapabilities.Evaluate(direct, operation);
                var storeResult = RuntimeCapabilities.Evaluate(store, operation);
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
        Assert.False(RuntimeCapabilities.Evaluate(Known with { ClientVersion = "3.0.5.1" }, RuntimeOperation.NetworkInventory).IsAvailable);
        var client = new WslcClient(new NeverRunner());
        foreach (var context in new[]
        {
            Known with { ClientVersion = "3.0.5.1" }, Known with { ClientVersion = "malformed" },
            Known with { ClientVersion = null }, Known with { WindowsBuild = null },
            Known with { WindowsBuild = 22000 }, Known with { Architecture = RuntimeArchitecture.Arm64 },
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
}
