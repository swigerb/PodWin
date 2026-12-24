using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>Words, icons and names for a container's health. State is always an icon and a word, never a color alone.</summary>
public static class ContainerHealthText
{
    // Segoe Fluent Icons: Completed, ErrorBadge, Clock.
    private const string healthyGlyph = "\uE930";
    private const string unhealthyGlyph = "\uEA39";
    private const string startingGlyph = "\uE823";

    private static readonly string[] suffixes = [" (healthy)", " (unhealthy)", " (health: starting)"];

    public static string Word(ContainerHealthState state, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return state switch
        {
            ContainerHealthState.Healthy => strings.GetString("ContainersHealthHealthy"),
            ContainerHealthState.Unhealthy => strings.GetString("ContainersHealthUnhealthy"),
            ContainerHealthState.Starting => strings.GetString("ContainersHealthStarting"),
            ContainerHealthState.NoHealthCheck => strings.GetString("ContainerDetailsHealthNoCheck"),
            ContainerHealthState.NotRunning => strings.GetString("ContainerDetailsHealthNotRunning"),
            _ => strings.GetString("ContainerDetailsNotReported")
        };
    }

    /// <summary>The name that assistive technology reads for a state with an icon, for example "Health: Healthy".</summary>
    public static string Name(ContainerHealthState state, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainersHealthName"), Word(state, strings));

    public static string? Glyph(ContainerHealthState state) => state switch
    {
        ContainerHealthState.Healthy => healthyGlyph,
        ContainerHealthState.Unhealthy => unhealthyGlyph,
        ContainerHealthState.Starting => startingGlyph,
        _ => null
    };

    public static PropertyRowTone Tone(ContainerHealthState state) => state switch
    {
        ContainerHealthState.Healthy => PropertyRowTone.Success,
        ContainerHealthState.Unhealthy => PropertyRowTone.Critical,
        ContainerHealthState.Starting => PropertyRowTone.Caution,
        _ => PropertyRowTone.None
    };

    /// <summary>
    /// The status text of a list row without the engine's English health word, when the row shows that word
    /// as an icon and a localized word instead. Any other text stays as it is.
    /// </summary>
    public static string WithoutHealthWord(string? state, string? status)
    {
        if (status is null || ContainerHealth.FromListStatus(state, status) is null)
            return status ?? "";
        var text = status.TrimEnd();
        foreach (var suffix in suffixes)
            if (text.EndsWith(suffix, StringComparison.Ordinal))
                return text[..^suffix.Length];
        return status;
    }
}
