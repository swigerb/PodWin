using System.Text;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Builds the exact arguments of a copy. PodWin uses the two TAR stream forms of <c>container cp</c> only, so that it
/// reads and writes every entry itself and never lets WSLc unpack anything on this PC. Reviewed at microsoft/WSL tag
/// 3.1.0: src/windows/wslc/commands/ContainerCpCommand.cpp (arguments), src/windows/wslc/services/ContainerService.cpp
/// (IsCopyingToContainer, ParseContainerPath, CopyStdinToContainer, CopyContainerPathToStdout).
/// </summary>
public static class ContainerCopyCommandBuilder
{
    public const int MaxLinuxPathBytes = 4096;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private static readonly Version firstWslcThatMountsVolumesForCopy = new(3, 0, 4, 0);

    /// <summary>
    /// False for WSLc 3.0.3: its UploadArchive and DownloadArchive (src/windows/wslcsession/WSLCContainer.cpp at tag 3.0.3,
    /// lines 1836 and 1898) don't mount the volumes of a container that isn't running, so a copy could miss files or put
    /// them where the container won't see them. Tag 3.0.4 mounts them first (AcquireArchiveVolumeMounts, line 1854).
    /// </summary>
    public static bool CanCopyWhileStopped(RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        return RuntimeCapabilities.IsAtLeast(capabilities.ClientVersion, firstWslcThatMountsVolumesForCopy);
    }

    /// <summary>From the container: <c>container cp &lt;full id&gt;:&lt;path&gt; -</c>, with the TAR on standard output.</summary>
    public static IReadOnlyList<string> BuildFromContainer(
        RuntimeSession session, string containerId, string linuxPath, RuntimeCapabilityContext capabilities) =>
        Build(session, containerId, capabilities, containerId + ":" + NormalizeLinuxPath(linuxPath, allowRoot: false), "-");

    /// <summary>To the container: <c>container cp - &lt;full id&gt;:&lt;folder&gt;</c>, with the TAR on standard input.</summary>
    public static IReadOnlyList<string> BuildToContainer(
        RuntimeSession session, string containerId, string linuxFolder, RuntimeCapabilityContext capabilities) =>
        Build(session, containerId, capabilities, "-", containerId + ":" + NormalizeLinuxPath(linuxFolder, allowRoot: true));

    /// <summary>
    /// The one form of a Linux path that PodWin shows, checks and sends: absolute, without a final slash, and without
    /// <c>.</c>, <c>..</c> or empty parts. A colon is fine, because WSLc splits at the first colon, and the ID has none.
    /// </summary>
    public static string NormalizeLinuxPath(string? path, bool allowRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (path[0] != '/')
            throw new ArgumentException("Enter an absolute path that starts with a slash.", nameof(path));
        if (path.Any(character => char.IsControl(character)))
            throw new ArgumentException("A path can't contain control characters.", nameof(path));

        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0)
        {
            if (!allowRoot)
                throw new ArgumentException("Choose a file or folder, not the root.", nameof(path));
            return "/";
        }

        foreach (var part in trimmed[1..].Split('/'))
        {
            if (part.Length == 0 || part is "." or "..")
                throw new ArgumentException("A path can't contain empty, . or .. parts.", nameof(path));
        }

        try
        {
            if (strictUtf8.GetByteCount(trimmed) > MaxLinuxPathBytes)
                throw new ArgumentException("The path is too long.", nameof(path));
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("The path isn't valid text.", nameof(path));
        }

        return trimmed;
    }

    /// <summary>The name that a copy of this path has, so that the review and the result name the same thing.</summary>
    public static string TopLevelName(string normalizedLinuxPath) =>
        normalizedLinuxPath[(normalizedLinuxPath.LastIndexOf('/') + 1)..];

    private static System.Collections.ObjectModel.ReadOnlyCollection<string> Build(
        RuntimeSession session, string containerId, RuntimeCapabilityContext capabilities, string source, string target)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (session.Id < 0 || !ContainerRunCommandBuilder.IsToken(session.Name) || session.Name.StartsWith('-'))
            throw new ArgumentException("Select an exact existing session.", nameof(session));
        ContainerLifecycleCommandBuilder.ValidateContainerId(containerId);

        var capability = RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.ContainerCopy);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));
        return Array.AsReadOnly(["--session", session.Name, "container", "cp", source, target]);
    }
}
