using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using static PodWin.Core.ProcessCleanup;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Runs <c>wslc</c> for a copy. A copy from a container reads the standard output of the process as bytes, and a copy into
/// a container gives the process a file as its standard input (<see cref="ContainerCopyInput"/>) and watches how far WSLc has
/// read it. Nothing is decoded as text, so a TAR passes through exactly. Standard error is read to the end, so that WSLc never
/// waits for it, and only the fixed error names in it are used. The process is the copy's own: it is stopped in every outcome
/// except a clean exit.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WslcCopyProcess(string executable, TimeSpan? exitTimeout = null) : IContainerCopyProcess
{
    private const int errorTextLimit = 64 * 1024;
    private static readonly TimeSpan inputPollInterval = TimeSpan.FromMilliseconds(100);
    private readonly TimeSpan exitWait = exitTimeout ?? TimeSpan.FromMinutes(2);

    internal Action<Process>? KillProcessTree { get; init; }

    public async Task<ContainerCopyProcessResult> RunAsync(
        IReadOnlyList<string> arguments, ContainerCopyStreams streams, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(streams);
        if (streams.Input is not null && streams.ReadOutput is not null)
            throw new ArgumentException("A copy has an input or an output, not both.", nameof(streams));
        var input = streams.Input;
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                // The input of a copy into a container is the file itself. A copy from a container gives the process an
                // input that is closed at once.
                RedirectStandardInput = input is null,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        if (input is not null)
            process.StartInfo.StandardInputHandle = input.File;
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
            // From here on files may be in the container.
            input?.Taken(0);
            errorText = ReadErrorTextAsync(process.StandardError.BaseStream);
            exit = process.WaitForExitAsync(CancellationToken.None);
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
                if (input is null)
                    CloseInput(process);
            }

            if (input is null)
                await WaitForExitAsync(exit, cancellationToken).ConfigureAwait(false);
            else
                await WatchInputAsync(input, exit, cancellationToken).ConfigureAwait(false);

            await WaitBestEffortAsync(discard).ConfigureAwait(false);
            await WaitBestEffortAsync(errorText).ConfigureAwait(false);
            // Cancel ends the process, and its end can be seen before the cancel is. WSLc didn't fail then.
            if (process.ExitCode != 0)
                cancellationToken.ThrowIfCancellationRequested();
            var failure = process.ExitCode == 0
                ? ContainerCopyProcessFailure.None
                : Classify(errorText.IsCompletedSuccessfully ? await errorText.ConfigureAwait(false) : "");
            // WSLc that took a part of the file and not the end of it stopped reading early, whatever its exit code says.
            // A position of 0 says nothing: another WSLc might read the file in another way.
            var taken = input is null ? 0 : NativeFiles.Position(input.File);
            return new ContainerCopyProcessResult(process.ExitCode, failure, input is not null && taken > 0 && taken < input.Length);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The callbacks fail in other ways when the pipes close under them. The reason was Cancel.
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            await StopAsync(process, exit, errorText, discard).ConfigureAwait(false);
            await CloseOutputsAsync(process).ConfigureAwait(false);
            if (input is not null)
                ReportPositionOnceMore(input);
        }
    }

    private async Task WaitForExitAsync(Task exit, CancellationToken cancellationToken)
    {
        try
        {
            await exit.WaitAsync(exitWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("WSLc did not finish after the copy.");
        }
    }

    // A copy has no limit for the whole of it, because a file can be as large as the person likes. WSLc has to keep taking the
    // file, though: a copy that makes no progress for the wait ends, and so does one that has taken the last byte and does
    // not end. The position of the file is read about every 100 ms, and the caller is told when it moved.
    private async Task WatchInputAsync(ContainerCopyInput input, Task exit, CancellationToken cancellationToken)
    {
        var position = 0L;
        var moved = Stopwatch.GetTimestamp();
        while (!exit.IsCompleted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await exit.WaitAsync(inputPollInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }

            var now = NativeFiles.Position(input.File);
            if (now != position)
            {
                position = now;
                moved = Stopwatch.GetTimestamp();
                input.Taken(now);
            }
            else if (!exit.IsCompleted && Stopwatch.GetElapsedTime(moved) >= exitWait)
            {
                throw new TimeoutException(position >= input.Length
                    ? "WSLc did not finish after the copy."
                    : "WSLc did not take the copy any further.");
            }
        }
    }

    // After the process has ended or was stopped the position hardly moves any more, so the caller knows closely where a copy
    // that was canceled or failed ended. A position that can't be read leaves the caller with the last one that it was told.
    private static void ReportPositionOnceMore(ContainerCopyInput input)
    {
        long position;
        try
        {
            position = NativeFiles.Position(input.File);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            return;
        }

        input.Taken(position);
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
