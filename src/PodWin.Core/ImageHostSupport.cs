namespace PodWin.Core;

/// <summary>
/// Whether an image can run on this PC, from the operating system and the processor that the image says it is built for. WSLc
/// runs Linux containers only, and an image that is built for another processor does not run without emulation.
/// </summary>
public static class ImageHostSupport
{
    /// <summary>
    /// Supported when the image is built for the platform of this PC, not supported when it is built for another one, and
    /// unknown when the image or the PC does not say. Nothing is claimed in the unknown case.
    /// </summary>
    public static ArchitectureSupport For(string? os, string? architecture, RuntimeArchitecture host)
    {
        if (ImagePlatform.For(host) is not { } platform ||
            string.IsNullOrWhiteSpace(os) || string.IsNullOrWhiteSpace(architecture))
            return ArchitectureSupport.Unknown;
        return string.Equals($"{os.Trim()}/{architecture.Trim()}", platform, StringComparison.OrdinalIgnoreCase)
            ? ArchitectureSupport.Supported
            : ArchitectureSupport.NotSupported;
    }

    /// <summary>
    /// The processor that an image is built for, when it is one that PodWin names: <see cref="RuntimeArchitecture.X64"/> for
    /// <c>linux/amd64</c> and <see cref="RuntimeArchitecture.Arm64"/> for <c>linux/arm64</c>. Any other platform is unknown.
    /// </summary>
    public static RuntimeArchitecture BuiltFor(string? os, string? architecture)
    {
        foreach (var candidate in new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64 })
            if (For(os, architecture, candidate) == ArchitectureSupport.Supported)
                return candidate;
        return RuntimeArchitecture.Unknown;
    }
}
