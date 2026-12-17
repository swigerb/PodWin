using PodWin.Core;

namespace PodWin.Presentation;

public sealed class PodWinChannelCapabilities
{
    public PodWinChannelCapabilities(
        RuntimeChannel channel,
        bool supportsImageTag = false,
        bool supportsContainerRun = false)
    {
        Channel = channel switch
        {
            RuntimeChannel.Direct or RuntimeChannel.Store => channel,
            _ => throw new ArgumentOutOfRangeException(nameof(channel), channel,
                "PodWin channel capabilities require the Direct or Store channel.")
        };
        ShowsComposePage = false; // Flip only if the owner reopens #9.
        SupportsImageTag = supportsImageTag;
        SupportsContainerRun = supportsContainerRun;
    }

    public static PodWinChannelCapabilities Direct { get; } =
        new(RuntimeChannel.Direct, supportsContainerRun: true);
    public static PodWinChannelCapabilities Store { get; } =
        new(RuntimeChannel.Store, supportsContainerRun: true);

    public RuntimeChannel Channel { get; }
    public string LegacyOwnedSessionName => Channel == RuntimeChannel.Direct ? "PodWin" : "PodWinStore";
    public string OwnedSessionName => LegacyOwnedSessionName;
    public SessionCreationRequest LegacyOwnedSessionRequest => new(LegacyOwnedSessionName, 2, 2048);
    public bool SupportsOwnedSessions => Channel is RuntimeChannel.Direct or RuntimeChannel.Store;
    public bool SupportsImagePull => SupportsOwnedSessions;
    public bool SupportsImageTag { get; }
    public bool SupportsContainerRun { get; }
    public bool SupportsAgentSandboxes => SupportsOwnedSessions;
    public bool SupportsMcp => SupportsAgentSandboxes;
    public bool ShowsAgentSandboxSettings => SupportsAgentSandboxes;
    public bool ShowsImagePull => SupportsImagePull;
    public bool ShowsImageTag => SupportsImageTag;
    public bool ShowsContainerRun => SupportsContainerRun;
    public bool ShowsComposePage { get; }

    public bool IsNavigationAvailable(NavigationDestination destination) =>
        destination != NavigationDestination.Compose || ShowsComposePage;
}

public sealed record OwnedSessionRequestDefaults(SessionCreationRequest LegacyRequest);
