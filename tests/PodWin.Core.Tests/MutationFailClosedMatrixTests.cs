using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class MutationFailClosedMatrixTests
{
    private const string containerId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly RuntimeSession session = new(3, "owned");
    private static readonly RuntimeCapabilityContext qualified = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static readonly RuntimeOperation[] sandboxOperations =
        [RuntimeOperation.CreateStartEnvironment, RuntimeOperation.PullImage,
         RuntimeOperation.ContainerCreateStartStopDelete, RuntimeOperation.NonTtyProcess];

    private static RuntimeCapabilityContext Cell(string key) => key switch
    {
        "store" => qualified with { Channel = RuntimeChannel.Store },
        "unknown-channel" => qualified with { Channel = RuntimeChannel.Unknown },
        "build-22621" => qualified with { WindowsBuild = 22621 },
        "build-26099" => qualified with { WindowsBuild = 26099 },
        "build-26101" => qualified with { WindowsBuild = 26101 },
        "build-26199" => qualified with { WindowsBuild = 26199 },
        "build-26201" => qualified with { WindowsBuild = 26201 },
        "build-26301" => qualified with { WindowsBuild = 26301 },
        "build-null" => qualified with { WindowsBuild = null },
        "arm64" => qualified with { Architecture = RuntimeArchitecture.Arm64 },
        "arm64-28000" => qualified with { Architecture = RuntimeArchitecture.Arm64, WindowsBuild = 28000 },
        "build-28000" => qualified with { WindowsBuild = 28000 },
        "build-28100" => qualified with { WindowsBuild = 28100 },
        "unknown-arch" => qualified with { Architecture = RuntimeArchitecture.Unknown },
        "client-3.0.5" => qualified with { ClientVersion = "3.0.5" },
        "client-3.0.2" => qualified with { ClientVersion = "3.0.2" },
        "client-null" => qualified with { ClientVersion = null },
        "package-3.0.4" => qualified with { SdkPackageVersion = "3.0.4" },
        "package-null" => qualified with { SdkPackageVersion = null },
        "runtime-3.0.2" => qualified with { InstalledRuntimeVersion = "3.0.2" },
        "runtime-null" => qualified with { InstalledRuntimeVersion = null },
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    private static IReadOnlyList<string> BuildLifecycle(string action, RuntimeCapabilityContext context) => action switch
    {
        "start" => ContainerLifecycleCommandBuilder.BuildStart(session, containerId, context),
        "stop" => ContainerLifecycleCommandBuilder.BuildStop(session, containerId, context),
        "restart" => ContainerLifecycleCommandBuilder.BuildRestart(session, containerId, context),
        "kill" => ContainerLifecycleCommandBuilder.BuildKill(session, containerId, context),
        "rm" => ContainerLifecycleCommandBuilder.BuildRemove(session, containerId, context),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private static RuntimeCapabilityContext SandboxCell(string key)
    {
        var patch5 = qualified with { ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5" };
        return key switch
        {
            "direct" => patch5,
            "store" => patch5 with { Channel = RuntimeChannel.Store },
            "build-26100" => patch5 with { WindowsBuild = 26100 },
            "store-build-26100" => patch5 with { Channel = RuntimeChannel.Store, WindowsBuild = 26100 },
            "build-26200" => patch5 with { WindowsBuild = 26200 },
            "store-build-26200" => patch5 with { Channel = RuntimeChannel.Store, WindowsBuild = 26200 },
            "below-build-26100" => patch5 with { WindowsBuild = 26099 },
            "above-build-26100" => patch5 with { WindowsBuild = 26101 },
            "below-build-26200" => patch5 with { WindowsBuild = 26199 },
            "above-build-26200" => patch5 with { WindowsBuild = 26201 },
            "above-build" => patch5 with { WindowsBuild = 26301 },
            "store-above-build" => patch5 with { Channel = RuntimeChannel.Store, WindowsBuild = 26301 },
            "far-above-build" => patch5 with { WindowsBuild = 27000 },
            "store-far-above-build" => patch5 with { Channel = RuntimeChannel.Store, WindowsBuild = 27000 },
            "arm64" => patch5 with { Architecture = RuntimeArchitecture.Arm64 },
            "store-arm64" => patch5 with { Channel = RuntimeChannel.Store, Architecture = RuntimeArchitecture.Arm64 },
            "build-28000" => patch5 with { WindowsBuild = 28000 },
            "store-arm64-28000" => patch5 with
            {
                Channel = RuntimeChannel.Store, Architecture = RuntimeArchitecture.Arm64, WindowsBuild = 28000
            },
            "arm64-28100" => patch5 with { Architecture = RuntimeArchitecture.Arm64, WindowsBuild = 28100 },
            "unknown-arch" => patch5 with { Architecture = RuntimeArchitecture.Unknown },
            "store-unknown-arch" => patch5 with
            {
                Channel = RuntimeChannel.Store, Architecture = RuntimeArchitecture.Unknown
            },
            "runtime-3.0.2" => patch5 with { InstalledRuntimeVersion = "3.0.2" },
            "client-3.0.2" => patch5 with { ClientVersion = "3.0.2" },
            "runtime-3.0.4" => patch5 with { InstalledRuntimeVersion = "3.0.4" },
            "runtime-3.0.4-store" => patch5 with
            {
                InstalledRuntimeVersion = "3.0.4", Channel = RuntimeChannel.Store
            },
            "package-3.0.4" => patch5 with { SdkPackageVersion = "3.0.4" },
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
    }

    [Theory]
    [InlineData("direct", true)]
    [InlineData("store", true)]
    [InlineData("build-26100", true)]
    [InlineData("store-build-26100", true)]
    [InlineData("build-26200", true)]
    [InlineData("store-build-26200", true)]
    [InlineData("below-build-26100", false)]
    [InlineData("above-build-26100", true)]
    [InlineData("below-build-26200", true)]
    [InlineData("above-build-26200", true)]
    [InlineData("above-build", true)]
    [InlineData("store-above-build", true)]
    [InlineData("far-above-build", true)]
    [InlineData("store-far-above-build", true)]
    [InlineData("arm64", true)]
    [InlineData("store-arm64", true)]
    [InlineData("build-28000", true)]
    [InlineData("store-arm64-28000", true)]
    [InlineData("arm64-28100", true)]
    [InlineData("unknown-arch", false)]
    [InlineData("store-unknown-arch", false)]
    [InlineData("runtime-3.0.2", false)]
    [InlineData("client-3.0.2", false)]
    [InlineData("runtime-3.0.4", true)]
    [InlineData("runtime-3.0.4-store", true)]
    [InlineData("package-3.0.4", false)]
    public void SandboxPathIsAvailableOnlyOnTheReviewedMutationCells(string cell, bool available)
    {
        var context = SandboxCell(cell);
        var admitted = RuntimeCapabilities.IsReviewedSandboxClientVersion(context.ClientVersion) &&
            sandboxOperations.All(operation => RuntimeCapabilities.EvaluateSandbox(context, operation).IsAvailable);
        Assert.Equal(available, admitted);
    }

    [Theory]
    [InlineData("unknown-channel")]
    [InlineData("build-22621")]
    [InlineData("build-26099")]
    [InlineData("build-null")]
    [InlineData("unknown-arch")]
    [InlineData("client-3.0.2")]
    [InlineData("client-null")]
    [InlineData("package-3.0.4")]
    [InlineData("package-null")]
    [InlineData("runtime-3.0.2")]
    [InlineData("runtime-null")]
    public void EveryLifecycleMutationIsRefusedOnEveryUnqualifiedCellBeforeAnyArgvExists(string cell)
    {
        foreach (var action in new[] { "start", "stop", "restart", "kill", "rm" })
            Assert.Throws<NotSupportedException>(() => BuildLifecycle(action, Cell(cell)));
    }

    [Theory]
    [InlineData("build-26101")]
    [InlineData("build-26199")]
    [InlineData("build-26201")]
    [InlineData("build-26301")]
    [InlineData("build-28000")]
    [InlineData("build-28100")]
    [InlineData("arm64")]
    [InlineData("arm64-28000")]
    public void EveryLifecycleMutationIsBuiltOnArm64AndOnNewerBuilds(string cell)
    {
        var context = Cell(cell);
        foreach (var action in new[] { "start", "stop", "restart", "kill", "rm" })
            Assert.Equal(BuildLifecycle(action, qualified), BuildLifecycle(action, context));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("stop")]
    [InlineData("restart")]
    [InlineData("kill")]
    [InlineData("rm")]
    public void QualifiedStoreUsesTheSameLifecycleCapabilityGateAsDirect(string action)
    {
        foreach (var build in new[] { 26100, 26200, 26300 })
        {
            var direct = qualified with { WindowsBuild = build };
            var store = Cell("store") with { WindowsBuild = build };
            if (build == 26300)
            {
                Assert.Equal(BuildLifecycle(action, direct), BuildLifecycle(action, store));
                continue;
            }

            var directError = Assert.Throws<NotSupportedException>(() => BuildLifecycle(action, direct));
            var storeError = Assert.Throws<NotSupportedException>(() => BuildLifecycle(action, store));
            Assert.Equal(directError.Message, storeError.Message);
            Assert.Contains(
                "SDK execution on this OS build requires the installed WSLc runtime 3.0.5 or later.",
                directError.Message);
        }
    }

    [Theory]
    [InlineData("unknown-channel")]
    [InlineData("build-null")]
    [InlineData("unknown-arch")]
    [InlineData("client-null")]
    public void VolumeRemoveIsRefusedOnEveryUnqualifiedCliCell(string cell) =>
        Assert.All(new Action[]
        {
            () => VolumeMutationCommandBuilder.BuildRemove(session, "data", Cell(cell)),
            () => NetworkMutationCommandBuilder.BuildRemove(
                session, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Cell(cell)),
            () => ImageMutationCommandBuilder.BuildRemove(
                session, "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                false, Cell(cell))
        }, action => Assert.Throws<NotSupportedException>(action));

    [Fact]
    public void Patch5VolumeNetworkAndImageRemovalShareTheClientFloor()
    {
        var context = Cell("client-3.0.5");

        Assert.Equal(["--session", "owned", "volume", "remove", "data"],
            VolumeMutationCommandBuilder.BuildRemove(session, "data", context));
        Assert.Equal(
            ["--session", "owned", "network", "remove",
                "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"],
            NetworkMutationCommandBuilder.BuildRemove(
                session, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", context));
        Assert.Equal(
            ["--session", "owned", "image", "remove",
                "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "--no-prune"],
            ImageMutationCommandBuilder.BuildRemove(
                session, "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                false, context));
    }

    [Fact]
    public void VolumeRemoveUsesTheCliCellNotTheSdkOwnerCell() =>
        Assert.Equal(["--session", "owned", "volume", "remove", "data"],
            VolumeMutationCommandBuilder.BuildRemove(session, "data", Cell("store") with { WindowsBuild = 22621 }));

    [Fact]
    public void EveryMutationArgvStartsWithTheExactSessionAndNeverFallsBackToTheDefault()
    {
        List<IReadOnlyList<string>> argvs = [];
        foreach (var action in new[] { "start", "stop", "restart", "kill", "rm" })
            argvs.Add(BuildLifecycle(action, qualified));
        argvs.Add(VolumeMutationCommandBuilder.BuildRemove(session, "data", qualified));
        argvs.Add(NetworkMutationCommandBuilder.BuildRemove(
            session, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", qualified));
        argvs.Add(ImageMutationCommandBuilder.BuildRemove(
            session, "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            false, qualified));
        Assert.Equal(8, argvs.Count);
        Assert.All(argvs, argv =>
        {
            Assert.Equal("--session", argv[0]);
            Assert.Equal("owned", argv[1]);
            Assert.Equal(1, argv.Count(argument => argument == "--session"));
        });
    }
}
