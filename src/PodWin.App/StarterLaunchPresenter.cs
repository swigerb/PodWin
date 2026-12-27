using Microsoft.UI.Xaml;
using PodWin.Presentation;

namespace PodWin.App;

internal static class StarterLaunchPresenter
{
    /// <summary>
    /// What a person sees once a launch is over: the result of the run in its own dialog, when a run was reached, with the link that
    /// opens the app in the browser, and then the one banner of the page that says what happened to the image and to the container.
    /// The banner comes after the dialog, so only one of them speaks at a time. The person may have read the list in that dialog, so
    /// the banner rests on the newest read and does not offer a read that was already made.
    /// </summary>
    public static async Task PresentAsync(XamlRoot? xamlRoot, ShellPages pages, ImagesViewModel images, StarterLaunchResult result)
    {
        if (pages.AppLifetimeToken.IsCancellationRequested)
            return;
        var readInDialog = InventoryRefresh.NotRun;
        if (result.Run is { Status: ContainerRunFlowStatus.Completed, Result: not null } run)
        {
            readInDialog = await ContainerRunResultDialog.PresentAsync(xamlRoot, pages, result.Target, run);
            if (readInDialog == InventoryRefresh.Succeeded)
                result = result with { Run = run.WithLaterRead(pages.Main.Containers.InventoryItems) };
        }
        if (pages.AppLifetimeToken.IsCancellationRequested)
            return;
        if (StarterLaunchOutcome.For(pages.Strings, result) is { } banner)
            images.Outcome.Show(banner.Report, result.Target, InventoryRefreshReads.After(banner.Refresh, readInDialog));
    }
}
