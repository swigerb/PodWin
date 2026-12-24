using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class NetworkCreateTests
{
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

    private static IReadOnlyList<string> Build(NetworkCreateRequest request) =>
        NetworkMutationCommandBuilder.BuildCreate(session, request, capable);

    private static ResourceCreateErrorCode[] Codes(ResourceCreateErrorCode? expected) =>
        expected is { } code ? [code] : [];

    [Fact]
    public void ANetworkWithOnlyANameSendsNothingElse()
    {
        Assert.Equal(["--session", "Dev & Test", "network", "create", "data"], Build(new("data")));
    }

    [Fact]
    public void EveryFieldAloneSendsItsOwnOptionBeforeTheName()
    {
        Assert.Equal(["--session", "Dev & Test", "network", "create", "--subnet", "10.0.0.0/24", "data"],
            Build(new("data", Subnet: "10.0.0.0/24")));
        Assert.Equal(["--session", "Dev & Test", "network", "create", "--internal", "data"],
            Build(new("data", Internal: true)));
        Assert.Equal(["--session", "Dev & Test", "network", "create", "--ipv6", "data"],
            Build(new("data", IPv6: true)));
        Assert.Equal(["--session", "Dev & Test", "network", "create", "--opt", "com.docker.network.driver.mtu=1400", "data"],
            Build(new("data", DriverOptions: ["com.docker.network.driver.mtu=1400"])));
    }

    [Fact]
    public void AllFieldsTogetherKeepTheOrderOfTheSpecificationAndEveryOptionInItsOwnPair()
    {
        var argv = Build(new("data", "10.20.0.0/16", "10.20.0.1", Internal: true, IPv6: true,
            DriverOptions: ["a=1", "b=two words", "c="]));

        Assert.Equal(
            ["--session", "Dev & Test", "network", "create", "--subnet", "10.20.0.0/16", "--gateway", "10.20.0.1",
                "--internal", "--ipv6", "--opt", "a=1", "--opt", "b=two words", "--opt", "c=", "data"],
            argv);
    }

    [Fact]
    public void AnIpv6SubnetNeedsIpv6AndIsSentAsGiven()
    {
        Assert.Equal(
            ["--session", "Dev & Test", "network", "create", "--subnet", "fd00:1:2::/48", "--gateway", "fd00:1:2::1",
                "--ipv6", "data"],
            Build(new("data", "fd00:1:2::/48", "fd00:1:2::1", IPv6: true)));
    }

    [Fact]
    public void CreateNeverSendsPruneForceDriverLabelOrIpRangeOrASecondTarget()
    {
        var argv = Build(new("a.b_c-9", "10.20.0.0/16", "10.20.0.1", Internal: true, IPv6: true, DriverOptions: ["a=1"]));

        string[] forbidden = ["prune", "--force", "-f", "rm", "remove", "delete", "--all", "--driver", "--label",
            "--ip-range", "--volumes"];
        Assert.All(forbidden, token => Assert.DoesNotContain(token, argv));
        Assert.Equal(1, argv.Count(value => value == "a.b_c-9"));
        Assert.Equal(1, argv.Count(value => value == "create"));
        Assert.Equal("a.b_c-9", argv[^1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("-data")]
    [InlineData("--internal")]
    [InlineData("_data")]
    [InlineData("da ta")]
    [InlineData("a/b")]
    [InlineData("bridge")]
    [InlineData("host")]
    [InlineData("none")]
    [InlineData("default")]
    public void BuilderRefusesANameThatWslcOrPodWinRefuses(string name)
    {
        Assert.Throws<ArgumentException>(() => Build(new(name)));
    }

    [Theory]
    [InlineData("10.0.0.0/24", "10.0.0.1/24")]
    [InlineData("10.0.0.0/24", "10.0.1.1")]
    [InlineData("", "10.0.0.1")]
    [InlineData("10.0.0.5/24", "")]
    [InlineData("10.0.0.0", "")]
    public void BuilderRefusesASubnetOrGatewayThatTheFormRefuses(string subnet, string gateway)
    {
        Assert.Throws<ArgumentException>(() => Build(new("data", subnet, gateway)));
    }

    [Theory]
    [InlineData("3.0.5")]
    [InlineData("3.0.4")]
    [InlineData("malformed")]
    public void BuilderRefusesAnOlderOrUnreadableClientBeforeBuildingAnything(string version)
    {
        Assert.Throws<NotSupportedException>(() => NetworkMutationCommandBuilder.BuildCreate(
            session, new("data"), capable with { ClientVersion = version }));
    }

    [Theory]
    [InlineData(-1, "x")]
    [InlineData(1, "")]
    [InlineData(1, "-s")]
    [InlineData(1, "a\nb")]
    public void BuilderRefusesAnInexactSession(long id, string name)
    {
        Assert.Throws<ArgumentException>(() =>
            NetworkMutationCommandBuilder.BuildCreate(new(id, name), new("data"), capable));
    }

    public static TheoryData<string, ResourceCreateErrorCode?> Subnets => new()
    {
        { "10.0.0.0/24", null },
        { "192.168.0.0/16", null },
        { "172.16.0.0/12", null },
        { "10.1.2.0/23", null },
        { "10.0.0.0/8", null },
        { "10.0.0.0/30", null },
        { "10.1.3.0/23", ResourceCreateErrorCode.SubnetHostBits },
        { "10.0.0.1/24", ResourceCreateErrorCode.SubnetHostBits },
        { "10.0.0.128/24", ResourceCreateErrorCode.SubnetHostBits },
        { "10.0.0.0", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/", ResourceCreateErrorCode.SubnetInvalid },
        { "/24", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/24/1", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/33", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/0", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/024", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/+24", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/-1", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/ 24", ResourceCreateErrorCode.SubnetInvalid },
        { " 10.0.0.0/24", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0/24 ", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0/24", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0.0/24", ResourceCreateErrorCode.SubnetInvalid },
        { "010.0.0.0/24", ResourceCreateErrorCode.SubnetInvalid },
        { "256.0.0.0/24", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.a/24", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0\n/24", ResourceCreateErrorCode.SubnetInvalid },
        { "1e1.0.0.0/24", ResourceCreateErrorCode.SubnetInvalid },
        { "example.com/24", ResourceCreateErrorCode.SubnetInvalid },
        { "[fd00::]/64", ResourceCreateErrorCode.SubnetInvalid },
        { "fd00::%1/64", ResourceCreateErrorCode.SubnetInvalid },
        { "fd00::/129", ResourceCreateErrorCode.SubnetInvalid },
        { "fd00:::/64", ResourceCreateErrorCode.SubnetInvalid },
        { "10.0.0.0,/24", ResourceCreateErrorCode.SubnetInvalid },
    };

    [Theory]
    [MemberData(nameof(Subnets))]
    public void IPv4AndIPv6SubnetsAreInCidrFormWithNoHostBitsSet(string subnet, ResourceCreateErrorCode? expected)
    {
        // An IPv6 subnet is tried with IPv6 switched on, so that only the subnet itself is judged.
        var codes = NetworkCreateValidator.Validate(new("data", subnet, IPv6: true)).Select(error => error.Code);

        Assert.Equal(Codes(expected), codes);
    }

    [Theory]
    [InlineData("fd00::/64")]
    [InlineData("fd00:1:2::/48")]
    [InlineData("2001:db8::/32")]
    [InlineData("::1/128")]
    public void AnIpv6SubnetIsValidOnlyWithIpv6SwitchedOn(string subnet)
    {
        Assert.Equal([ResourceCreateErrorCode.Ipv6Required],
            NetworkCreateValidator.Validate(new("data", subnet)).Select(error => error.Code));
        Assert.Empty(NetworkCreateValidator.Validate(new("data", subnet, IPv6: true)));
    }

    [Fact]
    public void AnIpv4SubnetWorksWithOrWithoutIpv6()
    {
        Assert.Empty(NetworkCreateValidator.Validate(new("data", "10.0.0.0/24")));
        Assert.Empty(NetworkCreateValidator.Validate(new("data", "10.0.0.0/24", IPv6: true)));
    }

    [Theory]
    [InlineData("10.0.0.0/24", "10.0.0.1", null)]
    [InlineData("10.0.0.0/24", "10.0.0.254", null)]
    [InlineData("10.0.0.0/24", "10.0.1.1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("10.0.0.0/24", "10.0.255.1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("10.0.0.0/24", "11.0.0.1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("10.0.0.0/24", "fd00::1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("10.0.0.0/24", "10.0.0.1/24", ResourceCreateErrorCode.GatewayInvalid)]
    [InlineData("10.0.0.0/24", "10.0.0", ResourceCreateErrorCode.GatewayInvalid)]
    [InlineData("10.0.0.0/24", "gateway", ResourceCreateErrorCode.GatewayInvalid)]
    [InlineData("10.0.0.0/24", " 10.0.0.1", ResourceCreateErrorCode.GatewayInvalid)]
    [InlineData("10.0.0.0/24", "10.0.0.01", ResourceCreateErrorCode.GatewayInvalid)]
    [InlineData("10.0.0.0/23", "10.0.1.200", null)]
    [InlineData("10.0.0.0/23", "10.0.2.1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("fd00::/64", "fd00::1", null)]
    [InlineData("fd00::/64", "fd00:0:0:1::1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("fd00::/64", "10.0.0.1", ResourceCreateErrorCode.GatewayOutsideSubnet)]
    [InlineData("fd00::/64", "fd00::1%1", ResourceCreateErrorCode.GatewayInvalid)]
    public void TheGatewayIsAnAddressInsideTheSubnet(string subnet, string gateway, ResourceCreateErrorCode? expected)
    {
        var codes = NetworkCreateValidator.Validate(new("data", subnet, gateway, IPv6: true)).Select(error => error.Code);

        Assert.Equal(Codes(expected), codes);
    }

    [Fact]
    public void AGatewayNeedsASubnetAndAFaultySubnetDoesNotBlameTheGateway()
    {
        Assert.Equal([ResourceCreateErrorCode.GatewayNeedsSubnet],
            NetworkCreateValidator.Validate(new("data", Gateway: "10.0.0.1")).Select(error => error.Code));
        Assert.Equal([ResourceCreateErrorCode.SubnetHostBits],
            NetworkCreateValidator.Validate(new("data", "10.0.0.5/24", "10.0.0.1")).Select(error => error.Code));
        Assert.Equal([ResourceCreateErrorCode.SubnetInvalid, ResourceCreateErrorCode.GatewayInvalid],
            NetworkCreateValidator.Validate(new("data", "nope", "nope")).Select(error => error.Code));
    }

    [Theory]
    [InlineData("a=b", null)]
    [InlineData("a=", null)]
    [InlineData("a=b=c", null)]
    [InlineData("a=two words", null)]
    [InlineData("com.docker.network.bridge.name=pw0", null)]
    [InlineData("a_b-c.d:e=1", null)]
    [InlineData("a", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("=b", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("-a=b", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData(".a=b", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("_a=b", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData(":a=b", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("a b=c", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("a/b=c", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("é=c", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("a=b\nc", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("a=\t", ResourceCreateErrorCode.OptionInvalid)]
    [InlineData("a\0=b", ResourceCreateErrorCode.OptionInvalid)]
    public void ADriverOptionIsAKeyAndAValueSeparatedByTheFirstEqualsSign(string option, ResourceCreateErrorCode? expected)
    {
        var errors = NetworkCreateValidator.Validate(new("data", DriverOptions: [option]));

        Assert.Equal(Codes(expected), errors.Select(error => error.Code));
        Assert.All(errors, error => Assert.Equal(0, error.Index));
    }

    [Fact]
    public void ARepeatedKeyIsRefusedAtTheRepeatBecauseWslcAnswersWithTheCodeOfAnExistingName()
    {
        var errors = NetworkCreateValidator.Validate(new("data", DriverOptions: ["a=1", "b=2", "a=3", "A=4"]));

        Assert.Equal([new ResourceCreateError(ResourceCreateErrorCode.OptionDuplicate, 2)], errors);
    }

    [Fact]
    public void AtMostTenDriverOptionsAreSentAndTheLimitIsReportedOnce()
    {
        var ten = Enumerable.Range(0, 10).Select(index => $"k{index}=v").ToArray();
        var eleven = Enumerable.Range(0, 11).Select(index => $"k{index}=v").ToArray();

        Assert.Empty(NetworkCreateValidator.Validate(new("data", DriverOptions: ten)));
        Assert.Equal([ResourceCreateErrorCode.TooManyOptions],
            NetworkCreateValidator.Validate(new("data", DriverOptions: eleven)).Select(error => error.Code));
    }

    [Fact]
    public void AnOptionKeyAndValueHaveALength()
    {
        Assert.Empty(NetworkCreateValidator.Validate(new("data", DriverOptions: [new string('k', 128) + "=" + new string('v', 256)])));
        Assert.Equal([ResourceCreateErrorCode.OptionInvalid],
            NetworkCreateValidator.Validate(new("data", DriverOptions: [new string('k', 129) + "=v"])).Select(error => error.Code));
        Assert.Equal([ResourceCreateErrorCode.OptionInvalid],
            NetworkCreateValidator.Validate(new("data", DriverOptions: ["k=" + new string('v', 257)])).Select(error => error.Code));
    }

    [Fact]
    public void EveryCharacterBesideTheAcceptedOnesIsRefusedInTheMiddleOfAnOptionKey()
    {
        foreach (var c in Enumerable.Range(0, 0x250).Select(code => (char)code))
        {
            // An equals sign in this place ends the key, so what follows it is a value that may hold anything.
            var accepted = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or ':' or '-' or '=';

            var errors = NetworkCreateValidator.Validate(new("data", DriverOptions: ["a" + c + "b=1"]));

            Assert.True(accepted == (errors.Count == 0), $"U+{(int)c:X4} was {(errors.Count == 0 ? "accepted" : "refused")}.");
        }
    }

    [Fact]
    public void ARequestIsEqualWhenEveryFieldAndEveryOptionIsEqual()
    {
        var request = new NetworkCreateRequest("data", "10.0.0.0/24", "10.0.0.1", true, false, ["a=1", "b=2"]);

        Assert.Equal(request, new NetworkCreateRequest("data", "10.0.0.0/24", "10.0.0.1", true, false, ["a=1", "b=2"]));
        Assert.NotEqual(request, request with { DriverOptions = ["a=1", "b=3"] });
        Assert.NotEqual(request, request with { DriverOptions = ["b=2", "a=1"] });
        Assert.NotEqual(request, request with { Internal = false });
        Assert.NotEqual(request, request with { IPv6 = true });
        Assert.NotEqual(request, request with { Gateway = "10.0.0.2" });
        Assert.NotEqual(request, request with { Subnet = "10.0.1.0/24" });
        Assert.Equal(new NetworkCreateRequest("data"), new NetworkCreateRequest("data", DriverOptions: []));
    }

    [Fact]
    public void PlannerRefusesAnExistingNameButNotANameThatDiffersOnlyByCase()
    {
        var inventory = Inventory(("Data", "a"), ("other", "b"));

        Assert.Equal([ResourceCreateErrorCode.NameExists],
            NetworkMutationPlanner.PlanCreate(inventory, new("Data"), capable).Errors.Select(error => error.Code));
        Assert.True(NetworkMutationPlanner.PlanCreate(inventory, new("data"), capable).IsExecutable);
        Assert.True(NetworkMutationPlanner.PlanCreate(inventory, new("fresh"), capable).IsExecutable);
    }

    [Theory]
    [InlineData("bridge")]
    [InlineData("host")]
    [InlineData("none")]
    [InlineData("default")]
    public void PlannerReportsAReservedNameAsReservedAndNotAsExisting(string name)
    {
        var plan = NetworkMutationPlanner.PlanCreate(
            Inventory(("bridge", "a"), ("host", "b"), ("none", "c")), new(name), capable);

        Assert.Equal([ResourceCreateErrorCode.NameReserved], plan.Errors.Select(error => error.Code));
    }

    // Docker compares the name exactly, and WSLc tells names apart by their capitals.
    [Theory]
    [InlineData("Default")]
    [InlineData("defaults")]
    [InlineData("my-default")]
    public void OnlyTheExactNameDefaultIsRefusedAsPredefined(string name) =>
        Assert.True(NetworkMutationPlanner.PlanCreate(Inventory(), new(name), capable).IsExecutable);

    [Fact]
    public void PlannerKeepsEveryOtherErrorBesideAnExistingName()
    {
        var plan = NetworkMutationPlanner.PlanCreate(
            Inventory(("data", "a")), new("data", "10.0.0.5/24", DriverOptions: ["a"]), capable);

        Assert.Equal(
            [ResourceCreateErrorCode.SubnetHostBits, ResourceCreateErrorCode.OptionInvalid, ResourceCreateErrorCode.NameExists],
            plan.Errors.Select(error => error.Code));
    }

    [Fact]
    public async Task ARuntimeOlderThan310NeverReachesTheProcessRunner()
    {
        var runner = new FakeRunner(new CommandResult(0, "data\n", ""));
        var old = capable with { ClientVersion = "3.0.5" };

        await Assert.ThrowsAsync<NotSupportedException>(() => new WslcClient(runner).CreateNetworkAsync(
            session, new("data"), old, CancellationToken.None));

        Assert.Empty(runner.Arguments);
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), new("data"), old);
        Assert.False(plan.IsExecutable);
        Assert.True(plan.Capability.ClientTooOld);
        Assert.Empty(plan.Errors);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new NetworkMutationService(new FakePort())
            .CreateAsync(plan, new(session, new("data")), old, CancellationToken.None));
    }

    [Fact]
    public async Task ServiceNeedsConsentForTheExactSessionAndEveryOptionBeforeReading()
    {
        var request = new NetworkCreateRequest("data", "10.0.0.0/24", "10.0.0.1", true, true, ["a=1"]);
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        var port = new FakePort();
        var service = new NetworkMutationService(port);

        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() =>
            service.CreateAsync(plan, null, capable, CancellationToken.None));
        foreach (var other in new[]
        {
            request with { Name = "Data" }, request with { Subnet = "10.0.1.0/24", Gateway = "10.0.1.1" },
            request with { Gateway = "10.0.0.2" }, request with { Internal = false }, request with { IPv6 = false },
            request with { DriverOptions = ["a=2"] }, request with { DriverOptions = ["a=1", "b=1"] },
            request with { DriverOptions = [] }
        })
            await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() =>
                service.CreateAsync(plan, new(session, other), capable, CancellationToken.None));
        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() => service.CreateAsync(
            plan, new(new RuntimeSession(8, "Other"), request), capable, CancellationToken.None));

        Assert.Empty(port.Events);
        Assert.Throws<ArgumentException>(() => new NetworkCreateConsent(session, new("-data")));
    }

    [Fact]
    public async Task ServiceReadsAgainThenRunsExactlyOneCommandForTheExactRequest()
    {
        var request = new NetworkCreateRequest("data", "10.0.0.0/24", "10.0.0.1", true, false, ["a=1", "b=2"]);
        var port = new FakePort(Inventory(("other", "a")));
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(("other", "a")), request, capable);

        var result = await new NetworkMutationService(port).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.Succeeded, result.Status);
        Assert.False(result.WasCanceled);
        Assert.Equal(["read", "create:data"], port.Events);
        Assert.Equal([request], port.Created);
        Assert.Equal([session], port.Sessions);
    }

    [Fact]
    public async Task AnOptionListThatTheCallerChangesLaterCannotChangeWhatWasReviewed()
    {
        List<string> options = ["a=1"];
        var request = new NetworkCreateRequest("data", DriverOptions: options);
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        var consent = new NetworkCreateConsent(session, request);
        options[0] = "a=2";
        options.Add("b=1");
        var port = new FakePort(Inventory());

        var result = await new NetworkMutationService(port).CreateAsync(plan, consent, capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.Succeeded, result.Status);
        Assert.Equal(["a=1"], Assert.Single(port.Created).Options);

        // A change between the plan and the consent is a different request, so it needs its own consent.
        options.Clear();
        options.Add("a=1");
        var secondPlan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        options[0] = "a=3";
        var secondConsent = new NetworkCreateConsent(session, request);
        var idle = new FakePort(Inventory());

        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() => new NetworkMutationService(idle)
            .CreateAsync(secondPlan, secondConsent, capable, CancellationToken.None));
        Assert.Empty(idle.Events);
    }

    [Fact]
    public async Task AnExistingNameFoundAtTheSecondCheckEndsBeforeTheCommand()
    {
        var request = new NetworkCreateRequest("data");
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        var port = new FakePort(Inventory(("data", "a")));

        var result = await new NetworkMutationService(port).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.AlreadyExists, result.Status);
        Assert.Equal(["read"], port.Events);
    }

    [Fact]
    public async Task ANameThatAppearsAfterTheSecondCheckBecomesAlreadyExistsNotFailed()
    {
        var request = new NetworkCreateRequest("data");
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        var port = new FakePort(Inventory()) { CreateStatus = ResourceCreatePortStatus.AlreadyExists };

        var result = await new NetworkMutationService(port).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.AlreadyExists, result.Status);
        Assert.Equal(["read", "create:data"], port.Events);
    }

    [Fact]
    public async Task AChangedSessionOrAFailedReadEndsBeforeTheCommand()
    {
        var request = new NetworkCreateRequest("data");
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        var changed = Inventory() with { Session = new RuntimeSession(8, "Other") };

        var other = new FakePort(changed);
        var otherResult = await new NetworkMutationService(other).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);
        var broken = new FakePort { ReadError = new IOException("private") };
        var brokenResult = await new NetworkMutationService(broken).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.NotAttempted, otherResult.Status);
        Assert.Equal(ResourceCreateStatus.NotAttempted, brokenResult.Status);
        Assert.False(otherResult.WasCanceled);
        Assert.False(brokenResult.WasCanceled);
        Assert.DoesNotContain("private", brokenResult.Message, StringComparison.Ordinal);
        Assert.Equal(["read"], other.Events);
        Assert.Equal(["read"], broken.Events);
    }

    [Theory]
    [InlineData(ResourceCreatePortStatus.Failed, ResourceCreateStatus.Failed)]
    [InlineData(ResourceCreatePortStatus.Unknown, ResourceCreateStatus.Unknown)]
    [InlineData(ResourceCreatePortStatus.Succeeded, ResourceCreateStatus.Succeeded)]
    public async Task ServiceMapsTheOutcomeOfTheOneCommand(
        ResourceCreatePortStatus portStatus, ResourceCreateStatus expected)
    {
        var request = new NetworkCreateRequest("data");
        var port = new FakePort(Inventory()) { CreateStatus = portStatus };

        var result = await new NetworkMutationService(port).CreateAsync(
            NetworkMutationPlanner.PlanCreate(Inventory(), request, capable),
            new(session, request), capable, CancellationToken.None);

        Assert.Equal(expected, result.Status);
        Assert.Equal(1, port.Events.Count(value => value.StartsWith("create:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ATimeoutAndALostProcessAreUnknownAndNeverRunTwice()
    {
        var request = new NetworkCreateRequest("data");
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        foreach (Exception error in new Exception[] { new TimeoutException("private"), new IOException("private") })
        {
            var port = new FakePort(Inventory()) { CreateError = error };

            var result = await new NetworkMutationService(port).CreateAsync(
                plan, new(session, request), capable, CancellationToken.None);

            Assert.Equal(ResourceCreateStatus.Unknown, result.Status);
            Assert.DoesNotContain("private", result.Message, StringComparison.Ordinal);
            Assert.Equal(["read", "create:data"], port.Events);
        }
    }

    [Fact]
    public async Task CancellationBeforeTheCommandChangesNothingAndAfterItStaysUnknown()
    {
        var request = new NetworkCreateRequest("data");
        var plan = NetworkMutationPlanner.PlanCreate(Inventory(), request, capable);
        using var before = new CancellationTokenSource();
        before.Cancel();
        var idle = new FakePort(Inventory());

        var notAttempted = await new NetworkMutationService(idle).CreateAsync(
            plan, new(session, request), capable, before.Token);

        Assert.Equal(ResourceCreateStatus.NotAttempted, notAttempted.Status);
        Assert.True(notAttempted.WasCanceled);
        Assert.Empty(idle.Events);

        using var during = new CancellationTokenSource();
        var running = new FakePort(Inventory())
        {
            OnCreate = () => during.Cancel(),
            CreateError = new OperationCanceledException()
        };
        var unknown = await new NetworkMutationService(running).CreateAsync(
            plan, new(session, request), capable, during.Token);

        Assert.Equal(ResourceCreateStatus.Unknown, unknown.Status);
        Assert.True(unknown.WasCanceled);
    }

    [Theory]
    [InlineData(0, "data\n", "", ResourceCreatePortStatus.Succeeded)]
    [InlineData(0, "data\r\n", "", ResourceCreatePortStatus.Succeeded)]
    [InlineData(0, "data\n", "Warning: a docker warning\n", ResourceCreatePortStatus.Succeeded)]
    [InlineData(0, "", "", ResourceCreatePortStatus.Unknown)]
    [InlineData(0, "other\n", "", ResourceCreatePortStatus.Unknown)]
    [InlineData(0, "data\ndata\n", "", ResourceCreatePortStatus.Unknown)]
    [InlineData(1, "", "Error code: ERROR_ALREADY_EXISTS", ResourceCreatePortStatus.AlreadyExists)]
    [InlineData(1, "", "Error code: ERROR_ALREADY_EXISTS_LATER", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "", "The name ERROR_ALREADY_EXISTS is not valid.\nError code: E_INVALIDARG", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "", "Error code: E_INVALIDARG", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "", "", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "data\n", "", ResourceCreatePortStatus.Failed)]
    public async Task ClientTrustsOnlyAnExactEchoOfTheName(
        int exitCode, string output, string error, ResourceCreatePortStatus expected)
    {
        var runner = new FakeRunner(new CommandResult(exitCode, output, error));

        var status = await new WslcClient(runner).CreateNetworkAsync(
            session, new("data", "10.0.0.0/24", Internal: true), capable, CancellationToken.None);

        Assert.Equal(expected, status);
        Assert.Equal([["--session", "Dev & Test", "network", "create", "--subnet", "10.0.0.0/24", "--internal", "data"]],
            runner.Arguments);
    }

    [Fact]
    public async Task ClientDoesNotRunTheCommandAgainAfterATimeout()
    {
        var runner = new FakeRunner(new TimeoutException("WSLc did not finish within 60 seconds."));

        await Assert.ThrowsAsync<TimeoutException>(() => new WslcClient(runner).CreateNetworkAsync(
            session, new("data"), capable, CancellationToken.None));

        Assert.Single(runner.Arguments);
    }

    private static NetworkMutationInventory Inventory(params (string Name, string Id)[] networks) =>
        new(session, networks.Select(network => new NetworkMutationInventoryItem(new NetworkInspect
        {
            Id = network.Id.PadRight(64, '0'), Name = network.Name, Created = "", Driver = "bridge", Scope = "local",
            EnableIPv4 = true, EnableIPv6 = false, Internal = false, Attachable = false, Ingress = false,
            ConfigOnly = false, ConfigFrom = new() { Network = "" }, IPAM = new() { Driver = "default", Options = [] },
            Options = [], Labels = [], Containers = [], Status = JsonSerializer.SerializeToElement(new { })
        }, 0)).ToArray());

    private sealed class FakePort(params NetworkMutationInventory[] inventories) : INetworkMutationPort
    {
        private readonly Queue<NetworkMutationInventory> reads = new(inventories);
        public List<string> Events { get; } = [];
        public List<NetworkCreateRequest> Created { get; } = [];
        public List<RuntimeSession> Sessions { get; } = [];
        public ResourceCreatePortStatus CreateStatus { get; init; } = ResourceCreatePortStatus.Succeeded;
        public Exception? CreateError { get; init; }
        public Exception? ReadError { get; init; }
        public Action? OnCreate { get; init; }

        public Task<NetworkMutationInventory> ReadNetworkInventoryAsync(
            RuntimeSession target, RuntimeCapabilityContext context, CancellationToken cancellationToken)
        {
            Events.Add("read");
            return ReadError is { } error
                ? Task.FromException<NetworkMutationInventory>(error)
                : Task.FromResult(reads.Dequeue());
        }

        public Task<NetworkMutationPortStatus> RemoveNetworkAsync(
            RuntimeSession target, string exactFullNetworkId, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Creating a network must never remove one.");

        public Task<ResourceCreatePortStatus> CreateNetworkAsync(
            RuntimeSession target, NetworkCreateRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken)
        {
            Events.Add("create:" + request.Name);
            Created.Add(request);
            Sessions.Add(target);
            OnCreate?.Invoke();
            return CreateError is { } error
                ? Task.FromException<ResourceCreatePortStatus>(error)
                : Task.FromResult(CreateStatus);
        }

        public Task<NetworkMutationPortStatus> ConnectNetworkAsync(
            RuntimeSession target, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Creating a network must never connect a container.");

        public Task<NetworkMutationPortStatus> DisconnectNetworkAsync(
            RuntimeSession target, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Creating a network must never disconnect a container.");
    }

    private sealed class FakeRunner : ICommandRunner
    {
        private readonly CommandResult? result;
        private readonly Exception? error;

        public FakeRunner(CommandResult result) => this.result = result;
        public FakeRunner(Exception error) => this.error = error;

        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            return error is not null ? Task.FromException<CommandResult>(error) : Task.FromResult(result!);
        }
    }
}
