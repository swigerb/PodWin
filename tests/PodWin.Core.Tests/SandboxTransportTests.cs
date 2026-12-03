using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PodWin.App.AgentSandboxes;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxTransportTests
{
    [Theory]
    [InlineData("""{"name":1,"arguments":{}}""")]
    [InlineData("""{"name":"exec_command","arguments":[]}""")]
    [InlineData("""{"name":"list_sandboxes","arguments":null}""")]
    [InlineData("{}")]
    public async Task InvalidRawParamsUseSdkErrorEnvelopesWithExactId(string parameters)
    {
        await using var wire = await RawMcpWire.StartAsync();
        await wire.WriteAsync($$"""{"jsonrpc":"2.0","id":"invalid-params","method":"tools/call","params":{{parameters}}}""");
        var response = await wire.ReadAsync();
        Assert.Equal("invalid-params", response.GetProperty("id").GetString());
        Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
        Assert.False(response.TryGetProperty("result", out _));
        Assert.Equal(0, wire.Manager.Dispatches);
    }

    [Fact]
    public async Task ActualUtf8ArgvBoundaryTraversesOfficialSdkServer()
    {
        await using var wire = await RawMcpWire.StartAsync();
        var argv = new string('\u00e9', 16384);
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        string Frame(int id, string command) => JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0", id, method = "tools/call",
            @params = new { name = "exec_command", arguments = new { sandbox_id = wire.Manager.Instance.Id, command = new[] { command } } }
        }, options);
        await wire.WriteAsync(Frame(2, argv));
        var response = await wire.ReadAsync();
        Assert.True(response.TryGetProperty("result", out _));
        Assert.Equal(argv, Assert.Single(wire.Manager.Command));
        await wire.WriteAsync(Frame(3, argv + "a"));
        response = await wire.ReadAsync();
        Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(1, wire.Manager.Dispatches);
    }

    [Theory]
    [InlineData("""{"method":"initialize","params":{"a":1,"a":2}}""" + "\n")]
    [InlineData("""{"method":"initialize","params":{"x":{"x":1,"x":2}}}""" + "\n")]
    [InlineData("{bad-json}\n")]
    [InlineData("""{"jsonrpc":"1.0","id":1,"method":"tools/list"}""" + "\n")]
    [InlineData("""{"jsonrpc":"2.0","id":1}""" + "\n")]
    [InlineData("""{"jsonrpc":"2.0","id":1.5,"method":"tools/list"}""" + "\n")]
    [InlineData("""{"jsonrpc":"2.0","id":999999999999999999999999,"method":"tools/list"}""" + "\n")]
    [InlineData("[]\n")]
    [InlineData("""{"method":"initialize"}""")]
    public async Task RawInvalidFramesRefuseSdkTransportWithoutDispatch(string frame)
    {
        var (client, server) = McpTestStream.CreatePair();
        await using var clientLifetime = client;
        await using var serverLifetime = server;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var manager = new McpFakeManager();
        var tools = new SandboxMcpTools(manager);
        var serving = SandboxMcpServer.RunAsync(server, server, tools.CallAsync, stop.Token);
        await client.WriteAsync(Encoding.UTF8.GetBytes(frame), stop.Token);
        await client.DisposeAsync();
        await Assert.ThrowsAsync<IOException>(() => serving.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, manager.Dispatches);
    }

    [Theory]
    [InlineData("initialize", """{"protocolVersion":1,"capabilities":{},"clientInfo":{"name":"x","version":"1"}}""")]
    [InlineData("initialize", """{"protocolVersion":"2025-11-25","capabilities":null,"clientInfo":{"name":"x","version":"1"}}""")]
    [InlineData("initialize", "{}")]
    [InlineData("tools/list", """{"cursor":1}""")]
    [InlineData("tools/list", "[]")]
    public async Task SdkParameterDeserializationFailuresUseInvalidParams(string method, string parameters)
    {
        var (client, server) = McpTestStream.CreatePair();
        await using var clientLifetime = client;
        await using var serverLifetime = server;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
        var manager = new McpFakeManager();
        var serving = SandboxMcpServer.RunAsync(server, server, new SandboxMcpTools(manager).CallAsync, stop.Token);
        var json = $$"""{"jsonrpc":"2.0","id":"bad-params","method":"{{method}}","params":{{parameters}}}""" + "\n";
        await client.WriteAsync(Encoding.UTF8.GetBytes(json), stop.Token);
        var line = await reader.ReadLineAsync(stop.Token);
        Assert.NotNull(line);
        using var response = JsonDocument.Parse(line);
        Assert.Equal("bad-params", response.RootElement.GetProperty("id").GetString());
        Assert.Equal(-32602, response.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(0, manager.Dispatches);
        await client.DisposeAsync();
        await stop.CancelAsync();
        try { await serving; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    internal sealed class RawMcpWire : IAsyncDisposable
    {
        private readonly CancellationTokenSource stop = new(TimeSpan.FromSeconds(5));
        private readonly McpTestStream client;
        private readonly McpTestStream server;
        private readonly StreamReader responses;
        private readonly Task serving;
        public McpFakeManager Manager { get; } = new();

        private RawMcpWire()
        {
            (client, server) = McpTestStream.CreatePair();
            responses = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
            serving = SandboxMcpServer.RunAsync(server, server, new SandboxMcpTools(Manager).CallAsync, stop.Token);
        }

        public static async Task<RawMcpWire> StartAsync()
        {
            var result = new RawMcpWire();
            await result.WriteAsync("""
                {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"raw-test","version":"1"}}}
                """);
            var initialized = await result.ReadAsync();
            Assert.Equal(1, initialized.GetProperty("id").GetInt32());
            Assert.Equal("2025-11-25", initialized.GetProperty("result").GetProperty("protocolVersion").GetString());
            await result.WriteAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            return result;
        }

        public async Task WriteAsync(string frame) => await client.WriteAsync(Encoding.UTF8.GetBytes(frame + "\n"), stop.Token);
        public async Task<JsonElement> ReadAsync()
        {
            var line = await responses.ReadLineAsync(stop.Token);
            Assert.NotNull(line);
            using var json = JsonDocument.Parse(line);
            return json.RootElement.Clone();
        }
        public async ValueTask DisposeAsync()
        {
            await client.DisposeAsync();
            await stop.CancelAsync();
            try { await serving; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            responses.Dispose();
            await server.DisposeAsync();
            stop.Dispose();
        }
    }

    [Fact]
    public async Task OversizedPartialLineRefusesWithoutWaitingForEof()
    {
        var (client, server) = McpTestStream.CreatePair();
        await using var clientLifetime = client;
        await using var serverLifetime = server;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var manager = new McpFakeManager();
        var serving = SandboxMcpServer.RunAsync(server, server, new SandboxMcpTools(manager).CallAsync, stop.Token);
        await client.WriteAsync(Encoding.UTF8.GetBytes(new string('x', 65537)), stop.Token);
        await Assert.ThrowsAsync<IOException>(() => serving.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, manager.Dispatches);
    }

    [Theory]
    [InlineData(65536, true)]
    [InlineData(65537, false)]
    public async Task FrameLimitCountsActualUtf8Bytes(int bytes, bool accepted)
    {
        const string prefix = "{\"x\":\"";
        const string suffix = "\"}";
        var payloadBytes = bytes - prefix.Length - suffix.Length;
        var text = prefix + new string('\u00e9', payloadBytes / 2) + (payloadBytes % 2 == 0 ? "" : "a") + suffix + "\n";
        await using var memory = new MemoryStream(Encoding.UTF8.GetBytes(text));
        await using var bounded = new BoundedMcpStream(memory, 65536, true);
        await using var copied = new MemoryStream();
        if (accepted)
        {
            await bounded.CopyToAsync(copied);
            Assert.Equal(bytes + 1, copied.Length);
        }
        else
            await Assert.ThrowsAsync<IOException>(() => bounded.CopyToAsync(copied));
    }

    [Fact]
    public async Task DeepOrInvalidUtf8FramesAreRejected()
    {
        foreach (var bytes in new[]
        {
            Encoding.UTF8.GetBytes(new string('[', 17) + "0" + new string(']', 17) + "\n"),
            new byte[] { (byte)'{', (byte)'"', 0xC3, 0x28, (byte)'"', (byte)':', (byte)'1', (byte)'}', (byte)'\n' }
        })
        {
            await using var input = new MemoryStream(bytes);
            await using var bounded = new BoundedMcpStream(input, 65536, true);
            await Assert.ThrowsAsync<IOException>(() => bounded.CopyToAsync(Stream.Null));
        }
    }

    [Theory]
    [InlineData(@"\\server\pipe\other")]
    [InlineData("PodWin.AgentMcp.1.00000000000000000000000000000000")]
    [InlineData("PodWin.AgentMcp.01.d267b5ce410c44acb71c891bd5dc7491")]
    [InlineData("PodWin.AgentMcp.1.d267b5ce410c44acb71c891bd5dc7491.extra")]
    public void EndpointRejectsRemotePathsAndNoncanonicalNames(string name) =>
        Assert.Throws<ArgumentException>(() => new AppMcpEndpoint(name, @"C:\PodWin\PodWin.exe").Validate());

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void EndpointPipeNamesAreChannelAndUserSpecific()
    {
        var firstUser = new string('a', 64);
        var secondUser = new string('b', 64);
        var nonce = Guid.Parse("d267b5ce-410c-44ac-b71c-891bd5dc7491");
        var direct = NamedPipeMcpTransport.CreateEndpoint(
            RuntimeChannel.Direct, firstUser, 123, nonce, @"C:\PodWin\PodWin.exe");
        var store = NamedPipeMcpTransport.CreateEndpoint(
            RuntimeChannel.Store, firstUser, 123, nonce, @"C:\PodWin\PodWin.exe");
        var otherUser = NamedPipeMcpTransport.CreateEndpoint(
            RuntimeChannel.Direct, secondUser, 123, nonce, @"C:\PodWin\PodWin.exe");

        direct.Validate();
        store.Validate();
        otherUser.Validate();
        Assert.NotEqual(direct.PipeName, store.PipeName);
        Assert.NotEqual(direct.PipeName, otherUser.PipeName);
        Assert.Equal(RuntimeChannel.Direct, direct.Channel);
        Assert.Equal(RuntimeChannel.Store, store.Channel);
        Assert.Equal(firstUser, direct.UserFingerprint);
        Assert.Equal(secondUser, otherUser.UserFingerprint);
    }

    [Theory]
    [InlineData(0, "MightyB.PodWin_d0y5j9g26c5nc", RuntimeChannel.Store)]
    [InlineData(15700, null, RuntimeChannel.Direct)]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PackageIdentitySelectsTheMcpDistributionChannel(
        int result, string? packageFamilyName, RuntimeChannel expected) =>
        Assert.Equal(expected, NamedPipeMcpTransport.ChannelFromPackageIdentity(result, packageFamilyName));

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PackageIdentityRejectsAStoreOtherThanPodWin()
    {
        var error = Assert.Throws<UnauthorizedAccessException>(() =>
            NamedPipeMcpTransport.ChannelFromPackageIdentity(0, "Contoso.Other_1234567890abc"));

        Assert.Equal("MCP package identity does not belong to PodWin.", error.Message);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ListenerDescriptorUsesTokenOwnerAndAProtectedUserOnlyDacl()
    {
        var owner = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var user = new SecurityIdentifier("S-1-5-21-1000-2000-3000-1001");

        var descriptor = NamedPipeMcpTransport.ListenerSecurityDescriptor(owner, user);

        Assert.Equal(owner, descriptor.Owner);
        Assert.Equal(owner, descriptor.Group);
        Assert.True((descriptor.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0);
        var dacl = Assert.IsType<RawAcl>(descriptor.DiscretionaryAcl);
        var ace = Assert.IsType<CommonAce>(Assert.Single(dacl));
        Assert.Equal(AceQualifier.AccessAllowed, ace.AceQualifier);
        Assert.Equal(0x10000000, ace.AccessMask);
        Assert.Equal(user, ace.SecurityIdentifier);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ListenerDescriptorMatchesTheStandardUserCase()
    {
        var user = new SecurityIdentifier("S-1-5-21-1000-2000-3000-1001");

        var descriptor = NamedPipeMcpTransport.ListenerSecurityDescriptor(user, user);

        Assert.Equal(
            $"O:{user.Value}G:{user.Value}D:P(A;;GA;;;{user.Value})",
            descriptor.GetSddlForm(AccessControlSections.All));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PeerMatchesRequiresTheSameWindowsUserAndElevation()
    {
        var expected = new McpPeerIdentity("S-1-5-21-1000", 0);
        var actual = McpPeerIdentity.FromClient(123, "S-1-5-21-1000", 0, null);

        Assert.Equal(McpPeerMatchReason.Match, NamedPipeMcpTransport.PeerMatches(expected, actual));
        Assert.Equal(
            McpPeerMatchReason.UserMismatch,
            NamedPipeMcpTransport.PeerMatches(expected, actual with { UserSid = "S-1-5-21-2000" }));
        Assert.Equal(
            McpPeerMatchReason.ElevationMismatch,
            NamedPipeMcpTransport.PeerMatches(expected, actual with { Elevation = 1 }));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PeerMatchesRefusesNullUserIdentity()
    {
        var actual = McpPeerIdentity.FromClient(123, null, 0, null);

        Assert.Equal(
            McpPeerMatchReason.UserMismatch,
            NamedPipeMcpTransport.PeerMatches(new McpPeerIdentity(null, 0), actual));
    }

    [Fact]
    public void ExpectedPeerIdentityUsesCurrentAndConfiguredValues()
    {
        var expected = McpPeerIdentity.Expected(
            "S-1-5-21-1000", 1, 123, @"C:\PodWin\PodWin.exe");

        Assert.Equal("S-1-5-21-1000", expected.UserSid);
        Assert.Equal(1, expected.Elevation);
        Assert.Equal(123, expected.AppProcessId);
        Assert.Equal(@"C:\PodWin\PodWin.exe", expected.AppExecutable);
    }

    [Theory]
    [InlineData(124, @"C:\PodWin\PodWin.exe")]
    [InlineData(123, @"C:\Other\PodWin.exe")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void PeerMatchesRequiresTheConfiguredProcessAndExactImage(int processId, string executable)
    {
        var expected = new McpPeerIdentity("S-1-5-21-1000", 1, 123, @"C:\PodWin\PodWin.exe");
        var actual = McpPeerIdentity.FromClient(processId, "S-1-5-21-1000", 1, executable);

        Assert.Equal(
            McpPeerMatchReason.AppIdentityMismatch,
            NamedPipeMcpTransport.PeerMatches(expected, actual));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void SidecarRejectsTheOtherChannelsEndpointBeforeConnecting()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var current = NamedPipeMcpTransport.CurrentChannel();
        var other = current == RuntimeChannel.Direct ? RuntimeChannel.Store : RuntimeChannel.Direct;
        var endpoint = NamedPipeMcpTransport.IssueEndpoint(
            other, Path.Combine(Path.GetTempPath(), "PodWin.exe"));

        Assert.Throws<McpChannelMismatchException>(() =>
            NamedPipeMcpTransport.ValidateEndpoint(endpoint));
    }

    [Fact]
    public void DirectClientCommandIsThePublishedSidecarName() =>
        Assert.Equal("PodWin.McpServer.exe", McpClientLaunch.CommandFor(RuntimeChannel.Direct));

    [Fact]
    public void StoreClientCommandIsTheAbsoluteWindowsAppsAlias()
    {
        var command = McpClientLaunch.CommandFor(RuntimeChannel.Store);

        Assert.True(Path.IsPathFullyQualified(command));
        Assert.Equal(
            Path.Combine(
                Assert.IsType<string>(Environment.GetEnvironmentVariable("LOCALAPPDATA")),
                "Microsoft", "WindowsApps", StoreMcpIdentity.PackageFamilyName, StoreMcpIdentity.ExecutionAlias),
            command);
    }

    [Fact]
    public void ClientConfigurationUsesTheChannelsSidecarCommand()
    {
        var source = File.ReadAllText(Path.Combine(
            SourceTree.Root(), @"src\PodWin.App\AgentSandboxes\AgentMcpController.cs"));

        Assert.Contains(
            "BuildClientConfiguration(channelCapabilities.Channel, endpoint.PipeName, endpoint.AppExecutable)",
            source,
            StringComparison.Ordinal);
        Assert.Contains("McpClientLaunch.CommandFor(channel)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AppServices.DistributionChannel", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramReportsChannelMismatchWithoutEchoingTheEndpoint()
    {
        var source = File.ReadAllText(Path.Combine(
            SourceTree.Root(), @"src\PodWin.McpServer\Program.cs"));

        Assert.Contains("catch (McpChannelMismatchException)", source, StringComparison.Ordinal);
        Assert.Contains(
            "MCP channel mismatch: copy fresh client configuration from the enabled PodWin launch.",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "args[1]",
            source[source.IndexOf("catch (McpChannelMismatchException)", StringComparison.Ordinal)..],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostConstructionIsDisabledAndDoesNotTouchTheManager()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var manager = new McpFakeManager();
        await using var host = new AgentMcpHost(manager, PodWinChannelCapabilities.Direct);
        Assert.Null(host.Endpoint);
        Assert.Null(host.FailureCode);
        Assert.Equal(0, manager.Dispatches);
        await host.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() =>
        {
            if (OperatingSystem.IsWindows())
                host.EnableFromUserAction(() => new(new NetworkPolicy([]), new SandboxLimits()));
        });
        Assert.Null(host.Endpoint);
        Assert.Equal(0, manager.Dispatches);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task FailedListenerFailsClosedAndCanBeReenabledFromUserAction()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var manager = new McpFakeManager();
        await using var host = new AgentMcpHost(manager, () => NamedPipeMcpTransport.IssueEndpoint() with
        {
            AppExecutable = Path.Combine(Path.GetTempPath(), "PodWin.exe")
        }, PodWinChannelCapabilities.Direct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        host.EnableFromUserAction(() => new(new NetworkPolicy([]), new SandboxLimits()));
        var first = host.Endpoint;
        Assert.NotNull(first);
        await using var client = new NamedPipeClientStream(".", first.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        await client.WriteAsync(Encoding.UTF8.GetBytes("not json\n"));
        await client.FlushAsync();
        while (host.FailureCode != "AppMcpTransportFailed" || host.Endpoint is not null)
        {
            Assert.True(DateTime.UtcNow < deadline, "MCP listener did not fail closed.");
            await Task.Delay(25);
        }
        AppMcpEndpoint? second = null;
        while (second is null)
        {
            try
            {
                host.EnableFromUserAction(() => new(new NetworkPolicy([]), new SandboxLimits()));
                second = host.Endpoint;
            }
            catch (InvalidOperationException)
            {
                Assert.True(DateTime.UtcNow < deadline, "MCP host stayed disabled after its listener failed.");
                await Task.Delay(25);
            }
        }
        Assert.NotEqual(first.PipeName, second.PipeName);
        Assert.Null(host.FailureCode);
        Assert.Equal(0, manager.Dispatches);
        await host.DisableAsync(CancellationToken.None);
        Assert.Null(host.Endpoint);
        Assert.Equal(0, manager.Dispatches);
    }

    [Fact]
    public async Task MissingAppIsExplicitToolFailureThroughOfficialSdk()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var endpoint = NamedPipeMcpTransport.IssueEndpoint() with
        {
            AppExecutable = Path.Combine(Path.GetTempPath(), "PodWin.exe")
        };
        await using var proxy = new AppSandboxProxy(endpoint);
        var (client, server) = McpTestStream.CreatePair();
        await using var clientLifetime = client;
        await using var serverLifetime = server;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serving = SandboxMcpServer.RunAsync(server, server, proxy.CallAsync, stop.Token);
        await using var sdk = await ModelContextProtocol.Client.McpClient.CreateAsync(
            new ModelContextProtocol.Protocol.StreamClientTransport(client, client),
            new ModelContextProtocol.Client.McpClientOptions { ProtocolVersion = "2025-11-25" }, cancellationToken: stop.Token);
        var invalid = await Assert.ThrowsAsync<ModelContextProtocol.McpProtocolException>(() =>
            sdk.CallToolAsync("unknown", cancellationToken: stop.Token).AsTask());
        Assert.Equal(ModelContextProtocol.McpErrorCode.InvalidParams, invalid.ErrorCode);
        var result = await sdk.CallToolAsync("list_sandboxes", cancellationToken: stop.Token);
        Assert.True(result.IsError);
        Assert.Equal("AppUnavailable", Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Null(result.StructuredContent);
        await sdk.DisposeAsync();
        await client.DisposeAsync();
        await serving.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task ConnectFailuresUseFixedDiagnosticCategoriesWithoutExceptionDetails()
    {
        const string secret = "private pipe, nonce, PID, path, and exception";
        const string refused =
            "AppUnavailable: PodWin refused this MCP sidecar (it must run as the same Windows user and at the same elevation as PodWin)";
        const string wrongApp =
            "AppUnavailable: the PodWin app identity did not match this configuration. Copy the client configuration from PodWin again.";
        const string unreachable =
            "AppUnavailable: PodWin's MCP listener is not reachable (enable MCP for this launch and copy fresh client configuration)";
        var endpoint = new AppMcpEndpoint(
            "PodWin.AgentMcp.Direct.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.123." +
            "d267b5ce410c44acb71c891bd5dc7491",
            @"C:\PodWin\PodWin.exe");
        var cases = new (Exception Error, string Expected)[]
        {
            (new McpPeerMismatchException(McpPeerMatchReason.UserMismatch, secret), refused),
            (new McpPeerMismatchException(McpPeerMatchReason.ElevationMismatch, secret), refused),
            (new McpPeerMismatchException(McpPeerMatchReason.AppIdentityMismatch, secret), wrongApp),
            (new UnauthorizedAccessException(secret), refused),
            (new IOException(secret, new UnauthorizedAccessException(secret)), refused),
            (new System.ComponentModel.Win32Exception(5, secret), refused),
            (new IOException(secret, new System.ComponentModel.Win32Exception(5)), refused),
            (new AggregateException(secret, new System.ComponentModel.Win32Exception(5)), refused),
            (new System.ComponentModel.Win32Exception(2, secret), unreachable),
            (new FileNotFoundException(secret), unreachable),
            (new IOException(secret), unreachable),
            (new TimeoutException(secret), unreachable)
        };

        foreach (var item in cases)
        {
            using var diagnostics = new StringWriter();
            await using var proxy = new AppSandboxProxy(
                endpoint,
                diagnostics,
                (_, _) => Task.FromException<NamedPipeClientStream>(item.Error));

            var result = await proxy.CallAsync(
                "list_sandboxes",
                JsonSerializer.SerializeToElement(new { }),
                CancellationToken.None);

            Assert.True(result.IsError);
            Assert.Equal(item.Expected + Environment.NewLine, diagnostics.ToString());
            Assert.DoesNotContain(secret, diagnostics.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task NativePipeIsExclusiveAndRejectsWrongAppIdentityBeforePayload()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var endpoint = NamedPipeMcpTransport.IssueEndpoint() with
        {
            AppExecutable = Path.Combine(Path.GetTempPath(), "PodWin.exe")
        };
        await using var listener = NamedPipeMcpTransport.CreateListener(endpoint);
        Assert.Throws<System.ComponentModel.Win32Exception>(() =>
        {
            if (OperatingSystem.IsWindows())
                return NamedPipeMcpTransport.CreateListener(endpoint);
            throw new PlatformNotSupportedException();
        });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accepting = listener.WaitForConnectionAsync(stop.Token);
        var error = await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() =>
            OperatingSystem.IsWindows()
                ? NamedPipeMcpTransport.ConnectAsync(endpoint, stop.Token)
                : throw new PlatformNotSupportedException());
        Assert.Equal(
            McpPeerMatchReason.AppIdentityMismatch,
            Assert.IsType<McpPeerMismatchException>(error).Reason);
        await accepting;
        NamedPipeMcpTransport.ValidateClient(listener);
        var bytes = new byte[1];
        Assert.Equal(0, await listener.ReadAsync(bytes, stop.Token));
    }

    [Fact]
    public async Task ListenerPipeUsesTheTokenOwnerAndAcceptsCurrentUserOnlyClient()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var identity = WindowsIdentity.GetCurrent();
        var expectedOwner = identity.Owner ?? throw new InvalidOperationException("The token has no default owner.");
        var endpoint = NamedPipeMcpTransport.IssueEndpoint() with
        {
            AppExecutable = Path.Combine(Path.GetTempPath(), "PodWin.exe")
        };
        await using var listener = NamedPipeMcpTransport.CreateListener(endpoint);
        var security = listener.GetAccessControl();
        Assert.Equal(expectedOwner, security.GetOwner(typeof(SecurityIdentifier)));

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accepting = listener.WaitForConnectionAsync(stop.Token);
        await using var client = new NamedPipeClientStream(
            ".", endpoint.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
            TokenImpersonationLevel.Anonymous);
        await client.ConnectAsync(5000, stop.Token);
        await accepting;
    }

    [Fact]
    public async Task DisconnectedSdkClientDrainsAndTerminatesServer()
    {
        var (client, server) = McpTestStream.CreatePair();
        await using var serverLifetime = server;
        var manager = new McpFakeManager();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var serving = SandboxMcpServer.RunAsync(server, server, new SandboxMcpTools(manager).CallAsync, stop.Token);
        await client.DisposeAsync();
        await serving.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(0, manager.Dispatches);
    }

    [Fact]
    public async Task ServerDisposalCancelsAnIdleConnectedSdkPeerWithoutWaitingForEof()
    {
        var (client, server) = McpTestStream.CreatePair();
        await using var clientLifetime = client;
        await using var serverLifetime = server;
        var manager = new McpFakeManager();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var serving = SandboxMcpServer.RunAsync(server, server, new SandboxMcpTools(manager).CallAsync, stop.Token);
        await using var sdk = await ModelContextProtocol.Client.McpClient.CreateAsync(
            new ModelContextProtocol.Protocol.StreamClientTransport(client, client),
            new ModelContextProtocol.Client.McpClientOptions { ProtocolVersion = "2025-11-25" }, cancellationToken: stop.Token);
        await stop.CancelAsync();
        try { await serving.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Assert.True(serving.IsCompleted);
        Assert.Equal(0, manager.Dispatches);
    }

    [Fact]
    public async Task ResponseBudgetRefusesOversizedFrameInsteadOfTruncatingSuccess()
    {
        await using var target = new MemoryStream();
        await using var output = new BoundedMcpStream(target, 10, false);
        await output.WriteAsync(Encoding.UTF8.GetBytes("1234567890"));
        await Assert.ThrowsAsync<IOException>(() => output.WriteAsync(new byte[] { (byte)'1' }).AsTask());
        Assert.True(output.Refused);
        Assert.Equal(10, target.Length);
    }

    [Fact]
    public void PendingBudgetIsBoundedAndOnlyActualResponseIdsReleaseIt()
    {
        var budget = new McpFrameBudget();
        for (var id = 0; id < 16; id++)
            budget.Admit(JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id, method = "tools/list" }));
        var next = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 16, method = "tools/list" });
        Assert.Throws<IOException>(() => budget.Admit(next));
        budget.Complete(JsonSerializer.SerializeToElement(new { id = "0", result = new { } }));
        Assert.Throws<IOException>(() => budget.Admit(next));
        budget.Complete(JsonSerializer.SerializeToElement(new { id = 0, result = new { } }));
        budget.Admit(next);
        Assert.Throws<IOException>(() => budget.Admit(next));
    }

    [Fact]
    public async Task NotificationFloodActuallyRefusesSdkTransport()
    {
        var (client, server) = McpTestStream.CreatePair();
        await using var clientLifetime = client;
        await using var serverLifetime = server;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var manager = new McpFakeManager();
        var serving = SandboxMcpServer.RunAsync(server, server, new SandboxMcpTools(manager).CallAsync, stop.Token);
        const string frame = """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}""" + "\n";
        await client.WriteAsync(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(frame, 65))), stop.Token);
        await Assert.ThrowsAsync<IOException>(() => serving.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, manager.Dispatches);
    }
}
