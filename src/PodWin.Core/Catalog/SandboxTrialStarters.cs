using System.Collections.Immutable;
using PodWin.Core.Policy;

namespace PodWin.Core.Catalog;

/// <summary>What the starters list shows for the sandbox trial of one starter.</summary>
public enum SandboxTrialOffer
{
    /// <summary>The starter is not marked <c>sandboxFriendly</c>, or its image is not on this PC yet. Nothing is shown.</summary>
    NotOffered,

    /// <summary>The image is there, but it is not built for the processor of this PC. The notice is shown and the trial is not.</summary>
    ArchitectureNotice,

    /// <summary>The image is there and runs on this PC. The link to the trial is shown.</summary>
    Offered
}

/// <summary>
/// The starters of the catalog that are marked <c>sandboxFriendly</c>, found by the reference of an image, and what a starter
/// shows for the trial. The starters list of the Pull image dialog uses it to offer the trial of a starter whose image is already
/// on this PC. The menu of the Images page starts the trial from the row's own image and refuses an image that is built for
/// another processor (<see cref="ImageHostSupport"/>), which is the same fact that <see cref="OfferFor"/> reads for a starter.
/// </summary>
public sealed class SandboxTrialStarters
{
    private readonly ImmutableDictionary<string, StarterImageItem> friendly;

    public SandboxTrialStarters(SafeStartersCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var builder = ImmutableDictionary.CreateBuilder<string, StarterImageItem>(StringComparer.Ordinal);
        foreach (var item in catalog.Items.Where(item => item.SandboxFriendly))
            if (Canonical(item.PullReference) is { } key)
                builder.TryAdd(key, item);
        friendly = builder.ToImmutable();
    }

    public static SandboxTrialStarters Empty { get; } = new(new("1.0", "0000-00-00", [], []));

    /// <summary>
    /// The starter marked <c>sandboxFriendly</c> whose image has this reference, or null. The match is exact: the same registry,
    /// the same repository and the same tag, with Docker Hub written however Docker writes it, so <c>alpine:latest</c> and
    /// <c>docker.io/library/alpine:latest</c> are one reference. A reference with a digest, and a tag that no starter names,
    /// have no match, because neither is the starter's image.
    /// </summary>
    public StarterImageItem? Find(string? reference) =>
        Canonical(reference) is { } key && friendly.TryGetValue(key, out var starter) ? starter : null;

    public bool IsSandboxFriendly(string? reference) => Find(reference) is not null;

    /// <summary>
    /// What a starter shows for the trial: the link once its image is on this PC, the architecture notice instead when that
    /// image is not built for this PC, and nothing for a starter that is not marked or whose image is not there yet.
    /// </summary>
    public static SandboxTrialOffer OfferFor(StarterImageItem starter, bool imageIsPresent, RuntimeArchitecture host)
    {
        ArgumentNullException.ThrowIfNull(starter);
        if (!starter.SandboxFriendly || !imageIsPresent)
            return SandboxTrialOffer.NotOffered;
        return StarterCompatibility.For(starter, host) == ArchitectureSupport.NotSupported
            ? SandboxTrialOffer.ArchitectureNotice
            : SandboxTrialOffer.Offered;
    }

    // registry/path:tag with the defaults written out: docker.io, library/ for an official image, and latest.
    internal static string? Canonical(string? reference)
    {
        if (!ImageReferenceValidator.IsValid(reference) || reference!.Contains('@', StringComparison.Ordinal))
            return null;
        var name = reference;
        var tag = "latest";
        var colon = name.LastIndexOf(':');
        if (colon > name.LastIndexOf('/'))
        {
            tag = name[(colon + 1)..];
            name = name[..colon];
        }
        var registry = RegistryServer.FromReference(name);
        var slash = name.IndexOf('/');
        var path = slash >= 0 && name[..slash] is var first && (first == registry || first == "index.docker.io")
            ? name[(slash + 1)..]
            : name;
        if (registry == RegistryServer.DockerHub && !path.Contains('/', StringComparison.Ordinal))
            path = "library/" + path;
        return $"{registry}/{path}:{tag}";
    }
}
