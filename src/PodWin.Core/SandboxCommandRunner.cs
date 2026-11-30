using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PodWin.Core.Contracts;

namespace PodWin.Core;

// The command was cancelled or timed out but its tracked process could not be confirmed stopped.
public sealed class SandboxExecutionUnconfirmedException(string message) : IOException(message);

public static class SandboxCommandRunner
{
    public static readonly TimeSpan DefaultKillConfirmation = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan ControlProcessTimeout = TimeSpan.FromSeconds(2);

    private static readonly ConditionalWeakTable<
        ISandboxNativeContainer, SandboxCommandProbeCache> probeCaches = new();

    public static async Task<ExecResult> RunAsync(
        ISandboxNativeContainer container,
        ImmutableArray<string> argv,
        SandboxLimits limits,
        CancellationToken token,
        TimeSpan? killConfirmation = null,
        ImmutableDictionary<string, string>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(limits);
        if (argv.IsDefaultOrEmpty)
            throw new ArgumentException("argv must not be empty.", nameof(argv));
        if (string.IsNullOrEmpty(argv[0]))
            throw new ArgumentException("argv[0] must not be null or empty.", nameof(argv));
        foreach (var element in argv)
            if (element is null)
                throw new ArgumentException("argv must not contain null elements.", nameof(argv));
        token.ThrowIfCancellationRequested();

        var commandPlan = SandboxCommandPlan.Create();
        SandboxCommandWrapperMode wrapperMode = SandboxCommandWrapperMode.Unavailable;
        if (!argv[0].StartsWith('-'))
        {
            try
            {
                wrapperMode = await GetWrapperModeAsync(
                    container, commandPlan.ProbeArgv, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // A missing or unusable shell preserves the legacy direct-exec path.
            }
        }
        token.ThrowIfCancellationRequested();

        ImmutableArray<string> nativeArgv = wrapperMode == SandboxCommandWrapperMode.Unavailable
            ? argv
            : commandPlan.BuildWrapperArgv(argv, wrapperMode);
        var process = environment is { IsEmpty: false }
            ? container.CreateProcess(nativeArgv, environment)
            : container.CreateProcess(nativeArgv);
        var stdout = new BoundedOutputCollector(limits.OutputLimitBytes);
        var stderr = new BoundedOutputCollector(limits.OutputLimitBytes);
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnStdout(ReadOnlyMemory<byte> chunk) => stdout.Append(chunk.Span);
        void OnStderr(ReadOnlyMemory<byte> chunk) => stderr.Append(chunk.Span);
        void OnExited(int code) => exit.TrySetResult(code);

        try
        {
            process.StandardOutput += OnStdout;
            process.StandardError += OnStderr;
            process.Exited += OnExited;

            process.Start();

            int exitCode = 0;
            bool cancelled = false;
            try
            {
                exitCode = await exit.Task.WaitAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested && !exit.Task.IsCompleted)
            {
                cancelled = true;
            }

            if (cancelled)
            {
                TimeSpan timeout = killConfirmation ?? DefaultKillConfirmation;
                bool stopped = await StopAndConfirmAsync(
                    container, commandPlan, wrapperMode, exit.Task, timeout).ConfigureAwait(false);
                if (stopped)
                    throw new OperationCanceledException(token);
                throw new SandboxExecutionUnconfirmedException(
                    "The tracked sandbox command process could not be confirmed stopped.");
            }

            return SandboxOutputComposer.Compose(exitCode, stdout.Seal(), stderr.Seal(), limits.OutputLimitBytes);
        }
        finally
        {
            process.StandardOutput -= OnStdout;
            process.StandardError -= OnStderr;
            process.Exited -= OnExited;
            process.Dispose();
        }
    }

    private static Task<SandboxCommandWrapperMode> GetWrapperModeAsync(
        ISandboxNativeContainer container, ImmutableArray<string> probeArgv,
        CancellationToken token)
    {
        var cache = probeCaches.GetValue(container, static _ => new SandboxCommandProbeCache());
        return cache.GetAsync(container, probeArgv, token);
    }

    private static async Task<bool> StopAndConfirmAsync(
        ISandboxNativeContainer container,
        SandboxCommandPlan commandPlan,
        SandboxCommandWrapperMode wrapperMode,
        Task<int> exit,
        TimeSpan timeout)
    {
        using var confirmation = new CancellationTokenSource(timeout);
        Task kill = wrapperMode == SandboxCommandWrapperMode.Unavailable
            ? Task.CompletedTask
            : TryRunKillAsync(container, commandPlan.KillArgv, confirmation.Token);
        Task delay = Task.Delay(Timeout.InfiniteTimeSpan, confirmation.Token);
        await Task.WhenAny(exit, delay).ConfigureAwait(false);
        bool stopped = exit.IsCompleted;
        await confirmation.CancelAsync().ConfigureAwait(false);
        try { await kill.ConfigureAwait(false); } catch { }
        return stopped;
    }

    public static async Task<int> StopPidInContainerAsync(
        ISandboxNativeContainer container, uint containerPid, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(container);
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            containerPid,
            1u,
            nameof(containerPid));
        SandboxCommandPlan plan = SandboxCommandPlan.Create();
        SandboxCommandWrapperMode mode =
            SandboxCommandPlan.ModeFromProbeExitCode(
                await RunBoundedControlProcessAsync(
                    container,
                    plan.ProbeArgv,
                    token).ConfigureAwait(false));
        if (mode == SandboxCommandWrapperMode.Unavailable)
        {
            throw new SandboxCapabilityUnavailableException(
                "In-container PID control is unavailable for this image.");
        }

        // A4 targets the relay PID directly. The relay is not launched
        // through #565's setsid wrapper, so pgid == pid is not guaranteed
        // and a group kill could affect unrelated same-user processes.
        // The sandbox is already the same-user trust boundary; PID + /proc
        // start time prevents ordinary PID reuse without rejecting that relay.
        SandboxCommandWrapperMode selectedMode =
            SandboxCommandWrapperMode.PidOnly;
        try
        {
            if (await RunBoundedControlProcessAsync(
                    container,
                    plan.RecordPidArgv(
                        containerPid,
                        selectedMode),
                    token).ConfigureAwait(false) != 0)
            {
                throw new IOException(
                    "The in-container process identity could not be recorded.");
            }

            return await RunBoundedControlProcessAsync(
                container,
                plan.KillArgv,
                token).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                using var cleanup =
                    new CancellationTokenSource(ControlProcessTimeout);
                await RunControlProcessAsync(
                    container,
                    plan.CleanupArgv,
                    cleanup.Token).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private static async Task<int> RunBoundedControlProcessAsync(
        ISandboxNativeContainer container,
        ImmutableArray<string> argv,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout =
            CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ControlProcessTimeout);
        try
        {
            return await RunControlProcessAsync(
                container,
                argv,
                timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new SandboxExecutionUnconfirmedException(
                "The in-container process stop could not be confirmed " +
                "before the control process timed out.");
        }
    }

    private static async Task TryRunKillAsync(
        ISandboxNativeContainer container, ImmutableArray<string> argv, CancellationToken token)
    {
        try
        {
            await RunControlProcessAsync(container, argv, token).ConfigureAwait(false);
        }
        catch
        {
            // A failed kill must not leak its message or abort the confirmation wait.
        }
    }

    private static async Task<int> RunControlProcessAsync(
        ISandboxNativeContainer container, ImmutableArray<string> argv, CancellationToken token)
    {
        var process = container.CreateProcess(argv);
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnExited(int code) => exit.TrySetResult(code);
        process.Exited += OnExited;
        try
        {
            process.Start();
            return await exit.Task.WaitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            process.Exited -= OnExited;
            process.Dispose();
        }
    }

    private sealed class SandboxCommandProbeCache
    {
        private readonly object sync = new();
        private string? containerId;
        private bool identityInitialized;
        private long identityVersion;
        private SandboxCommandWrapperMode cachedMode = SandboxCommandWrapperMode.Unavailable;
        private Task<SandboxCommandWrapperMode>? inFlight;

        internal async Task<SandboxCommandWrapperMode> GetAsync(
            ISandboxNativeContainer container, ImmutableArray<string> probeArgv,
            CancellationToken token)
        {
            string currentId = container.Id;
            Task<SandboxCommandWrapperMode> probe;
            TaskCompletionSource<SandboxCommandWrapperMode>? start = null;
            long version;

            lock (sync)
            {
                if (!identityInitialized ||
                    !string.Equals(containerId, currentId, StringComparison.Ordinal))
                {
                    containerId = currentId;
                    identityInitialized = true;
                    identityVersion++;
                    cachedMode = SandboxCommandWrapperMode.Unavailable;
                    inFlight = null;
                }

                if (cachedMode != SandboxCommandWrapperMode.Unavailable)
                    return cachedMode;

                if (inFlight is { } pending)
                {
                    probe = pending;
                }
                else
                {
                    start = new TaskCompletionSource<SandboxCommandWrapperMode>(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                    probe = inFlight = start.Task;
                }
                version = identityVersion;
            }

            if (start is not null)
                _ = ProbeAndPublishAsync(
                    container, probeArgv, currentId, version, start);

            return await probe.WaitAsync(token).ConfigureAwait(false);
        }

        private async Task ProbeAndPublishAsync(
            ISandboxNativeContainer container, ImmutableArray<string> probeArgv,
            string containerId, long version,
            TaskCompletionSource<SandboxCommandWrapperMode> completion)
        {
            SandboxCommandWrapperMode mode = SandboxCommandWrapperMode.Unavailable;
            try
            {
                using var timeout = new CancellationTokenSource(ControlProcessTimeout);
                int exitCode = await RunControlProcessAsync(
                    container, probeArgv, timeout.Token).ConfigureAwait(false);
                mode = SandboxCommandPlan.ModeFromProbeExitCode(exitCode);
            }
            catch
            {
                // A failed or timed-out probe is not cached and uses the legacy direct-exec path.
            }

            lock (sync)
            {
                if (identityVersion == version &&
                    string.Equals(this.containerId, containerId, StringComparison.Ordinal) &&
                    ReferenceEquals(inFlight, completion.Task))
                {
                    inFlight = null;
                    if (mode is SandboxCommandWrapperMode.PidOnly
                        or SandboxCommandWrapperMode.ProcessGroup)
                        cachedMode = mode;
                    else
                        cachedMode = SandboxCommandWrapperMode.Unavailable;
                }
            }
            completion.TrySetResult(mode);
        }
    }
}
