using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NavigationViewModelTests
{
    [Fact]
    public void CommandsReflectServiceSelectionAndBackState()
    {
        var service = new FakeNavigation();
        using var model = new NavigationViewModel(service, PodWinChannelCapabilities.Direct);
        var observed = new List<(NavigationDestination, bool)>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Current))
                observed.Add((model.Current, model.CanGoBack));
        };

        model.NavigateCommand.Execute(NavigationDestination.Settings);
        Assert.Equal(NavigationDestination.Settings, model.Current);
        Assert.True(model.CanGoBack);
        model.GoBackCommand.Execute(null);

        Assert.Equal([(NavigationDestination.Settings, true), (NavigationDestination.Containers, false)], observed);
        Assert.Equal(NavigationDestination.Settings, service.Requested);
        Assert.Equal(1, service.BackCalls);
        model.Dispose();
        service.Navigate(NavigationDestination.Images);
        Assert.Equal(2, observed.Count);
    }

    [Fact]
    public void UnavailableComposeDestinationDoesNotReachTheService()
    {
        var service = new FakeNavigation();
        using var model = new NavigationViewModel(service, PodWinChannelCapabilities.Direct);

        model.NavigateCommand.Execute(NavigationDestination.Compose);

        Assert.Equal(default, service.Requested);
        Assert.Equal(default, model.Current);
        Assert.False(model.CanGoBack);
    }

    private sealed class FakeNavigation : INavigationService
    {
        public NavigationDestination Current { get; private set; }
        public bool CanGoBack { get; private set; }
        public NavigationDestination Requested { get; private set; }
        public int BackCalls { get; private set; }
        public event EventHandler? Changed;
        public bool Navigate(NavigationDestination destination)
        {
            Requested = Current = destination;
            CanGoBack = true;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }
        public bool GoBack()
        {
            BackCalls++;
            Current = NavigationDestination.Containers;
            CanGoBack = false;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }
    }
}
