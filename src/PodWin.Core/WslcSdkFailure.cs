namespace PodWin.Core;

/// <summary>
/// WSLc failures whose cause the user or their administrator can fix. They come from the SDK's error codes or, for a
/// failed CLI call, from the code name that the CLI prints.
/// </summary>
public enum WslcSdkFailure
{
    None,
    PodWinUpdateNeeded,
    WslUpdateNeeded,
    ContainersBlockedByPolicy,
    RegistryBlockedByPolicy,

    /// <summary>
    /// WSLc refused a second session with the same name (<c>ERROR_ALREADY_EXISTS</c>). Another program still has that
    /// session open. It is only ever read from a failed session start, never from a pull, a load, or a run.
    /// </summary>
    SessionNameInUse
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
            var known = current switch
            {
                WslcCommandException { FailureKind: WslcCommandFailureKind.ContainersBlockedByPolicy } =>
                    WslcSdkFailure.ContainersBlockedByPolicy,
                ImagePullException pull => Classify(pull.NativeHResult),
                // Only the call that starts a session can say that its name is taken.
                SessionOwnerException { StartingSession: true } start when
                    unchecked((uint)start.NativeHResult) == alreadyExistsHResult =>
                    WslcSdkFailure.SessionNameInUse,
                _ => Classify(current.HResult)
            };
            if (known != WslcSdkFailure.None)
                return known;
        }
        return WslcSdkFailure.None;
    }

    private const uint alreadyExistsHResult = 0x800700B7;
}
