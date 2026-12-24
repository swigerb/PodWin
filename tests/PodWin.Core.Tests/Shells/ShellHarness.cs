using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Test doubles for the launch coordinator and the broker. Nothing here starts wslc, wsl, wt.exe or Windows Terminal.

internal sealed class FakePeerInspector(ShellPeerIdentity self, ShellPeerIdentity peer) : IShellPeerInspector
{
    public ShellPeerIdentity Self { get; set; } = self;

    public ShellPeerIdentity Peer { get; set; } = peer;

    public Exception? SelfFailure { get; set; }

    public Exception? OpenFailure { get; set; }

    public FakePeer? LastPeer { get; private set; }

    public int OpenCount { get; private set; }

    public ShellPeerIdentity InspectSelf() => SelfFailure is null ? Self : throw SelfFailure;

    public IShellPeer Open(int processId)
    {
        OpenCount++;
        if (OpenFailure is not null)
            throw OpenFailure;
        return LastPeer = new FakePeer(Peer);
    }
}

internal sealed class FakePeer(ShellPeerIdentity identity) : IShellPeer
{
    public ShellPeerIdentity Identity => identity;

    public bool Running { get; set; } = true;

    public bool IsStillRunning() => Running;

    public void Dispose()
    {
    }
}

internal sealed class FakeTerminal : IWindowsTerminalLauncher
{
    public WindowsTerminalAvailability Availability { get; set; } = WindowsTerminalAvailability.Available;

    public WindowsTerminalStartResult Result { get; set; } = WindowsTerminalStartResult.Started;

    /// <summary>A failure that nobody expects, from the check or from the start.</summary>
    public Exception? ProbeFailure { get; set; }

    public Exception? StartFailure { get; set; }

    /// <summary>What Windows Terminal would do: start the broker in its window.</summary>
    public Func<string, ShellLaunchToken, Task>? Broker { get; set; }

    public int StartCount { get; private set; }

    public string? BrokerPath { get; private set; }

    public ShellLaunchToken? Token { get; private set; }

    public Task? BrokerTask { get; private set; }

    public WindowsTerminalAvailability Probe() => ProbeFailure is null ? Availability : throw ProbeFailure;

    public WindowsTerminalStartResult Start(string brokerPath, ShellLaunchToken token)
    {
        StartCount++;
        BrokerPath = brokerPath;
        Token = token;
        if (StartFailure is not null)
            throw StartFailure;
        if (Result == WindowsTerminalStartResult.Started && Broker is { } broker)
            BrokerTask = Task.Run(() => broker(brokerPath, token));
        return Result;
    }
}

internal sealed class FakeShellProcessLauncher : IShellProcessLauncher
{
    public int StartCount { get; private set; }

    public List<IReadOnlyList<string>> Arguments { get; } = [];

    public ShellProcessStartException? StartFailure { get; set; }

    public TaskCompletionSource<int> Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IShellProcess Start(IReadOnlyList<string> arguments)
    {
        StartCount++;
        Arguments.Add(arguments);
        if (StartFailure is not null)
            throw StartFailure;
        return new FakeProcess(Exit.Task);
    }

    private sealed class FakeProcess(Task<int> exit) : IShellProcess
    {
        public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => exit.WaitAsync(cancellationToken);

        public void Dispose()
        {
        }
    }
}

internal sealed class FakeBrokerConsole : IShellBrokerConsole
{
    private readonly Lock gate = new();
    private readonly List<string> lines = [];

    public bool IsInteractive { get; set; } = true;

    public int EnterWaits { get; private set; }

    public int GuardsOpened { get; private set; }

    public int GuardsClosed { get; private set; }

    public string[] Lines
    {
        get
        {
            lock (gate) return [.. lines];
        }
    }

    public void WriteLine(string text)
    {
        lock (gate) lines.Add(text);
    }

    public Task WaitForEnterAsync(CancellationToken cancellationToken)
    {
        EnterWaits++;
        return Task.CompletedTask;
    }

    public IDisposable GuardChildConsole()
    {
        GuardsOpened++;
        return new Guard(this);
    }

    private sealed class Guard(FakeBrokerConsole console) : IDisposable
    {
        public void Dispose() => console.GuardsClosed++;
    }
}

internal sealed class RecordingLog : IShellLaunchLog
{
    private readonly Lock gate = new();
    private readonly List<(ShellLaunchState State, ShellLaunchReason Reason)> entries = [];

    public (ShellLaunchState State, ShellLaunchReason Reason)[] Entries
    {
        get
        {
            lock (gate) return [.. entries];
        }
    }

    public void Record(ShellLaunchState state, ShellLaunchReason reason)
    {
        lock (gate) entries.Add((state, reason));
    }
}

internal sealed class RecordingProgress : IProgress<ShellLaunchState>
{
    private readonly Lock gate = new();
    private readonly List<ShellLaunchState> states = [];

    public ShellLaunchState[] States
    {
        get
        {
            lock (gate) return [.. states];
        }
    }

    public void Report(ShellLaunchState value)
    {
        lock (gate) states.Add(value);
    }

    public async Task WaitForAsync(ShellLaunchState state, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (!States.Contains(state))
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The launch never reported {state}; it reported {string.Join(", ", States)}.");
            await Task.Delay(5);
        }
    }
}

internal sealed class FixedGuard(bool stillValid = true) : IShellLaunchGuard
{
    public int Calls { get; private set; }

    public ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
    {
        Calls++;
        return ValueTask.FromResult(stillValid);
    }
}

/// <summary>Lets a test reach the PodWin end of the pipe, for example to break it.</summary>
internal sealed class CapturingServerFactory(IShellPipeServerFactory inner) : IShellPipeServerFactory
{
    public IShellPipeConnection? Accepted { get; private set; }

    public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime) =>
        new CapturingServer(inner.Create(token, lifetime), this);

    private sealed class CapturingServer(IShellPipeServer server, CapturingServerFactory owner) : IShellPipeServer
    {
        public async Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken)
        {
            var connection = await server.AcceptAsync(cancellationToken);
            owner.Accepted = connection;
            return connection;
        }

        public ValueTask DisposeAsync() => server.DisposeAsync();
    }
}

/// <summary>Lets a test reach the broker end of the pipe, for example to break it.</summary>
internal sealed class CapturingClient(IShellPipeClient inner) : IShellPipeClient
{
    public IShellPipeConnection? Connection { get; private set; }

    public bool Exists(ShellLaunchToken token) => inner.Exists(token);

    public async Task<IShellPipeConnection> ConnectAsync(
        ShellLaunchToken token, TimeSpan timeout, CancellationToken cancellationToken) =>
        Connection = await inner.ConnectAsync(token, timeout, cancellationToken);
}

/// <summary>A pipe client for tests of the broker alone: the pipe is there or not, and it never takes a connection.</summary>
internal sealed class FakePipeClient : IShellPipeClient
{
    public bool PipeExists { get; set; } = true;

    public int ConnectCount { get; private set; }

    public bool Exists(ShellLaunchToken token) => PipeExists;

    public Task<IShellPipeConnection> ConnectAsync(
        ShellLaunchToken token, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ConnectCount++;
        throw new ShellPipeException("The shell pipe could not be reached.");
    }
}

/// <summary>A connection whose stream breaks the way a named pipe does while its other end closes.</summary>
internal sealed class ClosingPipeConnection : IShellPipeConnection
{
    public Stream Stream { get; } = new ClosingStream();

    public int PeerProcessId => 4242;

    public DateTimeOffset ConnectedAt { get; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class ClosingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("The pipe is being closed.");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("The pipe is being closed.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("The pipe is being closed.");
    }
}

/// <summary>Hands the coordinator one prepared connection instead of a real pipe.</summary>
internal sealed class FixedConnectionServerFactory(IShellPipeConnection connection) : IShellPipeServerFactory
{
    public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime) => new Server(connection);

    private sealed class Server(IShellPipeConnection connection) : IShellPipeServer
    {
        public Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IShellPipeConnection?>(connection);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>A pipe that fails in a way that nobody expects, when it is created or while PodWin waits for the broker.</summary>
internal sealed class FaultyServerFactory(Exception? onCreate = null, Exception? onAccept = null) : IShellPipeServerFactory
{
    public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime) =>
        onCreate is null ? new Server(onAccept) : throw onCreate;

    private sealed class Server(Exception? onAccept) : IShellPipeServer
    {
        public Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken) =>
            onAccept is null ? Task.FromResult<IShellPipeConnection?>(null) : throw onAccept;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>
/// A pipe with a scripted broker: it says hello with the token of the launch, takes what PodWin writes and keeps it, and
/// then every read fails with the given failure. Closing the pipe fails too, when a failure for that is given.
/// </summary>
internal sealed class ScriptedServerFactory(Exception failureAfterTheHello, Exception? failureOnClose = null)
    : IShellPipeServerFactory
{
    public ScriptedStream? Stream { get; private set; }

    public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime)
    {
        Stream = new ScriptedStream(ShellMessageCodec.Encode(new ShellBrokerHello(token.Value)), failureAfterTheHello);
        return new Server(new Connection(Stream, failureOnClose), failureOnClose);
    }

    private sealed class Server(IShellPipeConnection connection, Exception? failureOnClose) : IShellPipeServer
    {
        public Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IShellPipeConnection?>(connection);

        public ValueTask DisposeAsync() => failureOnClose is null ? ValueTask.CompletedTask : throw failureOnClose;
    }

    private sealed class Connection(Stream stream, Exception? failureOnClose) : IShellPipeConnection
    {
        public Stream Stream => stream;

        public int PeerProcessId => 4242;

        public DateTimeOffset ConnectedAt { get; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        public ValueTask DisposeAsync() => failureOnClose is null ? ValueTask.CompletedTask : throw failureOnClose;
    }
}

internal sealed class ScriptedStream(byte[] incoming, Exception failureAfterwards) : Stream
{
    private int position;

    /// <summary>Everything that PodWin wrote, frame by frame as on the wire.</summary>
    public MemoryStream Written { get; } = new();

    /// <summary>The cancellation token of every write, in order.</summary>
    public List<CancellationToken> WriteTokens { get; } = [];

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => Take(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Take(buffer.Span));

    public override void Write(byte[] buffer, int offset, int count) => Written.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        WriteTokens.Add(cancellationToken);
        Written.Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    private int Take(Span<byte> destination)
    {
        var count = Math.Min(destination.Length, incoming.Length - position);
        if (count == 0)
            throw failureAfterwards;
        incoming.AsSpan(position, count).CopyTo(destination);
        position += count;
        return count;
    }
}

/// <summary>Stands in for wslc and holds the broker inside <c>Start</c> until the test lets it go.</summary>
internal sealed class BlockingProcessLauncher : IShellProcessLauncher
{
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int started;

    public Task Entered => entered.Task;

    /// <summary>How many times <c>Start</c> returned a process, which is how many times wslc started.</summary>
    public int Started => Volatile.Read(ref started);

    public TaskCompletionSource<int> Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release() => release.TrySetResult();

    public IShellProcess Start(IReadOnlyList<string> arguments)
    {
        entered.TrySetResult();
        if (!release.Task.Wait(TimeSpan.FromSeconds(30)))
            throw new ShellProcessStartException("The test never let the launcher go.");
        Interlocked.Increment(ref started);
        return new Process(Exit.Task);
    }

    private sealed class Process(Task<int> exit) : IShellProcess
    {
        public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => exit.WaitAsync(cancellationToken);

        public void Dispose()
        {
        }
    }
}

internal sealed class ThrowingLocator : IShellBrokerLocator
{
    public ShellBrokerLocation Locate() => throw new InvalidOperationException("The locator failed.");
}

internal sealed class ThrowingLog : IShellLaunchLog
{
    public void Record(ShellLaunchState state, ShellLaunchReason reason) => throw new InvalidOperationException("The log failed.");
}

internal sealed class ThrowingProgress : IProgress<ShellLaunchState>
{
    private readonly TaskCompletionSource called = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when the launch reported to this handler for the first time.</summary>
    public Task Called => called.Task;

    public void Report(ShellLaunchState value)
    {
        called.TrySetResult();
        throw new InvalidOperationException("The progress handler failed.");
    }
}

/// <summary>A guard that never answers, and tells the test when it was asked.</summary>
internal sealed class HangingGuard : IShellLaunchGuard
{
    private readonly TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Asked => asked.Task;

    public async ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
    {
        asked.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return true;
    }
}

/// <summary>A guard that does not look at its cancellation token and answers when the test says so.</summary>
internal sealed class StubbornGuard : IShellLaunchGuard
{
    private readonly TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Asked => asked.Task;

    public void Answer(bool stillValid) => answer.TrySetResult(stillValid);

    public async ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
    {
        asked.TrySetResult();
        return await answer.Task.ConfigureAwait(false);
    }
}

/// <summary>A guard that fails, at once or after it was awaited.</summary>
internal sealed class ThrowingGuard(Exception failure, bool afterAwait) : IShellLaunchGuard
{
    public async ValueTask<bool> IsStillValidAsync(CancellationToken cancellationToken)
    {
        if (afterAwait)
            await Task.Yield();
        throw failure;
    }
}

/// <summary>A pipe whose peer connected and closed it before the coordinator waited for a connection.</summary>
internal sealed class ClosedBeforeAcceptServerFactory : IShellPipeServerFactory
{
    public IShellPipeServer Create(ShellLaunchToken token, TimeSpan lifetime) => new Server();

    private sealed class Server : IShellPipeServer
    {
        public Task<IShellPipeConnection?> AcceptAsync(CancellationToken cancellationToken) =>
            throw new ShellPipeException("The program at the other end closed the pipe at once.");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>Runs the coordinator and an in-process broker over a real named pipe, with the Windows parts replaced.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class ShellHarness : IAsyncDisposable
{
    public ManualTimeProvider Time { get; } = new();

    public FakeTerminal Terminal { get; } = new();

    public FakeShellEnvironment Environment { get; } = new();

    public FakePeerInspector AppInspector { get; } =
        new(ShellTestData.Identity(ShellTestData.AppImage), ShellTestData.Identity(ShellTestData.BrokerImage));

    public FakePeerInspector BrokerInspector { get; } =
        new(ShellTestData.Identity(ShellTestData.BrokerImage), ShellTestData.Identity(ShellTestData.AppImage));

    public FakeShellProcessLauncher Wslc { get; } = new();

    public IShellProcessLauncher Launcher { get; set; }

    public FakeBrokerConsole Console { get; } = new();

    public RecordingLog Log { get; } = new();

    public RecordingProgress Progress { get; } = new();

    public IShellPipeClient Client { get; set; }

    public IShellPipeServerFactory Pipes { get; set; }

    public ShellLaunchOptions Options { get; set; } = new();

    public Task<int>? BrokerExit { get; private set; }

    public ShellHarness()
    {
        Launcher = Wslc;
        Client = new WindowsShellPipeClient(Time);
        Pipes = new WindowsShellPipeServerFactory(Time);
        Terminal.Broker = (_, token) =>
        {
            var session = new ShellBrokerSession(Client, BrokerInspector, Launcher, Console, Time, Options, ShellTestData.English);
            return BrokerExit = session.RunAsync(token, CancellationToken.None);
        };
    }

    public IShellBrokerLocator? Locator { get; set; }

    public ShellLaunchCoordinator Coordinator() => new(
        Pipes, Terminal, Locator ?? new ShellBrokerLocator(Environment), AppInspector, Log, Time, Options);

    public Task<ShellLaunchResult> RunAsync(
        ShellLaunchRequest? request = null, IShellLaunchGuard? guard = null, CancellationToken cancellationToken = default) =>
        Coordinator().RunAsync(request ?? ShellTestData.Request(), guard ?? new FixedGuard(), Progress, cancellationToken);

    /// <summary>
    /// Moves the test clock in steps until the condition holds. Real time limits the wait, so a slow machine takes longer
    /// and does not fail. A test calls this only after the launch reached the point that it wants to time.
    /// </summary>
    public async Task AdvanceUntilAsync(Func<bool> condition, TimeSpan step, TimeSpan? patience = null)
    {
        var deadline = DateTime.UtcNow + (patience ?? TimeSpan.FromSeconds(30));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The condition never held; the launch reported {string.Join(", ", Progress.States)}.");
            Time.Advance(step);
            await Task.Delay(10);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Terminal.BrokerTask is { } task)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(20)); }
            catch (Exception) { }
        }
    }
}

/// <summary>
/// Stands in for wslc with a harmless cmd.exe child that waits for a line on its input and then exits with the code
/// the test chose. The arguments that the broker built are recorded and ignored.
/// </summary>
internal sealed class HarmlessProcessLauncher(int exitCode, Action? afterExit = null) : IShellProcessLauncher
{
    private System.Diagnostics.Process? child;

    public List<IReadOnlyList<string>> Arguments { get; } = [];

    public int ProcessId { get; private set; }

    public IShellProcess Start(IReadOnlyList<string> arguments)
    {
        Arguments.Add(arguments);
        var start = new System.Diagnostics.ProcessStartInfo(ShellProcessPaths.Cmd)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true
        };
        start.ArgumentList.Add("/d");
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add($"set /p ignored=& exit {exitCode}");
        child = System.Diagnostics.Process.Start(start) ?? throw new ShellProcessStartException("The child did not start.");
        ProcessId = child.Id;
        return new Child(child, afterExit);
    }

    /// <summary>Lets the child end by giving it the line it waits for.</summary>
    public void Release()
    {
        child!.StandardInput.WriteLine();
        child.StandardInput.Close();
    }

    /// <summary>Stops the child if it still runs. Only the process object that this launcher started is ever killed.</summary>
    public void KillIfRunning()
    {
        if (child is null)
            return;
        if (!child.HasExited)
        {
            child.Kill();
            child.WaitForExit();
        }
        child.Dispose();
    }

    // The test owns the process object, so that its ID cannot be reused while the test may still stop it.
    private sealed class Child(System.Diagnostics.Process process, Action? afterExit) : IShellProcess
    {
        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken);
            afterExit?.Invoke();
            return process.ExitCode;
        }

        public void Dispose()
        {
        }
    }
}
