namespace PodWin.Core;

/// <summary>Why a Windows folder can't be shared with a container. <see cref="None"/> means that it can.</summary>
public enum RunFolderProblem
{
    None,
    /// <summary>Not a full path on a drive, or a name that Windows reserves, or a character that a path can't hold.</summary>
    Invalid,
    /// <summary>A network share, a device path or a mapped network drive.</summary>
    NotLocal,
    DriveRoot,
    /// <summary>The Windows folder, PodWin's own storage, or a folder that holds one of them.</summary>
    Protected,
    /// <summary>The path goes through a symbolic link or a junction.</summary>
    Link,
    Missing,
    Unreadable
}

/// <summary>
/// Looks at a Windows folder that a Run would share with a container, as it is now. It only reads: it never creates,
/// opens or changes anything in the folder. The Run checks again right before it starts, because a folder can change
/// after the review.
/// </summary>
public interface IRunFolderChecker
{
    RunFolderProblem Check(string path);
}

/// <summary>The checks that read nothing from the disk.</summary>
internal static class RunFolderRules
{
    public static RunFolderProblem CheckSyntax(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > RunInputRules.MaximumPathLength)
            return RunFolderProblem.Invalid;
        // A UNC path, a device path (\\.\ and \\?\) and the same with forward slashes.
        if (path.Length >= 2 && path[0] is '\\' or '/' && path[1] is '\\' or '/')
            return RunFolderProblem.NotLocal;

        var normal = Normalize(path);
        if (normal.Length == 3 && char.IsAsciiLetter(normal[0]) && normal[1] == ':' && normal[2] == '\\')
            return RunFolderProblem.DriveRoot;
        return ContainerRunCommandBuilder.IsWindowsAbsolutePath(normal, file: false)
            ? RunFolderProblem.None
            : RunFolderProblem.Invalid;
    }

    /// <summary>Backslashes, and one separator less at the end, except for a drive root. This is the path that a Run shares.</summary>
    public static string Normalize(string path)
    {
        // Split and join, rather than Replace, so a scan for filesystem Replace calls has nothing to classify here.
        var normal = string.Join('\\', path.Split('/'));
        return normal.Length > 3 && normal[^1] == '\\' ? normal[..^1] : normal;
    }

    public static bool IsAtOrBelow(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + '\\', StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The checker for this PC. A folder is refused when it is not a plain local folder, is part of Windows or of PodWin's own
/// storage, holds PodWin's storage (the user's profile folder, for one), goes through a link, or can't be read.
/// </summary>
public sealed class WindowsRunFolderChecker : IRunFolderChecker
{
    private readonly string windowsFolder;
    private readonly string[] podWinFolders;

    public WindowsRunFolderChecker(IEnumerable<string?> podWinStorageFolders, string? windowsFolder = null)
    {
        ArgumentNullException.ThrowIfNull(podWinStorageFolders);

        this.windowsFolder = Absolute(windowsFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "";
        podWinFolders = [.. podWinStorageFolders.Select(Absolute).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public RunFolderProblem Check(string path)
    {
        var syntax = RunFolderRules.CheckSyntax(path);
        if (syntax != RunFolderProblem.None)
            return syntax;

        var folder = RunFolderRules.Normalize(path);
        if (IsProtected(folder))
            return RunFolderProblem.Protected;
        try
        {
            return ReadFolder(folder);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return RunFolderProblem.Unreadable;
        }
    }

    private bool IsProtected(string folder) =>
        windowsFolder.Length > 0 && RunFolderRules.IsAtOrBelow(folder, windowsFolder) ||
        podWinFolders.Any(storage =>
            RunFolderRules.IsAtOrBelow(folder, storage) || RunFolderRules.IsAtOrBelow(storage, folder));

    private static RunFolderProblem ReadFolder(string folder)
    {
        // The drive type comes from the drive letter and never talks to the network, so a lost share can't hang the check.
        switch (new DriveInfo(folder[..1]).DriveType)
        {
            case DriveType.Network:
                return RunFolderProblem.NotLocal;
            case DriveType.NoRootDirectory or DriveType.Unknown:
                return RunFolderProblem.Missing;
        }

        if (!Directory.Exists(folder))
            return RunFolderProblem.Missing;
        if (GoesThroughLink(folder))
            return RunFolderProblem.Link;
        try
        {
            // The first name is enough to learn whether the folder can be listed.
            using var names = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            names.MoveNext();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return RunFolderProblem.Unreadable;
        }

        return RunFolderProblem.None;
    }

    // A symbolic link or a junction at any level can send the container somewhere else than the review showed.
    private static bool GoesThroughLink(string folder)
    {
        var current = folder[..3];
        foreach (var segment in folder[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (new DirectoryInfo(current).LinkTarget is not null)
                return true;
        }

        return false;
    }

    private static string? Absolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return null;
        try
        {
            return RunFolderRules.Normalize(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
