using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace PodWin.Core;

/// <summary>Streams raw WSLc log bytes from one exact session without reconnecting.</summary>
public sealed class WslcContainerLogSource(
    string executable,
    RuntimeSession session,
    string container,
    ContainerLogOptions options,
    IReadOnlyList<string>? executablePrefixArguments = null) : IContainerLogSource
{
    private static readonly TimeSpan cleanupTimeout = TimeSpan.FromSeconds(1);

    public async IAsyncEnumerable<LogChunk> ReadAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(session);
        if (session.Name.Equals("default", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("An exact existing nondefault WSLc session is required.");
        var arguments = ContainerLogArguments.Build(session, container, options);
        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process();
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.CurrentDirectory
        };
        if (executablePrefixArguments is not null)
            foreach (var argument in executablePrefixArguments)
                startInfo.ArgumentList.Add(argument);
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        process.StartInfo = startInfo;

        cancellationToken.ThrowIfCancellationRequested();
        if (!process.Start())
            throw new IOException("The WSLc log process could not be started.");
        process.StandardInput.Close();

        using var pumps = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var channel = Channel.CreateBounded<LogChunk>(new BoundedChannelOptions(16)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
        var stdout = PumpAsync(process.StandardOutput.BaseStream, LogOutput.StandardOutput, channel.Writer, pumps.Token);
        var stderr = PumpAsync(process.StandardError.BaseStream, LogOutput.StandardError, channel.Writer, pumps.Token);
        var pumpsDone = CompleteChannelAsync(stdout, stderr, channel.Writer);
        try
        {
            await foreach (var chunk in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return chunk;
            await pumpsDone.ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new IOException($"The WSLc log process exited with code {process.ExitCode}.");
        }
        finally
        {
            pumps.Cancel();
            try
            {
                await StopProcessAsync(process, stdout, stderr, pumpsDone).ConfigureAwait(false);
            }
            finally
            {
                await ProcessCleanup.CloseOutputsAsync(process).ConfigureAwait(false);
            }
        }
    }

    private static async Task PumpAsync(
        Stream stream, LogOutput output, ChannelWriter<LogChunk> writer, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        try
        {
            int count;
            while ((count = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
                await writer.WriteAsync(new(output, buffer.AsMemory(0, count).ToArray()), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) { writer.TryComplete(exception); throw; }
    }

    private static async Task CompleteChannelAsync(
        Task stdout, Task stderr, ChannelWriter<LogChunk> writer)
    {
        try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); }
        catch (Exception exception) { writer.TryComplete(exception); throw; }
        writer.TryComplete();
    }

    private static async Task StopProcessAsync(
        Process process, Task stdout, Task stderr, Task pumpsDone)
    {
        Exception? cleanupFailure = null;
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(cleanupTimeout).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr, pumpsDone).WaitAsync(cleanupTimeout).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or
                                           System.ComponentModel.Win32Exception or TimeoutException)
        {
            cleanupFailure = exception;
        }
        if (cleanupFailure is not null)
            throw new IOException("The WSLc log process could not be stopped within the cleanup bound.", cleanupFailure);
    }
}
