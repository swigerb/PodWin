using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using Serilog.Events;

namespace PodWin.Presentation.Logging;

/// <summary>Which entries the log viewer shows.</summary>
public enum LogLevelFilter { All, Errors, Warnings, Information, Details }

/// <summary>One entry as a row of the list.</summary>
public sealed record LogEntryRow(LogEntry Entry, string Time, string Level, string Source, string Message)
{
    public bool IsError => Entry.Level >= LogEventLevel.Error;
    public bool IsWarning => Entry.Level == LogEventLevel.Warning;

    // UI Automation reads the row with this when it has no name of its own yet.
    public override string ToString() => $"{Level}. {Message}";
}

/// <summary>A field of the selected entry. A block is a text of WSLc or PodWin that is shown letter by letter.</summary>
public sealed record LogEntryField(string Id, string Label, string Value, bool IsBlock);

/// <summary>
/// The local log inside PodWin: the newest entries, a filter by level, a search, and all fields of one entry. It reads files
/// and nothing else. It never says that there are no errors when it could not read everything.
/// </summary>
public sealed partial class LogViewerViewModel : ObservableObject
{
    private readonly LogReader reader;
    private readonly IUiStrings strings;
    private readonly TimeZoneInfo timeZone;
    private readonly LogEntryKey? target;
    private LogReadResult result = new([]);
    private LogEntryRow[] rows = [];

    /// <param name="target">The entry to open first, for example the failure of a Run. Nothing opens the list.</param>
    public LogViewerViewModel(LogReader reader, IUiStrings strings, LogEntryKey? target = null, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(strings);
        this.reader = reader;
        this.strings = strings;
        this.target = target;
        this.timeZone = timeZone ?? TimeZoneInfo.Local;
        LevelChoices = [.. Enum.GetValues<LogLevelFilter>().Select(level => strings.GetString($"LogLevelFilter{level}"))];
    }

    public IReadOnlyList<string> LevelChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial IReadOnlyList<LogEntryRow> Entries { get; private set; } = [];

    [ObservableProperty]
    public partial LogLevelFilter Level { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport), nameof(ShowsEmpty))]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsEmpty))]
    public partial string EmptyMessage { get; private set; } = "";

    /// <summary>How many entries the list shows, and of how many.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>What PodWin could not read, or nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    public partial string Warning { get; private set; } = "";

    /// <summary>The entry that the person came for is no longer there.</summary>
    [ObservableProperty]
    public partial bool IsTargetMissing { get; private set; }

    /// <summary>What the last copy, export or folder action did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectedFields), nameof(SelectedTitle))]
    public partial LogEntryRow? Selected { get; private set; }

    public bool HasWarning => Warning.Length > 0;
    public bool HasStatus => Status.Length > 0;
    public bool ShowsEmpty => !IsReading && EmptyMessage.Length > 0;
    public bool CanExport => !IsReading && Entries.Count > 0;
    public bool HasSelection => Selected is not null;
    public string SelectedTitle => Selected is { } row ? $"{row.Level}: {row.Source}" : "";
    public IReadOnlyList<LogEntryField> SelectedFields => Selected is { } row ? Fields(row) : [];

    /// <summary>Reads the log for the first time and opens the entry that the person came for, if it is still there.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await ReadAsync(cancellationToken);
        if (target is null)
            return;
        Selected = rows.FirstOrDefault(row => row.Entry.Key == target);
        IsTargetMissing = Selected is null;
    }

    /// <summary>Reads the log again. An entry that is open stays open.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        Status = "";
        if (await ReadAsync(cancellationToken))
            Status = strings.GetString("LogRefreshed");
    }

    // False when an earlier reading still runs. Its result is the one that the person gets to see.
    private async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (IsReading)
            return false;
        IsReading = true;
        try
        {
            result = await reader.ReadAsync(cancellationToken);
            rows = [.. result.Entries.Select(Row)];
        }
        finally
        {
            IsReading = false;
        }

        Warning = WarningText();
        ApplyFilter();
        return true;
    }

    public void Open(LogEntryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Status = "";
        Selected = row;
    }

    public void CloseEntry()
    {
        Status = "";
        Selected = null;
    }

    partial void OnLevelChanged(LogLevelFilter value) => ApplyFilter();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var search = SearchText.Trim();
        Entries = [.. rows.Where(row => IsInLevel(row.Entry.Level) && (search.Length == 0 || Contains(row, search)))];
        Summary = string.Format(CultureInfo.CurrentCulture,
            strings.GetString(result.OlderLeftOut ? "LogSummaryNewest" : "LogSummary"), Entries.Count, rows.Length);
        EmptyMessage = (Entries.Count, rows.Length) switch
        {
            ( > 0, _) => "",
            (_, > 0) => strings.GetString("LogEmptyFilter"),
            _ => strings.GetString(result.IsComplete ? "LogEmpty" : "LogEmptyUnreadable")
        };
    }

    private bool IsInLevel(LogEventLevel level) => Level switch
    {
        LogLevelFilter.Errors => level >= LogEventLevel.Error,
        LogLevelFilter.Warnings => level == LogEventLevel.Warning,
        LogLevelFilter.Information => level == LogEventLevel.Information,
        LogLevelFilter.Details => level < LogEventLevel.Information,
        _ => true
    };

    private static bool Contains(LogEntryRow row, string search) =>
        new[] { row.Message, row.Source, row.Level, row.Time, row.Entry.Exception, row.Entry.Command, row.Entry.Operation }
            .Any(text => text?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true);

    private string WarningText()
    {
        List<string> parts = [];
        if (result.FolderUnreadable)
            parts.Add(strings.GetString("LogWarningFolder"));
        if (result.FilesMissing)
            parts.Add(strings.GetString("LogWarningNoFile"));
        if (result.UnreadableFiles > 0)
            parts.Add(Format("LogWarningFiles", result.UnreadableFiles));
        if (result.UnreadableLines > 0)
            parts.Add(Format("LogWarningLines", result.UnreadableLines));
        return string.Join(" ", parts);
    }

    private LogEntryRow Row(LogEntry entry) => new(entry,
        TimeZoneInfo.ConvertTime(entry.Key.Timestamp, timeZone).ToString("G", CultureInfo.CurrentCulture),
        strings.GetString(entry.Level switch
        {
            LogEventLevel.Fatal => "LogLevelFatal",
            LogEventLevel.Error => "LogLevelError",
            LogEventLevel.Warning => "LogLevelWarning",
            LogEventLevel.Information => "LogLevelInformation",
            _ => "LogLevelDetails"
        }),
        strings.GetString($"LogSource{entry.Source}"),
        entry.Message);

    private List<LogEntryField> Fields(LogEntryRow row)
    {
        var entry = row.Entry;
        List<LogEntryField> fields =
        [
            Field("Time", row.Time),
            Field("Level", row.Level),
            Field("Source", row.Source),
            Field("Step", LogExplanation.Step(entry, strings))
        ];
        Add("Cause", LogExplanation.Cause(entry, strings));
        Add("Wslc", entry.WslcMessage, isBlock: true);
        Add("Code", LogExplanation.Code(entry, strings));
        Add("Next", LogExplanation.NextStep(entry, strings));
        Add("Message", entry.Message, isBlock: true);
        Add("Exception", entry.Exception, isBlock: true);
        return fields;

        LogEntryField Field(string id, string value, bool isBlock = false) =>
            new($"LogEntry{id}", strings.GetString($"LogField{id}"), value, isBlock);

        void Add(string id, string? value, bool isBlock = false)
        {
            if (!string.IsNullOrEmpty(value))
                fields.Add(Field(id, value, isBlock));
        }
    }

    /// <summary>The fields of the open entry as text, as the person sees them, with private parts taken out once more.</summary>
    public string DetailsText() => Selected is { } row ? DetailsText(Fields(row)) : "";

    private static string DetailsText(IEnumerable<LogEntryField> fields)
    {
        var text = new StringBuilder();
        foreach (var field in fields)
            text.Append(field.Label).Append(": ").AppendJoin("\r\n", SafeLines(field.Value)).Append("\r\n");
        return text.ToString();
    }

    // Line by line, because the cleaning gives one line back. The start of a line of the stack stays indented. A line that starts
    // with the name of an exception type has been cleaned as it was read, and so has the message of WSLc.
    private static IEnumerable<string> SafeLines(string value) => value.Split('\n').Select(line =>
        line[..^line.TrimStart().Length] + (WslcErrorText.General.Clean(line) ?? ""));

    public void CopyDetails(IClipboardTextWriter clipboard) => Status = strings.GetString(
        ClipboardCopy.TryCopy(clipboard, DetailsText, ClipboardCopy.ForLogs()) ? "LogCopied" : "LogCopyFailed");

    /// <summary>
    /// The entries that the list shows, newest first, with all their fields. The top says how many of the log they are and what could
    /// not be read, so that nobody takes a part for the whole.
    /// </summary>
    public Task<string> ExportTextAsync(CancellationToken cancellationToken)
    {
        // The texts of the window are read here, and the long part, the cleaning, runs outside of its thread.
        var entries = Entries.Select(Fields).ToArray();
        var top = Warning.Length > 0 ? $"{Summary}\r\n{Warning}\r\n\r\n" : $"{Summary}\r\n\r\n";
        return Task.Run(() =>
        {
            var text = new StringBuilder(top);
            foreach (var fields in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                text.Append(DetailsText(fields)).Append("\r\n");
            }

            return text.ToString();
        }, cancellationToken);
    }

    public static string ExportFileName(DateTime now) =>
        string.Create(CultureInfo.InvariantCulture, $"podwin-log-{now:yyyyMMdd-HHmmss}");

    /// <summary>Writes the entries that the list shows to the file that the person chose.</summary>
    public async Task ExportAsync(string path, CancellationToken cancellationToken)
    {
        var count = Entries.Count;
        var outcome = await ContainerLogSave.TrySaveAsync(path, await ExportTextAsync(cancellationToken), cancellationToken);
        Status = outcome == ContainerLogSaveOutcome.Saved
            ? Format("LogExported", count)
            : strings.GetString("LogExportFailed");
    }

    public void ReportExportFailed() => Status = strings.GetString("LogExportFailed");

    public void ReportFolderFailed() => Status = strings.GetString("ShellLogsFolderMessage");

    public static string RowAccessibleName(LogEntryRow row, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(strings);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("LogRowName"),
            row.Level, row.Time, row.Source, row.Message);
    }

    private string Format(string key, int count) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), count);
}
