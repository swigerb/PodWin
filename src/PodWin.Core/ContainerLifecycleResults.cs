namespace PodWin.Core;

public enum ContainerLifecycleItemStatus
{
    Succeeded,
    Failed,
    Unknown,
    NotAttempted
}

public enum ContainerLifecycleOverallStatus
{
    Succeeded,
    Failed,
    PartialFailure,
    Canceled
}

public sealed record ContainerLifecycleItemResult
{
    internal ContainerLifecycleItemResult(string containerId, ContainerLifecycleItemStatus status, string safeMessage)
    {
        ContainerId = containerId;
        Status = status;
        SafeMessage = safeMessage;
    }

    public string ContainerId { get; }
    public ContainerLifecycleItemStatus Status { get; }
    public string SafeMessage { get; }
}

public sealed class ContainerLifecycleBulkResult
{
    internal ContainerLifecycleBulkResult(IReadOnlyList<ContainerLifecycleItemResult> items, bool wasCanceled)
    {
        Items = Array.AsReadOnly(items.ToArray());
        WasCanceled = wasCanceled;
    }

    public IReadOnlyList<ContainerLifecycleItemResult> Items { get; }
    public bool WasCanceled { get; }

    public ContainerLifecycleOverallStatus Status
    {
        get
        {
            if (WasCanceled)
                return ContainerLifecycleOverallStatus.Canceled;
            if (Items.All(item => item.Status == ContainerLifecycleItemStatus.Succeeded))
                return ContainerLifecycleOverallStatus.Succeeded;
            if (Items.All(item => item.Status is ContainerLifecycleItemStatus.Failed or ContainerLifecycleItemStatus.Unknown))
                return ContainerLifecycleOverallStatus.Failed;
            return ContainerLifecycleOverallStatus.PartialFailure;
        }
    }

    public bool IsSuccess => Status == ContainerLifecycleOverallStatus.Succeeded;
}

/// <summary>
/// Aggregates per-container outcomes. The callback is an adapter seam; this class does not launch
/// processes. A canceled in-flight item is Unknown and later items are NotAttempted.
/// </summary>
public static class ContainerLifecycleBulkAggregator
{
    public static async Task<ContainerLifecycleBulkResult> ExecuteAsync(
        IReadOnlyList<string> containerIds,
        Func<string, CancellationToken, Task<ContainerLifecycleItemStatus>> executeAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(containerIds);
        ArgumentNullException.ThrowIfNull(executeAsync);
        var targets = containerIds.ToArray();
        if (targets.Length == 0)
            throw new ArgumentException("Select at least one container.", nameof(containerIds));

        HashSet<string> uniqueTargets = new(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            ContainerLifecycleCommandBuilder.ValidateContainerId(target);
            if (!uniqueTargets.Add(target))
                throw new ArgumentException("Select each container only once.", nameof(containerIds));
        }

        List<ContainerLifecycleItemResult> results = [];
        var wasCanceled = false;
        for (var index = 0; index < targets.Length; index++)
        {
            var target = targets[index];
            if (cancellationToken.IsCancellationRequested)
            {
                AddNotAttempted(results, targets, index);
                wasCanceled = true;
                break;
            }

            try
            {
                var status = await executeAsync(target, cancellationToken).ConfigureAwait(false);
                if (status is not (ContainerLifecycleItemStatus.Succeeded or
                    ContainerLifecycleItemStatus.Failed or ContainerLifecycleItemStatus.Unknown))
                    status = ContainerLifecycleItemStatus.Unknown;
                results.Add(new(target, status, SafeMessage(status)));
            }
            catch (OperationCanceledException)
            {
                results.Add(new(target, ContainerLifecycleItemStatus.Unknown, SafeMessage(ContainerLifecycleItemStatus.Unknown)));
                AddNotAttempted(results, targets, index + 1);
                wasCanceled = true;
                break;
            }
            catch (Exception)
            {
                results.Add(new(target, ContainerLifecycleItemStatus.Unknown, SafeMessage(ContainerLifecycleItemStatus.Unknown)));
            }
        }

        return new(results, wasCanceled);
    }

    private static void AddNotAttempted(List<ContainerLifecycleItemResult> results, string[] targets, int startIndex)
    {
        for (var index = startIndex; index < targets.Length; index++)
            results.Add(new(targets[index], ContainerLifecycleItemStatus.NotAttempted, SafeMessage(ContainerLifecycleItemStatus.NotAttempted)));
    }

    private static string SafeMessage(ContainerLifecycleItemStatus status) => status switch
    {
        ContainerLifecycleItemStatus.Succeeded => "The container operation succeeded.",
        ContainerLifecycleItemStatus.Failed => "The container operation failed.",
        ContainerLifecycleItemStatus.NotAttempted => "The container operation was not attempted.",
        _ => "The container operation outcome could not be confirmed."
    };
}
