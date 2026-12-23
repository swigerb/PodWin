namespace PodWin.Core.Catalog;

public static class StarterCompatibility
{
    /// <summary>Whether a starter has an image for the architecture of this PC.</summary>
    public static ArchitectureSupport For(StarterImageItem item, RuntimeArchitecture host)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (ImagePlatform.For(host) is not { } platform)
            return ArchitectureSupport.Unknown;
        return item.Architectures.Contains(platform, StringComparer.Ordinal)
            ? ArchitectureSupport.Supported
            : ArchitectureSupport.NotSupported;
    }
}
