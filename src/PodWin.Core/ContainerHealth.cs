namespace PodWin.Core;

/// <summary>What PodWin says about a container's health check. It never claims more than the runtime reported.</summary>
public enum ContainerHealthState
{
    /// <summary>The runtime said nothing that PodWin understands.</summary>
    NotReported,

    /// <summary>The inspect data has no health check, or the check is switched off.</summary>
    NoHealthCheck,

    /// <summary>A health check exists, but the container isn't running, so an earlier result isn't current.</summary>
    NotRunning,

    Starting,
    Healthy,
    Unhealthy
}

/// <param name="FailingStreak">The failures in a row, when the runtime reported them.</param>
/// <param name="LastCheck">When the newest check finished, when the runtime reported a time.</param>
public sealed record ContainerHealthReport(
    ContainerHealthState State, int? FailingStreak = null, DateTimeOffset? LastCheck = null);

public static class ContainerHealth
{
    // WSLc passes the engine's status text on. The engine ends it with one of these words when a check exists.
    private const string healthySuffix = " (healthy)";
    private const string unhealthySuffix = " (unhealthy)";
    private const string startingSuffix = " (health: starting)";

    /// <summary>
    /// Reads the health word that the container list carries at the end of its <c>Status</c> text. The list has no
    /// health field that every WSLc version reports, so text that says nothing means "unknown", not "no check".
    /// Returns null then, and for any container that isn't running.
    /// </summary>
    public static ContainerHealthState? FromListStatus(string? state, string? status)
    {
        if (!string.Equals(state?.Trim(), "running", StringComparison.OrdinalIgnoreCase) || status is null)
            return null;
        var text = status.TrimEnd();
        if (EndsWithWord(text, healthySuffix))
            return ContainerHealthState.Healthy;
        if (EndsWithWord(text, unhealthySuffix))
            return ContainerHealthState.Unhealthy;
        return EndsWithWord(text, startingSuffix) ? ContainerHealthState.Starting : null;
    }

    // The suffix has to follow some other text, so a status that is only a bracket stays unknown.
    private static bool EndsWithWord(string text, string suffix) =>
        text.Length > suffix.Length && text.EndsWith(suffix, StringComparison.Ordinal);

    /// <summary>
    /// Reads the health of a container from its inspect data. A container has no health check only when the data
    /// has neither a <c>Health</c> nor a <c>Healthcheck</c> object, or when the check is explicitly switched off.
    /// </summary>
    public static ContainerHealthReport FromInspect(ContainerInspect inspect)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        var running = inspect.State.Running;
        if (inspect.State.Health is not { } health)
        {
            if (inspect.Config.Healthcheck is not { } check || IsSwitchedOff(check))
                return new(ContainerHealthState.NoHealthCheck);
            return new(running ? ContainerHealthState.NotReported : ContainerHealthState.NotRunning);
        }

        var state = health.Status switch
        {
            "healthy" => ContainerHealthState.Healthy,
            "unhealthy" => ContainerHealthState.Unhealthy,
            "starting" => ContainerHealthState.Starting,
            // The engine's own word for a container without a check.
            "none" => ContainerHealthState.NoHealthCheck,
            _ => ContainerHealthState.NotReported
        };
        if (state == ContainerHealthState.NoHealthCheck)
            return new(state);
        // Only a result of a running container says anything about its health now.
        if (!running && state != ContainerHealthState.NotReported)
            state = ContainerHealthState.NotRunning;
        return new(state, health.FailingStreak >= 0 ? health.FailingStreak : null, NewestCheck(health.Log));
    }

    private static bool IsSwitchedOff(ContainerInspectHealthConfig check) =>
        check.Test is [var first] && string.Equals(first, "NONE", StringComparison.Ordinal);

    private static DateTimeOffset? NewestCheck(ContainerInspectHealthcheckResult[] log)
    {
        DateTimeOffset? newest = null;
        foreach (var result in log)
        {
            // The engine writes the zero time for a result that has no time.
            if (!DateTimeOffset.TryParse(
                    result.End, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var finished) ||
                finished <= DateTimeOffset.UnixEpoch)
                continue;
            if (newest is null || finished > newest)
                newest = finished;
        }
        return newest;
    }
}
