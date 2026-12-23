using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// Changes folders the way another program that writes in the same place could, with real folders, junctions and files
/// in a folder of the test.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class FolderSwap
{
    /// <summary>The folder goes and a junction to <paramref name="target"/> takes its name.</summary>
    public static void ReplaceWithJunction(string folder, string target)
    {
        Directory.Delete(folder);
        PrivateSessionStorageTests.CreateJunction(folder, target);
    }

    /// <summary>
    /// An empty folder becomes a junction where it stands, through a handle that asks for no more than the right to write
    /// attributes. No share mode stops that, even for a folder that someone holds open.
    /// </summary>
    public static void ConvertToJunctionInPlace(string folder, string target)
    {
        using var handle = CreateFile(folder, 0x100, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        PrivateSessionStorageTests.SetJunction(handle, target);
    }

    public static string StagingOf(CopyTestFolder folder) =>
        Directory.GetDirectories(folder.Target, StagingFolder.NamePrefix + "*").Single();

    /// <summary>
    /// Gives a file or folder a reparse tag, as a sync provider does. The tag is a Microsoft tag that is not a name
    /// surrogate, so no filter driver of this PC needs to know it for the item to be opened as itself.
    /// </summary>
    public static void SetReparseTag(string path, uint tag)
    {
        using var handle = CreateFile(path, 0x40000000, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        Assert.False(handle.IsInvalid, $"The test could not open {path}: {Marshal.GetLastWin32Error()}");
        var data = new byte[12];
        BitConverter.GetBytes(tag).CopyTo(data, 0);
        BitConverter.GetBytes((ushort)4).CopyTo(data, 4);
        Assert.True(DeviceIoControl(handle, 0x900A4, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero),
            $"The test could not set the reparse tag: {Marshal.GetLastWin32Error()}");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle handle, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned,
        IntPtr overlapped);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(
        string path, uint access, uint share, IntPtr attributes, uint disposition, uint flags, IntPtr template);
}
