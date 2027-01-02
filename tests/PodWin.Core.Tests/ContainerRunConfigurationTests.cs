using System.Globalization;
using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerRunConfigurationTests
{
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(ContainerCreationMode.Create, false, false)]
    [InlineData(ContainerCreationMode.Create, true, false)]
    [InlineData(ContainerCreationMode.Run, false, false)]
    [InlineData(ContainerCreationMode.Run, true, false)]
    [InlineData(ContainerCreationMode.Run, false, true)]
    [InlineData(ContainerCreationMode.Run, true, true)]
    public void EveryOptionRoundTripsToExactOrderedArguments(ContainerCreationMode mode, bool remove, bool detach)
    {
        string[] command = ["--literal-command", "", "two words", "\"quoted\"", "end\\", ";", "$(no)", "héllo世界"];
        var configuration = new ContainerRunConfiguration
        {
            Image = "registry.example:5000/team/image:tag", Name = "Web_1.test",
            Command = command, AutoRemove = remove, Detach = detach
        };
        var preview = ContainerRunCommandBuilder.BuildPreview(configuration, new(7, "Dev & Test"), Known, mode);
        List<string> expected = ["--session", "Dev & Test", "container",
            mode == ContainerCreationMode.Create ? "create" : "run", "--name", configuration.Name];
        if (remove) expected.Add("--rm");
        if (detach) expected.Add("--detach");
        expected.Add(configuration.Image);
        expected.AddRange(command);
        Assert.Empty(preview.Errors);
        Assert.Equal(expected, preview.CliArguments);
        Assert.Equal(command, preview.CliArguments!.TakeLast(command.Length));
        Assert.Equal(RuntimeRoute.SdkOwner, preview.RequiredMutationRoute);
        command[0] = "changed";
        Assert.Equal("--literal-command", preview.CliArguments![^8]);
        Assert.DoesNotContain("registry.example", configuration.ToString());
        Assert.DoesNotContain("literal-command", preview.ToString());
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create, "alpine")]
    [InlineData(ContainerCreationMode.Run, "alpine")]
    [InlineData(ContainerCreationMode.Create, "registry.example:5000/team/image:Release_1")]
    [InlineData(ContainerCreationMode.Run, "registry.example:5000/team/image:Release_1")]
    public void DefaultsDoNotOverrideImageCommandOrAddFlags(ContainerCreationMode mode, string reference)
    {
        var image = reference + "@sha256:" + new string('a', 64);
        var preview = Build(new() { Image = image }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container",
            mode == ContainerCreationMode.Create ? "create" : "run", image],
            preview.CliArguments);
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.3.0")]
    [InlineData(ContainerCreationMode.Create, "3.0.4")]
    [InlineData(ContainerCreationMode.Run, "3.0.4.0")]
    public void ProcessNetworkResourceOptionsSerializeAndGenerateExactArgv(ContainerCreationMode mode, string version)
    {
        string[] aliases = ["web", "web-2"];
        ContainerNetworkAttachment[] networks =
        [
            new() { Name = "front", Aliases = aliases },
            new() { Name = "back", Aliases = ["database"] }
        ];
        string[] entrypoint = ["/bin/entry point;$(no)"];
        const string literal = "--help =two words; $(no) \"quoted\" end\\ héllo世界\nline";
        ContainerLabel[] labels =
        [
            new() { Key = "example.test/key", Value = literal },
            new() { Key = "example.test/key", Value = "" }
        ];
        var configuration = new ContainerRunConfiguration
        {
            Image = "alpine", Name = "test", Command = ["--literal", "", literal],
            AutoRemove = true, Detach = mode == ContainerCreationMode.Run,
            Ports = [new() { HostAddress = "127.0.0.1", HostPort = 8080, ContainerPort = 80 }],
            Environment = [new() { Name = "TOKEN", Value = literal }],
            EnvironmentFiles = [@"Z:\not-read.env"],
            Mounts = [new() { Source = @"Z:\not-probed", Target = "/data", ReadOnly = true }],
            Networks = networks, Entrypoint = entrypoint, WorkingDirectory = "/work dir;$(no)",
            User = "1000:staff", Labels = labels, Cpus = 1.25m, MemoryBytes = 536870912,
            Gpus = "all", HealthCheck = new()
            {
                IntervalNanoseconds = 30_000_000_000, TimeoutNanoseconds = 1_000_000_000,
                StartPeriodNanoseconds = 5_000_000_000, Retries = 3
            }
        };
        var json = JsonSerializer.Serialize(configuration);
        var roundTrip = JsonSerializer.Deserialize<ContainerRunConfiguration>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(roundTrip));
        var preview = ContainerRunCommandBuilder.BuildPreview(roundTrip, new(7, "Dev & Test"),
            Known with { ClientVersion = version }, mode);
        List<string> expected = ["--session", "Dev & Test", "container",
            mode == ContainerCreationMode.Create ? "create" : "run", "--name", "test", "--rm"];
        if (mode == ContainerCreationMode.Run) expected.Add("--detach");
        expected.AddRange(["--publish", "127.0.0.1:8080:80/tcp", "--env-file", @"Z:\not-read.env",
            "--env", "TOKEN=" + literal, "--mount", @"type=bind,source=Z:\not-probed,target=/data,readonly=true",
            "--network", "name=front,alias=web,alias=web-2", "--network", "name=back,alias=database",
            "--entrypoint", entrypoint[0], "--workdir", "/work dir;$(no)", "--user", "1000:staff",
            "--label", "example.test/key=" + literal, "--label", "example.test/key=",
            "--cpus", "1.25", "--memory", "536870912", "--gpus", "all",
            "--health-interval", "30000000000ns", "--health-timeout", "1000000000ns",
            "--health-start-period", "5000000000ns", "--health-retries", "3",
            "alpine", "--literal", "", literal]);
        Assert.Empty(preview.Errors);
        Assert.Equal(expected, preview.CliArguments);
        Assert.Equal(RuntimeRoute.SdkOwner, preview.RequiredMutationRoute);
        var originalPreview = Build(configuration, mode);
        aliases[0] = "changed";
        entrypoint[0] = "changed";
        labels[0] = new();
        networks[0] = new();
        Assert.Equal(expected.Skip(4), originalPreview.CliArguments!.Skip(4));
        Assert.DoesNotContain(literal, configuration.ToString());
        Assert.DoesNotContain(literal, preview.ToString());
        Assert.DoesNotContain(literal, new ContainerLabel { Value = literal }.ToString());
        Assert.DoesNotContain(literal, new ContainerNetworkAttachment { Name = literal }.ToString());
        Assert.DoesNotContain(literal, new ContainerHealthCheck { Command = [literal] }.ToString());
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create)]
    [InlineData(ContainerCreationMode.Run)]
    public void NullsEmptyListsAndExplicitClearsHaveDistinctSemantics(ContainerCreationMode mode)
    {
        var defaults = JsonSerializer.Deserialize<ContainerRunConfiguration>("""{"Image":"alpine"}""")!;
        Assert.Equal(["--session", "owned", "container",
            mode == ContainerCreationMode.Create ? "create" : "run", "alpine"], Build(defaults, mode).CliArguments);
        var overrides = new ContainerRunConfiguration
        {
            Image = "alpine", Entrypoint = [], MemoryBytes = 0, WorkingDirectory = "/", User = "root",
            HealthCheck = new()
            {
                IntervalNanoseconds = 0, TimeoutNanoseconds = 0, StartPeriodNanoseconds = 0, Retries = 0
            }
        };
        var preview = Build(JsonSerializer.Deserialize<ContainerRunConfiguration>(JsonSerializer.Serialize(overrides))!, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", mode == ContainerCreationMode.Create ? "create" : "run",
            "--entrypoint", "", "--workdir", "/", "--user", "root", "--memory", "0",
            "--health-interval", "0ns", "--health-timeout", "0ns", "--health-start-period", "0ns",
            "--health-retries", "0", "alpine"], preview.CliArguments);
        Assert.Equal(Build(defaults, mode).CliArguments,
            Build(new() { Image = "alpine", HealthCheck = new() }, mode).CliArguments);
        var disabled = new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { Disable = true } };
        Assert.Equal(["--session", "owned", "container", mode == ContainerCreationMode.Create ? "create" : "run",
            "--no-healthcheck", "alpine"], Build(JsonSerializer.Deserialize<ContainerRunConfiguration>(
                JsonSerializer.Serialize(disabled))!, mode).CliArguments);
    }

    [Theory]
    [InlineData("bridge")]
    [InlineData("none")]
    [InlineData("custom_1.test-net")]
    public void PlainNetworkNamesAreNotShellOrInlineOptions(string name)
    {
        var preview = Build(new() { Image = "alpine", Networks = [new() { Name = name }] });
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--network", "name=" + name, "alpine"],
            preview.CliArguments);
    }

    public static IEnumerable<object[]> InvalidNewOptions()
    {
        yield return [new ContainerRunConfiguration { Image = "alpine", Networks = null! }, "Networks"];
        yield return [new ContainerRunConfiguration { Image = "alpine", Networks = [null!] }, "Networks[0]"];
        foreach (var name in new[] { null, "", " ", "--help", "host", "HOST", "container:other", "front,alias=oops", "name=front", "bad\0net" })
            yield return [new ContainerRunConfiguration { Image = "alpine", Networks = [new() { Name = name! }] }, "Networks[0].Name"];
        yield return [new ContainerRunConfiguration { Image = "alpine",
            Networks = [new() { Name = "front" }, new() { Name = "front" }] }, "Networks[1].Name"];
        foreach (var builtIn in new[] { "bridge", "none" })
        {
            yield return [new ContainerRunConfiguration { Image = "alpine",
                Networks = [new() { Name = builtIn }, new() { Name = "front" }] }, "Networks[0].Name"];
            yield return [new ContainerRunConfiguration { Image = "alpine",
                Networks = [new() { Name = builtIn, Aliases = ["web"] }] }, "Networks[0].Aliases[0]"];
        }
        yield return [new ContainerRunConfiguration { Image = "alpine", Networks = [new() { Name = "none" }],
            Ports = [new() { HostAddress = "127.0.0.1", ContainerPort = 80 }] }, "Ports"];
        yield return [new ContainerRunConfiguration { Image = "alpine",
            Networks = [new() { Name = "front", Aliases = null! }] }, "Networks[0].Aliases"];
        foreach (var alias in new[] { null, "", " ", "--help", "a,b", "a=b", "bad\0alias" })
            yield return [new ContainerRunConfiguration { Image = "alpine",
                Networks = [new() { Name = "front", Aliases = [alias!] }] }, "Networks[0].Aliases[0]"];
        yield return [new ContainerRunConfiguration { Image = "alpine",
            Networks = [new() { Name = "front", Aliases = ["web", "web"] }] }, "Networks[0].Aliases[1]"];
        foreach (var executable in new[] { null, "", " ", "bad\0entry", "\ud800" })
            yield return [new ContainerRunConfiguration { Image = "alpine", Entrypoint = [executable!] }, "Entrypoint[0]"];
        yield return [new ContainerRunConfiguration { Image = "alpine", Entrypoint = ["exec", "argument"] }, "Entrypoint"];
        foreach (var directory in new[] { "", " ", "relative", @"C:\work", "/bad\0path", "/bad\npath", "/bad\ud800" })
            yield return [new ContainerRunConfiguration { Image = "alpine", WorkingDirectory = directory }, "WorkingDirectory"];
        foreach (var user in new[] { "", " ", "--help", ":group", "user:", "a:b:c", "bad\nuser", "bad\0user" })
            yield return [new ContainerRunConfiguration { Image = "alpine", User = user }, "User"];
        yield return [new ContainerRunConfiguration { Image = "alpine", Labels = null! }, "Labels"];
        yield return [new ContainerRunConfiguration { Image = "alpine", Labels = [null!] }, "Labels[0].Key"];
        foreach (var key in new[] { null, "", " ", "a=b", "bad\0key", "\ud800" })
            yield return [new ContainerRunConfiguration { Image = "alpine", Labels = [new() { Key = key! }] }, "Labels[0].Key"];
        foreach (var value in new[] { null, "bad\0value", "\ud800" })
            yield return [new ContainerRunConfiguration { Image = "alpine", Labels = [new() { Key = "key", Value = value! }] }, "Labels[0].Value"];
        foreach (var cpus in new[] { 0m, -1m, 0.0000000001m, 1.0000000001m, 1.001m, 9_223_372_036.1m, decimal.MaxValue })
            yield return [new ContainerRunConfiguration { Image = "alpine", Cpus = cpus }, "Cpus"];
        yield return [new ContainerRunConfiguration { Image = "alpine", MemoryBytes = -1 }, "MemoryBytes"];
        foreach (var gpus in new[] { "", " ", "ALL", "0", "device=0", "all\0", "all,capabilities=compute" })
            yield return [new ContainerRunConfiguration { Image = "alpine", Gpus = gpus }, "Gpus"];
        yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { IntervalNanoseconds = -1 } }, "HealthCheck.IntervalNanoseconds"];
        yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { TimeoutNanoseconds = -1 } }, "HealthCheck.TimeoutNanoseconds"];
        yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { StartPeriodNanoseconds = -1 } }, "HealthCheck.StartPeriodNanoseconds"];
        yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { Retries = -1 } }, "HealthCheck.Retries"];
        foreach (var duration in new[] { 9_007_199_254_740_993L, long.MaxValue })
        {
            yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { IntervalNanoseconds = duration } }, "HealthCheck.IntervalNanoseconds"];
            yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { TimeoutNanoseconds = duration } }, "HealthCheck.TimeoutNanoseconds"];
            yield return [new ContainerRunConfiguration { Image = "alpine", HealthCheck = new() { StartPeriodNanoseconds = duration } }, "HealthCheck.StartPeriodNanoseconds"];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidNewOptions))]
    public void NewOptionValidationHasFieldErrorsAndNoPartialArguments(ContainerRunConfiguration configuration, string field)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
            AssertInvalid(Build(configuration, mode), field);
    }

    [Fact]
    public void UnsupportedVectorsRoundTripWithoutInventingFlagsOrDisclosingValues()
    {
        const string secret = "synthetic-private-value";
        var configuration = new ContainerRunConfiguration
        {
            Image = "alpine", Entrypoint = [secret, "--arg"],
            Gpus = "device=" + secret, Networks = [new() { Name = "container:" + secret }],
            HealthCheck = new() { Command = ["probe", secret], Disable = true }
        };
        var json = JsonSerializer.Serialize(configuration);
        var roundTrip = JsonSerializer.Deserialize<ContainerRunConfiguration>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(roundTrip));
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
        {
            var preview = Build(roundTrip, mode);
            foreach (var field in new[] { "Entrypoint", "Gpus", "Networks[0].Name", "HealthCheck.Command" })
                Assert.Contains(preview.Errors, error => error.Field == field &&
                    error.Message.Contains("unsupported", StringComparison.OrdinalIgnoreCase));
            AssertInvalid(preview, "HealthCheck.Disable");
            Assert.DoesNotContain(secret, string.Join(" ", preview.Errors));
            Assert.DoesNotContain(secret, roundTrip.ToString());
        }
        AssertInvalid(Build(new() { Image = "alpine", HealthCheck = new() { Command = [] } }), "HealthCheck.Command");
    }

    [Fact]
    public void DisablingHealthRejectsEveryExplicitOverrideIncludingZero()
    {
        var preview = Build(new()
        {
            Image = "alpine", HealthCheck = new()
            {
                Disable = true, IntervalNanoseconds = 0, TimeoutNanoseconds = 0,
                StartPeriodNanoseconds = 0, Retries = 0
            }
        });
        foreach (var field in new[] { "IntervalNanoseconds", "TimeoutNanoseconds", "StartPeriodNanoseconds", "Retries" })
            AssertInvalid(preview, "HealthCheck." + field);
    }

    [Fact]
    public void InvalidProcessNetworkAndLabelDiagnosticsNeverEchoValues()
    {
        const string secret = "synthetic-private-value";
        var preview = Build(new()
        {
            Image = "alpine", Networks = [new() { Name = secret + ",", Aliases = [secret + "="] }],
            Entrypoint = [secret + "\0"], WorkingDirectory = secret, User = secret + "\n",
            Labels = [new() { Key = secret + "=", Value = secret + "\0" }],
            Gpus = secret, HealthCheck = new() { Command = [secret] }
        });
        foreach (var field in new[] { "Networks[0].Name", "Networks[0].Aliases[0]", "Entrypoint[0]",
            "WorkingDirectory", "User", "Labels[0].Key", "Labels[0].Value", "Gpus", "HealthCheck.Command" })
            AssertInvalid(preview, field);
        Assert.DoesNotContain(secret, string.Join(" ", preview.Errors));
        Assert.DoesNotContain(secret, preview.ToString());
    }

    [Theory]
    [InlineData("0.000000001")]
    [InlineData("0.5")]
    [InlineData("9223372036")]
    public void ResourceFormattingIsInvariantAndBounded(string cpuText)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var preview = Build(new()
            {
                Image = "alpine", Cpus = decimal.Parse(cpuText, CultureInfo.InvariantCulture), MemoryBytes = long.MaxValue,
                HealthCheck = new()
                {
                    IntervalNanoseconds = 9_007_199_254_740_992, TimeoutNanoseconds = 1,
                    StartPeriodNanoseconds = 1_000_000, Retries = int.MaxValue
                }
            });
            Assert.Empty(preview.Errors);
            Assert.Equal(["--session", "owned", "container", "run", "--cpus", cpuText,
                "--memory", "9223372036854775807", "--health-interval", "9007199254740992ns",
                "--health-timeout", "1ns", "--health-start-period", "1000000ns", "--health-retries", "2147483647",
                "alpine"], preview.CliArguments);
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.3")]
    [InlineData(ContainerCreationMode.Create, "3.0.4")]
    [InlineData(ContainerCreationMode.Run, "3.0.4.0")]
    public void PortsAndEnvironmentRoundTripWithoutShellOrFileAccess(ContainerCreationMode mode, string clientVersion)
    {
        ContainerPortMapping[] ports =
        [
            new() { HostAddress = "127.0.0.1", HostPort = 1, ContainerPort = 80 },
            new() { HostAddress = "0.0.0.0", HostPort = 65535, ContainerPort = 1, Protocol = ContainerPortProtocol.Udp },
            new() { HostAddress = "192.168.1.2", ContainerPort = 65535 }
        ];
        const string secret = "--help =two words; $(no) \"quoted\" end\\ héllo世界\nline";
        ContainerEnvironmentVariable[] environment =
        [
            new() { Name = "TOKEN", Value = secret },
            new() { Name = "_EMPTY_1", Value = "" },
            new() { Name = "TOKEN", Value = "last=value" }
        ];
        string[] files = [@"Z:\not-read\missing env;$(no).env", @"C:\config\héllo世界.env"];
        var configuration = new ContainerRunConfiguration
        {
            Image = "alpine", Ports = ports, Environment = environment, EnvironmentFiles = files,
            Command = ["echo", "--env", "not-an-option"]
        };
        var preview = ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"),
            Known with { ClientVersion = clientVersion }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container",
            mode == ContainerCreationMode.Create ? "create" : "run",
            "--publish", "127.0.0.1:1:80/tcp", "--publish", "0.0.0.0:65535:1/udp",
            "--publish", "192.168.1.2::65535/tcp",
            "--env-file", files[0], "--env-file", files[1],
            "--env", "TOKEN=" + secret, "--env", "_EMPTY_1=", "--env", "TOKEN=last=value",
            "alpine", "echo", "--env", "not-an-option"], preview.CliArguments);
        var arguments = Assert.IsAssignableFrom<IList<string>>(preview.CliArguments);
        ports[0] = new();
        environment[0] = new();
        files[0] = "changed";
        Assert.Equal("127.0.0.1:1:80/tcp", arguments[5]);
        Assert.Equal(@"Z:\not-read\missing env;$(no).env", arguments[11]);
        Assert.Equal("TOKEN=" + secret, arguments[15]);
        Assert.DoesNotContain(secret, configuration.ToString());
        Assert.DoesNotContain(secret, new ContainerEnvironmentVariable { Value = secret }.ToString());
        Assert.DoesNotContain(secret, preview.ToString());
        Assert.Throws<NotSupportedException>(() => arguments.Add("changed"));
        Assert.Equal(RuntimeRoute.SdkOwner, preview.RequiredMutationRoute);
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.4")]
    public void MountsRoundTripAsSingleValuesWithImmutableSnapshots(ContainerCreationMode mode, string clientVersion)
    {
        ContainerMount[] mounts =
        [
            new() { Source = @"Z:\not-probed\héllo 世界;$(no)", Target = "/data/héllo 世界;$(no)", ReadOnly = true },
            new() { Kind = ContainerMountKind.NamedVolume, Source = "Data_1.test-vol", Target = "/data/volume" },
            new() { Source = @"C:\not-probed\writable", Target = "/data/writable" },
            new() { Kind = ContainerMountKind.NamedVolume, Source = "Data_1.test-vol", Target = "/data/read-only", ReadOnly = true }
        ];
        var configuration = new ContainerRunConfiguration
        {
            Image = "alpine", Mounts = mounts, Command = ["echo", "--mount", "literal"]
        };
        var preview = ContainerRunCommandBuilder.BuildPreview(configuration, new(7, "Dev & Test"),
            Known with { ClientVersion = clientVersion }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "Dev & Test", "container",
            mode == ContainerCreationMode.Create ? "create" : "run",
            "--mount", @"type=bind,source=Z:\not-probed\héllo 世界;$(no),target=/data/héllo 世界;$(no),readonly=true",
            "--mount", "type=volume,source=Data_1.test-vol,target=/data/volume,readonly=false",
            "--mount", @"type=bind,source=C:\not-probed\writable,target=/data/writable,readonly=false",
            "--mount", "type=volume,source=Data_1.test-vol,target=/data/read-only,readonly=true",
            "alpine", "echo", "--mount", "literal"], preview.CliArguments);
        mounts[0] = new();
        Assert.Contains(@"type=bind,source=Z:\not-probed\héllo 世界;$(no),target=/data/héllo 世界;$(no),readonly=true",
            preview.CliArguments!);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)preview.CliArguments!)[5] = "changed");
        Assert.DoesNotContain("not-probed", configuration.ToString());
        Assert.DoesNotContain("not-probed", preview.ToString());
        Assert.DoesNotContain("sensitive", new ContainerMount { Source = "sensitive" }.ToString());
        Assert.Equal(RuntimeRoute.SdkOwner, preview.RequiredMutationRoute);
    }

    [Theory]
    [InlineData(ContainerMountKind.Bind, null)]
    [InlineData(ContainerMountKind.Bind, "")]
    [InlineData(ContainerMountKind.Bind, "--help")]
    [InlineData(ContainerMountKind.Bind, @"C:relative")]
    [InlineData(ContainerMountKind.Bind, @"relative\path")]
    [InlineData(ContainerMountKind.Bind, @"/mnt/c/path")]
    [InlineData(ContainerMountKind.Bind, @"\\?\C:\path")]
    [InlineData(ContainerMountKind.Bind, @"C:\path\")]
    [InlineData(ContainerMountKind.Bind, @"C:\path\\child")]
    [InlineData(ContainerMountKind.Bind, @"C:\path\..\child")]
    [InlineData(ContainerMountKind.Bind, @"C:\path\.\child")]
    [InlineData(ContainerMountKind.Bind, @"C:\path.")]
    [InlineData(ContainerMountKind.Bind, @"C:\path ")]
    [InlineData(ContainerMountKind.Bind, @"C:\ path")]
    [InlineData(ContainerMountKind.Bind, @"C:\NUL.txt")]
    [InlineData(ContainerMountKind.Bind, @"C:\NUL .txt")]
    [InlineData(ContainerMountKind.Bind, @"C:\CONOUT$")]
    [InlineData(ContainerMountKind.Bind, @"C:\COM1\child")]
    [InlineData(ContainerMountKind.Bind, @"C:\file:stream")]
    [InlineData(ContainerMountKind.Bind, @"C:\wild*")]
    [InlineData(ContainerMountKind.Bind, "C:\\\"quoted\"")]
    [InlineData(ContainerMountKind.Bind, "C:\\bad\0path")]
    [InlineData(ContainerMountKind.Bind, "C:\\bad\npath")]
    [InlineData(ContainerMountKind.NamedVolume, null)]
    [InlineData(ContainerMountKind.NamedVolume, "")]
    [InlineData(ContainerMountKind.NamedVolume, "a")]
    [InlineData(ContainerMountKind.NamedVolume, "--help")]
    [InlineData(ContainerMountKind.NamedVolume, "two words")]
    [InlineData(ContainerMountKind.NamedVolume, "héllo")]
    [InlineData(ContainerMountKind.NamedVolume, @"C:\path")]
    [InlineData(ContainerMountKind.NamedVolume, "volume,readonly=false")]
    [InlineData(ContainerMountKind.NamedVolume, "volume=other")]
    [InlineData(ContainerMountKind.NamedVolume, "volume\n")]
    public void InvalidMountSourcesFailClosedWithoutDisclosure(ContainerMountKind kind, string? source)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
        {
            var preview = Build(new()
            {
                Image = "alpine",
                Mounts = [new() { Source = @"C:\valid", Target = "/valid" },
                    new() { Kind = kind, Source = source!, Target = "/other" }]
            }, mode);
            AssertInvalid(preview, "Mounts[1].Source");
            if (source is { Length: > 1 })
                Assert.DoesNotContain(source, string.Join(" ", preview.Errors), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("--help")]
    [InlineData("relative")]
    [InlineData("//data")]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("/data//")]
    [InlineData("/data///")]
    [InlineData("/data/./child")]
    [InlineData("/data/../child")]
    [InlineData("/data//child")]
    [InlineData("/ data")]
    [InlineData("/data ")]
    [InlineData("/data\0")]
    [InlineData("/data\n")]
    public void InvalidMountTargetsFailClosed(string? target)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
            foreach (var kind in new[] { ContainerMountKind.Bind, ContainerMountKind.NamedVolume })
                AssertInvalid(Build(new()
                {
                    Image = "alpine", Mounts = [new()
                    {
                        Kind = kind, Source = kind == ContainerMountKind.Bind ? @"C:\valid" : "valid",
                        Target = target!
                    }]
                }, mode), "Mounts[0].Target");
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create)]
    [InlineData(ContainerCreationMode.Run)]
    public void ATrailingMountSlashIsRemovedFromArgumentsAndDuplicates(ContainerCreationMode mode)
    {
        foreach (var kind in new[] { ContainerMountKind.Bind, ContainerMountKind.NamedVolume })
        {
            var source = kind == ContainerMountKind.Bind ? @"C:\valid" : "valid";
            var preview = Build(new()
            {
                Image = "alpine",
                Mounts = [new() { Kind = kind, Source = source, Target = "/usr/local/apache2/htdocs/" }]
            }, mode);

            Assert.Empty(preview.Errors);
            Assert.Equal(
                $"type={(kind == ContainerMountKind.Bind ? "bind" : "volume")},source={source},target=/usr/local/apache2/htdocs,readonly=false",
                preview.CliArguments![5]);
            foreach (var targets in new[] { ("/data", "/data/"), ("/data/", "/data"), ("/data/", "/data/") })
                AssertInvalid(Build(new()
                {
                    Image = "alpine",
                    Mounts = [new() { Kind = kind, Source = source, Target = targets.Item1 },
                        new() { Kind = kind, Source = source, Target = targets.Item2 }]
                }, mode), "Mounts[1].Target");
        }
        var volume = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Source = @"C:\valid", Target = "/data/", CreateSourceIfMissing = true }]
        }, mode);
        Assert.Empty(volume.Errors);
        Assert.Equal(@"C:\valid:/data:rw", volume.CliArguments![5]);
        var tmpfs = Build(new()
        {
            Image = "alpine",
            Mounts = [new() { Kind = ContainerMountKind.Tmpfs, Target = "/data/", TmpfsOptions = ["ro"] }]
        }, mode);
        Assert.Empty(tmpfs.Errors);
        Assert.Equal("/data:ro", tmpfs.CliArguments![5]);
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create)]
    [InlineData(ContainerCreationMode.Run)]
    public void MissingMountsInvalidKindAndDuplicateDestinationsFailClosed(ContainerCreationMode mode)
    {
        AssertInvalid(Build(new() { Image = "alpine", Mounts = null! }, mode), "Mounts");
        AssertInvalid(Build(new() { Image = "alpine", Mounts = [null!] }, mode), "Mounts[0]");
        AssertInvalid(Build(new()
        {
            Image = "alpine", Mounts = [new() { Kind = (ContainerMountKind)99, Source = "valid", Target = "/data" }]
        }, mode), "Mounts[0].Kind");
        AssertInvalid(Build(new()
        {
            Image = "alpine", Mounts = [new() { Source = @"C:\valid", Target = "/data" },
                new() { Kind = ContainerMountKind.NamedVolume, Source = "valid", Target = "/data" }]
        }, mode), "Mounts[1].Target");
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create)]
    [InlineData(ContainerCreationMode.Run)]
    public void MountPathsRejectMalformedUtf16WithoutChangingValidUnicode(ContainerCreationMode mode)
    {
        foreach (var invalid in new[] { "\ud800", "\udc00", "\ud800x" })
        {
            AssertInvalid(Build(new()
            {
                Image = "alpine", Mounts = [new() { Source = @"C:\data" + invalid, Target = "/data" }]
            }, mode), "Mounts[0].Source");
            AssertInvalid(Build(new()
            {
                Image = "alpine", Mounts = [new() { Source = @"C:\data", Target = "/data" + invalid }]
            }, mode), "Mounts[0].Target");
        }
        var preview = Build(new()
        {
            Image = "alpine", Mounts = [new() { Source = @"C:\data🐧", Target = "/data🐧" }]
        }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(@"type=bind,source=C:\data🐧,target=/data🐧,readonly=false", preview.CliArguments![5]);
    }

    [Theory]
    [InlineData("", 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData(null, 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData("--help", 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.1", 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.000.0.1", 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1:9000", 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1\n", 8080, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", 0, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", -1, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", 65536, 80, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", 8080, 0, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", 8080, -1, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", 8080, 65536, ContainerPortProtocol.Tcp)]
    [InlineData("127.0.0.1", 8080, 80, (ContainerPortProtocol)99)]
    public void InvalidPortComponentsFailClosed(string? address, int host, int container, ContainerPortProtocol protocol)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
            AssertInvalid(Build(new()
            {
                Image = "alpine",
                Ports = [new() { HostAddress = address!, HostPort = host, ContainerPort = container, Protocol = protocol }]
            }, mode), "Ports[0]");
    }

    [Theory]
    [InlineData(null, "value")]
    [InlineData("", "value")]
    [InlineData("1NAME", "value")]
    [InlineData("BAD NAME", "value")]
    [InlineData("NAME=OTHER", "value")]
    [InlineData("--help", "value")]
    [InlineData("NAME\n", "value")]
    [InlineData("NAME", null)]
    [InlineData("NAME", "secret\0value")]
    public void InvalidEnvironmentHasIndexedErrorsWithoutValueDisclosure(string? name, string? value)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
        {
            var preview = Build(new()
            {
                Image = "alpine", Environment = [new() { Name = name!, Value = value! }]
            }, mode);
            AssertInvalid(preview, "Environment[0]");
            Assert.DoesNotContain("secret", string.Join(" ", preview.Errors));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("--help")]
    [InlineData(@"relative.env")]
    [InlineData(@"C:relative.env")]
    [InlineData(@"C:\config\")]
    [InlineData(@"C:\config\file.env:stream")]
    [InlineData(@"C:\config\*.env")]
    [InlineData("C:\\config\\bad\0.env")]
    [InlineData("C:\\config\\bad\n.env")]
    [InlineData("C:\\config\\\"bad\".env")]
    public void InvalidEnvironmentFilePathsFailClosed(string? path)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
            AssertInvalid(Build(new() { Image = "alpine", EnvironmentFiles = [path!] }, mode), "EnvironmentFiles[0]");
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create)]
    [InlineData(ContainerCreationMode.Run)]
    public void MissingOptionListsAndNullElementsFailClosed(ContainerCreationMode mode)
    {
        AssertInvalid(Build(new() { Image = "alpine", Ports = null! }, mode), "Ports");
        AssertInvalid(Build(new() { Image = "alpine", Ports = [null!] }, mode), "Ports[0]");
        AssertInvalid(Build(new() { Image = "alpine", Environment = null! }, mode), "Environment");
        AssertInvalid(Build(new() { Image = "alpine", Environment = [null!] }, mode), "Environment[0]");
        AssertInvalid(Build(new() { Image = "alpine", EnvironmentFiles = null! }, mode), "EnvironmentFiles");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("--help")]
    [InlineData("image tag")]
    [InlineData("image\0tag")]
    [InlineData("image\n")]
    [InlineData("image;echo")]
    [InlineData("image\"tag")]
    [InlineData("image\\tag")]
    [InlineData("Uppercase")]
    [InlineData("image:")]
    [InlineData("image@sha256:abc")]
    [InlineData("team/a..b")]
    [InlineData("team/a___b")]
    [InlineData("team/a.-b")]
    [InlineData("a..b/image")]
    [InlineData("a___b/image")]
    [InlineData("a.-b/image")]
    [InlineData("registry.example/team/a..b/image")]
    [InlineData("registry.example/team/a___b/image")]
    [InlineData("registry.example/team/a.-b/image")]
    [InlineData("team/a._b")]
    [InlineData("team/a_-b")]
    [InlineData("team/a-.b")]
    public void InvalidImagesHaveFieldErrorsAndNoPartialArguments(string? image)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
            AssertInvalid(Build(new() { Image = image! }, mode), "Image");
    }

    [Theory]
    [InlineData("alpine")]
    [InlineData("library/alpine:Tag_1")]
    [InlineData("localhost:5000/team/image")]
    [InlineData("registry.example/team/image:latest")]
    [InlineData("team/a.b")]
    [InlineData("team/a_b")]
    [InlineData("team/a__b")]
    [InlineData("team/a---b")]
    [InlineData("a__b/a---b/a.b_c")]
    [InlineData("registry.example/team/a.b_c__d---e:Tag_1")]
    public void SupportedImageReferencesArePreserved(string image)
    {
        foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
        {
            var preview = Build(new() { Image = image }, mode);
            Assert.Empty(preview.Errors);
            Assert.Equal(image, preview.CliArguments![^1]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("-option")]
    [InlineData("a b")]
    [InlineData("a/b")]
    [InlineData("a\0b")]
    [InlineData("é")]
    public void InvalidNamesHaveFieldErrorsAndNoPartialArguments(string name) =>
        AssertInvalid(Build(new() { Image = "alpine", Name = name }), "Name");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("bad\0command")]
    public void InvalidExecutableHasIndexedError(string? executable) =>
        AssertInvalid(Build(new() { Image = "alpine", Command = [executable!] }), "Command[0]");

    [Fact]
    public void InvalidArgumentAndMissingCommandListAreRejected()
    {
        AssertInvalid(Build(new() { Image = "alpine", Command = ["echo", null!] }), "Command[1]");
        AssertInvalid(Build(new() { Image = "alpine", Command = ["echo", "bad\0argument"] }), "Command[1]");
        AssertInvalid(Build(new() { Image = "alpine", Command = null! }), "Command");
        AssertInvalid(Build(new() { Image = "alpine", Detach = true }, ContainerCreationMode.Create), "Detach");
        AssertInvalid(Build(new() { Image = "alpine" }, (ContainerCreationMode)99), "mode");
    }

    [Theory]
    [InlineData(-1, "owned")]
    [InlineData(0, null)]
    [InlineData(0, "")]
    [InlineData(0, " ")]
    [InlineData(0, "--default")]
    [InlineData(0, "bad\0session")]
    public void InvalidSessionNeverFallsBack(long id, string? name) =>
        AssertInvalid(ContainerRunCommandBuilder.BuildPreview(new() { Image = "alpine" },
            new(id, name!), Known, ContainerCreationMode.Run), "session");

    [Fact]
    public void EveryCapabilityAxisFailsClosedWithoutCliFallback()
    {
        RuntimeCapabilityContext[] unavailable =
        [
            Known with { ClientVersion = "3.0.2" }, Known with { SdkPackageVersion = "3.0.4" },
            Known with { InstalledRuntimeVersion = null }, Known with { WindowsBuild = 22621 },
            Known with { Architecture = RuntimeArchitecture.Unknown },
            new(null, null, null, null, RuntimeArchitecture.Unknown, RuntimeChannel.Unknown)
        ];
        foreach (var context in unavailable)
        {
            foreach (var mode in new[] { ContainerCreationMode.Create, ContainerCreationMode.Run })
            {
                var preview = ContainerRunCommandBuilder.BuildPreview(new()
                {
                    Image = "alpine", Ports = [new() { HostAddress = "127.0.0.1", HostPort = 8080, ContainerPort = 80 }],
                    Environment = [new() { Name = "TOKEN", Value = "secret" }], EnvironmentFiles = [@"C:\not-read.env"],
                    Mounts = [new() { Source = @"C:\not-probed", Target = "/bind" },
                        new() { Kind = ContainerMountKind.NamedVolume, Source = "valid", Target = "/volume" }],
                    Networks = [new() { Name = "front", Aliases = ["web"] }], Entrypoint = [],
                    WorkingDirectory = "/", User = "root", Labels = [new() { Key = "key", Value = "secret" }],
                    Cpus = 1, MemoryBytes = 0, Gpus = "all", HealthCheck = new() { Disable = true }
                }, new(1, "owned"), context, mode);
                AssertInvalid(preview, "Ports");
                AssertInvalid(preview, "Environment");
                AssertInvalid(preview, "EnvironmentFiles");
                AssertInvalid(preview, "Mounts");
                foreach (var field in new[] { "Networks", "Entrypoint", "WorkingDirectory", "User",
                    "Labels", "Cpus", "MemoryBytes", "Gpus", "HealthCheck" })
                    AssertInvalid(preview, field);
                Assert.DoesNotContain("secret", string.Join(" ", preview.Errors));
                Assert.Equal(RuntimeRoute.SdkOwner, preview.RequiredMutationRoute);
            }
        }
    }

    private static ContainerRunPreview Build(ContainerRunConfiguration configuration,
        ContainerCreationMode mode = ContainerCreationMode.Run) =>
        ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"), Known, mode);

    private static void AssertInvalid(ContainerRunPreview preview, string field)
    {
        Assert.Contains(preview.Errors, error => error.Field == field);
        Assert.Null(preview.CliArguments);
    }
}
