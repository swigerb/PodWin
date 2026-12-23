namespace PodWin.Core;

/// <summary>Observational evidence only, never permission to remove or prune a volume.</summary>
public sealed record VolumeInventory(
    RuntimeSession Session,
    IReadOnlyList<VolumeInventoryItem> Items,
    DateTimeOffset CapturedAt,
    string? UsageUnavailableReason);

/// <param name="ReferencingContainerCount">
/// Includes stopped containers. Null means unknown; zero means no references observed, not safe to delete.
/// </param>
public sealed record VolumeInventoryItem(VolumeSummary Volume, int? ReferencingContainerCount);

public sealed partial class WslcClient
{
    /// <summary>
    /// Low-level read for an owner-held helper after exact-target consent and authoritative Running.
    /// Capabilities alone do not prove consent or VM state; these reads can activate its VM.
    /// The sequential CLI observations are not an atomic snapshot or a deletion safety check.
    /// </summary>
    public async Task<VolumeInventory> ReadVolumeInventoryAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var operation in new[] { RuntimeOperation.Inventory, RuntimeOperation.Inspect })
        {
            var capability = RuntimeCapabilities.Evaluate(context, operation);
            if (!capability.IsAvailable)
                throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));
        }

        var volumes = await ReadVolumesAsync(session, cancellationToken).ConfigureAwait(false);
        var names = volumes.Select(volume => volume.Name).ToHashSet(StringComparer.Ordinal);
        if (names.Count != volumes.Count || names.Any(name => name.StartsWith('-')))
            throw new FormatException("WSLc returned ambiguous or invalid volume identities; no result was applied.");

        Dictionary<string, HashSet<string>> references = names.ToDictionary(
            name => name, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var complete = volumes.All(volume => IsReferenceResolvable(volume.Driver) && volume.Scope == "local");
        try
        {
            var result = await RunVolumeReadAsync(
                ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
                cancellationToken).ConfigureAwait(false);
            var containers = WslcJson.ParseContainers(result.StandardOutput);
            var ids = containers.Select(container => container.Id).ToHashSet(StringComparer.Ordinal);
            if (ids.Count != containers.Count || ids.Any(id => id.StartsWith('-')))
                throw new FormatException("WSLc returned ambiguous or invalid container identities.");

            var inspections = await InspectContainersAsync(
                session, [.. containers.Select(container => container.Id)], cancellationToken)
                .ConfigureAwait(false);
            for (var index = 0; index < containers.Count; index++)
            {
                var container = containers[index];
                var inspected = inspections[index];
                foreach (var mount in inspected.Mounts)
                {
                    if (mount.Type == "volume" && references.TryGetValue(mount.Name, out var users))
                        users.Add(container.Id);
                    else if (mount.Type is not ("bind" or "tmpfs"))
                        complete = false;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            complete = false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new(session, Array.AsReadOnly(volumes.Select(volume => new VolumeInventoryItem(
            volume, complete ? references[volume.Name].Count : null)).ToArray()), DateTimeOffset.UtcNow,
            complete ? null : "Volume usage is unknown: a driver, scope, or mount reference could not be resolved.");
    }

    // A container refers to every one of these volumes as a named volume. WSLc 3.1.0 lists its own volumes as "guest" or
    // "vhd" (WSLCVolumeMetadata.h#L24-L28); "local" is what earlier fixtures and the Docker driver call them.
    private static bool IsReferenceResolvable(string driver) => driver is "local" or "guest" or "vhd";
}
