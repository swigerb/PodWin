using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerRunOptionTests
{
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static ContainerRunConfiguration FullOptions() => new()
    {
        Image = "alpine", Hostname = "web-1", Domainname = "example.test",
        DnsServers = ["127.0.0.1", "::1"], DnsSearchDomains = ["example.test", "."],
        DnsOptions = ["ndots:2", "use-vc"], PrimaryIpAddress = "172.20.0.2",
        Networks = [new() { Name = "custom" }], Interactive = true, Tty = true, PublishAll = true,
        PullPolicy = ContainerPullPolicy.Never, ContainerIdFile = @"Z:\not-written.cid",
        SharedMemoryBytes = 67108864, StopSignal = 15, StopTimeoutSeconds = -1,
        Ulimits = [new() { Name = "nofile", Soft = 1024, Hard = 2048 }, new() { Name = "core", Soft = -1 }],
        HealthCheck = new() { ShellCommand = "test \"$TOKEN\" = ';$(literal)'", Retries = 2 }
    };

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.4")]
    public void RemainingOptionsRoundTripAsExactLiteralArguments(ContainerCreationMode mode, string version)
    {
        var c = FullOptions();
        var json = JsonSerializer.Serialize(c);
        var roundTrip = JsonSerializer.Deserialize<ContainerRunConfiguration>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(roundTrip));
        var preview = ContainerRunCommandBuilder.BuildPreview(roundTrip, new(1, "owned"),
            Known with { ClientVersion = version }, mode);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", mode == ContainerCreationMode.Run ? "run" : "create",
            "--network", "name=custom", "--hostname", "web-1", "--domainname", "example.test",
            "--dns", "127.0.0.1", "--dns", "::1", "--dns-search", "example.test", "--dns-search", ".",
            "--dns-option", "ndots:2", "--dns-option", "use-vc", "--ip", "172.20.0.2",
            "--interactive", "--tty", "--publish-all", "--pull", "never", "--cidfile", @"Z:\not-written.cid",
            "--shm-size", "67108864", "--stop-signal", "15", "--stop-timeout", "-1",
            "--ulimit", "nofile=1024:2048", "--ulimit", "core=-1:-1",
            "--health-cmd", "test \"$TOKEN\" = ';$(literal)'", "--health-retries", "2", "alpine"], preview.CliArguments);
    }

    public static IEnumerable<object[]> InvalidOptions()
    {
        yield return [new ContainerRunConfiguration { Hostname = "bad name" }, "Hostname"];
        yield return [new ContainerRunConfiguration { Domainname = "-invalid" }, "Domainname"];
        yield return [new ContainerRunConfiguration { DnsServers = ["127.1"] }, "DnsServers[0]"];
        yield return [new ContainerRunConfiguration { DnsServers = ["fe80::1%12"] }, "DnsServers[0]"];
        yield return [new ContainerRunConfiguration { DnsServers = null! }, "DnsServers"];
        yield return [new ContainerRunConfiguration { DnsServers = [null!] }, "DnsServers[0]"];
        yield return [new ContainerRunConfiguration { DnsSearchDomains = ["bad\nname"] }, "DnsSearchDomains[0]"];
        yield return [new ContainerRunConfiguration { DnsSearchDomains = null! }, "DnsSearchDomains"];
        yield return [new ContainerRunConfiguration { DnsOptions = ["ndots:2,attempts:5"] }, "DnsOptions[0]"];
        yield return [new ContainerRunConfiguration { DnsOptions = null! }, "DnsOptions"];
        yield return [new ContainerRunConfiguration { PrimaryIpAddress = "::1",
            Networks = [new() { Name = "one" }] }, "PrimaryIpAddress"];
        yield return [new ContainerRunConfiguration { PrimaryIpAddress = "172.20.0.2" }, "PrimaryIpAddress"];
        yield return [new ContainerRunConfiguration { PrimaryIpAddress = "172.20.0.2",
            Networks = [new() { Name = "bridge" }] }, "PrimaryIpAddress"];
        yield return [new ContainerRunConfiguration { PrimaryIpAddress = "172.20.0.2",
            Networks = [new() { Name = "none" }] }, "PrimaryIpAddress"];
        yield return [new ContainerRunConfiguration { PrimaryIpAddress = "172.20.0.2",
            Networks = [new() { Name = "host" }] }, "PrimaryIpAddress"];
        yield return [new ContainerRunConfiguration { PrimaryIpAddress = "172.20.0.2",
            Networks = [new() { Name = "one" }, new() { Name = "two" }] }, "PrimaryIpAddress"];
        yield return [new ContainerRunConfiguration { PublishAll = true, Networks = [new() { Name = "none" }] }, "PublishAll"];
        yield return [new ContainerRunConfiguration { PullPolicy = (ContainerPullPolicy)99 }, "PullPolicy"];
        yield return [new ContainerRunConfiguration { ContainerIdFile = "relative.cid" }, "ContainerIdFile"];
        yield return [new ContainerRunConfiguration { SharedMemoryBytes = -1 }, "SharedMemoryBytes"];
        yield return [new ContainerRunConfiguration { StopSignal = 0 }, "StopSignal"];
        yield return [new ContainerRunConfiguration { StopSignal = 32 }, "StopSignal"];
        yield return [new ContainerRunConfiguration { StopTimeoutSeconds = -2 }, "StopTimeoutSeconds"];
        yield return [new ContainerRunConfiguration { Ulimits = null! }, "Ulimits"];
        yield return [new ContainerRunConfiguration { Ulimits = [null!] }, "Ulimits[0]"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = "bad=limit" }] }, "Ulimits[0].Name"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = null! }] }, "Ulimits[0].Name"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = "core", Soft = -2 }] }, "Ulimits[0].Soft"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = "core", Soft = -1, Hard = 1 }] }, "Ulimits[0].Hard"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = "core", Soft = 2, Hard = 1 }] }, "Ulimits[0].Hard"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = "core", Hard = -2 }] }, "Ulimits[0].Hard"];
        yield return [new ContainerRunConfiguration { Ulimits = [new() { Name = "core" }, new() { Name = "core" }] }, "Ulimits[1].Name"];
        yield return [new ContainerRunConfiguration { HealthCheck = new() { ShellCommand = "" } }, "HealthCheck.ShellCommand"];
        yield return [new ContainerRunConfiguration { HealthCheck = new() { ShellCommand = "bad\0command" } }, "HealthCheck.ShellCommand"];
        yield return [new ContainerRunConfiguration { HealthCheck = new() { Disable = true, ShellCommand = "test" } }, "HealthCheck.Disable"];
        yield return [new ContainerRunConfiguration { RestartPolicy = "always" }, "RestartPolicy"];
        yield return [new ContainerRunConfiguration { Privileged = false }, "Privileged"];
        yield return [new ContainerRunConfiguration { CapabilitiesToAdd = ["SYS_ADMIN"] }, "CapabilitiesToAdd"];
        yield return [new ContainerRunConfiguration { CapabilitiesToDrop = ["ALL"] }, "CapabilitiesToDrop"];
        yield return [new ContainerRunConfiguration { CapabilitiesToAdd = null! }, "CapabilitiesToAdd"];
    }

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public void EveryInvalidOptionHasFieldErrorsAfterRoundTrip(ContainerRunConfiguration input, string field)
    {
        var json = JsonSerializer.Serialize(input);
        var c = JsonSerializer.Deserialize<ContainerRunConfiguration>(json.Replace("\"Image\":\"\"", "\"Image\":\"alpine\"", StringComparison.Ordinal))!;
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"), Known, mode);
            Assert.Null(preview.CliArguments);
            Assert.Contains(preview.Errors, error => error.Field == field);
        }
    }

    [Theory]
    [InlineData(ContainerPullPolicy.Always, "always")]
    [InlineData(ContainerPullPolicy.Missing, "missing")]
    [InlineData(ContainerPullPolicy.Never, "never")]
    public void ExplicitDefaultsAndLimitsArePreserved(ContainerPullPolicy policy, string expected)
    {
        var c = new ContainerRunConfiguration
        {
            Image = "alpine", PullPolicy = policy, StopSignal = 31, StopTimeoutSeconds = 0,
            SharedMemoryBytes = 0, Ulimits = [new() { Name = "stack", Soft = long.MaxValue, Hard = -1 },
                new() { Name = "core" }, new() { Name = "nproc", Soft = 100 }]
        };
        var preview = ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"), Known, ContainerCreationMode.Run);
        Assert.Empty(preview.Errors);
        Assert.Equal(["--session", "owned", "container", "run", "--pull", expected,
            "--shm-size", "0", "--stop-signal", "31", "--stop-timeout", "0",
            "--ulimit", "stack=9223372036854775807:-1", "--ulimit", "core=0:0", "--ulimit", "nproc=100:100",
            "alpine"], preview.CliArguments);
        var gated = ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"),
            Known with { SdkPackageVersion = null }, ContainerCreationMode.Run);
        Assert.Null(gated.CliArguments);
        foreach (var field in new[] { "PullPolicy", "SharedMemoryBytes", "StopSignal", "StopTimeoutSeconds", "Ulimits" })
            Assert.Contains(gated.Errors, error => error.Field == field);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("--interactive")]
    [InlineData("--tty")]
    [InlineData("--publish-all")]
    public void BooleanOptionsEmitOnlyTheirOwnFlag(string? flag)
    {
        var c = new ContainerRunConfiguration
        {
            Image = "alpine", Interactive = flag == "--interactive", Tty = flag == "--tty", PublishAll = flag == "--publish-all"
        };
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"), Known, mode);
            Assert.Empty(preview.Errors);
            List<string> expected = ["--session", "owned", "container", mode == ContainerCreationMode.Run ? "run" : "create"];
            if (flag is not null) expected.Add(flag);
            expected.Add("alpine");
            Assert.Equal(expected, preview.CliArguments);
        }
    }

    [Theory]
    [InlineData(ContainerCreationMode.Create, "3.0.3")]
    [InlineData(ContainerCreationMode.Create, "3.0.4")]
    [InlineData(ContainerCreationMode.Run, "3.0.3")]
    [InlineData(ContainerCreationMode.Run, "3.0.4")]
    public void FieldsWithoutAReviewedCliFlagFailClosed(ContainerCreationMode mode, string version)
    {
        const string noFlag = "Unsupported by this runtime: no reviewed 3.0.3/3.0.4 CLI flag exists.";
        (string Field, string Message, ContainerRunConfiguration Configuration)[] unsupported =
        [
            ("Privileged", noFlag, new() { Image = "alpine", Privileged = true }),
            ("CapabilitiesToAdd", noFlag, new() { Image = "alpine", CapabilitiesToAdd = ["NET_ADMIN"] }),
            ("CapabilitiesToDrop", noFlag, new() { Image = "alpine", CapabilitiesToDrop = ["ALL"] })
        ];
        foreach (var (field, message, configuration) in unsupported)
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"),
                Known with { ClientVersion = version }, mode);
            Assert.Null(preview.CliArguments);
            Assert.Equal(new RunConfigurationError(field, message), Assert.Single(preview.Errors));
        }
    }

    private static RuntimeCapabilityContext Wslc310 => Known with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" };

    [Theory]
    [InlineData("no")]
    [InlineData("on-failure")]
    [InlineData("always")]
    [InlineData("unless-stopped")]
    public void ARestartPolicyIsSentWithItsOwnFlagFromWslc310(string name)
    {
        var c = new ContainerRunConfiguration { Image = "alpine", RestartPolicy = name };
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"), Wslc310, mode);

            Assert.Empty(preview.Errors);
            Assert.Equal(
                ["--session", "owned", "container", mode == ContainerCreationMode.Run ? "run" : "create", "--restart", name, "alpine"],
                preview.CliArguments);
        }
    }

    [Theory]
    [InlineData("3.0.4", "3.0.4", "The WSLc client must be version 3.1.0 or later.|The installed WSLc runtime must be version 3.1.0 or later.")]
    [InlineData("3.0.5", "3.1.0", "The WSLc client must be version 3.1.0 or later.")]
    [InlineData("3.1.0", "3.0.5", "The installed WSLc runtime must be version 3.1.0 or later.")]
    public void ARestartPolicyBeforeWslc310IsRefusedAndNamesTheAxisThatIsTooOld(string client, string runtime, string reasons)
    {
        var c = new ContainerRunConfiguration { Image = "alpine", RestartPolicy = "always" };
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(
                c, new(1, "owned"), Known with { ClientVersion = client, InstalledRuntimeVersion = runtime }, mode);

            Assert.Null(preview.CliArguments);
            Assert.Equal(
                reasons.Split('|').Select(reason => new RunConfigurationError("RestartPolicy", "Unsupported by this runtime: " + reason)),
                preview.Errors);
        }
    }

    [Theory]
    [InlineData("never")]
    [InlineData("No")]
    [InlineData("ALWAYS")]
    [InlineData("on-failure:3")]
    [InlineData("")]
    [InlineData("always --rm")]
    public void ARestartPolicyThatWslcDoesNotKnowIsRefusedAndNeverReachesTheCommandLine(string name)
    {
        var preview = ContainerRunCommandBuilder.BuildPreview(
            new() { Image = "alpine", RestartPolicy = name }, new(1, "owned"), Wslc310, ContainerCreationMode.Create);

        Assert.Null(preview.CliArguments);
        Assert.Equal(
            new RunConfigurationError("RestartPolicy", "Use no, on-failure, always or unless-stopped."),
            Assert.Single(preview.Errors));
    }

    [Fact]
    public void RejectedAndAcceptedValuesAreNeverEchoedByErrorsOrFormatting()
    {
        const string secret = "synthetic-private-value";
        var c = new ContainerRunConfiguration
        {
            Image = "alpine", Hostname = secret + " x", Domainname = "-" + secret, DnsServers = [secret],
            DnsSearchDomains = [secret + "\n"], DnsOptions = [secret + ",x", secret], PrimaryIpAddress = secret,
            ContainerIdFile = secret, Ulimits = [new() { Name = secret }], RestartPolicy = secret,
            HealthCheck = new() { ShellCommand = secret + "\0" }
        };
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(c, new(1, "owned"), Known, mode);
            Assert.Null(preview.CliArguments);
            foreach (var field in new[] { "Hostname", "Domainname", "DnsServers[0]", "DnsSearchDomains[0]",
                "DnsOptions[0]", "PrimaryIpAddress", "ContainerIdFile", "Ulimits[0].Name", "RestartPolicy",
                "HealthCheck.ShellCommand" })
                Assert.Contains(preview.Errors, error => error.Field == field);
            Assert.DoesNotContain(preview.Errors, error => error.Field == "DnsOptions[1]");
            Assert.DoesNotContain(secret, string.Join(" ", preview.Errors));
            Assert.DoesNotContain(secret, preview.ToString());
        }
        Assert.DoesNotContain(secret, c.ToString());
    }

    private static readonly string[] additionalFields =
    [
        "Hostname", "Domainname", "DnsServers", "DnsSearchDomains", "DnsOptions", "PrimaryIpAddress", "Interactive",
        "Tty", "PublishAll", "PullPolicy", "ContainerIdFile", "SharedMemoryBytes", "StopSignal", "StopTimeoutSeconds", "Ulimits"
    ];

    public static IEnumerable<object[]> UnreviewedContexts()
    {
        yield return [Known with { ClientVersion = "3.0.2" }];
        yield return [Known with { ClientVersion = null }];
        yield return [Known with { SdkPackageVersion = null }];
        yield return [Known with { Architecture = RuntimeArchitecture.Unknown }];
    }

    [Theory]
    [MemberData(nameof(UnreviewedContexts))]
    public void UnreviewedRuntimeContextsGateOnlyTheOptionsThatAreSet(RuntimeCapabilityContext context)
    {
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var full = ContainerRunCommandBuilder.BuildPreview(FullOptions(), new(1, "owned"), context, mode);
            Assert.Null(full.CliArguments);
            foreach (var field in additionalFields)
                Assert.Contains(full.Errors, error => error.Field == field);
            var unset = ContainerRunCommandBuilder.BuildPreview(new ContainerRunConfiguration { Image = "alpine" },
                new(1, "owned"), context, mode);
            Assert.Null(unset.CliArguments);
            Assert.DoesNotContain(unset.Errors, error => additionalFields.Contains(error.Field));
        }
    }

    [Theory]
    [MemberData(nameof(UnreviewedContexts))]
    public void UnreviewedRuntimeContextsGateSharedContainerNetworking(RuntimeCapabilityContext context)
    {
        var configuration = new ContainerRunConfiguration { Image = "alpine", NetworkContainerId = "exact-container" };
        foreach (var mode in Enum.GetValues<ContainerCreationMode>())
        {
            var gated = ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"), context, mode);
            Assert.Null(gated.CliArguments);
            Assert.Contains(gated.Errors, error => error.Field == "NetworkContainerId");

            var reviewed = ContainerRunCommandBuilder.BuildPreview(configuration, new(1, "owned"), Known, mode);
            Assert.Empty(reviewed.Errors);
            Assert.Equal(["--session", "owned", "container", mode.ToString().ToLowerInvariant(),
                "--network", "container:exact-container", "alpine"], reviewed.CliArguments);
        }
    }
}
