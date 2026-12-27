namespace PodWin.Core;

/// <summary>
/// What a numeric error of WSLc means for one step of a Run. Only the number is read, never the text of WSLc, which can repeat a path
/// or a value. A number that isn't listed stays <see cref="OrdinaryContainerRunFailure.Unclassified"/>.
/// </summary>
public static class OrdinaryRunFailureCodes
{
    public const int Unspecified = unchecked((int)0x80004005);

    private const uint alreadyExists = 0x800700B7;
    private const uint addressInUse = 0x80072740;
    private const uint imageNotFound = 0x80040601;

    // The connection to WSLc broke while a call was on its way, so nobody knows whether WSLc carried it out.
    private const uint rpcServerUnavailable = 0x800706BA;
    private const uint rpcCallFailed = 0x800706BE;
    private const uint rpcServerDied = 0x80010007;
    private const uint rpcDisconnected = 0x80010108;

    // The code names that the WSLc command line prints, with their numbers from wslcsdk.h and winerror.h.
    private static readonly Dictionary<string, uint> names = new(StringComparer.Ordinal)
    {
        ["ERROR_ALREADY_EXISTS"] = alreadyExists,
        ["ERROR_PATH_NOT_FOUND"] = 0x80070003,
        ["E_ACCESSDENIED"] = 0x80070005,
        ["E_INVALIDARG"] = 0x80070057,
        ["WSAEADDRINUSE"] = addressInUse,
        ["RPC_S_SERVER_UNAVAILABLE"] = rpcServerUnavailable,
        ["RPC_S_CALL_FAILED"] = rpcCallFailed,
        ["WSLC_E_IMAGE_NOT_FOUND"] = imageNotFound,
        ["WSLC_E_VOLUME_NOT_FOUND"] = 0x80040604,
        ["WSLC_E_NETWORK_NOT_FOUND"] = 0x80040609,
        ["WSLC_E_SDK_UPDATE_NEEDED"] = 0x8004060B,
        ["WSLC_E_CONTAINER_DISABLED"] = 0x8004060C,
        ["WSLC_E_REGISTRY_BLOCKED_BY_POLICY"] = 0x8004060D,
        ["WSLC_E_VOLUME_NOT_AVAILABLE"] = 0x8004060E,
        ["WSLC_E_SESSION_NOT_FOUND"] = 0x8004060F,
        ["WSLC_E_VM_NOT_RUNNING"] = 0x80040610,
        ["WSLC_E_RUNTIME_UPDATE_NEEDED"] = 0x80040615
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

    /// <summary>
    /// The number of a code name that the command line printed. Only a listed name counts, so that nothing else from the output,
    /// which can repeat what a person typed, is ever kept.
    /// </summary>
    public static int FromName(string? name) =>
        name is not null && names.TryGetValue(name, out var code) ? unchecked((int)code) : Unspecified;

    private static OrdinaryContainerRunFailure OnAnyStep(int hresult) => unchecked((uint)hresult) switch
    {
        addressInUse => OrdinaryContainerRunFailure.PortConflict,
        rpcServerUnavailable or rpcCallFailed or rpcServerDied or rpcDisconnected => OrdinaryContainerRunFailure.SessionLost,
        _ => OrdinaryContainerRunFailure.Unclassified
    };
}
