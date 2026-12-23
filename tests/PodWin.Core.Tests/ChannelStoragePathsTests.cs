using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ChannelStoragePathsTests
{
    [Theory]
    [InlineData(RuntimeChannel.Direct, false)]
    [InlineData(RuntimeChannel.Store, true)]
    public void ResolveUsesDistinctChannelRootsWithoutCreatingDirectories(RuntimeChannel channel, bool packaged)
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-policy-" + Guid.NewGuid().ToString("N"));
        var localAppData = Path.Combine(root, "LocalAppData");
        var packageLocalFolder = Path.Combine(root, "PackageLocal");
        var userProfile = Path.Combine(root, "UserProfile");
        var paths = ChannelStoragePaths.Create(
            channel, packaged, localAppData, packageLocalFolder, userProfile);

        if (channel == RuntimeChannel.Direct)
        {
            var installRoot = Path.Combine(localAppData, "PodWin");
            Assert.Equal(Path.Combine(localAppData, "PodWin.Settings.Direct"), paths.SettingsDirectory);
            Assert.Equal(Path.Combine(localAppData, "PodWin.Sessions.Direct"), paths.SessionDirectory);
            Assert.Equal(Path.Combine(localAppData, "PodWin.Sandboxes.Direct"), paths.SandboxDirectory);
            Assert.Equal(Path.Combine(installRoot, "logs"), paths.DiagnosticsDirectory);
            Assert.Equal(Path.Combine(installRoot, "cache"), paths.CacheDirectory);
            Assert.Equal(Path.Combine(installRoot, "exports"), paths.ExportDirectory);
            Assert.Equal(installRoot, paths.LegacySettingsDirectory);
            Assert.Equal(Path.Combine(localAppData, "PodWin.RunFiles.Direct"), paths.RunFilesDirectory);
            Assert.Null(paths.PrivateStoreDirectory);
        }
        else
        {
            Assert.Equal(packageLocalFolder, paths.SettingsDirectory);
            Assert.Equal(
                Path.Combine(userProfile, ".podwin", "PodWin.Sessions.Store"),
                paths.SessionDirectory);
            Assert.Equal(
                Path.Combine(userProfile, ".podwin", "PodWin.Sandboxes.Store"),
                paths.SandboxDirectory);
            // Outside package and AppData storage, like the sessions, so that WSLc reads the same folder as PodWin writes.
            Assert.Equal(
                Path.Combine(userProfile, ".podwin", "PodWin.RunFiles.Store"),
                paths.RunFilesDirectory);
            Assert.Equal(Path.Combine(userProfile, ".podwin"), paths.PrivateStoreDirectory);
            Assert.Equal(Path.Combine(packageLocalFolder, "logs"), paths.DiagnosticsDirectory);
            Assert.Equal(Path.Combine(packageLocalFolder, "cache"), paths.CacheDirectory);
            Assert.Equal(Path.Combine(packageLocalFolder, "exports"), paths.ExportDirectory);
            Assert.Null(paths.LegacySettingsDirectory);
        }
        Assert.Null(paths.StorageUnavailableResourceKey);
        Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, false)]
    [InlineData(RuntimeChannel.Store, true)]
    public void EveryFolderWherePodWinKeepsItsOwnDataIsListedSoARunNeverSharesIt(RuntimeChannel channel, bool packaged)
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-own-" + Guid.NewGuid().ToString("N"));
        var paths = ChannelStoragePaths.Create(
            channel, packaged, Path.Combine(root, "LocalAppData"),
            packaged ? Path.Combine(root, "PackageLocal") : null,
            packaged ? Path.Combine(root, "UserProfile") : null);

        var own = paths.OwnFolders();

        foreach (var folder in new[]
                 {
                     paths.SettingsDirectory, paths.DiagnosticsDirectory, paths.SessionDirectory, paths.CacheDirectory,
                     paths.ExportDirectory, paths.SandboxDirectory, paths.RunFilesDirectory
                 })
            Assert.Contains(folder, own);
        // The folder above the logs holds the rest, such as the installed files of the Direct build.
        Assert.Contains(Path.GetDirectoryName(paths.DiagnosticsDirectory)!, own);
        Assert.Equal(packaged, own.Contains(paths.PrivateStoreDirectory ?? "-"));
        Assert.All(own, folder => Assert.True(Path.IsPathFullyQualified(folder)));
        Assert.Equal(own.Count, own.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void FoldersThatAreNotResolvedAreLeftOutOfTheOwnFolders()
    {
        var unresolved = new ChannelStoragePaths("", "", "", "", "");

        Assert.Empty(unresolved.OwnFolders());
    }

    [Fact]
    public void DirectSettingsAreOutsideVelopackRoot()
    {
        var localAppData = Path.Combine(Path.GetTempPath(), "PodWin-storage-" + Guid.NewGuid().ToString("N"), "Local");
        var paths = ChannelStoragePaths.Create(RuntimeChannel.Direct, false, localAppData, null);
        var installRoot = Path.TrimEndingDirectorySeparator(Path.Combine(localAppData, "PodWin"));
        var settings = Path.TrimEndingDirectorySeparator(paths.SettingsDirectory);

        Assert.NotEqual(installRoot, settings, StringComparer.OrdinalIgnoreCase);
        Assert.False(settings.StartsWith(installRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith(installRoot + Path.DirectorySeparatorChar, paths.DiagnosticsDirectory, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DirectSettingsDoNotCollideWithSessionsOrStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-" + Guid.NewGuid().ToString("N"));
        var direct = ChannelStoragePaths.Create(RuntimeChannel.Direct, false, root, null);
        var store = ChannelStoragePaths.Create(RuntimeChannel.Store, true,
            Path.Combine(root, "LocalAppData"), Path.Combine(root, "PackageLocal"), root);

        Assert.NotEqual(direct.SettingsDirectory, direct.SessionDirectory, StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual(direct.SettingsDirectory, store.SettingsDirectory, StringComparer.OrdinalIgnoreCase);
        AssertRootsDoNotOverlap(direct.SessionDirectory, direct.SandboxDirectory);
        AssertRootsDoNotOverlap(store.SessionDirectory, store.SandboxDirectory);
    }

    [Fact]
    public void StoreKeepsPackageDataLocalButSessionsOutsideAppData()
    {
        var userProfile = Path.Combine(Path.GetTempPath(), "PodWin-store-profile");
        var packageLocal = Path.Combine(userProfile, "AppData", "Local", "Packages", "MightyB.PodWin", "LocalState");
        var localAppData = Path.Combine(userProfile, "AppData", "Local");
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, localAppData, packageLocal, userProfile);

        Assert.Equal(packageLocal, paths.SettingsDirectory);
        Assert.Equal(Path.Combine(packageLocal, "logs"), paths.DiagnosticsDirectory);
        Assert.Equal(Path.Combine(packageLocal, "cache"), paths.CacheDirectory);
        Assert.Equal(Path.Combine(packageLocal, "exports"), paths.ExportDirectory);
        Assert.Equal(
            Path.Combine(userProfile, ".podwin", "PodWin.Sessions.Store"),
            paths.SessionDirectory);
        Assert.Equal(
            Path.Combine(userProfile, ".podwin", "PodWin.Sandboxes.Store"),
            paths.SandboxDirectory);
        Assert.False(paths.SessionDirectory.StartsWith(
            Path.TrimEndingDirectorySeparator(localAppData) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
        Assert.False(paths.SessionDirectory.StartsWith(
            Path.TrimEndingDirectorySeparator(packageLocal) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
        Assert.False(paths.SandboxDirectory.StartsWith(
            Path.TrimEndingDirectorySeparator(localAppData) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
        Assert.False(paths.SandboxDirectory.StartsWith(
            Path.TrimEndingDirectorySeparator(packageLocal) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
        Assert.Null(paths.LegacySettingsDirectory);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, false)]
    [InlineData(RuntimeChannel.Store, true)]
    public void SessionAndSandboxRootsNeverOverlap(RuntimeChannel channel, bool packaged)
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-roots-" + Guid.NewGuid().ToString("N"));
        var paths = ChannelStoragePaths.Create(
            channel, packaged, Path.Combine(root, "LocalAppData"),
            packaged ? Path.Combine(root, "PackageLocal") : null, root);

        AssertRootsDoNotOverlap(paths.SessionDirectory, paths.SandboxDirectory);
        AssertRootsDoNotOverlap(paths.SessionDirectory, paths.RunFilesDirectory);
        AssertRootsDoNotOverlap(paths.SandboxDirectory, paths.RunFilesDirectory);
    }

    [Fact]
    public void MissingStoreProfileDefersSessionStorageFailure()
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-unresolved-" + Guid.NewGuid().ToString("N"));

        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, Path.Combine(root, "LocalAppData"),
            Path.Combine(root, "PackageLocal"), null);

        Assert.Equal("", paths.SessionDirectory);
        Assert.Equal("", paths.SandboxDirectory);
        Assert.Equal("", paths.RunFilesDirectory);
        Assert.Null(paths.PrivateStoreDirectory);
        Assert.Equal(
            ChannelStoragePaths.StoreProfileUnavailableResourceKey,
            paths.StorageUnavailableResourceKey);

        var pseudo = new ResourceStrings(key =>
            LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(key)));
        Assert.Equal(
            LocalizationTests.PseudoLocalize(
                LocalizationTests.English.GetString(ChannelStoragePaths.StoreProfileUnavailableResourceKey)),
            paths.GetStorageUnavailableMessage(pseudo));
        Assert.Null(paths.GetPrivateStorageUnavailableMessage(pseudo, Path.Combine(root, ".podwin")));
    }

    [Fact]
    public void StoreStorageMessagesAreResolvedFromPresentationResources()
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-messages-" + Guid.NewGuid().ToString("N"));
        var paths = ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, Path.Combine(root, "LocalAppData"),
            Path.Combine(root, "PackageLocal"), Path.Combine(root, "Profile"));
        var pseudo = new ResourceStrings(key =>
            LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(key)));

        Assert.Null(paths.GetStorageUnavailableMessage(pseudo));
        Assert.Equal(
            string.Format(
                CultureInfo.CurrentCulture,
                pseudo.GetString(ChannelStoragePaths.PrivateStorageUnavailableResourceKey),
                @"%USERPROFILE%\.podwin"),
            paths.GetPrivateStorageUnavailableMessage(pseudo, paths.PrivateStoreDirectory!));
        Assert.Equal(
            string.Format(
                CultureInfo.CurrentCulture,
                pseudo.GetString(ChannelStoragePaths.PrivateStorageUnavailableResourceKey),
                @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store"),
            paths.GetPrivateStorageUnavailableMessage(pseudo, paths.SandboxDirectory));
        Assert.Null(paths.GetPrivateStorageUnavailableMessage(
            pseudo, Path.Combine(root, "UnapprovedAncestor")));

        var source = SourceTree.Read(@"src\PodWin.Presentation\ChannelStoragePaths.cs");
        Assert.DoesNotContain(
            "The Windows user profile path needed for retained Store session storage",
            source,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, false,
        @"%LOCALAPPDATA%\PodWin.Sessions.Direct")]
    [InlineData(RuntimeChannel.Store, true,
        @"%USERPROFILE%\.podwin\PodWin.Sessions.Store")]
    public void SessionAccessRepairMessagesNameTheAffectedChannelPath(
        RuntimeChannel channel, bool packaged, string displayRoot)
    {
        var root = Path.Combine(Path.GetTempPath(), "PodWin-storage-repair-" + Guid.NewGuid().ToString("N"));
        var paths = ChannelStoragePaths.Create(
            channel, packaged, Path.Combine(root, "LocalAppData"),
            packaged ? Path.Combine(root, "PackageLocal") : null, root);
        var pseudo = new ResourceStrings(key =>
            LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(key)));

        foreach (var (path, suffix) in new[]
        {
            (paths.SessionDirectory, ""),
            (Path.Combine(paths.SessionDirectory, "storage"), @"\storage"),
            (Path.Combine(paths.SessionDirectory, "owner-v2.json"), @"\owner-v2.json")
        })
        {
            Assert.Equal(
                string.Format(
                    CultureInfo.CurrentCulture,
                    pseudo.GetString(ChannelStoragePaths.PrivateStorageUnavailableResourceKey),
                    displayRoot + suffix),
                paths.GetPrivateStorageUnavailableMessage(pseudo, path));
        }
    }

    [Fact]
    public void StoreRejectsAnAppDataUserRoot()
    {
        var userProfile = Path.Combine(Path.GetTempPath(), "PodWin-store-profile");
        var localAppData = Path.Combine(userProfile, "AppData", "Local");
        var packageLocal = Path.Combine(localAppData, "Packages", "MightyB.PodWin", "LocalState");

        var exception = Assert.Throws<ArgumentException>(() => ChannelStoragePaths.Create(
            RuntimeChannel.Store, true, localAppData, packageLocal, localAppData));

        Assert.Equal("userProfilePath", exception.ParamName);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, true)]
    [InlineData(RuntimeChannel.Store, false)]
    public void RejectsBuildAndPackageIdentityMismatch(RuntimeChannel channel, bool packaged)
    {
        Assert.Throws<InvalidOperationException>(() =>
            ChannelStoragePaths.Create(channel, packaged, Path.GetTempPath(), Path.GetTempPath(),
                Path.GetTempPath()));
    }

    [Fact]
    public void RejectsUnknownChannel()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ChannelStoragePaths.Create(RuntimeChannel.Unknown, false, Path.GetTempPath(), null,
                Path.GetTempPath()));
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, false, null, null)]
    [InlineData(RuntimeChannel.Store, true, null, null)]
    [InlineData(RuntimeChannel.Direct, false, "relative", null)]
    [InlineData(RuntimeChannel.Store, true, null, "relative")]
    public void RejectsMissingOrRelativeChannelRoot(
        RuntimeChannel channel, bool packaged, string? localAppData, string? packageLocalFolder)
    {
        Assert.Throws<ArgumentException>(() =>
            ChannelStoragePaths.Create(channel, packaged, localAppData, packageLocalFolder,
                channel == RuntimeChannel.Store ? localAppData : null));
    }

    private static void AssertRootsDoNotOverlap(string first, string second)
    {
        var firstRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first));
        var secondRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
        Assert.False(firstRoot.Equals(secondRoot, StringComparison.OrdinalIgnoreCase));
        Assert.False(firstRoot.StartsWith(
            secondRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.False(secondRoot.StartsWith(
            firstRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }
}
