using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PodWin.Core;

namespace PodWin.McpServer;

// Task 4 may disclose this ephemeral endpoint after specific UI enablement.
// The explicitly configured App executable is the client's identity trust root.
public sealed record AppMcpEndpoint(string PipeName, string AppExecutable)
{
    public int AppProcessId => ParsePipeName(PipeName).ProcessId;
    internal RuntimeChannel Channel => ParsePipeName(PipeName).Channel;
    internal string UserFingerprint => ParsePipeName(PipeName).UserFingerprint;

    private static PipeEndpointParts ParsePipeName(string pipeName)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipeName);
        var parts = pipeName.Split('.');
        if (parts.Length != 6 || parts[0] != "PodWin" || parts[1] != "AgentMcp")
            throw new ArgumentException("Invalid App endpoint.");
        var channel = parts[2] switch
        {
            "Direct" => RuntimeChannel.Direct,
            "Store" => RuntimeChannel.Store,
            _ => throw new ArgumentException("Invalid App endpoint.")
        };
        var userFingerprint = parts[3];
        if (userFingerprint.Length != 64 ||
            userFingerprint.Any(character => character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) ||
            !int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0 ||
            parts[4] != pid.ToString(CultureInfo.InvariantCulture) ||
            !Guid.TryParseExact(parts[5], "N", out var nonce) || nonce == Guid.Empty ||
            parts[5] != nonce.ToString("N"))
            throw new ArgumentException("Invalid App endpoint.");
        return new(channel, userFingerprint, pid);
    }

    public void Validate()
    {
        _ = AppProcessId;
        if (!Path.IsPathFullyQualified(AppExecutable) ||
            !string.Equals(Path.GetFileName(AppExecutable), "PodWin.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid App identity.");
    }

    internal void ValidateFor(RuntimeChannel channel, string userFingerprint)
    {
        Validate();
        if (Channel != channel)
            throw new McpChannelMismatchException();
        if (!string.Equals(UserFingerprint, userFingerprint, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("MCP App endpoint context refused.");
    }

    private readonly record struct PipeEndpointParts(RuntimeChannel Channel, string UserFingerprint, int ProcessId);
}

[SupportedOSPlatform("windows")]
public static class NamedPipeMcpTransport
{
    public static AppMcpEndpoint IssueEndpoint() => IssueEndpointCore(
        CurrentChannel(),
        Environment.ProcessPath ?? throw new SandboxCapabilityUnavailableException("App identity unavailable."));

    internal static AppMcpEndpoint IssueEndpoint(RuntimeChannel channel, string appExecutable)
    {
        var endpoint = IssueEndpointCore(channel, appExecutable);
        endpoint.Validate();
        return endpoint;
    }

    private static AppMcpEndpoint IssueEndpointCore(RuntimeChannel channel, string appExecutable)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new SandboxCapabilityUnavailableException("App identity unavailable.");
        return CreateEndpoint(channel, Fingerprint(user.Value), Environment.ProcessId, Guid.NewGuid(), appExecutable);
    }

    internal static AppMcpEndpoint CreateEndpoint(
        RuntimeChannel channel, string userFingerprint, int processId, Guid nonce, string appExecutable)
    {
        var channelName = channel switch
        {
            RuntimeChannel.Direct => "Direct",
            RuntimeChannel.Store => "Store",
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
        var pipeName = $"PodWin.AgentMcp.{channelName}.{userFingerprint}.{processId.ToString(CultureInfo.InvariantCulture)}.{nonce:N}";
        return new(pipeName, appExecutable);
    }

    public static NamedPipeServerStream CreateListener(AppMcpEndpoint endpoint)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new SandboxCapabilityUnavailableException("App identity unavailable.");
        var owner = identity.Owner ?? throw new SandboxCapabilityUnavailableException("App owner identity unavailable.");
        endpoint.ValidateFor(CurrentChannel(), Fingerprint(user.Value));
        if (endpoint.AppProcessId != Environment.ProcessId)
            throw new ArgumentException("Endpoint belongs to another process.", nameof(endpoint));
        var descriptor = ListenerSecurityDescriptor(owner, user);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = pinned.AddrOfPinnedObject()
            };
            // PIPE_REJECT_REMOTE_CLIENTS is a pipe-mode bit, NOT a PipeOptions bit.
            // FIRST_PIPE_INSTANCE rejects a squatter instead of joining its pipe.
            var handle = CreateNamedPipeW(@"\\.\pipe\" + endpoint.PipeName,
                0x00000003 | 0x40000000 | 0x00080000, 0x00000008, 1, 65536, 65536, 0, ref attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error, "Local MCP listener unavailable.");
            }
            try { return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally { pinned.Free(); }
    }

    internal static RawSecurityDescriptor ListenerSecurityDescriptor(SecurityIdentifier owner, SecurityIdentifier user)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(user);
        // CurrentUserOnly clients compare the pipe owner with the token's default
        // owner, while the protected DACL grants access only to the user SID.
        return new RawSecurityDescriptor($"O:{owner.Value}G:{owner.Value}D:P(A;;GA;;;{user.Value})");
    }

    public static void ValidateClient(NamedPipeServerStream pipe) => DemandPeer(pipe.SafePipeHandle, true, null);

    public static void ValidateEndpoint(AppMcpEndpoint endpoint)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User ?? throw new SandboxCapabilityUnavailableException("App identity unavailable.");
        endpoint.ValidateFor(CurrentChannel(), Fingerprint(sid.Value));
    }

    public static async Task<NamedPipeClientStream> ConnectAsync(AppMcpEndpoint endpoint, CancellationToken token)
    {
        ValidateEndpoint(endpoint);
        var pipe = new NamedPipeClientStream(".", endpoint.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Anonymous);
        try
        {
            await pipe.ConnectAsync(3000, token).ConfigureAwait(false);
            // No MCP byte is sent until the actual server PID, image, account and
            // elevation match. The nonce is not treated as consent.
            DemandPeer(pipe.SafePipeHandle, false, endpoint);
            return pipe;
        }
        catch { await pipe.DisposeAsync().ConfigureAwait(false); throw; }
    }

    internal static RuntimeChannel CurrentChannel()
    {
        uint length = 0;
        var result = GetCurrentPackageFamilyName(ref length, IntPtr.Zero);
        if (result == 122 && length > 1)
        {
            var buffer = Marshal.AllocHGlobal(checked((int)length * sizeof(char)));
            try
            {
                result = GetCurrentPackageFamilyName(ref length, buffer);
                return ChannelFromPackageIdentity(result, Marshal.PtrToStringUni(buffer));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return ChannelFromPackageIdentity(result, null);
    }

    internal static RuntimeChannel ChannelFromPackageIdentity(int result, string? packageFamilyName)
    {
        if (result == 15700)
            return RuntimeChannel.Direct;
        if (result == 0)
        {
            if (string.Equals(packageFamilyName, StoreMcpIdentity.PackageFamilyName, StringComparison.Ordinal))
                return RuntimeChannel.Store;
            throw new UnauthorizedAccessException("MCP package identity does not belong to PodWin.");
        }
        throw new Win32Exception(result, "Windows could not determine the MCP distribution channel.");
    }

    private static string Fingerprint(string userSid) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userSid))).ToLowerInvariant();

    internal static McpPeerMatchReason PeerMatches(
        McpPeerIdentity expected, McpPeerIdentity actual)
    {
        if (expected.UserSid is null ||
            !string.Equals(expected.UserSid, actual.UserSid, StringComparison.Ordinal))
            return McpPeerMatchReason.UserMismatch;
        if (expected.Elevation != actual.Elevation)
            return McpPeerMatchReason.ElevationMismatch;
        if ((expected.AppProcessId is not null || expected.AppExecutable is not null) &&
            (expected.AppProcessId != actual.AppProcessId ||
             !string.Equals(expected.AppExecutable, actual.AppExecutable, StringComparison.OrdinalIgnoreCase)))
            return McpPeerMatchReason.AppIdentityMismatch;
        return McpPeerMatchReason.Match;
    }

    private static void DemandPeer(SafePipeHandle pipe, bool server, AppMcpEndpoint? endpoint)
    {
        var found = server ? GetNamedPipeClientProcessId(pipe, out var pid) : GetNamedPipeServerProcessId(pipe, out pid);
        if (!found)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "MCP peer identity unavailable.");
        using var peer = Process.GetProcessById(checked((int)pid));
        using var current = Process.GetCurrentProcess();
        using var peerToken = OpenToken(peer);
        using var ownToken = OpenToken(current);
        using var peerIdentity = new WindowsIdentity(peerToken.DangerousGetHandle());
        using var ownIdentity = new WindowsIdentity(ownToken.DangerousGetHandle());
        var expected = McpPeerIdentity.Expected(
            ownIdentity.User?.Value,
            Elevation(ownToken),
            endpoint?.AppProcessId,
            endpoint is null ? null : Path.GetFullPath(endpoint.AppExecutable));
        var actual = McpPeerIdentity.FromClient(
            endpoint is null ? null : peer.Id,
            peerIdentity.User?.Value,
            Elevation(peerToken),
            endpoint is null ? null : peer.MainModule?.FileName);
        var match = PeerMatches(expected, actual);
        if (match != McpPeerMatchReason.Match)
            throw new McpPeerMismatchException(match);
    }

    private static SafeAccessTokenHandle OpenToken(Process process)
    {
        if (!OpenProcessToken(process.SafeHandle, 0x0008, out var token))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "MCP peer token unavailable.");
        return token;
    }

    private static int Elevation(SafeAccessTokenHandle token)
    {
        if (!GetTokenInformation(token, 20, out var elevation, sizeof(int), out _))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "MCP peer elevation unavailable.");
        return elevation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int InheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint openMode, uint pipeMode,
        uint maxInstances, uint outputBufferSize, uint inputBufferSize, uint defaultTimeout, ref SecurityAttributes attributes);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass,
        out int information, int informationLength, out int returnLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, IntPtr packageFamilyName);
}

internal enum McpPeerMatchReason
{
    Match,
    UserMismatch,
    ElevationMismatch,
    AppIdentityMismatch
}

internal readonly record struct McpPeerIdentity(
    string? UserSid, int Elevation, int? AppProcessId = null, string? AppExecutable = null)
{
    internal static McpPeerIdentity Expected(
        string? currentUserSid, int currentElevation, int? configuredAppProcessId, string? configuredAppImage) =>
        new(currentUserSid, currentElevation, configuredAppProcessId, configuredAppImage);

    internal static McpPeerIdentity FromClient(
        int? clientProcessId, string? clientUserSid, int clientElevation, string? clientImage) =>
        new(clientUserSid, clientElevation, clientProcessId, clientImage);
}

internal sealed class McpPeerMismatchException : UnauthorizedAccessException
{
    internal McpPeerMismatchException(McpPeerMatchReason reason)
        : this(reason, "MCP peer identity refused.")
    {
    }

    internal McpPeerMismatchException(McpPeerMatchReason reason, string message)
        : base(message)
    {
        if (reason == McpPeerMatchReason.Match)
            throw new ArgumentOutOfRangeException(nameof(reason));
        Reason = reason;
    }

    internal McpPeerMatchReason Reason { get; }
}

internal sealed class McpChannelMismatchException : UnauthorizedAccessException
{
    public McpChannelMismatchException() : base("MCP App endpoint distribution channel does not match this sidecar.")
    {
    }
}
