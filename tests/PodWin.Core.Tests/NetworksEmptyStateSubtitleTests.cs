using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NetworksEmptyStateSubtitleTests
{
    [Fact]
    public void ExternalSessionSubtitleTellsTheNextStepAndDoesNotClaimCannotInspect()
    {
        var model = new NetworksViewModel(
            LocalizationTests.English,
            new Reader { Target = null },
            () => true);

        model.UpdateAvailability();

        // The switch isn't offered here, so the text sends the person to the session controls and promises no switch.
        Assert.Equal(NetworkInventoryState.ExternalSession, model.State);
        Assert.Equal(
            "Network reads need a running PodWin session. Open the session controls in the title bar to see how to get one.",
            model.EmptyStateSubtitle);
        Assert.DoesNotContain("cannot inspect", model.EmptyStateSubtitle,
            StringComparison.OrdinalIgnoreCase);

        model.IsSwitchOffered = true;

        Assert.Equal(
            "Network reads need the PodWin session. This connection keeps running when you switch to the PodWin session.",
            model.EmptyStateSubtitle);
        Assert.DoesNotContain("cannot inspect", model.EmptyStateSubtitle,
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target { get; set; }

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget,
            RuntimeCapabilityContext capability,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The external-session empty state must not dispatch a network read.");
        }
    }
}
