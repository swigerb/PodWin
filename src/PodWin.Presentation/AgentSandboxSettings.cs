using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

// Immutable agent sandbox preferences persisted in settings. A null value in
// AppSettings maps to DisabledDefaults. Settings changes never widen active
// consent; defaults apply only to new requests.
public sealed record AgentSandboxSettings
{
    public const uint MinCpuCount = 1;
    public const uint MaxCpuCount = 64;
    public const uint MinMemorySizeInMB = 256;
    public const uint MaxMemorySizeInMB = 65536;
    public const int BytesPerMiB = 1048576;
    public const int MinOutputBudgetMiB = 1;
    public const int MaxOutputBudgetMiB = SandboxLimits.MaxCumulativeOutputBudgetBytes / BytesPerMiB;

    public AgentSandboxSettings(bool enabled, NetworkPolicy networkPolicy, SandboxLimits limits,
        uint cpuCount, uint memorySizeInMB, SandboxDestinationSelection? destinationPreset = null)
    {
        ArgumentNullException.ThrowIfNull(networkPolicy);
        ArgumentNullException.ThrowIfNull(limits);
        if (cpuCount is < MinCpuCount or > MaxCpuCount)
            throw new ArgumentOutOfRangeException(nameof(cpuCount), $"CPU count must be {MinCpuCount} to {MaxCpuCount}.");
        if (memorySizeInMB is < MinMemorySizeInMB or > MaxMemorySizeInMB)
            throw new ArgumentOutOfRangeException(nameof(memorySizeInMB), $"Memory must be {MinMemorySizeInMB} to {MaxMemorySizeInMB} MiB.");

        Enabled = enabled;
        NetworkPolicy = networkPolicy;
        Limits = limits;
        CpuCount = cpuCount;
        MemorySizeInMB = memorySizeInMB;
        DestinationPreset = destinationPreset;
    }

    public bool Enabled { get; }
    public NetworkPolicy NetworkPolicy { get; }
    public SandboxLimits Limits { get; }
    public uint CpuCount { get; }
    public uint MemorySizeInMB { get; }

    // The preset that the person chose and the version they allowed. The hosts in force are NetworkPolicy.AllowedHosts, as
    // they were at that moment. Null for Deny All and for hosts added one by one.
    public SandboxDestinationSelection? DestinationPreset { get; }

    public AgentSandboxSettings WithEnabled(bool enabled) =>
        new(enabled, NetworkPolicy, Limits, CpuCount, MemorySizeInMB, DestinationPreset);

    public AgentSandboxSettings WithResources(uint cpuCount, uint memorySizeInMB) =>
        new(Enabled, NetworkPolicy, Limits, cpuCount, memorySizeInMB, DestinationPreset);

    public AgentSandboxSettings WithLimits(SandboxLimits limits) =>
        new(Enabled, NetworkPolicy, limits, CpuCount, MemorySizeInMB, DestinationPreset);

    public AgentSandboxSettings WithDestinations(NetworkPolicy policy, SandboxDestinationSelection? preset) =>
        new(Enabled, policy, Limits, CpuCount, MemorySizeInMB, preset);

    public static AgentSandboxSettings DisabledDefaults { get; } =
        new(false, new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), 2, 2048);
}
