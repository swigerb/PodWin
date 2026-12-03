using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AboutViewModelTests
{
    [Fact]
    public void PackageVersionFormatterUsesAllComponents() =>
        Assert.Equal("1.2.30.40", AboutVersionFormatter.FromPackageVersion(1, 2, 30, 40));

    [Theory]
    [InlineData(AboutVersionChannel.Direct, " 1.2.3-preview+build.45 ", "9.8.7", "1.2.3-preview")]
    [InlineData(AboutVersionChannel.Store, "1.2.3-preview+build.45", " 9.8.7.0 ", "9.8.7.0")]
    [InlineData(AboutVersionChannel.Direct, null, "9.8.7", null)]
    [InlineData(AboutVersionChannel.Store, "1.2.3", " ", null)]
    public void VersionFormatterUsesOnlyTheSelectedChannelAndReportsUnavailableVersions(
        AboutVersionChannel channel,
        string? informationalVersion,
        string? packageVersion,
        string? expected) =>
        Assert.Equal(expected, AboutVersionFormatter.Format(channel, informationalVersion, packageVersion));

    [Theory]
    [InlineData(AboutVersionChannel.Direct, " 1.2.3-preview+build.45 ", "9.8.7.0",
        "Version 1.2.3-preview · Direct")]
    [InlineData(AboutVersionChannel.Store, "1.2.3-preview+build.45", " 9.8.7.0 ",
        "Version 9.8.7.0 · Microsoft Store")]
    [InlineData(AboutVersionChannel.Direct, null, "9.8.7.0", "Version Not reported · Direct")]
    [InlineData(AboutVersionChannel.Store, "1.2.3", " ", "Version Not reported · Microsoft Store")]
    public void VersionLineIdentifiesTheSelectedChannelAndUnavailableVersion(
        AboutVersionChannel channel,
        string? informationalVersion,
        string? packageVersion,
        string expected)
    {
        var model = new AboutViewModel(
            LocalizationTests.English,
            new FakeLegalDocumentLauncher(),
            channel,
            informationalVersion,
            packageVersion);

        Assert.Equal(expected, model.VersionLine);
    }

    [Fact]
    public void CopyVersionWritesTheExactDisplayedLineOnce()
    {
        var clipboard = new RecordingClipboard();
        var model = new AboutViewModel(
            LocalizationTests.English,
            new FakeLegalDocumentLauncher(),
            AboutVersionChannel.Direct,
            "1.2.3+build.45",
            null,
            clipboard);

        model.CopyVersionCommand.Execute(null);

        Assert.Equal(["Version 1.2.3 · Direct"], clipboard.Text);
        Assert.All(clipboard.Options, options =>
            Assert.Equal(ClipboardWriteOptions.Private, options));
        Assert.Equal("Version copied", model.CopyStatus);
        Assert.True(model.HasCopyStatus);
    }

    [Fact]
    public void CopyVersionReportsAWriterFailure()
    {
        var clipboard = new RecordingClipboard { Result = false };
        var model = new AboutViewModel(LocalizationTests.English, new FakeLegalDocumentLauncher(),
            AboutVersionChannel.Direct, "1.2.3", null, clipboard);

        model.CopyVersionCommand.Execute(null);

        Assert.Equal("Couldn't copy version", model.CopyStatus);
        Assert.True(model.HasCopyStatus);
    }

    [Fact]
    public void CopyVersionReportsAMissingWriter()
    {
        var model = new AboutViewModel(LocalizationTests.English, new FakeLegalDocumentLauncher(),
            AboutVersionChannel.Direct, "1.2.3", null);

        model.CopyVersionCommand.Execute(null);

        Assert.Equal("Couldn't copy version", model.CopyStatus);
        Assert.True(model.HasCopyStatus);
    }

    [Theory]
    [InlineData(AboutVersionChannel.Direct, true, false)]
    [InlineData(AboutVersionChannel.Store, false, true)]
    public void StoreLinkSetMatchesTheInstalledChannel(
        AboutVersionChannel channel,
        bool showsInstallLink,
        bool showsWebListingLink)
    {
        var model = new AboutViewModel(
            LocalizationTests.English, new FakeLegalDocumentLauncher(), channel, "1.2.3", "1.2.3.0");

        Assert.Equal(showsInstallLink, model.ShowsStoreInstallLink);
        Assert.Equal(showsWebListingLink, model.ShowsStoreWebListingLink);
    }

    [Fact]
    public async Task SuccessfulDocumentLaunchUsesFixedDocumentIdentifierAndClearsNotice()
    {
        var launcher = new FakeLegalDocumentLauncher { Result = LegalDocumentLaunchResult.Opened };
        var model = CreateViewModel(launcher);
        var token = new CancellationTokenSource().Token;

        await model.OpenAsync(LegalDocument.License, token);

        Assert.Equal(LegalDocument.License, launcher.LastDocument);
        Assert.Equal(token, launcher.LastToken);
        Assert.Null(model.Notice);
        Assert.False(model.HasNotice);
    }

    [Theory]
    [InlineData(LegalDocumentLaunchResult.Missing, "AboutDocumentMissing")]
    [InlineData(LegalDocumentLaunchResult.Failed, "AboutDocumentLaunchFailed")]
    public async Task MissingOrFailedLaunchShowsLocalizedNonSensitiveNotice(
        LegalDocumentLaunchResult result,
        string expectedResource)
    {
        var launcher = new FakeLegalDocumentLauncher { Result = result };
        var model = CreateViewModel(launcher);

        await model.OpenAsync(LegalDocument.ThirdPartyNotices, CancellationToken.None);

        Assert.Equal(LegalDocument.ThirdPartyNotices, launcher.LastDocument);
        Assert.Equal(LocalizationTests.English.GetString(expectedResource), model.Notice);
        Assert.True(model.HasNotice);
        Assert.DoesNotContain(Path.GetTempPath(), model.Notice ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LegalDocumentPathsMatchPublishedTargetsAndStayWithinTheInstallationDirectory()
    {
        var installationDirectory = Path.Combine(Path.GetTempPath(), "PodWin-install");
        var root = Path.GetFullPath(installationDirectory);
        var expectedPaths = new[]
        {
            (LegalDocument.License, "LICENSE.txt"),
            (LegalDocument.Notice, "NOTICE.txt"),
            (LegalDocument.ThirdPartyNotices, Path.Combine("Assets", "THIRD_PARTY_NOTICES.txt"))
        };
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var rootPrefix = Path.EndsInDirectorySeparator(root)
            ? root
            : root + Path.DirectorySeparatorChar;

        foreach (var (document, relativePath) in expectedPaths)
        {
            Assert.True(LegalDocumentPathResolver.TryResolve(installationDirectory, document, out var path));
            Assert.Equal(Path.GetFullPath(Path.Combine(root, relativePath)), path);
            Assert.StartsWith(rootPrefix, path!, comparison);
        }

        Assert.False(LegalDocumentPathResolver.TryResolve(
            installationDirectory, (LegalDocument)int.MaxValue, out var invalidPath));
        Assert.Null(invalidPath);
    }

    [Fact]
    public async Task AboutCommandsResolveToShippedLaunchableTextFiles()
    {
        var launcher = new FakeLegalDocumentLauncher { Result = LegalDocumentLaunchResult.Opened };
        var model = CreateViewModel(launcher);
        var cases = new[]
        {
            (Command: model.OpenLicenseCommand, Document: LegalDocument.License, Path: "LICENSE.txt"),
            (Command: model.OpenNoticeCommand, Document: LegalDocument.Notice, Path: "NOTICE.txt"),
            (Command: model.OpenThirdPartyNoticesCommand, Document: LegalDocument.ThirdPartyNotices,
                Path: Path.Combine("Assets", "THIRD_PARTY_NOTICES.txt"))
        };

        foreach (var test in cases)
        {
            await test.Command.ExecuteAsync(null);

            Assert.Equal(test.Document, launcher.LastDocument);
            Assert.Equal(test.Path, LegalDocumentNames.GetContentPath(test.Document));
            Assert.Equal(Path.GetFileName(test.Path), LegalDocumentNames.GetFileName(test.Document));
            Assert.Equal(".txt", Path.GetExtension(test.Path), StringComparer.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(AboutVersionChannel.Direct, true)]
    [InlineData(AboutVersionChannel.Store, false)]
    public void ReleaseNotesShowDirectUpdatesOnlyForTheDirectChannel(AboutVersionChannel channel, bool expected) =>
        Assert.Equal(expected, new AboutViewModel(
            LocalizationTests.English, new FakeLegalDocumentLauncher(), channel, null, "1.2.3.0").ShowsDirectUpdateNotes);

    private static AboutViewModel CreateViewModel(FakeLegalDocumentLauncher launcher) =>
        new(LocalizationTests.English, launcher, AboutVersionChannel.Direct, "1.2.3+test", null);

    private sealed class FakeLegalDocumentLauncher : ILegalDocumentLauncher
    {
        public LegalDocumentLaunchResult Result { get; init; }
        public LegalDocument? LastDocument { get; private set; }
        public CancellationToken LastToken { get; private set; }

        public Task<LegalDocumentLaunchResult> LaunchAsync(
            LegalDocument document,
            CancellationToken cancellationToken)
        {
            LastDocument = document;
            LastToken = cancellationToken;
            return Task.FromResult(Result);
        }
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public bool Result { get; init; } = true;
        public List<string> Text { get; } = [];
        public List<ClipboardWriteOptions> Options { get; } = [];

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Text.Add(text);
            Options.Add(options);
            return Result;
        }
    }
}
