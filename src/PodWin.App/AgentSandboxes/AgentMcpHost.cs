using System.IO.Pipes;
using System.Runtime.Versioning;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;
using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace PodWin.App.AgentSandboxes;

// DI owns this host and the exact same manager used by the App. Construction and
// settings loading never open a pipe. Only the UI bridge enables it after confirmation.
[SupportedOSPlatform("windows")]
public sealed class AgentMcpHost : IAsyncDisposable
{
    private readonly ISandboxManager manager;
    private readonly PodWinChannelCapabilities channelCapabilities;
    private readonly SemaphoreSlim gate = new(1, 1);
    private CancellationTokenSource? stop;
    private NamedPipeServerStream? listener;
    private Task? serving;
    private bool disposed;
    private readonly object admission = new();
    private bool accepting;
    private int activeCalls;
    private TaskCompletionSource? drained;

    private readonly Func<AppMcpEndpoint> issueEndpoint = NamedPipeMcpTransport.IssueEndpoint;

    public AgentMcpHost(ISandboxManager manager, PodWinChannelCapabilities channelCapabilities)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(channelCapabilities);
        this.manager = manager;
        this.channelCapabilities = channelCapabilities;
    }

    // Internal test seam; production (DI, public constructor) always uses the real endpoint.
    internal AgentMcpHost(ISandboxManager manager, Func<AppMcpEndpoint> issueEndpoint,
        PodWinChannelCapabilities channelCapabilities) : this(manager, channelCapabilities)
    {
        ArgumentNullException.ThrowIfNull(issueEndpoint);
        this.issueEndpoint = issueEndpoint;
    }

    public AppMcpEndpoint? Endpoint { get; private set; }
    public string? FailureCode { get; private set; }
    public event EventHandler? Changed;

    public void EnableFromUserAction(Func<SandboxServerDefaults> defaultsProvider)
    {
        ArgumentNullException.ThrowIfNull(defaultsProvider);
        if (!channelCapabilities.SupportsMcp)
            throw new NotSupportedException("MCP is unavailable for this distribution channel.");
        // UI calls and asynchronous shutdown serialize on this nonblocking lane.
        if (!gate.Wait(0))
            throw new InvalidOperationException("MCP host is busy.");
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (serving is { IsCompleted: true })
            {
                // The listener already terminated fail-closed; its pipe was disposed by ServeAsync.
                stop?.Dispose();
                stop = null;
                serving = null;
                listener = null;
                drained = null;
            }
            if (serving is not null)
                throw new InvalidOperationException("MCP host is already enabled.");
            var endpoint = issueEndpoint();
            listener = NamedPipeMcpTransport.CreateListener(endpoint);
            stop = new();
            Endpoint = endpoint;
            FailureCode = null;
            lock (admission) accepting = true;
            serving = ServeAsync(listener, new SandboxMcpTools(manager, defaultsProvider), stop.Token);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally { gate.Release(); }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, SandboxMcpTools tools, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                NamedPipeMcpTransport.ValidateClient(pipe);
                await SandboxMcpServer.RunAsync(pipe, pipe, CallAsync, token).ConfigureAwait(false);
                pipe.Disconnect();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
        catch (IOException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            // Visible to the UI, without native/protocol payloads.
            if (ReferenceEquals(listener, pipe))
            {
                FailureCode = "AppMcpTransportFailed";
                Endpoint = null;
                lock (admission) accepting = false;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        finally { await pipe.DisposeAsync().ConfigureAwait(false); }

        async Task<CallToolResult> CallAsync(string name, JsonElement arguments, CancellationToken requestToken)
        {
            lock (admission)
            {
                token.ThrowIfCancellationRequested();
                if (!accepting)
                    throw new OperationCanceledException(token);
                activeCalls++;
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, requestToken);
            try { return await tools.CallAsync(name, arguments, linked.Token).ConfigureAwait(false); }
            finally
            {
                lock (admission)
                    if (--activeCalls == 0) drained?.TrySetResult();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            disposed = true;
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task DisableAsync(CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { await StopCoreAsync().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task StopCoreAsync()
    {
        Endpoint = null;
        Task calls;
        lock (admission)
        {
            accepting = false;
            calls = activeCalls == 0 ? Task.CompletedTask :
                (drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        var cancellation = stop?.CancelAsync() ?? Task.CompletedTask;
        if (listener is not null)
            await listener.DisposeAsync().ConfigureAwait(false);
        await calls.ConfigureAwait(false);
        if (serving is not null || !cancellation.IsCompletedSuccessfully)
        {
            try { await Task.WhenAll(cancellation, serving ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                // Admission is closed, the pipe is disposed, and manager calls have drained.
                FailureCode = "AppMcpListenerDrainTimedOut";
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        stop?.Dispose();
        stop = null;
        serving = null;
        listener = null;
        drained = null;
    }
}
