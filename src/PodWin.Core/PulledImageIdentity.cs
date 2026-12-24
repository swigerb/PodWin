namespace PodWin.Core;

/// <summary>Why a pulled image could not be named in a list of images.</summary>
public enum PulledImageProblem
{
    None,

    /// <summary>The reference has a digest, or no repository or tag, so no row can be said to be exactly it.</summary>
    ReferenceNotSupported,

    /// <summary>No row of the list has the repository and tag of the reference.</summary>
    NoRow,

    /// <summary>More than one row has them, so PodWin can't say which one the pull produced.</summary>
    MoreThanOneRow,

    /// <summary>The only row has an ID that is not a full <c>sha256:</c> digest, so it can't pin the image.</summary>
    IdNotFullDigest
}

/// <summary>The row of the list that a pull produced, or the reason that none can be named.</summary>
public sealed record PulledImageMatch(ImageSummary? Image, PulledImageProblem Problem)
{
    public bool IsIdentified => Image is not null;
}

/// <summary>
/// Finds the image that a pull produced in a list that was read after it: the one row whose repository and tag are exactly the
/// reference that was pulled, with a full digest for its ID. The Docker engine inside WSLc lists an image of Docker Hub in its
/// short form (<c>nginx:alpine</c>) and any other registry in full, so both sides are first written the way Docker does it:
/// the registry in front, <c>docker.io</c> for a name that has none, <c>library/</c> for an official image, and <c>latest</c>
/// for a missing tag. After that the two have to be equal, character for character. A row of another registry, another
/// repository or another tag is never taken, and neither is one of two rows that look the same.
/// </summary>
public static class PulledImageIdentity
{
    private const string dockerHub = "docker.io";
    private const string legacyDockerHub = "index.docker.io";
    private const string localhost = "localhost";
    private const string officialPrefix = "library/";

    public static PulledImageMatch Find(string pulledReference, IReadOnlyList<ImageSummary> images)
    {
        ArgumentNullException.ThrowIfNull(pulledReference);
        ArgumentNullException.ThrowIfNull(images);

        if (Canonical(pulledReference) is not { } wanted)
            return new(null, PulledImageProblem.ReferenceNotSupported);

        var rows = images
            .Where(image => !image.IsDangling && Canonical(image.Repository, image.Tag) == wanted)
            .Take(2)
            .ToArray();
        return rows.Length switch
        {
            0 => new(null, PulledImageProblem.NoRow),
            1 when !ImageUsage.IsFullDigest(rows[0].Id) => new(null, PulledImageProblem.IdNotFullDigest),
            1 => new(rows[0], PulledImageProblem.None),
            _ => new(null, PulledImageProblem.MoreThanOneRow)
        };
    }

    /// <summary>
    /// The reference as Docker writes it in full, <c>docker.io/library/nginx:alpine</c>, or null for a reference that has a digest
    /// or lacks a repository or a tag.
    /// </summary>
    public static string? Canonical(string reference)
    {
        if (string.IsNullOrEmpty(reference) || reference.Contains('@', StringComparison.Ordinal))
            return null;

        // A colon after the last slash starts the tag. One before it belongs to the registry, as in localhost:5000/app.
        var colon = reference.LastIndexOf(':');
        return colon > reference.LastIndexOf('/')
            ? Canonical(reference[..colon], reference[(colon + 1)..])
            : Canonical(reference, "latest");
    }

    private static string? Canonical(string repository, string tag)
    {
        if (repository.Length == 0 || tag.Length == 0 || repository == "<none>" || tag == "<none>" ||
            tag.StartsWith("sha256:", StringComparison.Ordinal))
            return null;
        return Normalize(repository) + ":" + tag;
    }

    // The rules of Docker's reference normalization, which WSLc follows: https://github.com/distribution/reference
    private static string Normalize(string repository)
    {
        var slash = repository.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0)
            return $"{dockerHub}/{officialPrefix}{repository}";

        var domain = repository[..slash];
        var path = repository[(slash + 1)..];
        if (domain == legacyDockerHub)
            domain = dockerHub;
        else if (domain != localhost && domain.AsSpan().IndexOfAny('.', ':') < 0 && !domain.Any(char.IsUpper))
        {
            // The first part is not a registry. It is the first part of a path on Docker Hub.
            domain = dockerHub;
            path = repository;
        }

        if (domain == dockerHub && !path.Contains('/', StringComparison.Ordinal))
            path = officialPrefix + path;
        return $"{domain}/{path}";
    }
}
