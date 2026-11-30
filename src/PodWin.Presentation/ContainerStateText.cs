using System.Globalization;

namespace PodWin.Presentation;

public static class ContainerStateText
{
    public static string Display(string? state, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        var normalized = state?.Trim();
        var key = normalized?.ToLowerInvariant() switch
        {
            "running" => "ContainersStateRunning",
            "exited" => "ContainersStateExited",
            "created" => "ContainersStateCreated",
            "paused" => "ContainersStatePaused",
            "restarting" => "ContainersStateRestarting",
            "removing" => "ContainersStateRemoving",
            "dead" => "ContainersStateDead",
            _ => null
        };
        if (key is not null)
            return strings.GetString(key);

        if (string.IsNullOrWhiteSpace(normalized))
            return ContainersViewModel.Display(null, strings);

        var sanitized = new string(normalized.Select(character =>
            char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format
                ? ' '
                : character).ToArray()).Trim();
        return ContainersViewModel.Display(sanitized, strings);
    }
}
