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
        _ => null
    };
}
