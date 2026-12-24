using PodWin.Core.Policy;

namespace PodWin.Core;

/// <summary>
/// The one place that says which spellings of an image name are the same name. The engine inside WSLc is Docker's. It reads
/// <c>nginx:latest</c>, <c>library/nginx:latest</c>, <c>docker.io/library/nginx:latest</c> and
/// <c>index.docker.io/library/nginx:latest</c> as one name and lists the short form, and a tag or a load that uses any of them
/// moves that one name. So every comparison of a name that a person typed, or that an archive holds, with a name in the list
/// first writes both the way the list does. A name on another registry is never rewritten: <c>quay.io/nginx:latest</c> and
/// <c>nginx:latest</c> stay two names, whatever their path.
/// </summary>
public static class ImageReferenceName
{
    private const string officialPath = "library/";

    /// <summary>
    /// The reference as WSLc lists it (<c>FamiliarString</c> of Docker's reference): without <c>docker.io/</c>, and without
    /// <c>library/</c> when the name is an official image, so <c>docker.io/library/nginx:latest</c> is <c>nginx:latest</c>.
    /// Every other name keeps its registry. Writing a name that is already listed this way changes nothing.
    /// </summary>
    public static string Listed(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var (server, path) = RegistryServer.Split(reference);
        if (server != RegistryServer.DockerHub)
            return server + "/" + path;
        // Docker takes library/ away only when one part is left, so library/team/app stays as it is.
        return path.StartsWith(officialPath, StringComparison.Ordinal) &&
            path.IndexOf('/', officialPath.Length) < 0
            ? path[officialPath.Length..]
            : path;
    }

    /// <summary>The name of a row of the list, which the list writes as a repository and a tag.</summary>
    public static string Listed(string repository, string tag) => Listed(repository + ":" + tag);

    /// <summary>
    /// The name of an image of the list, or null for a row that has none: an image without a repository or without a tag is
    /// listed as <c>&lt;none&gt;</c> or as an empty text, and that is no name that anything can be compared with.
    /// </summary>
    public static string? Listed(ImageSummary image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return image.Repository is "" or "<none>" || image.Tag is "" or "<none>"
            ? null
            : Listed(image.Repository, image.Tag);
    }

    /// <summary>
    /// The reference in full, with its registry in front: <c>docker.io/library/nginx:latest</c>. It is the same name as
    /// <see cref="Listed(string)"/>, written the long way, so two references are the same name exactly when their full forms are
    /// equal.
    /// </summary>
    public static string Full(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var (server, path) = RegistryServer.Split(reference);
        return server + "/" + path;
    }

    /// <summary>
    /// Whether the way the list shows this name stands for the same name. It does for every name but one: the list leaves
    /// <c>docker.io/</c> out, so a path on Docker Hub whose first part looks like a registry, such as
    /// <c>docker.io/localhost/app:1</c>, is listed as <c>localhost/app:1</c>, and that reads as a name on another registry. A
    /// tag that would be sent that way is not the one that was reviewed.
    /// </summary>
    public static bool ListsAsItself(string reference) =>
        string.Equals(Full(Listed(reference)), Full(reference), StringComparison.Ordinal);
}
