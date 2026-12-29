using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using PodWin.Presentation.Logging;

namespace PodWin.CommandLine;

internal enum CommandLineVerb { Help, Version, List, Latest }

/// <summary>What the person typed. Every word has to be known: a word that isn't is an error and never a guess.</summary>
internal sealed record CommandLineRequest(CommandLineVerb Verb)
{
    internal const int DefaultLimit = 50;

    public bool Json { get; init; }
    public bool ErrorsOnly { get; init; }
    public int Limit { get; init; } = DefaultLimit;

    internal static bool TryParse(
        IReadOnlyList<string> arguments, [NotNullWhen(true)] out CommandLineRequest? request, out string problem)
    {
        request = null;
        problem = "";
        if (arguments.Count == 0)
        {
            problem = "Type a command.";
            return false;
        }

        // "podwin diagnostics list --help" asks for help, whatever else is on the line.
        if (arguments[0] == "help" || arguments.Any(argument => argument is "--help" or "-h" or "-?" or "/?"))
        {
            request = new(CommandLineVerb.Help);
            return true;
        }

        CommandLineVerb verb;
        var next = 1;
        if (arguments[0] is "version" or "--version")
            verb = CommandLineVerb.Version;
        else if (arguments[0] != "diagnostics")
        {
            problem = "PodWin doesn't know this command.";
            return false;
        }
        else if (arguments.Count > 1 && arguments[1] is "list" or "latest")
        {
            verb = arguments[1] == "list" ? CommandLineVerb.List : CommandLineVerb.Latest;
            next = 2;
        }
        else
        {
            problem = "Type \"diagnostics list\" or \"diagnostics latest\".";
            return false;
        }

        return TryParseOptions(new(verb), arguments, next, out request, out problem);
    }

    private static bool TryParseOptions(
        CommandLineRequest start, IReadOnlyList<string> arguments, int next,
        [NotNullWhen(true)] out CommandLineRequest? request, out string problem)
    {
        request = null;
        problem = "";
        var found = start;
        for (; next < arguments.Count; next++)
        {
            switch (arguments[next])
            {
                case "--json":
                    found = found with { Json = true };
                    break;
                case "--errors" when start.Verb is CommandLineVerb.List or CommandLineVerb.Latest:
                    found = found with { ErrorsOnly = true };
                    break;
                case "--limit" when start.Verb is CommandLineVerb.List:
                    if (++next >= arguments.Count ||
                        !int.TryParse(arguments[next], NumberStyles.None, CultureInfo.InvariantCulture, out var limit) ||
                        limit is < 1 or > LogReader.MaxEntries)
                    {
                        problem = string.Create(
                            CultureInfo.InvariantCulture, $"--limit needs a number from 1 to {LogReader.MaxEntries}.");
                        return false;
                    }

                    found = found with { Limit = limit };
                    break;
                default:
                    // The word itself isn't repeated: it can be a secret that was pasted by mistake.
                    problem = "This command doesn't take one of the options that you typed.";
                    return false;
            }
        }

        request = found;
        return true;
    }
}
