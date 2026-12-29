using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;
using PodWin.Presentation.Logging;
using Serilog.Events;

namespace PodWin.CommandLine;

/// <summary>The exit codes of the command line. Scripts rely on them, so a number never changes its meaning.</summary>
public static class CommandLineExitCodes
{
    /// <summary>The command worked. A log without entries is a result too.</summary>
    public const int Success = 0;
    public const int Unexpected = 1;
    public const int Usage = 2;

    /// <summary>The log is there and nothing of it could be read, or its folder is unknown.</summary>
    public const int DiagnosticsUnavailable = 3;
}

/// <summary>
/// The command line for people: help, the version, and the local log of PodWin in short. It only reads files on this PC. It has no way
/// to start a process, reach WSLc, use the network or change anything, and it gets every text from <see cref="LogReader"/>,
/// which cleans it again. Results go to the standard output, everything else to the standard error.
/// </summary>
public static class PodWinCommandLine
{
    /// <summary>The version of the JSON form. New fields can come without a new number.</summary>
    public const int SchemaVersion = 1;

    internal const string Help = """
        PodWin command line. It only reads: it starts no session and changes nothing.

        Usage:
          podwin help                            Show this help.
          podwin version [--json]                Show the version of PodWin.
          podwin diagnostics list [options]      List the local log of PodWin, newest first.
          podwin diagnostics latest [options]    Show the newest entry of the log with all its details.

        Options for diagnostics:
          --errors       Only errors.
          --json         Write one JSON document.
          --limit <n>    List up to n entries, 1 to 5000. The default is 50. Only for list.

        Exit codes:
          0  The command worked, also when the log has no entries.
          1  Something unexpected went wrong.
          2  The command isn't valid.
          3  The log can't be read.

        The entries hold no passwords or environment values. They can name your folders, images and containers.
        """;

    // JSON stays plain ASCII, so that no console or pipe can change a letter.
    private static readonly JsonWriterOptions jsonOptions = new() { Indented = true, NewLine = "\n" };

    /// <summary>The product version, without the commit that a build can add to it.</summary>
    public static string ProductVersion { get; } =
        typeof(PodWinCommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    /// <summary>The folder of the log of this channel. It is only named here and never created.</summary>
    /// <param name="channel">The channel that the package identity of this process proves.</param>
    /// <param name="packageFamilyName">The package family of the Store build, or nothing.</param>
    public static string? FindLogFolder(RuntimeChannel channel, string? packageFamilyName)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return FindLogFolder(channel, packageFamilyName, localAppData);
    }

    internal static string? FindLogFolder(RuntimeChannel channel, string? packageFamilyName, string localAppData)
    {
        var isStore = channel == RuntimeChannel.Store;
        if (string.IsNullOrEmpty(localAppData) || (isStore && string.IsNullOrEmpty(packageFamilyName)))
            return null;
        try
        {
            return ChannelStoragePaths.Create(channel, isStore, localAppData,
                isStore ? Path.Combine(localAppData, "Packages", packageFamilyName!, "LocalState") : null).DiagnosticsDirectory;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static Task<int> RunAsync(
        IReadOnlyList<string> arguments, TextWriter output, TextWriter error, Func<string?> findLogFolder) =>
        RunAsync(arguments, output, error, () => new LogFolder(findLogFolder()));

    internal static async Task<int> RunAsync(
        IReadOnlyList<string> arguments, TextWriter output, TextWriter error, Func<ILogFiles> openLog)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (!CommandLineRequest.TryParse(arguments, out var request, out var problem))
        {
            await error.WriteLineAsync($"{problem} Run \"podwin help\" to see the commands.").ConfigureAwait(false);
            return CommandLineExitCodes.Usage;
        }

        try
        {
            switch (request.Verb)
            {
                case CommandLineVerb.Help:
                    await output.WriteLineAsync(Help).ConfigureAwait(false);
                    return CommandLineExitCodes.Success;
                case CommandLineVerb.Version:
                    await output.WriteLineAsync(request.Json
                        ? Json(json => json.WriteString("version", ProductVersion))
                        : $"PodWin {ProductVersion}").ConfigureAwait(false);
                    return CommandLineExitCodes.Success;
                default:
                    return await ShowLogAsync(request, output, error, openLog()).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // The message of an exception can hold a path or a text that nobody has cleaned.
            await TryWriteAsync(error, "PodWin couldn't finish this command.").ConfigureAwait(false);
            return CommandLineExitCodes.Unexpected;
        }
    }

    private static async Task<int> ShowLogAsync(
        CommandLineRequest request, TextWriter output, TextWriter error, ILogFiles files)
    {
        var log = await new LogReader(files, null).ReadAsync(CancellationToken.None).ConfigureAwait(false);
        if (log.Entries.Count == 0 && !log.IsComplete)
        {
            await error.WriteLineAsync("PodWin can't read its local log.").ConfigureAwait(false);
            return CommandLineExitCodes.DiagnosticsUnavailable;
        }

        LogEntry[] matching = [.. log.Entries.Where(entry => !request.ErrorsOnly || entry.Level >= LogEventLevel.Error)];
        var isList = request.Verb == CommandLineVerb.List;
        LogEntry[] shown = [.. matching.Take(isList ? request.Limit : 1)];
        if (request.Json)
        {
            await output.WriteLineAsync(Json(json =>
            {
                json.WriteBoolean("complete", log.IsComplete);
                json.WriteBoolean("olderLeftOut", log.OlderLeftOut);
                if (isList)
                {
                    json.WriteNumber("matching", matching.Length);
                    json.WriteStartArray("entries");
                    foreach (var entry in shown)
                        Write(json, entry);
                    json.WriteEndArray();
                }
                else if (shown.Length == 0)
                    json.WriteNull("entry");
                else
                {
                    json.WritePropertyName("entry");
                    Write(json, shown[0]);
                }
            })).ConfigureAwait(false);
        }
        else if (shown.Length == 0)
            await output.WriteLineAsync(request.ErrorsOnly
                ? "The local log of PodWin has no errors." : "The local log of PodWin has no entries.").ConfigureAwait(false);
        else
            await output.WriteLineAsync(ForTerminal(isList ? List(shown) : Details(shown[0]), output.Encoding)).ConfigureAwait(false);

        if (!log.IsComplete)
            await error.WriteLineAsync("PodWin couldn't read a part of its local log, so entries can be missing.").ConfigureAwait(false);
        if (isList && shown.Length < matching.Length)
            await error.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"Showing the newest {shown.Length} of {matching.Length} entries. Use --limit to see more.")).ConfigureAwait(false);
        if (log.OlderLeftOut)
            await error.WriteLineAsync("The log has older entries that this command doesn't read.").ConfigureAwait(false);
        return CommandLineExitCodes.Success;
    }

    private static string List(IEnumerable<LogEntry> entries)
    {
        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            if (text.Length > 0)
                text.Append(Environment.NewLine);
            text.Append(CultureInfo.InvariantCulture, $"{Time(entry)}  {Level(entry),-11}  {Visible(entry.Message)}");
        }

        return text.ToString();
    }

    private static string Details(LogEntry entry)
    {
        var text = new StringBuilder();
        Add("Time", Time(entry));
        Add("Level", Level(entry));
        Add("Source", entry.Source.ToString());
        Add("Step", Step(entry) is { } step ? Visible(step) : null);
        Add("Message", Visible(entry.Message));
        Add("WSLc said", entry.WslcMessage is { } said ? Visible(said) : null);
        Add("Error code", Code(entry));
        Add("Exit code", entry.ExitCode?.ToString(CultureInfo.InvariantCulture));
        Add("Exception", entry.Exception is { } exception
            ? string.Join(Environment.NewLine, exception.Split('\n').Select(Visible))
            : null);
        return text.ToString();

        void Add(string label, string? value)
        {
            if (value is null)
                return;
            if (text.Length > 0)
                text.Append(Environment.NewLine);
            text.Append(CultureInfo.InvariantCulture, $"{label + ":",-12}{value}");
        }
    }

    private static void Write(Utf8JsonWriter json, LogEntry entry)
    {
        json.WriteStartObject();
        json.WriteString("time", entry.Key.Timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        json.WriteString("level", Level(entry));
        json.WriteString("source", entry.Source.ToString());
        json.WriteString("step", Step(entry));
        json.WriteString("message", entry.Message);
        json.WriteString("wslcMessage", entry.WslcMessage);
        json.WriteString("errorCode", Code(entry));
        if (entry.ExitCode is { } exitCode)
            json.WriteNumber("exitCode", exitCode);
        else
            json.WriteNull("exitCode");
        json.WriteString("exception", entry.Exception);
        json.WriteEndObject();
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, jsonOptions))
        {
            json.WriteStartObject();
            json.WriteNumber("schemaVersion", SchemaVersion);
            write(json);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // A terminal obeys some hidden characters, so they show as codes. JSON has every one of them escaped already.
    private static string Visible(string text) => UntrustedText.ShowHiddenCharacters(text);

    /// <summary>
    /// The text without letters that the code page of the console would turn into a control code. Windows replaces a letter
    /// that a code page doesn't have with the nearest one, and in 437 and 850 a left arrow becomes Escape and a bullet a
    /// beep. Those letters show as codes too.
    /// </summary>
    private static string ForTerminal(string text, Encoding encoding)
    {
        var safe = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var letter = rune.ToString();
            if (rune.IsAscii || !encoding.GetString(encoding.GetBytes(letter)).Any(char.IsControl))
                safe.Append(letter);
            else
                foreach (var unit in letter)
                    safe.Append(CultureInfo.InvariantCulture, $"\\u{(int)unit:x4}");
        }

        return safe.ToString();
    }

    private static string Time(LogEntry entry) =>
        entry.Key.Timestamp.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Level(LogEntry entry) => entry.Level.ToString();

    private static string? Step(LogEntry entry) =>
        entry.Stage?.ToString() ?? entry.Work?.ToString() ?? entry.Command ?? entry.Operation;

    private static string? Code(LogEntry entry) =>
        entry.HResult is { } code ? string.Create(CultureInfo.InvariantCulture, $"0x{code:X8}") : null;

    private static async Task TryWriteAsync(TextWriter writer, string text)
    {
        try
        {
            await writer.WriteLineAsync(text).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // Nobody reads the other end anymore. The exit code still says it.
        }
    }
}
