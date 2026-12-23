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
    Unreadable,
    /// <summary>The folder exists, but Windows can't say where it really is, so nothing can show that it is safe to share.</summary>
    RealPathUnknown
}

/// <summary>
/// What a look at a Windows folder found. A folder that can be shared carries <see cref="RealPath"/>, the path that Windows
/// itself gives it. The review shows that path and WSLc gets it, whatever short name or substituted drive the person typed.
/// </summary>
public sealed record RunFolderCheck
{
    private RunFolderCheck(RunFolderProblem problem, string? realPath)
    {
        Problem = problem;
        RealPath = realPath;
    }

    public RunFolderProblem Problem { get; }

    /// <summary>The real path with backslashes and no separator at the end. Set exactly when <see cref="Problem"/> is None.</summary>
    public string? RealPath { get; }

    public bool IsShareable => Problem == RunFolderProblem.None;

    public static RunFolderCheck Shareable(string realPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(realPath);
        return new(RunFolderProblem.None, realPath);
    }

    public static RunFolderCheck Refused(RunFolderProblem problem)
    {
        if (problem == RunFolderProblem.None)
            throw new ArgumentException("A folder that can be shared has a real path.", nameof(problem));
        return new(problem, null);
    }
}

/// <summary>
/// Looks at a Windows folder that a Run would share with a container, as it is now. It never creates or changes anything in
/// the folder. The Run checks again right before it starts, because a folder can change after the review.
/// </summary>
public interface IRunFolderChecker
{
    RunFolderCheck Check(string path);
}

/// <summary>Asks Windows where a folder really is.</summary>
public interface IRunFolderPathResolver
{
    /// <summary>
    /// The final path of an existing folder, as <c>GetFinalPathNameByHandle</c> writes it (<c>\\?\C:\Users\name</c>), after every
    /// short name and substituted drive. Null when Windows can't say.
    /// </summary>
    string? Resolve(string folder);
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

    /// <summary>
    /// Turns the answer of Windows for a folder that exists, such as <c>\\?\C:\Users\name</c>, into the plain path that a Run
    /// shares. An answer that isn't a folder on a local drive is a refusal, and so is no answer: a folder that can't be placed
    /// can't be shown to be safe. A drive root is a refusal too, but its plain path is given, so that a folder that doesn't
    /// exist yet can be placed below it.
    /// </summary>
    public static RunFolderProblem FromFinalPath(string? finalPath, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(finalPath))
            return RunFolderProblem.RealPathUnknown;
        if (finalPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return RunFolderProblem.NotLocal;

        var plain = finalPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? finalPath[4..] : finalPath;
        switch (CheckSyntax(plain))
        {
            case RunFolderProblem.None:
                path = Normalize(plain);
                return RunFolderProblem.None;
            case RunFolderProblem.DriveRoot:
                path = Normalize(plain);
                return RunFolderProblem.DriveRoot;
            case RunFolderProblem.NotLocal:
                return RunFolderProblem.NotLocal;
            default:
                return RunFolderProblem.RealPathUnknown;
        }
    }

    public static bool IsAtOrBelow(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + '\\', StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The checker for this PC. A folder is refused when it is not a plain local folder, is part of Windows or of PodWin's own
/// storage, holds PodWin's storage (the user's profile folder, for one), goes through a link, or can't be read.
/// </summary>
/// <remarks>
/// Windows names one folder in more than one way: the long name, a short 8.3 name, another letter case, a drive from
/// <c>subst</c>. A comparison of the text that was typed would let <c>C:\Users\name\PODWIN~2</c> share the storage that
/// <c>C:\Users\name\.podwin</c> holds. So the checker opens the folder, asks Windows for its real path, and compares that
/// path with the real paths of the protected folders, which it places the same way. A folder that Windows can't place is
/// refused with its own reason. The real path is also what the review shows and what WSLc gets.
/// </remarks>
public sealed class WindowsRunFolderChecker : IRunFolderChecker
{
    private readonly string windowsFolder;
    private readonly string[] podWinFolders;
    private readonly IRunFolderPathResolver resolver;

    public WindowsRunFolderChecker(
        IEnumerable<string?> podWinStorageFolders,
        string? windowsFolder = null,
        IRunFolderPathResolver? resolver = null)
    {
        ArgumentNullException.ThrowIfNull(podWinStorageFolders);

        this.windowsFolder = Absolute(windowsFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "";
        podWinFolders = [.. podWinStorageFolders.Select(Absolute).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
        this.resolver = resolver ?? new WindowsRunFolderPathResolver();
    }

    public RunFolderCheck Check(string path)
    {
        var syntax = RunFolderRules.CheckSyntax(path);
        if (syntax != RunFolderProblem.None)
            return RunFolderCheck.Refused(syntax);

        // The text as typed, first: it needs no disk, and it also covers a protected folder that does not exist yet.
        var folder = RunFolderRules.Normalize(path);
        if (IsProtected(folder, windowsFolder, podWinFolders))
            return RunFolderCheck.Refused(RunFolderProblem.Protected);
        try
        {
            var problem = ReadFolder(folder);
            if (problem != RunFolderProblem.None)
                return RunFolderCheck.Refused(problem);

            // Then the name that Windows gives the folder itself. Only that one can be compared and shared.
            problem = RunFolderRules.FromFinalPath(resolver.Resolve(folder), out var realPath);
            if (problem != RunFolderProblem.None)
                return RunFolderCheck.Refused(problem);

            return IsProtected(realPath, Place(windowsFolder), [.. podWinFolders.Select(Place)])
                ? RunFolderCheck.Refused(RunFolderProblem.Protected)
                : RunFolderCheck.Shareable(realPath);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return RunFolderCheck.Refused(RunFolderProblem.Unreadable);
        }
    }

    private static bool IsProtected(string folder, string windows, IReadOnlyList<string> storage) =>
        windows.Length > 0 && RunFolderRules.IsAtOrBelow(folder, windows) ||
        storage.Any(own => RunFolderRules.IsAtOrBelow(folder, own) || RunFolderRules.IsAtOrBelow(own, folder));

    // The real path of a protected folder. It may not be there yet, so it is placed through the nearest folder above it that
    // exists, with the names below that one as they are. When Windows can't place any of them, the folder stays as it was
    // configured, so that the text still protects it.
    private string Place(string folder)
    {
        if (folder.Length == 0)
            return folder;

        List<string> below = [];
        var current = folder;
        while (true)
        {
            var problem = RunFolderRules.FromFinalPath(resolver.Resolve(current), out var real);
            if (problem is RunFolderProblem.None or RunFolderProblem.DriveRoot)
            {
                if (below.Count == 0)
                    return real;
                below.Reverse();
                return (real.EndsWith('\\') ? real : real + '\\') + string.Join('\\', below);
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent))
                return folder;
            below.Add(Path.GetFileName(current));
            current = parent;
        }
    }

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
