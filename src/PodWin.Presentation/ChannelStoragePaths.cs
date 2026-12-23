using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record ChannelStoragePaths(
    string SettingsDirectory,
    string DiagnosticsDirectory,
    string SessionDirectory,
    string CacheDirectory,
    string ExportDirectory,
    string? LegacySettingsDirectory = null)
{
    public const string DirectInstallRootName = "PodWin";
    public const string DirectSettingsDirectoryName = "PodWin.Settings.Direct";
    public const string StoreProfileUnavailableResourceKey = "SessionStorageProfileUnavailable";
    public const string PrivateStorageUnavailableResourceKey = "SessionStoragePrivateRootUnavailable";

    public string SandboxDirectory { get; init; } = "";

    /// <summary>
    /// Where the command line route keeps the private files for environment values, for a moment. Like the sessions, the Store
    /// build keeps it outside package and AppData storage, because a package would redirect it out of WSLc's sight.
    /// </summary>
    public string RunFilesDirectory { get; init; } = "";
    public string? PrivateStoreDirectory { get; init; }
    public string? StorageUnavailableResourceKey { get; init; }

    /// <summary>
    /// Every folder where PodWin keeps its own data, and the folder above its logs, which holds the rest. A Run never
    /// shares one of them, or a folder that holds one, with a container.
    /// </summary>
    public IReadOnlyList<string> OwnFolders() =>
        [.. new[]
            {
                SettingsDirectory, DiagnosticsDirectory, SessionDirectory, CacheDirectory, ExportDirectory,
                LegacySettingsDirectory, SandboxDirectory, RunFilesDirectory, PrivateStoreDirectory,
                string.IsNullOrWhiteSpace(DiagnosticsDirectory) ? null : Path.GetDirectoryName(DiagnosticsDirectory)
            }
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    public string? GetStorageUnavailableMessage(IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return StorageUnavailableResourceKey is { } key ? strings.GetString(key) : null;
    }

    public string? GetPrivateStorageUnavailableMessage(IUiStrings strings, string path)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(path);

        var displayPath = PrivateStoreDirectory is not null &&
            path.Equals(PrivateStoreDirectory, StringComparison.OrdinalIgnoreCase)
            ? @"%USERPROFILE%\.podwin"
            : ReplaceRoot(path, SandboxDirectory,
                PrivateStoreDirectory is null
                    ? @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct"
                    : @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store") ??
            ReplaceRoot(path, SessionDirectory,
                PrivateStoreDirectory is null
                    ? @"%LOCALAPPDATA%\PodWin.Sessions.Direct"
                    : @"%USERPROFILE%\.podwin\PodWin.Sessions.Store");
        return displayPath is null
            ? null
            : string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString(PrivateStorageUnavailableResourceKey),
                displayPath);
    }

    public static ChannelStoragePaths Create(
        RuntimeChannel channel,
        bool hasPackageIdentity,
        string? localAppDataPath,
        string? packageLocalFolderPath,
        string? userProfilePath = null)
    {
        if (channel is not (RuntimeChannel.Direct or RuntimeChannel.Store))
            throw new ArgumentOutOfRangeException(nameof(channel));
        if ((channel == RuntimeChannel.Store) != hasPackageIdentity)
            throw new InvalidOperationException("The build channel does not match the process package identity.");

        var localAppData = RequireLocalPath(localAppDataPath, nameof(localAppDataPath));
        var packageRoot = channel == RuntimeChannel.Store
            ? RequireLocalPath(packageLocalFolderPath, nameof(packageLocalFolderPath))
            : null;
        // Store settings and diagnostics are package-local. Sessions are deliberately outside
        // AppData so package uninstall and Reset cannot silently remove the retained WSLc disks.
        var installRoot = packageRoot ?? Path.Combine(localAppData, DirectInstallRootName);
        var settings = packageRoot ?? Path.Combine(localAppData, DirectSettingsDirectoryName);
        string sessions;
        string sandboxes;
        string runFiles;
        string? privateStoreDirectory = null;
        string? unavailableResourceKey = null;
        if (channel == RuntimeChannel.Store)
        {
            if (TryRequireLocalPath(userProfilePath, out var userProfile))
            {
                privateStoreDirectory = Path.Combine(userProfile, ".podwin");
                sessions = Path.Combine(privateStoreDirectory, "PodWin.Sessions.Store");
                sandboxes = Path.Combine(privateStoreDirectory, "PodWin.Sandboxes.Store");
                runFiles = Path.Combine(privateStoreDirectory, "PodWin.RunFiles.Store");
                if (IsAtOrBelow(sessions, localAppData) || IsAtOrBelow(sessions, packageRoot!) ||
                    IsAtOrBelow(sandboxes, localAppData) || IsAtOrBelow(sandboxes, packageRoot!))
                    throw new ArgumentException(
                        "Store session and sandbox storage must be outside package and AppData storage.",
                        nameof(userProfilePath));
            }
            else
            {
                sessions = "";
                sandboxes = "";
                runFiles = "";
                unavailableResourceKey = StoreProfileUnavailableResourceKey;
            }
        }
        else
        {
            sessions = Path.Combine(localAppData, "PodWin.Sessions.Direct");
            sandboxes = Path.Combine(localAppData, "PodWin.Sandboxes.Direct");
            runFiles = Path.Combine(localAppData, "PodWin.RunFiles.Direct");
        }
        if (!string.IsNullOrEmpty(sessions) &&
            (IsAtOrBelow(sessions, sandboxes) || IsAtOrBelow(sandboxes, sessions)))
            throw new InvalidOperationException(
                "Session and sandbox storage roots must not overlap.");

        return new(
            settings,
            Path.Combine(installRoot, "logs"),
            sessions,
            Path.Combine(installRoot, "cache"),
            Path.Combine(installRoot, "exports"),
            channel == RuntimeChannel.Direct ? installRoot : null)
        {
            SandboxDirectory = sandboxes,
            RunFilesDirectory = runFiles,
            PrivateStoreDirectory = privateStoreDirectory,
            StorageUnavailableResourceKey = unavailableResourceKey
        };
    }

    private static string RequireLocalPath(string? path, string parameterName)
    {
        if (!TryRequireLocalPath(path, out var fullPath))
            throw new ArgumentException("Channel storage requires a fully qualified local path.", parameterName);
        return fullPath;
    }

    private static bool TryRequireLocalPath(string? path, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return false;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
        return !fullPath.StartsWith(@"\\", StringComparison.Ordinal);
    }

    private static string? ReplaceRoot(string path, string? root, string displayRoot)
    {
        if (string.IsNullOrEmpty(root))
            return null;
        var canonicalPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var canonicalRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (canonicalPath.Equals(canonicalRoot, StringComparison.OrdinalIgnoreCase))
            return displayRoot;
        var prefix = canonicalRoot + Path.DirectorySeparatorChar;
        return canonicalPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? displayRoot + canonicalPath[canonicalRoot.Length..]
            : null;
    }

    private static bool IsAtOrBelow(string path, string root)
    {
        var canonicalPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var canonicalRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return canonicalPath.Equals(canonicalRoot, StringComparison.OrdinalIgnoreCase) ||
            canonicalPath.StartsWith(
                canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
