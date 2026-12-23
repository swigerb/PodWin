using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;

namespace PodWin.Presentation;

public enum AboutVersionChannel
{
    Direct,
    Store
}

public static class AboutVersionFormatter
{
    public static string FromPackageVersion(
        ushort major, ushort minor, ushort build, ushort revision) =>
        FormattableString.Invariant($"{major}.{minor}.{build}.{revision}");

    public static string? Format(
        AboutVersionChannel channel,
        string? informationalVersion,
        string? packageVersion)
    {
        var version = channel switch
        {
            AboutVersionChannel.Direct => StripBuildMetadata(informationalVersion),
            AboutVersionChannel.Store => packageVersion?.Trim(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(version) ? null : version;
    }

    private static string? StripBuildMetadata(string? version)
    {
        if (version is null)
            return null;

        var trimmed = version.Trim();
        var metadata = trimmed.IndexOf('+');
        return metadata < 0 ? trimmed : trimmed[..metadata];
    }
}

public sealed partial class AboutViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly ILegalDocumentLauncher launcher;
    private readonly IClipboardTextWriter? clipboard;

    public AboutViewModel(
        IUiStrings strings,
        ILegalDocumentLauncher launcher,
        AboutVersionChannel channel,
        string? informationalVersion,
        string? packageVersion,
        IClipboardTextWriter? clipboard = null)
    {
        this.strings = strings;
        this.launcher = launcher;
        this.clipboard = clipboard;
        AppName = strings.GetString("AboutAppName");
        var version = AboutVersionFormatter.Format(channel, informationalVersion, packageVersion)
            ?? strings.GetString("AboutVersionNotReported");
        var channelName = strings.GetString(channel == AboutVersionChannel.Direct
            ? "PodWinChannelDirect"
            : "PodWinChannelStore");
        VersionLine = string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString("AboutVersionLine"),
            version,
            channelName);
        LicenseName = strings.GetString("AboutLicenseName");
        LicenseActionText = strings.GetString("AboutLicenseAction");
        NoticeActionText = strings.GetString("AboutNoticeAction");
        ThirdPartyNoticesActionText = strings.GetString("AboutThirdPartyNoticesAction");
        LicenseAccessKey = strings.GetString("AboutLicenseAccessKey");
        NoticeAccessKey = strings.GetString("AboutNoticeAccessKey");
        ThirdPartyNoticesAccessKey = strings.GetString("AboutThirdPartyNoticesAccessKey");
        StatusTitle = strings.GetString("AboutStatusTitle");
        ShowsStoreInstallLink = channel == AboutVersionChannel.Direct;
        ShowsStoreWebListingLink = channel == AboutVersionChannel.Store;
        ShowsDirectUpdateNotes = channel == AboutVersionChannel.Direct;
    }

    public bool ShowsStoreInstallLink { get; }
    public bool ShowsStoreWebListingLink { get; }

    /// <summary>
    /// The updater and release-feed notes describe the Direct channel only; the Store channel updates through the Store.
    /// </summary>
    public bool ShowsDirectUpdateNotes { get; }

    public string AppName { get; }
    public string VersionLine { get; }
    public string LicenseName { get; }
    public string LicenseActionText { get; }
    public string NoticeActionText { get; }
    public string ThirdPartyNoticesActionText { get; }
    public string LicenseAccessKey { get; }
    public string NoticeAccessKey { get; }
    public string ThirdPartyNoticesAccessKey { get; }
    public string StatusTitle { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; private set; }

    public bool HasNotice => Notice is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCopyStatus))]
    public partial string? CopyStatus { get; private set; }

    public bool HasCopyStatus => CopyStatus is not null;

    [RelayCommand]
    private void CopyVersion()
    {
        var copied = clipboard is not null
            && ClipboardCopy.TryCopy(clipboard, () => VersionLine, ClipboardWriteOptions.Private);
        // Every press is confirmed, so the same result is new again after it is cleared.
        CopyStatus = null;
        CopyStatus = strings.GetString(copied ? "AboutVersionCopied" : "AboutVersionCopyFailed");
    }

    [RelayCommand]
    private Task OpenLicenseAsync(CancellationToken cancellationToken) =>
        OpenAsync(LegalDocument.License, cancellationToken);

    [RelayCommand]
    private Task OpenNoticeAsync(CancellationToken cancellationToken) =>
        OpenAsync(LegalDocument.Notice, cancellationToken);

    [RelayCommand]
    private Task OpenThirdPartyNoticesAsync(CancellationToken cancellationToken) =>
        OpenAsync(LegalDocument.ThirdPartyNotices, cancellationToken);

    public async Task OpenAsync(LegalDocument document, CancellationToken cancellationToken)
    {
        var result = await launcher.LaunchAsync(document, cancellationToken);
        Notice = result switch
        {
            LegalDocumentLaunchResult.Opened => null,
            LegalDocumentLaunchResult.Missing => strings.GetString("AboutDocumentMissing"),
            LegalDocumentLaunchResult.Failed => strings.GetString("AboutDocumentLaunchFailed"),
            _ => throw new InvalidOperationException($"Unknown legal document launch result: {result}.")
        };
    }
}
