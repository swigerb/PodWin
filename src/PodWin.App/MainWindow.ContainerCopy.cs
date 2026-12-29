using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.App;

// Copies one file or folder to or from a container. The copy holds the operation gate, like a pull, and runs only in the
// running session that PodWin created. The flow (review, container read again, copy) is ContainerCopyFlow; this file
// supplies the dialogs and the facts that only the shell knows.
public sealed partial class MainWindow
{
    private IContainerCopyPicker? containerCopyPicker;
    private IContainerFileCopier? containerFileCopier;
    private ContainerCopyFlow? containerCopyFlow;

    private IContainerCopyPicker CopyPicker => containerCopyPicker ??=
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CreateContainerCopyPicker();
#else
        new WindowContainerCopyPicker(() => AppWindow.Id);
#endif

    private IContainerFileCopier CopyFiles => containerFileCopier ??=
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.CreateContainerFileCopier();
#else
        CreateContainerFileCopier();
#endif

    private ContainerCopyFlow CopyFlow => containerCopyFlow ??= new(strings, CopyFiles, diagnostics);

#if !PODWIN_UI_SMOKE
    private static WindowsContainerFileCopier CreateContainerFileCopier()
    {
        // PodWin's own storage is never copied from or into, whichever way a path is spelled. The folder of the private
        // files is part of it: the TAR of a copy into a container is packed there.
        var storage = AppServices.ResolveStoragePaths();
        var guard = new PodWinStorageGuard(
            new[]
            {
                storage.SessionDirectory, storage.SandboxDirectory, storage.PrivateStoreDirectory,
                storage.SettingsDirectory, storage.DiagnosticsDirectory, storage.RunFilesDirectory
            }.Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => path!));
        return new WindowsContainerFileCopier(
            new WslcCopyProcess(AppServices.WslcExecutable), storage: guard, privateFolder: storage.RunFilesDirectory);
    }
#endif

    // The connected session is the running session that PodWin created, and WSLc can copy in it.
    private bool CopyOwnerReady(RuntimeSession? target = null) =>
        !closing && connectedSession is { } session && (target is null || session == target) &&
        ownedSession.Lifecycle is { State: SessionState.Running } owner && owner.Target == session &&
        RuntimeCapabilities.Evaluate(ContainerCapabilityContext(), RuntimeOperation.ContainerCopy).IsAvailable;

    private Task CopyFromContainerAsync(ContainerSummary container) => RunOperationAsync(async token =>
    {
        if (PrepareCopy(container) is not { } session)
            return;
        var model = new ContainerCopyFromViewModel(strings, container);
        ContainerCopyFromDialog? input = null;
        if (!await ContentDialogPresenter.ShowOwnedAsync(
                Root.XamlRoot, () => input = new ContainerCopyFromDialog(model, CopyPicker, token), null, token) ||
            input is not { Accepted: true } || !model.TryCheck(out var linuxPath))
            return;
        var outcome = await CopyFlow.CopyFromAsync(
            new ContainerCopyFromRequest(
                session, container, linuxPath, model.TargetFolder, model.SelectedLimitBytes, ContainerCapabilityContext()),
            CreateCopyHost(session, "ContainerCopyFromReviewDialog"), token);
        viewModel.Containers.ShowCopyOutcome(outcome, session);
    });

    private Task CopyToContainerAsync(ContainerSummary container) => RunOperationAsync(async token =>
    {
        if (PrepareCopy(container) is not { } session)
            return;
        var model = new ContainerCopyToViewModel(strings, container);
        ContainerCopyToDialog? input = null;
        if (!await ContentDialogPresenter.ShowOwnedAsync(
                Root.XamlRoot, () => input = new ContainerCopyToDialog(model, CopyPicker, CopyFiles, token), null, token) ||
            input is not { Accepted: true } || !model.TryCheck(out var linuxFolder) || model.Plan is not { } plan)
            return;
        var outcome = await CopyFlow.CopyToAsync(
            new ContainerCopyToRequest(session, container, linuxFolder, plan, ContainerCapabilityContext()),
            CreateCopyHost(session, "ContainerCopyToReviewDialog"), token);
        viewModel.Containers.ShowCopyOutcome(outcome, session);
    });

    // The session to copy in, or null when this container can't be copied now. The page already disabled the menu item,
    // and this checks again, because the menu may have been open while something changed. The page is busy now, because
    // this runs inside its operation, so the list says whether the container is still current and not the gate of the page.
    private RuntimeSession? PrepareCopy(ContainerSummary container)
    {
        viewModel.Containers.SetManagedContainerIds(pages.AgentSandboxes.Items.Select(item => item.ContainerId));
        viewModel.Containers.SetCopyContext(CopyOwnerReady());
        if (connectedSession is { } session && viewModel.Containers.CanCopyDuringOperation(container))
            return session;
        viewModel.Containers.ShowCopyOutcome(new(ContainerCopyText.Unavailable(strings)), connectedSession);
        return null;
    }

    private ContainerCopyHost CreateCopyHost(RuntimeSession session, string reviewDialogId) => new()
    {
        Ui = runUi,
        IsOwnerReady = () => CopyOwnerReady(session),
        ReadContainerAsync = async (row, token) =>
            (await connection.RefreshBeforeChangeAsync(session, token)).Containers
                .FirstOrDefault(current => string.Equals(current.Id, row.Id, StringComparison.Ordinal)),
        ConfirmAsync = (content, token) => ContentDialogPresenter.ConfirmAsync(
            Root.XamlRoot, content, token, dialog => AutomationProperties.SetAutomationId(dialog, reviewDialogId)),
        ResolveClashAsync = (clash, folder, token) =>
            ContainerCopyClashDialog.AskAsync(Root.XamlRoot, strings, clash, folder, token),
        RunWithProgressAsync = (title, work, token) =>
        {
            // The result of an earlier operation has nothing to say about this one, and Open folder belongs to it.
            viewModel.Containers.Outcome.Dismiss();
            return viewModel.Containers.CopyProgress.RunAsync(title, work, token);
        }
    };

    private async Task OpenCopiedFolderAsync(string folder)
    {
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.RecordCopyFolderOpened();
        await Task.CompletedTask;
#else
        try
        {
            if (!await Windows.System.Launcher.LaunchFolderPathAsync(folder))
                throw new IOException();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            // The window may have closed while the shell launched the folder.
            if (!closing)
                SetNotice(InfoBarSeverity.Error, strings.GetString("ContainerCopyOpenFolderFailedTitle"),
                    strings.GetString("ContainerCopyOpenFolderFailedMessage"));
        }
#endif
    }
}
