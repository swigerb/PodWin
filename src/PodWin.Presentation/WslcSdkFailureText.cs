using PodWin.Core;

namespace PodWin.Presentation;

public static class WslcSdkFailureText
{
    /// <summary>The message for a failure the user can act on, or null when the general message is the best there is.</summary>
    public static string? MessageKey(WslcSdkFailure failure) => failure switch
    {
        WslcSdkFailure.PodWinUpdateNeeded => "WslcFailurePodWinUpdateNeeded",
        WslcSdkFailure.WslUpdateNeeded => "WslcFailureWslUpdateNeeded",
        WslcSdkFailure.ContainersBlockedByPolicy => "WslcFailureContainersBlocked",
        WslcSdkFailure.RegistryBlockedByPolicy => "WslcFailureRegistryBlocked",
        // The message names the session, so only the session flow formats it. See SessionNameInUseKey.
        _ => null
    };

    /// <summary>The message for a taken session name. Its <c>{0}</c> is the exact session name.</summary>
    public const string SessionNameInUseKey = "SessionNameInUse";

    /// <summary>
    /// The same message while PodWin itself still holds the attempt that WSLc refused. It also says to close and
    /// reopen PodWin. Its <c>{0}</c> is the exact session name.
    /// </summary>
    public const string SessionNameInUseHeldKey = "SessionNameInUseHeld";
}
