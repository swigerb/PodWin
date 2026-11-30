using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PodWin.Presentation;

public sealed partial class NavigationViewModel : ObservableObject, IDisposable
{
    private readonly INavigationService navigation;
    private readonly PodWinChannelCapabilities channelCapabilities;

    public NavigationViewModel(INavigationService navigation)
        : this(navigation, PodWinChannelCapabilities.Direct) { }

    public NavigationViewModel(
        INavigationService navigation,
        PodWinChannelCapabilities channelCapabilities)
    {
        this.navigation = navigation;
        this.channelCapabilities = channelCapabilities;
        navigation.Changed += NavigationChanged;
    }

    public NavigationDestination Current => navigation.Current;
    public bool CanGoBack => navigation.CanGoBack;

    [RelayCommand]
    private void Navigate(NavigationDestination destination)
    {
        if (channelCapabilities.IsNavigationAvailable(destination))
            navigation.Navigate(destination);
    }

    [RelayCommand]
    private void GoBack() => navigation.GoBack();

    private void NavigationChanged(object? sender, EventArgs args)
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(CanGoBack));
    }

    public void Dispose() => navigation.Changed -= NavigationChanged;
}
