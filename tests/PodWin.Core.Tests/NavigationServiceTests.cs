using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NavigationServiceTests
{
    [Theory]
    [InlineData(1, "Containers")]
    [InlineData(2, "Images")]
    [InlineData(3, "Volumes")]
    [InlineData(4, "Networks")]
    [InlineData(5, "Environment")]
    [InlineData(6, "AgentSandboxes")]
    [InlineData(NavigationShortcutMap.CommaKeyCode, "Settings")]
    public void NumericShortcutSelectsExactDestination(int number, string expected)
    {
        var capabilities = PodWinChannelCapabilities.Direct;
        using var navigation = new NavigationViewModel(new NavigationService(), capabilities);
        Assert.True(NavigationShortcuts.TryNavigate(
            navigation, number, capabilities.IsNavigationAvailable));
        Assert.Equal(expected, navigation.Current.ToString());
    }

    [Fact]
    public void NumericShortcutsSevenAndEightAreUnassigned()
    {
        var capabilities = PodWinChannelCapabilities.Direct;
        foreach (var shortcut in new[] { 7, 8 })
        {
            using var navigation = new NavigationViewModel(new NavigationService(), capabilities);
            Assert.False(NavigationShortcuts.TryNavigate(
                navigation, shortcut, capabilities.IsNavigationAvailable));
            Assert.Equal(NavigationDestination.Containers, navigation.Current);
        }
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(int.MaxValue)]
    public void InvalidShortcutPreservesSelectionHistoryAndNotifications(int number)
    {
        var capabilities = PodWinChannelCapabilities.Direct;
        var service = new NavigationService();
        using var navigation = new NavigationViewModel(service, capabilities);
        NavigationShortcuts.TryNavigate(navigation, 2, capabilities.IsNavigationAvailable);
        var notifications = 0;
        service.Changed += (_, _) => notifications++;
        Assert.False(NavigationShortcuts.TryNavigate(
            navigation, number, capabilities.IsNavigationAvailable));
        Assert.Equal(NavigationDestination.Images, navigation.Current);
        Assert.True(service.CanGoBack);
        Assert.Equal(0, notifications);
        Assert.True(service.GoBack());
        Assert.Equal(NavigationDestination.Containers, service.Current);
        Assert.False(service.CanGoBack);
    }

    [Fact]
    public void ShortcutsHandleRepeatSelectionWithoutAddingHistory()
    {
        var capabilities = PodWinChannelCapabilities.Direct;
        var service = new NavigationService();
        using var navigation = new NavigationViewModel(service, capabilities);
        var notifications = 0;
        service.Changed += (_, _) => notifications++;
        foreach (var number in new[] { 1, 2, 2, NavigationShortcutMap.CommaKeyCode, NavigationShortcutMap.CommaKeyCode })
            Assert.True(NavigationShortcuts.TryNavigate(
                navigation, number, capabilities.IsNavigationAvailable));
        Assert.True(service.GoBack());
        Assert.Equal(NavigationDestination.Images, service.Current);
        Assert.True(service.GoBack());
        Assert.Equal(NavigationDestination.Containers, service.Current);
        Assert.False(service.GoBack());
        Assert.Equal(4, notifications);
    }

    [Fact]
    public void StartsAtContainersWithoutBackHistory()
    {
        var service = new NavigationService();
        Assert.Equal(NavigationDestination.Containers, service.Current);
        Assert.False(service.CanGoBack);
        Assert.False(service.GoBack());
    }

    [Fact]
    public void EveryDestinationCanBeVisitedAndBackRestoresSelection()
    {
        var service = new NavigationService();
        var destinations = Enum.GetValues<NavigationDestination>();
        foreach (var destination in destinations.Skip(1))
        {
            Assert.True(service.Navigate(destination));
            Assert.Equal(destination, service.Current);
            Assert.True(service.CanGoBack);
        }
        foreach (var destination in destinations.Reverse().Skip(1))
        {
            Assert.True(service.GoBack());
            Assert.Equal(destination, service.Current);
        }
        Assert.False(service.CanGoBack);
        Assert.False(service.GoBack());
    }

    [Fact]
    public void RepeatedSelectionDoesNotCreateHistoryOrNotify()
    {
        var service = new NavigationService();
        var notifications = 0;
        service.Changed += (_, _) => notifications++;
        Assert.False(service.Navigate(NavigationDestination.Containers));
        Assert.True(service.Navigate(NavigationDestination.Images));
        Assert.False(service.Navigate(NavigationDestination.Images));
        Assert.True(service.GoBack());
        Assert.False(service.GoBack());
        Assert.Equal(2, notifications);
        Assert.Equal(NavigationDestination.Containers, service.Current);
    }

    [Fact]
    public void NavigationAfterBackBranchesFromRestoredDestination()
    {
        var service = new NavigationService();
        service.Navigate(NavigationDestination.Images);
        service.Navigate(NavigationDestination.Settings);
        service.GoBack();
        service.Navigate(NavigationDestination.Compose);
        Assert.True(service.GoBack());
        Assert.Equal(NavigationDestination.Images, service.Current);
        Assert.True(service.GoBack());
        Assert.Equal(NavigationDestination.Containers, service.Current);
        Assert.False(service.CanGoBack);
    }

    [Fact]
    public void ChangeNotificationObservesUpdatedDestinationAndHistory()
    {
        var service = new NavigationService();
        var observed = new List<(NavigationDestination, bool)>();
        service.Changed += (_, _) => observed.Add((service.Current, service.CanGoBack));
        service.Navigate(NavigationDestination.Settings);
        service.GoBack();
        Assert.Equal([(NavigationDestination.Settings, true), (NavigationDestination.Containers, false)], observed);
    }

    [Fact]
    public void InvalidDestinationDoesNotChangeSelectionOrHistory()
    {
        var service = new NavigationService();
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Navigate((NavigationDestination)99));
        Assert.Equal(NavigationDestination.Containers, service.Current);
        Assert.False(service.CanGoBack);
    }
}
