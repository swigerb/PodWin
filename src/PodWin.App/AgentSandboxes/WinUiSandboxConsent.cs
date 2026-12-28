using System.Collections.Immutable;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.App.AgentSandboxes;

internal sealed class WinUiSandboxDispatcher : IAgentSandboxDispatcher
{
    private readonly DispatcherQueue? queue = DispatcherQueue.GetForCurrentThread();
    public bool TryEnqueue(Action action) => queue?.TryEnqueue(() => action()) == true;
}

public sealed class WinUiSandboxConsent(
    Func<ISandboxManager> getManager, IUiStrings strings, PodWinChannelCapabilities channelCapabilities)
    : IAgentSandboxDialogs, IHumanSandboxTrialConfirmation
{
    private Func<XamlRoot?>? root;
    internal void Attach(Func<XamlRoot?> getRoot) => root = getRoot;

    // Decides when the dialogs list the requested hosts first and drop the sentence that networking is disabled. It is the object
    // that the reading of an agent request asks as well, and each dialog asks it at the moment that it is built.
    public SandboxDestinationsAvailability? DestinationsAvailable { get; init; }

    // What a Create dialog says about the Linux privileges of the new sandbox.
    public SandboxPrivileges? Privileges { get; init; }

    private bool Destinations => DestinationsAvailable?.IsAvailable == true;

    public Task<bool> ConfirmEnableAsync(CancellationToken token) =>
        ConfirmAsync(AgentMcpText.Enable(strings, Destinations), token);

    public async Task<HumanSandboxTrialProposal?> ConfirmAsync(
        HumanSandboxTrialProposal proposal, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        token.ThrowIfCancellationRequested();
        var xamlRoot = root?.Invoke() ??
            throw new SandboxCapabilityUnavailableException(
                nameof(WinUiSandboxConsent));
        var accepted = false;
        var review = new HumanSandboxTrialReviewChoice(proposal);
        accepted = await ContentDialogPresenter.ConfirmAsync(
            xamlRoot, proposal.Confirmation, token,
            dialog =>
            {
                dialog.DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close;
                AutomationProperties.SetAutomationId(
                    dialog, nameof(IHumanSandboxTrialConfirmation));
                // The command to run is the first control. The fields show the one that is on screen, and only that one is accepted.
                HumanSandboxTrialReview.Attach(dialog, review, strings);
            });
        token.ThrowIfCancellationRequested();
        return HumanSandboxTrialConfirmationDecision.Select(
            review.Current, xamlRoot is not null, accepted,
            xamlRoot is not null && ReferenceEquals(root?.Invoke(), xamlRoot));
    }

    public async Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
        ImmutableArray<string> argv, CancellationToken token)
    {
        var existing = (await getManager().ListAsync(token)).SingleOrDefault(item => item.Id == id);
        if (operation != SandboxOperation.Create && existing is null)
            return false;
        var destinations = AgentMcpText.UsesDestinationsLayout(operation, config, Destinations);
        // A dialog that would list less than is enforced is never shown.
        if (!AgentMcpText.CanAsk(operation, config, destinations))
            return false;
        return await ConfirmAsync(
            AgentMcpText.Operation(
                strings, operation, config, id, existing?.ContainerId, argv, channelCapabilities.Channel, destinations,
                operation == SandboxOperation.Create ? Privileges?.ForReview() ?? SandboxPrivilegeState.Unknown : default),
            token);
    }

    private async Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (root?.Invoke() is not { } xamlRoot)
            return false;
        var accepted = await ContentDialogPresenter.ConfirmAsync(xamlRoot, content, token);
        token.ThrowIfCancellationRequested();
        return accepted && ReferenceEquals(root?.Invoke(), xamlRoot);
    }
}