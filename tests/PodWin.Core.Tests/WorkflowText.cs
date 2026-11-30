using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

internal static class WorkflowText
{
    public static IReadOnlyList<string> Files { get; } = Directory
        .GetFiles(Path.Combine(AppContext.BaseDirectory, "Workflows"), "*.yml")
        .Select(Path.GetFileName)
        .OfType<string>()
        .Order(StringComparer.Ordinal)
        .ToArray();

    public static string Load(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Workflows", file)).Replace("\r\n", "\n");

    // Every step starts at a "- " list item; a checkout step's block never contains nested "- " lines.
    public static IReadOnlyList<string> Steps(string text) =>
        Regex.Matches(text, @"(?m)^[ ]*- [\s\S]*?(?=^[ ]*- |\z)").Select(match => match.Value).ToArray();

    public static IReadOnlyList<string> UsesReferences(string text) =>
        Regex.Matches(text, @"(?m)^[ ]*(?:- )?uses:[ ]*(\S+)").Select(match => match.Groups[1].Value).ToArray();

    public static bool IsPinned(string reference) =>
        reference.StartsWith("./", StringComparison.Ordinal) ||
        Regex.IsMatch(reference, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_./-]+@[0-9a-f]{40}$");

    public static IReadOnlyList<string> CheckoutSteps(string text) =>
        Steps(text).Where(step => Regex.IsMatch(step, @"(?m)^[ ]*(?:- )?uses:[ ]*actions/checkout@")).ToArray();
}
