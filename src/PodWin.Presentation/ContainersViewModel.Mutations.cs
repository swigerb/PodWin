using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ContainersViewModel
{
    private RuntimeSession? mutationSession;
    private RuntimeSession? inventorySession;
    private RuntimeCapabilityContext? mutationCapabilities;
    private HashSet<string> managedContainerIds = new(StringComparer.Ordinal);
    private (ContainerSummary Row, ContainerMutationAction Action)? requestedMutation;

    [ObservableProperty]
    public partial string ContainerActionStatus { get; private set; } = "";

    public void SetMutationContext(
        RuntimeSession? connectedSession,
        RuntimeSession? readSession,
        RuntimeCapabilityContext? capabilities)
    {
        var changed = mutationSession != connectedSession ||
            inventorySession != readSession ||
            mutationCapabilities != capabilities;
        mutationSession = connectedSession;
        inventorySession = readSession;
        mutationCapabilities = capabilities;
        if (changed)
            ContainerActionStatus = "";
        OnPropertyChanged(nameof(CanUseRows));
    }

    public void SetManagedContainerIds(IEnumerable<string> containerIds)
    {
        ArgumentNullException.ThrowIfNull(containerIds);
        var next = containerIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.Ordinal);
        if (!managedContainerIds.SetEquals(next))
        {
            managedContainerIds = next;
            OnPropertyChanged(nameof(Items));
        }
    }

    public bool CanMutate(ContainerSummary row, ContainerMutationAction action) =>
        CanUseIdentity(row) && string.IsNullOrEmpty(MutationUnavailableReason(row, action));

    public void RequestMutation(ContainerSummary row, ContainerMutationAction action)
    {
        if (CanMutate(row, action))
            requestedMutation = (row, action);
    }

    public ContainerMutationAction? TakeRequestedMutation(ContainerSummary row)
    {
        if (requestedMutation is not { } request ||
            !ReferenceEquals(request.Row, row) && request.Row != row)
            return null;
        requestedMutation = null;
        return request.Action;
    }

    public string MutationUnavailableReason(
        ContainerSummary row, ContainerMutationAction action)
        => MutationUnavailableReason(row, action, CanUseIdentity(row));

    public string MutationUnavailableReasonText(ContainerSummary row) =>
        string.Join(Environment.NewLine, Enum.GetValues<ContainerMutationAction>()
            .Select(action => MutationUnavailableReason(row, action))
            .Where(reason => reason.Length > 0)
            .Distinct(StringComparer.Ordinal));

    private string MutationUnavailableReason(
        ContainerSummary row, ContainerMutationAction action, bool currentIdentity)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!currentIdentity || row.Id.Length != 64 ||
            row.Id.Any(character => !char.IsAsciiHexDigit(character)))
            return strings.GetString("ContainersActionUnavailableIdentity");
        if (managedContainerIds.Contains(row.Id))
            return strings.GetString("ContainersActionUnavailableManaged");
        if (mutationCapabilities is null ||
            inventorySession is null || mutationSession != inventorySession)
            return strings.GetString("ContainersActionUnavailableDisconnected");
        if (mutationCapabilities.Architecture == RuntimeArchitecture.Arm64)
            return strings.GetString("ContainersActionUnavailableArm64");
        var capability = RuntimeCapabilities.Evaluate(
            mutationCapabilities, RuntimeOperation.ContainerCreateStartStopDelete);
        if (!capability.IsAvailable)
            return string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ContainersActionUnavailableCapability"),
                string.Join(" ", capability.UnavailableReasons));
        if (!RuntimeCapabilities.IsReviewedClientVersion(mutationCapabilities.ClientVersion))
            return strings.GetString("ContainersActionUnavailableClient");
        if (action == ContainerMutationAction.Stop &&
            !ContainerMutationConsentText.IsRunning(row))
            return strings.GetString("ContainersActionUnavailableNotRunning");
        return "";
    }

    public async Task<bool> MutateAsync(
        ContainerSummary row,
        ContainerMutationAction action,
        Func<ContainerMutationPrompt, CancellationToken,
            Task<ContainerMutationOptions?>> confirm,
        Func<RuntimeSession, ContainerMutationAction, string, ContainerMutationOptions,
            RuntimeCapabilityContext, CancellationToken,
            Task<ContainerLifecycleItemStatus>> execute,
        Func<CancellationToken, Task<Inventory>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        ContainerActionStatus = "";
        var target = Items.SingleOrDefault(item =>
            ReferenceEquals(item, row) || string.Equals(item.Id, row.Id, StringComparison.Ordinal));
        var reason = target is null
            ? strings.GetString("ContainersActionUnavailable")
            : MutationUnavailableReason(
                target, action,
                InventoryState == ContainerInventoryState.Ready &&
                visibleRows.Contains(target) &&
                uniqueContainerIds.Contains(target.Id));
        if (target is null || reason.Length > 0 ||
            mutationSession is not { } session ||
            mutationCapabilities is not { } capabilities)
        {
            ContainerActionStatus = reason;
            return false;
        }

        var prompt = action switch
        {
            ContainerMutationAction.Stop => ContainerMutationConsentText.Stop(strings, session, target),
            ContainerMutationAction.Restart => ContainerMutationConsentText.Restart(strings, session, target),
            ContainerMutationAction.Delete => ContainerMutationConsentText.Remove(strings, session, target),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var options = await confirm(prompt, cancellationToken);
        if (options is null)
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (mutationSession != session || inventorySession != session)
        {
            ContainerActionStatus = strings.GetString("ContainersActionUnavailableDisconnected");
            return false;
        }

        ContainerLifecycleItemStatus status;
        try
        {
            status = await execute(
                session, action, target.Id, options.Value, capabilities, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            status = ContainerLifecycleItemStatus.Unknown;
        }

        try
        {
            var refreshed = await ReadInventoryAsync(read, cancellationToken);
            if (mutationSession != session || inventorySession != session)
                throw new InvalidOperationException("The connected session changed during refresh.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            ContainerActionStatus = strings.GetString(status == ContainerLifecycleItemStatus.Succeeded
                ? "ContainersActionRefreshUnknown"
                : "ContainersActionOutcomeUnknown");
            return false;
        }

        ContainerActionStatus = strings.GetString(status switch
        {
            ContainerLifecycleItemStatus.Succeeded => action switch
            {
                ContainerMutationAction.Stop => "ContainersStopSucceeded",
                ContainerMutationAction.Restart => "ContainersRestartSucceeded",
                _ => "ContainersDeleteSucceeded"
            },
            ContainerLifecycleItemStatus.Unknown => "ContainersActionOutcomeUnknown",
            _ => "ContainersActionFailed"
        });
        return status == ContainerLifecycleItemStatus.Succeeded;
    }
}
