namespace PodWin.Core.Shells;

/// <summary>
/// The real-host switch for Open shell. In production the action is shown only on a channel and architecture that a
/// person has proven on real hardware, and only with WSLc 3.1.0 or later. The list of proven architectures is empty until
/// the owner's result is in (item 14 of issue #351), so the action stays hidden. The section "Turning Open shell on for a check
/// on a real PC" in <c>docs\development.rst</c> says which line changes for such a check, and that a build with the change is
/// never shipped. The interface-test build shows the action with a fake launcher and never asks this class.
/// </summary>
public static class ShellQualification
{
    // One row per architecture that the owner has proven: x64 and ARM64 are separate gates. Add a row only with the
    // owner's result for that architecture. A row for the Direct channel never exists, because PodWin is Store only. For a
    // check on a real PC the owner changes this one line in a local build, which is never committed or shipped; the steps are
    // in docs\development.rst, "Turning Open shell on for a check on a real PC".
    private static readonly RuntimeArchitecture[] provenArchitectures = [];

    // A minimum, not an exact match: a newer WSLc never turns the action off.
    private static readonly Version minimumWslcVersion = new(3, 1, 0, 0);

    public static bool IsHostQualified(RuntimeChannel channel, RuntimeArchitecture architecture) =>
        IsHostQualified(channel, architecture, provenArchitectures);

    internal static bool IsHostQualified(
        RuntimeChannel channel, RuntimeArchitecture architecture, IReadOnlyCollection<RuntimeArchitecture> proven)
    {
        ArgumentNullException.ThrowIfNull(proven);
        return channel == RuntimeChannel.Store &&
            architecture is RuntimeArchitecture.X64 or RuntimeArchitecture.Arm64 &&
            proven.Contains(architecture);
    }

    /// <summary>True for WSLc 3.1.0 or later. A missing or malformed version is not qualified.</summary>
    public static bool IsWslcQualified(string? version) => RuntimeCapabilities.IsAtLeast(version, minimumWslcVersion);

    /// <summary>True when the WSLc client and the installed runtime are both 3.1.0 or later.</summary>
    public static bool IsWslcQualified(RuntimeCapabilityContext context) => IsQualified(context, evaluateInstalledRuntime: true);

    internal static bool IsQualified(RuntimeCapabilityContext context, bool evaluateInstalledRuntime)
    {
        ArgumentNullException.ThrowIfNull(context);
        return IsWslcQualified(context.ClientVersion) &&
            (!evaluateInstalledRuntime || IsWslcQualified(context.InstalledRuntimeVersion));
    }

    internal static string UnavailableReason(RuntimeCapabilityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return "Open shell needs WSLc client and runtime 3.1.0 or later.";
    }
}
