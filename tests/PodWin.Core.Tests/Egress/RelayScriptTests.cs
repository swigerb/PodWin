/// <summary>
/// A-550-8 API contract: <c>RelayScripts.PythonResourceName</c> =
/// <c>PodWin.Core.Egress.Relay.relay.py</c>, <c>RelayScripts.PerlResourceName</c> =
/// <c>PodWin.Core.Egress.Relay.relay.pl</c>, and
/// <c>RelayScripts.Argv(byte variant, ushort port)</c> returns the exact argv
/// for PWRP variant 1 (python3) or variant 2 (perl).
/// The <c>-c</c>/<c>-e</c> argument is the loaded script text.
/// </summary>
using System.Text;
using System.Text.RegularExpressions;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class RelayScriptTests
{
    private const string headerLine =
        "# PodWin sandbox HTTPS relay (PWRP/1). Sent by PodWin; not a configuration file.";
    private const string attributesLine =
        "src/PodWin.Core/Egress/Relay/* text eol=lf";

    private sealed record Script(string Name, byte[] Bytes)
    {
        public string Text { get; } = Encoding.ASCII.GetString(Bytes);
    }

    private sealed record HttpResponse(
        byte Code,
        string Name,
        int Status,
        string Phrase,
        string Body);

    private static readonly HttpResponse[] httpResponses =
    [
        new(1, "NotAllowed", 403, "Forbidden",
            "PodWin blocked this connection: the host is not an allowed destination for this sandbox. Only the person who uses this PC can allow it, in PodWin settings, for new sandboxes."),
        new(2, "PortNotAllowed", 403, "Forbidden",
            "PodWin allows only port 443."),
        new(3, "IpLiteral", 403, "Forbidden",
            "PodWin allows host names only, not IP addresses."),
        new(4, "InvalidName", 403, "Forbidden",
            "PodWin couldn't read that host name."),
        new(5, "NonPublicAddress", 403, "Forbidden",
            "PodWin blocked this connection: the host name resolves to a private or reserved address."),
        new(6, "ResolveFailed", 502, "Bad Gateway",
            "PodWin couldn't resolve that host name."),
        new(7, "ConnectFailed", 502, "Bad Gateway",
            "PodWin couldn't connect to that destination."),
        new(8, "StreamLimit", 503, "Service Unavailable",
            "PodWin is at its connection limit for this sandbox. Try again shortly."),
        new(9, "ByteLimit", 503, "Service Unavailable",
            "This sandbox has used its network data allowance."),
        new(15, "RelayShutdown", 503, "Service Unavailable",
            "PodWin's network relay is shutting down."),
        new(13, "PlainHttp", 403, "Forbidden",
            "PodWin allows only HTTPS through CONNECT to approved destinations."),
        new(14, "BadRequest", 400, "Bad Request",
            "PodWin couldn't read that proxy request.")
    ];

    [Fact]
    public void ScriptsAreEmbeddedAsciiBoundedAndHeaded()
    {
        foreach (Script script in LoadScripts())
        {
            Assert.True(script.Bytes.Length <= 16_384,
                $"{script.Name} exceeds 16,384 bytes.");
            Assert.DoesNotContain((byte)'\r', script.Bytes);
            Assert.All(script.Bytes, value =>
                Assert.True(value <= 0x7f, $"{script.Name} is not ASCII-only."));
            Assert.True(
                script.Text.TrimEnd('\n').Split('\n')
                    .Length <= 250,
                $"{script.Name} exceeds 250 lines.");

            int newline = script.Text.IndexOf('\n');
            Assert.True(newline > 0, $"{script.Name} has no LF after the first line.");
            Assert.Equal(headerLine, script.Text[..newline]);
        }
    }

    [Fact]
    public void NoRelayMessageSendsAnAgentToATool()
    {
        foreach (Script script in LoadScripts())
        {
            Assert.DoesNotContain("request_destination", script.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("MCP", script.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ScriptsListenOnlyOnLoopbackAndNeverDialOut()
    {
        foreach (Script script in LoadScripts())
        {
            Assert.Contains("127.0.0.1", script.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("0.0.0.0", script.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("SO_REUSEADDR", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SO_REUSEPORT", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("AF_INET6", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("::1", script.Text, StringComparison.Ordinal);

            Assert.DoesNotContain(".connect(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("connect(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("create_connection(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("getaddrinfo", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("gethostbyname", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("inet_aton", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sockaddr_in", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sendto(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sendmsg(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PeerAddr", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PeerHost", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PeerPort", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Net::DNS", script.Text, StringComparison.OrdinalIgnoreCase);

            Assert.DoesNotContain("os.environ", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("os.getenv", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("$ENV{", script.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("ENV{", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("%ENV", script.Text, StringComparison.Ordinal);

            Assert.DoesNotContain("builtins.open(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("os.open(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sysopen ", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("IO::File", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("open(", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Path(", script.Text, StringComparison.OrdinalIgnoreCase);

            MatchCollection ipv4 = Regex.Matches(
                script.Text,
                @"(?<![\d.])\d{1,3}(?:\.\d{1,3}){3}(?![\d.])",
                RegexOptions.CultureInvariant);
            Assert.All(ipv4, match =>
                Assert.Equal("127.0.0.1", match.Value));

            Assert.True(
                Regex.IsMatch(
                    script.Text,
                    @"(?:\.listen\s*\(\s*64\s*\)|Listen\s*=>\s*64\b)",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
                $"{script.Name} must listen with backlog 64.");
            Assert.True(
                Regex.IsMatch(
                    script.Text,
                    @"(?:bind\s*\([^;\r\n]*127\.0\.0\.1|LocalAddr\s*(?:=>|=)[^;\r\n]*127\.0\.0\.1)",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
                $"{script.Name} must bind or construct its listener on 127.0.0.1.");
        }
    }

    [Fact]
    public void ScriptsDiscardOnlyFramesForRetiredStreamIds()
    {
        Script python = Assert.Single(LoadScripts(), script => script.Name == "relay.py");
        Assert.Matches(
            new Regex(
                @"client = self\.streams\.get\(stream\)\s+" +
                @"if client is None:\s+if stream < self\.next_stream: return None\s+" +
                @"raise InvalidHostFrame",
                RegexOptions.CultureInvariant),
            python.Text);

        Script perl = Assert.Single(LoadScripts(), script => script.Name == "relay.pl");
        Assert.Matches(
            new Regex(
                @"my \$client = \$streams\{\$stream\};\s+" +
                @"unless \(\$client\) \{ return if \$stream < \$next; invalid\(\); \}",
                RegexOptions.CultureInvariant),
            perl.Text);
    }

    [Fact]
    public void ScriptsResetLocallyDroppedOpenStreams()
    {
        Script python = Assert.Single(LoadScripts(), script => script.Name == "relay.py");
        Assert.Contains(
            "if notify and client[\"id\"] is not None: self.send_frame(7, client[\"id\"], " +
            "bytes((REASONS[\"DestinationError\"],)))",
            python.Text,
            StringComparison.Ordinal);
        Assert.Equal(1, new Regex(
            @"self\.drop\(client, True\)",
            RegexOptions.CultureInvariant).Count(python.Text));

        Script perl = Assert.Single(LoadScripts(), script => script.Name == "relay.pl");
        Assert.Contains(
            "$enqueue_frame->(7, $client->{id}, pack(\"C\", $REASONS{DestinationError})) " +
            "if $notify && defined $client->{id};",
            perl.Text,
            StringComparison.Ordinal);
        Assert.Equal(1, new Regex(
            @"\$drop->\(\$client, 1\)",
            RegexOptions.CultureInvariant).Count(perl.Text));
    }

    [Fact]
    public void PythonShutdownFailuresDropTheClientWithReset()
    {
        Script python = Assert.Single(LoadScripts(), script => script.Name == "relay.py");
        string[] lines = python.Text.Split('\n');
        int calls = 0;

        for (int line = 0; line < lines.Length; line++)
        {
            if (!lines[line].Contains("shutdown(", StringComparison.Ordinal))
                continue;

            calls++;
            Assert.True(
                lines[line].TrimStart().StartsWith(
                    "try:", StringComparison.Ordinal),
                $"relay.py line {line + 1} calls shutdown outside a try block.");
            Assert.True(
                line + 1 < lines.Length &&
                lines[line + 1].TrimStart().StartsWith(
                    "except OSError:", StringComparison.Ordinal) &&
                lines[line + 1].Contains(
                    "not client[\"client_close\"]", StringComparison.Ordinal),
                $"relay.py line {line + 1} does not handle shutdown OSError.");
            Assert.True(
                line + 1 < lines.Length &&
                lines[line + 1].Contains(
                    "self.drop(client,", StringComparison.Ordinal),
                $"relay.py line {line + 1} does not drop the affected client.");
        }

        Assert.True(calls > 0, "relay.py contains no shutdown calls.");
    }

    [Fact]
    public void PythonRetriesSpuriousClientReadiness()
    {
        Script python = Assert.Single(
            LoadScripts(), script => script.Name == "relay.py");
        string[] run = PythonBlock(
            python.Text.Split('\n'), "def run(self):");

        AssertPythonBlockingRetry(run, "self.read_client(client)");
        AssertPythonBlockingRetry(run, "self.write_client(client)");
    }

    [Theory]
    [InlineData("relay.py")]
    [InlineData("relay.pl")]
    public void ScriptsDropAClientAfterItsClosedOutputDrains(string name)
    {
        Script script = Assert.Single(
            LoadScripts(), candidate => candidate.Name == name);

        if (name == "relay.py")
            AssertPythonDropsDrainedClosedClient(script.Text);
        else
            AssertPerlDropsDrainedClosedClient(script.Text);
    }

    [Theory]
    [InlineData("relay.py")]
    [InlineData("relay.pl")]
    public void ScriptsRetainClientEofUntilQueuedOutputDrains(string name)
    {
        Script script = Assert.Single(
            LoadScripts(), candidate => candidate.Name == name);

        if (name == "relay.py")
            AssertPythonRetainsClientEofOutput(script.Text);
        else
            AssertPerlRetainsClientEofOutput(script.Text);
    }

    [Theory]
    [InlineData("relay.py")]
    [InlineData("relay.pl")]
    public void ScriptsStartBoundedDrainWhenBothSidesClose(string name)
    {
        Script script = Assert.Single(
            LoadScripts(), candidate => candidate.Name == name);

        if (name == "relay.py")
            AssertPythonStartsBoundedDrain(script.Text);
        else
            AssertPerlStartsBoundedDrain(script.Text);
    }

    [Theory]
    [InlineData("relay.py")]
    [InlineData("relay.pl")]
    public void ScriptsExpireBoundedDrainWithoutNotifyingHost(string name)
    {
        Script script = Assert.Single(
            LoadScripts(), candidate => candidate.Name == name);

        if (name == "relay.py")
            AssertPythonExpiresBoundedDrain(script.Text);
        else
            AssertPerlExpiresBoundedDrain(script.Text);
    }

    [Fact]
    public void PerlRelayIgnoresSigpipe()
    {
        Script perl = Assert.Single(LoadScripts(), script => script.Name == "relay.pl");
        int handler = perl.Text.IndexOf("$SIG{PIPE} = 'IGNORE';", StringComparison.Ordinal);
        Assert.True(handler >= 0, "relay.pl must ignore SIGPIPE.");
        Assert.True(handler < perl.Text.IndexOf("sub frame", StringComparison.Ordinal));
    }

    [Fact]
    public void PerlRelayAcceptsAfterReadyClientsAreServiced()
    {
        Script perl = Assert.Single(
            LoadScripts(), script => script.Name == "relay.pl");
        string loop = ExtractBraceBlock(perl.Text, "while (1)");
        int read = loop.IndexOf(
            "$read_client->($client);", StringComparison.Ordinal);
        int write = loop.IndexOf(
            "$write_client->($client);", StringComparison.Ordinal);
        int accept = loop.IndexOf("$accept->()", StringComparison.Ordinal);

        Assert.True(read >= 0, "relay.pl does not service ready clients.");
        Assert.True(write >= 0, "relay.pl does not service writable clients.");
        Assert.True(accept > read, "relay.pl accepts before servicing ready reads.");
        Assert.True(accept > write, "relay.pl accepts before servicing ready writes.");
    }

    [Fact]
    public void PerlRelayDropsClientsOnlyFromStableSnapshots()
    {
        Script perl = Assert.Single(
            LoadScripts(), script => script.Name == "relay.pl");
        string loop = ExtractBraceBlock(perl.Text, "while (1)");

        Assert.DoesNotMatch(
            new Regex(
                @"for\s+my\s+\$client\s*\(\s*@clients\s*\)",
                RegexOptions.CultureInvariant),
            loop);
        Assert.DoesNotMatch(
            new Regex(
                @"\$(?:read_client|write_client)->\(\$_\)\s+for\s+grep" +
                @"\s*\{[^\r\n]*\}\s*@clients",
                RegexOptions.CultureInvariant),
            loop);
        AssertPerlSnapshotLoop(loop, "read_clients", "$read_client");
        AssertPerlSnapshotLoop(loop, "write_clients", "$write_client");

        string expiry = ExtractBraceBlock(
            loop, "for my $client (@client_snapshot)");
        Assert.Contains(
            "next unless grep { $_ == $client } @clients;",
            expiry,
            StringComparison.Ordinal);

        string drop = ExtractBraceBlock(perl.Text, "my $drop = sub");
        Assert.Contains(
            "return unless grep { $_ == $client } @clients;",
            drop,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PythonRelayNeverIteratesTheLiveClientList()
    {
        Script python = Assert.Single(
            LoadScripts(), script => script.Name == "relay.py");

        Assert.DoesNotMatch(
            new Regex(
                @"\bfor\s+[A-Za-z_]\w*\s+in\s+self\.clients\b",
                RegexOptions.CultureInvariant),
            python.Text);
        Assert.True(
            Regex.Count(
                python.Text,
                @"\bfor\s+[A-Za-z_]\w*\s+in\s+list\(self\.clients\)",
                RegexOptions.CultureInvariant) >= 5,
            "relay.py must iterate stable client-list copies.");
        string[] drop = PythonBlock(
            python.Text.Split('\n'), "def drop(self, client, notify=False):");
        Assert.Contains(
            "if client in self.clients: self.clients.remove(client)",
            string.Join('\n', drop),
            StringComparison.Ordinal);
    }

    [Fact]
    public void PerlRelayReadAgainDoesNotDropTheClient()
    {
        Script perl = Assert.Single(
            LoadScripts(), script => script.Name == "relay.pl");
        string read = ExtractBraceBlock(perl.Text, "my $read_client = sub");
        string failedRead = ExtractBraceBlock(
            read, "unless (defined $size)");
        int again = failedRead.IndexOf(
            "return if $!{EAGAIN};", StringComparison.Ordinal);
        int drop = failedRead.IndexOf(
            "$drop->($client, 1)", StringComparison.Ordinal);

        Assert.True(
            again >= 0,
            "relay.pl must ignore a transient EAGAIN client read.");
        Assert.True(
            drop > again,
            "relay.pl must return on EAGAIN before dropping the client.");
    }

    [Fact]
    public void ScriptsCarryProtocolConstants()
    {
        foreach (Script script in LoadScripts())
        {
            Assert.Contains("PWRP", script.Text, StringComparison.Ordinal);
            Assert.Contains("16384", script.Text, StringComparison.Ordinal);
            Assert.Contains("131072", script.Text, StringComparison.Ordinal);
            Assert.Matches(
                new Regex(@"\b64\b", RegexOptions.CultureInvariant),
                script.Text);

            foreach (HttpResponse response in httpResponses)
            {
                Assert.Contains(response.Name, script.Text, StringComparison.Ordinal);
                Assert.Matches(
                    new Regex(
                        $@"(?<!\d){response.Code}(?!\d)",
                        RegexOptions.CultureInvariant),
                    script.Text);
            }
        }
    }

    [Fact]
    public void ScriptResponsesMatchSpecTable()
    {
        foreach (Script script in LoadScripts())
        {
            foreach (HttpResponse response in httpResponses)
            {
                Assert.Contains("HTTP/1.1 ", script.Text, StringComparison.Ordinal);
                Assert.Contains(
                    $"{response.Status} {response.Phrase}",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "X-PodWin-Reason: ",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "Content-Type: text/plain",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "Content-Length: ",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "Connection: close",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Contains(
                    response.Body,
                    script.Text,
                    StringComparison.Ordinal);
            }

            Assert.Contains("PWRP", script.Text, StringComparison.Ordinal);

            if (script.Name == "relay.py")
            {
                Assert.Contains("os.read(0,", script.Text, StringComparison.Ordinal);
                Assert.Contains(
                    "hello = b\"PWRP\" + struct.pack(\"!BBBBHI\", 1, 2, 1, 0, port, os.getpid())",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Matches(
                    new Regex(
                        @"(?:sys\.exit|raise\s+SystemExit|exit)\s*\(?\s*0\s*\)?",
                        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
                    script.Text);
            }
            else
            {
                Assert.Contains(
                    "frame(1, 0, pack(\"a4CCCCnN\", \"PWRP\", 1, 2, 2, 0, $port, $$))",
                    script.Text,
                    StringComparison.Ordinal);
                Assert.Matches(
                    new Regex(
                        @"exit\s*\(?\s*0\s*\)?",
                        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
                    script.Text);
            }
        }
    }

    [Fact]
    public void LaunchArgvIsExact()
    {
        Script python = Assert.Single(LoadScripts(), script => script.Name == "relay.py");
        Script perl = Assert.Single(LoadScripts(), script => script.Name == "relay.pl");
        Assert.Equal(
            ["python3", "-I", "-S", "-u", "-c", python.Text, "pwrp1", "23456"],
            RelayScripts.Argv(1, 23456));
        Assert.Equal(
            ["perl", "-e", perl.Text, "--", "pwrp1", "23456"],
            RelayScripts.Argv(2, 23456));
    }

    [Fact]
    public void RelayResourcesAreLfOnlyAsLoaded()
    {
        foreach (Script script in LoadScripts())
        {
            Assert.DoesNotContain((byte)'\r', script.Bytes);
            Assert.DoesNotContain('\r', script.Text);
        }

        Assert.Contains(
            attributesLine,
            SourceTree.Read(".gitattributes"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void RelayScriptsValidateArgumentsAndExitCleanly()
    {
        foreach (Script script in LoadScripts())
        {
            Assert.Contains("pwrp1", script.Text, StringComparison.Ordinal);
            Assert.Contains("1024", script.Text, StringComparison.Ordinal);
            Assert.Contains("65535", script.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("sys.stderr", script.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("STDERR", script.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("warn ", script.Text, StringComparison.OrdinalIgnoreCase);
        }

        Script python = Assert.Single(LoadScripts(), script => script.Name == "relay.py");
        Assert.Contains("sys.version_info", python.Text, StringComparison.Ordinal);
        Assert.Contains("sys.version_info < (3, 6)", python.Text, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(
                @"(?:exit|raise\s+SystemExit|sys\.exit)\s*\(?\s*3\s*\)?",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
            python.Text);
        Assert.Matches(
            new Regex(
                @"(?:exit|raise\s+SystemExit|sys\.exit)\s*\(?\s*4\s*\)?",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
            python.Text);

        Script perl = Assert.Single(LoadScripts(), script => script.Name == "relay.pl");
        foreach (string module in new[]
                 {
                     "IO::Socket::INET", "IO::Select", "POSIX", "Fcntl"
                 })
            Assert.Contains(module, perl.Text, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(
                @"exit\s*\(?\s*[234]\s*\)?",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
            perl.Text);
        Assert.Contains("ListenFailed", perl.Text, StringComparison.Ordinal);
        Assert.Contains("18", perl.Text, StringComparison.Ordinal);

        foreach (Script script in LoadScripts())
        {
            Assert.Contains("ListenFailed", script.Text, StringComparison.Ordinal);
            Assert.Contains("18", script.Text, StringComparison.Ordinal);
            Assert.Matches(
                new Regex(
                    @"(?:exit|raise\s+SystemExit|sys\.exit)\s*\(?\s*2\s*\)?",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
                script.Text);
        }
    }

    private static void AssertPythonDropsDrainedClosedClient(string text)
    {
        string[] writer = PythonBlock(
            text.Split('\n'), "def write_client(self, client):");
        string[] drained = PythonBlock(
            writer, "if not client[\"output\"]:");
        string[] hostClose = PythonBlock(
            drained, "elif client[\"host_close\"]:");

        Assert.True(
            hostClose.Any(line =>
                line.Contains("shutdown(", StringComparison.Ordinal)),
            "write_client does not shut down the host side of the client.");
        Assert.True(
            hostClose.Any(line =>
                line.Contains(
                    "client[\"client_close\"]", StringComparison.Ordinal) &&
                line.Contains(
                    "self.drop(client)", StringComparison.Ordinal)),
            "write_client retains a client after both halves have closed.");
    }

    private static void AssertPythonRetainsClientEofOutput(string text)
    {
        string[] read = PythonBlock(
            text.Split('\n'), "def read_client(self, client):");
        string[] eof = PythonBlock(
            read, "if not data:");
        string[] stream = PythonBlock(
            eof,
            "if client[\"id\"] is not None and not client[\"close_sent\"]:");

        Assert.Contains(
            "self.send_frame(6, client[\"id\"])",
            string.Join('\n', stream),
            StringComparison.Ordinal);
        string drop = Assert.Single(
            stream,
            line => line.Contains(
                "self.drop(client)", StringComparison.Ordinal));
        Assert.Contains(
            "client[\"host_close\"]", drop, StringComparison.Ordinal);
        Assert.Contains(
            "not client[\"output\"]", drop, StringComparison.Ordinal);
    }

    private static void AssertPerlDropsDrainedClosedClient(string text)
    {
        string writer = ExtractBraceBlock(
            text, "my $write_client = sub");
        string drained = ExtractBraceBlock(
            writer, "unless (@{$client->{output}})");
        string hostClose = ExtractBraceBlock(
            drained, "elsif ($client->{host_close})");

        Assert.Contains(
            "shutdown(", hostClose, StringComparison.Ordinal);
        Assert.True(
            hostClose.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Any(statement =>
                    statement.Contains(
                        "$client->{client_close}", StringComparison.Ordinal) &&
                    statement.Contains(
                        "$drop->($client", StringComparison.Ordinal)),
            "relay.pl retains a client after both halves have closed.");
    }

    private static void AssertPerlRetainsClientEofOutput(string text)
    {
        string read = ExtractBraceBlock(
            text, "my $read_client = sub");
        string eof = ExtractBraceBlock(read, "unless ($size)");
        string stream = ExtractBraceBlock(
            eof,
            "if (defined $client->{id} && !$client->{close_sent})");

        Assert.Contains(
            "$enqueue_frame->(6, $client->{id})",
            stream,
            StringComparison.Ordinal);
        string drop = Assert.Single(
            stream.Split(';', StringSplitOptions.RemoveEmptyEntries),
            statement => statement.Contains(
                "$drop->($client)", StringComparison.Ordinal));
        Assert.Contains(
            "$client->{host_close}", drop, StringComparison.Ordinal);
        Assert.Contains(
            "!@{$client->{output}}", drop, StringComparison.Ordinal);
    }

    private static void AssertPythonStartsBoundedDrain(string text)
    {
        Assert.Contains(
            "MAX_PAYLOAD, INITIAL_WINDOW, STREAM_CAP, DRAIN_SECONDS " +
            "= 16384, 131072, 64, 30",
            text,
            StringComparison.Ordinal);

        string[] host = PythonBlock(
            text.Split('\n'), "def host_frame(self, kind, stream, payload):");
        string[] hostClose = PythonBlock(host, "elif kind == 6:");
        AssertPythonDrainAssignment(hostClose, "client_close");

        string[] read = PythonBlock(
            text.Split('\n'), "def read_client(self, client):");
        string[] eof = PythonBlock(read, "if not data:");
        AssertPythonDrainAssignment(eof, "host_close");
    }

    private static void AssertPythonDrainAssignment(
        string[] block, string otherClose)
    {
        string assignment = Assert.Single(
            block,
            line => line.Contains(
                "client[\"drain_at\"]", StringComparison.Ordinal) &&
                line.Contains(
                    "DRAIN_SECONDS", StringComparison.Ordinal));
        Assert.Contains(
            $"client[\"{otherClose}\"]",
            assignment,
            StringComparison.Ordinal);
        Assert.Contains(
            "client[\"output\"]",
            assignment,
            StringComparison.Ordinal);
    }

    private static void AssertPythonBlockingRetry(
        string[] block, string operation)
    {
        int call = Array.FindIndex(
            block,
            line => line.Trim() == "try: " + operation);
        Assert.True(call >= 0, $"relay.py is missing {operation}.");

        int retry = Array.FindIndex(
            block,
            call + 1,
            line => line.Trim() == "except BlockingIOError: pass");
        int fallback = Array.FindIndex(
            block,
            call + 1,
            line => line.TrimStart().StartsWith(
                "except (ConnectionError, OSError):",
                StringComparison.Ordinal));

        Assert.True(
            retry > call && retry < fallback,
            $"{operation} must retry BlockingIOError before dropping it.");
        Assert.Contains(
            "self.drop(client", fallback >= 0 ? block[fallback] : "",
            StringComparison.Ordinal);
    }

    private static void AssertPerlSnapshotLoop(
        string loop, string snapshot, string operation)
    {
        Assert.Matches(
            new Regex(
                @$"my @{snapshot} = grep \{{[^\r\n]*\}} @clients;",
                RegexOptions.CultureInvariant),
            loop);
        string ready = ExtractBraceBlock(
            loop, $"for my $client (@{snapshot})");
        Assert.Contains(
            "next unless grep { $_ == $client } @clients;",
            ready,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{operation}->($client);",
            ready,
            StringComparison.Ordinal);
    }

    private static void AssertPerlStartsBoundedDrain(string text)
    {
        Assert.Contains(
            "my $STREAM_CAP = 64; my $DRAIN_SECONDS = 30;",
            text,
            StringComparison.Ordinal);

        string host = ExtractBraceBlock(text, "my $host_frame = sub");
        string hostClose = ExtractBraceBlock(host, "elsif ($type == 6)");
        AssertPerlDrainAssignment(hostClose, "$client->{client_close}");

        string read = ExtractBraceBlock(text, "my $read_client = sub");
        string eof = ExtractBraceBlock(read, "unless ($size)");
        AssertPerlDrainAssignment(eof, "$client->{host_close}");
    }

    private static void AssertPerlDrainAssignment(
        string block, string otherClose)
    {
        string assignment = Assert.Single(
            block.Split(';', StringSplitOptions.RemoveEmptyEntries),
            statement =>
                statement.Contains(
                    "$client->{drain_at}", StringComparison.Ordinal) &&
                statement.Contains(
                    "$DRAIN_SECONDS", StringComparison.Ordinal));
        Assert.Contains(otherClose, assignment, StringComparison.Ordinal);
        Assert.Contains(
            "@{$client->{output}}",
            assignment,
            StringComparison.Ordinal);
    }

    private static void AssertPythonExpiresBoundedDrain(string text)
    {
        string[] run = PythonBlock(
            text.Split('\n'), "def run(self):");
        string expiry = Assert.Single(
            run,
            line => line.Contains(
                "client[\"drain_at\"]", StringComparison.Ordinal) &&
                line.Contains(
                    "self.drop(client)", StringComparison.Ordinal));

        Assert.Contains(
            "time.monotonic()", expiry, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "self.drop(client, True)", expiry, StringComparison.Ordinal);

        string writeError = Assert.Single(
            run,
            line => line.Contains(
                "except (ConnectionError, OSError)", StringComparison.Ordinal) &&
                line.Contains(
                    "client[\"client_close\"]", StringComparison.Ordinal));
        Assert.Contains(
            "client[\"host_close\"]", writeError, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "self.drop(client, True)", writeError, StringComparison.Ordinal);
    }

    private static void AssertPerlExpiresBoundedDrain(string text)
    {
        string loop = ExtractBraceBlock(text, "while (1)");
        string expiry = Assert.Single(
            loop.Split(';', StringSplitOptions.RemoveEmptyEntries),
            statement =>
                statement.Contains(
                    "$client->{drain_at}", StringComparison.Ordinal) &&
                statement.Contains(
                    "$drop->($client)", StringComparison.Ordinal));

        Assert.Contains("time", expiry, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$drop->($client, 1)", expiry, StringComparison.Ordinal);

        string writer = ExtractBraceBlock(
            text, "my $write_client = sub");
        string failure = Assert.Single(
            writer.Split('\n'),
            line => line.Contains(
                "unless (defined $size)", StringComparison.Ordinal));
        Assert.Contains(
            "$client->{client_close}", failure, StringComparison.Ordinal);
        Assert.Contains(
            "$client->{host_close}", failure, StringComparison.Ordinal);

        string[] shutdowns = text.Split('\n')
            .Where(line =>
                line.Contains("shutdown(", StringComparison.Ordinal) &&
                line.Contains("$drop->($client", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(2, shutdowns.Length);
        Assert.All(
            shutdowns,
            line => Assert.Contains(
                "$ok || $client->{client_close} ? 0 : 1",
                line,
                StringComparison.Ordinal));
    }

    private static string[] PythonBlock(string[] lines, string marker)
    {
        int header = Array.FindIndex(
            lines,
            line => line.TrimStart().StartsWith(
                marker, StringComparison.Ordinal));
        Assert.True(header >= 0, $"Missing Python relay block '{marker}'.");
        int indent = LeadingWhitespace(lines[header]);
        for (int line = header + 1; line < lines.Length; line++)
        {
            if (string.IsNullOrWhiteSpace(lines[line]))
                continue;
            if (LeadingWhitespace(lines[line]) <= indent)
                return lines[header..line];
        }

        return lines[header..];
    }

    private static int LeadingWhitespace(string line)
    {
        int index = 0;
        while (index < line.Length && char.IsWhiteSpace(line[index]))
            index++;
        return index;
    }

    private static string ExtractBraceBlock(string text, string marker)
    {
        int start = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing relay block '{marker}'.");
        int open = text.IndexOf('{', start + marker.Length);
        Assert.True(open >= 0, $"Relay block '{marker}' has no opening brace.");

        int depth = 0;
        for (int index = open; index < text.Length; index++)
        {
            if (text[index] == '{')
                depth++;
            else if (text[index] == '}' && --depth == 0)
                return text[open..(index + 1)];
        }

        Assert.Fail($"Relay block '{marker}' has no closing brace.");
        return "";
    }

    private static Script[] LoadScripts() =>
    [
        LoadScript("relay.py", RelayScripts.PythonResourceName),
        LoadScript("relay.pl", RelayScripts.PerlResourceName)
    ];

    private static Script LoadScript(string name, string resourceName)
    {
        using Stream? stream =
            typeof(RelayScripts).Assembly.GetManifestResourceStream(resourceName);
        Assert.True(
            stream is not null,
            $"Missing embedded relay resource '{resourceName}'.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return new Script(name, buffer.ToArray());
    }
}
