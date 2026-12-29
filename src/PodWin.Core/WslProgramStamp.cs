using System.Diagnostics;

namespace PodWin.Core;

/// <summary>What tells one installed WSL program file from another.</summary>
public sealed record WslProgramStamp(string Path, string? Version, long Length, DateTime CreatedUtc, DateTime ModifiedUtc)
{
    /// <summary>Reads the stamp, or returns null when the file is missing or can't be read.</summary>
    public static WslProgramStamp? Read(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return new(path, FileVersionInfo.GetVersionInfo(path).FileVersion, file.Length, file.CreationTimeUtc, file.LastWriteTimeUtc);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
