using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class PrerequisiteBlockedEmptyStateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NetworksAndComposeExposeHonestBlockedEmptyState(bool compose)
    {
        if (compose)
        {
            var model = new ComposeViewModel(LocalizationTests.English);

            model.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;

            Assert.Equal("Can't look for sessions yet", model.Title);
            Assert.Equal("PodWin can't look for WSLc sessions until the prerequisites above are met.",
                model.Message);

            model.RuntimeAvailability = RuntimeAvailability.Available;
            Assert.Equal(LocalizationTests.English.GetString("ComposeUnavailableTitle"), model.Title);
            Assert.Equal(LocalizationTests.English.GetString("ComposeUnavailableMessage"), model.Message);
        }
        else
        {
            var model = new NetworksViewModel(LocalizationTests.English);

            model.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;

            Assert.Equal(EmptyStateActionKind.Unavailable, model.EmptyStateAction);
            Assert.Equal("Can't look for sessions yet", model.EmptyStateTitle);
            Assert.Equal("PodWin can't look for WSLc sessions until the prerequisites above are met.",
                model.EmptyStateSubtitle);

            model.RuntimeAvailability = RuntimeAvailability.Available;
            Assert.False(model.EmptyStateAction == EmptyStateActionKind.Unavailable);
        }
    }
}
