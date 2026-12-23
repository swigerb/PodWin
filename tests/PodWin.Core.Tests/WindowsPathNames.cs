using System.Runtime.InteropServices;

namespace PodWin.Core.Tests;

// The same folder in the other forms that Windows knows, from other functions than the one under test, so that a test can
// state what the answer should be without asking the code that it tests.
internal static class WindowsPathNames
{
    /// <summary>The long names and the letter case of the disk, which the path of a handle also gives.</summary>
    public static string LongPath(string path) => Rewrite(@"\\?\" + path, GetLongPathNameW)[4..];

    /// <summary>The 8.3 names of the volume, such as <c>PODWIN~1</c>. A volume that makes none gives the long names back.</summary>
    public static string ShortPath(string path) => Rewrite(@"\\?\" + path, GetShortPathNameW)[4..];

    /// <summary>
    /// A volume that makes no short names has nothing to show for a fault that depends on them, so the test says so and stops.
    /// xUnit 2.9 has no runtime skip.
    /// </summary>
    public static bool TryShortPath(string path, out string shortPath)
    {
        shortPath = ShortPath(path);
        if (!string.Equals(Path.GetFileName(shortPath), Path.GetFileName(LongPath(path)), StringComparison.OrdinalIgnoreCase))
            return true;

        Console.WriteLine("SKIPPED short name fixture: the volume of the temp folder makes no short names.");
        return false;
    }

    private static string Rewrite(string path, Func<string, char[], uint, uint> call)
    {
        var buffer = new char[1024];
        var length = call(path, buffer, (uint)buffer.Length);
        if (length > buffer.Length)
        {
            buffer = new char[length + 1];
            length = call(path, buffer, (uint)buffer.Length);
        }

        Assert.True(length > 0, "Windows could not convert the path " + path);
        return new string(buffer, 0, (int)length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetLongPathNameW(string path, [Out] char[] buffer, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetShortPathNameW(string path, [Out] char[] buffer, uint size);
}
