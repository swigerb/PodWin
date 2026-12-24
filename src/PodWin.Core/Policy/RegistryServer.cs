namespace PodWin.Core.Policy;

public static class RegistryServer
{
    public const string DockerHub = "docker.io";

    private const string legacyDockerHub = "index.docker.io";
    private const string officialPrefix = "library/";

    /// <summary>
    /// The registry server of an image reference, as WSL names it before it checks the allowlist (RepositoryReference::Parse
    /// in src/windows/common/wslutil.cpp of microsoft/WSL, which follows Docker's reference normalization). A reference
    /// without a registry, such as <c>alpine</c> or <c>user/app</c>, is on <c>docker.io</c>, and so is
    /// <c>index.docker.io</c>. Nothing else is rewritten: <c>registry-1.docker.io</c> is a server of its own.
    /// </summary>
    public static string FromReference(string reference) => Split(reference).Server;

    /// <summary>
    /// The registry server of a reference and the path after it, split the way Docker's reference normalization does it
    /// (<c>splitDockerDomain</c> in github.com/distribution/reference). A reference without a server is on <c>docker.io</c>, and
    /// so is one that starts with <c>index.docker.io</c>. On <c>docker.io</c> a path of one part belongs to the official images,
    /// so it comes with <c>library/</c> in front. The server is never rewritten otherwise and is compared exactly: <c>quay.io</c>,
    /// <c>registry-1.docker.io</c> and <c>docker.io:443</c> are servers of their own. The tag and the digest stay in the path.
    /// </summary>
    public static (string Server, string Path) Split(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var server = DockerHub;
        var path = reference;
        var slash = reference.IndexOf('/');
        if (slash >= 0)
        {
            var first = reference[..slash];
            if (first == legacyDockerHub)
                path = reference[(slash + 1)..];
            // The first part is a registry only if it names a host or a port, is localhost, or has a capital letter.
            else if (first == "localhost" || first.IndexOfAny(['.', ':']) >= 0 || first.Any(char.IsAsciiLetterUpper))
            {
                server = first;
                path = reference[(slash + 1)..];
            }
        }
        if (server == DockerHub && !path.Contains('/'))
            path = officialPrefix + path;
        return (server, path);
    }
}
