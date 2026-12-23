namespace PodWin.Core.Shells;

/// <summary>
/// Runs one shell launch from its start to its end: it opens a pipe with a one-time token, starts Windows Terminal with
/// the broker, checks who connects, checks again that the session and container are still the reviewed ones, and only
/// then sends the request. It reports the states of the design's result table. Everything that touches Windows is
/// behind an interface.
/// </summary>
public sealed class ShellLaunchCoordinator(
    IShellPipeServerFactory pipes,
    IWindowsTerminalLauncher terminal,
    IShellBrokerLocator broker,
    IShellPeerInspector inspector,
    IShellLaunchLog? log = null,
    TimeProvider? timeProvider = null,
    ShellLaunchOptions? options = null)
{
    private readonly IShellLaunchLog launchLog = log ?? NullShellLaunchLog.Instance;
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly ShellLaunchOptions settings = options ?? new();

    /// <summary>
    /// Runs the launch and returns how it ended. <paramref name="progress"/> gets every state on the way, so the
    /// interface can list <see cref="ShellLaunchState.Pending"/>, <see cref="ShellLaunchState.Running"/> and
    /// <see cref="ShellLaunchState.Opened"/> shells as open. Whatever goes wrong, the launch ends with one end state, and
    /// that state is the result and the last state that <paramref name="progress"/> gets. After the request was sent, a
    /// cancellation ends as <see cref="ShellLaunchState.Abandoned"/> and a failure as
    /// <see cref="ShellLaunchState.ConnectionLost"/>, because the broker may have started <c>wslc</c>.
    /// </summary>
    public async Task<ShellLaunchResult> RunAsync(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(guard);
        ShellLaunchResult result;
        try
        {
            result = await StartAsync(request, guard, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Nothing was sent. Once the request is sent, ServeAsync ends a cancellation as Abandoned.
            result = new(ShellLaunchState.Cancelled);
        }
        catch (Exception)
        {
            // Nothing was sent either: ServeAsync ends every failure after the request as ConnectionLost. The caller
            // always gets an end state, so it never keeps a pending shell that does not exist.
            result = new(ShellLaunchState.Refused, ShellLaunchReason.UnexpectedFailure);
        }
        Report(progress, result.State, result.Reason);
        return result;
    }

    private async Task<ShellLaunchResult> StartAsync(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState>? progress,
        CancellationToken cancellationToken)
    {
        if (!ShellInput.IsValid(request))
            return new(ShellLaunchState.Refused, ShellLaunchReason.InvalidRequest);

        var unavailable = ShellLaunchPrerequisites.Check(broker, terminal, out var brokerLocation);
        if (unavailable != ShellLaunchReason.None)
            return new(ShellLaunchState.Unavailable, unavailable);

        ShellPeerIdentity self;
        try { self = inspector.InspectSelf(); }
        catch (ShellPeerException) { return new(ShellLaunchState.Refused, ShellLaunchReason.PeerUnverifiable); }
        if (self.UserSid is null || self.Elevation == ShellElevation.Unknown)
            return new(ShellLaunchState.Refused, ShellLaunchReason.PeerUnverifiable);
        var expected = new ShellPeerExpectation(
            self.UserSid, self.Elevation, self.PackageFamilyName, brokerLocation.ImagePath!);

        var token = ShellLaunchToken.Create();
        IShellPipeServer server;
        try { server = pipes.Create(token, settings.TokenLifetime); }
        catch (ShellPipeException) { return new(ShellLaunchState.Unavailable, ShellLaunchReason.PipeUnavailable); }
        try
        {
            // The pipe exists before Terminal starts, so the broker finds it at once.
            var started = await Task.Run(
                () => terminal.Start(brokerLocation.AliasPath!, token), CancellationToken.None).ConfigureAwait(false);
            switch (started)
            {
                case WindowsTerminalStartResult.Started:
                    break;
                case WindowsTerminalStartResult.PackageMissing:
                    return new(ShellLaunchState.Unavailable, ShellLaunchReason.TerminalMissing);
                case WindowsTerminalStartResult.AliasMissing:
                    return new(ShellLaunchState.Unavailable, ShellLaunchReason.TerminalAliasOff);
                case WindowsTerminalStartResult.PathRefused:
                    return new(ShellLaunchState.Unavailable, ShellLaunchReason.BrokerPathUnsafe);
                default:
                    return new(ShellLaunchState.TerminalNotStarted);
            }
            Report(progress, ShellLaunchState.Pending, ShellLaunchReason.None);

            IShellPipeConnection? connection;
            try { connection = await server.AcceptAsync(cancellationToken).ConfigureAwait(false); }
            catch (ShellPipeException) { return new(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly); }
            if (connection is null)
                return new(ShellLaunchState.NoBroker);
            try
            {
                return await ServeAsync(connection, expected, token, request, guard, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally { await CloseAsync(connection).ConfigureAwait(false); }
        }
        finally { await CloseAsync(server).ConfigureAwait(false); }
    }

    private async Task<ShellLaunchResult> ServeAsync(
        IShellPipeConnection connection, ShellPeerExpectation expected, ShellLaunchToken token,
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState>? progress,
        CancellationToken cancellationToken)
    {
        IShellPeer peer;
        try { peer = inspector.Open(connection.PeerProcessId); }
        catch (ShellPeerException) { return new(ShellLaunchState.Refused, ShellLaunchReason.PeerUnverifiable); }
        using (peer)
        {
            var mismatch = ShellPeerPolicy.Check(expected, peer.Identity, connection.ConnectedAt);
            if (mismatch != ShellPeerMismatch.None)
                return FromMismatch(mismatch);

            ShellMessage? first;
            try
            {
                first = await ReadAsync(connection.Stream, settings.HelloTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // A pipe that closes under a read ends it with an end of stream or with this error, depending on timing.
                return new(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly);
            }
            catch (Exception exception) when (IsPipeFailure(exception, cancellationToken))
            {
                return new(ShellLaunchState.Refused, ShellLaunchReason.ProtocolError);
            }
            if (first is null)
                return new(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly);
            if (first is not ShellBrokerHello hello || !ShellLaunchToken.TryParse(hello.Token, out var echoed) ||
                !token.Equals(echoed))
                return new(ShellLaunchState.Refused, ShellLaunchReason.ProtocolError);

            // Between the review and now, the session or the container may have changed.
            var confirmed = await ConfirmAsync(guard, cancellationToken).ConfigureAwait(false);
            if (confirmed != ShellLaunchReason.None)
            {
                await TrySendAsync(
                    connection.Stream, new ShellDeclinedMessage(request.DeclinedText, request.Texts.PressEnter),
                    cancellationToken).ConfigureAwait(false);
                return new(ShellLaunchState.Declined, confirmed);
            }
            if (!peer.IsStillRunning())
                return new(ShellLaunchState.Refused, ShellLaunchReason.PeerNotRunning);

            // A cancellation up to here has sent nothing.
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // The largest frame, 4 bytes and at most 16 KB, fits into the empty 64 KB buffer of the pipe, so this write never
                // waits for the broker: the request goes whole or not at all. That gives one clear moment after which a
                // cancellation is Abandoned and not Cancelled. A pipe test pins both sizes.
                await ShellMessageCodec.WriteAsync(
                    connection.Stream,
                    new ShellStartMessage(request.SessionName, request.ContainerId, request.ShellPath, request.Texts),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                return new(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly);
            }

            // From here the broker has the request and may start wslc, whatever happens on PodWin's side.
            try
            {
                return await FollowAsync(connection.Stream, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new(ShellLaunchState.Abandoned);
            }
            catch (Exception)
            {
                return new(ShellLaunchState.ConnectionLost);
            }
        }
    }

    private async Task<ShellLaunchResult> FollowAsync(
        Stream stream, IProgress<ShellLaunchState>? progress, CancellationToken cancellationToken)
    {
        ShellMessage? report;
        try
        {
            report = await ReadAsync(stream, settings.StartReportTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsPipeFailure(exception, cancellationToken))
        {
            return new(ShellLaunchState.ConnectionLost);
        }
        if (report is ShellStartFailedMessage)
            return new(ShellLaunchState.StartFailed);
        if (report is not ShellStartedMessage)
            return new(ShellLaunchState.ConnectionLost);

        // The first window runs from the report that wslc started. The timer exists before anyone is told.
        using var timerSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var early = Task.Delay(settings.EarlyExitWindow, time, timerSource.Token);
        var ending = ShellMessageCodec.ReadAsync(stream, ShellMessageSource.Broker, cancellationToken).AsTask();
        Report(progress, ShellLaunchState.Running, ShellLaunchReason.None);
        var opened = false;
        try
        {
            if (await Task.WhenAny(ending, early).ConfigureAwait(false) == early && early.IsCompletedSuccessfully)
            {
                opened = true;
                Report(progress, ShellLaunchState.Opened, ShellLaunchReason.None);
            }
        }
        finally
        {
            await timerSource.CancelAsync().ConfigureAwait(false);
            try { await early.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        ShellMessage? last;
        try { last = await ending.ConfigureAwait(false); }
        catch (Exception exception) when (IsPipeFailure(exception, cancellationToken))
        {
            return new(ShellLaunchState.ConnectionLost);
        }
        if (last is not ShellEndedMessage ended)
            return new(ShellLaunchState.ConnectionLost);
        var state = opened
            ? ShellLaunchState.Ended
            : ShellExitClassifier.Classify(
                ended.ExitCode, TimeSpan.FromMilliseconds(ended.ElapsedMilliseconds), settings.EarlyExitWindow);
        return new(state, ShellLaunchReason.None, ended.ExitCode);
    }

    // None when the guard confirms. Otherwise the reason to decline: it said no, or it failed or did not answer in time.
    private async Task<ShellLaunchReason> ConfirmAsync(IShellLaunchGuard guard, CancellationToken cancellationToken)
    {
        using var deadline = new Deadline(settings.GuardTimeout, time, cancellationToken);
        try
        {
            // The wait ends at the deadline even for a guard that ignores its token. That guard is left to finish alone.
            var stillValid = await guard.IsStillValidAsync(deadline.Token).AsTask().WaitAsync(deadline.Token)
                .ConfigureAwait(false);
            return stillValid ? ShellLaunchReason.None : ShellLaunchReason.ContainerChanged;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A check that fails or does not answer in time confirms nothing. Only the caller's cancellation gets through.
            return ShellLaunchReason.NotConfirmed;
        }
    }

    private async Task<ShellMessage?> ReadAsync(Stream stream, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var deadline = new Deadline(timeout, time, cancellationToken);
        try
        {
            return await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.Broker, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.Expired && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    private static async Task TrySendAsync(Stream stream, ShellMessage message, CancellationToken cancellationToken)
    {
        try { await ShellMessageCodec.WriteAsync(stream, message, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }
    }

    // A pipe that is closed from the other end, or from ours, ends reads and writes in several ways. Only a cancellation
    // that the caller asked for is not a pipe failure.
    private static bool IsPipeFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is IOException or ShellProtocolException or TimeoutException or ObjectDisposedException ||
        (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static ShellLaunchResult FromMismatch(ShellPeerMismatch mismatch) => mismatch switch
    {
        ShellPeerMismatch.Elevation => new(ShellLaunchState.ElevationDiffers),
        ShellPeerMismatch.User => new(ShellLaunchState.Refused, ShellLaunchReason.UserDiffers),
        ShellPeerMismatch.Package => new(ShellLaunchState.Refused, ShellLaunchReason.PackageDiffers),
        ShellPeerMismatch.Image => new(ShellLaunchState.Refused, ShellLaunchReason.ImageDiffers),
        ShellPeerMismatch.NotRunning => new(ShellLaunchState.Refused, ShellLaunchReason.PeerNotRunning),
        ShellPeerMismatch.StartedAfterConnect => new(ShellLaunchState.Refused, ShellLaunchReason.PeerStartedLate),
        _ => new(ShellLaunchState.Refused, ShellLaunchReason.PeerUnverifiable)
    };

    // The result is known when the pipe is closed. A close that fails, for example on a pipe that the other end closed
    // first, must not replace it.
    private static async ValueTask CloseAsync(IAsyncDisposable resource)
    {
        try { await resource.DisposeAsync().ConfigureAwait(false); }
        catch (Exception) { }
    }

    // A log or a progress handler that fails must not end a launch or keep its end state from the caller.
    private void Report(IProgress<ShellLaunchState>? progress, ShellLaunchState state, ShellLaunchReason reason)
    {
        try { launchLog.Record(state, reason); }
        catch (Exception) { }
        try { progress?.Report(state); }
        catch (Exception) { }
    }

    private sealed class Deadline : IDisposable
    {
        private readonly CancellationTokenSource timer;
        private readonly CancellationTokenSource linked;

        public Deadline(TimeSpan timeout, TimeProvider time, CancellationToken cancellationToken)
        {
            timer = new CancellationTokenSource(timeout, time);
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        }

        public CancellationToken Token => linked.Token;

        public bool Expired => timer.IsCancellationRequested;

        public void Dispose()
        {
            linked.Dispose();
            timer.Dispose();
        }
    }
}
