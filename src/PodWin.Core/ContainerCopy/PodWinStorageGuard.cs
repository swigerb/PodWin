using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// PodWin's own session and sandbox storage. A copy never reads from it and never writes into it: it holds the disks of
/// the sessions and the sandboxes, and files that no container needs. The check works on the real place of a path, so a
/// folder name that points into the storage by another spelling or through a link is found too.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PodWinStorageGuard
{
    private readonly string[] roots;

    public PodWinStorageGuard(IEnumerable<string> storageFolders)
    {
        ArgumentNullException.ThrowIfNull(storageFolders);
        roots = storageFolders
            .Where(folder => !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder))
            .Select(RealPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static PodWinStorageGuard None { get; } = new([]);

    /// <summary>True when the path is a storage folder, or lies inside one.</summary>
    public bool IsInside(string path) => roots.Any(root => IsAtOrBelow(RealPath(path), root));

    /// <summary>True when the folder is a storage folder, lies inside one, or holds one.</summary>
    public bool IsInsideOrHolds(string folder)
    {
        var real = RealPath(folder);
        return roots.Any(root => IsAtOrBelow(real, root) || IsAtOrBelow(root, real));
    }

    /// <summary>The place that the path really has: 8.3 names, folder links and drive substitutions are resolved.</summary>
    internal static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var existing = full;
        var tail = new Stack<string>();
        // A path that does not exist yet is resolved through its nearest folder that does.
        while (existing.Length > 0 && !Directory.Exists(existing) && !File.Exists(existing))
        {
            var parent = Path.GetDirectoryName(existing);
            if (parent is null)
                return Path.TrimEndingDirectorySeparator(full);
            tail.Push(Path.GetFileName(existing));
            existing = parent;
        }

        var resolved = FinalPath(existing) ?? existing;
        while (tail.Count > 0)
            resolved = Path.Combine(resolved, tail.Pop());
        return Path.TrimEndingDirectorySeparator(resolved);
    }

    private static bool IsAtOrBelow(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string? FinalPath(string path)
    {
        using var handle = CreateFileW(
            path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, buffer.Length, 0);
        if (length > buffer.Length)
        {
            buffer = new char[length];
            length = GetFinalPathNameByHandleW(handle, buffer, buffer.Length, 0);
        }
        if (length == 0 || length > buffer.Length)
            return null;

        var result = new string(buffer, 0, (int)length);
        if (result.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            return @"\\" + result[8..];
        return result.StartsWith(@"\\?\", StringComparison.Ordinal) ? result[4..] : result;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle handle, [Out] char[] path, int length, uint flags);
}
