using System.IO.Pipes;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PodWin.McpServer;

public sealed class AppSandboxProxy : IAsyncDisposable
{
    private readonly AppMcpEndpoint endpoint;
    private readonly TextWriter diagnosticWriter;
    private readonly Func<AppMcpEndpoint, CancellationToken, Task<NamedPipeClientStream>> connectAsync;
    private NamedPipeClientStream? pipe;
    private McpClient? client;

    public AppSandboxProxy(AppMcpEndpoint endpoint)
        : this(endpoint, Console.Error, ConnectAsync)
    {
    }

    internal AppSandboxProxy(
        AppMcpEndpoint endpoint,
        TextWriter diagnosticWriter,
        Func<AppMcpEndpoint, CancellationToken, Task<NamedPipeClientStream>> connectAsync)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(diagnosticWriter);
        ArgumentNullException.ThrowIfNull(connectAsync);
        this.endpoint = endpoint;
        this.diagnosticWriter = diagnosticWriter;
        this.connectAsync = connectAsync;
    }

    public async Task<CallToolResult> CallAsync(string name, JsonElement arguments, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            return SandboxMcpTools.Failure("CapabilityUnavailable");
        var connecting = false;
        try
        {
            if (client is null)
            {
                using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                connectDeadline.CancelAfter(TimeSpan.FromSeconds(10));
                connecting = true;
                pipe = await connectAsync(endpoint, connectDeadline.Token).ConfigureAwait(false);
                connecting = false;
                try
                {
                    client = await McpClient.CreateAsync(new StreamClientTransport(
                        new BoundedMcpStream(pipe, BoundedMcpStream.RequestLimit, false),
                        new BoundedMcpStream(pipe, BoundedMcpStream.ResponseLimit, false)),
                        new McpClientOptions { ProtocolVersion = SandboxToolSchemas.ProtocolVersion },
                        cancellationToken: connectDeadline.Token).ConfigureAwait(false);
                }
                catch { await pipe.DisposeAsync().ConfigureAwait(false); pipe = null; throw; }
            }
            var args = arguments.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
            return await client.CallToolAsync(name, args, cancellationToken: token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException or
            (McpException and not McpProtocolException) ||
            ex is OperationCanceledException && !token.IsCancellationRequested ||
            connecting && IsAccessDenied(ex))
        {
            await diagnosticWriter.WriteLineAsync(
                AppUnavailableDiagnostic(ex, connecting).AsMemory(),
                CancellationToken.None).ConfigureAwait(false);
            await DisposeAsync().ConfigureAwait(false);
            return SandboxMcpTools.Failure("AppUnavailable");
        }
    }

    private static Task<NamedPipeClientStream> ConnectAsync(
        AppMcpEndpoint endpoint, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        return NamedPipeMcpTransport.ConnectAsync(endpoint, token);
    }

    internal static string AppUnavailableDiagnostic(Exception error) =>
        AppUnavailableDiagnostic(error, failedDuringConnect: true);

    private static string AppUnavailableDiagnostic(Exception error, bool failedDuringConnect)
    {
        ArgumentNullException.ThrowIfNull(error);
        var peerMismatch = FindException<McpPeerMismatchException>(error);
        if (peerMismatch is { Reason: McpPeerMatchReason.AppIdentityMismatch })
        {
            return "AppUnavailable: the PodWin app identity did not match this configuration. Copy the client configuration from PodWin again.";
        }
        if (peerMismatch is not null ||
            failedDuringConnect && IsAccessDenied(error))
        {
            return "AppUnavailable: PodWin refused this MCP sidecar (it must run as the same Windows user and at the same elevation as PodWin)";
        }
        return "AppUnavailable: PodWin's MCP listener is not reachable (enable MCP for this launch and copy fresh client configuration)";
    }

    private static bool IsAccessDenied(Exception error) =>
        FindException<UnauthorizedAccessException>(error) is not null ||
        FindException<System.ComponentModel.Win32Exception>(
            error, static exception => exception.NativeErrorCode == 5) is not null;

    private static TException? FindException<TException>(
        Exception error, Predicate<TException>? predicate = null)
        where TException : Exception
    {
        if (error is TException match && (predicate is null || predicate(match)))
            return match;
        if (error is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                var nested = FindException<TException>(inner, predicate);
                if (nested is not null)
                    return nested;
            }
        }
        return error.InnerException is null ? null : FindException<TException>(error.InnerException, predicate);
    }

    public async ValueTask DisposeAsync()
    {
        if (client is not null)
            await client.DisposeAsync().ConfigureAwait(false);
        if (pipe is not null)
            await pipe.DisposeAsync().ConfigureAwait(false);
        client = null;
        pipe = null;
    }
}
