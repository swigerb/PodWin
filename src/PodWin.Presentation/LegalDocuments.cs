namespace PodWin.Presentation;

public enum LegalDocument
{
    License,
    Notice,
    ThirdPartyNotices
}

public enum LegalDocumentLaunchResult
{
    Opened,
    Missing,
    Failed
}

public interface ILegalDocumentLauncher
{
    Task<LegalDocumentLaunchResult> LaunchAsync(
        LegalDocument document,
        CancellationToken cancellationToken);
}

public static class LegalDocumentNames
{
    public static string? GetFileName(LegalDocument document) => document switch
    {
        LegalDocument.License => "LICENSE.txt",
        LegalDocument.Notice => "NOTICE.txt",
        LegalDocument.ThirdPartyNotices => "THIRD_PARTY_NOTICES.txt",
        _ => null
    };

    public static string? GetContentPath(LegalDocument document) => document switch
    {
        LegalDocument.License => "LICENSE.txt",
        LegalDocument.Notice => "NOTICE.txt",
        LegalDocument.ThirdPartyNotices => Path.Combine("Assets", "THIRD_PARTY_NOTICES.txt"),
        _ => null
    };
}

public static class LegalDocumentPathResolver
{
    public static bool TryResolve(
        string installationDirectory,
        LegalDocument document,
        out string? fullPath)
    {
        fullPath = null;
        var contentPath = LegalDocumentNames.GetContentPath(document);
        if (string.IsNullOrWhiteSpace(installationDirectory) || contentPath is null)
            return false;

        var root = Path.GetFullPath(installationDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, contentPath));
        var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!candidate.StartsWith(rootPrefix, comparison))
            return false;

        fullPath = candidate;
        return true;
    }
}
