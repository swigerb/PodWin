using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class NetworksViewModel
{
    // What WSLc said about a connect or a disconnect whose effect the list hasn't settled yet, because the list couldn't
    // be read, didn't show the change, or the answer wasn't clear. The next list that PodWin reads says what it found.
    private (NetworkAttachmentRequest Request, string Container, string Network, NetworkMutationStatus Status)?
        unconfirmedAttachment;

    // The same object in every endpoint of the list, so that an open endpoint flyout follows the window.
    private readonly NetworkOperationGate operationGate = new();

    /// <summary>A menu item may start a connect only while nothing else of the window is running.</summary>
    public bool CanStartConnect(NetworkListItem row) =>
        !IsOperationRunning && Items.Contains(row, ReferenceEqualityComparer.Instance) && row.CanConnect;

    public bool CanStartDisconnect(NetworkListItem row) =>
        !IsOperationRunning && Items.Contains(row, ReferenceEqualityComparer.Instance) && row.CanDisconnect;

    /// <summary>The Disconnect button of one endpoint in the endpoint list.</summary>
    public bool CanStartDisconnect(NetworkEndpointListItem endpoint) =>
        !IsOperationRunning && endpoint.CanDisconnect &&
        Items.SelectMany(row => row.Endpoints).Any(item => ReferenceEquals(item, endpoint));

    /// <summary>The network that an endpoint belongs to, or null when the endpoint is no longer in the list.</summary>
    public NetworkListItem? NetworkOf(NetworkEndpointListItem endpoint) =>
        Items.FirstOrDefault(row => row.Endpoints.Any(item => ReferenceEquals(item, endpoint)));

    /// <summary>
    /// The dialog that lists the containers of the session for one network, or null when the action can't start from this
    /// list. The dialog needs the list that PodWin read, because its containers come from that read.
    /// </summary>
    public NetworkAttachmentPickerViewModel? AttachmentPicker(NetworkListItem row, NetworkAttachmentAction action)
    {
        ArgumentNullException.ThrowIfNull(row);
        var allowed = action == NetworkAttachmentAction.Connect ? CanStartConnect(row) : CanStartDisconnect(row);
        if (!allowed || mutationInventory is null || mutationCapabilities is null)
            return null;
        try
        {
            return new(strings, mutationInventory, mutationCapabilities, action, row.Id);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public Task<bool> ConnectAsync(
        NetworkAttachmentRequest request,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<NetworkAttachmentPlan, NetworkAttachmentConsent, CancellationToken, Task<NetworkMutationExecutionResult>> execute,
        Func<CancellationToken, Task<NetworkMutationInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken) =>
        ChangeAttachmentAsync(NetworkAttachmentAction.Connect, request, confirm, execute, read, capabilities, cancellationToken);

    public Task<bool> DisconnectAsync(
        NetworkAttachmentRequest request,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<NetworkAttachmentPlan, NetworkAttachmentConsent, CancellationToken, Task<NetworkMutationExecutionResult>> execute,
        Func<CancellationToken, Task<NetworkMutationInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken) =>
        ChangeAttachmentAsync(NetworkAttachmentAction.Disconnect, request, confirm, execute, read, capabilities, cancellationToken);

    /// <summary>
    /// Reviews, changes and then reads the list once. It runs while the window is busy, so it never asks whether the
    /// menu is enabled; the page checked that before the dialog opened. Cancel in the review changes nothing and leaves
    /// no result. The result says what the list showed afterwards, and never claims more than that.
    /// </summary>
    private async Task<bool> ChangeAttachmentAsync(
        NetworkAttachmentAction action,
        NetworkAttachmentRequest request,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<NetworkAttachmentPlan, NetworkAttachmentConsent, CancellationToken, Task<NetworkMutationExecutionResult>> execute,
        Func<CancellationToken, Task<NetworkMutationInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (request.Action != action)
            throw new ArgumentException("The request is for the other action.", nameof(request));
        DeleteStatus = "";
        Outcome.Dismiss();
        unconfirmedCreate = null;
        unconfirmedAttachment = null;

        NetworkAttachmentPlan? plan = null;
        if (IsListUsableForChanges && mutationInventory is not null)
        {
            try
            {
                plan = NetworkAttachmentPlanner.Plan(mutationInventory, request, capabilities);
            }
            catch (ArgumentException)
            {
            }
        }

        if (plan is not { IsExecutable: true })
        {
            Outcome.Show(NotChanged(action, plan, capabilities), connectedSession);
            return false;
        }

        if (!await confirm(NetworkConsentText.Attachment(strings, plan), cancellationToken))
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (connectedSession != plan.Session || reader?.Target != plan.Session)
        {
            Outcome.Show(NotChanged(action, null, capabilities), connectedSession);
            return false;
        }

        NetworkMutationExecutionResult result;
        try
        {
            result = await execute(plan, new(plan.Session, plan.Request), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CommandNotStartedException stopped)
        {
            // A check ended it before the command, so nothing was changed and there is no list to read again. A refusal
            // of WSLc because of policy says so in its own words.
            Outcome.Show(CommandNotStartedText.Report(
                strings, action == NetworkAttachmentAction.Connect ? "NetworksConnectFailed" : "NetworksDisconnectFailed",
                stopped), connectedSession);
            return false;
        }
        catch
        {
            result = new(NetworkMutationStatus.Unknown, false, "");
        }

        var refresh = InventoryRefresh.Succeeded;
        bool? observed = null;
        try
        {
            State = NetworkInventoryState.Reading;
            Status = strings.GetString("NetworksLoading");
            var refreshed = await read(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (refreshed.Session != plan.Session ||
                connectedSession != plan.Session || reader?.Target != plan.Session)
                throw new InvalidOperationException("The connected session changed during refresh.");
            ApplyMutation(refreshed, capabilities);
            observed = ObservedAttachment(refreshed, request);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            ClearInventory();
            State = NetworkInventoryState.Failed;
            Status = strings.GetString("NetworksReadFailed");
            refresh = InventoryRefresh.Failed;
        }

        var wanted = action == NetworkAttachmentAction.Connect;
        // Does the list that was read after the command show the state that was asked for? Null: it can't say.
        bool? asked = observed is { } now ? now == wanted : null;
        var succeeded = result.Status == NetworkMutationStatus.Succeeded;
        var notListed = succeeded && asked == false;
        // A result that the list hasn't settled keeps its names, so a later read can say what it found.
        unconfirmedAttachment = result.Status is NetworkMutationStatus.Succeeded or NetworkMutationStatus.Unknown &&
            (asked is null || notListed)
            ? (request, plan.ContainerName, plan.NetworkName, result.Status)
            : null;
        // "The list doesn't show it yet" has its own way forward: read the list again.
        Outcome.Show(AttachmentReport(action, result.Status, plan.ContainerName, plan.NetworkName, asked),
            plan.Session, notListed ? InventoryRefresh.NotRun : refresh);
        return succeeded && asked == true;
    }

    // Is the container on the network, according to this list? Null when the list can't tell.
    private static bool? ObservedAttachment(NetworkMutationInventory list, NetworkAttachmentRequest request)
    {
        var network = list.Items.Select(item => item.Network)
            .FirstOrDefault(item => string.Equals(item.Id, request.NetworkId, StringComparison.Ordinal));
        var container = list.Containers?.FirstOrDefault(item =>
            string.Equals(item.Id, request.ContainerId, StringComparison.Ordinal));
        return network is null || container is null ? null : NetworkAttachments.IsAttached(network, container);
    }

    // What PodWin can say about a change: what WSLc answered, and what the list showed afterwards.
    private OperationReport AttachmentReport(
        NetworkAttachmentAction action, NetworkMutationStatus status, string container, string network, bool? asked)
    {
        var connect = action == NetworkAttachmentAction.Connect;
        string Format(string key) => string.Format(CultureInfo.CurrentCulture, strings.GetString(key), container, network);
        return status switch
        {
            NetworkMutationStatus.Succeeded when asked == false => new(OperationResult.NeedsAttention,
                Format(connect ? "NetworksConnectNotListedTitle" : "NetworksDisconnectNotListedTitle")),
            NetworkMutationStatus.Succeeded => new(OperationResult.Succeeded,
                Format(connect ? "NetworksConnectSucceeded" : "NetworksDisconnectSucceeded")),
            NetworkMutationStatus.Unknown when asked is { } done => new(OperationResult.Unknown,
                strings.GetString("OutcomeUnknownTitle"),
                Format(connect
                    ? done ? "NetworksConnectUnknownDone" : "NetworksConnectUnknownNotDone"
                    : done ? "NetworksDisconnectUnknownDone" : "NetworksDisconnectUnknownNotDone")),
            NetworkMutationStatus.Unknown => OperationReport.Unknown(strings, container),
            NetworkMutationStatus.NotAttempted => new(OperationResult.NotStarted,
                strings.GetString(connect ? "NetworksConnectFailed" : "NetworksDisconnectFailed"),
                strings.GetString("NetworksAttachChangedDetail")),
            _ => OperationReport.Failed(strings, connect ? "NetworksConnectFailed" : "NetworksDisconnectFailed", container)
        };
    }

    private OperationReport NotChanged(
        NetworkAttachmentAction action, NetworkAttachmentPlan? plan, RuntimeCapabilityContext capabilities)
    {
        var connect = action == NetworkAttachmentAction.Connect;
        var detail = plan is not null && plan.Blocks.Any(block => block.Code == NetworkAttachmentBlockCode.CapabilityUnavailable)
            ? strings.GetString(ResourceCreationCapability.Evaluate(capabilities).ClientTooOld
                ? "NetworksAttachUnavailableVersion"
                : "NetworksAttachUnavailableCapability")
            : strings.GetString("NetworksAttachNotStartedDetail");
        return new(OperationResult.NotStarted,
            strings.GetString(connect ? "NetworksConnectFailed" : "NetworksDisconnectFailed"), detail);
    }

    // A later read of the same session settles a result that the first read couldn't.
    private OperationReport? ObservedResult(RuntimeSession read)
    {
        if (ObservedCreate(read) is { } created)
            return created;
        if (unconfirmedAttachment is not { } pending || read != connectedSession || mutationInventory is null ||
            ObservedAttachment(mutationInventory, pending.Request) is not { } now)
            return null;
        return AttachmentReport(pending.Request.Action, pending.Status, pending.Container, pending.Network,
            now == (pending.Request.Action == NetworkAttachmentAction.Connect));
    }

    // Whether one action is open for one network, and if not, why. An endpoint names its container. A closed action
    // always carries a reason, so that no menu item or button is off without saying why.
    private (bool Can, string Reason) AttachmentAvailability(
        string networkId, NetworkAttachmentAction action, string? endpointContainerId = null)
    {
        var stale = (Can: false, Reason: strings.GetString("NetworksAttachUnavailableList"));
        if (connectedSession is null || connectedSession != reader?.Target)
            return (false, strings.GetString("NetworksAttachUnavailableDisconnected"));
        if (!IsListUsableForChanges || IsBusy || mutationInventory is null || mutationCapabilities is null)
            return stale;
        var capability = ResourceCreationCapability.Evaluate(mutationCapabilities);
        if (!capability.IsAvailable)
            return (false, strings.GetString(capability.ClientTooOld
                ? "NetworksAttachUnavailableVersion"
                : "NetworksAttachUnavailableCapability"));
        if (mutationInventory.Containers is not { } containers)
            return (false, strings.GetString("NetworksAttachUnavailableContainers"));
        var network = mutationInventory.Items.Select(item => item.Network)
            .FirstOrDefault(item => string.Equals(item.Id, networkId, StringComparison.Ordinal));
        if (network is null)
            return stale;
        if (NetworkAttachments.IsHostOrNone(network.Name))
            return (false, strings.GetString("NetworksAttachUnavailableBuiltIn"));

        if (endpointContainerId is not null)
        {
            NetworkAttachmentPlan plan;
            try
            {
                plan = NetworkAttachmentPlanner.Plan(
                    mutationInventory, new(NetworkAttachmentAction.Disconnect, network.Id, endpointContainerId), mutationCapabilities);
            }
            catch (ArgumentException)
            {
                return stale;
            }

            return plan.IsExecutable
                ? (true, "")
                : (false, strings.GetString(plan.Blocks.Any(block => block.Code == NetworkAttachmentBlockCode.UnknownContainer)
                    ? "NetworksEndpointDisconnectUnavailableUnknown"
                    : "NetworksAttachUnavailableOther"));
        }

        var connect = action == NetworkAttachmentAction.Connect;
        var any = connect
            ? containers.Any(container => !NetworkAttachments.IsAttached(network, container) &&
                NetworkAttachments.UsesOwnNetwork(container.NetworkMode))
            : containers.Any(container => NetworkAttachments.IsAttached(network, container));
        if (any)
            return (true, "");
        // The network lists endpoints, so "no container" would be wrong when none of them is in the session's list.
        if (!connect && network.Containers.Count > 0)
            return (false, strings.GetString("NetworksDisconnectUnavailableUnlisted"));
        return (false, strings.GetString(connect ? "NetworksConnectUnavailableNone" : "NetworksDisconnectUnavailableNone"));
    }
}
