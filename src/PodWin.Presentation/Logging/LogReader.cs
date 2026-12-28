using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using PodWin.Core;
using Serilog.Events;
using Serilog.Formatting.Json;
using Serilog.Parsing;

namespace PodWin.Presentation.Logging;

/// <summary>What a read of the local log found, newest entry first, and everything that it could not read.</summary>
public sealed record LogReadResult(IReadOnlyList<LogEntry> Entries)
{
    /// <summary>The folder could not be listed, so the entries are only those that PodWin still has in memory.</summary>
    public bool FolderUnreadable { get; init; }

    /// <summary>There is no log file, although this PodWin has written events. They come from memory.</summary>
    public bool FilesMissing { get; init; }
    public int UnreadableFiles { get; init; }
    public int UnreadableLines { get; init; }

    /// <summary>The log has more entries than <see cref="LogReader.MaxEntries"/>. The older ones are only in the files.</summary>
    public bool OlderLeftOut { get; init; }

    public bool IsComplete => !FolderUnreadable && !FilesMissing && UnreadableFiles == 0 && UnreadableLines == 0;
}

/// <summary>The files of the local log. They are only ever read.</summary>
public interface ILogFiles
{
    /// <summary>The names of the files, in any order.</summary>
    IReadOnlyList<string> List();
    Stream OpenRead(string name);
}

/// <summary>The diagnostics folder. It isn't created when it isn't there.</summary>
public sealed class LogFolder(string? directory) : ILogFiles
{
    private const string pattern = "podwin-*.log";

    public IReadOnlyList<string> List() => string.IsNullOrWhiteSpace(directory)
        ? throw new IOException("This PodWin has no folder for its log.")
        : [.. Directory.EnumerateFiles(directory, pattern).Select(Path.GetFileName).OfType<string>()];

    // PodWin goes on writing while the viewer reads, and it may delete an old file.
    public Stream OpenRead(string name) => new FileStream(Path.Combine(directory ?? "", name),
        FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}

/// <summary>
/// Reads the files of the local log and the events in memory. It only reads: it creates no folder, locks no file and starts
/// nothing. A line that isn't an event is counted and left out.
/// </summary>
public sealed class LogReader(ILogFiles files, RecentLogEvents? recent)
{
    public const int MaxEntries = 5000;
    private const string lineStart = "{\"Timestamp\":\"";
    // The writer starts a new file at PodWinLog.MaxFileBytes. A much larger file isn't one of its files.
    private const long maxReadBytes = 4 * PodWinLog.MaxFileBytes;
    private static readonly JsonFormatter formatter = new(renderMessage: true, formatProvider: CultureInfo.InvariantCulture);

    public Task<LogReadResult> ReadAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Read(cancellationToken), cancellationToken);

    internal LogReadResult Read(CancellationToken cancellationToken)
    {
        var entries = new Dictionary<LogEntryKey, LogEntry>();
        var lines = 0;
        var unreadableFiles = 0;
        var leftOut = false;
        var (names, folderUnreadable) = Names();
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entries.Count >= MaxEntries)
            {
                leftOut = true;
                break;
            }

            if (!TryReadFile(name, name == names[0], entries, ref lines, cancellationToken))
                unreadableFiles++;
        }

        // What memory has and the files don't: the disk was full, or the file could not be opened.
        var inMemory = recent?.Snapshot() ?? [];
        foreach (var logEvent in inMemory)
        {
            using var text = new StringWriter(CultureInfo.InvariantCulture);
            formatter.Format(logEvent, text);
            if (TryParse(text.ToString(), out var entry))
                entries.TryAdd(entry.Key, entry);
        }

        var newest = entries.Values
            .OrderByDescending(entry => entry.Key.Timestamp).ThenByDescending(entry => entry.Key.Sequence)
            .Take(MaxEntries).ToArray();
        return new(newest)
        {
            FolderUnreadable = folderUnreadable,
            FilesMissing = !folderUnreadable && names.Count == 0 && inMemory.Count > 0,
            UnreadableFiles = unreadableFiles,
            UnreadableLines = lines,
            OlderLeftOut = leftOut || entries.Count > newest.Length
        };
    }

    // Newest first. The names hold the day and then a number, so their order is the order of time.
    private (IReadOnlyList<string> Names, bool Unreadable) Names()
    {
        try
        {
            return ([.. files.List().OrderDescending(StringComparer.Ordinal)], false);
        }
        catch (DirectoryNotFoundException)
        {
            return ([], false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return ([], true);
        }
    }

    private bool TryReadFile(
        string name, bool isNewest, Dictionary<LogEntryKey, LogEntry> entries, ref int unreadableLines,
        CancellationToken cancellationToken)
    {
        try
        {
            using var stream = files.OpenRead(name);
            if (stream.Length > maxReadBytes)
                return false;
            var isWhole = !isNewest || EndsWithLineBreak(stream);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                if (TryParse(line, out var entry))
                    entries.TryAdd(entry.Key, entry);
                // PodWin may be in the middle of the last line of its newest file. Anything else that can't be read is said.
                else if (isWhole || !reader.EndOfStream || !line.StartsWith(lineStart, StringComparison.Ordinal))
                    unreadableLines++;
            }

            return true;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return false;
        }
    }

    private static bool EndsWithLineBreak(Stream stream)
    {
        if (stream.Length == 0)
            return true;
        stream.Seek(-1, SeekOrigin.End);
        var last = stream.ReadByte();
        stream.Seek(0, SeekOrigin.Begin);
        return last == '\n';
    }

    private static bool IsReadFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    internal static bool TryParse(string line, [NotNullWhen(true)] out LogEntry? entry)
    {
        entry = null;
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                Text(root, "Timestamp") is not { } time ||
                !DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp) ||
                !Enum.TryParse<LogEventLevel>(Text(root, "Level"), out var level) || !Enum.IsDefined(level) ||
                Text(root, "MessageTemplate") is not { } template)
                return false;
            var fields = root.TryGetProperty("Properties", out var properties) && properties.ValueKind == JsonValueKind.Object
                ? properties
                : default;
            entry = Build(new(timestamp.ToUniversalTime(), Number(fields, "ProcessId") ?? 0, Long(fields, SafeLogFilter.SequenceField) ?? 0),
                level, string.Join("{HResult}", template.Split("{HResult:l}")), Text(root, "RenderedMessage"), fields);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            // A text with half of a character pair. JSON lets it through, .NET can't make a string of it.
            return false;
        }
    }

    private static LogEntry Build(LogEntryKey key, LogEventLevel level, string template, string? rendered, JsonElement fields)
    {
        var isKnown = LogTemplates.All.Contains(template) || template == LogTemplates.Unlisted;
        var area = Text(fields, "Area");
        var verb = Text(fields, "Verb");
        return new(key, level, template,
            // The sentence is put together again from its fields, so a changed line can't bring a text of its own.
            isKnown ? Render(template, fields) : WslcErrorText.General.Clean(rendered ?? template) ?? OperationLog.NoText)
        {
            Source = template.StartsWith("Run ", StringComparison.Ordinal) ? LogEntrySource.Run
                : template.StartsWith("WSLc ", StringComparison.Ordinal) ? LogEntrySource.Wslc
                : LogEntrySource.PodWin,
            Stage = Member<RunLogStage>(fields, "Stage"),
            Work = Member<WslcSdkWork>(fields, "Work"),
            Command = Member<WslcCommandArea>(fields, "Area") is null ? null
                : Member<WslcCommandVerb>(fields, "Verb") is null or WslcCommandVerb.Other
                    ? area!.ToLowerInvariant()
                    : $"{area} {verb}".ToLowerInvariant(),
            Operation = Member<DiagnosticEvent>(fields, "Operation")?.ToString(),
            Failure = Member<OrdinaryContainerRunFailure>(fields, "Failure"),
            HResult = Code(fields, "HResult") ?? Number(fields, "Code"),
            ExitCode = Number(fields, "ExitCode"),
            WslcMessage = Text(fields, SafeLogFilter.WslcMessageField) is { } said && said != OperationLog.NoText
                ? WslcErrorText.General.Clean(said)
                : null,
            Exception = fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty("Exception", out var exception)
                ? Exception(exception)
                : null
        };
    }

    private static readonly MessageTemplateParser parser = new();

    private static string Render(string template, JsonElement fields)
    {
        var sentence = new StringBuilder();
        foreach (var token in parser.Parse(template).Tokens)
            sentence.Append(token is PropertyToken field ? Value(fields, field.PropertyName) : token.ToString());
        return sentence.ToString();
    }

    private static string Value(JsonElement fields, string name) =>
        fields.ValueKind != JsonValueKind.Object || !fields.TryGetProperty(name, out var value) ? "?" : value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.String when name is SafeLogFilter.ImageField or SafeLogFilter.ContainerField =>
                SafeLogFilter.NameOrNothing(value.GetString()!),
            JsonValueKind.String when name == SafeLogFilter.WslcMessageField =>
                WslcErrorText.General.Clean(value.GetString()) ?? OperationLog.NoText,
            JsonValueKind.String => IsMember(name, value.GetString()!) ? value.GetString()! : "?",
            _ => "?"
        };

    private static bool IsMember(string field, string text) => field switch
    {
        "HResult" => text.Length == 10 && text.StartsWith("0x", StringComparison.Ordinal) && text.Skip(2).All(char.IsAsciiHexDigit),
        "Operation" => Is<DiagnosticEvent>(text),
        "Area" => Is<WslcCommandArea>(text),
        "Verb" => Is<WslcCommandVerb>(text),
        "Stage" => Is<RunLogStage>(text),
        "Work" => Is<WslcSdkWork>(text),
        "Route" => Is<OrdinaryRunRoute>(text),
        "Outcome" => Is<OrdinaryContainerRunOutcome>(text),
        "Failure" => Is<OrdinaryContainerRunFailure>(text),
        "SourceContext" => CodeName(text) == text,
        _ => false
    };

    private static bool Is<T>(string text) where T : struct, Enum => Enum.GetNames<T>().Contains(text, StringComparer.Ordinal);

    // One exception and the ones inside it. The depth is what the writer allows, whatever the line says.
    private static string? Exception(JsonElement exception)
    {
        var text = new StringBuilder();
        Append(text, exception, 1);
        return text.Length == 0 ? null : text.ToString();
    }

    private static void Append(StringBuilder text, JsonElement exception, int depth)
    {
        if (exception.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in exception.EnumerateArray().Take(SafeExceptionFacts.MaxInner))
                Append(text, item, depth);
            return;
        }

        if (exception.ValueKind != JsonValueKind.Object || depth > SafeExceptionFacts.MaxDepth || Text(exception, "Type") is not { } type)
            return;
        if (text.Length > 0)
            text.Append('\n');
        text.Append(CodeName(type));
        if (Code(exception, "HResult") is { } code)
            text.Append(CultureInfo.InvariantCulture, $" (0x{code:X8})");
        if (WslcErrorText.General.Clean(Text(exception, "Message")) is { } message)
            text.Append(": ").Append(message);
        if (exception.TryGetProperty("Stack", out var stack) && stack.ValueKind == JsonValueKind.Array)
            foreach (var frame in stack.EnumerateArray().Take(SafeExceptionFacts.MaxFrames))
                if (frame.ValueKind == JsonValueKind.String)
                    text.Append("\n   ").Append(CodeName(frame.GetString()!));
        if (exception.TryGetProperty("Inner", out var inner))
            Append(text, inner, depth + 1);
    }

    // The name of a type, a method or an enum member. Anything else didn't come from the writer.
    private static string CodeName(string name) =>
        name.Length is > 0 and <= 500 &&
        name.All(character => char.IsLetterOrDigit(character) || "._+`<>|$,[]".Contains(character, StringComparison.Ordinal))
            ? name
            : "?";

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? Long(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : null;

    private static int? Number(JsonElement element, string name) =>
        Long(element, name) is { } number and >= int.MinValue and <= int.MaxValue ? (int)number : null;

    private static int? Code(JsonElement element, string name) =>
        Text(element, name) is { Length: 10 } code && code.StartsWith("0x", StringComparison.Ordinal) &&
        int.TryParse(code.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    private static T? Member<T>(JsonElement element, string name) where T : struct, Enum =>
        Enum.TryParse<T>(Text(element, name), out var member) && Enum.IsDefined(member) ? member : null;
}
