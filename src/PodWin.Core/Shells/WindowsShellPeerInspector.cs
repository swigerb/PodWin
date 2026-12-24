using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.Shells;

/// <summary>
/// Reads a process through its handle: its account, elevation, package, program file and start time. It never
/// uses <c>Process.MainModule</c>, which reads memory that the other process can change.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsShellPeerInspector : IShellPeerInspector
{
    public ShellPeerIdentity InspectSelf()
    {
        using var peer = Open(Environment.ProcessId);
        return peer.Identity;
    }

    public IShellPeer Open(int processId)
    {
        if (processId <= 0)
            throw new ShellPeerException("The process ID is not valid.");
        var handle = ShellNative.OpenProcess(ShellNative.ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new ShellPeerException("The process could not be opened.", new Win32Exception(error));
        }
        try { return new Peer(handle, Snapshot(handle, processId)); }
        catch { handle.Dispose(); throw; }
    }

    private static ShellPeerIdentity Snapshot(SafeProcessHandle handle, int processId)
    {
        var image = QueryImagePath(handle);
        var package = QueryPackageFamily(handle);
        var (userSid, elevation) = QueryToken(handle);
        var running = IsRunning(handle);
        DateTimeOffset? started = ShellNative.GetProcessTimes(handle, out var creation, out _, out _, out _)
            ? creation.ToDateTimeOffset()
            : null;
        return new(processId, userSid, elevation, package, image, started, running);
    }

    // Limited query rights are enough, and they are the ones a standard process gets on an elevated one.
    private static bool IsRunning(SafeProcessHandle handle) =>
        ShellNative.GetExitCodeProcess(handle, out var exitCode) && exitCode == ShellNative.StillActive;

    private static string QueryImagePath(SafeProcessHandle handle)
    {
        for (uint capacity = 1024; capacity <= 32768; capacity *= 4)
        {
            var buffer = new char[capacity];
            var length = capacity;
            if (ShellNative.QueryFullProcessImageNameW(handle, 0, buffer, ref length))
                return new string(buffer, 0, (int)length);
            var error = Marshal.GetLastPInvokeError();
            if (error != ShellNative.ErrorInsufficientBuffer)
                throw new ShellPeerException("The program of the process could not be read.", new Win32Exception(error));
        }
        throw new ShellPeerException("The program path of the process is too long.");
    }

    private static string? QueryPackageFamily(SafeProcessHandle handle)
    {
        uint length = 0;
        var result = ShellNative.GetPackageFamilyName(handle, ref length, null);
        if (result == ShellNative.AppModelErrorNoPackage)
            return null;
        if (result != ShellNative.ErrorInsufficientBuffer || length < 2)
            throw new ShellPeerException("The package of the process could not be read.", new Win32Exception(result));
        var buffer = new char[length];
        result = ShellNative.GetPackageFamilyName(handle, ref length, buffer);
        if (result != 0)
            throw new ShellPeerException("The package of the process could not be read.", new Win32Exception(result));
        return new string(buffer, 0, (int)length - 1);
    }

    private static (string? UserSid, ShellElevation Elevation) QueryToken(SafeProcessHandle handle)
    {
        if (!ShellNative.OpenProcessToken(handle, ShellNative.TokenQuery, out var token))
        {
            var error = Marshal.GetLastPInvokeError();
            // A standard process cannot read the token of an elevated one, even of the same user.
            if (error == ShellNative.ErrorAccessDenied)
                return (null, ShellElevation.Unknown);
            throw new ShellPeerException("The account of the process could not be read.", new Win32Exception(error));
        }
        using (token)
        {
            if (!ShellNative.GetTokenInformation(
                    token, ShellNative.TokenElevationClass, out var elevated, sizeof(int), out _))
                throw new ShellPeerException(
                    "The elevation of the process could not be read.", new Win32Exception(Marshal.GetLastPInvokeError()));
            using var identity = new WindowsIdentity(token.DangerousGetHandle());
            return (identity.User?.Value, elevated != 0 ? ShellElevation.Elevated : ShellElevation.Standard);
        }
    }

    private sealed class Peer(SafeProcessHandle handle, ShellPeerIdentity identity) : IShellPeer
    {
        public ShellPeerIdentity Identity { get; } = identity;

        public bool IsStillRunning() => IsRunning(handle);

        public void Dispose() => handle.Dispose();
    }
}
