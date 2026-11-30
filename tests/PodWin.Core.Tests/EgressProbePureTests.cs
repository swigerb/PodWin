using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Qualification.EgressProbe;

namespace PodWin.Core.Tests;

public sealed class EgressProbePureTests
{
    [Fact]
    public void GuardRequiresEveryDisposableVmCondition()
    {
        string[] confirmed = ["P0", "--confirm-disposable-vm"];
        var identity = new ProbeVmIdentity(
            "Microsoft Corporation", "Virtual Machine",
            "Microsoft Corporation", "Virtual Machine", ProbeGuard.AzureAssetTag);
        Assert.True(ProbeGuard.Allows(confirmed, "1", 26300, Architecture.X64, identity));
        Assert.False(ProbeGuard.Allows(["P0"], "1", 26300, Architecture.X64, identity));
        Assert.False(ProbeGuard.Allows(confirmed, null, 26300, Architecture.X64, identity));
        Assert.False(ProbeGuard.Allows(confirmed, "true", 26300, Architecture.X64, identity));
        Assert.False(ProbeGuard.Allows(confirmed, "1", 26200, Architecture.X64, identity));
        Assert.False(ProbeGuard.Allows(confirmed, "1", 26300, Architecture.Arm64, identity));
        Assert.False(ProbeGuard.Allows(
            confirmed, "1", 26300, Architecture.X64,
            identity with { BiosManufacturer = "Other" }));
        Assert.False(ProbeGuard.Allows(
            confirmed, "1", 26300, Architecture.X64,
            identity with { BiosProduct = "Server" }));
        Assert.False(ProbeGuard.Allows(
            confirmed, "1", 26300, Architecture.X64,
            identity with { ComputerManufacturer = "Contoso" }));
        Assert.False(ProbeGuard.Allows(
            confirmed, "1", 26300, Architecture.X64,
            identity with { ComputerModel = "Physical PC" }));
        Assert.False(ProbeGuard.Allows(
            confirmed, "1", 26300, Architecture.X64,
            identity with { ChassisAssetTag = "not-azure" }));
        Assert.Equal(
            "EgressProbe refused: run only on a disposable qualification VM.",
            ProbeGuard.Refusal);
    }

    [Fact]
    public void PwrpDecoderHandlesSplitFramesAndEveryPrototypeFrame()
    {
        PwrpFrame[] frames =
        [
            PwrpFrameCodec.Hello(1, 0, 43210),
            PwrpFrameCodec.Open(1, 443, "example.test"),
            PwrpFrameCodec.OpenResult(1, 0),
            PwrpFrameCodec.Data(1, Enumerable.Range(0, 257).Select(value => (byte)value).ToArray()),
            PwrpFrameCodec.Window(1, 32_768),
            PwrpFrameCodec.Close(1)
        ];
        var decoder = new PwrpDecoder();
        var decoded = new List<PwrpFrame>();
        foreach (PwrpFrame frame in frames)
        {
            byte[] bytes = PwrpFrameCodec.Encode(frame);
            foreach (byte value in bytes)
                decoded.AddRange(decoder.Feed([value]));
        }

        Assert.Equal(frames.Length, decoded.Count);
        for (int index = 0; index < frames.Length; index++)
        {
            Assert.Equal(frames[index].Type, decoded[index].Type);
            Assert.Equal(frames[index].Stream, decoded[index].Stream);
            Assert.True(frames[index].Payload.Span.SequenceEqual(decoded[index].Payload.Span));
        }
        Assert.Equal((ushort)443, PwrpFrameCodec.DecodeOpen(frames[1].Payload.Span).Port);
        Assert.Equal("example.test", PwrpFrameCodec.DecodeOpen(frames[1].Payload.Span).Host);
        Assert.Equal(32_768u, PwrpFrameCodec.DecodeWindow(frames[4].Payload.Span));
    }

    [Fact]
    public void PwrpDecoderRejectsInvalidHeaderAndFixedLengths()
    {
        byte[] flags = PwrpFrameCodec.Encode(PwrpFrameCodec.Hello(1, 0, 43210));
        flags[1] = 1;
        Assert.Throws<PwrpProtocolException>(() => PwrpFrameCodec.Decode(flags));

        var truncatedHello = new PwrpFrame(PwrpFrameType.Hello, 0, new byte[9]);
        Assert.Throws<PwrpProtocolException>(() => PwrpFrameCodec.Encode(truncatedHello));
        var highStream = new PwrpFrame(PwrpFrameType.Data, 0x80000001, new byte[] { 1 });
        Assert.Throws<PwrpProtocolException>(() => PwrpFrameCodec.Encode(highStream));
        var connectionData = new PwrpFrame(PwrpFrameType.Data, 0, new byte[] { 1 });
        Assert.Throws<PwrpProtocolException>(() => PwrpFrameCodec.Encode(connectionData));
        var zeroWindow = new PwrpFrame(PwrpFrameType.Window, 1, new byte[4]);
        Assert.Throws<PwrpProtocolException>(() => PwrpFrameCodec.Encode(zeroWindow));
        var badOpen = new PwrpFrame(PwrpFrameType.Open, 1, new byte[4]);
        Assert.Throws<PwrpProtocolException>(() => PwrpFrameCodec.Encode(badOpen));
    }

    [Fact]
    public async Task AdapterCReassemblesA16KiBFrameAcrossShortReads()
    {
        PwrpFrame expected = PwrpFrameCodec.Data(
            7,
            Enumerable.Range(0, PwrpFrameCodec.MaximumPayloadLength)
                .Select(value => (byte)value)
                .ToArray());
        byte[] encoded = PwrpFrameCodec.Encode(expected);
        var input = new FakeChunkedInputStream(encoded, [1, 3, 2, 7, 5]);
        PwrpFrameReadObservation? observation = null;

        PwrpFrame actual = await PwrpExactFrameReader.ReadAsync(
            input.ReadAsync, CancellationToken.None,
            value => observation = value);

        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(expected.Stream, actual.Stream);
        Assert.True(expected.Payload.Span.SequenceEqual(actual.Payload.Span));
        Assert.NotNull(observation);
        Assert.True(observation.Value.ReadCount > 2);
        Assert.Equal(1, observation.Value.SmallestChunkBytes);
        Assert.Equal(encoded.Length, input.BytesReturned);
    }

    [Theory]
    [InlineData("eof-in-header", 7)]
    [InlineData("eof-in-payload", 20)]
    public async Task AdapterCLabelsZeroByteEofByFramePart(string label, int byteCount)
    {
        PwrpFrame frame = PwrpFrameCodec.Data(7, new byte[16]);
        byte[] encoded = PwrpFrameCodec.Encode(frame);
        var input = new FakeChunkedInputStream(encoded[..byteCount], [1, 3, 2]);

        PwrpEndOfStreamException exception =
            await Assert.ThrowsAsync<PwrpEndOfStreamException>(() =>
            PwrpExactFrameReader.ReadAsync(
                input.ReadAsync, CancellationToken.None));

        Assert.Equal(label, exception.Label);
        Assert.Equal(label, exception.Message);
        Assert.Equal(1, input.ZeroReadCount);
    }

    [Fact]
    public async Task AdapterCStderrDrainEndsOnlyAfterAZeroByteRead()
    {
        byte[] bytes = Enumerable.Range(0, 5000).Select(value => (byte)value).ToArray();
        var input = new FakeChunkedInputStream(bytes, [1, 7, 3, 19, 31]);

        bool ended = await PwrpExactReadLoop.DrainUntilEofAsync(
            input.ReadAsync, 1024, CancellationToken.None);

        Assert.True(ended);
        Assert.Equal(bytes.Length, input.BytesReturned);
        Assert.Equal(1, input.ZeroReadCount);
    }

    [Fact]
    public async Task StderrDrainReadHasNoIdleTimeout()
    {
        var release = new TaskCompletionSource<int>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int> pending = PwrpExactReadLoop.ReadStderrAsync(
            async (_, token) =>
            {
                await release.Task.WaitAsync(token).ConfigureAwait(false);
                return 0;
            },
            new byte[1],
            CancellationToken.None);

        await Task.Delay(50);
        Assert.False(pending.IsCompleted);
        release.TrySetResult(0);
        Assert.Equal(0, await pending);
    }

    [Fact]
    public async Task P2FramedControlReassembles64Times16KiB()
    {
        byte[][] frames = Enumerable.Range(0, 64)
            .Select(index => PwrpFrameCodec.Encode(PwrpFrameCodec.Data(
                (uint)(index + 1),
                Enumerable.Repeat((byte)index, 16_384).ToArray())))
            .ToArray();
        byte[] encoded = frames.SelectMany(frame => frame).ToArray();
        var input = new FakeChunkedInputStream(encoded, [1, 4093, 17, 8191]);
        var readCounts = new List<int>();
        for (int index = 0; index < frames.Length; index++)
        {
            PwrpFrame frame = await PwrpExactFrameReader.ReadAsync(
                input.ReadAsync,
                CancellationToken.None,
                observation => readCounts.Add(observation.ReadCount));
            Assert.True(PwrpFrameCodec.Encode(frame).AsSpan().SequenceEqual(frames[index]));
        }

        Assert.Equal(64, readCounts.Count);
        Assert.All(readCounts, count => Assert.True(count >= 2));
        Assert.Equal(encoded.Length, input.BytesReturned);
        Assert.Equal(0, input.ZeroReadCount);
    }

    [Fact]
    public void EvidenceSanitizerRemovesUserMachineAndProfileFromJson()
    {
        const string user = "Ada";
        const string machine = "QualVM";
        const string profile = @"C:\" + @"Users\Ada";
        string json = JsonSerializer.Serialize(new
        {
            message = $"run on {machine} by {user} at {profile}\\work",
            path = @"C:\" + @"Users\other-profile\work",
            step = "P2"
        });

        string sanitized = EvidenceSanitizer.Sanitize(json, user, machine, profile);
        JsonDocument.Parse(sanitized);
        Assert.DoesNotContain(user, sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(machine, sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(profile, sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("other-profile", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"step\":\"P2\"", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void ProbeRunRecordsRoundTripWithWebJsonOptions()
    {
        var run = new ProbeRunRecord(
            "podwinq550-01020304", "01020304",
            @"C:\podwin-q550\01020304", "created");
        var crash = new ProbeCrashRecord(
            "podwinq550-01020304", "01020304",
            @"C:\podwin-q550\01020304", "container", "podwin-q550-marker", 42);

        string writtenRun = JsonSerializer.Serialize(run, ProbeJson.Options);
        string writtenCrash = JsonSerializer.Serialize(crash, ProbeJson.Options);
        ProbeRunRecord? readRun = JsonSerializer.Deserialize<ProbeRunRecord>(
            writtenRun, ProbeJson.Options);
        ProbeCrashRecord? readCrash = JsonSerializer.Deserialize<ProbeCrashRecord>(
            writtenCrash, ProbeJson.Options);

        Assert.Equal(run, readRun);
        Assert.Equal(crash, readCrash);
        Assert.Contains("\"sessionName\"", writtenRun, StringComparison.Ordinal);
        Assert.Contains("\"helperMarker\"", writtenCrash, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0100A8C0", "192.168.0.1")]
    [InlineData("010011AC", "172.17.0.1")]
    public void LinuxRouteGatewayUsesLittleEndianByteOrder(string encoded, string expected)
    {
        Assert.True(ProbeNetwork.TryDecodeLittleEndianIpv4(encoded, out string? address));
        Assert.Equal(expected, address);
        Assert.Equal(
            expected,
            ProbeNetwork.DecodeDefaultGateway(
                $"Iface\tDestination\tGateway\neth0\t00000000\t{encoded}\t0003\n"));
    }

    [Fact]
    public void IsolationAttemptClassificationDistinguishesRefusalFromIsolation()
    {
        Assert.Equal(
            ProbeAttemptClassification.Isolated,
            ProbeNetwork.ClassifyIsolationAttempt(
                1, false, "bash: connect: Network is unreachable").Classification);
        Assert.Equal(
            "timeout",
            ProbeNetwork.ClassifyIsolationAttempt(124, false, string.Empty).Reason);
        Assert.Equal(
            "not-found",
            ProbeNetwork.ClassifyIsolationAttempt(2, false, string.Empty, dns: true).Reason);
        Assert.Equal(
            "not-permitted",
            ProbeNetwork.ClassifyIsolationAttempt(
                1, false, "PermissionError: [Errno 1] Operation not permitted",
                rawIcmp: true).Reason);
        Assert.Equal(
            ProbeAttemptClassification.Egress,
            ProbeNetwork.ClassifyIsolationAttempt(
                1, false, "bash: connect: Connection refused").Classification);
        Assert.Equal(
            ProbeAttemptClassification.Egress,
            ProbeNetwork.ClassifyIsolationAttempt(0, false, string.Empty).Classification);
        Assert.Equal(
            ProbeAttemptClassification.Egress,
            ProbeNetwork.ClassifyIsolationAttempt(0, true, string.Empty).Classification);
        Assert.Equal(
            ProbeAttemptClassification.Inconclusive,
            ProbeNetwork.ClassifyIsolationAttempt(
                1, true, "connect: Network is unreachable").Classification);
        Assert.Equal(
            ProbeAttemptClassification.Inconclusive,
            ProbeNetwork.ClassifyIsolationAttempt(127, false, "bash: not found").Classification);
    }

    [Fact]
    public void SdkEvidenceUsesTheReferencedPackageInsteadOfTheProbeAssembly()
    {
        const string dependencies = """
            {
              "libraries": {
                "EgressProbe/1.0.0": { "type": "project" },
                "Microsoft.WSL.Containers/3.0.3": { "type": "package" }
              }
            }
            """;

        Assert.Equal("3.0.3", ProbeSdkVersion.FromDependenciesJson(dependencies));
        Assert.Equal(
            "unavailable",
            ProbeSdkVersion.FromDependenciesJson(
                """{"libraries":{"EgressProbe/1.0.0":{"type":"project"}}}"""));
    }

    [Fact]
    public void P7InjectionOnlyTreatsItsRuntimeRefusalSentinelAsImpossible()
    {
        Assert.Equal(
            ProbeFdInjectionResult.Succeeded,
            ProbeDecisions.ClassifyFdInjection(0, timedOut: false));
        Assert.Equal(
            ProbeFdInjectionResult.Refused,
            ProbeDecisions.ClassifyFdInjection(
                ProbeDecisions.FdInjectionRefusalExitCode, timedOut: false));
        Assert.Equal(
            ProbeFdInjectionResult.Inconclusive,
            ProbeDecisions.ClassifyFdInjection(255, timedOut: false));
        Assert.Equal(
            ProbeFdInjectionResult.Inconclusive,
            ProbeDecisions.ClassifyFdInjection(127, timedOut: false));
        Assert.Equal(
            ProbeFdInjectionResult.Inconclusive,
            ProbeDecisions.ClassifyFdInjection(
                ProbeDecisions.FdInjectionRefusalExitCode, timedOut: true));

        Assert.True(ProbeDecisions.P7InterferencePassed(
            true, true, ProbeFdInjectionResult.Refused, false, 0, true));
        Assert.True(ProbeDecisions.P7InterferencePassed(
            true, true, ProbeFdInjectionResult.Succeeded, true, 0, true));
        Assert.False(ProbeDecisions.P7InterferencePassed(
            true, true, ProbeFdInjectionResult.Succeeded, false, 0, true));
        Assert.False(ProbeDecisions.P7InterferencePassed(
            true, true, ProbeFdInjectionResult.Inconclusive, true, 0, true));
    }

    [Fact]
    public void P7InjectionCommandsTargetTheRelayFileDescriptor()
    {
        const string fdPath = "/proc/42/fd/1";
        Assert.Equal(
            [
                "python3", "-I", "-S", "-c",
                "import sys\ntry:\n f=open('/proc/42/fd/1','wb',buffering=0)\n"
                + "except OSError:\n sys.exit(73)\ntry:\n f.write(b'BADFRAME!')\n"
                + "except OSError:\n sys.exit(73)\nf.close()"
            ],
            ProbeDecisions.P7FdInjectionCommand("python", fdPath));
        Assert.Equal(
            [
                "perl", "-e",
                "open(my $f,'>','/proc/42/fd/1') or do { "
                + "warn \"injection open refused\\n\";exit 73 };"
                + "binmode($f) or die \"injection binmode failed: $!\\n\";"
                + "print {$f} 'BADFRAME!' or do { warn \"injection write refused\\n\";exit 73 };"
                + "close($f) or die \"injection close failed: $!\\n\""
            ],
            ProbeDecisions.P7FdInjectionCommand("perl", fdPath));
    }

    [Fact]
    public void P5HelperLookupOnlyReportsDefiniteAbsenceAsDead()
    {
        Assert.True(ProbeDecisions.ClassifyHelperAlive(
            0, pidFound: true, timedOut: false));
        Assert.Null(ProbeDecisions.ClassifyHelperAlive(
            0, pidFound: false, timedOut: false));
        Assert.False(ProbeDecisions.ClassifyHelperAlive(
            1, pidFound: false, timedOut: false));
        Assert.Null(ProbeDecisions.ClassifyHelperAlive(
            2, pidFound: false, timedOut: false));
        Assert.Null(ProbeDecisions.ClassifyHelperAlive(
            127, pidFound: false, timedOut: false));
        Assert.Null(ProbeDecisions.ClassifyHelperAlive(
            0, pidFound: true, timedOut: true));
    }

    [Fact]
    public void PidFileParserAndResolutionDecisionAreUnambiguous()
    {
        Assert.True(ProbeDecisions.TryParsePidFileOutput("42\n", out uint pid));
        Assert.Equal(42u, pid);
        Assert.False(ProbeDecisions.TryParsePidFileOutput(string.Empty, out _));
        Assert.False(ProbeDecisions.TryParsePidFileOutput("42\n43\n", out _));
        Assert.False(ProbeDecisions.TryParsePidFileOutput("4294967296", out _));

        InContainerPidResolution found =
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 0, timedOut: false, outputTruncated: false, "42\n");
        Assert.True(found.Found);
        Assert.Equal(42u, found.Pid);
        Assert.Null(found.Failure);

        Assert.Equal(
            "pidfile-missing",
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 1, timedOut: false, outputTruncated: false, string.Empty).Failure);
        Assert.Equal(
            "ambiguous",
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 2, timedOut: false, outputTruncated: false, "42\n43\n").Failure);
        Assert.Equal(
            "ambiguous",
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 0, timedOut: false, outputTruncated: false, "not-a-pid").Failure);
        Assert.Equal(
            "exec-failed",
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 127, timedOut: false, outputTruncated: false, string.Empty).Failure);
        Assert.Equal(
            "exec-failed",
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 0, timedOut: true, outputTruncated: false, "42\n").Failure);
        Assert.Equal(
            "exec-failed",
            ProbeDecisions.ClassifyInContainerPidResolution(
                exitCode: 0, timedOut: false, outputTruncated: true, "42\n").Failure);
    }

    [Fact]
    public void P5RequiresAnObservedLifetimeEventAndSurfacesListenerFailuresFirst()
    {
        Assert.False(ProbeDecisions.P5LifetimeSettled(
            ProbePendingSettlement.NotMeasured,
            exitedEventFired: true,
            terminatedEventFired: false));
        Assert.False(ProbeDecisions.P5LifetimeSettled(
            ProbePendingSettlement.NotSettled,
            exitedEventFired: true,
            terminatedEventFired: false));
        Assert.False(ProbeDecisions.P5LifetimeSettled(
            ProbePendingSettlement.Settled,
            exitedEventFired: false,
            terminatedEventFired: false));
        Assert.True(ProbeDecisions.P5LifetimeSettled(
            ProbePendingSettlement.Settled,
            exitedEventFired: true,
            terminatedEventFired: false));
        Assert.True(ProbeDecisions.P5LifetimeSettled(
            ProbePendingSettlement.Settled,
            exitedEventFired: false,
            terminatedEventFired: true));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P5Result(
                listenerAdded: true,
                listenersMeasured: false,
                orphanMeasured: false,
                lifetimeMeasured: false,
                lifetimeSettled: false,
                orphanFree: false));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P5Result(
                listenerAdded: false,
                listenersMeasured: false,
                orphanMeasured: true,
                lifetimeMeasured: true,
                lifetimeSettled: true,
                orphanFree: true));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P5Result(
                listenerAdded: false,
                listenersMeasured: true,
                orphanMeasured: false,
                lifetimeMeasured: true,
                lifetimeSettled: true,
                orphanFree: true));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P5Result(
                listenerAdded: false,
                listenersMeasured: true,
                orphanMeasured: true,
                lifetimeMeasured: false,
                lifetimeSettled: true,
                orphanFree: true));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P5Result(
                listenerAdded: false,
                listenersMeasured: true,
                orphanMeasured: true,
                lifetimeMeasured: true,
                lifetimeSettled: false,
                orphanFree: true));
        Assert.Equal(
            "PASS",
            ProbeDecisions.P5Result(
                listenerAdded: false,
                listenersMeasured: true,
                orphanMeasured: true,
                lifetimeMeasured: true,
                lifetimeSettled: true,
                orphanFree: true));
    }

    [Fact]
    public void PendingOperationsSettleOnlyAfterAProvenPendingTrigger()
    {
        Assert.Equal(
            ProbePendingSettlement.NotMeasured,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: false, settledAfterTrigger: true));
        Assert.Equal(
            ProbePendingSettlement.NotMeasured,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: false, settledAfterTrigger: false));
        Assert.Equal(
            ProbePendingSettlement.NotSettled,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: true, settledAfterTrigger: false));
        Assert.Equal(
            ProbePendingSettlement.Settled,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: true, settledAfterTrigger: true));
        Assert.Equal(
            ProbePendingSettlement.NotMeasured,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: true,
                settledAfterTrigger: true,
                settlementHResult: ProbeDecisions.UnsupportedReadHResult));
        Assert.Equal(
            ProbePendingSettlement.NotMeasured,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: false,
                settledAfterTrigger: true,
                settlementHResult: ProbeDecisions.UnsupportedReadHResult));
        Assert.Equal(
            ProbePendingSettlement.Settled,
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger: true,
                settledAfterTrigger: true,
                settlementHResult: -2146233088));
    }

    [Fact]
    public void AdapterAggregationIncludesTheThirdAdapter()
    {
        var onePassing = new Dictionary<string, string>
        {
            ["A"] = "FAIL",
            ["B"] = "INCONCLUSIVE",
            ["C"] = "PASS"
        };
        var allFailing = new Dictionary<string, string>
        {
            ["A"] = "FAIL",
            ["B"] = "FAIL",
            ["C"] = "FAIL"
        };
        Assert.Equal(
            "PASS",
            ProbeDecisions.AggregateAdapterResults(
                3, onePassing.Values));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.AggregateAdapterResults(
                3, allFailing.Values));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.AggregateAdapterResults(
                3, ["FAIL", "INCONCLUSIVE", "FAIL"]));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.AggregateAdapterResults(
                3, ["FAIL", "FAIL"]));
        Assert.Equal(
            "PASS",
            ProbeDecisions.AggregateRequiredResults(["PASS", "PASS"]));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.AggregateRequiredResults(["PASS", "FAIL"]));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.AggregateRequiredResults(["PASS", "INCONCLUSIVE"]));
    }

    [Fact]
    public void P9AdapterVerdictDistinguishesRelayTrafficFromInfrastructureFailures()
    {
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.RelayStartup,
                relayInFlightAtFirstExec: false,
                relayInFlightAtLastExec: false,
                clientTimedOut: false, relayPassed: false));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.ExecInfrastructure,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: false, relayPassed: false));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.RelayTraffic,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: false, relayPassed: true));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.RelayTraffic,
                relayInFlightAtFirstExec: false,
                relayInFlightAtLastExec: false,
                clientTimedOut: true, relayPassed: false));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.None,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: false, relayPassed: true));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.None,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: true, relayPassed: true));
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.None,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: false, relayPassed: false));
        Assert.Equal(
            "PASS",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.None,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: true,
                clientTimedOut: false, relayPassed: true));
    }

    [Fact]
    public void D7RelayExchangeEndsAfterBothClosesWithoutWaitingForClientExit()
    {
        Assert.True(ProbeDecisions.ShouldReadRelayFrame(
            relayClosed: false, hostClosed: false, clientCompleted: true));
        Assert.True(ProbeDecisions.ShouldReadRelayFrame(
            relayClosed: true, hostClosed: false, clientCompleted: true));
        Assert.False(ProbeDecisions.ShouldReadRelayFrame(
            relayClosed: true, hostClosed: true, clientCompleted: false));
    }

    [Fact]
    public void D8RelayHashEvidenceIsRecordedOnlyAfterARealComparison()
    {
        var unmeasured = new Dictionary<string, object?>();
        Assert.False(ProbeDecisions.TryRecordRelayHash(
            unmeasured, clientHash: null, brokerHash: "abc"));
        Assert.DoesNotContain("relay-hash-equal", unmeasured);

        var measured = new Dictionary<string, object?>();
        Assert.True(ProbeDecisions.TryRecordRelayHash(
            measured, clientHash: "abc", brokerHash: "abc"));
        Assert.True(Equals(measured["relay-hash-equal"], true));
        Assert.True(ProbeDecisions.TryRecordRelayHash(
            measured, clientHash: "abc", brokerHash: "def"));
        Assert.False(Equals(measured["relay-hash-equal"], true));
    }

    [Fact]
    public void D9InContainerSignalsUseThePosixShellBuiltin()
    {
        Assert.Equal(
            ["sh", "-c", "kill -9 \"$1\"", "sh", "42"],
            ProbeDecisions.InContainerSignalCommand(42, 9));
        Assert.Equal(
            ["sh", "-c", "kill -6 \"$1\"", "sh", "43"],
            ProbeDecisions.InContainerSignalCommand(43, 6));

        string[] group = ProbeDecisions.InContainerSignalGroupCommand(
            "python3", 15);
        Assert.Equal("sh", group[0]);
        Assert.Equal("-c", group[1]);
        Assert.Contains("kill -15 \"$pid\"", group[2], StringComparison.Ordinal);
        Assert.DoesNotContain('\r', group[2]);
        Assert.Equal(["sh", "python3"], group[3..]);
    }

    [Fact]
    public void D10P4StdinDisposalUsesAdapterC()
    {
        Assert.Equal(
            StreamAdapter.Exact,
            ProbeDecisions.P4StdinDisposeAdapter());
    }

    [Fact]
    public void P9TrafficFailureAfterFirstExecFailsWithoutLastExecOverlap()
    {
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.RelayTraffic,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: false,
                relayPassed: false));
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.RelayTraffic,
                relayInFlightAtFirstExec: false,
                relayInFlightAtLastExec: false,
                clientTimedOut: false,
                relayPassed: false));
    }

    [Fact]
    public void EvidenceSanitizerSanitizesPropertyNamesAndPrivateEndpoints()
    {
        var input = new JsonObject
        {
            ["QualVM-192.168.1.20:443:1234"] = "Ada 10.0.0.5:3389:4321",
            ["private-ipv6"] = "fd00::42 fe80::1",
            ["public"] = "1.1.1.1 2606:4700:4700::1111"
        };

        string sanitized = EvidenceSanitizer.Sanitize(
            input.ToJsonString(), "Ada", "QualVM", @"C:\" + @"Users\Ada");

        Assert.DoesNotContain("Ada", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("QualVM", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("192.168.1.20", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("10.0.0.5", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("fd00::42", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("fe80::1", sanitized, StringComparison.Ordinal);
        Assert.Contains("1.1.1.1", sanitized, StringComparison.Ordinal);
        Assert.Contains("2606:4700:4700::1111", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain(":443:1234", sanitized, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(sanitized);
        Assert.Contains(
            document.RootElement.EnumerateObject(),
            property => property.Name.Contains("<listener>", StringComparison.Ordinal));
    }

    [Fact]
    public void ListenerDiffRecordsCountsAndPortsWithoutAddresses()
    {
        var before = new ProbeListenerSnapshot(
            true,
            [
                new("loopback", 8123),
                new("other", 9000)
            ]);
        var after = new ProbeListenerSnapshot(
            true,
            [
                new("loopback", 8123),
                new("other", 9000),
                new("any", 9443),
                new("loopback", 9443)
            ]);

        ProbeListenerDiff diff = ProbeListeners.Diff(before, after);

        Assert.Equal(2, diff.EndpointCountDelta);
        Assert.Equal(2, diff.AddedEndpointCount);
        Assert.Equal([9443], diff.NewPorts);
        Assert.DoesNotContain(diff.NewPorts, port => port is 9000 or 8123);
    }

    [Fact]
    public void InContainerCommandScriptsAreLfOnlyAtDispatch()
    {
        const string script = "first\r\nsecond\rthird\nfourth";
        foreach (IReadOnlyList<string> command in new IReadOnlyList<string>[]
                 {
                     ["bash", "-c", script],
                     ["python3", "-I", "-S", "-c", script],
                     ["perl", "-e", script],
                     ["timeout", "5", "bash", "-c", script]
                 })
        {
            IReadOnlyList<string> normalized =
                ProbeDecisions.NormalizeInContainerCommand(command);
            string dispatched = normalized[command.Count - 1];
            Assert.DoesNotContain('\r', dispatched);
            Assert.Equal("first\nsecond\nthird\nfourth", dispatched);
        }
    }

    [Fact]
    public async Task P4GuardKeepsEarlierCaseEvidenceWhenTheNextCaseThrows()
    {
        var cases = new Dictionary<string, object?>();
        await ProbeDecisions.AddGuardedCaseAsync(
            cases,
            "normal",
            () => Task.FromResult(new Dictionary<string, object?>
            {
                ["measured"] = true,
                ["exited"] = true
            }),
            _ => new() { ["measured"] = false });
        await ProbeDecisions.AddGuardedCaseAsync(
            cases,
            "signal-support",
            () => throw new IOException("forced"),
            _ => new() { ["measured"] = false, ["guarded"] = true });

        Assert.True(
            Equals(((Dictionary<string, object?>)cases["normal"]!)["exited"], true));
        Assert.True(
            Equals(((Dictionary<string, object?>)cases["signal-support"]!)["guarded"], true));
    }

    [Fact]
    public void P5AddedListenerFailsAndSelfComparisonIsUnmeasured()
    {
        var baseline = new ProbeListenerSnapshot(
            true, [new("loopback", 8123), new("any", 9000)]);
        var after = new ProbeListenerSnapshot(
            true, [new("loopback", 8123), new("any", 9000), new("any", 9443)]);
        ProbeListenerDiff added = ProbeListeners.Diff(baseline, after);
        ProbeListenerDiff self = ProbeListeners.Diff(baseline, baseline);

        Assert.True(added.Measured);
        Assert.Equal(1, added.AddedEndpointCount);
        Assert.Equal(
            "FAIL",
            ProbeDecisions.P5Result(
                listenerAdded: added.AddedEndpointCount > 0,
                listenersMeasured: added.Measured,
                orphanMeasured: true,
                lifetimeMeasured: true,
                lifetimeSettled: true,
                orphanFree: true));
        Assert.False(self.Measured);
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P5Result(
                listenerAdded: false,
                listenersMeasured: self.Measured,
                orphanMeasured: true,
                lifetimeMeasured: true,
                lifetimeSettled: true,
                orphanFree: true));
    }

    [Fact]
    public void P3AggregationPassesWhenOnlyAdapterCWasMeasured()
    {
        Assert.Equal(
            "PASS",
            ProbeDecisions.P3Result(
            [
                new(Measured: false, Passed: false, Severe: false),
                new(Measured: false, Passed: false, Severe: false),
                new(Measured: true, Passed: true, Severe: false)
            ]));
    }

    [Fact]
    public void P2ControlFailureIsInconclusiveInsteadOfFail()
    {
        Assert.Equal("INCONCLUSIVE", ProbeDecisions.P2Result(true, false));
        Assert.Equal("FAIL", ProbeDecisions.P2Result(false, true));
        Assert.Equal("PASS", ProbeDecisions.P2Result(true, true));
    }

    [Fact]
    public void P4ExitVerdictExcludesSignalSupportAndRecordsBothExitPhases()
    {
        Dictionary<string, object?> signal =
            ProbeDecisions.P4SignalSupportEvidence(
                supported: false,
                exitedAfterSignal: false,
                exitCodeAfterSignal: null,
                exitedAfterTeardown: true,
                exitCodeAfterTeardown: 137);
        var cases = new Dictionary<string, object?>
        {
            ["normal"] = new Dictionary<string, object?>
            {
                ["measured"] = true,
                ["exited"] = true
            },
            ["signal-support"] = signal,
            ["in-container-kill"] = new Dictionary<string, object?>
            {
                ["measured"] = true,
                ["exited"] = true
            },
            ["abort"] = new Dictionary<string, object?>
            {
                ["measured"] = true,
                ["exited"] = true
            }
        };

        Assert.True(ProbeDecisions.P4ExitEventsFired(cases));
        Assert.True(ProbeDecisions.P4ExitEventsMeasured(cases));
        Assert.False(Equals(signal["exited-after-signal"], true));
        Assert.True(Equals(signal["exited-after-teardown"], true));
        Assert.Equal(137, signal["exit-code-after-teardown"]);
    }

    [Fact]
    public async Task P4ProcessDisposeKeepsStdinOpenUntilAfterAliveCheck()
    {
        var actions = new List<string>();

        await ProbeDecisions.RunP4ProcessDisposeSequenceAsync(
            () => actions.Add("process-dispose"),
            () =>
            {
                actions.Add("alive-check");
                return Task.CompletedTask;
            },
            () => actions.Add("stdin-dispose"));

        Assert.Equal(
            ["process-dispose", "alive-check", "stdin-dispose"],
            actions);
    }

    [Fact]
    public void RelayReadCountsAreSummarizedToBoundEvidenceSize()
    {
        IReadOnlyDictionary<string, int> summary =
            ProbeDecisions.SummarizeReadCounts([3, 1, 2, 3, 9]);

        Assert.Equal(5, summary["count"]);
        Assert.Equal(1, summary["minimum"]);
        Assert.Equal(9, summary["maximum"]);
        Assert.Equal(3, summary.Count);
    }

    [Theory]
    [InlineData(true, 0, false, "available")]
    [InlineData(true, 126, false, "no-interpreter")]
    [InlineData(true, 127, false, "no-interpreter")]
    [InlineData(true, 1, false, "failed")]
    [InlineData(false, -1, false, "inconclusive")]
    [InlineData(true, 126, true, "inconclusive")]
    public void P7ClassifiesInterpreterAvailability(
        bool started, int exitCode, bool timedOut, string expected)
    {
        Assert.Equal(
            expected,
            ProbeDecisions.P7InterpreterResult(started, exitCode, timedOut));
    }

    [Fact]
    public void P9WithoutRelayOverlapIsInconclusive()
    {
        Assert.Equal(
            "INCONCLUSIVE",
            ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.None,
                relayInFlightAtFirstExec: true,
                relayInFlightAtLastExec: false,
                clientTimedOut: false,
                relayPassed: true));
    }

    private sealed class FakeChunkedInputStream(byte[] source, int[] chunks)
    {
        private int offset;
        private int chunk;

        public int BytesReturned { get; private set; }
        public int ZeroReadCount { get; private set; }

        public Task<int> ReadAsync(Memory<byte> destination, CancellationToken _)
        {
            if (offset == source.Length)
            {
                ZeroReadCount++;
                return Task.FromResult(0);
            }
            int requested = chunks[chunk++ % chunks.Length];
            int maximum = Math.Max(1, destination.Length - 1);
            int count = Math.Min(maximum, Math.Min(requested, source.Length - offset));
            source.AsMemory(offset, count).CopyTo(destination);
            offset += count;
            BytesReturned += count;
            return Task.FromResult(count);
        }
    }
}
