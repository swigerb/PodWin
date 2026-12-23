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

        Assert.Equal(NetworkInventoryState.ExternalSession, model.State);
        Assert.Equal(
            "Network reads need a running PodWin-owned session. In session controls, disconnect, then create or reconnect the PodWin session and check its state.",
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
