namespace PodWin.Core.Policy;

public static class RegistryServer
{
    public const string DockerHub = "docker.io";

    /// <summary>
    /// The registry server of an image reference, as WSL names it before it checks the allowlist (RepositoryReference::Parse
    /// in src/windows/common/wslutil.cpp of microsoft/WSL, which follows Docker's reference normalization). A reference
    /// without a registry, such as <c>alpine</c> or <c>user/app</c>, is on <c>docker.io</c>, and so is
    /// <c>index.docker.io</c>. Nothing else is rewritten: <c>registry-1.docker.io</c> is a server of its own.
    /// </summary>
    public static string FromReference(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var slash = reference.IndexOf('/');
        if (slash < 0)
            return DockerHub;
        var domain = reference[..slash];
        if (domain == "index.docker.io")
            return DockerHub;
        // The first part is a registry only if it names a host or a port, is localhost, or has a capital letter.
        if (domain != "localhost" && domain.IndexOfAny(['.', ':']) < 0 && !domain.Any(char.IsAsciiLetterUpper))
            return DockerHub;
        return domain;
    }
}
