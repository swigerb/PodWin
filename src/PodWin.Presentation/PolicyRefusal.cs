using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// What a person reads when WSLc refuses an action because the organization turned off WSL containers (0x8004060C, or
/// <c>WSLC_E_CONTAINER_DISABLED</c> on the command line). The words are the ones that every other place says
/// (<c>WslcFailureContainersBlocked</c>): they name the cause and the administrator.
/// </summary>
/// <remarks>
/// WSLc refuses at the first call, and PodWin asks it before it sends any action (the check of the session), so a refusal
/// that reaches a view model means that nothing was sent and nothing changed. Use <see cref="Report"/> as an exception
/// filter in front of the general catch of an action, so that the result says why instead of "Result unknown". A refusal
/// in the small gap between that check and the action is not told apart: the action is then unknown, and the result says so.
/// </remarks>
public static class PolicyRefusal
{
    /// <summary>True when WSLc refused because the organization turned off WSL containers.</summary>
    public static bool Is(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return WslcSdkFailures.Classify(failure) == WslcSdkFailure.ContainersBlockedByPolicy;
    }

    /// <summary>The plain sentence for a refusal, or null when the failure is anything else.</summary>
    public static string? Message(IUiStrings strings, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return Is(failure)
            ? strings.GetString(WslcSdkFailureText.MessageKey(WslcSdkFailure.ContainersBlockedByPolicy)!)
            : null;
    }

    /// <summary>
    /// The result of an action that WSLc refused, or null when the failure is anything else. It names the action's own
    /// failure title and the reason, and it says that nothing changed, so it offers no refresh and asks for no check of the list.
    /// </summary>
    /// <param name="titleKey">The resource key of the title that the action shows when it fails.</param>
    public static OperationReport? Report(IUiStrings strings, string titleKey, Exception failure) =>
        Message(strings, failure) is { } message
            ? new(OperationResult.Failed, strings.GetString(titleKey), message, NothingChanged: true)
            : null;
}
