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
    // WSLc accepted this start, but no list has shown yet whether the container kept running.
    private ContainerSummary? unconfirmedStart;

    /// <summary>Why an action could not start. What an action did is in <see cref="Outcome"/>.</summary>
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
        Outcome.SetConnectedSession(connectedSession);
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

    public string MutationUnavailableReasonText(ContainerSummary row)
    {
        var reasons = new List<string>();
        foreach (var action in Enum.GetValues<ContainerMutationAction>())
        {
            var reason = MutationUnavailableReason(row, action);
            if (reason.Length == 0)
                return "";
            reasons.Add(reason);
        }
        return string.Join(Environment.NewLine, reasons.Distinct(StringComparer.Ordinal));
    }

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
        var capability = RuntimeCapabilities.Evaluate(
            mutationCapabilities, RuntimeOperation.ContainerCreateStartStopDelete);
        if (!capability.IsAvailable)
            return string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ContainersActionUnavailableCapability"),
                string.Join(" ", capability.UnavailableReasons));
        if (!RuntimeCapabilities.IsReviewedClientVersion(mutationCapabilities.ClientVersion))
            return strings.GetString("ContainersActionUnavailableClient");
        if (action == ContainerMutationAction.Start &&
            !ContainerMutationConsentText.IsStopped(row))
            return strings.GetString("ContainersActionUnavailableNotStopped");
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
        CancellationToken cancellationToken,
        Action<Inventory>? publishRefreshedInventory = null)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        ContainerActionStatus = "";
        unconfirmedStart = null;
        Outcome.Dismiss();
        var matchingTargets = Items.Where(item =>
            ReferenceEquals(item, row) || string.Equals(item.Id, row.Id, StringComparison.Ordinal)).ToArray();
        var target = matchingTargets.Length == 1 ? matchingTargets[0] : null;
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

        var shells = ShellCountsFor(session, target.Id);
        var prompt = action switch
        {
            ContainerMutationAction.Start => ContainerMutationConsentText.Start(strings, session, target),
            ContainerMutationAction.Stop => ContainerMutationConsentText.Stop(strings, session, target, shells),
            ContainerMutationAction.Restart => ContainerMutationConsentText.Restart(strings, session, target, shells),
            ContainerMutationAction.Delete => ContainerMutationConsentText.Remove(strings, session, target, shells),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var options = await confirm(prompt, cancellationToken);
        if (options is null)
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        var confirmedMatches = Items.Where(item =>
            string.Equals(item.Id, target.Id, StringComparison.Ordinal)).ToArray();
        var confirmedReason = MutationUnavailableReason(
            target, action,
            InventoryState == ContainerInventoryState.Ready &&
            confirmedMatches.Length == 1 &&
            ReferenceEquals(confirmedMatches[0], target) &&
            visibleRows.Contains(target) &&
            uniqueContainerIds.Contains(target.Id));
        if (confirmedReason.Length > 0 ||
            mutationSession != session ||
            inventorySession != session ||
            mutationCapabilities != capabilities)
        {
            ContainerActionStatus = confirmedReason.Length > 0
                ? confirmedReason
                : strings.GetString("ContainersActionUnavailableDisconnected");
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
        catch (Exception exception) when (
            PolicyRefusal.Report(strings, VerbKey(action) + "Failed", exception) is { } refusal)
        {
            // WSLc refused at its first call, before it ran anything, and it says why. Like a check that ends a command
            // first, this changed nothing, and WSLc would refuse the read too, so no list is read again.
            Outcome.Show(refusal, session);
            return false;
        }
        catch
        {
            status = ContainerLifecycleItemStatus.Unknown;
        }

        var report = MutationReport(action, status, target);
        try
        {
            var refreshed = await ReadInventoryAsync(read, cancellationToken);
            if (mutationSession != session || inventorySession != session)
                throw new InvalidOperationException("The connected session changed during refresh.");
            publishRefreshedInventory?.Invoke(refreshed);
            if (action == ContainerMutationAction.Start && report.Result == OperationResult.Succeeded)
                report = StartReport(target, refreshed.Containers);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            if (action == ContainerMutationAction.Start && report.Result == OperationResult.Succeeded)
                unconfirmedStart = target;
            Outcome.Show(report, session, InventoryRefresh.Failed);
            return false;
        }

        Outcome.Show(report, session, InventoryRefresh.Succeeded);
        return report.Result == OperationResult.Succeeded;
    }

    private OperationReport MutationReport(
        ContainerMutationAction action, ContainerLifecycleItemStatus status, ContainerSummary target)
    {
        var verb = VerbKey(action);
        return status switch
        {
            ContainerLifecycleItemStatus.Succeeded =>
                new(OperationResult.Succeeded, strings.GetString(verb + "Succeeded")),
            ContainerLifecycleItemStatus.Unknown => OperationReport.Unknown(strings, TargetName(target)),
            ContainerLifecycleItemStatus.NotAttempted => new(
                OperationResult.NotStarted, strings.GetString(verb + "Failed"), strings.GetString("OutcomeNothingChanged")),
            _ => OperationReport.Failed(strings, verb + "Failed", TargetName(target))
        };
    }

    private static string VerbKey(ContainerMutationAction action) => action switch
    {
        ContainerMutationAction.Start => "ContainersStart",
        ContainerMutationAction.Stop => "ContainersStop",
        ContainerMutationAction.Restart => "ContainersRestart",
        _ => "ContainersDelete"
    };

    // WSLc accepts a start before the container has proved that it can run, so only the list can confirm it.
    private OperationReport StartReport(ContainerSummary target, IReadOnlyList<ContainerSummary> rows)
    {
        var observed = rows.Where(item => string.Equals(item.Id, target.Id, StringComparison.Ordinal)).ToArray();
        if (observed.Length != 1)
            return OperationReport.Unknown(strings, TargetName(target));
        return ContainerMutationConsentText.IsRunning(observed[0])
            ? new(OperationResult.Succeeded, strings.GetString("ContainersStartSucceeded"))
            : ContainerMutationConsentText.IsStopped(observed[0])
                ? new(OperationResult.NeedsAttention, strings.GetString("ContainersStartExitedTitle"),
                    strings.GetString("ContainersStartExited"))
                : OperationReport.Unknown(strings, TargetName(target));
    }

    private static string TargetName(ContainerSummary target) =>
        string.IsNullOrWhiteSpace(target.Name) ? ShortId(target.Id) : target.Name;
}
