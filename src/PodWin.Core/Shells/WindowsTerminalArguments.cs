namespace PodWin.Core.Shells;

/// <summary>
/// The one function that builds the Windows Terminal command line. It takes the broker's path and the token and
/// nothing else, so no container name, ID or shell argument can reach <c>wt</c>: Terminal splits its command line at
/// semicolons and expands percent signs.
/// </summary>
public static class WindowsTerminalArguments
{
    internal const string TabTitle = "PodWin shell";

    public static IReadOnlyList<string> Build(string brokerPath, ShellLaunchToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (!IsSafeBrokerPath(brokerPath))
            throw new ArgumentException("The broker path cannot be given to Windows Terminal.", nameof(brokerPath));
        // A new window each time. The title is fixed, and the program cannot change it.
        return Array.AsReadOnly(
        [
            "-w", "new", "new-tab", "--title", TabTitle, "--suppressApplicationTitle", "--",
            brokerPath, ShellPrograms.BrokerModeArgument, token.Value
        ]);
    }

    /// <summary>
    /// A full path without <c>;</c> (Terminal would split the command there), <c>"</c> or <c>%</c> (Terminal would
    /// expand it) or control characters.
    /// </summary>
    public static bool IsSafeBrokerPath(string? path) =>
        !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) &&
        path.IndexOfAny([';', '"', '%']) < 0 && !path.Any(char.IsControl);
}
