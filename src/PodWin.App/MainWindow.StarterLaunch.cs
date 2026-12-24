using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Presentation;

namespace PodWin.App;

// "Pull & run": what the window gives the flow. The flow decides what comes next; this only reviews, pulls, reads and runs, with the
// same checks as the Pull and the Run that a person starts alone.
public sealed partial class MainWindow
{
    private Task<StarterLaunchResult> RunStarterLaunchAsync(
        StarterImageItem starter, IStarterLaunchPage page, XamlRoot? xamlRoot, CancellationToken cancellationToken)
    {
        var target = connectedSession ?? new RuntimeSession(0, "");
        var flow = new StarterLaunchFlow(new StarterLaunchPorts(
            IsOwnerReady: () => IsStarterOwnerReady(target),
            ReviewAndPull: (request, pullConfirmed, _) => PullStarterAsync(request, pullConfirmed),
            WaitUntilVisible: page.WaitUntilVisibleAsync,
            CreateRunModel: CreateStarterRunViewModel,
            ShowRunForm: (model, _) => page.ShowRunFormAsync(model),
            RunContainer: (model, observe, _) => RunContainerAsync(model, xamlRoot, observe)));
        return flow.RunAsync(starter, target, cancellationToken);
    }

    // The environment that the person chose is still the running one that this window is connected to, and the build can pull and run.
    private bool IsStarterOwnerReady(RuntimeSession target) =>
        !closing && !closePending &&
        channelCapabilities.SupportsImagePull && channelCapabilities.SupportsContainerRun &&
        StarterPullRules.IsChosenOwnerRunning(ownedSession.Lifecycle, target, connectedSession);

    // Whether Pull & run can be offered at all: the build can pull and run, and the runtime, as far as PodWin knows it, can create and start
    // a container. Where the second step could not work, the first would only fill the disk, so the picker offers no second step.
    private bool CanOfferPullAndRun()
    {
        if (!channelCapabilities.SupportsImagePull || !channelCapabilities.SupportsContainerRun)
            return false;
#if PODWIN_UI_SMOKE
        var context = NativeSmokeRuntime.Instance.ContainerRunCapabilityContext(AppServices.DistributionChannel);
#else
        var context = ContainerCapabilityContext();
#endif
        return RuntimeCapabilities.Evaluate(context, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable;
    }

    // The form of step 2 is made for exactly the row of the list that the pull produced. The list may have handed out new copies of
    // its rows since, so the row is found by what it says, and the form takes the copy that the list holds now.
    private ContainerRunViewModel? CreateStarterRunViewModel(ImageSummary image) =>
        viewModel.Images.InventoryItems?.FirstOrDefault(item => item.Image == image) is { } row
            ? CreateContainerRunViewModel(row)
            : null;

    // Step 1: the review of the exact reference with its step in the title, the pull, and one read of the list, in one operation. The
    // checks are those of PullImageAsync: the consent covers the request and the environment that its dialog showed, so both are read
    // again after it, and a change in between refuses the pull.
    private async Task<StarterPullResult> PullStarterAsync(StarterPullRequest starter, Action pullConfirmed)
    {
        StarterPullResult? result = null;
        await RunOperationAsync(async token =>
        {
            var model = viewModel.Images.Pull;
            model.Reference = starter.Starter.PullReference;
            var request = new ImagePullRequest(model.Reference);
            request.Validate();
            if (!channelCapabilities.SupportsImagePull || !channelCapabilities.SupportsContainerRun)
                throw new ImagePullRefusedException(model.UnavailableMessage);
            var lifecycle = ownedSession.Lifecycle;
            if (lifecycle is null || !StarterPullRules.IsChosenOwnerRunning(lifecycle, starter.Target, connectedSession))
                throw new ImagePullRefusedException(model.UnavailableMessage);
            var target = lifecycle.Target;
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                RequestedTheme = DialogTheme.Of(Root.XamlRoot),
                Title = model.StarterConfirmationTitle,
                // The review is only text, and at 200% text in a small window it is taller than the dialog: it scrolls.
                Content = ScrollingReviewText.Build(
                    model.ConfirmationMessage(request, target, startsRun: true), strings.GetString("StarterLaunchPullScrollName")),
                PrimaryButtonText = model.ConfirmButton,
                CloseButtonText = model.CancelButton,
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, model.StarterConfirmationTitle);
            // A consent: the keyboard focus starts on Cancel even though the scrolling text is a tab stop.
            if (await ContentDialogPresenter.ShowAsync(dialog, ContentDialogPresentationKind.Consent, token) != ContentDialogResult.Primary)
            {
                result = StarterPullResult.Declined;
                return;
            }
            token.ThrowIfCancellationRequested();
            var current = new ImagePullRequest(model.Reference);
            if (ownedSession.Lifecycle is not { } confirmed || !StarterPullRules.IsChosenOwnerRunning(confirmed, target, connectedSession))
                throw new ImagePullRefusedException(model.UnavailableMessage);
            CloseStalePullFailureNotice();
            viewModel.Containers.Invalidate(InventoryStaleReason.ImagePull);
            viewModel.EnvironmentPage.ApplyInventory(
                connectedSession, inventory, viewModel.Containers.InventoryState);
            pullConfirmed();
            var report = await model.RunAsync(target, (progress, cancellation) =>
                ownedSession.PullImageAsync(current, request, target, progress, cancellation), token, continuesOnSuccess: true);
            // The pull showed its own result. Only a pull that succeeded reads the list, and so goes on towards step 2.
            result = await StarterPullRules.AfterPullAsync(report.Result, () => ReadStarterInventoryAsync(confirmed, target, token));
        }, validation: true);
        return result ?? StarterPullResult.NotCompleted;
    }

    // The one read of the list after the pull, inside the same operation (busy is still held), so it never re-enters RunOperationAsync. It
    // is issued and applied only while the same running environment is connected.
    private async Task<StarterPullResult> ReadStarterInventoryAsync(
        SessionLifecycle confirmed, RuntimeSession target, CancellationToken token)
    {
        bool SameOwner() =>
            !closing && !closePending && !token.IsCancellationRequested &&
            ReferenceEquals(ownedSession.Lifecycle, confirmed) &&
            StarterPullRules.IsChosenOwnerRunning(confirmed, target, connectedSession);
        if (!SameOwner())
            return new(StarterPullStatus.Pulled);
        try
        {
            var fresh = await ReadResultInventoryAsync(target, SameOwner, token);
            return new(StarterPullStatus.Pulled, fresh, InventoryRefresh.Succeeded);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(StarterPullStatus.Pulled);
        }
        catch
        {
            return new(StarterPullStatus.Pulled, null, InventoryRefresh.Failed);
        }
    }
}
