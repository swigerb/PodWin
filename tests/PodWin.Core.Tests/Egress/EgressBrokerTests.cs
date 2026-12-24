using System.Collections.Immutable;
using System.Net;
using System.Text;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class EgressBrokerTests
{
    public static TheoryData<string, string> RefusalCases => new()
    {
        { "inactive", "RelayShutdown" },
        { "budget", "ByteLimit" },
        { "streams", "StreamLimit" },
        { "rate", "StreamLimit" },
        { "port", "PortNotAllowed" },
        { "ip-v4", "IpLiteral" },
        { "ip-v6", "IpLiteral" },
        { "ip-v6-full", "IpLiteral" },
        { "ip-v6-compressed", "IpLiteral" },
        { "ip-v6-mapped", "IpLiteral" },
        { "ip-v6-bracketed", "IpLiteral" },
        { "ip-v6-zone", "IpLiteral" },
        { "ip-v6-bracket-zone", "IpLiteral" },
        { "name", "InvalidName" },
        { "policy", "NotAllowed" },
        { "resolve-empty", "ResolveFailed" },
        { "resolve-error", "ResolveFailed" },
        { "non-public", "NonPublicAddress" },
        { "connect", "ConnectFailed" }
    };

    [Theory]
    [MemberData(nameof(RefusalCases))]
    public async Task OpenPipelineOrderAndReasons(string scenario, string expectedName)
    {
        var expected = Enum.Parse<RelayReason>(expectedName);
        IEgressResolver resolver = scenario == "resolve-error"
            ? new FakeEgressResolver(new IOException("resolve failure"))
            : new FakeEgressResolver(
                ResolveAnswers(scenario).Select(answer => (IEnumerable<IPAddress>)answer));
        var connector = new FakeEgressConnector(
            scenario == "connect" ? new IOException("connect failure") : null);
        var local = new FakeLocalAddressSource();
        var clock = scenario == "rate" ? new ManualTimeProvider() : null;
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(resolver, connector, local, clock),
            active: scenario != "inactive",
            byteBudget: scenario == "budget" ? 0 : EgressLimits.ByteBudget);
        if (scenario == "streams")
        {
            for (uint id = 1; id <= EgressLimits.MaxConcurrentStreams; id++)
            {
                Assert.Equal(RelayReason.Ok,
                    (await broker.OpenAsync(RelayProtocol.Open(
                        id, 443, "allowed.example"))).Reason);
            }
        }

        ushort port = scenario == "port" ? (ushort)80 : (ushort)443;
        string host = scenario switch
        {
            "ip-v4" => "192.0.2.1",
            "ip-v6" => "[2001:db8::1]",
            "ip-v6-full" => "2001:0db8:0000:0000:0000:0000:0000:0001",
            "ip-v6-compressed" => "2001:db8::1",
            "ip-v6-mapped" => "::ffff:192.0.2.1",
            "ip-v6-bracketed" => "[2001:db8::1]",
            "ip-v6-zone" => "fe80::1%4",
            "ip-v6-bracket-zone" => "[fe80::1%4]",
            "name" => "bad/name",
            _ => "allowed.example"
        };
        uint stream = scenario == "streams" ? 65u : 1u;
        if (scenario == "rate")
        {
            for (uint id = 1; id <= (uint)EgressLimits.OpenRateBurst; id++)
                Assert.Equal(RelayReason.PortNotAllowed,
                    (await broker.OpenAsync(RelayProtocol.Open(
                        id, 80, "allowed.example"))).Reason);
            stream = checked((uint)(EgressLimits.OpenRateBurst + 1));
        }
        if (scenario == "policy")
        {
            broker = new EgressBroker(
                Policy("different.example"), Services(resolver, connector, local));
        }
        SandboxNetworkCounts beforeCounts = broker.Counts;
        int beforeResolverCalls = ((FakeEgressResolver)resolver).CallCount;

        EgressOpenResult result = await broker.OpenAsync(
            RelayProtocol.Open(stream, port, host));

        Assert.Equal(expected, result.Reason);
        AssertOutcomeCounter(beforeCounts, broker.Counts, expected);
        bool beforePolicy = scenario is "inactive" or "budget" or "streams" or
            "rate" or "port" or "name" or "policy" ||
            scenario.StartsWith("ip-", StringComparison.Ordinal);
        Assert.Equal(beforeResolverCalls + (beforePolicy ? 0 : 1),
            ((FakeEgressResolver)resolver).CallCount);
        if (expected == RelayReason.Ok)
            Assert.NotNull(result.Destination);
    }

    [Fact]
    public async Task AnyNonPublicAnswerRefusesTheName()
    {
        var resolver = new FakeEgressResolver(
            new[] { IPAddress.Parse("8.8.8.8"), IPAddress.Parse("10.0.0.1") });
        var connector = new FakeEgressConnector();
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(resolver, connector, new FakeLocalAddressSource()));

        var result = await broker.OpenAsync(
            RelayProtocol.Open(1, 443, "allowed.example"));

        Assert.Equal(RelayReason.NonPublicAddress, result.Reason);
        Assert.Empty(connector.Endpoints);
        Assert.Equal(1, broker.Counts.NonPublicAddress);
    }

    [Fact]
    public async Task ARedirectToAnotherHostIsANewOpenThatNeedsItsOwnApproval()
    {
        var resolver = new FakeEgressResolver(IPAddress.Parse("8.8.8.8"));
        var connector = new FakeEgressConnector();
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(resolver, connector, new FakeLocalAddressSource()));

        var first = await broker.OpenAsync(RelayProtocol.Open(1, 443, "allowed.example"));
        // A client that follows a redirect opens a new connection to the new name, never a reuse of the first.
        var otherHost = await broker.OpenAsync(RelayProtocol.Open(2, 443, "other.example"));
        var subdomain = await broker.OpenAsync(RelayProtocol.Open(3, 443, "cdn.allowed.example"));
        var literal = await broker.OpenAsync(RelayProtocol.Open(4, 443, "8.8.4.4"));

        Assert.Equal(RelayReason.Ok, first.Reason);
        Assert.Equal(RelayReason.NotAllowed, otherHost.Reason);
        Assert.Equal(RelayReason.NotAllowed, subdomain.Reason);
        Assert.Equal(RelayReason.IpLiteral, literal.Reason);
        Assert.Equal(["allowed.example."], resolver.Hosts);
        Assert.Single(connector.Endpoints);
        Assert.Equal(3, broker.Counts.NotAllowed);
    }

    [Fact]
    public async Task RebindingIsDefeated()
    {
        var publicAddress = IPAddress.Parse("8.8.8.8");
        var privateAddress = IPAddress.Parse("10.0.0.1");
        var resolver = new FakeEgressResolver(
            new IEnumerable<IPAddress>[] { new[] { publicAddress }, new[] { privateAddress } });
        var connector = new FakeEgressConnector();
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(resolver, connector, new FakeLocalAddressSource()));

        var first = await broker.OpenAsync(RelayProtocol.Open(1, 443, "allowed.example"));
        var second = await broker.OpenAsync(RelayProtocol.Open(2, 443, "allowed.example"));

        Assert.Equal(RelayReason.Ok, first.Reason);
        Assert.Equal(RelayReason.NonPublicAddress, second.Reason);
        Assert.Equal(new IPEndPoint(publicAddress, 443), Assert.Single(connector.Endpoints));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("::ffff:8.8.8.8")]
    public async Task LocalInterfaceAddressIsRefused(string resolved)
    {
        var localAddress = IPAddress.Parse("8.8.8.8");
        var connector = new FakeEgressConnector();
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(new FakeEgressResolver(new[] { IPAddress.Parse(resolved) }),
                connector, new FakeLocalAddressSource(localAddress)));

        Assert.Equal(RelayReason.NonPublicAddress,
            (await broker.OpenAsync(RelayProtocol.Open(
                1, 443, "allowed.example"))).Reason);
        Assert.Empty(connector.Endpoints);
    }

    [Fact]
    public async Task ConnectsByEndpointNeverByName()
    {
        var address = IPAddress.Parse("8.8.8.8");
        var connector = new FakeEgressConnector();
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(new FakeEgressResolver(new[] { address }),
                connector, new FakeLocalAddressSource()));

        await broker.OpenAsync(RelayProtocol.Open(1, 443, "allowed.example"));

        var endpoint = Assert.IsAssignableFrom<IPEndPoint>(Assert.Single(connector.Endpoints));
        Assert.Equal(address, endpoint.Address);
        Assert.Equal(443, endpoint.Port);
        foreach (var file in Directory.EnumerateFiles(
            RepoFile("src", "PodWin.Core", "Egress"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("DnsEndPoint", text);
            Assert.DoesNotContain("Connect(string", text);
            Assert.DoesNotContain("ConnectAsync(string", text);
        }
    }

    [Fact]
    public async Task ResolverReceivesFullyQualifiedAllowlistedName()
    {
        var resolver = new FakeEgressResolver(IPAddress.Parse("8.8.8.8"));
        using var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(
                resolver,
                new FakeEgressConnector(),
                new FakeLocalAddressSource()));

        Assert.Equal(
            RelayReason.Ok,
            (await broker.OpenAsync(
                RelayProtocol.Open(1, 443, "allowed.example"))).Reason);

        Assert.Equal("allowed.example.", Assert.Single(resolver.Hosts));
    }

    [Fact]
    public async Task SniGate()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        var matching = new RecordingDuplexStream();
        var matchingConnector = new FakeEgressConnector(matching);
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                matchingConnector, new FakeLocalAddressSource()));
        Assert.Equal(RelayReason.Ok,
            (await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"))).Reason);

        RelayFrame credit = Assert.Single(
            await broker.HandleFrameAsync(RelayProtocol.Data(1, hello)));
        Assert.Equal(RelayFrameType.Window, credit.Type);
        Assert.Equal((uint)hello.Length,
            RelayProtocol.DecodeWindow(credit.Payload.Span));

        Assert.Equal(hello, matching.Written.ToArray());
        Assert.Equal(1, broker.Counts.Connections);
        Assert.Equal(0, broker.Counts.NotHttps);

        var mismatch = new RecordingDuplexStream();
        using var mismatchBroker = new EgressBroker(
            Policy("allowed.example"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(mismatch), new FakeLocalAddressSource()));
        await mismatchBroker.OpenAsync(RelayProtocol.Open(1, 443, "allowed.example"));

        RelayFrame reset = Assert.Single(await mismatchBroker.HandleFrameAsync(
            RelayProtocol.Data(1, hello)));

        Assert.Equal(RelayFrameType.Reset, reset.Type);
        Assert.Equal((byte)RelayReason.SniMismatch, reset.Payload.Span[0]);
        Assert.Empty(mismatch.Written.ToArray());
        Assert.Equal(1, mismatchBroker.Counts.NotHttps);

        var clock = new ManualTimeProvider();
        var timedOut = new RecordingDuplexStream();
        using var timeoutBroker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(timedOut), new FakeLocalAddressSource(),
                clock));
        await timeoutBroker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        clock.Advance(EgressLimits.ClientHelloTimeout);

        RelayFrame timeoutReset = Assert.Single(timeoutBroker.CheckTimeouts());
        Assert.Equal((byte)RelayReason.NotTls, timeoutReset.Payload.Span[0]);
        Assert.Empty(timedOut.Written.ToArray());
        Assert.Equal(1, timeoutBroker.Counts.NotHttps);
    }

    [Fact]
    public async Task SniMatchIsCaseInsensitive()
    {
        byte[] hello = ClientHello(["EXAMPLE.TEST"]);
        var destination = new RecordingDuplexStream();
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(destination),
                new FakeLocalAddressSource()));

        Assert.Equal(RelayReason.Ok,
            (await broker.OpenAsync(RelayProtocol.Open(
                1, 443, "example.test"))).Reason);

        RelayFrame window = Assert.Single(
            await broker.HandleFrameAsync(RelayProtocol.Data(1, hello)));
        Assert.Equal(RelayFrameType.Window, window.Type);
        Assert.Equal(hello, destination.Written.ToArray());
        Assert.Equal(1, broker.Counts.Connections);
        Assert.Equal(0, broker.Counts.NotHttps);
    }

    [Fact]
    public async Task SniMatchIgnoresOneTrailingDot()
    {
        byte[] hello = ClientHello(["example.test."]);
        var destination = new RecordingDuplexStream();
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(destination),
                new FakeLocalAddressSource()));

        Assert.Equal(RelayReason.Ok,
            (await broker.OpenAsync(RelayProtocol.Open(
                1, 443, "example.test"))).Reason);

        RelayFrame window = Assert.Single(
            await broker.HandleFrameAsync(RelayProtocol.Data(1, hello)));
        Assert.Equal(RelayFrameType.Window, window.Type);
        Assert.Equal(hello, destination.Written.ToArray());
        Assert.Equal(1, broker.Counts.Connections);
        Assert.Equal(0, broker.Counts.NotHttps);
    }

    [Fact]
    public async Task EchRefusedMapsToResetReason()
    {
        byte[] hello = ClientHello(["example.test"], ech: true);
        var destination = new RecordingDuplexStream();
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(destination),
                new FakeLocalAddressSource()));

        Assert.Equal(RelayReason.Ok,
            (await broker.OpenAsync(RelayProtocol.Open(
                1, 443, "example.test"))).Reason);

        RelayFrame reset = Assert.Single(
            await broker.HandleFrameAsync(RelayProtocol.Data(1, hello)));
        Assert.Equal(RelayFrameType.Reset, reset.Type);
        Assert.Equal((byte)RelayReason.EchRefused, reset.Payload.Span[0]);
        Assert.Empty(destination.Written.ToArray());
        Assert.Equal(1, broker.Counts.NotHttps);
    }

    [Fact]
    public async Task FailingLocalAddressSourceFailsClosed()
    {
        var connector = new FakeEgressConnector();
        using var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                connector,
                new ThrowingLocalAddressSource()));

        EgressOpenResult result = await broker.OpenAsync(
            RelayProtocol.Open(1, 443, "allowed.example"));

        Assert.Equal(RelayReason.NonPublicAddress, result.Reason);
        Assert.Empty(connector.Endpoints);
        Assert.Equal(1, broker.Counts.NonPublicAddress);
    }

    [Fact]
    public async Task ConnectBudgetIsTenSecondsAcrossAddresses()
    {
        var clock = new ManualTimeProvider();
        var resolver = new FakeEgressResolver(
            IPAddress.Parse("8.8.8.8"),
            IPAddress.Parse("1.1.1.1"));
        var connector = new AdvancingConnector(clock);
        using var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(resolver, connector, new FakeLocalAddressSource(), clock));

        EgressOpenResult result = await broker.OpenAsync(
            RelayProtocol.Open(1, 443, "allowed.example"));

        Assert.Equal(RelayReason.ConnectFailed, result.Reason);
        Assert.Single(connector.Endpoints);
    }

    [Fact]
    public async Task FlowControlBoundsMemory()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        var blocked = new BlockingWriteStream();
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(blocked), new FakeLocalAddressSource()));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        blocked.BlockWrites();

        for (int index = 0; index < 8; index++)
            Assert.Empty(await broker.HandleFrameAsync(
                RelayProtocol.Data(1, new byte[16_384])));
        await blocked.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(131_072, broker.PendingInputBytes(1));
        await Assert.ThrowsAsync<RelayProtocolException>(() =>
            broker.HandleFrameAsync(RelayProtocol.Data(1, new byte[] { 1 })));
        Assert.Equal(SandboxEgressFailure.ProtocolViolation, broker.Failure);

        var duplex = new RecordingDuplexStream(new byte[16_384 * 8 + 1]);
        using var outboundBroker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(duplex), new FakeLocalAddressSource()));
        await outboundBroker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await outboundBroker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        for (int index = 0; index < 8; index++)
            Assert.Equal(RelayFrameType.Data,
                (await outboundBroker.ReadDestinationAsync(1))?.Type);
        Task<RelayFrame?> waiting =
            outboundBroker.ReadDestinationAsync(1);
        Assert.False(waiting.IsCompleted);

        await outboundBroker.HandleFrameAsync(RelayProtocol.Window(1, 1));
        Assert.Equal(RelayFrameType.Data, (await waiting)?.Type);
    }

    [Fact]
    public async Task LimitsAreEnforced()
    {
        var reporter = new RecordingNetworkReporter();
        var clock = new ManualTimeProvider();
        using var broker = new EgressBroker(
            Policy("example.test"),
            new EgressServices(
                new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource(), clock, reporter),
            byteBudget: 10);
        Assert.Equal(RelayReason.Ok,
            (await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"))).Reason);
        Assert.Equal(RelayReason.Ok,
            (await broker.OpenAsync(RelayProtocol.Open(2, 443, "example.test"))).Reason);

        IReadOnlyList<RelayFrame> resets =
            await broker.HandleFrameAsync(RelayProtocol.Data(1, new byte[11]));

        Assert.All(resets, frame => Assert.Equal(
            (byte)RelayReason.ByteLimit, frame.Payload.Span[0]));
        Assert.Equal([1u, 2u], resets.Select(frame => frame.Stream).Order());
        Assert.True(broker.ByteBudgetExhausted);
        Assert.Equal(1, reporter.Events.Count(value =>
            value == SandboxNetworkEvent.LimitReached));
        Assert.Equal(RelayReason.ByteLimit,
            (await broker.OpenAsync(RelayProtocol.Open(3, 443, "example.test"))).Reason);
        Assert.Equal(1, reporter.Events.Count(value =>
            value == SandboxNetworkEvent.LimitReached));

        byte[] hello = ReadFixture("clienthello-tls13.hex");
        using var idleBroker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource(), clock));
        await idleBroker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await idleBroker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        SandboxNetworkCounts beforeIdle = idleBroker.Counts;
        clock.Advance(EgressLimits.IdleTimeout);
        RelayFrame idle = Assert.Single(idleBroker.CheckTimeouts());
        Assert.Equal((byte)RelayReason.IdleTimeout, idle.Payload.Span[0]);
        Assert.Equal(beforeIdle, idleBroker.Counts);
    }

    [Fact]
    public async Task DiscardedDataStillChargesByteBudget()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()),
            byteBudget: hello.Length + 1);

        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        await broker.HandleFrameAsync(RelayProtocol.Reset(
            1, RelayReason.RelayShutdown));

        Assert.False(broker.ByteBudgetExhausted);
        Assert.Empty(await broker.HandleFrameAsync(
            RelayProtocol.Data(1, new byte[] { 1 })));
        Assert.True(broker.ByteBudgetExhausted);
    }

    [Fact]
    public async Task IdleTimeoutDoesNotIncrementCounters()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        var clock = new ManualTimeProvider();
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource(), clock));

        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        SandboxNetworkCounts before = broker.Counts;
        clock.Advance(EgressLimits.IdleTimeout);

        RelayFrame idle = Assert.Single(broker.CheckTimeouts());

        Assert.Equal((byte)RelayReason.IdleTimeout, idle.Payload.Span[0]);
        Assert.Equal(before, broker.Counts);
    }

    [Fact]
    public async Task SecondRelayCloseIsProtocolViolation()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()));

        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        Assert.Empty(await broker.HandleFrameAsync(RelayProtocol.Close(1)));

        await Assert.ThrowsAsync<RelayProtocolException>(
            () => broker.HandleFrameAsync(RelayProtocol.Close(1)));
        Assert.Equal(SandboxEgressFailure.ProtocolViolation, broker.Failure);
    }

    [Fact]
    public async Task WindowOverflowIsProtocolViolation()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()));

        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        Assert.Empty(await broker.HandleFrameAsync(
            RelayProtocol.Window(1, 1u << 30)));

        await Assert.ThrowsAsync<RelayProtocolException>(
            () => broker.HandleFrameAsync(RelayProtocol.Window(1, 1u << 30)));
        Assert.Equal(SandboxEgressFailure.ProtocolViolation, broker.Failure);
    }

    [Fact]
    public async Task DataBeforeOpenResultIsProtocolViolation()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<IPAddress>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new GateEgressResolver(gate),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()));

        Task<EgressOpenResult> opening = broker.OpenAsync(
            RelayProtocol.Open(1, 443, "example.test"));

        await Assert.ThrowsAsync<RelayProtocolException>(
            () => broker.HandleFrameAsync(
                RelayProtocol.Data(1, new byte[] { 1 })));
        Assert.Equal(SandboxEgressFailure.ProtocolViolation, broker.Failure);

        gate.TrySetResult([IPAddress.Parse("8.8.8.8")]);
        await opening;
    }

    [Theory]
    [InlineData("PlainHttp", "NotHttps")]
    [InlineData("BadRequest", "NotHttps")]
    [InlineData("StreamLimit", "OverLimit")]
    public async Task NoticeReasonsIncrementTheCorrectCounters(
        string reasonName, string counterName)
    {
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()));

        RelayReason reason = Enum.Parse<RelayReason>(reasonName);
        SandboxNetworkCounts before = broker.Counts;
        Assert.Empty(await broker.HandleFrameAsync(RelayProtocol.Notice(reason)));
        SandboxNetworkCounts after = broker.Counts;

        if (counterName == "NotHttps")
            Assert.Equal(before.NotHttps + 1, after.NotHttps);
        else
            Assert.Equal(before.OverLimit + 1, after.OverLimit);
    }

    [Fact]
    public async Task GoAwaySetsRelayExited()
    {
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()));

        Assert.Empty(await broker.HandleFrameAsync(
            RelayProtocol.GoAway(RelayReason.ProtocolError)));

        Assert.Equal(SandboxEgressFailure.RelayExited, broker.Failure);
    }

    [Fact]
    public async Task FramesForClosedStreamsAreDiscardedNotFatal()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource()));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        await broker.HandleFrameAsync(RelayProtocol.Reset(
            1, RelayReason.RelayShutdown));

        Assert.Empty(await broker.HandleFrameAsync(RelayProtocol.Data(1, new byte[] { 1 })));
        Assert.Empty(await broker.HandleFrameAsync(RelayProtocol.Window(1, 1)));
        Assert.Empty(await broker.HandleFrameAsync(RelayProtocol.Close(1)));
        Assert.Empty(await broker.HandleFrameAsync(RelayProtocol.Reset(
            1, RelayReason.RelayShutdown)));
        await Assert.ThrowsAsync<RelayProtocolException>(() =>
            broker.HandleFrameAsync(RelayProtocol.Data(2, new byte[] { 1 })));
        Assert.Equal(SandboxEgressFailure.ProtocolViolation, broker.Failure);
    }

    [Fact]
    public async Task ClosedStreamDoesNotGetSecondResetAfterWriteQueueFailure()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        var clock = new ManualTimeProvider();
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new FakeEgressConnector(new RecordingDuplexStream()),
                new FakeLocalAddressSource(), clock));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));

        clock.OnTimestamp = () => Assert.Empty(
            broker.HandleFrameAsync(RelayProtocol.Reset(
                1, RelayReason.RelayShutdown)).GetAwaiter().GetResult());

        Assert.Empty(await broker.HandleFrameAsync(
            RelayProtocol.Data(1, new byte[] { 1 })));
        Assert.Empty(broker.TakePendingFrames());
    }

    [Fact]
    public async Task ResetRaceOnlyClosesItsStreamAndDoesNotEchoReset()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        var destination = new ThrowingPumpWriteStream(new byte[] { 42 });
        using var broker = new EgressBroker(
            Policy("example.test"),
            Services(new FakeEgressResolver(IPAddress.Parse("8.8.8.8")),
                new QueueEgressConnector(destination,
                    new RecordingDuplexStream(new byte[] { 42 })),
                new FakeLocalAddressSource()));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.OpenAsync(RelayProtocol.Open(2, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        await broker.HandleFrameAsync(RelayProtocol.Data(2, hello));

        destination.FailNextPumpWrite();
        await broker.HandleFrameAsync(RelayProtocol.Data(1, new byte[] { 1 }));
        await destination.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await broker.HandleFrameAsync(RelayProtocol.Reset(
            1, RelayReason.RelayShutdown));
        destination.ReleaseWrite();
        await destination.FailureRaised.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Task.Delay(100);

        Assert.Empty(broker.TakePendingFrames());
        RelayFrame? frame = await broker.ReadDestinationAsync(2);
        Assert.NotNull(frame);
        Assert.Equal(2u, frame.Stream);
        Assert.Equal(RelayFrameType.Data, frame.Type);
        Assert.Equal(new byte[] { 42 }, frame.Payload.ToArray());
    }

    [Theory]
    [InlineData("reordered")]
    [InlineData("not-open")]
    [InlineData("unknown")]
    [InlineData("oversized")]
    [InlineData("high-bit")]
    [InlineData("stream-zero")]
    [InlineData("connection-stream")]
    [InlineData("fixed-length")]
    [InlineData("window")]
    [InlineData("reason")]
    [InlineData("second-hello")]
    [InlineData("open-result")]
    public async Task OpenViolationsBecomeProtocolViolation(string violation)
    {
        var broker = new EgressBroker(
            Policy("allowed.example"),
            Services(new FakeEgressResolver(Array.Empty<IPAddress>()),
                new FakeEgressConnector(), new FakeLocalAddressSource()));
        await broker.OpenAsync(RelayProtocol.Open(4, 80, "allowed.example"));
        RelayFrame frame = violation switch
        {
            "reordered" => RelayProtocol.Open(3, 80, "allowed.example"),
            "not-open" => RelayProtocol.Close(5),
            "unknown" => new((RelayFrameType)0xfe, 0, Array.Empty<byte>()),
            "oversized" => new(RelayFrameType.Data, 5, new byte[16_385]),
            "high-bit" => new(RelayFrameType.Data, 0x80000005, new byte[] { 1 }),
            "stream-zero" => new(RelayFrameType.Data, 0, new byte[] { 1 }),
            "connection-stream" => new(RelayFrameType.Notice, 5,
                new byte[] { (byte)RelayReason.PlainHttp }),
            "fixed-length" => new(RelayFrameType.Close, 5, new byte[] { 1 }),
            "window" => RelayProtocol.Window(5, 0),
            "reason" => RelayProtocol.Notice((RelayReason)0xff),
            "second-hello" => RelayProtocol.Hello(2, 1, 23456, 1234),
            "open-result" => RelayProtocol.OpenResult(5, RelayReason.Ok),
            _ => throw new ArgumentOutOfRangeException(nameof(violation))
        };

        await Assert.ThrowsAsync<RelayProtocolException>(
            () => broker.HandleFrameAsync(frame));

        Assert.Equal(SandboxEgressFailure.ProtocolViolation, broker.Failure);
    }

    private static IEnumerable<ImmutableArray<IPAddress>> ResolveAnswers(string scenario) =>
        scenario switch
        {
            "resolve-empty" => [ImmutableArray<IPAddress>.Empty],
            "non-public" => [ImmutableArray.Create(IPAddress.Parse("10.0.0.1"))],
            "connect" => [ImmutableArray.Create(IPAddress.Parse("8.8.8.8"))],
            _ => [ImmutableArray.Create(IPAddress.Parse("8.8.8.8"))]
        };

    private static NetworkPolicy Policy(string host) => new([host]);
    private static EgressServices Services(
        IEgressResolver resolver, IEgressConnector connector,
        ILocalAddressSource local, TimeProvider? time = null) =>
        new(resolver, connector, local, time ?? TimeProvider.System);

    private static byte[] ReadFixture(string name) =>
        Convert.FromHexString(string.Concat(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", name))
            .Where(c => !char.IsWhiteSpace(c))));

    private static byte[] ClientHello(string[] names, bool ech = false)
    {
        using var extensions = new MemoryStream();
        if (names.Length != 0)
            WriteExtension(extensions, 0, SniList(names));
        if (ech)
            WriteExtension(extensions, 0xfe0d, []);

        using var body = new MemoryStream();
        WriteU16(body, 0x0303);
        body.Write(Enumerable.Range(0, 32).Select(value => (byte)value).ToArray());
        body.WriteByte(0);
        WriteU16(body, 2);
        body.Write(new byte[] { 0x13, 0x01 });
        body.WriteByte(1);
        body.WriteByte(0);
        WriteU16(body, checked((ushort)extensions.Length));
        body.Write(extensions.ToArray());

        using var handshake = new MemoryStream();
        handshake.WriteByte(1);
        WriteU24(handshake, checked((int)body.Length));
        handshake.Write(body.ToArray());

        using var record = new MemoryStream();
        record.WriteByte(0x16);
        record.WriteByte(3);
        record.WriteByte(3);
        WriteU16(record, checked((ushort)handshake.Length));
        record.Write(handshake.ToArray());
        return record.ToArray();
    }

    private static byte[] SniList(string[] names)
    {
        using var entries = new MemoryStream();
        foreach (string name in names)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(name);
            entries.WriteByte(0);
            WriteU16(entries, checked((ushort)bytes.Length));
            entries.Write(bytes);
        }
        using var list = new MemoryStream();
        WriteU16(list, checked((ushort)entries.Length));
        list.Write(entries.ToArray());
        return list.ToArray();
    }

    private static void WriteExtension(
        Stream output, ushort type, byte[] data)
    {
        WriteU16(output, type);
        WriteU16(output, checked((ushort)data.Length));
        output.Write(data);
    }

    private static void WriteU16(Stream output, ushort value)
    {
        output.WriteByte((byte)(value >> 8));
        output.WriteByte((byte)value);
    }

    private static void WriteU24(Stream output, int value)
    {
        output.WriteByte((byte)(value >> 16));
        output.WriteByte((byte)(value >> 8));
        output.WriteByte((byte)value);
    }

    private static void AssertOutcomeCounter(
        SandboxNetworkCounts before, SandboxNetworkCounts counts, RelayReason reason)
    {
        Assert.Equal(reason switch
        {
            RelayReason.NotAllowed or RelayReason.IpLiteral or
                RelayReason.InvalidName => 1,
            _ => 0
        }, counts.NotAllowed - before.NotAllowed);
        Assert.Equal(reason == RelayReason.PortNotAllowed ? 1 : 0,
            counts.NotHttps - before.NotHttps);
        Assert.Equal(reason == RelayReason.NonPublicAddress ? 1 : 0,
            counts.NonPublicAddress - before.NonPublicAddress);
        Assert.Equal(reason is RelayReason.StreamLimit or RelayReason.ByteLimit ? 1 : 0,
            counts.OverLimit - before.OverLimit);
        Assert.Equal(reason is RelayReason.ResolveFailed or RelayReason.ConnectFailed ? 1 : 0,
            counts.ConnectFailed - before.ConnectFailed);
        Assert.Equal(0, counts.Connections - before.Connections);
    }

    private static string RepoFile(params string[] segments)
    {
        string relative = Path.Combine(segments);
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate))
                return candidate;
        }
        throw new DirectoryNotFoundException(relative);
    }

    private sealed class FakeEgressResolver : IEgressResolver
    {
        private readonly Queue<object> answers;
        public FakeEgressResolver(IEnumerable<IEnumerable<IPAddress>> answers) =>
            this.answers = new(answers.Cast<object>());
        public FakeEgressResolver(params IPAddress[] addresses) :
            this(new[] { (IEnumerable<IPAddress>)addresses })
        { }
        public FakeEgressResolver(Exception error) =>
            answers = new([error]);
        public int CallCount { get; private set; }
        public List<string> Hosts { get; } = [];
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken token)
        {
            CallCount++;
            Hosts.Add(host);
            object answer = answers.Count > 1 ? answers.Dequeue() : answers.Peek();
            if (answer is Exception exception)
                return Task.FromException<IReadOnlyList<IPAddress>>(exception);
            return Task.FromResult<IReadOnlyList<IPAddress>>(
                ((IEnumerable<IPAddress>)answer).ToArray());
        }
    }

    private sealed class GateEgressResolver(
        TaskCompletionSource<IReadOnlyList<IPAddress>> gate) : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken token) => gate.Task.WaitAsync(token);
    }

    private sealed class FakeEgressConnector(Exception? error = null) : IEgressConnector
    {
        private readonly Stream? stream;
        public FakeEgressConnector(Stream stream) :
            this((Exception?)null) => this.stream = stream;
        public List<IPEndPoint> Endpoints { get; } = [];
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token)
        {
            Endpoints.Add(endpoint);
            return error is null
                ? Task.FromResult(stream ?? new MemoryStream())
                : Task.FromException<Stream>(error);
        }
    }

    private sealed class AdvancingConnector(ManualTimeProvider clock) : IEgressConnector
    {
        public List<IPEndPoint> Endpoints { get; } = [];
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token)
        {
            Endpoints.Add(endpoint);
            if (Endpoints.Count == 1)
                clock.Advance(TimeSpan.FromSeconds(11));
            return Task.FromException<Stream>(new IOException("connect failure"));
        }
    }

    private sealed class QueueEgressConnector(params Stream[] streams) : IEgressConnector
    {
        private int next;
        public List<IPEndPoint> Endpoints { get; } = [];
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token)
        {
            Endpoints.Add(endpoint);
            return Task.FromResult(streams[next++]);
        }
    }

    private sealed class FakeLocalAddressSource(params IPAddress[] addresses) : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() => addresses;
    }

    private sealed class ThrowingLocalAddressSource : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() =>
            throw new IOException("local address failure");
    }

    private sealed class RecordingNetworkReporter : ISandboxNetworkReporter
    {
        public List<SandboxNetworkEvent> Events { get; } = [];
        public void Report(SandboxNetworkEvent networkEvent, int? errorCode) =>
            Events.Add(networkEvent);
    }

    private class RecordingDuplexStream(byte[]? input = null) : Stream
    {
        private readonly MemoryStream inputStream = new(input ?? []);
        public MemoryStream Written { get; } = new();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => Written.Length;
        public override long Position
        {
            get => Written.Position;
            set => throw new NotSupportedException();
        }
        public override int Read(byte[] buffer, int offset, int count) =>
            inputStream.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inputStream.ReadAsync(buffer, cancellationToken);
        public override void Write(byte[] buffer, int offset, int count) =>
            Written.Write(buffer, offset, count);
        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            Written.WriteAsync(buffer, cancellationToken);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class BlockingWriteStream : RecordingDuplexStream
    {
        private TaskCompletionSource? release;
        public TaskCompletionSource WriteStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockWrites() =>
            release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await base.WriteAsync(buffer, cancellationToken);
            if (release is not null)
            {
                WriteStarted.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
            }
        }
    }

    private sealed class ThrowingPumpWriteStream(byte[] input) : RecordingDuplexStream(input)
    {
        private int failNext;
        private readonly TaskCompletionSource release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource WriteStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FailureRaised { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void FailNextPumpWrite() => Volatile.Write(ref failNext, 1);
        public void ReleaseWrite() => release.TrySetResult();
        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await base.WriteAsync(buffer, cancellationToken);
            if (Interlocked.Exchange(ref failNext, 0) == 0)
                return;
            WriteStarted.TrySetResult();
            await release.Task;
            FailureRaised.TrySetResult();
            throw new IOException("destination write failed.");
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long timestamp;
        private DateTimeOffset utc = DateTimeOffset.UnixEpoch;
        public Action? OnTimestamp { get; set; }
        public override long GetTimestamp()
        {
            Action? callback = OnTimestamp;
            OnTimestamp = null;
            callback?.Invoke();
            return timestamp;
        }
        public override DateTimeOffset GetUtcNow() => utc;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => 1_000_000_000;
        public void Advance(TimeSpan amount)
        {
            timestamp += (long)amount.TotalNanoseconds;
            utc += amount;
        }
    }
}
