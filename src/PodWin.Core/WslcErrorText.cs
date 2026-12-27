using System.Collections.Immutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace PodWin.Core;

/// <summary>
/// Makes an error text safe to keep. WSLc says why something failed, and it can repeat parts of the request while it does.
/// This class knows the request, so it takes out the exact environment values and arguments of the Run first. Then it takes
/// out everything that looks like a credential, and what says who the person is: the Windows user name in a path or an
/// account, and email addresses. Paths, names and IDs stay as they are, because they help to find the cause. The raw text
/// never goes into a log, a result or a file.
/// </summary>
public sealed partial class WslcErrorText
{
    public const int MaxLength = 1000;
    // A longer text is not an error message. It is cut before the search for patterns, so that search stays short.
    private const int maxInput = 16 * 1024;
    private const int shortValue = 4;
    private const int portDigits = 5;

    /// <summary>What takes the place of a text that couldn't be made safe.</summary>
    public const string Dropped = "(PodWin left out this text because it couldn't make it safe)";

    // In this order: a rule can rely on the ones before it.
    private static readonly ImmutableArray<(Regex Pattern, string With)> general =
    [
        (PrivateKey(), "[hidden]"),
        (AccessKey(), "[hidden]"),
        (UrlSignIn(), "${start}[hidden]@"),
        (UrlQuery(), "?[hidden]"),
        (AuthorizationHeader(), "${name}[hidden]"),
        (Scheme(), "${name} [hidden]"),
        (WebToken(), "[hidden]"),
        (NamedSecret(), "${name}[hidden]"),
        (Assignment(), "${name}=[hidden]"),
        (PipeName(), "${start}[hidden]"),
        (UserFolder(), "${start}[user]"),
        (AccountId(), "[user]"),
        (Email(), "[email]")
    ];

    // Made at the first error: a Run that works never needs them.
    private readonly Lazy<ImmutableArray<(Regex Pattern, string With)>> known;

    private WslcErrorText(IEnumerable<(string Value, string Label)> known, string userName) =>
        // The longest first, so a value that is a part of another one doesn't leave the rest of it behind.
        this.known = new(() =>
        [
            .. known.SelectMany(item => Spellings(item.Value).Select(value => (Value: value, item.Label)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Value)).DistinctBy(item => item.Value).OrderByDescending(item => item.Value.Length)
                .Select(item => (Exactly(item.Value), item.Label)),
            .. string.IsNullOrWhiteSpace(userName) ? [] : ImmutableArray.Create((UserNamed(userName), "[user]"))
        ]);

    /// <summary>For a text whose request holds nothing private.</summary>
    public static WslcErrorText General { get; } = ForUser(Environment.UserName);

    internal static WslcErrorText ForUser(string userName) => new([], userName);

    public static WslcErrorText For(OrdinaryContainerRunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return For(plan.Environment, plan.Command);
    }

    public static WslcErrorText For(OrdinaryNativeCreateSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return For(spec.Environment, spec.Command);
    }

    /// <summary>The text without private parts, on one line, or nothing when WSLc said nothing.</summary>
    public string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var clean = text;
        var cut = false;
        try
        {
            // The known values go first and from the whole text: a cut inside of a value would leave its start behind.
            foreach (var rules in new[] { known.Value, general })
            {
                foreach (var (pattern, with) in rules)
                    clean = pattern.Replace(clean, with);
                cut |= clean.Length > maxInput;
                clean = clean[..Math.Min(clean.Length, maxInput)];
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return Dropped;
        }

        clean = OneLine(clean);
        if (clean.Length == 0)
            return null;
        return cut || clean.Length > MaxLength ? clean[..Math.Min(clean.Length, MaxLength)].TrimEnd() + "…" : clean;
    }

    private static WslcErrorText For(ImmutableArray<OrdinaryRunEnvironmentValue> environment, ImmutableArray<string> command) =>
        new([
            .. OrEmpty(environment).Select(variable => (variable.Value.Reveal(), "[hidden]")),
            .. OrEmpty(command).Select(argument => (argument, "[argument]"))
        ], Environment.UserName);

    // A short value such as "1" or "8080" is taken out where it stands alone, not inside a word, a version, an ID or the port of
    // an address.
    private static Regex Exactly(string value) => new(
        value.Length < shortValue || (value.Length <= portDigits && value.All(char.IsAsciiDigit))
            ? $@"(?<![\w./-]|[\d\]]:|localhost:){Regex.Escape(value)}(?![\w/-]|\.\w|:\d)"
            : Regex.Escape(value),
        options, TimeSpan.FromMilliseconds(timeout));

    // WSLc can repeat a value as it is, without the spaces around it, one line of it, only what comes after a "=", or escaped as
    // Go and JSON do, also when one message is inside another.
    private static IEnumerable<string> Spellings(string value)
    {
        List<string> plain = [value, value.Trim()];
        plain.AddRange(value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length >= shortValue));
        if (value.IndexOf('=', StringComparison.Ordinal) is > 0 and var equals && value.Length - equals > shortValue)
            plain.Add(value[(equals + 1)..].Trim());
        foreach (var spelling in plain.Distinct(StringComparer.Ordinal))
        {
            yield return spelling;
            foreach (var encoder in new[] { JavaScriptEncoder.UnsafeRelaxedJsonEscaping, JavaScriptEncoder.Default })
            {
                var escaped = encoder.Encode(spelling);
                yield return escaped;
                yield return encoder.Encode(escaped);
            }

            yield return GoEscaped(spelling, html: false);
            yield return GoEscaped(spelling, html: true);
        }
    }

    private static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> items) => items.IsDefault ? [] : items;

    // The name of the person at this PC, as a folder or after a domain. Anywhere else the same word can mean something else.
    private static Regex UserNamed(string userName) => new(
        $@"(?<=\\|/Users/){Regex.Escape(userName)}(?![\w-])", options, TimeSpan.FromMilliseconds(timeout));

    // Go leaves every other character as it is.
    private static string GoEscaped(string value, bool html)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var character in value)
            escaped.Append(character switch
            {
                '\\' => @"\\",
                '"' => "\\\"",
                '\n' => @"\n",
                '\r' => @"\r",
                '\t' => @"\t",
                '<' when html => @"\u003c",
                '>' when html => @"\u003e",
                '&' when html => @"\u0026",
                _ => character.ToString()
            });
        return escaped.ToString();
    }

    private static string OneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            var isSpace = char.IsWhiteSpace(character) || char.IsControl(character);
            if (!isSpace)
                line.Append(character);
            else if (line.Length > 0 && line[^1] != ' ')
                line.Append(' ');
        }

        return line.ToString().Trim();
    }

    private const RegexOptions options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private const int timeout = 1000;

    [GeneratedRegex(@"-----BEGIN [^-]*-----.*?(?:-----END [^-]*-----|\z)", options | RegexOptions.Singleline, timeout)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"(?<start>(?:\b[a-z][a-z0-9+.-]{0,20}|\[(?:hidden|argument)\])://)(?:[^/\s""':@]+:[^\s""']*|[^/\s""']*)@(?!sha(?:256|512):)", options, timeout)]
    private static partial Regex UrlSignIn();

    [GeneratedRegex(@"(?<=://[^\s""'?]*)\?[^\s""']+", options, timeout)]
    private static partial Regex UrlQuery();

    [GeneratedRegex(@"(?<name>\b(?:proxy-)?authorization\b[""']?\s*[:=]\s*)[^\r\n]+", options, timeout)]
    private static partial Regex AuthorizationHeader();

    [GeneratedRegex(@"(?<name>\b(?:bearer|basic))\s+(?=[A-Za-z0-9._~+/=-]*[0-9._~+/=-])[A-Za-z0-9._~+/=-]{6,}", options, timeout)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]*)*", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex WebToken();

    // A name with a word such as "token" and its value, also in JSON and in JSON that is inside a text. The tag of an image such as
    // "team/token-service:1.2" is not a secret, and neither is what comes after a path. An escaped line break isn't a path.
    [GeneratedRegex(
        @"(?<![a-z0-9_-])(?!(?<=[\\/])(?!(?<=\\)[nrt])[a-z0-9_-]+:[a-z0-9_\s])(?<name>(?:[a-z0-9_-]{0,128}?(?:password|passwd|pwd|passphrase|secret|token|credentials?|api[-_ ]?key|access[-_ ]?key|account[-_ ]?key)[a-z0-9_-]{0,64}|x-registry-(?:auth|config)|(?<="")auth(?=\\*""))(?:\\*[""'])?\s*[:=]\s*)(?:\[hidden\]|\\+""(?:(?!\\+"").)*(?:\\+""|\z)|""(?:\\.|[^""\\\r\n])*(?:""|\z)|'(?:\\.|[^'\\\r\n])*(?:'|\z)|[^\s,;]+)",
        options, timeout)]
    private static partial Regex NamedSecret();

    // An environment variable that WSLc repeats: NAME=value, up to the end of the value.
    [GeneratedRegex(@"\b(?!HRESULT=)(?<name>[A-Z_][A-Z0-9_]*)=(?:\[hidden\]|""[^""\r\n]*""|'[^'\r\n]*'|[^\s,;""']+)", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex Assignment();

    // Keys with a known start need no name in front of them to be recognized.
    [GeneratedRegex(@"\b(?:gh[pousr]_|github_pat_|glpat-|dckr_[a-z]+_|AKIA|xox[a-z]-)[A-Za-z0-9_-]{10,}", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex AccessKey();

    // Whoever knows the name of a pipe of PodWin can try to connect to it.
    [GeneratedRegex(@"(?<start>\\pipe\\+|\bPodWin\.(?:AgentMcp|Shell)\.)[^\s""'<>|,;:]+", options, timeout)]
    private static partial Regex PipeName();

    // The name of a user's folder, also as WSL mounts it. A name with spaces goes on to the next separator, or without one to a
    // mark that can't be in a name or to a verb.
    [GeneratedRegex(@"(?<start>(?:\b[a-z]:[\\/]+|/[a-z]/|\[(?:hidden|argument)\][\\/]+|\\)Users[\\/]+)(?!(?:Public|Default)(?:[\\/""',;:]|\s*\z))(?:[^\\/:*?""<>|\r\n]*[^\\/:*?""<>|\s](?=[\\/])|[^\\/:*?""<>|\r\n,;]+?(?=[*?""<>|\r\n,;:]|'(?!\w)|\s+(?:does|do|is|are|was|were|has|had|cannot|can't|could|not|already|and|or|in|on|at|to|from|with|for|by|as|because|failed|must|will|when|while)\b|\.?\s*\z|\.\s))",
        options, timeout)]
    private static partial Regex UserFolder();

    // The security identifier of a Windows account.
    [GeneratedRegex(@"\bS-1-(?:5-21|12-1)(?:-[0-9]+)+", options, timeout)]
    private static partial Regex AccountId();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]{1,64}@(?:[A-Za-z0-9-]{1,63}\.){1,8}[A-Za-z]{2,}\b", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex Email();
}
