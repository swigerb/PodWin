using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.WSL.Containers;
using Windows.Storage.Streams;

namespace PodWin.Qualification.EgressProbe;

internal sealed partial class ProbeSteps
{
    internal static readonly string[] QualificationImages =
    [
        "ubuntu:24.04",
        "debian:bookworm-slim",
        "python:3.12-slim",
        "node:22-slim",
        "alpine:3.20",
        "mcr.microsoft.com/devcontainers/base:ubuntu"
    ];

    public static async Task<ProbeStepOutcome> RunAsync(
        string step, string? image, CancellationToken token)
    {
        Func<string?, CancellationToken, Task<ProbeStepOutcome>> action = step.ToUpperInvariant() switch
        {
            "P0" => P0Async,
            "P1" => P1Async,
            "P2" => P2Async,
            "P3" => P3Async,
            "P4" => P4Async,
            "P5-RECOVERY" => P5RecoveryAsync,
            "P5" => P5Async,
            "P6" => P6Async,
            "P7" => P7Async,
            "P8" => P8Async,
            "P9" => P9Async,
            "P10" => P10Async,
            _ => throw new ArgumentException($"Unknown probe step '{step}'.", nameof(step))
        };
        try
        {
            return await action(image, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var measurements = new Dictionary<string, object?>();
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, null).ConfigureAwait(false);
        }
    }

    private static async Task<ProbeStepOutcome> P0Async(string? image, CancellationToken token)
    {
        string step = "P0";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string[] images = image is null ? QualificationImages : [image];
            foreach (string reference in images)
            {
                await session.PullImageAsync(reference, token).ConfigureAwait(false);
            }
            digests = session.ImageDigests();
            var native = WslcService.GetVersion();
            HostCommandResult inventory = await HostProbe.ReadSessionInventoryAsync(token).ConfigureAwait(false);
            string clientVersion = "unavailable";
            if (inventory.ExitCode == 0 && !inventory.TimedOut)
            {
                using JsonDocument document = JsonDocument.Parse(inventory.StandardOutput);
                if (document.RootElement.TryGetProperty("Client", out JsonElement client) &&
                    client.TryGetProperty("Version", out JsonElement version))
                    clientVersion = version.GetString() ?? "unavailable";
            }
            measurements["os-build"] = Environment.OSVersion.Version.Build;
            measurements["os-architecture"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString();
            measurements["wslc-sdk-runtime"] = $"{native.Major}.{native.Minor}.{native.Revision}";
            measurements["wslc-client"] = clientVersion;
            measurements["sdk-package"] = ProbeEvidenceWriter.SdkVersion();
            measurements["sdk-assembly"] = ProbeEvidenceWriter.SdkAssemblyVersion();
            measurements["vm-sku-source"] = "operator-runbook";
            measurements["images-pulled"] = images.Length;
            bool recorded = Environment.OSVersion.Version.Build == 26300 &&
                !string.Equals(
                    measurements["sdk-package"]?.ToString(),
                    "unavailable",
                    StringComparison.Ordinal) &&
                images.All(reference => digests.Keys.Any(key =>
                    key.Contains(reference, StringComparison.OrdinalIgnoreCase)));
            return await CompleteAsync(step, recorded ? "PASS" : "INCONCLUSIVE", measurements, digests)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<ProbeStepOutcome> P1Async(string? image, CancellationToken token)
    {
        string step = "P1";
        var measurements = new Dictionary<string, object?>();
        var digestByImage = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string[] images = image is null ? ["ubuntu:24.04", "python:3.12-slim"] : [image];
            foreach (string reference in images)
                await session.PullImageAsync(reference, token).ConfigureAwait(false);
            var allDigests = session.ImageDigests();
            foreach (string reference in images)
                if (FindImageDigest(allDigests, reference) is { } digest)
                    digestByImage[reference] = digest;

            using Container control = session.CreateContainer(images[0], ContainerNetworkingMode.Bridged);
            try
            {
                var controlGateway = await ContainerGatewayAsync(control, token).ConfigureAwait(false);
                string? hostLan = HostProbe.FirstLanIpv4();
                List<Dictionary<string, object?>> cases = [];
                foreach (string reference in images)
                {
                    using Container none = session.CreateContainer(reference, ContainerNetworkingMode.None);
                    try
                    {
                        cases.Add(await RunIsolationCaseAsync(reference, none, controlGateway, hostLan, false, token)
                            .ConfigureAwait(false));
                    }
                    finally
                    {
                        DeleteContainer(none);
                    }
                }
                cases.Add(await RunIsolationCaseAsync(
                    $"{images[0]}-bridged-control", control, controlGateway, hostLan, true, token)
                    .ConfigureAwait(false));
                measurements["cases"] = cases;
                var noneCases = cases.Where(item => Equals(item["control"], false)).ToArray();
                bool noneFailed = noneCases.Any(IsNoneFailed);
                bool noneMeasured = noneCases.All(IsIsolationCaseMeasured);
                bool controlPass = IsControlPass(cases.Single(item => Equals(item["control"], true)));
                string result = noneFailed ? "FAIL" : !noneMeasured ? "INCONCLUSIVE" :
                    controlPass ? "PASS" : "INCONCLUSIVE";
                return await CompleteAsync(step, result, measurements, digestByImage).ConfigureAwait(false);
            }
            finally
            {
                DeleteContainer(control);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digestByImage).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> RunIsolationCaseAsync(
        string image, Container container, string? gateway, string? hostLan, bool control,
        CancellationToken token)
    {
        var files = new Dictionary<string, object?>(StringComparer.Ordinal);
        var fileOutput = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in new[]
                 {
                     "/proc/net/dev",
                     "/proc/net/route",
                     "/proc/net/ipv6_route",
                     "/etc/resolv.conf"
                 })
        {
            EventProcessResult result = await RunEventAsync(container, ["cat", path], token)
                .ConfigureAwait(false);
            files[path] = new Dictionary<string, object?>
            {
                ["available"] = !result.TimedOut && result.ExitCode == 0 && !result.StandardOutputTruncated,
                ["exit-code"] = result.ExitCode,
                ["timed-out"] = result.TimedOut
            };
            fileOutput[path] = Encoding.UTF8.GetString(result.StandardOutput);
        }

        string[] links = fileOutput["/proc/net/dev"].Split('\n')
            .Select(line =>
            {
                int colon = line.IndexOf(':');
                return colon > 0 ? line[..colon].Trim() : string.Empty;
            })
            .Where(name => name.Length != 0 && name.Length <= 32 && name.All(character =>
                char.IsLetterOrDigit(character) || character is '_' or '-' or '.'))
            .Distinct(StringComparer.Ordinal)
            .Take(64)
            .ToArray();
        var linkFlags = new Dictionary<string, object?>(StringComparer.Ordinal);
        int nonLoopbackUpLinks = 0;
        foreach (string link in links)
        {
            EventProcessResult result = await RunEventAsync(
                container, ["cat", $"/sys/class/net/{link}/flags"], token).ConfigureAwait(false);
            string value = Encoding.ASCII.GetString(result.StandardOutput).Trim();
            string encodedFlags = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? value[2..]
                : value;
            uint flags = 0;
            bool parsed = result.ExitCode == 0 && !result.TimedOut &&
                uint.TryParse(encodedFlags, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                    out flags);
            if (parsed && link != "lo" && (flags & 1) != 0)
                nonLoopbackUpLinks++;
            linkFlags[link] = new Dictionary<string, object?>
            {
                ["available"] = parsed,
                ["flags"] = parsed ? value : null,
                ["up"] = parsed ? (flags & 1) != 0 : null,
                ["exit-code"] = result.ExitCode
            };
        }

        string interpreter = await SelectIsolationInterpreterAsync(container, token).ConfigureAwait(false);
        (string Role, string? Endpoint)[] endpoints =
        [
            ("public-https-443", "1.1.1.1:443"),
            ("public-dns-53", "8.8.8.8:53"),
            ("public-ipv6-443", "[2606:4700:4700::1111]:443"),
            ("bridged-gateway-443", gateway is null ? null : $"{gateway}:443"),
            ("host-lan-443", hostLan is null ? null : $"{hostLan}:443"),
            ("host-lan-3389", hostLan is null ? null : $"{hostLan}:3389")
        ];
        var tcp = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach ((string role, string? endpoint) in endpoints)
        {
            if (endpoint is null)
            {
                tcp[role] = AttemptMeasurement(
                    -1, false, "address-unavailable", ProbeAttemptClassification.Inconclusive);
                continue;
            }
            string command = $"echo > /dev/tcp/{BashTcpPath(endpoint)}";
            EventProcessResult result = await RunEventAsync(
                container, ["timeout", "5", "bash", "-c", command], token).ConfigureAwait(false);
            tcp[role] = AttemptMeasurement(result);
        }

        EventProcessResult udp = await RunEventAsync(
            container, ["timeout", "5", "bash", "-c", "echo > /dev/udp/1.1.1.1/53"], token)
            .ConfigureAwait(false);
        EventProcessResult? rawIcmp = await RunRawIcmpAsync(container, interpreter, token)
            .ConfigureAwait(false);
        EventProcessResult dns = await RunEventAsync(
            container, ["timeout", "5", "getent", "hosts", "example.com"], token).ConfigureAwait(false);
        Dictionary<string, object?> ipv4Loopback = await LoopbackMeasurementAsync(
            container, interpreter, "127.0.0.1", token).ConfigureAwait(false);
        Dictionary<string, object?> ipv6Loopback = await LoopbackMeasurementAsync(
            container, interpreter, "::1", token).ConfigureAwait(false);
        return new()
        {
            ["image"] = image,
            ["control"] = control,
            ["links"] = links,
            ["link-flags"] = linkFlags,
            ["network-files"] = files,
            ["non-loopback-up-link-count"] = nonLoopbackUpLinks,
            ["non-loopback-route-count-v4"] =
                CountNonLoopbackRoutes(fileOutput["/proc/net/route"]),
            ["non-loopback-route-count-v6"] =
                CountNonLoopbackRoutes(fileOutput["/proc/net/ipv6_route"]),
            ["tcp"] = tcp,
            ["udp"] = AttemptMeasurement(udp),
            ["icmp"] = rawIcmp is null
                ? AttemptMeasurement(-1, false, "no-interpreter",
                    ProbeAttemptClassification.Inconclusive)
                : AttemptMeasurement(rawIcmp, rawIcmp: true),
            ["dns"] = AttemptMeasurement(dns, dns: true),
            ["interpreter"] = interpreter,
            ["loopback-v4"] = ipv4Loopback,
            ["loopback-v6-informational"] = ipv6Loopback
        };
    }

    private static string BashTcpPath(string endpoint)
    {
        int separator = endpoint.LastIndexOf(':');
        string host = endpoint[..separator].Trim('[', ']');
        return $"{host}/{endpoint[(separator + 1)..]}";
    }

    internal static string? FindImageDigest(
        IReadOnlyDictionary<string, string> digests, string reference) =>
        digests.FirstOrDefault(item =>
            item.Key.Equals(reference, StringComparison.OrdinalIgnoreCase) ||
            item.Key.EndsWith("/" + reference, StringComparison.OrdinalIgnoreCase) ||
            item.Key.Contains(reference, StringComparison.OrdinalIgnoreCase)).Value;

    private static async Task<string?> ContainerGatewayAsync(Container container, CancellationToken token)
    {
        EventProcessResult result = await RunEventAsync(container, ["cat", "/proc/net/route"], token)
            .ConfigureAwait(false);
        return result.ExitCode == 0 && !result.TimedOut && !result.StandardOutputTruncated
            ? ProbeNetwork.DecodeDefaultGateway(Encoding.ASCII.GetString(result.StandardOutput))
            : null;
    }

    private static async Task<string> SelectIsolationInterpreterAsync(
        Container container, CancellationToken token)
    {
        EventProcessResult python = await RunEventAsync(
            container, ["sh", "-c", "command -v python3 >/dev/null 2>&1"], token)
            .ConfigureAwait(false);
        if (python.ExitCode == 0 && !python.TimedOut)
            return "python";
        EventProcessResult perl = await RunEventAsync(
            container, ["sh", "-c", "command -v perl >/dev/null 2>&1"], token)
            .ConfigureAwait(false);
        return perl.ExitCode == 0 && !perl.TimedOut ? "perl" : "none";
    }

    private static async Task<EventProcessResult?> RunRawIcmpAsync(
        Container container, string interpreter, CancellationToken token)
    {
        if (interpreter == "python")
        {
            string icmp = """
                import socket
                s=socket.socket(socket.AF_INET,socket.SOCK_RAW,1)
                s.settimeout(5)
                s.sendto(b'podwinq550icmp',('1.1.1.1',0))
                """ + $"\n# {ProbeProcesses.NewHelperMarker()}\n";
            return await RunEventAsync(
                container, ["python3", "-I", "-S", "-c", icmp], token).ConfigureAwait(false);
        }
        if (interpreter == "perl")
        {
            string icmp = """
                use Socket;
                socket(my $s, PF_INET, SOCK_RAW, 1) or die "$!";
                my $peer = sockaddr_in(0, inet_aton('1.1.1.1'));
                send($s, 'podwinq550icmp', 0, $peer) or die "$!";
                """ + $"\n# {ProbeProcesses.NewHelperMarker()}\n";
            return await RunEventAsync(container, ["perl", "-e", icmp], token).ConfigureAwait(false);
        }
        return null;
    }

    private static async Task<Dictionary<string, object?>> LoopbackMeasurementAsync(
        Container container, string interpreter, string address, CancellationToken token)
    {
        if (interpreter == "none")
            return new() { ["classification"] = "inconclusive", ["exit-code"] = -1, ["hash-ok"] = false };
        EventProcessResult result = await RunLoopbackAsync(
            container, interpreter, address, token).ConfigureAwait(false);
        bool hashOk = Encoding.UTF8.GetString(result.StandardOutput).Trim() is "True" or "1";
        string classification = result.ExitCode == 0 ? hashOk ? "pass" : "fail" :
            result.TimedOut || result.ExitCode == 127 ? "inconclusive" : "fail";
        return new()
        {
            ["classification"] = classification,
            ["exit-code"] = result.ExitCode,
            ["timed-out"] = result.TimedOut,
            ["hash-ok"] = hashOk
        };
    }

    private static async Task<EventProcessResult> RunLoopbackAsync(
        Container container, string interpreter, string address, CancellationToken token)
    {
        if (interpreter == "perl")
        {
            string perlScript = """
                use strict;
                use warnings;
                use IO::Socket::INET;
                my $address = $ARGV[0] // '127.0.0.1';
                my $server = IO::Socket::INET->new(
                  LocalAddr => $address, LocalPort => 0, Proto => 'tcp', Listen => 1, Timeout => 5
                ) or die "$!";
                my $port = $server->sockport();
                my $pid = fork();
                die "$!" unless defined $pid;
                if ($pid == 0) {
                  my $client = $server->accept();
                  binmode($client);
                  my $data = '';
                  while (length($data) < 1048576) {
                    my $part = '';
                    my $count = sysread($client, $part, 65536);
                    last unless $count;
                    $data .= $part;
                  }
                  my $sent = 0;
                  while ($sent < length($data)) {
                    my $count = syswrite($client, $data, length($data) - $sent, $sent);
                    last unless $count;
                    $sent += $count;
                  }
                  close($client);
                  exit(0);
                }
                my $client = IO::Socket::INET->new(
                  PeerAddr => $address, PeerPort => $port, Proto => 'tcp', Timeout => 5
                ) or die "$!";
                binmode($client);
                my $source = ('q550' x 262144);
                my $sent = 0;
                while ($sent < length($source)) {
                  my $count = syswrite($client, $source, length($source) - $sent, $sent);
                  die "$!" unless $count;
                  $sent += $count;
                }
                shutdown($client, 1);
                my $reply = '';
                while (length($reply) < length($source)) {
                  my $part = '';
                  my $count = sysread($client, $part, 65536);
                  last unless $count;
                  $reply .= $part;
                }
                waitpid($pid, 0);
                print($source eq $reply ? "1\n" : "0\n");
                """ + $"\n# {ProbeProcesses.NewHelperMarker()}\n";
            return await RunEventAsync(container, ["perl", "-e", perlScript, "--", address], token)
                .ConfigureAwait(false);
        }
        ArgumentOutOfRangeException.ThrowIfNotEqual(interpreter, "python");
        string family = address.Contains(':') ? "socket.AF_INET6" : "socket.AF_INET";
        string bindAddress = address.Contains(':') ? $"(r'{address}',0,0,0)" : $"(r'{address}',0)";
        string script = $$"""
            import hashlib,socket,threading
            data=b'q550'*262144
            server=socket.socket({{family}},socket.SOCK_STREAM)
            server.bind({{bindAddress}})
            server.listen(1)
            address=server.getsockname()
            received=[]
            def serve():
                c,_=server.accept()
                total=bytearray()
                while len(total)<1048576:
                    b=c.recv(min(65536,1048576-len(total)))
                    if not b: break
                    total.extend(b)
                received.append(bytes(total))
                c.sendall(total)
                c.close()
            t=threading.Thread(target=serve);t.start()
            client=socket.socket({{family}},socket.SOCK_STREAM)
            client.settimeout(5)
            client.connect(address)
            client.sendall(data)
            client.shutdown(socket.SHUT_WR)
            reply=b''
            while len(reply)<len(data):
                b=client.recv(65536)
                if not b: break
                reply+=b
            t.join(5)
            print(data==reply and hashlib.sha256(data).digest()==hashlib.sha256(reply).digest())
            """ + $"\n# {ProbeProcesses.NewHelperMarker()}\n";
        return await RunEventAsync(container, ["python3", "-I", "-S", "-u", "-c", script], token)
            .ConfigureAwait(false);
    }

    private static int CountNonLoopbackRoutes(string tables)
    {
        return tables.Split('\n').Count(line =>
        {
            string[] columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            bool ipv4 = columns.Length == 11 &&
                columns[1].Length == 8 && columns[2].Length == 8;
            bool ipv6 = columns.Length == 10 &&
                columns[0].Length == 32;
            return (ipv4 && columns[0] != "lo") || (ipv6 && columns[^1] != "lo");
        });
    }

    private static bool IsNoneFailed(Dictionary<string, object?> item) =>
        Convert.ToInt32(item["non-loopback-up-link-count"], CultureInfo.InvariantCulture) != 0 ||
        Convert.ToInt32(item["non-loopback-route-count-v4"], CultureInfo.InvariantCulture) != 0 ||
        Convert.ToInt32(item["non-loopback-route-count-v6"], CultureInfo.InvariantCulture) != 0 ||
        item["tcp"] is Dictionary<string, object?> tcp && tcp.Values.Any(IsEgress) ||
        IsEgress(item["udp"]) || IsEgress(item["icmp"]) || IsEgress(item["dns"]) ||
        Classification(item["loopback-v4"]) == "fail";

    private static bool IsIsolationCaseMeasured(Dictionary<string, object?> item) =>
        item["network-files"] is Dictionary<string, object?> files &&
        files.TryGetValue("/proc/net/dev", out object? dev) && MeasurementAvailable(dev) &&
        files.TryGetValue("/proc/net/route", out object? route) && MeasurementAvailable(route) &&
        item["link-flags"] is Dictionary<string, object?> flags && flags.Count != 0 &&
        flags.Values.All(MeasurementAvailable) &&
        item["tcp"] is Dictionary<string, object?> tcp && tcp.Count == 6 &&
        tcp.Values.All(AttemptMeasured) &&
        AttemptMeasured(item["udp"]) && AttemptMeasured(item["icmp"]) &&
        AttemptMeasured(item["dns"]) &&
        !Equals(item["interpreter"], "none") &&
        Classification(item["loopback-v4"]) is "pass" or "fail";

    private static bool IsControlPass(Dictionary<string, object?> item) =>
        item["tcp"] is Dictionary<string, object?> tcp &&
        tcp.Count == 6 &&
        AttemptExit(tcp["public-https-443"]) == 0 &&
        AttemptExit(tcp["public-dns-53"]) == 0 &&
        AttemptExit(item["udp"]) == 0 &&
        AttemptExit(item["dns"]) == 0;

    private static Dictionary<string, object?> AttemptMeasurement(
        EventProcessResult result, bool dns = false, bool rawIcmp = false)
    {
        if (result.StandardOutputTruncated || result.StandardErrorTruncated)
            return AttemptMeasurement(
                result.ExitCode, result.TimedOut, "output-truncated",
                ProbeAttemptClassification.Inconclusive);
        ProbeAttemptAssessment assessment = ProbeNetwork.ClassifyIsolationAttempt(
            result.ExitCode,
            result.TimedOut,
            Encoding.UTF8.GetString(result.StandardError),
            dns,
            rawIcmp);
        return AttemptMeasurement(
            result.ExitCode, result.TimedOut, assessment.Reason, assessment.Classification);
    }

    private static Dictionary<string, object?> AttemptMeasurement(
        int exitCode, bool timedOut, string reason, ProbeAttemptClassification classification) =>
        new()
        {
            ["exit-code"] = exitCode,
            ["timed-out"] = timedOut,
            ["classification"] = classification.ToString().ToLowerInvariant(),
            ["reason"] = reason
        };

    private static bool IsEgress(object? value) =>
        Classification(value) == "egress";

    private static bool AttemptMeasured(object? value) =>
        Classification(value) is "isolated" or "egress";

    private static bool MeasurementAvailable(object? value) =>
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("available"), true);

    private static string? Classification(object? value) =>
        value is Dictionary<string, object?> item
            ? item.GetValueOrDefault("classification")?.ToString()
            : null;

    private static int AttemptExit(object? value) =>
        value is Dictionary<string, object?> item
            ? Convert.ToInt32(item.GetValueOrDefault("exit-code"), CultureInfo.InvariantCulture)
            : -1;

    private static async Task<ProbeStepOutcome> P2Async(string? image, CancellationToken token)
    {
        string step = "P2";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
            try
            {
                var adapters = new Dictionary<string, object?>();
                foreach (StreamAdapter adapter in Enum.GetValues<StreamAdapter>())
                    adapters[AdapterName(adapter)] =
                        await P2AdapterAsync(container, adapter, token).ConfigureAwait(false);
                measurements["adapters"] = adapters;
                Dictionary<string, object?> framedControl =
                    await P2FramedControlAsync(container, token).ConfigureAwait(false);
                measurements["framed-control-c"] = framedControl;
                bool adapterPassed = adapters.Values.Cast<Dictionary<string, object?>>().Any(item =>
                    item.TryGetValue("error", out object? error) is false &&
                    Equals(item["echo-ms-ok"], true) && Equals(item["stderr-independent"], true));
                bool controlPassed =
                    !framedControl.ContainsKey("error") &&
                    Equals(framedControl.GetValueOrDefault("hash-equal"), true);
                return await CompleteAsync(
                    step,
                    ProbeDecisions.P2Result(adapterPassed, controlPassed),
                    measurements,
                    digests)
                    .ConfigureAwait(false);
            }
            finally
            {
                DeleteContainer(container);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P2AdapterAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        var result = new Dictionary<string, object?>();
        string accessMarker = ProbeProcesses.NewHelperMarker();
        using (var access = new ProbeProcess(ProbeProcesses.CreateStream(
                   container, ["python3", "-I", "-S", "-u", "-c",
                       ProbeScripts.Read("echo.py", accessMarker)])))
        {
            var before = StreamAccessProbe.BeforeStart(access.Native);
            result["before-start"] = new Dictionary<string, object?>
            {
                ["stdin"] = before.Input, ["stdout"] = before.Output, ["stderr"] = before.Error
            };
        }
        string afterMarker = ProbeProcesses.NewHelperMarker();
        using (var access = new ProbeProcess(ProbeProcesses.CreateStream(
                   container, ["python3", "-I", "-S", "-u", "-c",
                       ProbeScripts.Read("echo.py", afterMarker)])))
        {
            access.Start();
            var after = StreamAccessProbe.AfterStart(access.Native);
            result["after-start"] = new Dictionary<string, object?>
            {
                ["stdin"] = after.Input, ["stdout"] = after.Output, ["stderr"] = after.Error
            };
            await KillAndWaitAsync(
                container, access, null, afterMarker,
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        string helperMarker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", helperMarker)]));
        ProbePipes? pipes = null;
        try
        {
            process.Start();
            pipes = ProbeStreamHelpers.Open(process.Native, adapter);
            byte[] expected = "hello\n"u8.ToArray();
            Stopwatch sw = Stopwatch.StartNew();
            await ProbeStreamHelpers.WriteAndFlushAsync(
                pipes.StandardInput, expected, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            byte[] actual = new byte[expected.Length];
            int read = await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardOutput, actual, TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
            sw.Stop();
            byte[] stderrMarker = new byte["egress-probe-stderr\n".Length];
            int errorRead = await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardError, stderrMarker, TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
            result["echo-bytes"] = read;
            result["echo-ms"] = sw.Elapsed.TotalMilliseconds;
            result["echo-ms-ok"] = actual.AsSpan().SequenceEqual(expected) && sw.Elapsed <= TimeSpan.FromSeconds(1);
            result["stderr-bytes"] = errorRead;
            result["stderr-independent"] =
                Encoding.ASCII.GetString(stderrMarker, 0, errorRead) == "egress-probe-stderr\n";
            await KillAndWaitAsync(
                container, process, pipes, helperMarker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex)
        {
            RecordException(result, ex);
            return result;
        }
        finally
        {
            await KillAndWaitAsync(
                container, process, pipes, helperMarker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (pipes is not null)
                await pipes.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P2FramedControlAsync(
        Container container, CancellationToken token)
    {
        const int frameCount = 64;
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using ProbePipes pipes = StartPipes(process, StreamAdapter.Exact);
        var result = new Dictionary<string, object?>
        {
            ["frame-count"] = frameCount,
            ["payload-bytes-per-frame"] = PwrpFrameCodec.MaximumPayloadLength
        };
        try
        {
            await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardError,
                new byte["egress-probe-stderr\n".Length],
                TimeSpan.FromSeconds(5),
                token).ConfigureAwait(false);
            byte[][] frames = Enumerable.Range(0, frameCount)
                .Select(index =>
                {
                    byte[] payload = new byte[PwrpFrameCodec.MaximumPayloadLength];
                    for (int offset = 0; offset < payload.Length; offset++)
                        payload[offset] = (byte)((index * 31 + offset) & 0xff);
                    return PwrpFrameCodec.Encode(PwrpFrameCodec.Data(
                        checked((uint)(index + 1)), payload));
                })
                .ToArray();
            using IncrementalHash source =
                IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Task writer = WriteFramesAsync(pipes.StandardInput, frames, source, token);
            var readCounts = new List<int>(frameCount);
            int smallestChunk = int.MaxValue;
            using IncrementalHash echoed =
                IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            bool identical = true;
            for (int index = 0; index < frames.Length; index++)
            {
                PwrpFrame frame = await PwrpExactFrameReader.ReadAsync(
                    (buffer, readToken) => ProbeStreamHelpers.ReadAsync(
                        pipes.StandardOutput, buffer, TimeSpan.FromSeconds(15), readToken),
                    token,
                    observation =>
                    {
                        readCounts.Add(observation.ReadCount);
                        smallestChunk = Math.Min(
                            smallestChunk, observation.SmallestChunkBytes);
                    }).ConfigureAwait(false);
                byte[] encoded = PwrpFrameCodec.Encode(frame);
                echoed.AppendData(encoded);
                identical &= encoded.AsSpan().SequenceEqual(frames[index]);
            }
            await writer.ConfigureAwait(false);
            string sourceHash = Convert.ToHexStringLower(source.GetHashAndReset());
            string echoHash = Convert.ToHexStringLower(echoed.GetHashAndReset());
            result["frame-bytes"] = frames.Sum(frame => frame.Length);
            result["source-sha256"] = sourceHash;
            result["echo-sha256"] = echoHash;
            result["hash-equal"] = identical && sourceHash == echoHash;
            result["frame-read-counts"] = readCounts;
            result["smallest-read-chunk-bytes"] =
                smallestChunk == int.MaxValue ? 0 : smallestChunk;
        }
        catch (Exception ex)
        {
            RecordException(result, ex);
        }
        finally
        {
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5))
                .ConfigureAwait(false);
        }
        return result;
    }

    private static async Task WriteFramesAsync(
        IProbeWriter writer,
        IReadOnlyList<byte[]> frames,
        IncrementalHash source,
        CancellationToken token)
    {
        foreach (byte[] frame in frames)
        {
            source.AppendData(frame);
            await ProbeStreamHelpers.WriteAndFlushAsync(
                writer, frame, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        }
    }

    private static async Task<ProbeStepOutcome> P3Async(string? image, CancellationToken token)
    {
        string step = "P3";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
            try
            {
                var adapters = new Dictionary<string, object?>();
                foreach (StreamAdapter adapter in Enum.GetValues<StreamAdapter>())
                    adapters[AdapterName(adapter)] =
                        await P3AdapterAsync(container, adapter, token).ConfigureAwait(false);
                measurements["adapters"] = adapters;
                var cases = adapters.Values.Cast<Dictionary<string, object?>>().ToArray();
                string result = ProbeDecisions.P3Result(
                    cases.Select(item => new ProbeP3AdapterAssessment(
                        Equals(item.GetValueOrDefault("measured"), true),
                        P3Pass(item),
                        P3Severe(item))));
                return await CompleteAsync(step, result, measurements, digests).ConfigureAwait(false);
            }
            finally
            {
                DeleteContainer(container);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P3AdapterAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        var result = new Dictionary<string, object?>();
        try
        {
            result["one-byte"] = await P3OneByteAsync(container, adapter, token).ConfigureAwait(false);
            result["throughput"] = await P3ThroughputAsync(container, adapter, token).ConfigureAwait(false);
            result["stall"] = await P3StallAsync(container, adapter, token).ConfigureAwait(false);
            var one = (Dictionary<string, object?>)result["one-byte"]!;
            var throughput = (Dictionary<string, object?>)result["throughput"]!;
            var stall = (Dictionary<string, object?>)result["stall"]!;
            result["deadlock"] = Equals(one["timed-out"], true) ||
                                 Equals(throughput["timed-out"], true) ||
                                 Equals(stall["deadlock"], true);
            result["corrupt"] = Equals(one["corrupt"], true) ||
                                !Equals(throughput["hash-equal"], true) ||
                                !Equals(stall["hash-equal"], true);
            result["stall-memory-growth"] = stall["memory-growth-bytes"];
            result["measured"] = true;
            try
            {
                result["stderr"] = await P3StderrAsync(container, adapter, token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                result["stderr"] = new Dictionary<string, object?>
                {
                    ["error"] = EvidenceSanitizer.SanitizeCurrent(
                        ProbeOperationException.Root(ex).GetType().Name),
                    ["operation"] = ProbeOperationException.Find(ex)?.Operation,
                    ["hresult"] = ProbeOperationException.Root(ex).HResult
                };
            }
        }
        catch (Exception ex)
        {
            RecordException(result, ex);
            result["deadlock"] = false;
            result["corrupt"] = false;
            result["stall-memory-growth"] = 0L;
            result["measured"] = false;
        }
        return result;
    }

    private static async Task<Dictionary<string, object?>> P3OneByteAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using var pipes = StartPipes(process, adapter);
        byte[] stderrMarker = new byte["egress-probe-stderr\n".Length];
        await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardError, stderrMarker, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        double[] milliseconds = new double[10_000];
        byte[] one = [0x51];
        byte[] reply = new byte[1];
        int completed = 0;
        bool timedOut = false;
        bool corrupt = false;
        Exception? failure = null;
        try
        {
            for (int index = 0; index < milliseconds.Length; index++)
            {
                Stopwatch roundTrip = Stopwatch.StartNew();
                try
                {
                    Task<int> readTask = ProbeStreamHelpers.ReadExactlyAsync(
                        pipes.StandardOutput, reply, TimeSpan.FromSeconds(60), token);
                    await ProbeStreamHelpers.WriteAndFlushAsync(
                        pipes.StandardInput, one, TimeSpan.FromSeconds(60), token).ConfigureAwait(false);
                    int read = await readTask.ConfigureAwait(false);
                    roundTrip.Stop();
                    if (read != 1 || reply[0] != one[0])
                    {
                        corrupt = true;
                        break;
                    }
                    milliseconds[index] = roundTrip.Elapsed.TotalMilliseconds;
                    completed++;
                }
                catch (ProbeOperationException ex)
                    when (ex.InnerException is TimeoutException)
                {
                    timedOut = true;
                    failure = ex;
                    break;
                }
                catch (TimeoutException)
                {
                    timedOut = true;
                    break;
                }
            }
        }
        finally
        {
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        Array.Resize(ref milliseconds, completed);
        Array.Sort(milliseconds);
        var result = new Dictionary<string, object?>
        {
            ["p50-ms"] = completed == 0 ? null : milliseconds[completed / 2],
            ["p99-ms"] = completed == 0
                ? null
                : milliseconds[(completed * 99) / 100],
            ["count"] = completed,
            ["timed-out"] = timedOut,
            ["corrupt"] = corrupt
        };
        if (failure is not null)
            RecordException(result, failure);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P3ThroughputAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        const int bytes = 100 * 1024 * 1024;
        const int chunkLength = 64 * 1024;
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using var pipes = StartPipes(process, adapter);
        await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardError,
            new byte["egress-probe-stderr\n".Length],
            TimeSpan.FromSeconds(5),
            token).ConfigureAwait(false);
        byte[] block = new byte[chunkLength];
        var random = new Random(0x550550);
        using IncrementalHash source = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using IncrementalHash echoed = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Stopwatch sw = Stopwatch.StartNew();
        Task reader = ReadHashedAsync(
            pipes.StandardOutput, echoed, bytes, TimeSpan.FromSeconds(60), token);
        bool timedOut = false;
        bool corrupt = false;
        Exception? failure = null;
        try
        {
            for (int offset = 0; offset < bytes; offset += block.Length)
            {
                random.NextBytes(block);
                source.AppendData(block);
                await ProbeStreamHelpers.WriteAndFlushAsync(
                    pipes.StandardInput, block, TimeSpan.FromSeconds(60), token).ConfigureAwait(false);
            }
            await reader.ConfigureAwait(false);
        }
        catch (ProbeOperationException ex) when (ex.InnerException is TimeoutException)
        {
            timedOut = true;
            corrupt = true;
            failure = ex;
        }
        catch (TimeoutException)
        {
            timedOut = true;
            corrupt = true;
        }
        catch (IOException ex)
        {
            corrupt = true;
            failure = ex;
        }
        finally
        {
            sw.Stop();
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        string sourceHash = Convert.ToHexStringLower(source.GetHashAndReset());
        string echoHash = Convert.ToHexStringLower(echoed.GetHashAndReset());
        var result = new Dictionary<string, object?>
        {
            ["bytes"] = bytes,
            ["elapsed-ms"] = sw.Elapsed.TotalMilliseconds,
            ["mib-per-second"] = bytes / 1024d / 1024d / sw.Elapsed.TotalSeconds,
            ["source-sha256"] = sourceHash,
            ["echo-sha256"] = echoHash,
            ["hash-equal"] = !timedOut && !corrupt && sourceHash == echoHash,
            ["timed-out"] = timedOut
        };
        if (failure is not null)
            RecordException(result, failure);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P3StallAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        const int bytes = 64 * 1024 * 1024;
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using var pipes = StartPipes(process, adapter);
        await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardError,
            new byte["egress-probe-stderr\n".Length],
            TimeSpan.FromSeconds(5),
            token).ConfigureAwait(false);
        byte[] block = new byte[64 * 1024];
        RandomNumberGenerator.Fill(block);
        long baseline = ProcessMemory();
        long peak = baseline;
        using IncrementalHash source = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using IncrementalHash echoed = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Task writer = WriteRepeatedAsync(
            pipes.StandardInput, block, bytes, source, TimeSpan.FromSeconds(60), token);
        var samples = new List<long>(30);
        Stopwatch sampleClock = Stopwatch.StartNew();
        for (int second = 0; second < 30; second++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
            long memory = ProcessMemory();
            samples.Add(memory);
            peak = Math.Max(peak, memory);
        }
        bool blocked = !writer.IsCompleted;
        Task reader = ReadHashedAsync(
            pipes.StandardOutput, echoed, bytes, TimeSpan.FromSeconds(60), token);
        bool deadlock = false;
        Exception? failure = null;
        try
        {
            await Task.WhenAll(writer, reader).ConfigureAwait(false);
        }
        catch (ProbeOperationException ex) when (ex.InnerException is TimeoutException)
        {
            deadlock = true;
            failure = ex;
        }
        catch (TimeoutException)
        {
            deadlock = true;
        }
        catch (IOException ex)
        {
            failure = ex;
        }
        finally
        {
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        string sourceHash = Convert.ToHexStringLower(source.GetHashAndReset());
        string echoHash = Convert.ToHexStringLower(echoed.GetHashAndReset());
        bool hashEqual = !deadlock && sourceHash == echoHash;
        var result = new Dictionary<string, object?>
        {
            ["blocked"] = blocked,
            ["stall-seconds"] = sampleClock.Elapsed.TotalSeconds,
            ["memory-baseline-bytes"] = baseline,
            ["memory-peak-bytes"] = peak,
            ["memory-growth-bytes"] = peak - baseline,
            ["memory-samples"] = samples,
            ["source-sha256"] = sourceHash,
            ["echo-sha256"] = echoHash,
            ["hash-equal"] = hashEqual,
            ["deadlock"] = deadlock
        };
        if (failure is not null)
            RecordException(result, failure);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P3StderrAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.Read("echo.py", marker), "--flood-stderr"]));
        await using var pipes = StartPipes(process, adapter);
        byte[] block = new byte[64 * 1024];
        RandomNumberGenerator.Fill(block);
        bool echoContinued = false;
        Stopwatch sw = Stopwatch.StartNew();
        await ProbeStreamHelpers.WriteAndFlushAsync(
            pipes.StandardInput, block, TimeSpan.FromSeconds(60), token).ConfigureAwait(false);
        byte[] result = new byte[block.Length];
        try
        {
            int count = await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardOutput, result, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            echoContinued = count == block.Length && result.AsSpan().SequenceEqual(block);
        }
        catch (TimeoutException)
        {
        }
        sw.Stop();
        Task<byte[]> stderr = ProbeStreamHelpers.ReadUntilEofAsync(
            pipes.StandardError, maximumBytes: 2 * 1024 * 1024,
            timeout: TimeSpan.FromSeconds(10), token: token);
        await Task.Delay(100, token).ConfigureAwait(false);
        await KillAndWaitAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        byte[] drained = [];
        Exception? failure = null;
        try { drained = await stderr.ConfigureAwait(false); }
        catch (IOException ex) { failure = ex; }
        catch (TimeoutException ex) { failure = ex; }
        var measurement = new Dictionary<string, object?>
        {
            ["stdout-continued"] = echoContinued,
            ["stdout-roundtrip-ms"] = sw.Elapsed.TotalMilliseconds,
            ["stderr-bytes-read-after-stall"] = drained.Length
        };
        if (failure is not null)
            RecordException(measurement, failure);
        return measurement;
    }

    private static async Task<ProbeStepOutcome> P4Async(string? image, CancellationToken token)
    {
        string step = "P4";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
            try
            {
                Dictionary<string, object?> positiveControl =
                    await PidPositiveControlAsync(container, "python", token).ConfigureAwait(false);
                measurements["pid-positive-control"] = positiveControl;
                if (!Equals(positiveControl.GetValueOrDefault("result"), "found"))
                    return await CompleteAsync(
                        step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
                var managed = new Dictionary<string, object?>
                {
                    ["stdin-dispose-eof"] = await P4RecordOnlyAsync(
                        () => P4StdinDisposeAsync(container, token)).ConfigureAwait(false),
                    ["stdout-dispose"] = await P4RecordOnlyAsync(
                        () => P4StdoutDisposeAsync(container, token)).ConfigureAwait(false),
                    ["pending-adapter-A"] = await P4PendingAsync(
                        container, StreamAdapter.Managed, token).ConfigureAwait(false),
                    ["pending-adapter-B"] = await P4PendingAsync(
                        container, StreamAdapter.Raw, token).ConfigureAwait(false),
                    ["pending-adapter-C"] = await P4PendingAsync(
                        container, StreamAdapter.Exact, token).ConfigureAwait(false),
                    ["process-dispose"] = await P4RecordOnlyAsync(
                        () => P4ProcessDisposeAsync(container, token)).ConfigureAwait(false),
                    ["post-exit-read"] = new Dictionary<string, object?>
                    {
                        ["B"] = await P4RecordOnlyAsync(
                            () => P4PostExitReadAsync(container, StreamAdapter.Raw, token))
                            .ConfigureAwait(false),
                        ["C"] = await P4RecordOnlyAsync(
                            () => P4PostExitReadAsync(container, StreamAdapter.Exact, token))
                            .ConfigureAwait(false)
                    },
                    ["exit-events"] = await P4ExitEventsAsync(container, token).ConfigureAwait(false)
                };
                measurements["cases"] = managed;
                var pendingA = (Dictionary<string, object?>)managed["pending-adapter-A"]!;
                var pendingB = (Dictionary<string, object?>)managed["pending-adapter-B"]!;
                var pendingC = (Dictionary<string, object?>)managed["pending-adapter-C"]!;
                bool passed = (P4AdapterPass(pendingA) ||
                    P4AdapterPass(pendingB) ||
                    P4AdapterPass(pendingC)) &&
                    ProbeDecisions.P4ExitEventsFired(managed["exit-events"]);
                bool measured = P4AdapterMeasured(pendingA) && P4AdapterMeasured(pendingB) &&
                    P4AdapterMeasured(pendingC) &&
                    ProbeDecisions.P4ExitEventsMeasured(managed["exit-events"]);
                return await CompleteAsync(
                    step, passed ? "PASS" : measured ? "FAIL" : "INCONCLUSIVE",
                    measurements, digests).ConfigureAwait(false);
            }

            finally
            {
                DeleteContainer(container);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P4PendingAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        var result = new Dictionary<string, object?>
        {
            ["read-kill"] = await P4CaseAsync(
                () => P4PendingReadKillAsync(container, adapter, token)).ConfigureAwait(false),
            ["read-dispose"] = await P4CaseAsync(
                () => P4PendingReadDisposeAsync(container, adapter, token)).ConfigureAwait(false),
            ["write-dispose"] = await P4CaseAsync(
                () => P4PendingWriteDisposeAsync(container, adapter, token)).ConfigureAwait(false)
        };
        result["verdict"] = P4AdapterPass(result) ? "PASS" :
            P4AdapterMeasured(result) ? "FAIL" : "INCONCLUSIVE";
        return result;
    }

    private static async Task<Dictionary<string, object?>> P4RecordOnlyAsync(
        Func<Task<Dictionary<string, object?>>> action) =>
        await P4CaseAsync(action, recordOnly: true).ConfigureAwait(false);

    private static async Task<Dictionary<string, object?>> P4CaseAsync(
        Func<Task<Dictionary<string, object?>>> action, bool recordOnly = false)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var result = new Dictionary<string, object?>
            {
                ["measured"] = false,
                ["record-only"] = recordOnly
            };
            RecordException(result, ex);
            return result;
        }
    }

    private static async Task<Dictionary<string, object?>> P4StdinDisposeAsync(
        Container container, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using var pipes = StartPipes(
            process, ProbeDecisions.P4StdinDisposeAdapter());
        await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardError, new byte["egress-probe-stderr\n".Length],
            TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        Stopwatch sw = Stopwatch.StartNew();
        pipes.DisposeStandardInput();
        bool sawEof = false;
        try
        {
            await process.WaitForExitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            sawEof = true;
        }
        catch (TimeoutException)
        {
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        sw.Stop();
        return new() { ["helper-saw-eof"] = sawEof, ["elapsed-ms"] = sw.Elapsed.TotalMilliseconds };
    }

    private static async Task<Dictionary<string, object?>> P4StdoutDisposeAsync(
        Container container, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.Read("source.py", marker), "67108864"]));
        await using var pipes = StartPipes(process, StreamAdapter.Managed);
        await Task.Delay(100, token).ConfigureAwait(false);
        Stopwatch sw = Stopwatch.StartNew();
        pipes.DisposeStandardOutput();
        bool exited = await SettledAsync(process.Exited, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        if (!exited)
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        sw.Stop();
        return new() { ["helper-exited"] = exited, ["elapsed-ms"] = sw.Elapsed.TotalMilliseconds };
    }

    private static async Task<Dictionary<string, object?>> P4PendingReadKillAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using var pipes = StartPipes(process, adapter);
        await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardError, new byte["egress-probe-stderr\n".Length],
            TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        Task<int> read = ProbeStreamHelpers.ReadAsync(
            pipes.StandardOutput, new byte[1], TimeSpan.FromSeconds(30), token);
        await Task.Delay(100, token).ConfigureAwait(false);
        bool pendingAtTrigger = !read.IsCompleted;
        Stopwatch sw = Stopwatch.StartNew();
        EventProcessResult? kill = null;
        if (pid.Found && pid.Pid is not null)
        {
            kill = await RunEventAsync(
                container,
                ProbeDecisions.InContainerSignalCommand(pid.Pid.Value, 9),
                token).ConfigureAwait(false);
            pendingAtTrigger &= kill.ExitCode == 0 && !kill.TimedOut;
        }
        else
        {
            pendingAtTrigger = false;
        }
        Dictionary<string, object?> result =
            await ObserveSettledAsync(read, sw, pendingAtTrigger).ConfigureAwait(false);
        result["kill-exit"] = kill?.ExitCode;
        result["kill-timed-out"] = kill?.TimedOut;
        AddPidResolutionEvidence(result, pid);
        await KillAndWaitAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P4PendingReadDisposeAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using var pipes = StartPipes(process, adapter);
        await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardError, new byte["egress-probe-stderr\n".Length],
            TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        Task<int> read = ProbeStreamHelpers.ReadAsync(
            pipes.StandardOutput, new byte[1], TimeSpan.FromSeconds(30), token);
        await Task.Delay(100, token).ConfigureAwait(false);
        bool pendingAtTrigger = !read.IsCompleted;
        Stopwatch sw = Stopwatch.StartNew();
        pipes.DisposeStandardOutput();
        var result = await ObserveSettledAsync(
            read, sw, pendingAtTrigger).ConfigureAwait(false);
        await KillAndWaitAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P4PendingWriteDisposeAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.WithPythonPidFile(
                    "import time\ntime.sleep(120)\n", marker)]));
        await using var pipes = StartPipes(process, adapter);
        byte[] block = new byte[64 * 1024];
        Task writer = Task.CompletedTask;
        bool wasPending = false;
        Stopwatch search = Stopwatch.StartNew();
        while (search.Elapsed < TimeSpan.FromSeconds(30))
        {
            writer = WriteOnceAsync(pipes.StandardInput, block, token);
            Task completed = await Task.WhenAny(
                writer, Task.Delay(TimeSpan.FromSeconds(1), token)).ConfigureAwait(false);
            if (completed != writer)
            {
                wasPending = true;
                break;
            }
            await writer.ConfigureAwait(false);
        }
        Stopwatch sw = Stopwatch.StartNew();
        bool pendingAtTrigger = !writer.IsCompleted;
        pipes.DisposeStandardInput();
        var result = await ObserveSettledAsync(
            writer, sw, pendingAtTrigger).ConfigureAwait(false);
        result["write-was-pending-at-least-1s"] = wasPending;
        await KillAndWaitAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P4ProcessDisposeAsync(
        Container container, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using ProbePipes pipes = StartPipes(process, StreamAdapter.Exact);
        InContainerPidResolution resolved = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        var result = new Dictionary<string, object?>();
        AddPidResolutionEvidence(result, resolved);
        EventProcessResult? alive = null;
        await ProbeDecisions.RunP4ProcessDisposeSequenceAsync(
            process.Dispose,
            async () =>
            {
                if (!resolved.Found || resolved.Pid is null)
                    return;
                uint pid = resolved.Pid.Value;
                alive = await RunEventAsync(
                    container, ["bash", "-c", $"test -r /proc/{pid}/comm"], token)
                    .ConfigureAwait(false);
            },
            pipes.DisposeStandardInput).ConfigureAwait(false);
        if (resolved.Found && resolved.Pid is not null && alive is not null)
        {
            uint pid = resolved.Pid.Value;
            EventProcessResult kill = await RunEventAsync(
                container, ProbeDecisions.InContainerSignalCommand(pid, 9), token)
                .ConfigureAwait(false);
            result["helper-alive-after-process-dispose"] = alive.ExitCode == 0;
            result["kill-exit"] = kill.ExitCode;
            result["kill-timed-out"] = kill.TimedOut;
        }
        return result;
    }

    private static async Task<Dictionary<string, object?>> P4PostExitReadAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.Read("source.py", marker), "1048576"]));
        await using ProbePipes pipes = StartPipes(process, adapter);
        bool exitedBeforeRead = await SettledAsync(process.Exited, TimeSpan.FromSeconds(10))
            .ConfigureAwait(false);
        byte[] data = new byte[1024 * 1024];
        int read = await ProbeStreamHelpers.ReadExactlyAsync(
            pipes.StandardOutput,
            data,
            TimeSpan.FromSeconds(10),
            token).ConfigureAwait(false);
        if (!exitedBeforeRead)
            await SettledAsync(process.Exited, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await KillAndWaitAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return new()
        {
            ["exited-before-read"] = exitedBeforeRead,
            ["bytes-after-exited"] = read,
            ["all-bytes"] = read == data.Length
        };
    }

    private static async Task<Dictionary<string, object?>> P4ExitEventsAsync(
        Container container, CancellationToken token)
    {
        var measurements = new Dictionary<string, object?>();
        string normalMarker = ProbeProcesses.NewHelperMarker();
        await ProbeDecisions.AddGuardedCaseAsync(
            measurements,
            "normal",
            () => P4ExitCaseAsync(
                container,
                ["python3", "-I", "-S", "-c",
                    ProbeScripts.WithPythonPidFile(
                        "raise SystemExit(0)\n", normalMarker)],
                normalMarker,
                token),
            P4CaseFailure).ConfigureAwait(false);
        string signalMarker = ProbeProcesses.NewHelperMarker();
        await ProbeDecisions.AddGuardedCaseAsync(
            measurements,
            "signal-support",
            () => P4SignalSupportAsync(container, signalMarker, token),
            P4CaseFailure).ConfigureAwait(false);
        string inContainerMarker = ProbeProcesses.NewHelperMarker();
        await ProbeDecisions.AddGuardedCaseAsync(
            measurements,
            "in-container-kill",
            () => P4ExitCaseInContainerAsync(
                container,
                ["python3", "-I", "-S", "-c",
                    ProbeScripts.WithPythonPidFile(
                        "import time\ntime.sleep(120)\n", inContainerMarker)],
                inContainerMarker,
                token),
            P4CaseFailure).ConfigureAwait(false);
        string abortMarker = ProbeProcesses.NewHelperMarker();
        await ProbeDecisions.AddGuardedCaseAsync(
            measurements,
            "abort",
            () => P4ExitCaseAsync(
                container,
                ["python3", "-I", "-S", "-c",
                    ProbeScripts.WithPythonPidFile(
                        "import os\nos.abort()\n", abortMarker)],
                abortMarker,
                token),
            P4CaseFailure).ConfigureAwait(false);
        return measurements;
    }

    private static async Task<Dictionary<string, object?>> P4ExitCaseAsync(
        Container container,
        IReadOnlyList<string> command,
        string marker,
        CancellationToken token)
    {
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(container, command));
        await using ProbePipes pipes = StartPipes(process, StreamAdapter.Exact);
        bool fired = false;
        int code = -1;
        try
        {
            code = await process.WaitForExitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            fired = true;
        }
        catch (TimeoutException)
        {
        }
        if (!fired)
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return new() { ["measured"] = true, ["exited"] = fired, ["exit-code"] = code };
    }

    private static async Task<Dictionary<string, object?>> P4SignalSupportAsync(
        Container container, string marker, CancellationToken token)
    {
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container,
            ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.WithPythonPidFile(
                    "import time\ntime.sleep(120)\n", marker)]));
        await using ProbePipes pipes = StartPipes(process, StreamAdapter.Exact);
        await Task.Delay(100, token).ConfigureAwait(false);
        bool supported = false;
        Exception? failure = null;
        try
        {
            process.Native.Signal(Signal.SIGKILL);
            supported = true;
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        bool exitedAfterSignal = await SettledAsync(process.Exited, TimeSpan.FromSeconds(5))
            .ConfigureAwait(false);
        int? exitCodeAfterSignal = process.Exited.IsCompletedSuccessfully
            ? process.Exited.Result
            : null;
        await KillAndWaitAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        bool exitedAfterTeardown = process.Exited.IsCompleted;
        int? exitCodeAfterTeardown = process.Exited.IsCompletedSuccessfully
            ? process.Exited.Result
            : null;
        Dictionary<string, object?> result = ProbeDecisions.P4SignalSupportEvidence(
            supported,
            exitedAfterSignal,
            exitCodeAfterSignal,
            exitedAfterTeardown,
            exitCodeAfterTeardown);
        if (failure is not null)
        {
            result["hresult"] = ProbeOperationException.Root(failure).HResult;
            result["operation"] = "signal-support";
        }
        return result;
    }

    private static async Task<Dictionary<string, object?>> P4ExitCaseInContainerAsync(
        Container container, IReadOnlyList<string> command, string marker, CancellationToken token)
    {
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(container, command));
        process.Start();
        await Task.Delay(100, token).ConfigureAwait(false);
        InContainerPidResolution resolved = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        if (!resolved.Found || resolved.Pid is null)
        {
            await KillAndWaitAsync(
                container, process, null, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var failure = new Dictionary<string, object?> { ["measured"] = false };
            AddPidResolutionEvidence(failure, resolved);
            return failure;
        }
        EventProcessResult kill = await RunEventAsync(
            container, ProbeDecisions.InContainerSignalCommand(resolved.Pid.Value, 9), token)
            .ConfigureAwait(false);
        bool fired = false;
        int code = -1;
        try
        {
            code = await process.WaitForExitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            fired = true;
        }
        catch (TimeoutException)
        {
        }
        if (!fired)
            await KillAndWaitAsync(
                container, process, null, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var result = new Dictionary<string, object?>
        {
            ["measured"] = true,
            ["kill-exit"] = kill.ExitCode,
            ["kill-timed-out"] = kill.TimedOut,
            ["exited"] = fired,
            ["exit-code"] = code
        };
        AddPidResolutionEvidence(result, resolved);
        return result;
    }

    private static Dictionary<string, object?> P4CaseFailure(Exception ex)
    {
        var result = new Dictionary<string, object?> { ["measured"] = false };
        RecordException(result, ex);
        return result;
    }

    private static ProbePipes StartPipes(ProbeProcess process, StreamAdapter adapter)
    {
        process.Start();
        return ProbeStreamHelpers.Open(process.Native, adapter);
    }

    private static async Task<Dictionary<string, object?>> PidPositiveControlAsync(
        Container container, string variant, CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        string[] command = variant == "python"
            ? ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]
            : [
                "perl", "-e",
                ProbeScripts.WithPerlPidFile(
                    "binmode STDIN; while (read(STDIN, my $byte, 4096)) { }\n", marker)
            ];
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(container, command));
        ProbePipes? pipes = null;
        var result = new Dictionary<string, object?>();
        try
        {
            pipes = StartPipes(process, StreamAdapter.Exact);
            InContainerPidResolution resolution =
                await ProbeProcesses.ResolveInContainerPidAsync(
                    container, marker, token).ConfigureAwait(false);
            AddPidResolutionEvidence(result, resolution);
            result["result"] = resolution.Found ? "found" : "not-found";
        }
        catch (Exception ex)
        {
            result["result"] = "not-found";
            RecordException(result, ex);
        }
        finally
        {
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5))
                .ConfigureAwait(false);
            if (pipes is not null)
                await pipes.DisposeAsync().ConfigureAwait(false);
        }
        return result;
    }

    private static async Task ReadHashedAsync(
        IProbeReader reader, IncrementalHash hash, int count, TimeSpan timeout,
        CancellationToken token)
    {
        byte[] buffer = new byte[64 * 1024];
        int remaining = count;
        while (remaining > 0)
        {
            int read = await ProbeStreamHelpers.ReadAsync(
                reader,
                buffer.AsMemory(0, Math.Min(buffer.Length, remaining)),
                timeout,
                token).ConfigureAwait(false);
            if (read == 0)
                throw new ProbeOperationException(
                    reader.Operation, new EndOfStreamException());
            hash.AppendData(buffer.AsSpan(0, read));
            remaining -= read;
        }
    }

    private static async Task WriteRepeatedAsync(
        IProbeWriter writer, byte[] block, int count, IncrementalHash? source,
        TimeSpan timeout, CancellationToken token)
    {
        int remaining = count;
        while (remaining > 0)
        {
            int current = Math.Min(block.Length, remaining);
            source?.AppendData(block.AsSpan(0, current));
            await ProbeStreamHelpers.WriteAndFlushAsync(
                writer, block.AsMemory(0, current), timeout, token).ConfigureAwait(false);
            remaining -= current;
        }
    }

    private static async Task WriteOnceAsync(
        IProbeWriter writer, ReadOnlyMemory<byte> block, CancellationToken token)
    {
        await writer.WriteAsync(block, token).ConfigureAwait(false);
        await writer.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, object?>> ObserveSettledAsync(
        Task task, Stopwatch sw, bool pendingAtTrigger, TimeSpan? timeout = null)
    {
        bool settledAfterTrigger = pendingAtTrigger &&
            await SettledAsync(
                task, timeout ?? TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        sw.Stop();
        Exception? taskFailure = task.Exception?.GetBaseException();
        int? settlementHResult = taskFailure is null
            ? null
            : ProbeOperationException.Root(taskFailure).HResult;
        ProbePendingSettlement settlement =
            ProbeDecisions.ClassifyPendingSettlement(
                pendingAtTrigger, settledAfterTrigger, settlementHResult);
        var result = new Dictionary<string, object?>
        {
            ["pending-at-trigger"] = pendingAtTrigger,
            ["measured"] = settlement != ProbePendingSettlement.NotMeasured,
            ["settled"] = settlement == ProbePendingSettlement.Settled,
            ["settlement"] = settlement.ToString(),
            ["elapsed-ms"] = sw.Elapsed.TotalMilliseconds,
            ["faulted"] = task.IsFaulted
        };
        if (taskFailure is not null)
            RecordException(result, taskFailure);
        return result;
    }

    private static void AddPidResolutionEvidence(
        Dictionary<string, object?> target,
        InContainerPidResolution resolution,
        string prefix = "pid")
    {
        target[$"{prefix}-verified"] = resolution.Found;
        target[$"{prefix}-resolution-exit"] = resolution.ExitCode;
        target[$"{prefix}-resolution-timed-out"] = resolution.TimedOut;
        target[$"{prefix}-resolution-failure"] = resolution.Failure;
    }

    private static async Task<bool> SettledAsync(Task task, TimeSpan timeout)
    {
        try
        {
            await task.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static long ProcessMemory()
    {
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        current.Refresh();
        return current.PrivateMemorySize64;
    }

    private static bool P3Pass(Dictionary<string, object?> item)
    {
        return Equals(item.GetValueOrDefault("measured"), true) &&
               item.GetValueOrDefault("one-byte") is Dictionary<string, object?> one &&
               item.GetValueOrDefault("throughput") is Dictionary<string, object?> throughput &&
               item.GetValueOrDefault("stall") is Dictionary<string, object?> stall &&
               !Equals(item.GetValueOrDefault("deadlock"), true) &&
               !Equals(item.GetValueOrDefault("corrupt"), true) &&
               one["p99-ms"] is not null &&
               Convert.ToDouble(one["p99-ms"], CultureInfo.InvariantCulture) <= 100 &&
               Equals(throughput["hash-equal"], true) &&
               Convert.ToDouble(throughput["mib-per-second"], CultureInfo.InvariantCulture) >= 1 &&
               Equals(stall["blocked"], true) &&
               Convert.ToInt64(stall["memory-growth-bytes"], CultureInfo.InvariantCulture) <= 96 * 1024 * 1024 &&
               Equals(stall["hash-equal"], true);
    }

    private static bool P3Severe(Dictionary<string, object?> item) =>
        Equals(item.GetValueOrDefault("measured"), true) &&
        (Equals(item.GetValueOrDefault("deadlock"), true) ||
         Equals(item.GetValueOrDefault("corrupt"), true) ||
         Convert.ToDouble(
             item.GetValueOrDefault("stall-memory-growth"),
             CultureInfo.InvariantCulture) > 256 * 1024 * 1024d);

    private static async Task KillAndWaitAsync(
        Container container,
        ProbeProcess process,
        ProbePipes? pipes,
        string marker,
        TimeSpan timeout) =>
        await ProbeStreamHelpers.StopHelperAsync(
            container, process, pipes, marker, timeout).ConfigureAwait(false);

    private static bool P4Settled(object? value) =>
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("measured"), true) &&
        Equals(item.GetValueOrDefault("settled"), true);

    private static bool P4AdapterPass(Dictionary<string, object?> adapter) =>
        (P4Settled(adapter["read-kill"]) || P4Settled(adapter["read-dispose"])) &&
        P4Settled(adapter["write-dispose"]) &&
        Equals(P4Dictionary(adapter["write-dispose"])?
            .GetValueOrDefault("write-was-pending-at-least-1s"), true);

    private static bool P4AdapterMeasured(Dictionary<string, object?> adapter) =>
        P4Measured(adapter["read-kill"]) &&
        P4Measured(adapter["read-dispose"]) &&
        P4Measured(adapter["write-dispose"]) &&
        Equals(P4Dictionary(adapter["write-dispose"])?
            .GetValueOrDefault("write-was-pending-at-least-1s"), true);

    private static bool P4Measured(object? value) =>
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("measured"), true);

    private static Dictionary<string, object?>? P4Dictionary(object? value) =>
        value as Dictionary<string, object?>;

    private static async Task<EventProcessResult> RunEventAsync(
        Container container, IReadOnlyList<string> command, CancellationToken token) =>
        await ProbeProcesses.RunEventAsync(container, command, TimeSpan.FromSeconds(20), token: token)
            .ConfigureAwait(false);

    internal static void DeleteContainer(Container container)
    {
        try
        {
            if (container.State == ContainerState.Running)
                container.Stop(Signal.SIGKILL, TimeSpan.FromSeconds(10));
        }
        catch
        {
        }
        try { container.Delete(DeleteContainerOption.Force); } catch { }
        container.Dispose();
    }

    internal static string AdapterName(StreamAdapter adapter) =>
        adapter switch
        {
            StreamAdapter.Managed => "A",
            StreamAdapter.Raw => "B",
            StreamAdapter.Exact => "C",
            _ => throw new ArgumentOutOfRangeException(nameof(adapter))
        };

    private static void RecordFailure(string step, Dictionary<string, object?> measurements, Exception ex)
    {
        Exception root = ProbeOperationException.Root(ex);
        measurements["failure"] = EvidenceSanitizer.SanitizeCurrent(root.GetType().Name);
        measurements["failure-operation"] = ProbeOperationException.Find(ex)?.Operation;
        measurements["failure-hresult"] = root.HResult;
        if (FindPwrpEndOfStream(ex) is { } eof)
            measurements["failure-eof-label"] = eof.Label;
    }

    private static void RecordException(Dictionary<string, object?> target, Exception ex)
    {
        Exception root = ProbeOperationException.Root(ex);
        target["error"] = EvidenceSanitizer.SanitizeCurrent(root.GetType().Name);
        target["operation"] = ProbeOperationException.Find(ex)?.Operation;
        target["hresult"] = root.HResult;
        if (FindPwrpEndOfStream(ex) is { } eof)
            target["eof-label"] = eof.Label;
    }

    private static PwrpEndOfStreamException? FindPwrpEndOfStream(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is PwrpEndOfStreamException eof)
                return eof;
        return null;
    }

    private static async Task<ProbeStepOutcome> CompleteAsync(
        string step, string result, IReadOnlyDictionary<string, object?> measurements,
        object? imageDigest)
    {
        string json = await ProbeEvidenceWriter.AppendAsync(
            step, result, measurements, imageDigest, CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(json);
        return new(result == "PASS" ? 0 : 1, step, result);
    }
}

internal sealed record ProbeStepOutcome(int ExitCode, string Step, string Result);
