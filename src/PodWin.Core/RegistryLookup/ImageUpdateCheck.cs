using System.Collections.Immutable;
using PodWin.Core.Policy;

namespace PodWin.Core.RegistryLookup;

public enum ImageUpdateState
{
    /// <summary>The registry offers the same image for the platform of the local one.</summary>
    UpToDate,
    /// <summary>The registry offers another image under the tag.</summary>
    UpdateAvailable,
    /// <summary>The answer is not known, and <see cref="ImageUpdateResult.Reason"/> says why. It never stands for up to date.</summary>
    CannotTell
}

public enum ImageUpdateReason
{
    None,
    /// <summary>The tag changed, but nothing says whether it changed for the platform of the local image.</summary>
    PlatformNotCompared,
    /// <summary>The image has no name and tag to ask for.</summary>
    NoTag,
    /// <summary>WSLc has no digest of the registry for the image: it was built, loaded or only tagged on this PC.</summary>
    LocalImage,
    /// <summary>PodWin can't ask the registry of the image.</summary>
    UnknownRegistry,
    /// <summary>The policy of the person's organization blocks the registry.</summary>
    Blocked,
    /// <summary>The local image could not be read.</summary>
    NotRead,
    /// <summary>The registry gave no digest for the tag.</summary>
    NoDigest,
    /// <summary>The tag has no image any more for the platform of the local one.</summary>
    NoPlatform,
    /// <summary>The registry has no such repository or tag, or it is private.</summary>
    NotFound,
    Offline,
    TimedOut,
    RateLimited,
    /// <summary>
    /// The registry or the connection refused the request. Quay.io does this for a private repository and for one that is gone,
    /// and a registry with a problem of its own does it too.
    /// </summary>
    Refused,
    /// <summary>The registry redirected the request, or gave an answer that PodWin can't use.</summary>
    Failed
}

/// <param name="RetryAfter">When a registry that limits requests said to try again, if it did.</param>
public sealed record ImageUpdateResult(ImageUpdateState State, ImageUpdateReason Reason = ImageUpdateReason.None, TimeSpan? RetryAfter = null)
{
    public static ImageUpdateResult CannotTell(ImageUpdateReason reason, TimeSpan? retryAfter = null) =>
        new(ImageUpdateState.CannotTell, reason, retryAfter);

    /// <summary>Whether the failure is one of the registry and not of one image, so that the check doesn't ask it again.</summary>
    public static bool StopsRegistry(RegistryLookupException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Failure is RegistryFailure.Offline or RegistryFailure.TimedOut or RegistryFailure.RateLimited;
    }

    public static ImageUpdateResult From(RegistryLookupException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Failure switch
        {
            RegistryFailure.Offline => CannotTell(ImageUpdateReason.Offline),
            RegistryFailure.TimedOut => CannotTell(ImageUpdateReason.TimedOut),
            RegistryFailure.RateLimited => CannotTell(ImageUpdateReason.RateLimited, failure.RetryAfter),
            RegistryFailure.NotFound => CannotTell(ImageUpdateReason.NotFound),
            RegistryFailure.Refused => CannotTell(ImageUpdateReason.Refused),
            _ => CannotTell(ImageUpdateReason.Failed)
        };
    }
}

/// <summary>Where the tag of a local image comes from: the registry server, the repository on it and the tag.</summary>
public sealed record ImageUpdateSource(string Server, string Repository, string Tag)
{
    /// <summary>The source of a row of the image list, or null when the row has no name and tag that a registry could know.</summary>
    public static ImageUpdateSource? From(ImageSummary image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (ImageReferenceName.Listed(image) is null)
            return null;
        var (server, repository) = RegistryServer.Split(image.Repository);
        return RegistryGrammar.IsRepository(repository) && RegistryGrammar.IsTag(image.Tag)
            ? new(server, repository, image.Tag)
            : null;
    }

    /// <summary>
    /// The digests that WSLc recorded for this repository when the image was pulled. A digest of another repository says nothing
    /// about this one, so it is left out.
    /// </summary>
    public ImmutableArray<string> DigestsOf(ImageInspect image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var digests = ImmutableArray.CreateBuilder<string>();
        foreach (var entry in image.RepoDigests ?? [])
        {
            var at = entry?.IndexOf('@') ?? -1;
            if (at <= 0 || !RegistryGrammar.IsDigest(entry![(at + 1)..]))
                continue;
            if (RegistryServer.Split(entry[..at]) == (Server, Repository) && !digests.Contains(entry[(at + 1)..]))
                digests.Add(entry[(at + 1)..]);
        }
        return digests.ToImmutable();
    }
}

/// <summary>
/// Compares a local image with what its registry offers under its tag. It compares digests only: a date or a size never decides.
/// </summary>
public static class ImageUpdateCheck
{
    // An image that was pulled again and again keeps a digest for each time. Asking about the first few is enough to know.
    private const int maximumEarlierDigests = 3;

    /// <param name="digests">What <see cref="ImageUpdateSource.DigestsOf"/> gave for the local image.</param>
    /// <param name="offered">What the registry says about the tag now.</param>
    /// <param name="readEarlier">
    /// Reads the images behind an earlier digest of the repository, or is null for a registry that can't say. A tag of several
    /// platforms gets a new digest when any of them changes, so only this tells whether the platform of the local image did.
    /// </param>
    public static async Task<ImageUpdateResult> CompareAsync(
        ImmutableArray<string> digests, string os, string architecture, RegistryTagResult offered,
        Func<string, CancellationToken, Task<ImmutableArray<RegistryPlatform>>>? readEarlier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offered);
        if (digests.IsDefaultOrEmpty)
            return ImageUpdateResult.CannotTell(ImageUpdateReason.LocalImage);
        if (offered.Digest is null)
            return ImageUpdateResult.CannotTell(ImageUpdateReason.NoDigest);
        if (digests.Contains(offered.Digest))
            return new(ImageUpdateState.UpToDate);
        // The tag changed. Its registry names no platform, so nothing says what changed behind it.
        if (offered.Platforms.IsDefaultOrEmpty)
            return new(ImageUpdateState.UpdateAvailable, ImageUpdateReason.PlatformNotCompared);

        var now = Of(offered.Platforms, os, architecture);
        if (now.Length == 0)
            return ImageUpdateResult.CannotTell(ImageUpdateReason.NoPlatform);
        // The image can also have been pulled by the digest of its platform.
        if (now.Any(platform => platform.Digest is { } digest && digests.Contains(digest)))
            return new(ImageUpdateState.UpToDate);
        // A tag with this platform alone can get a new digest too while its image stays: a new attestation, or a platform that went.
        if (readEarlier is null || now.Any(platform => platform.Digest is null))
            return new(ImageUpdateState.UpdateAvailable, ImageUpdateReason.PlatformNotCompared);

        var reason = ImageUpdateReason.PlatformNotCompared;
        var offeredDigests = now.Select(platform => platform.Digest).ToHashSet();
        foreach (var digest in digests.Take(maximumEarlierDigests))
        {
            try
            {
                var earlier = Of(await readEarlier(digest, cancellationToken).ConfigureAwait(false), os, architecture);
                if (earlier.Length == 0 || earlier.Any(platform => platform.Digest is null))
                    continue;
                // A registry can list several variants of one architecture, and the local image doesn't say which one it is.
                // When only some of them changed, nothing says whether this one did.
                var kept = earlier.Count(platform => offeredDigests.Contains(platform.Digest));
                if (kept == earlier.Length)
                    return new(ImageUpdateState.UpToDate);
                if (kept == 0)
                    reason = ImageUpdateReason.None;
            }
            catch (RegistryLookupException failure)
            {
                // The tag did change. Without its earlier list, nothing says whether this platform did.
                if (ImageUpdateResult.StopsRegistry(failure))
                    break;
            }
        }
        return new(ImageUpdateState.UpdateAvailable, reason);
    }

    private static ImmutableArray<RegistryPlatform> Of(ImmutableArray<RegistryPlatform> platforms, string os, string architecture) =>
        platforms.IsDefaultOrEmpty
            ? []
            : [.. platforms.Where(platform =>
                string.Equals(platform.Os, os, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(platform.Architecture, architecture, StringComparison.OrdinalIgnoreCase))];
}
