using System.Globalization;

namespace PodWin.Core.Shells;

/// <summary>The sentences that the broker says in its own words, because PodWin cannot send it any.</summary>
public enum ShellBrokerSentence
{
    /// <summary>The program was started by hand, without a valid argument.</summary>
    Usage,

    /// <summary>The broker could not start a shell and waits for Enter.</summary>
    NotStarted,

    /// <summary>The token is used up, so the shell ended or the window was started again.</summary>
    Ended
}

/// <summary>
/// The broker's own sentences, in the five languages of PodWin. The broker is a console program without resources, so
/// they live in a small table in code. The current UI language picks the row, and every other language gets English.
/// The rest of what the broker shows comes from PodWin over the pipe, in the language that the person uses in PodWin.
/// Every sentence has to fit on one console line (see <see cref="MaxCells"/>).
/// </summary>
public static class ShellBrokerSentences
{
    /// <summary>One console line. A wide character, such as a Japanese one, takes two cells.</summary>
    public const int MaxCells = 100;

    public const string English = "en";

    private static readonly Dictionary<string, Dictionary<ShellBrokerSentence, string>> table = new(StringComparer.Ordinal)
    {
        [English] = new()
        {
            [ShellBrokerSentence.Usage] = "Open a shell from PodWin, because only PodWin starts this program.",
            [ShellBrokerSentence.NotStarted] =
                "PodWin could not start the shell. Press Enter to close this window, then try again from PodWin.",
            [ShellBrokerSentence.Ended] = "This shell has ended. Open a new one from PodWin."
        },
        ["de"] = new()
        {
            [ShellBrokerSentence.Usage] = "Öffnen Sie eine Shell in PodWin, denn dieses Programm startet nur PodWin.",
            [ShellBrokerSentence.NotStarted] =
                "PodWin konnte die Shell nicht starten. Mit Enter schließen, dann in PodWin erneut öffnen.",
            [ShellBrokerSentence.Ended] = "Diese Shell wurde beendet. Öffnen Sie in PodWin eine neue."
        },
        ["es"] = new()
        {
            [ShellBrokerSentence.Usage] = "Abra un shell desde PodWin, porque solo PodWin inicia este programa.",
            [ShellBrokerSentence.NotStarted] =
                "PodWin no pudo iniciar el shell. Pulse Intro para cerrar la ventana y ábralo de nuevo desde PodWin.",
            [ShellBrokerSentence.Ended] = "Este shell ha terminado. Abra uno nuevo desde PodWin."
        },
        ["fr"] = new()
        {
            [ShellBrokerSentence.Usage] = "Ouvrez un shell depuis PodWin, car seul PodWin démarre ce programme.",
            [ShellBrokerSentence.NotStarted] =
                "PodWin n'a pas pu démarrer le shell. Appuyez sur Entrée pour fermer, puis réessayez dans PodWin.",
            [ShellBrokerSentence.Ended] = "Ce shell est terminé. Ouvrez-en un nouveau depuis PodWin."
        },
        ["ja"] = new()
        {
            [ShellBrokerSentence.Usage] = "シェルは PodWin から開いてください。このプログラムを起動するのは PodWin だけです。",
            [ShellBrokerSentence.NotStarted] =
                "PodWin はシェルを起動できませんでした。Enter キーで閉じて、PodWin からもう一度開いてください。",
            [ShellBrokerSentence.Ended] = "このシェルは終了しました。PodWin から新しいシェルを開いてください。"
        }
    };

    /// <summary>The languages that have their own row. English is the row for every other language.</summary>
    public static IReadOnlyCollection<string> Languages => table.Keys;

    /// <summary>The sentence in the language of <paramref name="culture"/>, or the current UI language when it is null.</summary>
    public static string Get(ShellBrokerSentence sentence, CultureInfo? culture = null)
    {
        if (!Enum.IsDefined(sentence))
            throw new ArgumentOutOfRangeException(nameof(sentence));
        var language = (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
        return table.TryGetValue(language, out var row) ? row[sentence] : table[English][sentence];
    }

    /// <summary>The sentence of one language, or null when the table has no row for it. Tests walk every row.</summary>
    public static string? Find(string language, ShellBrokerSentence sentence) =>
        table.TryGetValue(language, out var row) && row.TryGetValue(sentence, out var text) ? text : null;

    /// <summary>How many console cells the text takes, with two for each wide East Asian character.</summary>
    public static int Cells(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cells = 0;
        foreach (var rune in text.EnumerateRunes())
            cells += IsWide(rune.Value) ? 2 : 1;
        return cells;
    }

    private static bool IsWide(int codePoint) =>
        codePoint is >= 0x1100 and <= 0x115F or
        >= 0x2E80 and <= 0xA4CF or
        >= 0xAC00 and <= 0xD7A3 or
        >= 0xF900 and <= 0xFAFF or
        >= 0xFE30 and <= 0xFE6F or
        >= 0xFF00 and <= 0xFF60 or
        >= 0xFFE0 and <= 0xFFE6 or
        >= 0x20000 and <= 0x3FFFD;
}
