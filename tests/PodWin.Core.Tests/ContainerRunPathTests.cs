using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerRunPathTests
{
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.4")]
    public void BroaderSyntaxRoundTripsWithoutFilesystemAccess(ContainerCreationMode mode, string version)
    {
        var c = new ContainerRunConfiguration
        {
            Image = "alpine", EnvironmentFiles = [@"\\server\share\not-read.env", "Z:/not-read.env"],
            Mounts =
            [
                new() { Source = @"\\server\share", Target = "/unc" },
                new() { Source = @"Z:\", Target = "/drive" },
                new() { Source = "Z:/a,b=c", Target = "/a,b=\"quoted\"" },
                new() { Source = @"Z:\not-created", Target = "/new", CreateSourceIfMissing = true, ReadOnly = true },
                new() { Kind = ContainerMountKind.Tmpfs, Target = "/scratch", TmpfsOptions = ["ro", "noexec", "uid=1000"] },
                new() { Kind = ContainerMountKind.AnonymousVolume, Target = "/anonymous" }
            ],
            Ports =
            [
                new() { HostAddress = "::1", HostPort = 8080, HostPortEnd = 8082, ContainerPort = 80, ContainerPortEnd = 82 },
                new() { HostAddress = "127.0.0.1", ContainerPort = 65534, ContainerPortEnd = 65535, Protocol = ContainerPortProtocol.Udp }
            ]
        };
        var json = JsonSerializer.Serialize(c);
        var roundTrip = JsonSerializer.Deserialize<ContainerRunConfiguration>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(roundTrip));
        var preview = ContainerRunCommandBuilder.BuildPreview(roundTrip, new(1, "owned"), Known with { ClientVersion = version }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", mode == ContainerCreationMode.Run ? "run" : "create",
            "--publish", "[::1]:8080-8082:80-82/tcp", "--publish", "127.0.0.1::65534-65535/udp",
            "--env-file", @"\\server\share\not-read.env", "--env-file", "Z:/not-read.env",
            "--mount", @"type=bind,source=\\server\share,target=/unc,readonly=false",
            "--mount", @"type=bind,source=Z:\,target=/drive,readonly=false",
            "--mount", "type=bind,\"source=Z:/a,b=c\",\"target=/a,b=\"\"quoted\"\"\",readonly=false",
            "--volume", @"Z:\not-created:/new:ro", "--tmpfs", "/scratch:ro,noexec,uid=1000",
            "--mount", "type=volume,source=,target=/anonymous,readonly=false", "alpine"], preview.CliArguments);
    }

    [Theory]
    [InlineData(@"\\?\C:\file")]
    [InlineData(@"\\.\C:\file")]
    [InlineData(@"\\server")]
    [InlineData(@"\\server\share\..\file")]
    [InlineData(@"\\server\share\NUL.txt")]
    [InlineData(@"Z:\data:stream")]
    [InlineData(@"Z:/parent/../file")]
    public void UnsafeOrAmbiguousWindowsPathsHaveFieldErrors(string path)
    {
        var preview = Build(new()
        {
            Image = "alpine", EnvironmentFiles = [path], ContainerIdFile = path,
            Mounts = [new() { Source = path, Target = "/data" }]
        });
        foreach (var field in new[] { "EnvironmentFiles[0]", "ContainerIdFile", "Mounts[0].Source" })
            Assert.Contains(preview.Errors, error => error.Field == field);
        Assert.Null(preview.CliArguments);
        Assert.DoesNotContain(path, string.Join(" ", preview.Errors));
    }

    [Theory]
    [InlineData(@"C:\x\run.cid")]
    [InlineData("C:/x/run.cid")]
    [InlineData(@"\\server\share\run.cid")]
    [InlineData(@"\\server\share\dir\run.cid")]
    [InlineData(@"\\server/share/run.cid")]
    [InlineData(@"\\server\share/run.cid")]
    [InlineData(@"C:\x\NULL.cid")]
    [InlineData(@"C:\x\COM10")]
    [InlineData(@"C:\x\CONSOLE.cid")]
    [InlineData(@"C:\x\run.NUL")]
    [InlineData(@"C:\x\a.CON")]
    [InlineData(@"C:\x\ANUL.cid")]
    [InlineData(@"C:\x\XCOM1.cid")]
    [InlineData(@"C:\x\my file.cid")]
    [InlineData("C:\\x\\\u65E5\u672C.cid")]
    public void ContainerIdAndEnvironmentFilesAcceptExactDriveAndShareFilePaths(string path)
    {
        var preview = Build(new() { Image = "alpine", EnvironmentFiles = [path], ContainerIdFile = path });
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--env-file", path, "--cidfile", path, "alpine"],
            preview.CliArguments);
    }

    [Theory]
    [InlineData(@"C:\x\NUL.cid")]
    [InlineData(@"C:\x\nul.cid")]
    [InlineData(@"C:\x\NUL")]
    [InlineData(@"C:\x\NUL .cid")]
    [InlineData(@"C:\x\con.txt")]
    [InlineData(@"C:\x\PRN.cid")]
    [InlineData(@"C:\x\AUX.cid")]
    [InlineData(@"C:\x\COM1.cid")]
    [InlineData("C:\\x\\COM\u00B9.cid")]
    [InlineData("C:\\x\\COM\u00B2")]
    [InlineData(@"C:\x\LPT9")]
    [InlineData("C:\\x\\LPT\u00B3")]
    [InlineData(@"C:\x\CONIN$")]
    [InlineData(@"C:\x\CONOUT$.cid")]
    [InlineData(@"\\server\share\NUL.cid")]
    [InlineData(@"\\server\share\dir\COM1")]
    [InlineData(@"\\.\C:\x.cid")]
    [InlineData(@"\\.\pipe\x.cid")]
    [InlineData(@"\\.\NUL")]
    [InlineData(@"\\./pipe/x.cid")]
    [InlineData(@"\\?\C:\x.cid")]
    [InlineData(@"\\?\UNC\server\share\x.cid")]
    [InlineData(@"\\server\\share\x.cid")]
    [InlineData("relative.cid")]
    [InlineData(@"C:\x\name.")]
    [InlineData(@"C:\x\ name.cid")]
    [InlineData(@"C:\x\a:b.cid")]
    [InlineData(@"C:\x\a<b.cid")]
    [InlineData(@"C:\x\a>b.cid")]
    [InlineData("C:\\x\\a\"b.cid")]
    [InlineData(@"C:\x\a|b.cid")]
    [InlineData(@"C:\x\a?b.cid")]
    [InlineData(@"C:\x\a*b.cid")]
    [InlineData("C:\\x\\a\u0001b.cid")]
    [InlineData(@"C:\x\dir \run.cid")]
    [InlineData(@"C:\x\run.cid ")]
    [InlineData(@"C:\x\\run.cid")]
    [InlineData(@"C:\x\run.cid\")]
    [InlineData("\u00E9:\\x\\run.cid")]
    [InlineData(@"1:\x\run.cid")]
    public void ReservedDeviceAndMalformedPathsFailForContainerIdAndEnvironmentFiles(string path)
    {
        var preview = Build(new() { Image = "alpine", EnvironmentFiles = [path], ContainerIdFile = path });
        Assert.Null(preview.CliArguments);
        foreach (var field in new[] { "EnvironmentFiles[0]", "ContainerIdFile" })
            Assert.Contains(preview.Errors, error => error.Field == field);
        Assert.DoesNotContain(path, string.Join(" ", preview.Errors));
    }

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\server/share")]
    [InlineData(@"Z:\")]
    [InlineData("Z:/")]
    public void DriveAndShareRootsAreMountSourcesButNeverFilePaths(string root)
    {
        var mount = Build(new() { Image = "alpine", Mounts = [new() { Source = root, Target = "/data" }] });
        Assert.Empty(mount.Errors);
        Assert.Equal(["--session", "owned", "container", "run",
            "--mount", $"type=bind,source={root},target=/data,readonly=false", "alpine"], mount.CliArguments);

        var files = Build(new() { Image = "alpine", EnvironmentFiles = [root], ContainerIdFile = root });
        Assert.Null(files.CliArguments);
        foreach (var field in new[] { "EnvironmentFiles[0]", "ContainerIdFile" })
            Assert.Contains(files.Errors, error => error.Field == field);
        Assert.DoesNotContain(root, string.Join(" ", files.Errors));
    }

    [Theory]
    [InlineData(@"Z:\src", @"/data\child", @"type=bind,source=Z:\src,target=/data\child,readonly=false")]
    [InlineData(@"Z:\src", "/data:ro", @"type=bind,source=Z:\src,target=/data:ro,readonly=false")]
    [InlineData(@"Z:\src", "/data=value", @"type=bind,source=Z:\src,target=/data=value,readonly=false")]
    [InlineData(@"Z:\src", "/data,readonly=false", @"type=bind,source=Z:\src,""target=/data,readonly=false"",readonly=false")]
    [InlineData(@"Z:\src", "/\"data\"", "type=bind,source=Z:\\src,\"target=/\"\"data\"\"\",readonly=false")]
    [InlineData(@"C:\path,target=/other", "/data", @"type=bind,""source=C:\path,target=/other"",target=/data,readonly=false")]
    [InlineData(@"C:\path=value", "/data", @"type=bind,source=C:\path=value,target=/data,readonly=false")]
    public void BindMountFieldsWithCsvMetacharactersStaySingleQuotedValues(string source, string target, string expected)
    {
        var preview = Build(new() { Image = "alpine", Mounts = [new() { Source = source, Target = target }] });
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--mount", expected, "alpine"], preview.CliArguments);
    }

    [Theory]
    [InlineData(0, 1, 80, 81)]
    [InlineData(8080, 8079, 80, 81)]
    [InlineData(8080, 8082, 80, 81)]
    [InlineData(8080, null, 80, 81)]
    [InlineData(null, 8080, 80, 80)]
    [InlineData(8080, 8081, 81, 80)]
    [InlineData(8080, 8081, 80, 65536)]
    [InlineData(null, null, 81, 80)]
    [InlineData(null, null, 65535, 65536)]
    [InlineData(65535, 65536, 80, 81)]
    public void InvalidPortRangesNeverProduceArguments(int? host, int? hostEnd, int container, int end)
    {
        var preview = Build(new()
        {
            Image = "alpine", Ports = [new()
            {
                HostAddress = "::1", HostPort = host, HostPortEnd = hostEnd,
                ContainerPort = container, ContainerPortEnd = end
            }]
        });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "Ports[0]");
    }

    [Fact]
    public void SinglePortIpv6MappingUsesBracketedAddress()
    {
        var preview = Build(new()
        {
            Image = "alpine", Ports = [new() { HostAddress = "::1", HostPort = 8080, ContainerPort = 80 }]
        });
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--publish", "[::1]:8080:80/tcp", "alpine"],
            preview.CliArguments);
    }

    [Theory]
    [MemberData(nameof(InvalidMountRepresentations))]
    public void MountRepresentationConflictsAreExplicit(ContainerMount mount, string expectedField)
    {
        var preview = Build(new() { Image = "alpine", Mounts = [mount] });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == expectedField);
    }

    [Fact]
    public void CreateSourceIfMissingIsRejectedForNamedVolumes()
    {
        var preview = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Kind = ContainerMountKind.NamedVolume, Source = "cache", Target = "/cache", CreateSourceIfMissing = true }]
        });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "Mounts[0].CreateSourceIfMissing");
    }

    [Fact]
    public void CreateSourceIfMissingIsRejectedForTmpfsMounts()
    {
        var preview = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Kind = ContainerMountKind.Tmpfs, Target = "/tmp", CreateSourceIfMissing = true }]
        });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "Mounts[0].CreateSourceIfMissing");
    }

    public static IEnumerable<object[]> InvalidMountRepresentations()
    {
        yield return [new ContainerMount { Kind = ContainerMountKind.AnonymousVolume, Target = "/anon", CreateSourceIfMissing = true },
            "Mounts[0].CreateSourceIfMissing"];
        yield return [new ContainerMount { Source = @"Z:\valid", Target = "/bad:colon", CreateSourceIfMissing = true },
            "Mounts[0].Target"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp", TmpfsOptions = null! },
            "Mounts[0].TmpfsOptions"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp2", TmpfsOptions = ["mode=700"], TmpfsMode = 0 },
            "Mounts[0].TmpfsOptions"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp3", TmpfsOptions = ["ro,rw"] },
            "Mounts[0].TmpfsOptions[0]"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp4", TmpfsOptions = [null!] },
            "Mounts[0].TmpfsOptions[0]"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp5", TmpfsOptions = ["ro"], ReadOnly = true },
            "Mounts[0].TmpfsOptions"];
        yield return [new ContainerMount { Source = @"Z:\valid", Target = "/bind", TmpfsOptions = ["ro"] },
            "Mounts[0].TmpfsOptions"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp:colon", TmpfsOptions = ["ro"] },
            "Mounts[0].Target"];
        yield return [new ContainerMount { Kind = ContainerMountKind.Tmpfs, Target = "/tmp6", TmpfsOptions = ["ro"], TmpfsSizeBytes = 64 },
            "Mounts[0].TmpfsOptions"];
        yield return [new ContainerMount { Source = @"Z:\valid", Target = "/recursive", CreateSourceIfMissing = true, BindRecursive = "enabled" },
            "Mounts[0].BindRecursive"];
    }

    [Fact]
    public void SharedContainerNetworkingHasNoImplicitTargetOrPublishedPorts()
    {
        var configuration = new ContainerRunConfiguration { Image = "alpine", NetworkContainerId = "exact-container" };
        var json = JsonSerializer.Serialize(configuration);
        var preview = Build(JsonSerializer.Deserialize<ContainerRunConfiguration>(json)!);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--network", "container:exact-container", "alpine"],
            preview.CliArguments);
        var hostNamedContainer = Build(new() { Image = "alpine", NetworkContainerId = "host" });
        Assert.Empty(hostNamedContainer.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--network", "container:host", "alpine"],
            hostNamedContainer.CliArguments);
        foreach (var invalid in new[] { "", "--help", "name,alias=other", "name\0" })
        {
            var failed = Build(new() { Image = "alpine", NetworkContainerId = invalid });
            Assert.Null(failed.CliArguments);
            Assert.Contains(failed.Errors, error => error.Field == "NetworkContainerId");
        }
        var conflict = Build(new()
        {
            Image = "alpine", NetworkContainerId = "exact-container", Networks = [new() { Name = "custom" }]
        });
        Assert.Null(conflict.CliArguments);
        Assert.Contains(conflict.Errors, error => error.Field == "NetworkContainerId");
    }

    [Theory]
    [InlineData("Networks")]
    [InlineData("PrimaryIpAddress")]
    [InlineData("Ports")]
    [InlineData("PublishAll")]
    [InlineData("Hostname")]
    [InlineData("DnsServers")]
    public void SharedContainerNetworkingConflictsWithEveryOtherNetworkSetting(string competing)
    {
        var configuration = competing switch
        {
            "Networks" => new ContainerRunConfiguration
            {
                Image = "alpine", NetworkContainerId = "exact-container", Networks = [new() { Name = "custom" }]
            },
            "PrimaryIpAddress" => new ContainerRunConfiguration
            {
                Image = "alpine", NetworkContainerId = "exact-container", PrimaryIpAddress = "10.0.0.2"
            },
            "Ports" => new ContainerRunConfiguration
            {
                Image = "alpine", NetworkContainerId = "exact-container",
                Ports = [new() { HostAddress = "127.0.0.1", HostPort = 8080, ContainerPort = 80 }]
            },
            "PublishAll" => new ContainerRunConfiguration
            {
                Image = "alpine", NetworkContainerId = "exact-container", PublishAll = true
            },
            "Hostname" => new ContainerRunConfiguration
            {
                Image = "alpine", NetworkContainerId = "exact-container", Hostname = "web"
            },
            _ => new ContainerRunConfiguration
            {
                Image = "alpine", NetworkContainerId = "exact-container", DnsServers = ["127.0.0.1"]
            }
        };
        var preview = Build(configuration);
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "NetworkContainerId");
    }

    [Theory]
    [InlineData("ro")]
    [InlineData("noexec")]
    [InlineData("uid=1000")]
    [InlineData("mode=1777")]
    [InlineData("size=64M")]
    [InlineData("huge=within_size")]
    [InlineData("a-b_c=x/y.z-w_v")]
    public void TmpfsOptionTokensAcceptExplicitLowercaseNamesWithSimpleValues(string token)
    {
        var preview = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Kind = ContainerMountKind.Tmpfs, Target = "/scratch", TmpfsOptions = [token] }]
        });
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--tmpfs", "/scratch:" + token, "alpine"],
            preview.CliArguments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ro")]
    [InlineData("rO")]
    [InlineData("1x")]
    [InlineData("-ro")]
    [InlineData("_ro")]
    [InlineData("ro=")]
    [InlineData("uid=1,gid=2")]
    [InlineData("a:b")]
    [InlineData("a=b:c")]
    [InlineData("a b")]
    [InlineData("a=b c")]
    [InlineData("a\"b")]
    [InlineData("a=\"b\"")]
    [InlineData("a=b=c")]
    [InlineData("a=\u00E9")]
    [InlineData("ro\n")]
    [InlineData("\nro")]
    [InlineData("a=b\n")]
    [InlineData("a\0")]
    public void MalformedTmpfsOptionTokensFailClosed(string token)
    {
        var preview = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Kind = ContainerMountKind.Tmpfs, Target = "/scratch", TmpfsOptions = [token] }]
        });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "Mounts[0].TmpfsOptions[0]");
    }

    [Fact]
    public void RejectedTmpfsTokensAreNeverEchoed()
    {
        const string secret = "Secret-Marker-7f3a=value";
        var preview = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Kind = ContainerMountKind.Tmpfs, Target = "/scratch", TmpfsOptions = [secret] }]
        });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "Mounts[0].TmpfsOptions[0]");
        Assert.DoesNotContain("Secret-Marker", string.Join(" ", preview.Errors));
    }

    [Theory]
    [InlineData(false, "rw")]
    [InlineData(true, "ro")]
    public void CreateSourceIfMissingEmitsTheVolumeFormWithAnExplicitMode(bool readOnly, string mode)
    {
        var preview = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Source = @"Z:\not-created", Target = "/new", ReadOnly = readOnly, CreateSourceIfMissing = true }]
        });
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--volume", @"Z:\not-created:/new:" + mode, "alpine"],
            preview.CliArguments);
    }

    [Fact]
    public void UnpairedSurrogatesFailInsteadOfBeingLossilyReplaced()
    {
        var preview = Build(new()
        {
            Image = "alpine", Command = ["valid", "\ud800"],
            Environment = [new() { Name = "TOKEN", Value = "\udc00" }]
        });
        Assert.Null(preview.CliArguments);
        Assert.Contains(preview.Errors, error => error.Field == "Command[1]");
        Assert.Contains(preview.Errors, error => error.Field == "Environment[0]");
        var path = "Z:/bad\ud800";
        var paths = Build(new()
        {
            Image = "alpine", EnvironmentFiles = [path], ContainerIdFile = path,
            Mounts = [new() { Source = path, Target = "/data" }]
        });
        Assert.Null(paths.CliArguments);
        foreach (var field in new[] { "EnvironmentFiles[0]", "ContainerIdFile", "Mounts[0].Source" })
            Assert.Contains(paths.Errors, error => error.Field == field);
    }

    [Fact]
    public void UnpairedSurrogateSessionNamesFailInsteadOfBeingLossilyReplaced()
    {
        foreach (var name in new[] { "\ud800", "\udc00", "owned\ud800", "\udc00owned", "ow\ud800ned" })
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(new() { Image = "alpine" }, new(1, name), Known,
                ContainerCreationMode.Run);
            Assert.Null(preview.CliArguments);
            Assert.Contains(preview.Errors, error => error.Field == "session");
        }
    }

    private static ContainerRunPreview Build(ContainerRunConfiguration c) =>
        ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"), Known, ContainerCreationMode.Run);
}
