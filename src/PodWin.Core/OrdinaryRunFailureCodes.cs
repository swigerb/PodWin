using System.Globalization;

namespace PodWin.Core;

/// <summary>
/// What a numeric error of WSLc means for one step of a Run. Only the number is read, never the text of WSLc, which can repeat a path
/// or a value. A number that isn't listed stays <see cref="OrdinaryContainerRunFailure.Unclassified"/>.
/// </summary>
public static class OrdinaryRunFailureCodes
{
    /// <summary>WSLc gave no number that PodWin can read. No number is shown or logged for it, and none is made up.</summary>
    public const int NoCode = 0;

    /// <summary>The number that Windows calls "unspecified error". WSLc gives it for most failures of the engine.</summary>
    public const int Unspecified = unchecked((int)0x80004005);

    private const uint alreadyExists = 0x800700B7;
    private const uint addressInUse = 0x80072740;
    private const uint imageNotFound = 0x80040601;

    // WSLc stopped waiting for the create, gave it up or lost its engine on the way. The engine can still have finished it.
    private const uint timeout = 0x800705B4;
    private const uint aborted = 0x80004004;
    private const uint pipeNotConnected = 0x800700E9;
    private const uint engineTimeout = 0x80370109;

    // The connection to WSLc broke while a call was on its way, so nobody knows whether WSLc carried it out.
    private const uint rpcServerUnavailable = 0x800706BA;
    private const uint rpcCallFailed = 0x800706BE;
    private const uint rpcServerDied = 0x80010007;
    private const uint rpcDisconnected = 0x80010108;

    // The code names that the WSLc command line prints, with their numbers from wslcsdk.h and winerror.h.
    private static readonly Dictionary<string, uint> names = new(StringComparer.Ordinal)
    {
        ["E_FAIL"] = unchecked((uint)Unspecified),
        ["E_UNEXPECTED"] = 0x8000FFFF,
        ["E_ABORT"] = aborted,
        ["E_OUTOFMEMORY"] = 0x8007000E,
        ["ERROR_ALREADY_EXISTS"] = alreadyExists,
        ["ERROR_PATH_NOT_FOUND"] = 0x80070003,
        ["ERROR_DISK_FULL"] = 0x80070070,
        ["ERROR_NOT_FOUND"] = 0x80070490,
        ["ERROR_PIPE_NOT_CONNECTED"] = pipeNotConnected,
        ["HCS_E_CONNECTION_TIMEOUT"] = engineTimeout,
        ["ERROR_INVALID_STATE"] = 0x8007139F,
        ["ERROR_TIMEOUT"] = timeout,
        ["E_ACCESSDENIED"] = 0x80070005,
        ["E_INVALIDARG"] = 0x80070057,
        ["WSAEADDRINUSE"] = addressInUse,
        ["RPC_S_SERVER_UNAVAILABLE"] = rpcServerUnavailable,
        ["RPC_S_CALL_FAILED"] = rpcCallFailed,
        ["RPC_E_DISCONNECTED"] = rpcDisconnected,
        ["WSLC_E_IMAGE_NOT_FOUND"] = imageNotFound,
        ["WSLC_E_VOLUME_NOT_FOUND"] = 0x80040604,
        ["WSLC_E_NETWORK_NOT_FOUND"] = 0x80040609,
        ["WSLC_E_CONTAINER_DISABLED"] = 0x8004060C,
        ["WSLC_E_REGISTRY_BLOCKED_BY_POLICY"] = 0x8004060D,
        ["WSLC_E_VOLUME_NOT_AVAILABLE"] = 0x8004060E,
        ["WSLC_E_SESSION_NOT_FOUND"] = 0x8004060F,
        ["WSLC_E_VM_NOT_RUNNING"] = 0x80040610
    };

    /// <summary>WSLc was asked to create the container.</summary>
    public static OrdinaryContainerRunFailure OnCreate(int hresult) => unchecked((uint)hresult) switch
    {
        alreadyExists => OrdinaryContainerRunFailure.NameConflict,
        imageNotFound => OrdinaryContainerRunFailure.ImageMissing,
        _ => OnAnyStep(hresult)
    };

    /// <summary>The container exists and WSLc was asked to open or start it. A name that is taken can't be the reason any more.</summary>
    public static OrdinaryContainerRunFailure OnStart(int hresult) => OnAnyStep(hresult);

    /// <summary>Whether a create that ended with this number may still have made, or may still make, a container.</summary>
    public static bool LeavesCreateUnknown(int hresult) =>
        unchecked((uint)hresult) is timeout or aborted or pipeNotConnected or engineTimeout ||
        OnAnyStep(hresult) == OrdinaryContainerRunFailure.SessionLost;

    /// <summary>
    /// The number of a code that the command line printed. WSLc prints the name of a code that it knows, and <c>0x</c> with the
    /// number of any other. Only a listed name or the number of an error counts, so that nothing else from the output, which can
    /// repeat what a person typed, is ever kept. Anything else is <see cref="NoCode"/>.
    /// </summary>
    public static int FromPrinted(string? code)
    {
        if (code is null)
            return NoCode;
        if (names.TryGetValue(code, out var known))
            return unchecked((int)known);
        // An error has its highest bit set, so its number always has eight digits.
        return code.Length == 10 && code.StartsWith("0x", StringComparison.Ordinal) &&
            uint.TryParse(code.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number) &&
            number >= 0x80000000
                ? unchecked((int)number)
                : NoCode;
    }

    private static OrdinaryContainerRunFailure OnAnyStep(int hresult) => unchecked((uint)hresult) switch
    {
        addressInUse => OrdinaryContainerRunFailure.PortConflict,
        rpcServerUnavailable or rpcCallFailed or rpcServerDied or rpcDisconnected => OrdinaryContainerRunFailure.SessionLost,
        _ => OrdinaryContainerRunFailure.Unclassified
    };
}
