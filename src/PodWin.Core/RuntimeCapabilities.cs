namespace PodWin.Core;

public enum RuntimeOperation
{
    Discover, Inventory, Inspect, Logs, JsonStats, JsonEvents,
    CreateStartEnvironment, PullImage, ContainerCreateStartStopDelete, NonTtyProcess,
    Gpu, VhdVolumes, RestartPolicies, HostLoopback, SdkNetworkInventory, SdkTty, ExternalTerminal,
    NetworkInventory, NetworkInspect, VolumeRemove, SandboxStreamProcess, NetworkRemove,
    ImageRemove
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

/// <summary>Reviewed API and version compatibility only; never consent, ownership, or runtime health.</summary>
public static class RuntimeCapabilities
{
    private const int sdkMaxPatch = 3;
    private const int reviewedMaxPatch = 4;
    private const int cliReadMaxPatch = 5;
    private const int imagePullMaxPatch = 5;
    private const int volumeRemoveMaxPatch = 5;
    private const int sandboxMaxPatch = 5;
#if PODWIN_QUAL_IMAGE305
    private const int qualificationImageRemoveMaxPatch = 5;
#endif
    private static readonly HashSet<int> reviewedWslc305WindowsBuilds =
        new HashSet<int> { 26100, 26200, 26300 };
    private static readonly HashSet<int> wslc305OnlySdkWindowsBuilds =
        new HashSet<int> { 26100, 26200 };

    public static bool IsReviewedClientVersion(string? version) =>
        VersionUnavailableReason(version, "WSLc client", reviewedMaxPatch) is null;

    public static bool IsReviewedCliReadClientVersion(string? version) =>
        VersionUnavailableReason(version, "WSLc client", cliReadMaxPatch) is null;

    public static bool IsReviewedSandboxClientVersion(string? version) =>
        VersionUnavailableReason(version, "WSLc client", sandboxMaxPatch) is null;

    public static bool IsVersionObserved(string? version) =>
        Version.TryParse(version, out var parsed) && parsed.Build >= 0 && version == parsed.ToString();

    /// <summary>
    /// Version baseline for discovery and owned-session identity on the Images pull path. It also admits 3.0.5, which is
    /// reviewed only for <see cref="IsImagePullOperation"/> operations; it never widens <see cref="IsReviewedClientVersion"/>.
    /// Host qualification stays in <see cref="Evaluate(RuntimeCapabilityContext, RuntimeOperation)"/>.
    /// </summary>
    public static bool IsReviewedImagePullClientVersion(string? version) =>
        VersionUnavailableReason(version, "WSLc client", imagePullMaxPatch) is null;

    public static bool IsReviewedSdkVersion(string? version) =>
        VersionUnavailableReason(version, "SDK package", sdkMaxPatch) is null;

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

    internal static bool IsReviewedInstalledRuntimeVersion(string? version, RuntimeOperation operation) =>
        VersionUnavailableReason(version, "Installed WSLc runtime", MaxPatch(operation)) is null;

    /// <summary>Evaluates discovery under the version policy of the operation that depends on it.</summary>
    internal static RuntimeCapability EvaluateDiscovery(RuntimeCapabilityContext context, RuntimeOperation dependent) =>
        Evaluate(context, RuntimeOperation.Discover, MaxPatch(dependent));

    public static IReadOnlyList<RuntimeCapability> Evaluate(RuntimeCapabilityContext context) =>
        Array.AsReadOnly(Enum.GetValues<RuntimeOperation>().Select(operation => Evaluate(context, operation)).ToArray());

    public static RuntimeCapability Evaluate(RuntimeCapabilityContext context, RuntimeOperation operation) =>
        Evaluate(context, operation, MaxPatch(operation));

    /// <summary>
    /// Evaluates route, package and host prerequisites while deferring the installed-runtime check until after
    /// the native runtime version is available.
    /// </summary>
    public static RuntimeCapability EvaluateBeforeRuntimeRead(
        RuntimeCapabilityContext context, RuntimeOperation operation) =>
        Evaluate(context, operation, MaxPatch(operation), evaluateInstalledRuntime: false);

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
        return Evaluate(context, operation, sandboxMaxPatch, evaluateInstalledRuntime);
    }

    private static int MaxPatch(RuntimeOperation operation) =>
#if PODWIN_QUAL_IMAGE305
        operation == RuntimeOperation.ImageRemove ? qualificationImageRemoveMaxPatch :
#endif
        operation == RuntimeOperation.VolumeRemove ? volumeRemoveMaxPatch :
        IsCliReadOperation(operation) ? cliReadMaxPatch :
        IsImagePullOperation(operation) ? imagePullMaxPatch :
        reviewedMaxPatch;

    private static RuntimeCapability Evaluate(
        RuntimeCapabilityContext context, RuntimeOperation operation, int maxPatch,
        bool evaluateInstalledRuntime = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (route, unsupported) = operation switch
        {
            RuntimeOperation.Discover or RuntimeOperation.Inventory or RuntimeOperation.Inspect or
                RuntimeOperation.Logs or RuntimeOperation.JsonStats or RuntimeOperation.JsonEvents or
                RuntimeOperation.NetworkInventory or RuntimeOperation.NetworkInspect or RuntimeOperation.NetworkRemove or
                RuntimeOperation.ImageRemove or
                RuntimeOperation.VolumeRemove =>
                (RuntimeRoute.Cli, (string?)null),
            RuntimeOperation.CreateStartEnvironment or RuntimeOperation.PullImage or
                RuntimeOperation.ContainerCreateStartStopDelete or RuntimeOperation.NonTtyProcess or
                RuntimeOperation.SandboxStreamProcess or
                RuntimeOperation.Gpu or RuntimeOperation.VhdVolumes => (RuntimeRoute.SdkOwner, null),
            RuntimeOperation.RestartPolicies => (RuntimeRoute.None, "Restart policies are not exposed by the reviewed create contract."),
            RuntimeOperation.HostLoopback => (RuntimeRoute.None, "HostLoopback is absent from SDK 3.0.3."),
            RuntimeOperation.SdkNetworkInventory => (RuntimeRoute.None, "Network inventory is absent from SDK 3.0.3."),
            RuntimeOperation.SdkTty => (RuntimeRoute.None, "SDK 3.0.3 has no public TTY allocation or resize API."),
            RuntimeOperation.ExternalTerminal => (RuntimeRoute.None, "External Windows Terminal integration is not implemented."),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        List<string> reasons = [];
        if (unsupported is not null)
            reasons.Add(unsupported);
        var versionReason = route switch
        {
            RuntimeRoute.Cli => VersionUnavailableReason(context.ClientVersion, "WSLc client", maxPatch),
            RuntimeRoute.SdkOwner => VersionUnavailableReason(context.SdkPackageVersion, "SDK package", sdkMaxPatch),
            _ => null
        };
        if (versionReason is not null)
            reasons.Add(versionReason);
        var runtimeReason = evaluateInstalledRuntime && route == RuntimeRoute.SdkOwner
            ? VersionUnavailableReason(context.InstalledRuntimeVersion, "Installed WSLc runtime", maxPatch)
            : null;
        if (runtimeReason is not null)
            reasons.Add(runtimeReason);
        if (evaluateInstalledRuntime && operation == RuntimeOperation.SandboxStreamProcess &&
            runtimeReason is null && !IsPatch5(context.InstalledRuntimeVersion))
            reasons.Add("Stream-mode process IO is qualified only with WSLc runtime 3.0.5.");
        reasons.AddRange(HostUnavailableReasonCodes(context, route).Select(HostUnavailableReasonMessage));
        if (evaluateInstalledRuntime && route == RuntimeRoute.SdkOwner && runtimeReason is null &&
            IsWslc305OnlySdkWindowsBuild(context.WindowsBuild) &&
            !IsPatch5(context.InstalledRuntimeVersion))
            reasons.Add("SDK execution on this OS build is verified only with the installed WSLc 3.0.5 runtime.");
        if (route == RuntimeRoute.Cli && versionReason is null && IsPatch5(context.ClientVersion) &&
            context.WindowsBuild is >= 22621 && !IsReviewedWslc305WindowsBuild(context.WindowsBuild))
            reasons.Add(operation == RuntimeOperation.VolumeRemove
                ? "WSLc 3.0.5 volume removal is unverified on this OS build; only builds 26100, 26200 and 26300 have reviewed evidence."
                : "WSLc 3.0.5 CLI reads are unverified on this OS build; only builds 26100, 26200 and 26300 have reviewed evidence.");
#if PODWIN_QUAL_IMAGE305
        if (operation == RuntimeOperation.ImageRemove && versionReason is null &&
            IsPatch5(context.ClientVersion) && context.WindowsBuild != 26300)
            reasons.Add("WSLc 3.0.5 image removal is under owner qualification on OS build 26300 only.");
#endif
        return new(operation, route, reasons.AsReadOnly());
    }

    public static IReadOnlyList<RuntimeHostUnavailableReason> HostUnavailableReasonCodes(
        RuntimeCapabilityContext context, RuntimeRoute route)
    {
        ArgumentNullException.ThrowIfNull(context);
        List<RuntimeHostUnavailableReason> reasons = [];
        if (context.WindowsBuild is not >= 22621)
            reasons.Add(RuntimeHostUnavailableReason.UnsupportedWindowsBuild);
        else if (route == RuntimeRoute.SdkOwner && !IsReviewedWslc305WindowsBuild(context.WindowsBuild))
            reasons.Add(RuntimeHostUnavailableReason.UnreviewedSdkWindowsBuild);
        if (context.Architecture != RuntimeArchitecture.X64)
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
            "SDK execution is unverified on this OS build; only builds 26100, 26200 and 26300 have reviewed probe evidence.",
        RuntimeHostUnavailableReason.UnsupportedArchitecture =>
            "Native execution is qualified only for x64; ARM64 and unknown architectures remain gated.",
        RuntimeHostUnavailableReason.UnknownChannel =>
            "The distribution channel is unknown.",
        _ => throw new ArgumentOutOfRangeException(nameof(reason))
    };

    private static bool IsReviewedWslc305WindowsBuild(int? value) =>
        value is int build && reviewedWslc305WindowsBuilds.Contains(build);

    internal static bool IsWslc305OnlySdkWindowsBuild(int? value) =>
        value is int build && wslc305OnlySdkWindowsBuilds.Contains(build);

    private static bool IsPatch5(string? value) => Version.TryParse(value, out var version) && version.Build == 5;

    private static string? VersionUnavailableReason(string? value, string axis, int maxPatch)
    {
        if (!IsVersionObserved(value))
        {
            return $"{axis} version is missing or malformed.";
        }
        var version = Version.Parse(value!);
        if (version.Major != 3 || version.Minor != 0 ||
            version.Build < 3 || version.Build > maxPatch ||
            version.Revision is not (-1 or 0))
            return $"{axis} version is unreviewed and not yet qualified; no capability is inferred from older or newer versions.";
        return null;
    }
}
