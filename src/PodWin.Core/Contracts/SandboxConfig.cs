using PodWin.Core;

namespace PodWin.Core.Contracts;

// Immutable creation request for an ephemeral agent sandbox. The image is
// validated with the shared reference validator; policy and limits are
// nonnull, validated records.
public sealed record SandboxConfig
{
    public const uint MinCpuCount = 1;
    public const uint MaxCpuCount = 64;
    public const uint MinMemorySizeInMB = 256;
    public const uint MaxMemorySizeInMB = 65536;

    public SandboxConfig(string image, NetworkPolicy networkPolicy, SandboxLimits limits,
        uint cpuCount = 2, uint memorySizeInMB = 2048)
    {
        if (!ImageReferenceValidator.IsValid(image))
            throw new ArgumentException("A valid image reference is required.", nameof(image));
        ArgumentNullException.ThrowIfNull(networkPolicy);
        ArgumentNullException.ThrowIfNull(limits);
        if (cpuCount is < MinCpuCount or > MaxCpuCount)
            throw new ArgumentOutOfRangeException(nameof(cpuCount), $"CPU count must be {MinCpuCount} to {MaxCpuCount}.");
        if (memorySizeInMB is < MinMemorySizeInMB or > MaxMemorySizeInMB)
            throw new ArgumentOutOfRangeException(nameof(memorySizeInMB), $"Memory must be {MinMemorySizeInMB} to {MaxMemorySizeInMB} MiB.");

        Image = image;
        NetworkPolicy = networkPolicy;
        Limits = limits;
        CpuCount = cpuCount;
        MemorySizeInMB = memorySizeInMB;
    }

    public string Image { get; }
    public NetworkPolicy NetworkPolicy { get; }
    public SandboxLimits Limits { get; }
    public uint CpuCount { get; }
    public uint MemorySizeInMB { get; }
}
