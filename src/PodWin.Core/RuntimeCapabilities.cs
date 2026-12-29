using PodWin.Core.Shells;

namespace PodWin.Core;

public enum RuntimeOperation
{
    Discover, Inventory, Inspect, Logs, JsonStats, JsonEvents,
    CreateStartEnvironment, PullImage, ContainerCreateStartStopDelete, NonTtyProcess,
    Gpu, VhdVolumes, RestartPolicies, HostLoopback, SdkNetworkInventory, SdkTty, ExternalTerminal,
    NetworkInventory, NetworkInspect, VolumeRemove, SandboxStreamProcess, NetworkRemove,
    ImageRemove, LoadImage,
    ContainerCopy
}

public enum RuntimeRoute { None, Cli, SdkOwner }
public enum RuntimeArchitecture { Unknown, X64, Arm64 }
public enum RuntimeChannel { Unknown, Direct, Store }
public enum RuntimeHostUnavailableReason
{
    UnsupportedWindowsBuild,
    UnreviewedSdkWindowsBuild,
    UnsupportedArchitecture,
    UnknownChannel
}

public sealed record RuntimeCapabilityContext(
    string? ClientVersion,
    string? InstalledRuntimeVersion,
    string? SdkPackageVersion,
    int? WindowsBuild,
    RuntimeArchitecture Architecture,
    RuntimeChannel Channel);

public sealed record RuntimeCapability(
    RuntimeOperation Operation,
    RuntimeRoute Route,
    IReadOnlyList<string> UnavailableReasons)
{
    public bool IsAvailable => UnavailableReasons.Count == 0;
}

/// <summary>API compatibility, a minimum WSLc version floor and host qualification only; never consent, ownership, or runtime health.</summary>
public static class RuntimeCapabilities
{
    private static readonly Version reviewedSdkPackageVersion = Normalize(Version.Parse(WslcSdk.PackageVersion));
    private static readonly Version minimumWslcVersion = new(3, 0, 3, 0);
    private static readonly Version streamAndSdkBuildMinimumVersion = new(3, 0, 5, 0);
    // The first WSLc that can remove Linux capabilities from a container. It is no gate: an older one runs a sandbox without that.
    private static readonly Version sandboxPrivilegesMinimumVersion = new(3, 1, 0, 0);
    private static readonly Version newestTestedWslcVersion = new(3, 1, 0, 0);
    internal const int FirstWslcWindowsBuild = 26100;
    private static readonly HashSet<int> reviewedWslc305WindowsBuilds =
        new HashSet<int> { 26100, 26200, 26300, 28000 };
    private static readonly HashSet<int> wslc305OnlySdkWindowsBuilds =
        new HashSet<int> { 26100, 26200 };
    // Where the human sandbox trial is on. A row is a type of PC and a build of Windows. The oldest row of a type is the floor: a
    // build that is not older than it is allowed too, as a newer WSLc version is, also between two rows. The x64 rows passed on a
    // real host. The owner turned the trial on for ARM64 on 2026-12-25 (.squad/decisions.md): the WSLc SDK supports ARM64, agent
    // sandboxes passed there, and WSLc treats every build from 26100 on alike.
    private static readonly QualifiedPc[] humanSandboxTrialPcs =
    [
        new(RuntimeArchitecture.X64, 26100),
        new(RuntimeArchitecture.X64, 26200),
        new(RuntimeArchitecture.X64, 26300),
        new(RuntimeArchitecture.Arm64, 26100)
    ];

    public static bool IsReviewedClientVersion(string? version) =>
        WslcVersionUnavailableReason(version, "WSLc client") is null;

    public static bool IsReviewedCliReadClientVersion(string? version) =>
        WslcVersionUnavailableReason(version, "WSLc client") is null;

    public static bool IsReviewedSandboxClientVersion(string? version) =>
        WslcVersionUnavailableReason(version, "WSLc client") is null;

    public static bool IsVersionObserved(string? version) =>
        Version.TryParse(version, out var parsed) && parsed.Build >= 0 && version == parsed.ToString();

    /// <summary>
    /// Client version floor for discovery and owned-session identity on the Images pull path: any observed version at or
    /// above 3.0.3. Host qualification stays in <see cref="Evaluate(RuntimeCapabilityContext, RuntimeOperation)"/>.
    /// </summary>
    public static bool IsReviewedImagePullClientVersion(string? version) =>
        WslcVersionUnavailableReason(version, "WSLc client") is null;

    public static bool IsReviewedSdkVersion(string? version) =>
        SdkPackageUnavailableReason(version) is null;

    internal static bool IsCliReadOperation(RuntimeOperation operation) =>
        operation is RuntimeOperation.Discover or RuntimeOperation.Inventory or RuntimeOperation.Inspect or
            RuntimeOperation.Logs or RuntimeOperation.JsonStats or RuntimeOperation.JsonEvents or
            RuntimeOperation.NetworkInventory or RuntimeOperation.NetworkInspect;

    internal static bool IsImagePullOperation(RuntimeOperation operation) =>
        operation is RuntimeOperation.Discover or RuntimeOperation.Inventory or
            RuntimeOperation.CreateStartEnvironment or RuntimeOperation.PullImage;

    internal static bool IsSandboxOperation(RuntimeOperation operation) =>
        operation is RuntimeOperation.CreateStartEnvironment or RuntimeOperation.PullImage or
            RuntimeOperation.ContainerCreateStartStopDelete or RuntimeOperation.NonTtyProcess or
            RuntimeOperation.SandboxStreamProcess;

    internal static bool IsReviewedInstalledRuntimeVersion(string? version) =>
        WslcVersionUnavailableReason(version, "Installed WSLc runtime") is null;

    /// <summary>True when the installed WSLc can remove the Linux capabilities of a sandbox. False also for an unreadable version.</summary>
    public static bool CanRemoveSandboxPrivileges(string? installedRuntimeVersion) =>
        IsReviewedInstalledRuntimeVersion(installedRuntimeVersion) &&
        IsAtLeast(installedRuntimeVersion, sandboxPrivilegesMinimumVersion);

    internal static RuntimeCapability EvaluateDiscovery(RuntimeCapabilityContext context) =>
        EvaluateCore(context, RuntimeOperation.Discover, evaluateInstalledRuntime: true);

    public static IReadOnlyList<RuntimeCapability> Evaluate(RuntimeCapabilityContext context) =>
        Array.AsReadOnly(Enum.GetValues<RuntimeOperation>().Select(operation => Evaluate(context, operation)).ToArray());

    public static RuntimeCapability Evaluate(RuntimeCapabilityContext context, RuntimeOperation operation) =>
        EvaluateCore(context, operation, evaluateInstalledRuntime: true);

    /// <summary>
    /// Evaluates route, package and host prerequisites while deferring the installed-runtime check until after
    /// the native runtime version is available.
    /// </summary>
    public static RuntimeCapability EvaluateBeforeRuntimeRead(
        RuntimeCapabilityContext context, RuntimeOperation operation) =>
        EvaluateCore(context, operation, evaluateInstalledRuntime: false);

    /// <summary>
    /// Evaluates the SDK operations used by an owned agent sandbox without widening their ordinary routes.
    /// </summary>
    public static RuntimeCapability EvaluateSandbox(RuntimeCapabilityContext context, RuntimeOperation operation) =>
        EvaluateSandbox(context, operation, evaluateInstalledRuntime: true);

    /// <summary>
    /// Evaluates an owned agent sandbox's route, package and host prerequisites before reading the native runtime.
    /// </summary>
    public static RuntimeCapability EvaluateSandboxBeforeRuntimeRead(
        RuntimeCapabilityContext context, RuntimeOperation operation) =>
        EvaluateSandbox(context, operation, evaluateInstalledRuntime: false);

    private static RuntimeCapability EvaluateSandbox(
        RuntimeCapabilityContext context, RuntimeOperation operation, bool evaluateInstalledRuntime)
    {
        if (!IsSandboxOperation(operation))
            throw new ArgumentOutOfRangeException(
                nameof(operation), operation, "The sandbox qualification route accepts only sandbox SDK operations.");
        return EvaluateCore(context, operation, evaluateInstalledRuntime);
    }

    private static RuntimeCapability EvaluateCore(
        RuntimeCapabilityContext context, RuntimeOperation operation, bool evaluateInstalledRuntime)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (route, unsupported) = operation switch
        {
            RuntimeOperation.Discover or RuntimeOperation.Inventory or RuntimeOperation.Inspect or
                RuntimeOperation.Logs or RuntimeOperation.JsonStats or RuntimeOperation.JsonEvents or
                RuntimeOperation.NetworkInventory or RuntimeOperation.NetworkInspect or RuntimeOperation.NetworkRemove or
                RuntimeOperation.ImageRemove or
                RuntimeOperation.ContainerCopy or
                RuntimeOperation.VolumeRemove =>
                (RuntimeRoute.Cli, (string?)null),
            RuntimeOperation.CreateStartEnvironment or RuntimeOperation.PullImage or
                RuntimeOperation.ContainerCreateStartStopDelete or RuntimeOperation.NonTtyProcess or
                RuntimeOperation.SandboxStreamProcess or
                RuntimeOperation.Gpu or RuntimeOperation.VhdVolumes => (RuntimeRoute.SdkOwner, null),
            RuntimeOperation.RestartPolicies => (RuntimeRoute.None, "The WSLc SDK has no restart policy setting."),
            RuntimeOperation.HostLoopback => (RuntimeRoute.None, "PodWin does not turn on container access to this PC's localhost."),
            RuntimeOperation.SdkNetworkInventory => (RuntimeRoute.None, "PodWin reads networks with the WSLc client, not the SDK."),
            RuntimeOperation.SdkTty => (RuntimeRoute.None, "The WSLc SDK has no terminal (TTY) support."),
            RuntimeOperation.ExternalTerminal when ShellQualification.IsQualified(context, evaluateInstalledRuntime) =>
                (RuntimeRoute.Cli, null),
            RuntimeOperation.ExternalTerminal => (RuntimeRoute.None, ShellQualification.UnavailableReason(context)),
            RuntimeOperation.LoadImage when ImageLoadQualification.IsQualified(context, evaluateInstalledRuntime) =>
                (RuntimeRoute.SdkOwner, null),
            RuntimeOperation.LoadImage => (RuntimeRoute.None, ImageLoadQualification.UnavailableReason(context)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        List<string> reasons = [];
        if (unsupported is not null)
            reasons.Add(unsupported);
        var versionReason = route switch
        {
            RuntimeRoute.Cli => WslcVersionUnavailableReason(context.ClientVersion, "WSLc client"),
            RuntimeRoute.SdkOwner => SdkPackageUnavailableReason(context.SdkPackageVersion),
            _ => null
        };
        if (versionReason is not null)
            reasons.Add(versionReason);
        var runtimeReason = evaluateInstalledRuntime && route == RuntimeRoute.SdkOwner
            ? WslcVersionUnavailableReason(context.InstalledRuntimeVersion, "Installed WSLc runtime")
            : null;
        if (runtimeReason is not null)
            reasons.Add(runtimeReason);
        if (evaluateInstalledRuntime && operation == RuntimeOperation.SandboxStreamProcess &&
            runtimeReason is null && !IsAtLeast305(context.InstalledRuntimeVersion))
            reasons.Add("Stream-mode process IO is qualified only with WSLc runtime 3.0.5 or later.");
        reasons.AddRange(HostUnavailableReasonCodes(context, route).Select(HostUnavailableReasonMessage));
        if (evaluateInstalledRuntime && route == RuntimeRoute.SdkOwner && runtimeReason is null &&
            IsWslc305OnlySdkWindowsBuild(context.WindowsBuild) &&
            !IsAtLeast305(context.InstalledRuntimeVersion))
            reasons.Add("SDK execution on this OS build requires the installed WSLc runtime 3.0.5 or later.");
        return new(operation, route, reasons.AsReadOnly());
    }

    public static IReadOnlyList<RuntimeHostUnavailableReason> HostUnavailableReasonCodes(
        RuntimeCapabilityContext context, RuntimeRoute route)
    {
        ArgumentNullException.ThrowIfNull(context);
        List<RuntimeHostUnavailableReason> reasons = [];
        if (context.WindowsBuild is not >= 22621)
            reasons.Add(RuntimeHostUnavailableReason.UnsupportedWindowsBuild);
        else if (route == RuntimeRoute.SdkOwner && context.WindowsBuild < FirstWslcWindowsBuild)
            reasons.Add(RuntimeHostUnavailableReason.UnreviewedSdkWindowsBuild);
        if (context.Architecture == RuntimeArchitecture.Unknown)
            reasons.Add(RuntimeHostUnavailableReason.UnsupportedArchitecture);
        if (context.Channel is not (RuntimeChannel.Direct or RuntimeChannel.Store))
            reasons.Add(RuntimeHostUnavailableReason.UnknownChannel);
        return reasons.AsReadOnly();
    }

    private static string HostUnavailableReasonMessage(RuntimeHostUnavailableReason reason) => reason switch
    {
        RuntimeHostUnavailableReason.UnsupportedWindowsBuild =>
            "Windows 11 build 22621 or later is required; the OS build is missing or unsupported.",
        RuntimeHostUnavailableReason.UnreviewedSdkWindowsBuild =>
            $"SDK execution requires Windows build {FirstWslcWindowsBuild} or later; this OS build is older.",
        RuntimeHostUnavailableReason.UnsupportedArchitecture =>
            "The processor architecture could not be recognized.",
        RuntimeHostUnavailableReason.UnknownChannel =>
            "The distribution channel is unknown.",
        _ => throw new ArgumentOutOfRangeException(nameof(reason))
    };

    /// <summary>Informational only; never a gate. True for a build at or above 26100 outside the reviewed set.</summary>
    public static bool IsNewerWindowsBuildThanTested(int? build) =>
        build is int value && value >= FirstWslcWindowsBuild && !reviewedWslc305WindowsBuilds.Contains(value);

    /// <summary>
    /// The kinds of PC on which the human sandbox trial is on. <see cref="QualifiedPcTable"/> decides whether a PC is one of
    /// them.
    /// </summary>
    public static IReadOnlyList<QualifiedPc> HumanSandboxTrialPcs => humanSandboxTrialPcs;

    internal static bool IsWslc305OnlySdkWindowsBuild(int? value) =>
        value is int build && wslc305OnlySdkWindowsBuilds.Contains(build);

    private static bool IsAtLeast305(string? value) => IsAtLeast(value, streamAndSdkBuildMinimumVersion);

    /// <summary>Informational only; never a gate.</summary>
    public static bool IsNewerThanTested(string? version) =>
        TryNormalize(version, out var normalized) && normalized > newestTestedWslcVersion;

    internal static bool IsAtLeast(string? value, Version minimum) =>
        TryNormalize(value, out var version) && version >= minimum;

    private static bool TryNormalize(string? value, out Version version)
    {
        if (!IsVersionObserved(value))
        {
            version = new();
            return false;
        }
        version = Normalize(Version.Parse(value!));
        return true;
    }

    private static Version Normalize(Version version) =>
        new(version.Major, version.Minor, version.Build, Math.Max(version.Revision, 0));

    private static string? WslcVersionUnavailableReason(string? value, string axis) =>
        !TryNormalize(value, out var version) ? $"{axis} version is missing or malformed."
        : version < minimumWslcVersion ? $"{axis} version is older than the minimum supported 3.0.3."
        : null;

    private static string? SdkPackageUnavailableReason(string? value) =>
        !TryNormalize(value, out var version) ? "SDK package version is missing or malformed."
        : version == reviewedSdkPackageVersion ? null
        : "SDK package version is unreviewed and not yet qualified; no capability is inferred from older or newer versions.";
}
