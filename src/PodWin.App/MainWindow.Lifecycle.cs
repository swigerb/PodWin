namespace PodWin.App;

public sealed partial class MainWindow
{
    bool IWindowCloseHost.HasActiveDialog =>
        Root.XamlRoot is { } root && ContentDialogPresenter.IsShowing(root);

    Task IWindowCloseHost.HideActiveDialogAndWaitAsync() =>
        ContentDialogPresenter.HideActiveAndWaitAsync(Root.XamlRoot);

    private void Window_Closing(Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args) =>
        args.Cancel = close.RequestCloseFromWindow();
}
