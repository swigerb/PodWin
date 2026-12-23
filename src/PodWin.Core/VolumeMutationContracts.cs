namespace PodWin.Core;

public enum VolumeMutationKind { Remove, Prune }

public enum VolumeMutationBlockCode
{
    CapabilityUnavailable,
    UsageUnavailable,
    UsageUnknown,
    InUse
}

public sealed record VolumeMutationBlock(
    VolumeMutationBlockCode Code, string Message, string? VolumeName = null);

public sealed record VolumeMutationPreviewItem(string Name, int? ReferencingContainerCount);

public enum VolumeMutationItemStatus
{
    Succeeded,
    Failed,
    Unknown,
    NotAttempted
}

public sealed record VolumeMutationItemResult(
    string VolumeName, VolumeMutationItemStatus Status, string Message);

public sealed record VolumeMutationExecutionResult(
    IReadOnlyList<VolumeMutationItemResult> Items, bool WasCanceled);

public sealed class VolumeMutationConsent
{
    public VolumeMutationConsent(RuntimeSession session, IEnumerable<string> exactVolumeNames)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(exactVolumeNames);
        var names = exactVolumeNames.ToArray();
        if (names.Length == 0 || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new ArgumentException("Consent must name each exact volume once.", nameof(exactVolumeNames));
        foreach (var name in names)
            VolumeMutationCommandBuilder.ValidateVolumeName(name);

        Session = session;
        VolumeNames = Array.AsReadOnly(names);
    }

    public RuntimeSession Session { get; }
    public IReadOnlyList<string> VolumeNames { get; }
}

public interface IVolumeMutationPort
{
    Task<VolumeInventory> ReadVolumeInventoryAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken);

    Task<bool> RemoveVolumeAsync(
        RuntimeSession session, string exactVolumeName, RuntimeCapabilityContext context,
        CancellationToken cancellationToken);

    Task<ResourceCreatePortStatus> CreateVolumeAsync(
        RuntimeSession session, VolumeCreateRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken);
}

public sealed class VolumeMutationConsentRequiredException()
    : InvalidOperationException("Consent must name the exact session and exact volume names.");

public sealed class VolumeMutationPlan
{
    internal VolumeMutationPlan(
        VolumeMutationKind kind,
        RuntimeSession session,
        IReadOnlyList<VolumeMutationPreviewItem> preview,
        IReadOnlyList<VolumeMutationBlock> blockedReasons)
    {
        Id = Guid.NewGuid();
        Kind = kind;
        Session = session;
        Preview = Array.AsReadOnly(preview.ToArray());
        BlockedReasons = Array.AsReadOnly(blockedReasons.ToArray());
    }

    public Guid Id { get; }
    public VolumeMutationKind Kind { get; }
    public RuntimeSession Session { get; }
    public IReadOnlyList<VolumeMutationPreviewItem> Preview { get; }
    public IReadOnlyList<VolumeMutationBlock> BlockedReasons { get; }
    public bool IsExecutable => BlockedReasons.Count == 0 && Preview.Count > 0;
}
