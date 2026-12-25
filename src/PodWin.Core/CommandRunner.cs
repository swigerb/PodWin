using System.Diagnostics;
using System.Text;

namespace PodWin.Core;

public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError);

public interface ICommandRunner
{
    Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public sealed class CommandRunner(string executable, TimeSpan timeout, int outputLimit = 2_000_000,
    Encoding? outputEncoding = null) : ICommandRunner
{
    internal Action<Process>? KillProcessTree { get; init; }

    public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(outputLimit, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = outputEncoding ?? Encoding.UTF8,
                StandardErrorEncoding = outputEncoding ?? Encoding.UTF8
            }
        };
        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        cancellationToken.ThrowIfCancellationRequested();
        if (!process.Start())
            throw new IOException("The WSLc process could not be started.");
        Task<string>? stdout = null;
        Task<string>? stderr = null;
        Task? exit = null;
        try
        {
            // The CLI must never prompt for input; closing stdin matches the stream adapter.
            process.StandardInput.Close();
            stdout = ReadBoundedAsync(process.StandardOutput, deadline);
            stderr = ReadBoundedAsync(process.StandardError, deadline);
            exit = process.WaitForExitAsync(deadline.Token);
            await Task.WhenAll(stdout, stderr, exit).ConfigureAwait(false);
            return new CommandResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"WSLc did not finish within {timeout.TotalSeconds:0} seconds.");
        }
        finally
        {
            await StopBestEffortAsync(process, stdout, stderr, exit).ConfigureAwait(false);
            await ProcessCleanup.CloseOutputsAsync(process).ConfigureAwait(false);
        }
    }

    // Only the CLI process tree started by this operation is owned by PodWin. Cleanup uses the stream
    // adapter's one-second bound per step and swallows its own failures, so it can neither hang the
    // operation nor replace the timeout, output-limit, cancellation, or CLI failure being propagated.
    private async Task StopBestEffortAsync(Process process, params Task?[] background)
    {
        try
        {
            if (!process.HasExited)
            {
                await ProcessCleanup.WaitBestEffortAsync(ProcessCleanup.StartKillTree(process, KillProcessTree))
                    .ConfigureAwait(false);
                await ProcessCleanup.WaitBestEffortAsync(process.WaitForExitAsync(CancellationToken.None))
                    .ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
        }

        foreach (var task in background)
        {
            if (task is not null)
                await ProcessCleanup.WaitBestEffortAsync(task).ConfigureAwait(false);
        }
    }

    private async Task<string> ReadBoundedAsync(StreamReader reader, CancellationTokenSource deadline)
    {
        var builder = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), deadline.Token).ConfigureAwait(false)) != 0)
        {
            if (builder.Length + count > outputLimit)
            {
                await deadline.CancelAsync().ConfigureAwait(false);
                throw new InvalidDataException($"WSLc output exceeded the {outputLimit:N0}-character safety limit. No partial result was applied.");
            }
            builder.Append(buffer, 0, count);
        }
        return builder.ToString();
    }
}
