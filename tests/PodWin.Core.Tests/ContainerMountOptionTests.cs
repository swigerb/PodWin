using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerMountOptionTests
{
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.4")]
    public void StructuredMountsRoundTripWithExactArguments(ContainerCreationMode mode, string version)
    {
        var configuration = new ContainerRunConfiguration
        {
            Image = "alpine", Mounts =
            [
                new() { Kind = ContainerMountKind.AnonymousVolume, Target = "/anonymous", ReadOnly = true },
                new() { Kind = ContainerMountKind.Tmpfs, Target = "/scratch", TmpfsSizeBytes = 1048576,
                    TmpfsMode = 0x1C0, ReadOnly = true },
                new() { Kind = ContainerMountKind.Tmpfs, Target = "/defaults", TmpfsSizeBytes = 0, TmpfsMode = 0 },
                new() { Source = @"Z:\not-probed", Target = "/bind", BindRecursive = "enabled" }
            ]
        };
        var json = JsonSerializer.Serialize(configuration);
        var roundTrip = JsonSerializer.Deserialize<ContainerRunConfiguration>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(roundTrip));
        var preview = ContainerRunCommandBuilder.BuildPreview(roundTrip, new(1, "owned"),
            Known with { ClientVersion = version }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", mode == ContainerCreationMode.Run ? "run" : "create",
            "--mount", "type=volume,source=,target=/anonymous,readonly=true",
            "--mount", "type=tmpfs,source=,target=/scratch,readonly=true,tmpfs-size=1048576,tmpfs-mode=700",
            "--mount", "type=tmpfs,source=,target=/defaults,readonly=false,tmpfs-size=0,tmpfs-mode=0",
            "--mount", @"type=bind,source=Z:\not-probed,target=/bind,readonly=false,bind-recursive=enabled",
            "alpine"], preview.CliArguments);
    }

    public static IEnumerable<object[]> InvalidMountOptions()
    {
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Source = "not-allowed" }, "Source"];
        yield return [new ContainerMount { Kind = ContainerMountKind.AnonymousVolume, Source = "named" }, "Source"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, TmpfsSizeBytes = -1 }, "TmpfsSizeBytes"];
        yield return [new ContainerMount { Kind = ContainerMountKind.AnonymousVolume, TmpfsMode = 1 }, "TmpfsMode"];
        yield return [new ContainerMount { Kind = ContainerMountKind.AnonymousVolume, TmpfsSizeBytes = 0 }, "TmpfsSizeBytes"];
        yield return [new ContainerMount { BindRecursive = "disabled" }, "BindRecursive"];
        yield return [new ContainerMount { BindRecursive = "readonly" }, "BindRecursive"];
        yield return [new ContainerMount { BindRecursive = "writable" }, "BindRecursive"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, BindRecursive = "enabled" }, "BindRecursive"];
        yield return [new ContainerMount { BindPropagation = "rprivate" }, "BindPropagation"];
        yield return [new ContainerMount { BindNonRecursive = false }, "BindNonRecursive"];
        yield return [new ContainerMount { VolumeNoCopy = false }, "VolumeNoCopy"];
        yield return [new ContainerMount { VolumeDriver = "local" }, "VolumeDriver"];
        yield return [new ContainerMount { VolumeLabels = [new() { Key = "secret", Value = "secret" }] }, "VolumeLabels"];
        yield return [new ContainerMount { VolumeOptions = [new() { Key = "secret", Value = "secret" }] }, "VolumeOptions"];
        yield return [new ContainerMount { VolumeLabels = null! }, "VolumeLabels"];
        yield return [new ContainerMount { VolumeOptions = null! }, "VolumeOptions"];
        yield return [new ContainerMount { Consistency = "cached" }, "Consistency"];
    }

    [Theory]
    [MemberData(nameof(InvalidMountOptions))]
    public void InvalidAndUnsupportedOptionsNeverProducePartialArguments(ContainerMount mount, string field)
    {
        var json = JsonSerializer.Serialize(mount);
        var roundTrip = JsonSerializer.Deserialize<ContainerMount>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(roundTrip));
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(
                new() { Image = "alpine", Mounts = [roundTrip] }, new(1, "owned"), Known, mode);
            Assert.Null(preview.CliArguments);
            Assert.Contains(preview.Errors, error => error.Field == "Mounts[0]." + field);
            Assert.DoesNotContain("secret", string.Join(" ", preview.Errors));
        }
    }

    [Fact]
    public void DuplicateDestinationsAcrossKindsAndUnavailableRuntimesFailClosed()
    {
        var configuration = new ContainerRunConfiguration
        {
            Image = "alpine", Mounts =
            [
                new() { Kind = ContainerMountKind.AnonymousVolume, Target = "/same" },
                new() { Kind = ContainerMountKind.Tmpfs, Target = "/same" }
            ]
        };
        var duplicate = ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"), Known, ContainerCreationMode.Run);
        Assert.Null(duplicate.CliArguments);
        Assert.Contains(duplicate.Errors, error => error.Field == "Mounts[1].Target");
        var gated = ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"),
            Known with { ClientVersion = "3.0.2" }, ContainerCreationMode.Run);
        Assert.Null(gated.CliArguments);
        Assert.Contains(gated.Errors, error => error.Field == "Mounts");
    }
}
