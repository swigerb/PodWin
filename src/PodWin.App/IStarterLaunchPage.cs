using PodWin.Presentation;

namespace PodWin.App;

/// <summary>What "Pull &amp; run" asks of the page that started it: when it may show a dialog, and the form of step 2.</summary>
internal interface IStarterLaunchPage
{
    /// <summary>
    /// Returns when the page is on screen. A dialog never opens over another page, so a person who leaves the page during the pull
    /// finds step 2 when they come back. The wait ends with the lifetime of the app.
    /// </summary>
    Task WaitUntilVisibleAsync(CancellationToken cancellationToken);

    /// <summary>Shows the Run form of step 2. True only when the person chose Review.</summary>
    Task<bool> ShowRunFormAsync(ContainerRunViewModel model);
}
