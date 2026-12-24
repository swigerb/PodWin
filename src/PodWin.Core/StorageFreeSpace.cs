using System.Runtime.InteropServices;

namespace PodWin.Core;

/// <summary>How much room is left on the drive that holds a folder.</summary>
public static class StorageFreeSpace
{
    /// <summary>
    /// The free space in bytes of the volume that holds <paramref name="path"/>, or null when it can't be read. The folder
    /// itself doesn't have to exist: the nearest folder above it that does is asked. Windows answers for the volume after it
    /// follows links, mount points and substituted drives, so the text of the path never decides which drive it is. A
    /// network path has no drive letter, so it has no answer.
    /// </summary>
    public static long? Of(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            var full = Path.GetFullPath(path);
            if (Path.GetPathRoot(full) is not { Length: 3 } root || root[1] != ':')
                return null;
            for (var folder = full; folder is not null; folder = Path.GetDirectoryName(folder))
                if (Directory.Exists(folder))
                    return GetDiskFreeSpaceEx(folder, out var available, out _, out _) ? checked((long)available) : null;
            return null;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException
            or NotSupportedException or OverflowException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(
        string directory, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);
}
