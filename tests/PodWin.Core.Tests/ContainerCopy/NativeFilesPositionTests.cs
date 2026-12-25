using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// The position of a file that a copy into a container watches: how much of the TAR WSLc has taken. WSLc and PodWin hold
/// duplicates of one handle, so they share the file object and its position.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NativeFilesPositionTests : IDisposable
{
    private readonly CopyTestFolder folder = new();

    public void Dispose() => folder.Dispose();

    private SafeFileHandle OpenFile(int length = 100_000)
    {
        var path = folder.Combine("data.bin");
        File.WriteAllBytes(path, new byte[length]);
        return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    [Fact]
    public void ThePositionStartsAtZeroAndFollowsTheReadsOfADuplicateOfTheHandle()
    {
        using var handle = OpenFile();
        using var duplicate = Duplicate(handle);

        Assert.Equal(0, NativeFiles.Position(handle));

        // WSLc reads with explicit offsets, and a synchronous handle takes the end of each read as its position.
        Assert.Equal(1000, RandomAccess.Read(duplicate, new byte[1000], 5000));
        Assert.Equal(6000, NativeFiles.Position(handle));
        Assert.Equal(2000, RandomAccess.Read(duplicate, new byte[2000], 6000));
        Assert.Equal(8000, NativeFiles.Position(handle));
    }

    [Fact]
    public void ReadingThePositionNeverMovesIt()
    {
        using var handle = OpenFile();
        RandomAccess.Read(handle, new byte[777], 0);

        var seen = Enumerable.Range(0, 1000).Select(_ => NativeFiles.Position(handle)).Distinct().ToArray();

        Assert.Equal([777L], seen);
    }

    [Fact]
    public void AHandleThatWindowsRefusesIsAnIoExceptionThatCarriesTheWin32Error()
    {
        // A number that no handle of this process has.
        using var handle = new SafeFileHandle(new IntPtr(0x0FFFFFF0), ownsHandle: false);

        var exception = Assert.Throws<IOException>(() => NativeFiles.Position(handle));

        Assert.Equal(unchecked((int)0x80070006), exception.HResult);
    }

    private static SafeFileHandle Duplicate(SafeFileHandle handle)
    {
        var process = GetCurrentProcess();
        if (!DuplicateHandle(process, handle.DangerousGetHandle(), process, out var duplicate, 0, false, 2))
            throw new IOException("The handle could not be duplicated.", Marshal.GetHRForLastWin32Error());
        return new SafeFileHandle(duplicate, ownsHandle: true);
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(
        IntPtr sourceProcess, IntPtr source, IntPtr targetProcess, out IntPtr target, uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);
}
