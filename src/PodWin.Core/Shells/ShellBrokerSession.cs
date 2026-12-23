namespace PodWin.Core.Shells;

public interface IShellBrokerConsole
{
    /// <summary>True when a person can press Enter in this window.</summary>
    bool IsInteractive { get; }

    void WriteLine(string text);

    Task WaitForEnterAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Held while <c>wslc</c> runs. Ctrl+C and Ctrl+Break must not end the broker, and a console mode that a killed child
    /// left behind is put back when the guard ends.
    /// </summary>
    IDisposable GuardChildConsole();
}

public sealed class ShellProcessStartException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface IShellProcess : IDisposable
{
    Task<int> WaitForExitAsync(CancellationToken cancellationToken);
}

/// <summary>Starts <c>wslc</c> with the arguments it is given. The program is fixed in the implementation.</summary>
public interface IShellProcessLauncher
{
    /// <exception cref="ShellProcessStartException"><c>wslc</c> could not be started.</exception>
    IShellProcess Start(IReadOnlyList<string> arguments);
}

/// <summary>The exit codes of the broker itself. When <c>wslc</c> runs, the broker ends with the exit code of <c>wslc</c>.</summary>
public static class ShellBrokerExitCodes
{
    public const int Usage = 2;
    public const int PodWinUnreachable = 3;
    public const int PodWinRefused = 4;
    public const int Declined = 5;
    public const int ProtocolError = 6;
    public const int StartFailed = 7;
    public const int Unexpected = 8;
}

/// <summary>
/// What the broker does in its window: it connects to the pipe, checks that PodWin is at the other end, receives the
/// request, starts <c>wslc</c> in this console, and reports when it started and ended. If the pipe breaks after
/// <c>wslc</c> started, the broker does not touch <c>wslc</c>: it waits and ends when <c>wslc</c> ends.
/// </summary>
public sealed class ShellBrokerSession(
    IShellPipeClient pipe,
    IShellPeerInspector inspector,
    IShellProcessLauncher launcher,
    IShellBrokerConsole console,
    TimeProvider? timeProvider = null,
    ShellLaunchOptions? options = null)
{
    /// <summary>
    /// The only text of the broker's own, for when PodWin could not send its texts. PodWin's banner says why. The rest
    /// of what the window shows comes from PodWin in the person's language.
    /// </summary>
    public const string NotStartedSentence =
        "PodWin could not start the shell. Press Enter to close this window, then try again from PodWin.";

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly ShellLaunchOptions settings = options ?? new();

    public async Task<int> RunAsync(ShellLaunchToken token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        IShellPipeConnection connection;
        try
        {
            connection = await pipe.ConnectAsync(token, settings.BrokerConnectTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (ShellPipeException)
        {
            return await GiveUpAsync(ShellBrokerExitCodes.PodWinUnreachable, cancellationToken).ConfigureAwait(false);
        }
        try
        {
            ShellMessage? request;
            using (var app = OpenPodWin(connection))
            {
                if (app is null)
                    return await GiveUpAsync(ShellBrokerExitCodes.PodWinRefused, cancellationToken).ConfigureAwait(false);
                request = await ExchangeAsync(connection.Stream, token, cancellationToken).ConfigureAwait(false);
            }
            switch (request)
            {
                case ShellStartMessage start:
                    return await RunShellAsync(connection.Stream, start, cancellationToken).ConfigureAwait(false);
                case ShellDeclinedMessage declined:
                    console.WriteLine(declined.Text);
                    await WaitForEnterAsync(declined.PressEnter, cancellationToken).ConfigureAwait(false);
                    return ShellBrokerExitCodes.Declined;
                default:
                    return await GiveUpAsync(ShellBrokerExitCodes.ProtocolError, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { await connection.DisposeAsync().ConfigureAwait(false); }
    }

    // PodWin must be the same user, at the same elevation, in the same package, and the PodWin program in the folder
    // of this broker. Nothing is sent to anything else.
    private IShellPeer? OpenPodWin(IShellPipeConnection connection)
    {
        IShellPeer peer;
        try
        {
            var self = inspector.InspectSelf();
            if (self.UserSid is null || self.Elevation == ShellElevation.Unknown ||
                Path.GetDirectoryName(self.ImagePath) is not { } folder)
                return null;
            var expected = new ShellPeerExpectation(
                self.UserSid, self.Elevation, self.PackageFamilyName, Path.Combine(folder, ShellPrograms.AppImage));
            peer = inspector.Open(connection.PeerProcessId);
            if (ShellPeerPolicy.Check(expected, peer.Identity, connection.ConnectedAt) == ShellPeerMismatch.None)
                return peer;
        }
        catch (ShellPeerException)
        {
            return null;
        }
        peer.Dispose();
        return null;
    }

    private async Task<ShellMessage?> ExchangeAsync(Stream stream, ShellLaunchToken token, CancellationToken cancellationToken)
    {
        try
        {
            await ShellMessageCodec.WriteAsync(stream, new ShellBrokerHello(token.Value), cancellationToken).ConfigureAwait(false);
            using var deadline = new CancellationTokenSource(settings.BrokerRequestTimeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            return await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.App, linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ShellProtocolException or ObjectDisposedException ||
            (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private async Task<int> RunShellAsync(Stream stream, ShellStartMessage start, CancellationToken cancellationToken)
    {
        // The same function that PodWin used checks the request again.
        IReadOnlyList<string> arguments;
        try { arguments = WslcShellArguments.Build(start.SessionName, start.ContainerId, start.ShellPath); }
        catch (ArgumentException)
        {
            return await GiveUpAsync(ShellBrokerExitCodes.ProtocolError, cancellationToken).ConfigureAwait(false);
        }
        console.WriteLine(start.Texts.Banner);

        var exitCode = 0;
        var elapsed = TimeSpan.Zero;
        var started = false;
        using (console.GuardChildConsole())
        {
            var begun = time.GetTimestamp();
            IShellProcess? process = null;
            try { process = launcher.Start(arguments); }
            catch (ShellProcessStartException) { }
            if (process is not null)
            {
                using (process)
                {
                    started = true;
                    await TrySendAsync(stream, new ShellStartedMessage()).ConfigureAwait(false);
                    exitCode = await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                    elapsed = time.GetElapsedTime(begun);
                }
            }
        }

        if (!started)
        {
            await TrySendAsync(stream, new ShellStartFailedMessage()).ConfigureAwait(false);
            console.WriteLine(start.Texts.StartFailed);
            await WaitForEnterAsync(start.Texts.PressEnter, cancellationToken).ConfigureAwait(false);
            return ShellBrokerExitCodes.StartFailed;
        }

        await TrySendAsync(stream, new ShellEndedMessage(
            exitCode, (int)Math.Min(elapsed.TotalMilliseconds, int.MaxValue))).ConfigureAwait(false);
        var state = ShellExitClassifier.Classify(exitCode, elapsed, settings.EarlyExitWindow);
        if (state is ShellLaunchState.ShellNotFound or ShellLaunchState.StartFailed)
        {
            // wslc already wrote its own message. The window stays so that it can be read.
            console.WriteLine(state == ShellLaunchState.ShellNotFound ? start.Texts.ShellNotFound : start.Texts.EarlyExit);
            await WaitForEnterAsync(start.Texts.PressEnter, cancellationToken).ConfigureAwait(false);
        }
        return exitCode;
    }

    private async Task<int> GiveUpAsync(int exitCode, CancellationToken cancellationToken)
    {
        console.WriteLine(NotStartedSentence);
        if (console.IsInteractive)
            await console.WaitForEnterAsync(cancellationToken).ConfigureAwait(false);
        return exitCode;
    }

    private async Task WaitForEnterAsync(string prompt, CancellationToken cancellationToken)
    {
        console.WriteLine(prompt);
        if (console.IsInteractive)
            await console.WaitForEnterAsync(cancellationToken).ConfigureAwait(false);
    }

    // A broken pipe is not an error here: once wslc runs, the broker only waits for it.
    private static async Task TrySendAsync(Stream stream, ShellMessage message)
    {
        try { await ShellMessageCodec.WriteAsync(stream, message, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }
    }
}
