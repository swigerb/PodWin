using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace PodWin.Core;

public sealed record WslcJsonLineReaderOptions
{
    public int MaxLineLength { get; init; } = 65_536;
    public long MaxTotalBytes { get; init; } = 4 * 1024 * 1024;
    public int MaxDiagnostics { get; init; } = 32;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxLineLength, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxTotalBytes, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxDiagnostics, 0);
    }
}

public enum WslcJsonLineDiagnosticKind
{
    MalformedRecord
}

public sealed record WslcJsonLineDiagnostic(long LineNumber, WslcJsonLineDiagnosticKind Kind);

public sealed record WslcJsonLineStreamItem<T>(
    long LineNumber, T? Value, WslcJsonLineDiagnostic? Diagnostic) where T : class;

public enum WslcJsonLineStreamFailureKind
{
    LineTooLong,
    TotalBytesExceeded,
    DiagnosticLimitExceeded,
    ProcessFailed,
    ProcessExitedAbnormally,
    OutputReadFailed
}

public sealed class WslcJsonLineStreamException : Exception
{
    internal WslcJsonLineStreamException(
        WslcJsonLineStreamFailureKind kind,
        string message,
        long? lineNumber = null,
        int? exitCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        LineNumber = lineNumber;
        ExitCode = exitCode;
    }

    public WslcJsonLineStreamFailureKind Kind { get; }
    public long? LineNumber { get; }
    public int? ExitCode { get; }
}

/// <summary>
/// Reads bounded JSON-lines output. EOF is successful only after a zero process exit;
/// cancellation propagates as cancellation, and malformed rows are returned as diagnostics.
/// </summary>
public static class WslcJsonLineStreamReader
{
    private static readonly WslcJsonLineReaderOptions defaultOptions = new();

    public static IAsyncEnumerable<WslcJsonLineStreamItem<ContainerStatsSample>> ReadStatsAsync(
        TextReader stdout,
        Task<int> processExit,
        WslcJsonLineReaderOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(stdout, processExit, WslcJson.ParseStatsLine, options, cancellationToken);

    public static IAsyncEnumerable<WslcJsonLineStreamItem<RuntimeEvent>> ReadEventsAsync(
        TextReader stdout,
        Task<int> processExit,
        WslcJsonLineReaderOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(stdout, processExit, WslcJson.ParseEvent, options, cancellationToken);

    public static async IAsyncEnumerable<WslcJsonLineStreamItem<T>> ReadAsync<T>(
        TextReader stdout,
        Task<int> processExit,
        Func<string, T> parseLine,
        WslcJsonLineReaderOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(processExit);
        ArgumentNullException.ThrowIfNull(parseLine);
        options ??= defaultOptions;
        options.Validate();

        var buffer = new char[1024];
        var line = new StringBuilder();
        long totalBytes = 0;
        long lineNumber = 1;
        var malformedCount = 0;
        char? pendingHighSurrogate = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count;
            try
            {
                count = await stdout.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new WslcJsonLineStreamException(
                    WslcJsonLineStreamFailureKind.OutputReadFailed,
                    "WSLc JSON-lines output could not be read.",
                    lineNumber,
                    innerException: exception);
            }

            if (count == 0)
                break;

            for (var index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var character = buffer[index];
                totalBytes += CountUtf8Bytes(character, ref pendingHighSurrogate);
                if (totalBytes > options.MaxTotalBytes)
                    throw new WslcJsonLineStreamException(
                        WslcJsonLineStreamFailureKind.TotalBytesExceeded,
                        "WSLc JSON-lines output exceeded the total byte limit.",
                        lineNumber);

                if (character == '\n')
                {
                    if (!string.IsNullOrWhiteSpace(line.ToString()))
                    {
                        var item = ParseLine(line.ToString(), lineNumber, parseLine);
                        if (item.Diagnostic is not null && ++malformedCount > options.MaxDiagnostics)
                            throw new WslcJsonLineStreamException(
                                WslcJsonLineStreamFailureKind.DiagnosticLimitExceeded,
                                "WSLc JSON-lines output exceeded the malformed-record diagnostic limit.",
                                lineNumber);
                        yield return item;
                    }

                    line.Clear();
                    lineNumber++;
                    continue;
                }

                if (line.Length == options.MaxLineLength)
                    throw new WslcJsonLineStreamException(
                        WslcJsonLineStreamFailureKind.LineTooLong,
                        "A WSLc JSON-lines record exceeded the line length limit.",
                        lineNumber);
                line.Append(character);
            }
        }

        if (pendingHighSurrogate is not null)
        {
            totalBytes += 3;
            if (totalBytes > options.MaxTotalBytes)
                throw new WslcJsonLineStreamException(
                    WslcJsonLineStreamFailureKind.TotalBytesExceeded,
                    "WSLc JSON-lines output exceeded the total byte limit.",
                    lineNumber);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(line.ToString()))
        {
            var item = ParseLine(line.ToString(), lineNumber, parseLine);
            if (item.Diagnostic is not null && ++malformedCount > options.MaxDiagnostics)
                throw new WslcJsonLineStreamException(
                    WslcJsonLineStreamFailureKind.DiagnosticLimitExceeded,
                    "WSLc JSON-lines output exceeded the malformed-record diagnostic limit.",
                    lineNumber);
            yield return item;
        }

        cancellationToken.ThrowIfCancellationRequested();
        int exitCode;
        try
        {
            exitCode = await processExit.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new WslcJsonLineStreamException(
                WslcJsonLineStreamFailureKind.ProcessExitedAbnormally,
                "The WSLc process did not report a normal exit.",
                innerException: exception);
        }

        if (exitCode != 0)
            throw new WslcJsonLineStreamException(
                WslcJsonLineStreamFailureKind.ProcessFailed,
                "The WSLc process exited unsuccessfully; delivered records are provisional.",
                exitCode: exitCode);
    }

    private static WslcJsonLineStreamItem<T> ParseLine<T>(
        string line, long lineNumber, Func<string, T> parseLine) where T : class
    {
        try
        {
            return new WslcJsonLineStreamItem<T>(lineNumber, parseLine(line), null);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return new WslcJsonLineStreamItem<T>(
                lineNumber,
                null,
                new WslcJsonLineDiagnostic(lineNumber, WslcJsonLineDiagnosticKind.MalformedRecord));
        }
    }

    private static int CountUtf8Bytes(char character, ref char? pendingHighSurrogate)
    {
        var count = 0;
        if (pendingHighSurrogate is not null)
        {
            count += char.IsLowSurrogate(character) ? 4 : 3;
            pendingHighSurrogate = null;
            if (char.IsLowSurrogate(character))
                return count;
        }

        if (char.IsHighSurrogate(character))
            pendingHighSurrogate = character;
        else if (char.IsLowSurrogate(character))
            count += 3;
        else
            count += character <= 0x7f ? 1 : character <= 0x7ff ? 2 : 3;

        return count;
    }
}
