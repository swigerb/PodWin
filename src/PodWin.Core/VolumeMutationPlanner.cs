namespace PodWin.Core;

public static class VolumeMutationPlanner
{
    public static VolumeMutationPlan CreateRemovePlan(
        VolumeInventory inventory,
        IEnumerable<string> exactVolumeNames,
        RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(exactVolumeNames);
        ValidateInventory(inventory);
        ArgumentNullException.ThrowIfNull(capabilities);
        string[] names = exactVolumeNames.ToArray();
        if (names.Length == 0)
            throw new ArgumentException("Select at least one volume.", nameof(exactVolumeNames));
        foreach (var name in names)
            VolumeMutationCommandBuilder.ValidateVolumeName(name);
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new ArgumentException("Select each volume only once.", nameof(exactVolumeNames));

        var known = inventory.Items.ToDictionary(item => item.Volume.Name, StringComparer.Ordinal);
        if (names.Any(name => !known.ContainsKey(name)))
            throw new ArgumentException("Every target must be an exact volume name in the inventory.", nameof(exactVolumeNames));

        List<VolumeMutationBlock> blocked = CapabilityBlocks(capabilities);
        if (inventory.UsageUnavailableReason is not null)
            blocked.Add(new(VolumeMutationBlockCode.UsageUnavailable,
                "Volume usage is incomplete; removal is blocked."));

        var preview = names.Select(name =>
        {
            var count = known[name].ReferencingContainerCount;
            if (count is null)
                blocked.Add(new(VolumeMutationBlockCode.UsageUnknown,
                    "Volume usage is unknown; removal is blocked.", name));
            else if (count > 0)
                blocked.Add(new(VolumeMutationBlockCode.InUse,
                    $"Referenced by {count} container(s); removal is blocked.", name));
            return new VolumeMutationPreviewItem(name, count);
        }).ToArray();

        return new(VolumeMutationKind.Remove, inventory.Session, preview, blocked);
    }

    public static VolumeMutationPlan CreatePrunePreview(
        VolumeInventory inventory, RuntimeCapabilityContext capabilities)
    {
        ValidateInventory(inventory);
        ArgumentNullException.ThrowIfNull(capabilities);
        List<VolumeMutationBlock> blocked = CapabilityBlocks(capabilities);
        if (inventory.UsageUnavailableReason is not null)
        {
            blocked.Add(new(VolumeMutationBlockCode.UsageUnavailable,
                "Volume usage is incomplete; prune is blocked."));
            return new(VolumeMutationKind.Prune, inventory.Session, [], blocked);
        }
        if (inventory.Items.Any(item => item.ReferencingContainerCount is null))
        {
            blocked.Add(new(VolumeMutationBlockCode.UsageUnknown,
                "At least one volume has unknown usage; prune is blocked."));
            return new(VolumeMutationKind.Prune, inventory.Session, [], blocked);
        }

        var preview = inventory.Items
            .Where(item => item.ReferencingContainerCount == 0)
            .OrderBy(item => item.Volume.Name, StringComparer.Ordinal)
            .Select(item => new VolumeMutationPreviewItem(item.Volume.Name, item.ReferencingContainerCount))
            .ToArray();
        return new(VolumeMutationKind.Prune, inventory.Session, preview, blocked);
    }

    internal static List<VolumeMutationBlock> CapabilityBlocks(RuntimeCapabilityContext capabilities)
    {
        List<VolumeMutationBlock> blocked = [];
        foreach (var operation in new[] { RuntimeOperation.VolumeRemove, RuntimeOperation.Inventory, RuntimeOperation.Inspect })
        {
            var capability = RuntimeCapabilities.Evaluate(capabilities, operation);
            blocked.AddRange(capability.UnavailableReasons.Select(reason =>
                new VolumeMutationBlock(VolumeMutationBlockCode.CapabilityUnavailable, reason)));
        }
        return blocked.DistinctBy(reason => reason.Message, StringComparer.Ordinal).ToList();
    }

    private static void ValidateInventory(VolumeInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(inventory.Items);
        ArgumentNullException.ThrowIfNull(inventory.Session);
        if (inventory.Session.Id < 0 || string.IsNullOrWhiteSpace(inventory.Session.Name) ||
            inventory.Session.Name.StartsWith('-') || inventory.Session.Name.Any(char.IsControl))
            throw new ArgumentException("Inventory must identify an exact existing session.", nameof(inventory));
        if (inventory.Items.Any(item => item is null || item.Volume is null ||
                string.IsNullOrWhiteSpace(item.Volume.Name) || item.Volume.Name.StartsWith('-') ||
                item.Volume.Name.Any(char.IsControl) || item.ReferencingContainerCount < 0))
            throw new ArgumentException("Inventory contains an invalid volume identity or usage count.", nameof(inventory));
        if (inventory.Items.Select(item => item.Volume.Name).Distinct(StringComparer.Ordinal).Count() != inventory.Items.Count)
            throw new ArgumentException("Inventory contains duplicate volume names.", nameof(inventory));
    }
}
