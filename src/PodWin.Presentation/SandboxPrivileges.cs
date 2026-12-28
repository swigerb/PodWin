using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>What the review of a new sandbox can say about its Linux privileges (capabilities).</summary>
public enum SandboxPrivilegeState
{
    /// <summary>The installed WSLc version was not read, so the review names the version that decides.</summary>
    Unknown,
    /// <summary>The installed WSLc is too old, so the sandbox has the default privileges of a container.</summary>
    Kept,
    Removed
}

/// <summary>
/// Keeps what a review says about the Linux privileges of a sandbox and what the sandbox gets in agreement. An older WSLc runs
/// a sandbox with its default privileges, and the review says so. After a review that says "removed", a WSLc that can't do it is
/// refused, so nobody gets a weaker sandbox than the one that they agreed to. One instance serves both kinds of sandbox.
/// </summary>
public sealed class SandboxPrivileges(Func<string?> observedRuntimeVersion)
{
    internal const string ChangedAfterReviewReason =
        "The installed WSLc can't remove the Linux privileges of the sandbox, although the review said that they are removed. Refresh the environment, and then try again.";
    private volatile bool promised;

    /// <summary>The state for a review that is built now. The newest review whose version is known decides what is promised.</summary>
    public SandboxPrivilegeState ForReview()
    {
        var version = observedRuntimeVersion();
        if (!RuntimeCapabilities.IsVersionObserved(version))
            return SandboxPrivilegeState.Unknown;
        promised = RuntimeCapabilities.CanRemoveSandboxPrivileges(version);
        return promised ? SandboxPrivilegeState.Removed : SandboxPrivilegeState.Kept;
    }

    /// <summary>
    /// Whether a sandbox may be created with the installed runtime that was read just now. It is unavailable only when the last
    /// review said "removed" and that runtime can't do it.
    /// </summary>
    public RuntimeCapability Evaluate(RuntimeCapabilityContext context, RuntimeOperation operation)
    {
        var capability = RuntimeCapabilities.EvaluateSandbox(context, operation);
        return promised && !RuntimeCapabilities.CanRemoveSandboxPrivileges(context.InstalledRuntimeVersion)
            ? capability with { UnavailableReasons = [.. capability.UnavailableReasons, ChangedAfterReviewReason] }
            : capability;
    }

    internal static ConsentField Field(IUiStrings strings, SandboxPrivilegeState state) => new(
        strings.GetString("SandboxFieldPrivileges"),
        strings.GetString(state switch
        {
            SandboxPrivilegeState.Unknown => "SandboxValuePrivilegesUnknown",
            SandboxPrivilegeState.Kept => "SandboxValuePrivilegesKept",
            SandboxPrivilegeState.Removed => "SandboxValuePrivilegesRemoved",
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        }));
}
