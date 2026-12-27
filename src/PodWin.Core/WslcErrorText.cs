using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace PodWin.Core;

/// <summary>
/// Makes the error text of WSLc safe to keep. WSLc says why something failed, and it can repeat parts of the request while it
/// does. This class knows the request, so it takes out the exact values first: the environment values, the arguments of the
/// Run and the folders. Then it takes out everything that looks like a credential, a path or an ID. The raw text never goes
/// into a log, a result or a file.
/// </summary>
public sealed partial class WslcErrorText
{
    public const int MaxLength = 1000;
    // A longer text is not an error message. It is cut before the search, so the search stays short.
    private const int maxInput = 16 * 1024;
    private const int shortValue = 4;

    /// <summary>What takes the place of a text that couldn't be made safe.</summary>
    public const string Dropped = "(PodWin left out this text because it couldn't make it safe)";

    // In this order: a rule can rely on the ones before it.
    private static readonly ImmutableArray<(Regex Pattern, string With)> general =
    [
        (PrivateKey(), "[hidden]"),
        (UrlSignIn(), "${start}[hidden]@"),
        (UrlQuery(), "?[hidden]"),
        (AuthorizationHeader(), "${name}[hidden]"),
        (Scheme(), "${name} [hidden]"),
        (WebToken(), "[hidden]"),
        (NamedSecret(), "${name}[hidden]"),
        (Assignment(), "${name}=[hidden]"),
        (QuotedWindowsPath(), "${quote}[path]${quote}"),
        (WindowsPath(), "[path]"),
        (LinuxPath(), "[path]"),
        (LongId(), "[id]")
    ];

    private readonly ImmutableArray<(Regex Pattern, string With)> known;

    private WslcErrorText(IEnumerable<(string Value, string Label)> known) =>
        // The longest first, so a value that is a part of another one doesn't leave the rest of it behind.
        this.known =
        [
            .. known.Where(item => !string.IsNullOrWhiteSpace(item.Value)).Distinct().OrderByDescending(item => item.Value.Length)
                .Select(item => (Exactly(item.Value), item.Label))
        ];

    /// <summary>For a WSLc call whose request holds nothing private.</summary>
    public static WslcErrorText General { get; } = new([]);

    public static WslcErrorText For(OrdinaryContainerRunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return For(plan.Environment, plan.Command, plan.Mounts, plan.WorkingDirectory);
    }

    public static WslcErrorText For(OrdinaryNativeCreateSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return For(spec.Environment, spec.Command, spec.Mounts, spec.WorkingDirectory);
    }

    /// <summary>For a command that names files or folders of this PC in its arguments.</summary>
    public static WslcErrorText ForArguments(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return new(arguments.Where(argument => argument.Contains('\\', StringComparison.Ordinal))
            .SelectMany(argument => Spellings(argument, "[path]")));
    }

    /// <summary>The text without private parts, on one line, or nothing when WSLc said nothing.</summary>
    public string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var cut = text.Length > maxInput;
        var clean = cut ? text[..maxInput] : text;
        try
        {
            foreach (var (pattern, with) in known.AddRange(general))
                clean = pattern.Replace(clean, with);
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

    private static WslcErrorText For(
        ImmutableArray<OrdinaryRunEnvironmentValue> environment, ImmutableArray<string> command,
        ImmutableArray<OrdinaryRunMount> mounts, string workingDirectory) =>
        new([
            .. OrEmpty(environment).Select(variable => (variable.Value.Reveal(), "[hidden]")),
            .. OrEmpty(command).Select(argument => (argument, "[argument]")),
            .. OrEmpty(mounts).Where(mount => mount.Kind == OrdinaryRunMountKind.WindowsFolder)
                .SelectMany(mount => Spellings(mount.Source, "[folder]")),
            .. OrEmpty(mounts).Select(mount => (mount.ContainerPath, "[path]")),
            (workingDirectory, "[path]")
        ]);

    // A value such as "1" is taken out where it stands alone, not inside a port, a version or an address.
    private static Regex Exactly(string value) => new(
        value.Length < shortValue ? $@"(?<![\w.:/-]){Regex.Escape(value)}(?![\w:/-]|\.\w)" : Regex.Escape(value),
        options, TimeSpan.FromMilliseconds(timeout));

    private static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> items) => items.IsDefault ? [] : items;

    // WSLc can repeat a folder as it was given, with escaped or forward slashes, or as the path that WSL mounts it at.
    private static IEnumerable<(string Value, string Label)> Spellings(string path, string label)
    {
        yield return (path, label);
        yield return (string.Join(@"\\", path.Split('\\')), label);
        var forward = string.Join('/', path.Split('\\'));
        yield return (forward, label);
        if (path.Length > 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
            yield return ($"/mnt/{char.ToLowerInvariant(path[0])}{forward[2..]}", label);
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

    [GeneratedRegex(@"(?<start>\b[a-z][a-z0-9+.-]*://)[^/\s""']*@", options, timeout)]
    private static partial Regex UrlSignIn();

    [GeneratedRegex(@"(?<=://[^\s""'?]*)\?[^\s""']+", options, timeout)]
    private static partial Regex UrlQuery();

    [GeneratedRegex(@"(?<name>\b(?:proxy-)?authorization\b[""']?\s*[:=]\s*)[^\r\n]+", options, timeout)]
    private static partial Regex AuthorizationHeader();

    [GeneratedRegex(@"(?<name>\b(?:bearer|basic))\s+(?=[A-Za-z0-9._~+/=-]*[0-9._~+/=-])[A-Za-z0-9._~+/=-]{6,}", options, timeout)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]*)*", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex WebToken();

    [GeneratedRegex(
        @"(?<name>[A-Za-z0-9_-]*(?:password|passwd|pwd|passphrase|secret|token|credentials?|api[-_ ]?key|access[-_ ]?key|account[-_ ]?key)[A-Za-z0-9_-]*[""']?\s*[:=]\s*)(?:""[^""\r\n]*""|'[^'\r\n]*'|[^\s,;]+)",
        options, timeout)]
    private static partial Regex NamedSecret();

    // An environment variable that WSLc repeats: NAME=value, up to the end of the value.
    [GeneratedRegex(@"\b(?<name>[A-Z_][A-Z0-9_]*)=(?:""[^""\r\n]*""|'[^'\r\n]*'|[^\s,;""']+)", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"(?<quote>[""'])(?:[a-z]:[\\/]|\\\\)[^""'\r\n]*\k<quote>", options, timeout)]
    private static partial Regex QuotedWindowsPath();

    // Without quotation marks a folder name can have spaces, so the path goes on to a mark that can't be in one, or to a verb.
    [GeneratedRegex(@"(?<![a-z0-9])(?:[a-z]:[\\/]|\\\\)[^""'<>|\r\n,;]*?(?=[""'<>|\r\n,;]|:\s|\.?\s+(?:does|do|is|are|was|were|has|had|cannot|can't|could|not)\b|\.?(?:[\r\n]|\s*\z))",
        options, timeout)]
    private static partial Regex WindowsPath();

    [GeneratedRegex(@"(?<![A-Za-z0-9_:/.\]-])/(?:[A-Za-z0-9._@+~-]+/)*[A-Za-z0-9._@+~-]*[A-Za-z0-9_@+~-]", RegexOptions.CultureInvariant, timeout)]
    private static partial Regex LinuxPath();

    [GeneratedRegex(@"\b(?:sha256:)?[0-9a-f]{12,}\b|\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b", options, timeout)]
    private static partial Regex LongId();
}
