using PodWin.Core;

namespace PodWin.Presentation;

public sealed record EnvironmentActionState(
    bool IsDiscoverVisible,
    bool IsDiscoverEnabled,
    bool IsConnectVisible,
    bool IsConnectEnabled,
    bool IsDisconnectEnabled);

public static class EnvironmentActions
{
    public static EnvironmentActionState For(SessionStatusInput input, bool canUseRuntime)
    {
        ArgumentNullException.ThrowIfNull(input);
        var discoverVisible = SessionFlyoutActions.For(input).IsVisible(SessionFlyoutAction.Discover);
        var connectVisible = input.ConnectedSessionName is null &&
            input.RuntimeReady && input.HasSuccessfulDiscovery;
        var disconnectEnabled = input.ConnectedSessionName is not null && canUseRuntime;
        return new(
            discoverVisible,
            discoverVisible && canUseRuntime,
            connectVisible,
            connectVisible && canUseRuntime,
            disconnectEnabled);
    }
}
