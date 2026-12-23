namespace PodWin.Core;

/// <summary>How much room is left on the drive that holds a folder.</summary>
public static class StorageFreeSpace
{
    /// <summary>
    /// The free space in bytes of the drive that holds <paramref name="path"/>, or null when the drive can't be read.
    /// The folder itself doesn't have to exist. A network path has no drive letter, so it has no answer.
    /// </summary>
    public static long? Of(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException
            or NotSupportedException)
        {
            return null;
        }
    }
}
