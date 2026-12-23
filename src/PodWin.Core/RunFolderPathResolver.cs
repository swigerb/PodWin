using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core;

/// <summary>
/// Asks Windows where a folder really is. It opens the folder with no access to its content, only to ask for its attributes,
/// shares it with everyone so that it never blocks another program, and reads the final path of that handle. Windows then
/// names the folder itself: the long name instead of a short one, the letter case of the disk, and the drive that really holds
/// it, whatever short name or substituted drive the path used. Nothing in the folder is read, created or changed.
/// </summary>
public sealed class WindowsRunFolderPathResolver : IRunFolderPathResolver
{
    private const uint fileReadAttributes = 0x80;
    private const uint fileFlagBackupSemantics = 0x02000000;
    private const int firstBufferLength = 260;
    private const int largestPathLength = 32768;

    public string? Resolve(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.Length < 3 || !char.IsAsciiLetter(folder[0]) || folder[1] != ':' || folder[2] != '\\')
            return null;

        try
        {
            // The prefix lets a path beyond the classic limit through. The path has no dot segment and no slash: the
            // caller has checked its syntax.
            using var handle = CreateFileW(
                @"\\?\" + folder, fileReadAttributes, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open,
                fileFlagBackupSemantics, IntPtr.Zero);
            if (handle.IsInvalid)
                return null;

            var buffer = new char[firstBufferLength];
            while (true)
            {
                // The result is the length that was written, or, when the buffer is too small, the length that is needed.
                var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
                if (length == 0 || length > largestPathLength)
                    return null;
                if (length < buffer.Length)
                    return new string(buffer, 0, (int)length);
                buffer = new char[length + 1];
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path,
        uint access,
        FileShare share,
        IntPtr security,
        FileMode disposition,
        uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle handle,
        [Out] char[] buffer,
        uint length,
        uint flags);
}
