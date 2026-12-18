using System.Runtime.InteropServices;
using System.Diagnostics;

namespace PodWin.Core.Tests;

public sealed class FileContentionDiagnostics
{
    private static readonly int[] probeMilliseconds = [0, 50, 250, 1000];

    [Fact]
    public void RestartManagerProcessInfoMatchesNativeLayout()
    {
        Assert.Equal(12, Marshal.SizeOf<RM_UNIQUE_PROCESS>());
        AssertFieldOffset<RM_UNIQUE_PROCESS>("dwProcessId", 0);
        AssertFieldOffset<RM_UNIQUE_PROCESS>("ProcessStartTime", 4);

        Assert.Equal(668, Marshal.SizeOf<RM_PROCESS_INFO>());
        AssertFieldOffset<RM_PROCESS_INFO>("Process", 0);
        AssertFieldOffset<RM_PROCESS_INFO>("strAppName", 12);
        AssertFieldOffset<RM_PROCESS_INFO>("strServiceShortName", 524);
        AssertFieldOffset<RM_PROCESS_INFO>("ApplicationType", 652);
        AssertFieldOffset<RM_PROCESS_INFO>("AppStatus", 656);
        AssertFieldOffset<RM_PROCESS_INFO>("TSSessionId", 660);
        AssertFieldOffset<RM_PROCESS_INFO>("bRestartable", 664);
    }

    [Fact]
    public void LaterRestartManagerOwnerReportsItsOwnProcessId()
    {
        var first = (uint)Environment.ProcessId;
        var later = uint.MaxValue;

        var owners = FormatOwnerIds([first, later]);

        Assert.Contains($"{first}:", owners, StringComparison.Ordinal);
        Assert.Contains($"{later}:unknown", owners, StringComparison.Ordinal);
    }

    [Fact]
    public void HeldFileRenameFailureNamesTheCurrentProcessAndHResult()
    {
        var root = Path.Combine(Path.GetTempPath(), "podwin-rename-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "held.bin");
        File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
        var destination = root + "-moved";
        try
        {
            using var holder = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var failure = Assert.Throws<IOException>(() => Directory.Move(root, destination));
            var detail = Enrich(failure, root);

            Assert.Contains($"ProcessId={Environment.ProcessId}", detail, StringComparison.Ordinal);
            Assert.Contains($"HResult=0x{failure.HResult & 0xffffffff:X8}", detail, StringComparison.Ordinal);
            Assert.True(detail.Contains($"RestartManagerOwners={Environment.ProcessId}:", StringComparison.Ordinal), detail);
            Assert.DoesNotContain("RestartManagerOwners=none", detail, StringComparison.Ordinal);
            Assert.Contains(
                $"Probe0ms=blocked:0x{failure.HResult & 0xffffffff:X8}",
                detail,
                StringComparison.Ordinal);
            Assert.Contains("Probe50ms=", detail, StringComparison.Ordinal);
            Assert.Contains("Probe250ms=", detail, StringComparison.Ordinal);
            Assert.Contains("Probe1000ms=", detail, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
            if (Directory.Exists(destination))
                Directory.Delete(destination, true);
        }
    }

    internal static string Enrich(IOException failure, string root)
    {
        var hResult = $"HResult=0x{failure.HResult & 0xffffffff:X8}";
        var owners = CaptureOwners(root);
        var probes = string.Join(",", probeMilliseconds.Select(milliseconds =>
        {
            if (milliseconds != 0)
                Thread.Sleep(milliseconds);
            var destination = root + "-probe-" + milliseconds;
            try
            {
                Directory.Move(root, destination);
                Directory.Move(destination, root);
                return $"Probe{milliseconds}ms=cleared";
            }
            catch (IOException probe)
            {
                return $"Probe{milliseconds}ms=blocked:0x{probe.HResult & 0xffffffff:X8}";
            }
        }));
        return $"RetainedStoreRenameContention; ProcessId={Environment.ProcessId}; {hResult}; RestartManagerOwners={owners}; {probes}";
    }

    private static string CaptureOwners(string root)
    {
        string[] paths;
        if (Directory.Exists(root))
        {
            try
            {
                paths = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToArray();
            }
            catch (IOException)
            {
                paths = [root];
            }
        }
        else
        {
            paths = [root];
        }
        uint session = 0;
        var sessionKey = Guid.NewGuid().ToString("N");
        var start = RmStartSession(out session, 0, sessionKey);
        if (start != 0)
            return $"rm-error:{start}";
        try
        {
            var resources = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (resources.Length == 0)
                return "none (directory handles are not reported by Restart Manager)";
            var register = RmRegisterResources(session, (uint)resources.Length, resources,
                0, null, 0, null);
            if (register != 0)
                return $"rm-error:{register}";
            uint needed = 0, count = 0, reasons = 0;
            var first = RmGetList(session, out needed, ref count, null, out reasons);
            if (first != 0 && first != 234)
                return $"rm-error:{first}";
            if (needed == 0)
                return "none (directory handles are not reported by Restart Manager)";
            count = needed;
            var processes = new RM_PROCESS_INFO[checked((int)count)];
            var second = RmGetList(session, out needed, ref count, processes, out reasons);
            if (second != 0)
                return $"rm-error:{second}";
            return FormatOwnerIds(
                processes.Take((int)count).Select(process => process.Process.dwProcessId));
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }

    internal static void MoveDirectoryWithContentionDetail(string source, string destination)
    {
        try
        {
            Directory.Move(source, destination);
        }
        catch (IOException ex)
        {
            throw new IOException(Enrich(ex, source), ex.HResult);
        }
    }

    private static string GetProcessName(uint processId)
    {
        try { return Process.GetProcessById((int)processId).ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        { return "unknown"; }
    }

    private static string FormatOwnerIds(IEnumerable<uint> processIds)
    {
        var owners = processIds
            .Select(processId => $"{processId}:{GetProcessName(processId)}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return owners.Length == 0
            ? "none (directory handles are not reported by Restart Manager)"
            : string.Join(",", owners);
    }

    private static void AssertFieldOffset<T>(string field, int expected) =>
        Assert.Equal(expected, Marshal.OffsetOf<T>(field).ToInt32());

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RmStartSession(out uint sessionHandle, int sessionFlags, string sessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint sessionHandle, uint resourceCount,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] resourceNames,
        uint exclusionCount, string[]? exclusions,
        uint applicationCount, string[]? applications);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmGetList(uint sessionHandle, out uint processInfoNeeded,
        ref uint processInfoCount, [In, Out] RM_PROCESS_INFO[]? processInfo, out uint rebootReasons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint sessionHandle);

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public uint dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public uint ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }
}
