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
        var connected = input.ConnectedSessionName is not null;
        var discoverAvailable = SessionFlyoutActions.For(input).IsVisible(SessionFlyoutAction.Discover);
        var discoverVisible = connected || discoverAvailable;
        var connectVisible = !connected &&
            input.RuntimeReady && input.HasSuccessfulDiscovery;
        var disconnectEnabled = connected && canUseRuntime;
        return new(
            discoverVisible,
            discoverAvailable && !connected && canUseRuntime,
            connectVisible,
            connectVisible && canUseRuntime,
            disconnectEnabled);
    }
}
