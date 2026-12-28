using System.Collections.Immutable;

namespace PodWin.Core;

/// <summary>
/// The names of the volumes that the session lists right now, or nothing when that list isn't current. A volume that
/// isn't in the list can't be mounted, and a list that isn't current says nothing about any volume.
/// </summary>
public sealed class HostVolumeSnapshot
{
    private readonly ImmutableHashSet<string>? names;

    public HostVolumeSnapshot(IEnumerable<string>? names) =>
        this.names = names is null ? null : ImmutableHashSet.CreateRange(StringComparer.Ordinal, names);

    public static HostVolumeSnapshot Unknown { get; } = new(null);

    public bool IsKnown => names is not null;

    public bool Contains(string name) => names?.Contains(name) == true;
}

/// <summary>
/// What the validation of a Run needs to know about this PC. The caller reads it; the validation never reads the PC itself.
/// A fact that is not given is unknown, and unknown is never the same as fine.
/// </summary>
public sealed class OrdinaryRunHostFacts
{
    public static OrdinaryRunHostFacts Unknown { get; } = new();

    /// <summary>The TCP ports in use. A host port in this list is flagged beside its field.</summary>
    public HostPortSnapshot Ports { get; init; } = HostPortSnapshot.Unknown;

    /// <summary>The volumes that exist. Without a current list, no volume can be mounted.</summary>
    public HostVolumeSnapshot Volumes { get; init; } = HostVolumeSnapshot.Unknown;

    /// <summary>Looks at a Windows folder. Without it, no folder can be shared.</summary>
    public IRunFolderChecker? Folders { get; init; }

    /// <summary>
    /// The names that the session's containers had when the list was last read, running and stopped. A container that was removed
    /// outside PodWin since then still counts until the next refresh. Without a current list it is empty, and WSLc itself refuses
    /// a name that is taken.
    /// </summary>
    public IReadOnlyCollection<string> ContainerNames { get; init; } = [];
}
