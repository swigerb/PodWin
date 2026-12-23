using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PodWin.Core.ContainerCopy;

/// <summary>The limits of a copy from a container. A container can send as much as it likes, so every one of them is checked.</summary>
public sealed record ContainerCopyLimits
{
    public const int DefaultMaxEntries = 100_000;
    public const long DefaultMinFreeBytes = 1L << 30;
    public const long DefaultMaxBytes = 1L << 30;

    /// <summary>Files and folders together. The entry after this many refuses the whole copy.</summary>
    public int MaxEntries { get; init; } = DefaultMaxEntries;

    /// <summary>The most that the person allowed. It counts the bytes of all files.</summary>
    public long MaxBytes { get; init; } = DefaultMaxBytes;

    /// <summary>PodWin keeps at least this much free on the target drive.</summary>
    public long MinFreeBytes { get; init; } = DefaultMinFreeBytes;

    /// <summary>The longest full path of a copied file or folder. Windows tools stop working above this.</summary>
    public int MaxPathLength { get; init; } = 259;

    public int MaxComponentLength { get; init; } = 255;

    public int MaxNameBytes { get; init; } = 4096;

    /// <summary>The largest block of extended header records that PodWin reads for one entry.</summary>
    public int MaxExtendedHeaderBytes { get; init; } = 256 * 1024;

    /// <summary>A TAR ends with zero blocks, and writers pad it. This much padding is accepted, no more.</summary>
    public int MaxTrailingZeroBytes { get; init; } = 1024 * 1024;
}

/// <param name="Bytes">What has been written so far.</param>
/// <param name="Files">The files that have been written or started.</param>
/// <param name="TotalBytes">The total, when it is known. A copy from a container never knows it.</param>
public sealed record ContainerCopyProgress(long Bytes, int Files, long? TotalBytes = null);

/// <summary>
/// What a copy asks of the disk. The defaults are the real disk. A test or the native smoke fakes replace one at a time,
/// for example to run out of space or to fail the cleanup.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerCopyDisk
{
    public static ContainerCopyDisk Real { get; } = new();

    /// <summary>The bytes that the current user can still write on the drive of this path.</summary>
    public Func<string, long> FreeBytes { get; init; } = ReadFreeBytes;

    /// <summary>Creates a new file and fails when the name exists. It never opens or follows an existing one.</summary>
    public Func<string, Stream> CreateFile { get; init; } = CreateNewFile;

    /// <summary>Removes a folder with everything in it. A link inside it is removed, not followed.</summary>
    public Action<string> DeleteFolder { get; init; } = DeleteTree;

    private static long ReadFreeBytes(string path)
    {
        if (!GetDiskFreeSpaceExW(path, out var available, out _, out _))
            throw new IOException("The free space could not be read.", Marshal.GetHRForLastWin32Error());
        return available > long.MaxValue ? long.MaxValue : (long)available;
    }

    private static FileStream CreateNewFile(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81_920, FileOptions.Asynchronous);

    private static void DeleteTree(string path) => Directory.Delete(path, recursive: true);

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(
        string directory, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);
}
