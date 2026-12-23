using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PodWin.Core.Shells;

/// <summary>
/// Everything the shell feature asks Windows besides processes and pipes. Folders come from the known-folder API,
/// never from <c>PATH</c> or another environment variable.
/// </summary>
public interface IShellEnvironment
{
    string? LocalAppDataFolder { get; }

    string? ProgramFilesFolder { get; }

    /// <summary>The package family of this process, or null when it has no package identity.</summary>
    string? CurrentPackageFamilyName { get; }

    /// <summary>The folder that holds PodWin's own programs.</summary>
    string InstallDirectory { get; }

    bool IsPackageInstalledForCurrentUser(string packageFamilyName);

    bool FileExists(string path);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsShellEnvironment : IShellEnvironment
{
    public string? LocalAppDataFolder => KnownFolder(ShellNative.LocalAppDataFolder);

    public string? ProgramFilesFolder => KnownFolder(ShellNative.ProgramFilesFolder);

    public string? CurrentPackageFamilyName
    {
        get
        {
            uint length = 0;
            if (ShellNative.GetCurrentPackageFamilyName(ref length, null) != ShellNative.ErrorInsufficientBuffer || length < 2)
                return null;
            var buffer = new char[length];
            return ShellNative.GetCurrentPackageFamilyName(ref length, buffer) == 0
                ? new string(buffer, 0, (int)length - 1)
                : null;
        }
    }

    public string InstallDirectory => AppContext.BaseDirectory;

    public bool IsPackageInstalledForCurrentUser(string packageFamilyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(packageFamilyName);
        uint count = 0;
        uint bufferLength = 0;
        // With no buffers, Windows reports how many packages of the family the current user can see.
        var result = ShellNative.GetPackagesByPackageFamily(
            packageFamilyName, ref count, IntPtr.Zero, ref bufferLength, IntPtr.Zero);
        return (result == 0 || result == ShellNative.ErrorInsufficientBuffer) && count > 0;
    }

    public bool FileExists(string path) => File.Exists(path);

    private static string? KnownFolder(Guid folder)
    {
        var id = folder;
        var result = ShellNative.SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var path);
        try { return result >= 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { ShellNative.CoTaskMemFree(path); }
    }
}
