namespace PodWin.Core;

/// <summary>
/// A kind of PC on which a feature passed on a real host: the type of its processor and the build of Windows. A table of
/// these says where a feature is on. A feature is off on a PC that has no row, and nothing else turns it on.
/// </summary>
public sealed record QualifiedPc(RuntimeArchitecture Architecture, int WindowsBuild);

/// <summary>The first part of a PC that keeps a feature off, in the order in which a person could fix it. None means it is on.</summary>
public enum QualifiedPcReason
{
    None,

    /// <summary>PodWin can't tell the type of the processor or the build of Windows.</summary>
    Unknown,

    /// <summary>No row has this type of processor.</summary>
    PcTypeNotQualified,

    /// <summary>A row has this type of processor. None has this build of Windows, and no row of this type is older than it.</summary>
    WindowsBuildNotQualified
}

public static class QualifiedPcTable
{
    /// <summary>
    /// Whether a PC is in a table of real-host results. A PC is in it when a row has the same processor and the same build.
    /// A build that is newer than the newest row of the same processor is in it too, as a newer WSLc version is. The newer
    /// build never carries over to another processor, so a table without an ARM64 row keeps ARM64 off for every build.
    /// A build between two rows, or older than every row, is not in it.
    /// </summary>
    public static QualifiedPcReason Why(IReadOnlyList<QualifiedPc> table, RuntimeArchitecture architecture, int? build)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (architecture == RuntimeArchitecture.Unknown || build is not { } value)
            return QualifiedPcReason.Unknown;
        var newest = NewestBuild(table, architecture);
        if (newest is null)
            return QualifiedPcReason.PcTypeNotQualified;
        return value > newest || table.Any(row => row.Architecture == architecture && row.WindowsBuild == value)
            ? QualifiedPcReason.None
            : QualifiedPcReason.WindowsBuildNotQualified;
    }

    public static bool Includes(IReadOnlyList<QualifiedPc> table, RuntimeArchitecture architecture, int? build) =>
        Why(table, architecture, build) == QualifiedPcReason.None;

    /// <summary>The newest build with a row for this processor, or null when no row has it.</summary>
    public static int? NewestBuild(IReadOnlyList<QualifiedPc> table, RuntimeArchitecture architecture)
    {
        ArgumentNullException.ThrowIfNull(table);
        var builds = table.Where(row => row.Architecture == architecture).Select(row => row.WindowsBuild).ToArray();
        return builds.Length == 0 ? null : builds.Max();
    }
}
