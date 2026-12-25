using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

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

    /// <summary>The longest name of one entry, in the bytes of its UTF-8 form. It is checked before the name is decoded.</summary>
    public int MaxNameBytes { get; init; } = 4096;

    /// <summary>The largest block of extended header records that PodWin reads for one entry.</summary>
    public int MaxExtendedHeaderBytes { get; init; } = 256 * 1024;

    /// <summary>A TAR ends with zero blocks, and writers pad it. This much padding is accepted, no more.</summary>
    public int MaxTrailingZeroBytes { get; init; } = 1024 * 1024;
}

/// <param name="Bytes">What has been written so far.</param>
/// <param name="Files">The files that have been written or started.</param>
/// <param name="TotalBytes">The total, when it is known. A copy from a container never knows it.</param>
/// <param name="Preparing">
/// True while PodWin packs the files of a copy into a container into its temporary file. The bytes that WSLc has taken of
/// that file, which is the second part of the copy, are reported without it.
/// </param>
public sealed record ContainerCopyProgress(long Bytes, int Files, long? TotalBytes = null, bool Preparing = false);

/// <summary>
/// What a copy asks of the disk. The defaults are the real disk. A test or the native smoke fakes replace one at a time,
/// for example to run out of space or to hold the staging folder like another program would.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerCopyDisk
{
    public static ContainerCopyDisk Real { get; } = new();

    /// <summary>The bytes that the current user can still write on the drive of this path.</summary>
    public Func<string, long> FreeBytes { get; init; } = ReadFreeBytes;

    /// <summary>
    /// The stream that PodWin writes a new file through. The file is already created, checked and open: the default
    /// stream writes to its handle, and a test makes one that fails like a full disk.
    /// </summary>
    internal Func<SafeFileHandle, Stream> OpenWriter { get; init; } = OpenWriterOn;

    /// <summary>
    /// The stream that the temporary file of a copy into a container is written through, given the open file. PodWin keeps
    /// the file open after the TAR is written, so this stream is only flushed and never closed. A test makes one that fails
    /// like a full disk.
    /// </summary>
    internal Func<Stream, Stream> OpenArchiveWriter { get; init; } = static file => file;

    /// <summary>
    /// Runs before each attempt to remove a staging folder, with its place. An exception of the disk thrown here holds
    /// the folder like another program would, so that the attempt fails.
    /// </summary>
    public Action<string> BeforeRemoveFolder { get; init; } = static _ => { };

    /// <summary>Asks Windows whether a folder is there, by its full place. Only "not found" is an answer that it is gone.</summary>
    internal Func<string, FolderPresence> ProbeFolder { get; init; } = NativeFiles.Probe;

    /// <summary>
    /// Says whether the drive of the chosen folder, by the path of that folder, can keep the mark of the web. Null asks
    /// the drive. A native smoke run answers for the folders of its scenario.
    /// </summary>
    public Func<string, bool>? CanMarkFilesIn { get; init; }

    /// <summary>Writes the mark into a new file, by its handle and its full place. False when that failed, and PodWin tries again.</summary>
    internal Func<SafeFileHandle, string, bool> WriteMark { get; init; } = MarkOfTheWeb.TryApply;

    /// <summary>True when files that are saved in the chosen folder get the mark of the web.</summary>
    internal bool CanMark(PinnedFolder chosen, string chosenText) =>
        CanMarkFilesIn is { } answer ? answer(chosenText) : chosen.SupportsNamedStreams;

    /// <summary>
    /// Resets the access list of the item that was moved into place, by its full path and whether it is a folder, so that
    /// it inherits from the folder it landed in. False when that failed.
    /// </summary>
    internal Func<string, bool, bool> RestoreAccess { get; init; } = InheritedAccess.TryRestore;

    /// <summary>True when the drive of the chosen folder keeps access lists. A drive that does not has nothing to reset.</summary>
    internal Func<PinnedFolder, bool> KeepsAccessLists { get; init; } = static folder => folder.SupportsAccessLists;

    private static long ReadFreeBytes(string path)
    {
        if (!GetDiskFreeSpaceExW(path, out var available, out _, out _))
            throw new IOException("The free space could not be read.", Marshal.GetHRForLastWin32Error());
        return available > long.MaxValue ? long.MaxValue : (long)available;
    }

    private static FileStream OpenWriterOn(SafeFileHandle handle) => new(handle, FileAccess.Write, 81_920, isAsync: true);

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(
        string directory, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);
}
