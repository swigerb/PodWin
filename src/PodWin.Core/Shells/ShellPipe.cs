using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PodWin.Core.Shells;

public sealed class ShellPipeException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>One accepted or opened connection of the shell pipe.</summary>
public interface IShellPipeConnection : IAsyncDisposable
{
    Stream Stream { get; }

    /// <summary>The process at the other end, as the pipe itself reports it.</summary>
    int PeerProcessId { get; }

    DateTimeOffset ConnectedAt { get; }
}

/// <summary>A listening pipe for one token. It takes one connection and then closes the name.</summary>
public interface IShellPipeServer : IAsyncDisposable
{
    /// <summary>Waits for the one connection. Returns null when the token ended first.</summary>
    /// <exception cref="ShellPipeException">The program at the other end connected and closed the pipe at once.</exception>
    Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken);
}

public interface IShellPipeServerFactory
{
    /// <exception cref="ShellPipeException">The pipe could not be created, for example because the name exists.</exception>
    IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime);
}

public interface IShellPipeClient
{
    /// <summary>
    /// True when the pipe of the token is in the list of pipes. A token works once, so a broker that runs again after its
    /// shell ended, for example because Windows Terminal offered to restart it, finds none.
    /// </summary>
    bool Exists(ShellLaunchToken token);

    /// <exception cref="ShellPipeException">There is no pipe for the token, or it refused this process.</exception>
    Task<IShellPipeConnection> ConnectAsync(ShellLaunchToken token, TimeSpan timeout, CancellationToken cancellationToken);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsShellPipeServerFactory(TimeProvider? timeProvider = null) : IShellPipeServerFactory
{
    public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime) =>
        new WindowsShellPipeServer(token, lifetime, timeProvider);
}

/// <summary>
/// The pipe of one shell launch. First instance only, so nothing else can own the name. No remote clients. The access
/// list names the current user and nobody else. The handle cannot be inherited by a child process.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsShellPipeServer : IShellPipeServer
{
    private const uint pipeAccessDuplex = 0x00000003;
    private const uint fileFlagOverlapped = 0x40000000;
    private const uint fileFlagFirstPipeInstance = 0x00080000;
    private const uint pipeRejectRemoteClients = 0x00000008;
    private const uint bufferBytes = 65536;

    private readonly Lock gate = new();
    private readonly NamedPipeServerStream pipe;
    private readonly TimeProvider time;
    private readonly CancellationTokenSource lifetime;
    private int accepting;
    private bool handedOver;

    public WindowsShellPipeServer(ShellLaunchToken token, TimeSpan tokenLifetime, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(tokenLifetime, TimeSpan.Zero);
        time = timeProvider ?? TimeProvider.System;
        pipe = CreatePipe(token.PipeName);
        lifetime = new CancellationTokenSource(tokenLifetime, time);
        // When the token ends, the name goes away even if nobody is waiting on it.
        lifetime.Token.Register(static server => ((WindowsShellPipeServer)server!).Close(), this);
    }

    public async Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref accepting, 1) != 0)
            throw new InvalidOperationException("The token was already used.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        try
        {
            await pipe.WaitForConnectionAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Close();
            return null;
        }
        catch (IOException exception)
        {
            // A program that connected and closed the pipe before this call ends the connect with ERROR_NO_DATA.
            Close();
            throw new ShellPipeException("The program at the other end closed the pipe at once.", exception);
        }
        var connectedAt = time.GetUtcNow();
        lock (gate)
        {
            // A connection that arrives as the token ends does not count.
            if (lifetime.IsCancellationRequested || !ShellNative.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var processId))
            {
                pipe.Dispose();
                return null;
            }
            handedOver = true;
            return new ShellPipeConnection(pipe, (int)processId, connectedAt);
        }
    }

    public ValueTask DisposeAsync()
    {
        lifetime.Dispose();
        Close();
        return ValueTask.CompletedTask;
    }

    private void Close()
    {
        lock (gate)
        {
            if (!handedOver)
                pipe.Dispose();
        }
    }

    internal static RawSecurityDescriptor Descriptor(SecurityIdentifier user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new RawSecurityDescriptor($"D:P(A;;GA;;;{user.Value})");
    }

    private static NamedPipeServerStream CreatePipe(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new ShellPipeException("The account of this process is unknown.");
        var descriptor = Descriptor(user);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var attributes = new ShellNative.SecurityAttributes
            {
                Length = Marshal.SizeOf<ShellNative.SecurityAttributes>(),
                Descriptor = pinned.AddrOfPinnedObject(),
                InheritHandle = 0
            };
            var handle = ShellNative.CreateNamedPipeW(
                @"\\.\pipe\" + name, pipeAccessDuplex | fileFlagOverlapped | fileFlagFirstPipeInstance,
                pipeRejectRemoteClients, 1, bufferBytes, bufferBytes, 0, ref attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new ShellPipeException("The shell pipe could not be created.", new Win32Exception(error));
            }
            try { return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally { pinned.Free(); }
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsShellPipeClient(TimeProvider? timeProvider = null) : IShellPipeClient
{
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    public bool Exists(ShellLaunchToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        try
        {
            return Directory.EnumerateFiles(@"\\.\pipe\", token.PipeName).Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // If the list cannot be read, the connect decides.
            return true;
        }
    }

    public async Task<IShellPipeConnection> ConnectAsync(
        ShellLaunchToken token, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        // Anonymous: the server can read what the client sends, but it cannot act as the client.
        var pipe = new NamedPipeClientStream(
            ".", token.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            await pipe.ConnectAsync((int)timeout.TotalMilliseconds, cancellationToken).ConfigureAwait(false);
            var connectedAt = time.GetUtcNow();
            if (!ShellNative.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var processId))
                throw new ShellPipeException(
                    "The program behind the pipe is unknown.", new Win32Exception(Marshal.GetLastPInvokeError()));
            return new ShellPipeConnection(pipe, (int)processId, connectedAt);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new ShellPipeException("The shell pipe could not be reached.", exception);
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

internal sealed class ShellPipeConnection(PipeStream pipe, int peerProcessId, DateTimeOffset connectedAt) : IShellPipeConnection
{
    public Stream Stream => pipe;

    public int PeerProcessId => peerProcessId;

    public DateTimeOffset ConnectedAt => connectedAt;

    public ValueTask DisposeAsync() => pipe.DisposeAsync();
}
