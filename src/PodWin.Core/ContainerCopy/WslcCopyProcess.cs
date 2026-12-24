using System.Diagnostics;
using System.Text;
using static PodWin.Core.ProcessCleanup;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Runs <c>wslc</c> for a copy and hands its standard streams to the callbacks as bytes. Nothing is decoded as text, so
/// a TAR passes through exactly. Standard error is read to the end, so that WSLc never waits for it, and only the fixed
/// error names in it are used. The process is the copy's own: it is stopped in every outcome except a clean exit.
/// </summary>
public sealed class WslcCopyProcess(string executable, TimeSpan? exitTimeout = null) : IContainerCopyProcess
{
    private const int errorTextLimit = 64 * 1024;
    private static readonly TimeSpan earlyExitWait = TimeSpan.FromSeconds(10);
    private readonly TimeSpan exitWait = exitTimeout ?? TimeSpan.FromMinutes(2);

    internal Action<Process>? KillProcessTree { get; init; }

    public async Task<ContainerCopyProcessResult> RunAsync(
        IReadOnlyList<string> arguments, ContainerCopyStreams streams, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(streams);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        cancellationToken.ThrowIfCancellationRequested();
        if (!process.Start())
            throw new IOException("The WSLc process could not be started.");

        Task<string>? errorText = null;
        Task? exit = null;
        Task? discard = null;
        // A read from a pipe can't be canceled, so Cancel ends the process, which ends the read.
        using var killOnCancel = cancellationToken.Register(() => _ = StartKillTree(process, KillProcessTree));
        try
        {
            errorText = ReadErrorTextAsync(process.StandardError.BaseStream);
            exit = process.WaitForExitAsync(CancellationToken.None);
            var inputEndedEarly = false;
            if (streams.ReadOutput is { } readOutput)
            {
                // The process never gets input in this direction. It must not wait for it.
                CloseInput(process);
                await readOutput(process.StandardOutput.BaseStream, cancellationToken).ConfigureAwait(false);
                discard = DiscardAsync(process.StandardOutput.BaseStream);
            }
            else
            {
                discard = DiscardAsync(process.StandardOutput.BaseStream);
                if (streams.WriteInput is { } writeInput)
                    inputEndedEarly = await WriteInputAsync(process, writeInput, exit, cancellationToken).ConfigureAwait(false);
                else
                    CloseInput(process);
            }

            try
            {
                await exit.WaitAsync(exitWait, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException("WSLc did not finish after the copy.");
            }

            await WaitBestEffortAsync(discard).ConfigureAwait(false);
            await WaitBestEffortAsync(errorText).ConfigureAwait(false);
            // Cancel ends the process, and its end can be seen before the cancel is. WSLc didn't fail then.
            if (process.ExitCode != 0)
                cancellationToken.ThrowIfCancellationRequested();
            var failure = process.ExitCode == 0
                ? ContainerCopyProcessFailure.None
                : Classify(errorText.IsCompletedSuccessfully ? await errorText.ConfigureAwait(false) : "");
            return new ContainerCopyProcessResult(process.ExitCode, failure, inputEndedEarly);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The callbacks fail in other ways when the pipes close under them. The reason was Cancel.
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            await StopAsync(process, exit, errorText, discard).ConfigureAwait(false);
        }
    }

    private static async Task<bool> WriteInputAsync(
        Process process, Func<Stream, CancellationToken, Task> write, Task exit, CancellationToken cancellationToken)
    {
        var input = process.StandardInput.BaseStream;
        try
        {
            await write(input, cancellationToken).ConfigureAwait(false);
            await input.FlushAsync(cancellationToken).ConfigureAwait(false);
            input.Close();
            return false;
        }
        catch (IOException)
        {
            // WSLc can stop reading early, for example when the folder in the container does not exist. Its exit code
            // and its error name say why. A pipe that is broken for any other reason is a failure.
            if (await ExitedWithinAsync(exit, earlyExitWait, cancellationToken).ConfigureAwait(false))
                return true;
            throw;
        }
    }

    private static async Task<bool> ExitedWithinAsync(Task exit, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            await exit.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static void CloseInput(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
    }

    private static async Task<string> ReadErrorTextAsync(Stream stream)
    {
        var buffer = new byte[4096];
        using var kept = new MemoryStream();
        int count;
        while ((count = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            var room = errorTextLimit - (int)kept.Length;
            if (room > 0)
                kept.Write(buffer, 0, Math.Min(room, count));
        }
        return Encoding.UTF8.GetString(kept.ToArray());
    }

    private static async Task DiscardAsync(Stream stream)
    {
        var buffer = new byte[16 * 1024];
        while (await stream.ReadAsync(buffer).ConfigureAwait(false) > 0)
        {
        }
    }

    // The CLI ends a failure with "Error code: <name>". The names are not localized and are the same in WSLc 3.0.3
    // to 3.1.0: ERROR_PATH_NOT_FOUND for a 404 from the engine's archive route, WSLC_E_CONTAINER_NOT_FOUND and
    // WSLC_E_CONTAINER_DELETED for a container that is gone.
    internal static ContainerCopyProcessFailure Classify(string errorText)
    {
        if (ContainsToken(errorText, "ERROR_PATH_NOT_FOUND") || ContainsToken(errorText, "0x80070003"))
            return ContainerCopyProcessFailure.PathNotFound;
        if (ContainsToken(errorText, "WSLC_E_CONTAINER_NOT_FOUND") || ContainsToken(errorText, "WSLC_E_CONTAINER_DELETED"))
            return ContainerCopyProcessFailure.ContainerNotFound;
        return ContainerCopyProcessFailure.Other;
    }

    private static bool ContainsToken(string text, string token)
    {
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            var end = index + token.Length;
            if ((index == 0 || !IsIdentifierCharacter(text[index - 1])) &&
                (end == text.Length || !IsIdentifierCharacter(text[end])))
                return true;
            index = end;
        }
        return false;
    }

    private static bool IsIdentifierCharacter(char value) =>
        value is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_';

    // Only the copy's own process is stopped, and the cleanup is bounded, so that it can neither hang the copy nor
    // replace the failure that is being reported.
    private async Task StopAsync(Process process, params Task?[] background)
    {
        try
        {
            if (!process.HasExited)
            {
                await WaitBestEffortAsync(StartKillTree(process, KillProcessTree)).ConfigureAwait(false);
                await WaitBestEffortAsync(process.WaitForExitAsync(CancellationToken.None)).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
        }

        foreach (var task in background)
        {
            if (task is not null)
                await WaitBestEffortAsync(task).ConfigureAwait(false);
        }
    }
}
