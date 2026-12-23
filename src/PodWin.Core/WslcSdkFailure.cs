namespace PodWin.Core;

/// <summary>WSLc SDK failures whose cause the user or their administrator can fix.</summary>
public enum WslcSdkFailure
{
    None,
    PodWinUpdateNeeded,
    WslUpdateNeeded,
    ContainersBlockedByPolicy,
    RegistryBlockedByPolicy
}

public static class WslcSdkFailures
{
    /// <summary>Codes are from the SDK's <c>Error</c> enum.</summary>
    public static WslcSdkFailure Classify(int? hresult) => unchecked((uint)hresult.GetValueOrDefault()) switch
    {
        0x8004060B => WslcSdkFailure.PodWinUpdateNeeded,
        0x8004060C => WslcSdkFailure.ContainersBlockedByPolicy,
        0x8004060D => WslcSdkFailure.RegistryBlockedByPolicy,
        0x80040615 => WslcSdkFailure.WslUpdateNeeded,
        _ => WslcSdkFailure.None
    };

    /// <summary>PodWin wraps SDK failures, so the code can be on an inner exception.</summary>
    public static WslcSdkFailure Classify(Exception failure)
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
        {
            var known = Classify(current is ImagePullException pull ? pull.NativeHResult : current.HResult);
            if (known != WslcSdkFailure.None)
                return known;
        }
        return WslcSdkFailure.None;
    }
}
