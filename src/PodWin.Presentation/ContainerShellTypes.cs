using System.Globalization;
using PodWin.Core;
using PodWin.Core.Shells;

namespace PodWin.Presentation;

/// <summary>
/// Why Open shell can't be used on a container right now, in the order that the checks run. The list is current first,
/// then the session, then the container, then what the PC needs.
/// </summary>
public enum ShellUnavailableReason
{
    None,
    /// <summary>The action isn't offered at all: this host has no proof for it yet.</summary>
    Hidden,
    /// <summary>The list is not current, or the row has no usable full ID.</summary>
    Identity,
    NotPodWinSession,
    Managed,
    NotRunning,
    WslcVersion,
    Capability,
    BrokerMissing,
    BrokerAliasOff,
    BrokerPath,
    TerminalMissing,
    TerminalAliasOff
}

/// <summary>
/// Starts a shell launch. Production wraps the Windows implementation, which only the full app contains. The interface-test
/// build gives the page a fake that answers with scripted states, so no test starts a real terminal.
/// </summary>
public interface IContainerShellLauncher
{
    /// <summary>Returns <see cref="ShellLaunchReason.None"/> when a shell can be opened, or what is missing.</summary>
    ShellLaunchReason CheckPrerequisites();

    /// <summary>Runs one launch. It reports every state to <paramref name="progress"/> and ends with one end state.</summary>
    Task<ShellLaunchResult> LaunchAsync(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState> progress,
        CancellationToken cancellationToken);
}

/// <summary>
/// What the Containers page needs from the app for Open shell: where the list of shells lives, how to start a launch, who
/// the PodWin session is, and how to reach the UI thread.
/// </summary>
/// <param name="Shells">The list of open and pending shells.</param>
/// <param name="Launcher">Starts the launch.</param>
/// <param name="IsVisible">False hides the action everywhere. In production this is the host qualification.</param>
/// <param name="PodWinSession">The target of the running PodWin session, or null.</param>
/// <param name="ConnectionGeneration">Changes with every connect and disconnect. It is read from any thread.</param>
/// <param name="ReadInspectJson">Reads one container by its full ID in a session. It touches no UI state.</param>
/// <param name="Post">Runs the action on the UI thread. It does nothing once the window is closing.</param>
public sealed record ContainerShellHost(
    OpenShellList Shells,
    IContainerShellLauncher Launcher,
    Func<bool> IsVisible,
    Func<RuntimeSession?> PodWinSession,
    Func<long> ConnectionGeneration,
    Func<RuntimeSession, string, CancellationToken, Task<string>> ReadInspectJson,
    Action<Action> Post)
{
    /// <summary>
    /// Builds <see cref="Post"/> from the queue of the window. The action runs on the UI thread, and not at all once the
    /// window is closing, also when it was queued before: a shell can end at any time, and late work never touches a window
    /// that is closing.
    /// </summary>
    /// <param name="enqueue">Queues work for the UI thread. It says false when the queue doesn't take it any more.</param>
    /// <param name="isClosing">True once the window started to close. It is asked when the queued work is about to run.</param>
    public static Action<Action> PostUnlessClosing(Func<Action, bool> enqueue, Func<bool> isClosing)
    {
        ArgumentNullException.ThrowIfNull(enqueue);
        ArgumentNullException.ThrowIfNull(isClosing);
        return action =>
        {
            ArgumentNullException.ThrowIfNull(action);
            enqueue(() =>
            {
                if (!isClosing())
                    action();
            });
        };
    }
}

/// <summary>
/// What the row menu and the Details menu show for Open shell on one row: whether the item is there, whether it can be used,
/// and why not.
/// </summary>
/// <param name="Visible">False when the action isn't offered at all, because this host has no proof for it: no item, no reason.</param>
/// <param name="Enabled">True only for an item that is there and can be used.</param>
/// <param name="Reason">Why an item that is there can't be used, in words. Empty when it can be used or isn't offered.</param>
public readonly record struct ShellMenuState(bool Visible, bool Enabled, string Reason)
{
    public static ShellMenuState Hidden { get; } = new(false, false, "");
}

/// <summary>
/// What <see cref="ContainersViewModel.OpenShellAsync"/> did. When <see cref="Started"/> is true the launch is running and
/// the page is free again. <see cref="Completion"/> ends when the launch ended and its result was handed to the page.
/// </summary>
public readonly record struct ContainerShellOpened(bool Started, Task Completion)
{
    public static ContainerShellOpened NotStarted { get; } = new(false, Task.CompletedTask);
}

public enum ShellChoice { Sh, Bash, Other }

/// <summary>
/// The shell that the person picked in the review. What the review shows is what runs: the path is exactly the text of the
/// field, and nothing is trimmed or cleaned on the way to the launch. A text that the one rule of Core can't take, or that
/// has a space at an end, is refused with its reason beside the field. <see cref="WithoutOuterSpaces"/> is for the field: it
/// takes off the spaces that came with a paste, before the path is judged and before the person confirms.
/// </summary>
public sealed class ShellReviewModel(IUiStrings strings)
{
    public const string DefaultShell = "/bin/sh";
    public const string BashShell = "/bin/bash";

    private enum PathProblem { None, Empty, Control, EdgeSpace, Invalid }

    public ShellChoice Choice { get; set; } = ShellChoice.Sh;

    public string CustomPath { get; set; } = "";

    /// <summary>The path that <c>wslc</c> would run: the shell that was picked, or exactly the text of a path of their own.</summary>
    public string ShellPath => Choice switch
    {
        ShellChoice.Sh => DefaultShell,
        ShellChoice.Bash => BashShell,
        _ => CustomPath
    };

    public bool IsValid => Problem == PathProblem.None;

    /// <summary>The reason that a path of their own can't be used, beside its field. Empty when there is nothing to say.</summary>
    public string PathMessage => Problem switch
    {
        PathProblem.Empty => strings.GetString("ContainerShellPathEmpty"),
        PathProblem.Control => strings.GetString("ContainerShellPathControl"),
        PathProblem.EdgeSpace => strings.GetString("ContainerShellPathSpaces"),
        PathProblem.Invalid => string.Format(
            CultureInfo.CurrentCulture, strings.GetString("ContainerShellPathInvalid"), ShellLimits.MaxShellPathLength),
        _ => ""
    };

    /// <summary>
    /// A path of their own without the spaces at its ends, which are never part of a shell path and often come with a paste.
    /// Control characters are never taken off, not even a tab at an end: they are refused, with their reason, instead.
    /// </summary>
    public static string WithoutOuterSpaces(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var start = 0;
        var end = text.Length;
        while (start < end && IsEdgeSpace(text[start]))
            start++;
        while (end > start && IsEdgeSpace(text[end - 1]))
            end--;
        return text[start..end];
    }

    private PathProblem Problem => Choice == ShellChoice.Other ? Judge(CustomPath) : PathProblem.None;

    private static PathProblem Judge(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return PathProblem.Empty;
        if (path.Any(IsControl))
            return PathProblem.Control;
        if (IsEdgeSpace(path[0]) || IsEdgeSpace(path[^1]))
            return PathProblem.EdgeSpace;
        return ShellInput.IsValidShellPath(path) ? PathProblem.None : PathProblem.Invalid;
    }

    // What a terminal would act on, or take for the end of a line: the characters that the rule of Core refuses. Also the format
    // characters, such as U+202E, which turn the text around or can't be seen at all: the field would show "/bin/bash" for a
    // path that holds something else, and what the review shows is what runs.
    private static bool IsControl(char character) =>
        char.IsControl(character) ||
        CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.Format;

    private static bool IsEdgeSpace(char character) => char.IsWhiteSpace(character) && !IsControl(character);
}
