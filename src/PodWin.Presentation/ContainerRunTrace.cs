using PodWin.Core;

namespace PodWin.Presentation;

public enum ContainerRunTraceState
{
    /// <summary>The result itself says whether there is a container.</summary>
    NotNeeded,
    /// <summary>The list could not be read after the Run, so nobody knows whether a container was left behind.</summary>
    NotRead,
    NoMatch,
    /// <summary>A container had the name before the Run, so it is not from this Run.</summary>
    OlderMatch,
    /// <summary>A container with the name appeared after the Run was sent. Another program may have made it.</summary>
    NewMatch
}

/// <summary>
/// What the containers that were listed right before and right after a Run say about it. Only the exact name and the ID count. How
/// many containers use the image proves nothing about this Run.
/// </summary>
/// <param name="Container">The container to look at, when the list has it.</param>
public sealed record ContainerRunTrace(ContainerRunTraceState State, ContainerSummary? Container = null)
{
    public static ContainerRunTrace NotNeeded { get; } = new(ContainerRunTraceState.NotNeeded);

    /// <param name="after">The containers after the Run, or null when they could not be read.</param>
    public static ContainerRunTrace Of(
        OrdinaryContainerRunResult result, string name,
        IReadOnlyList<ContainerSummary>? before, IReadOnlyList<ContainerSummary>? after)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(name);

        if (result.ContainerId is { } id)
            return new(ContainerRunTraceState.NotNeeded, after?.FirstOrDefault(
                container => string.Equals(container.Id, id, StringComparison.Ordinal)));
        if (result.Outcome is not (OrdinaryContainerRunOutcome.CreateFailed or OrdinaryContainerRunOutcome.Unknown))
            return NotNeeded;
        if (before is null || after is null)
            return new(ContainerRunTraceState.NotRead);

        var match = after.FirstOrDefault(container => string.Equals(container.Name, name, StringComparison.Ordinal));
        if (match is null)
            return new(ContainerRunTraceState.NoMatch);
        return new(before.Any(container => string.Equals(container.Id, match.Id, StringComparison.Ordinal))
            ? ContainerRunTraceState.OlderMatch
            : ContainerRunTraceState.NewMatch, match);
    }
}
