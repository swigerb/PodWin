namespace PodWin.Compose;

public enum ComposeFileFailure { Missing, Unsafe, Unreadable, TooLarge }

public sealed record ComposeFileReadResult(string? Content, ComposeFileFailure? Failure = null);

/// <summary>
/// Explicit opt-in file access. Implementations must enforce root containment, reject links/reparse
/// points (including ancestors), honor the character limit, and never expose exception payloads.
/// </summary>
public interface IComposeFileAccess
{
    Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
        int characterLimit, CancellationToken cancellationToken);
}

/// <summary>Local file access for a caller-selected project root; never discovers environment files.</summary>
public sealed class ComposeFileAccess : IComposeFileAccess
{
    public async Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
        int characterLimit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsRoot(projectRoot) || !IsRelativeFile(relativePath) || characterLimit is < 0 or > 1_048_576)
            return new(null, ComposeFileFailure.Unsafe);
        try
        {
            var path = Path.GetFullPath(Path.Combine(projectRoot,
                relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
            if (!HasSafeAncestors(path))
                return new(null, ComposeFileFailure.Unsafe);
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (!HasSafeAncestors(path))
                return new(null, ComposeFileFailure.Unsafe);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[Math.Min(characterLimit + 1, 4096)];
            var text = new System.Text.StringBuilder();
            int count;
            while ((count = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
            {
                if (count > characterLimit - text.Length)
                    return new(null, ComposeFileFailure.TooLarge);
                text.Append(buffer, 0, count);
            }
            return new(text.ToString());
        }
        catch (FileNotFoundException) { return new(null, ComposeFileFailure.Missing); }
        catch (DirectoryNotFoundException) { return new(null, ComposeFileFailure.Missing); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return new(null, ComposeFileFailure.Unreadable);
        }
    }

    internal static bool IsRoot(string? root)
    {
        if (root is not { Length: > 0 } || !Path.IsPathFullyQualified(root) ||
            root.StartsWith(@"\\", StringComparison.Ordinal) || root.StartsWith("//", StringComparison.Ordinal) ||
            root.Any(char.IsControl))
            return false;
        if (!OperatingSystem.IsWindows())
            return true;
        if (root.Length < 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] is not ('\\' or '/'))
            return false;
        var relative = root[3..].TrimEnd('\\', '/');
        return relative.Length == 0 || IsRelativeFile(relative);
    }

    internal static bool IsRelativeFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path[0] is '/' or '\\' ||
            path.Any(c => char.IsControl(c) || c is ':' or '<' or '>' or '"' or '|' or '?' or '*'))
            return false;
        var parts = path.Split(['/', '\\']);
        return parts.Select((part, index) => part == "." && index < parts.Length - 1 ||
            part.Length > 0 && part is not ("." or "..") &&
            !part.EndsWith('.') && !part.EndsWith(' ') && !IsDevice(part)).All(valid => valid);
    }

    private static bool IsDevice(string part)
    {
        var name = part.Split('.')[0].TrimEnd(' ');
        return name.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("CLOCK$", StringComparison.OrdinalIgnoreCase) ||
            name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                name[3] is >= '0' and <= '9' or '¹' or '²' or '³';
    }

    private static bool HasSafeAncestors(string path)
    {
        var ancestors = new Stack<string>();
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
            ancestors.Push(current);
        foreach (var current in ancestors)
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                return false;
        return true;
    }
}
