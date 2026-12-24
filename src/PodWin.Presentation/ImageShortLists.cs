using System.Collections.Immutable;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record RecentImage(string Reference, DateTimeOffset PulledAt);

/// <summary>
/// The registries that a live lookup can contact, named by the host that the first-use notice of each registry names:
/// Microsoft Artifact Registry, Docker Hub and Quay.io. Docker Hub's pull-limit hosts belong to the same notice.
/// </summary>
public static class LookupHosts
{
    public const string MicrosoftArtifactRegistry = "mcr.microsoft.com";
    public const string DockerHub = "hub.docker.com";
    public const string Quay = "quay.io";

    public static ImmutableArray<string> All { get; } = [MicrosoftArtifactRegistry, DockerHub, Quay];

    /// <summary>Only these three exact, lower-case hosts are known; any other text is not.</summary>
    public static bool IsKnown(string? host) => host is not null && All.Contains(host, StringComparer.Ordinal);
}

/// <summary>
/// The last pulled references, newest first, the references that the person pinned, in the person's order, and the
/// registries that the person allowed live lookups for. Only a reference that passes PodWin's own pull validator is ever in
/// a list, and only a known host is ever allowed.
/// </summary>
public sealed record ImageShortLists(ImmutableArray<RecentImage> Recent, ImmutableArray<string> Pinned)
{
    public const int MaximumRecent = 20;
    public const int MaximumPinned = 50;

    public static ImageShortLists Empty { get; } = new([], []);

    /// <summary>
    /// The hosts of the registries that the person allowed, see <see cref="LookupHosts"/>. Adding, pinning, unpinning or
    /// clearing a recent or pinned list never changes them. Only <see cref="RevokeLookup"/> takes a permission back.
    /// </summary>
    public ImmutableArray<string> AllowedLookups { get; init; } = [];

    public bool CanPin => Pinned.Length < MaximumPinned;

    public bool IsLookupAllowed(string host) => LookupHosts.IsKnown(host) && AllowedLookups.Contains(host, StringComparer.Ordinal);

    /// <summary>Remembers that the person allowed live lookups at a registry. Allowing it again changes nothing.</summary>
    public ImageShortLists AllowLookup(string host)
    {
        if (!LookupHosts.IsKnown(host))
            throw new ArgumentException("The host is not one of the registries that a lookup can contact.", nameof(host));
        return IsLookupAllowed(host) ? this : this with { AllowedLookups = AllowedLookups.Add(host) };
    }

    /// <summary>Takes a permission back. A host that was not allowed changes nothing.</summary>
    public ImageShortLists RevokeLookup(string host) =>
        AllowedLookups.Contains(host, StringComparer.Ordinal)
            ? this with { AllowedLookups = [.. AllowedLookups.Where(allowed => allowed != host)] }
            : this;

    /// <summary>Puts a pulled reference first. A reference that is in the list already moves to the front.</summary>
    public ImageShortLists AddRecent(string reference, DateTimeOffset pulledAt)
    {
        Require(reference);
        return this with
        {
            Recent = [.. Recent.Where(item => item.Reference != reference).Prepend(new RecentImage(reference, pulledAt)).Take(MaximumRecent)]
        };
    }

    /// <summary>Adds a reference to the end of the pins. Pinning a pinned reference changes nothing.</summary>
    public ImageShortLists Pin(string reference)
    {
        Require(reference);
        if (Pinned.Contains(reference, StringComparer.Ordinal))
            return this;
        return CanPin ? this with { Pinned = Pinned.Add(reference) } : throw new InvalidOperationException("The pinned list is full.");
    }

    public ImageShortLists Unpin(string reference) =>
        this with { Pinned = [.. Pinned.Where(pinned => pinned != reference)] };

    private static void Require(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!ImageReferenceValidator.IsValid(reference))
            throw new ArgumentException("The reference is not a valid image reference.", nameof(reference));
    }
}
