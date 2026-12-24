using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class MainWindow
{
    bool IWindowCloseHost.HasActiveDialog =>
        Root.XamlRoot is { } root && ContentDialogPresenter.IsShowing(root);

    void IWindowCloseHost.SealDialogPresentation()
    {
        ContentDialogPresenter.Seal(Root.XamlRoot);
        // Someone asked PodWin to close. A reading of live usage that outlived its run, because the dialog closed earlier,
        // and hangs would hold the close, which first waits for owner work. It gets a moment to end by itself and is
        // canceled if it has not. A run that is still going ends with its dialog, which the close hides next, and
        // ReadResourceUsageAsync asks the same there: ending it here would say "dialog closed" while the dialog is still open.
        if (!resourceUsage.IsLive)
            resourceUsage.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.AfterGrace);
    }

    Task IWindowCloseHost.HideActiveDialogAndWaitAsync() =>
        ContentDialogPresenter.HideActiveAndWaitAsync(Root.XamlRoot);

    void IWindowCloseHost.ResumeDialogPresentation()
    {
        ContentDialogPresenter.Resume(Root.XamlRoot);
        // The close did not go on, so PodWin stays. A reading of live usage that was given its grace is no longer on that
        // clock: one that is slow but healthy ends by itself, and Core keeps the proof that the session runs.
        resourceUsage.KeepLiveReading();
    }

    private void Window_Closing(Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args) =>
        args.Cancel = close.RequestCloseFromWindow();
}
