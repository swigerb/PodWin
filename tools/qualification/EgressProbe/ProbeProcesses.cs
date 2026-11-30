using System.Buffers;
using Microsoft.WSL.Containers;
using Windows.Storage.Streams;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.Qualification.EgressProbe;

internal sealed record EventProcessResult(
    int ExitCode,
    byte[] StandardOutput,
    byte[] StandardError,
    bool TimedOut,
    bool StandardOutputTruncated,
    bool StandardErrorTruncated);

internal sealed class ProbeProcess : IDisposable
{
    private readonly SdkProcess process;
    private readonly TaskCompletionSource<int> exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SdkProcess Native => process;
    public int ExitCode => process.ExitCode;
    public Task<int> Exited => exit.Task;

    public ProbeProcess(SdkProcess process)
    {
        this.process = process;
        process.Exited += OnExited;
    }

    public void Start()
    {
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException("start", ex);
        }
    }

    public async Task<int> WaitForExitAsync(TimeSpan timeout)
    {
        return await exit.Task.WaitAsync(timeout).ConfigureAwait(false);
    }

    public void Dispose()
    {
        process.Exited -= OnExited;
        process.Dispose();
    }

    private void OnExited(int code) => exit.TrySetResult(code);
}

internal static class ProbeProcesses
{
    public static SdkProcess CreateStream(
        Container container, IReadOnlyList<string> command,
        IReadOnlyDictionary<string, string>? environment = null) =>
        container.CreateProcess(Settings(command, ProcessOutputMode.Stream, true, environment));

    public static SdkProcess CreateEvent(
        Container container, IReadOnlyList<string> command,
        IReadOnlyDictionary<string, string>? environment = null) =>
        container.CreateProcess(Settings(command, ProcessOutputMode.Event, false, environment));

    public static async Task<EventProcessResult> RunEventAsync(
        Container container, IReadOnlyList<string> command, TimeSpan timeout,
        IReadOnlyDictionary<string, string>? environment = null, CancellationToken token = default)
    {
        using var process = new ProbeEventCapture(CreateEvent(container, command, environment));
        process.Start();
        try
        {
            int code = await process.Process.WaitForExitAsync(timeout).WaitAsync(token).ConfigureAwait(false);
            await ProbeEventCapture.DrainAsync().ConfigureAwait(false);
            return new(
                code,
                process.StandardOutput,
                process.StandardError,
                false,
                process.StandardOutputTruncated,
                process.StandardErrorTruncated);
        }
        catch (TimeoutException)
        {
            return new(
                process.Process.Native.State == ProcessState.Running ? -1 : process.Process.ExitCode,
                process.StandardOutput,
                process.StandardError,
                true,
                process.StandardOutputTruncated,
                process.StandardErrorTruncated);
        }
    }

    public static string NewHelperMarker() =>
        $"podwin-q550-{Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12))}";

    public static string HelperPidFilePath(string marker)
    {
        if (marker.Length == 0 || marker.Any(value =>
                !(value is >= 'a' and <= 'z' ||
                  value is >= 'A' and <= 'Z' ||
                  value is >= '0' and <= '9' ||
                  value is '-' or '_')))
            throw new ArgumentException("The helper marker contains an unsafe path character.", nameof(marker));
        return $"/tmp/{marker}.pid";
    }

    public static async Task<InContainerPidResolution> ResolveInContainerPidAsync(
        Container container, string marker, CancellationToken token)
    {
        const string script = """
            pid_file=${PODWIN_Q550_PID_FILE-}
            [[ -n "$pid_file" ]] || exit 3
            malformed=
            for ((attempt=0; attempt<20; attempt++)); do
              if [[ -s "$pid_file" ]]; then
                pid=$(<"$pid_file")
                if [[ "$pid" =~ ^[1-9][0-9]*$ ]]; then
                  if [[ -d "/proc/$pid" ]]; then
                    printf '%s\n' "$pid"
                    exit 0
                  fi
                else
                  malformed=1
                fi
              fi
              sleep 0.1
            done
            [[ -z "$malformed" ]] || exit 2
            exit 1
            """;
        try
        {
            string pidFile = HelperPidFilePath(marker);
            EventProcessResult result = await RunEventAsync(
                container, ["bash", "-c", script, "podwin-q550-pid-resolver"],
                TimeSpan.FromSeconds(5),
                new Dictionary<string, string>
                {
                    ["PODWIN_Q550_PID_FILE"] = pidFile
                },
                token).ConfigureAwait(false);
            return ProbeDecisions.ClassifyInContainerPidResolution(
                result.ExitCode,
                result.TimedOut,
                result.StandardOutputTruncated,
                System.Text.Encoding.ASCII.GetString(result.StandardOutput));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return ProbeDecisions.ClassifyInContainerPidResolution(
                -1, timedOut: false, outputTruncated: false, string.Empty);
        }
    }

    private static ProcessSettings Settings(
        IReadOnlyList<string> command, ProcessOutputMode outputMode, bool standardInput,
        IReadOnlyDictionary<string, string>? environment)
    {
        var settings = new ProcessSettings
        {
            CommandLine = new List<string>(
                ProbeDecisions.NormalizeInContainerCommand(command)),
            OutputMode = outputMode,
            EnableStandardInput = standardInput
        };
        if (environment is not null)
        {
            foreach ((string key, string value) in environment)
                settings.EnvironmentVariables.Add(key, value);
        }
        return settings;
    }

    private sealed class ProbeEventCapture : IDisposable
    {
        private const int maximumBytesPerStream = 8 * 1024 * 1024;
        private readonly BoundedCapture output = new(maximumBytesPerStream);
        private readonly BoundedCapture error = new(maximumBytesPerStream);
        private readonly object sync = new();

        public ProbeProcess Process { get; }
        public byte[] StandardOutput { get { lock (sync) return output.ToArray(); } }
        public byte[] StandardError { get { lock (sync) return error.ToArray(); } }
        public bool StandardOutputTruncated { get { lock (sync) return output.Truncated; } }
        public bool StandardErrorTruncated { get { lock (sync) return error.Truncated; } }

        public ProbeEventCapture(SdkProcess process)
        {
            Process = new ProbeProcess(process);
            process.OutputReceived += OnOutput;
            process.ErrorReceived += OnError;
        }

        public void Start() => Process.Start();

        public static Task DrainAsync() => Task.Delay(25);

        public void Dispose()
        {
            lock (sync)
            {
                Process.Native.OutputReceived -= OnOutput;
                Process.Native.ErrorReceived -= OnError;
            }
            Process.Dispose();
            output.Dispose();
            error.Dispose();
        }

        private void OnOutput(byte[] data)
        {
            lock (sync)
            {
                output.Write(data);
            }
        }

        private void OnError(byte[] data)
        {
            lock (sync)
            {
                error.Write(data);
            }
        }

        private sealed class BoundedCapture(int maximumBytes) : IDisposable
        {
            private readonly MemoryStream stream = new();

            public bool Truncated { get; private set; }

            public void Write(byte[] data)
            {
                int remaining = maximumBytes - checked((int)stream.Length);
                int count = Math.Min(remaining, data.Length);
                if (count > 0)
                    stream.Write(data, 0, count);
                if (count != data.Length)
                    Truncated = true;
            }

            public byte[] ToArray() => stream.ToArray();
            public void Dispose() => stream.Dispose();
        }
    }
}

internal static class ProbeStreamHelpers
{
    public static ProbePipes Open(SdkProcess process, StreamAdapter adapter)
    {
        IOutputStream input;
        IInputStream output;
        IInputStream error;
        try
        {
            input = process.GetInputStream();
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException("stdin.open", ex);
        }
        try
        {
            output = process.GetOutputStream(ProcessOutputHandle.StandardOutput);
        }
        catch (Exception ex)
        {
            input.Dispose();
            throw new ProbeOperationException("stdout.open", ex);
        }
        try
        {
            error = process.GetOutputStream(ProcessOutputHandle.StandardError);
        }
        catch (Exception ex)
        {
            input.Dispose();
            output.Dispose();
            throw new ProbeOperationException("stderr.open", ex);
        }
        return ProbePipes.Create(adapter, input, output, error);
    }

    public static async Task<int> ReadExactlyAsync(
        IProbeReader reader, Memory<byte> destination, CancellationToken token)
        => await ReadExactlyAsync(
            reader, destination, TimeSpan.FromSeconds(60), token).ConfigureAwait(false);

    public static async Task<int> ReadExactlyAsync(
        IProbeReader reader, Memory<byte> destination, TimeSpan timeout, CancellationToken token)
    {
        PwrpExactReadResult result = await PwrpExactReadLoop.ReadExactlyAsync(
            (buffer, readToken) => ReadAsync(reader, buffer, timeout, readToken),
            destination,
            token).ConfigureAwait(false);
        return result.BytesRead;
    }

    public static async Task<byte[]> ReadUntilEofAsync(
        IProbeReader reader, int initialCapacity = 16_384, int maximumBytes = 8 * 1024 * 1024,
        TimeSpan? timeout = null, CancellationToken token = default)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
        try
        {
            using var output = new MemoryStream();
            while (true)
            {
                int read = await ReadAsync(
                    reader, buffer, timeout ?? TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                if (read == 0)
                    return output.ToArray();
                if (output.Length + read > maximumBytes)
                    throw new IOException("The in-container output exceeded the probe capture bound.");
                output.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static async Task<int> ReadAsync(
        IProbeReader reader, Memory<byte> destination, TimeSpan timeout, CancellationToken token)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(timeout);
        try
        {
            return await reader.ReadAsync(destination, timeoutCts.Token)
                .WaitAsync(timeout, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ProbeOperationException(
                reader.Operation,
                new TimeoutException("The in-container read did not make progress in time."));
        }
        catch (TimeoutException ex) when (!token.IsCancellationRequested)
        {
            throw new ProbeOperationException(reader.Operation, ex);
        }
    }

    public static async Task WriteAndFlushAsync(
        IProbeWriter writer, ReadOnlyMemory<byte> source, TimeSpan timeout, CancellationToken token)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await writer.WriteAsync(source, timeoutCts.Token)
                .WaitAsync(timeout, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ProbeOperationException(
                writer.WriteOperation,
                new TimeoutException("The in-container write did not make progress in time."));
        }
        catch (TimeoutException ex) when (!token.IsCancellationRequested)
        {
            throw new ProbeOperationException(writer.WriteOperation, ex);
        }
        try
        {
            await writer.FlushAsync(timeoutCts.Token)
                .WaitAsync(timeout, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ProbeOperationException(
                writer.FlushOperation,
                new TimeoutException("The in-container flush did not make progress in time."));
        }
        catch (TimeoutException ex) when (!token.IsCancellationRequested)
        {
            throw new ProbeOperationException(writer.FlushOperation, ex);
        }
    }

    public static async Task StopHelperAsync(
        Container container,
        ProbeProcess process,
        ProbePipes? pipes,
        string marker,
        TimeSpan timeout)
    {
        if (process.Exited.IsCompleted)
            return;
        try { pipes?.DisposeStandardInput(); } catch { }
        if (await WaitForExitAsync(process.Exited, timeout).ConfigureAwait(false))
            return;
        InContainerPidResolution resolution =
            await ProbeProcesses.ResolveInContainerPidAsync(
                container, marker, CancellationToken.None).ConfigureAwait(false);
        if (!resolution.Found || resolution.Pid is null)
            return;
        try
        {
            await ProbeProcesses.RunEventAsync(
                container,
                ProbeDecisions.InContainerSignalCommand(resolution.Pid.Value, 9),
                TimeSpan.FromSeconds(15),
                token: CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }
        await WaitForExitAsync(process.Exited, timeout).ConfigureAwait(false);
    }

    private static async Task<bool> WaitForExitAsync(Task task, TimeSpan timeout)
    {
        try
        {
            await task.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
