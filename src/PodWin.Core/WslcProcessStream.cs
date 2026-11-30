using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using static PodWin.Core.ProcessCleanup;

namespace PodWin.Core;

public sealed class WslcProcessStreamException(string message) : IOException(message);

/// <summary>Owns one consented WSLc process and its redirected streams for one NDJSON enumeration.</summary>
public static class WslcProcessStreamReader
{
    public static IAsyncEnumerable<WslcJsonLineStreamItem<T>> ReadAsync<T>(
        string executable,
        RuntimeSession session,
        RuntimeSession? confirmedSession,
        IRuntimePrerequisites prerequisites,
        RuntimeOperation operation,
        IReadOnlyList<string> commandArguments,
        Func<string, T> parseLine,
        IReadOnlyList<string>? executablePrefixArguments = null,
        int maxStandardErrorBytes = 65_536,
        WslcJsonLineReaderOptions? readerOptions = null,
        CancellationToken cancellationToken = default)
        where T : class =>
        ReadCoreAsync(executable, session, confirmedSession, prerequisites, operation, commandArguments,
            parseLine, executablePrefixArguments, maxStandardErrorBytes, readerOptions, null, cancellationToken);

    internal static async IAsyncEnumerable<WslcJsonLineStreamItem<T>> ReadCoreAsync<T>(
        string executable,
        RuntimeSession session,
        RuntimeSession? confirmedSession,
        IRuntimePrerequisites prerequisites,
        RuntimeOperation operation,
        IReadOnlyList<string> commandArguments,
        Func<string, T> parseLine,
        IReadOnlyList<string>? executablePrefixArguments,
        int maxStandardErrorBytes,
        WslcJsonLineReaderOptions? readerOptions,
        Action? processStarted,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where T : class
    {
        // An absent request cannot carry exact-session consent, even when both records are null.
        if (session is null || confirmedSession != session)
            throw new InvalidOperationException("Explicit consent for this exact session is required.");

        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(prerequisites);
        ArgumentNullException.ThrowIfNull(commandArguments);
        ArgumentNullException.ThrowIfNull(parseLine);

        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxStandardErrorBytes, 0);
        if (session.Id < 0 || string.IsNullOrWhiteSpace(session.Name) ||
            session.Name.StartsWith('-') || session.Name.Equals("default", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("An exact existing nondefault WSLc session is required.", nameof(session));
        if (operation is not (RuntimeOperation.JsonStats or RuntimeOperation.JsonEvents))
            throw new ArgumentOutOfRangeException(nameof(operation), "Only JSON stats and events streams are supported.");
        if (commandArguments.Count == 0 || string.IsNullOrWhiteSpace(commandArguments[0]) ||
            commandArguments[0].StartsWith('-') ||
            commandArguments.Any(argument => argument is "--session" or "--format"))
            throw new ArgumentException("Provide subcommand arguments without session or format options.", nameof(commandArguments));

        cancellationToken.ThrowIfCancellationRequested();
        (await prerequisites.CheckAsync(operation, cancellationToken).ConfigureAwait(false)).EnsureReady();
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
            // Retain the caller's directory and environment; streams must never prompt for input.
            WorkingDirectory = Environment.CurrentDirectory,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (executablePrefixArguments is not null)
            foreach (var argument in executablePrefixArguments)
                startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add("--session");
        startInfo.ArgumentList.Add(session.Name);
        foreach (var argument in commandArguments)
            startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add("--format");
        startInfo.ArgumentList.Add("json");
        process.StartInfo = startInfo;

        cancellationToken.ThrowIfCancellationRequested();
        if (!process.Start())
            throw new IOException("The WSLc process could not be started.");

        using var stderrCancellation = new CancellationTokenSource();
        var stderr = DrainStandardErrorAsync(
            process.StandardError.BaseStream, maxStandardErrorBytes, stderrCancellation.Token);
        var exit = ReadExitCodeAsync(process);
        Exception? exceptionInFlight = null;
        try
        {
            process.StandardInput.Close();
            processStarted?.Invoke();
            await using var reader = WslcJsonLineStreamReader.ReadAsync(
                process.StandardOutput, exit, parseLine, readerOptions, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await reader.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    exceptionInFlight = exception;
                    throw;
                }

                if (!hasNext)
                    break;
                yield return reader.Current;
            }

            try
            {
                if (await stderr.ConfigureAwait(false))
                    throw new WslcProcessStreamException("WSLc standard error exceeded the configured byte limit.");
            }
            catch (Exception exception)
            {
                exceptionInFlight = exception;
                throw;
            }
        }
        finally
        {
            await StopAndDrainAsync(
                process, exit, stderr, stderrCancellation, exceptionInFlight is not null).ConfigureAwait(false);
        }
    }

    private static async Task<int> ReadExitCodeAsync(Process process)
    {
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        return process.ExitCode;
    }

    private static async Task<bool> DrainStandardErrorAsync(
        Stream stream, int byteLimit, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        long bytesRead = 0;
        var exceeded = false;
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (!exceeded && bytesRead + count > byteLimit)
                exceeded = true;
            bytesRead = Math.Min(byteLimit, bytesRead + count);
        }
        return exceeded;
    }

    private static async Task StopAndDrainAsync(
        Process process,
        Task<int> exit,
        Task<bool> stderr,
        CancellationTokenSource stderrCancellation,
        bool exceptionInFlight)
    {
        Exception? cleanupFailure = null;
        var kill = StartKillTree(process);
        try
        {
            if (!await CompletesWithinBoundAsync(kill).ConfigureAwait(false))
            {
                ObserveIfIncomplete(kill);
                cleanupFailure = new WslcProcessStreamException("The WSLc process tree could not be stopped within the cleanup bound.");
            }
        }
        catch (Exception exception)
        {
            cleanupFailure = exception;
        }

        try
        {
            if (!await CompletesWithinBoundAsync(exit).ConfigureAwait(false))
                cleanupFailure = new WslcProcessStreamException("The WSLc process did not exit within the cleanup bound.");
        }
        catch (Exception exception)
        {
            cleanupFailure = exception;
        }

        try
        {
            if (!await CompletesWithinBoundAsync(stderr).ConfigureAwait(false))
            {
                var closeError = Task.Run(() =>
                {
                    stderrCancellation.Cancel();
                    process.StandardError.BaseStream.Dispose();
                });
                if (!await CompletesWithinBoundAsync(closeError).ConfigureAwait(false))
                {
                    ObserveIfIncomplete(closeError);
                    cleanupFailure ??= new WslcProcessStreamException(
                        "WSLc standard error could not be closed within the cleanup bound.");
                }

                if (!await CompletesWithinBoundAsync(stderr).ConfigureAwait(false))
                    cleanupFailure ??= new WslcProcessStreamException(
                        "WSLc standard error did not drain within the cleanup bound.");
            }
            else
            {
                _ = await stderr.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stderrCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            cleanupFailure ??= exception;
        }

        ObserveIfIncomplete(exit);
        ObserveIfIncomplete(stderr);
        if (!exceptionInFlight && cleanupFailure is not null)
            throw cleanupFailure;
    }
}

/// <summary>Bounded best-effort process cleanup shared by the stream adapter and <see cref="CommandRunner"/>.</summary>
internal static class ProcessCleanup
{
    private static readonly TimeSpan bound = TimeSpan.FromSeconds(1);

    /// <summary>Starts the tree kill off the caller's thread so a stuck kill cannot hold the caller.</summary>
    internal static Task StartKillTree(Process process, Action<Process>? killTree = null) => Task.Run(() =>
    {
        if (process.HasExited)
            return;
        try
        {
            if (killTree is null)
                process.Kill(entireProcessTree: true);
            else
                killTree(process);
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
    });

    internal static async Task<bool> CompletesWithinBoundAsync(Task task)
    {
        try
        {
            await task.WaitAsync(bound).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>Waits at most the bound; a failure or overrun is swallowed so it cannot replace the caller's failure.</summary>
    internal static async Task WaitBestEffortAsync(Task task)
    {
        try
        {
            if (!await CompletesWithinBoundAsync(task).ConfigureAwait(false))
                Observe(task);
        }
        catch (Exception)
        {
        }
    }

    internal static void ObserveIfIncomplete(Task task)
    {
        if (!task.IsCompleted)
            Observe(task);
    }

    private static void Observe(Task task) => _ = task.ContinueWith(
        static faultedTask => _ = faultedTask.Exception,
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);
}
