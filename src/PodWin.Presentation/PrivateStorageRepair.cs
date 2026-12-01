using System.Security.Principal;

namespace PodWin.Presentation;

public enum PrivateStorageRepairFailure
{
    None,
    UnapprovedPath,
    Missing,
    NotDirectory,
    ReparsePoint,
    DifferentOwner,
    Failed
}

public sealed record PrivateStorageRepairResult(
    bool Succeeded, PrivateStorageRepairFailure Failure = PrivateStorageRepairFailure.None,
    string? Owner = null);

public interface IPrivateStorageRepairer
{
    Task<PrivateStorageRepairResult> RepairAsync(string path, CancellationToken cancellationToken);
}

public static class PrivateStorageRepairPolicy
{
    public static PrivateStorageRepairFailure? GetRefusal(
        string path, IEnumerable<string> approvedPaths, bool exists, bool isDirectory,
        bool isReparsePoint, bool isOwnedByCurrentUser)
    {
        ArgumentNullException.ThrowIfNull(approvedPaths);
        if (!TryCanonicalize(path, out var canonicalPath) ||
            !approvedPaths.Any(approved => TryCanonicalize(approved, out var candidate) &&
                canonicalPath.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
            return PrivateStorageRepairFailure.UnapprovedPath;
        if (!exists)
            return PrivateStorageRepairFailure.Missing;
        if (!isDirectory)
            return PrivateStorageRepairFailure.NotDirectory;
        if (isReparsePoint)
            return PrivateStorageRepairFailure.ReparsePoint;
        return isOwnedByCurrentUser ? null : PrivateStorageRepairFailure.DifferentOwner;
    }

    public static string GetCurrentUserName()
    {
        if (!OperatingSystem.IsWindows())
            return Environment.UserName;
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Name;
    }

    private static bool TryCanonicalize(string path, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return false;
        try
        {
            canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return !canonical.StartsWith(@"\\", StringComparison.Ordinal);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
