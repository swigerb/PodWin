namespace PodWin.Core;

/// <summary>
/// A kind of PC on which compacting a disk passed on a real host: the type of the PC, the build of Windows and the WSLc SDK.
/// It has the same shape as the table of loading saved images, so that one type can serve both later. A combination that
/// has no row is off, also when each of its parts is in another row.
/// </summary>
public sealed record DiskCompactionHost(RuntimeArchitecture Architecture, int WindowsBuild, string SdkVersion)
{
    /// <summary>True when the PC is exactly this one. Every part has to be the same.</summary>
    internal bool Matches(RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        Architecture == architecture && WindowsBuild == build && SdkVersion == sdkVersion;
}

/// <summary>The first thing that keeps compaction off, in the order in which a person could fix it. None when it is on.</summary>
public enum DiskCompactionUnavailableReason
{
    None,

    /// <summary>The direct build has no compaction. Only the Store app has.</summary>
    NotTheStoreApp,

    /// <summary>The table has no row at all: compaction has not passed on any real PC yet.</summary>
    NotProvenYet,

    /// <summary>No row of the table has this type of PC.</summary>
    PcTypeNotQualified,

    /// <summary>A row has this type of PC, and none has this build of Windows with it.</summary>
    WindowsBuildNotQualified,

    /// <summary>A row has this type of PC and this build of Windows, and none has the WSLc SDK of this version of PodWin.</summary>
    NotYetProvenWithThisSdk
}

/// <summary>
/// Where compacting a disk passed on a real host, in the same way as the table of loading saved images. The table is empty:
/// compaction has not been proven on any PC, so it stays off and says why. A row is added only with the evidence from a real
/// x64 or ARM64 PC: the steps in the checks of the release (#351). The interface-test build counts as proven, because it never
/// opens a disk.
/// </summary>
public static class DiskCompactionQualification
{
    private static readonly DiskCompactionHost[] hosts = [];

    public static IReadOnlyList<DiskCompactionHost> QualifiedHosts => hosts;

    public static DiskCompactionUnavailableReason WhyUnavailable(
        RuntimeChannel channel, RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        WhyUnavailable(channel, architecture, build, sdkVersion, hosts);

    internal static DiskCompactionUnavailableReason WhyUnavailable(
        RuntimeChannel channel, RuntimeArchitecture architecture, int? build, string? sdkVersion,
        IReadOnlyList<DiskCompactionHost> table)
    {
        if (channel != RuntimeChannel.Store)
            return DiskCompactionUnavailableReason.NotTheStoreApp;
        if (table.Count == 0)
            return DiskCompactionUnavailableReason.NotProvenYet;
        if (table.Any(host => host.Matches(architecture, build, sdkVersion)))
            return DiskCompactionUnavailableReason.None;
        if (!table.Any(host => host.Architecture == architecture))
            return DiskCompactionUnavailableReason.PcTypeNotQualified;
        if (!table.Any(host => host.Architecture == architecture && host.WindowsBuild == build))
            return DiskCompactionUnavailableReason.WindowsBuildNotQualified;
        return DiskCompactionUnavailableReason.NotYetProvenWithThisSdk;
    }
}

/// <summary>Whether compaction is on for this PC, and if not, why. Evaluated once, from facts about the PC and never from a read.</summary>
public sealed record DiskCompactionAvailability(DiskCompactionUnavailableReason Reason)
{
    public bool IsOn => Reason == DiskCompactionUnavailableReason.None;

    /// <summary>The interface-test build only. It opens no disk.</summary>
    public static DiskCompactionAvailability On { get; } = new(DiskCompactionUnavailableReason.None);

    public static DiskCompactionAvailability Evaluate(
        RuntimeChannel channel, RuntimeArchitecture architecture, int? build, string? sdkVersion) =>
        new(DiskCompactionQualification.WhyUnavailable(channel, architecture, build, sdkVersion));
}
