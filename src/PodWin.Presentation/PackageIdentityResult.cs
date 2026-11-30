using System.ComponentModel;

namespace PodWin.Presentation;

/// <summary>Maps a GetCurrentPackageFullName result to whether the process has package identity.</summary>
public static class PackageIdentityResult
{
    public const int ErrorInsufficientBuffer = 122;
    public const int AppModelErrorNoPackage = 15700;

    public static bool HasPackageIdentity(int result, uint packageFullNameLength) => result switch
    {
        ErrorInsufficientBuffer when packageFullNameLength > 0 => true,
        AppModelErrorNoPackage => false,
        _ => throw new Win32Exception(result, "Windows could not determine the process package identity.")
    };
}
