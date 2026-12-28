using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The exit code of a container that has exited. The runtime reports 0 for a container that still runs, and that is no
/// result, so there is nothing to show for it.
/// </summary>
public static class ContainerExitCodeText
{
    /// <summary>
    /// The code, "Not reported" when the state does not say whether the container has exited, or null when it has not
    /// exited and the exit code has no row.
    /// </summary>
    public static string? Display(ContainerInspectState state, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(strings);
        return state.Status?.Trim().ToLowerInvariant() switch
        {
            "exited" or "dead" => state.ExitCode.ToString(CultureInfo.CurrentCulture),
            "running" or "paused" or "restarting" or "created" => null,
            _ => strings.GetString("ContainerDetailsNotReported")
        };
    }
}
