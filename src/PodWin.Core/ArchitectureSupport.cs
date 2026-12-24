namespace PodWin.Core;

public enum ArchitectureSupport
{
    Supported,
    NotSupported,
    /// <summary>The image or the PC does not say which architecture it has, so nothing can be claimed.</summary>
    Unknown
}

public static class ImagePlatform
{
    /// <summary>The platform an image needs to run on this PC. WSLc runs Linux containers only.</summary>
    public static string? For(RuntimeArchitecture host) => host switch
    {
        RuntimeArchitecture.X64 => "linux/amd64",
        RuntimeArchitecture.Arm64 => "linux/arm64",
        _ => null
    };
}
