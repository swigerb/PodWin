using System.Globalization;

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

/// <summary>
/// The exit codes of the broker for a window that nobody can press Enter in, and for hand starts. When a person presses
/// Enter on a screen of the broker, or a shell ran, the broker ends with 0. PodWin gets the exit code of <c>wslc</c> over
/// the pipe, not from the process. Windows Terminal keeps the window of a nonzero exit open and offers to restart it, and a
/// broker that starts again finds its token used up.
/// </summary>
public static class ShellBrokerExitCodes
{
    public const int Usage = 2;
    public const int PodWinUnreachable = 3;
    public const int PodWinRefused = 4;
    public const int Declined = 5;
    public const int ProtocolError = 6;
    public const int StartFailed = 7;
    public const int Unexpected = 8;
    public const int ShellEnded = 9;
}

/// <summary>
/// How every screen of the broker ends. The person reads it and presses Enter, and then the broker ends with 0, so that
/// Windows Terminal closes the window. A window without a keyboard ends at once with the code of the failure.
/// </summary>
internal static class ShellBrokerScreen
{
    public static Task<int> ShowAsync(
        IShellBrokerConsole console, string text, int failureCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(console);
        console.WriteLine(text);
        return EndAsync(console, failureCode, cancellationToken);
    }

    public static async Task<int> EndAsync(IShellBrokerConsole console, int failureCode, CancellationToken cancellationToken)
    {
        if (!console.IsInteractive)
            return failureCode;
        await console.WaitForEnterAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }
}

/// <summary>
/// What the broker does in its window: it connects to the pipe, checks that PodWin is at the other end, receives the
/// request, starts <c>wslc</c> in this console, and reports when it started and ended. If the pipe breaks after
/// <c>wslc</c> started, the broker does not touch <c>wslc</c>: it waits and ends when <c>wslc</c> ends. The broker ends
/// with 0 after a shell and after any screen that a person closed with Enter (see <see cref="ShellBrokerExitCodes"/>).
/// </summary>
public sealed class ShellBrokerSession(
    IShellPipeClient pipe,
    IShellPeerInspector inspector,
    IShellProcessLauncher launcher,
    IShellBrokerConsole console,
    TimeProvider? timeProvider = null,
    ShellLaunchOptions? options = null,
    CultureInfo? culture = null)
{
    /// <summary>
    /// The text of the broker's own, for when PodWin could not send its texts. PodWin's banner says why. The rest of what
    /// the window shows comes from PodWin in the person's language. This is the English row of
    /// <see cref="ShellBrokerSentences"/>; the window shows the row of the current UI language.
    /// </summary>
    public const string NotStartedSentence =
        "PodWin could not start the shell. Press Enter to close this window, then try again from PodWin.";

    /// <summary>
    /// The other text of the broker's own, for a broker that runs again after its shell ended or its token ran out. The
    /// pipe is gone, so there is nothing to wait for. The English row of <see cref="ShellBrokerSentences"/>.
    /// </summary>
    public const string EndedSentence = "This shell has ended. Open a new one from PodWin.";

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly ShellLaunchOptions settings = options ?? new();

    public async Task<int> RunAsync(ShellLaunchToken token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        // PodWin opens the pipe before Windows Terminal starts the broker, and a token works once. A broker without a pipe
        // is one that Windows Terminal started again, so it does not wait ten seconds for a pipe that will not come back.
        if (!pipe.Exists(token))
            return await ShellBrokerScreen.ShowAsync(
                console, ShellBrokerSentences.Get(ShellBrokerSentence.Ended, culture), ShellBrokerExitCodes.ShellEnded,
                cancellationToken).ConfigureAwait(false);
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
                    return await ShowAsync(
                        declined.Text, declined.PressEnter, ShellBrokerExitCodes.Declined, cancellationToken).ConfigureAwait(false);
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
            return await ShowAsync(
                start.Texts.StartFailed, start.Texts.PressEnter, ShellBrokerExitCodes.StartFailed, cancellationToken)
                .ConfigureAwait(false);
        }

        await TrySendAsync(stream, new ShellEndedMessage(
            exitCode, (int)Math.Min(elapsed.TotalMilliseconds, int.MaxValue))).ConfigureAwait(false);
        var state = ShellExitClassifier.Classify(exitCode, elapsed, settings.EarlyExitWindow);
        if (state is ShellLaunchState.ShellNotFound or ShellLaunchState.StartFailed)
        {
            // wslc already wrote its own message. The window stays so that it can be read.
            await ShowAsync(
                state == ShellLaunchState.ShellNotFound ? start.Texts.ShellNotFound : start.Texts.EarlyExit,
                start.Texts.PressEnter, 0, cancellationToken).ConfigureAwait(false);
        }
        // PodWin got the exit code of wslc over the pipe. The window ends like the window of any shell that closes: with 0.
        return 0;
    }

    private Task<int> GiveUpAsync(int failureCode, CancellationToken cancellationToken) =>
        ShellBrokerScreen.ShowAsync(
            console, ShellBrokerSentences.Get(ShellBrokerSentence.NotStarted, culture), failureCode, cancellationToken);

    // A text from PodWin, in the person's language, and its line that says how to close the window.
    private Task<int> ShowAsync(string text, string prompt, int failureCode, CancellationToken cancellationToken)
    {
        console.WriteLine(text);
        return ShellBrokerScreen.ShowAsync(console, prompt, failureCode, cancellationToken);
    }

    // A broken pipe is not an error here: once wslc runs, the broker only waits for it.
    private static async Task TrySendAsync(Stream stream, ShellMessage message)
    {
        try { await ShellMessageCodec.WriteAsync(stream, message, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }
    }
}
