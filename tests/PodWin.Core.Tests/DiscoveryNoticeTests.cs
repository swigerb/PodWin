using System.ComponentModel;
using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DiscoveryNoticeTests
{
    private static readonly string[] approvedHelpHosts = ["learn.microsoft.com", "github.com"];
    private static readonly IUiStrings strings = LocalizationTests.English;

    public static TheoryData<PrerequisiteFailure, string, string, string?, string?> FailureGuidance =>
        new()
        {
            { PrerequisiteFailure.UnsupportedArchitecture, "Container features are unavailable on this processor architecture", "PodWin could not recognize this PC's processor architecture, so container features that use the WSLc runtime are unavailable. PodWin has not changed anything on this PC. You can still review PodWin settings and local diagnostics, and read the offline user guide.", null, null },
            { PrerequisiteFailure.Configuration, "Runtime configuration is not qualified", "The Windows, WSLc, or SDK configuration does not meet PodWin's reviewed requirements. Review Microsoft WSLc setup guidance and choose Check again; make any environment changes outside PodWin.", "https://learn.microsoft.com/windows/wsl/wsl-container", "Microsoft WSLc setup" },
            { PrerequisiteFailure.WslcMissing, "WSLc was not found", "The WSLc executable was not found at the configured Microsoft WSL location. Review Microsoft WSLc setup guidance and choose Check again; make any environment changes outside PodWin.", "https://learn.microsoft.com/windows/wsl/wsl-container", "Microsoft WSLc setup" },
            { PrerequisiteFailure.WslMissing, "Windows WSL was not found", "The Windows WSL executable was not found. Review Microsoft's WSL setup guidance and choose Check again; make any environment changes outside PodWin.", "https://learn.microsoft.com/windows/wsl/install", "Microsoft WSL setup" },
            { PrerequisiteFailure.WslVersionUnknown, "WSL version could not be read", "The WSL package version could not be read, so its readiness is unknown. Review Microsoft's troubleshooting guidance and choose Check again.", "https://learn.microsoft.com/windows/wsl/troubleshooting", "Microsoft WSL troubleshooting" },
            { PrerequisiteFailure.WslTooOld, "WSL is below the required version", "The WSL package does not meet Microsoft's 2.9.3 minimum for WSLc. Review Microsoft's WSL commands and decide whether to change WSL outside PodWin; then choose Check again.", "https://learn.microsoft.com/windows/wsl/basic-commands", "Microsoft WSL commands" },
            { PrerequisiteFailure.PlatformMissing, "Virtual Machine Platform is missing", "The prerequisite check reports that the Windows Virtual Machine Platform feature is missing. Review Microsoft WSL setup guidance, then choose Check again; make any Windows changes outside PodWin.", "https://learn.microsoft.com/windows/wsl/install", "Microsoft WSL setup" },
            { PrerequisiteFailure.WslPackageMissing, "Microsoft WSL package is missing", "The prerequisite check reports that the Microsoft WSL package is missing. Review Microsoft's WSL setup guidance and choose Check again; make any environment changes outside PodWin.", "https://learn.microsoft.com/windows/wsl/install", "Microsoft WSL setup" },
            { PrerequisiteFailure.SdkNeedsUpdate, "WSLc SDK needs attention", "The WSLc SDK reports that a supported version change is required. Review Microsoft WSLc guidance and the supported PodWin/runtime combination before changing anything outside PodWin; then choose Check again.", "https://learn.microsoft.com/windows/wsl/wsl-container", "Microsoft WSLc setup" },
            { PrerequisiteFailure.UnknownComponent, "WSLc reported an unknown missing component", "The WSLc SDK reported a missing component PodWin does not recognize, so readiness is unknown. Review Microsoft WSLc guidance or ask your administrator, then choose Check again.", "https://learn.microsoft.com/windows/wsl/wsl-container", "Microsoft WSLc setup" },
            { PrerequisiteFailure.HostProbe, "Windows or WSLc details could not be checked", "The prerequisite check could not read Windows or WSLc system details. Review Microsoft's WSL troubleshooting guidance and choose Check again.", "https://learn.microsoft.com/windows/wsl/troubleshooting", "Microsoft WSL troubleshooting" },
            { PrerequisiteFailure.WslProbe, "WSL version check failed", "The WSL version query failed or timed out, so readiness is unknown. Review Microsoft's troubleshooting guidance and choose Check again.", "https://learn.microsoft.com/windows/wsl/troubleshooting", "Microsoft WSL troubleshooting" },
            { PrerequisiteFailure.SdkProbe, "WSLc component check failed", "The WSLc SDK component check could not complete, so readiness is unknown. Review Microsoft WSLc guidance or ask your administrator, then choose Check again.", "https://learn.microsoft.com/windows/wsl/wsl-container", "Microsoft WSLc setup" }
        };

    public static TheoryData<PrerequisiteFailure, bool> ReportedMissingByFailure =>
        new()
        {
            { PrerequisiteFailure.UnsupportedArchitecture, true },
            { PrerequisiteFailure.Configuration, true },
            { PrerequisiteFailure.WslcMissing, true },
            { PrerequisiteFailure.WslMissing, true },
            { PrerequisiteFailure.WslTooOld, true },
            { PrerequisiteFailure.PlatformMissing, true },
            { PrerequisiteFailure.WslPackageMissing, true },
            { PrerequisiteFailure.SdkNeedsUpdate, true },
            { PrerequisiteFailure.WslVersionUnknown, false },
            { PrerequisiteFailure.UnknownComponent, false },
            { PrerequisiteFailure.HostProbe, false },
            { PrerequisiteFailure.WslProbe, false },
            { PrerequisiteFailure.SdkProbe, false }
        };

    [Fact]
    public void InitialAndCheckingDescribeOnlyDiscoveryWithoutClaimingMutationIsUnavailable()
    {
        Assert.Equal("Discovery only", DiscoveryNotice.Initial(strings).Title);
        Assert.Equal("Discover checks WSLc without opening a session. No inventory has been read.",
            DiscoveryNotice.Initial(strings).Message);
        Assert.Equal("Checking WSLc", DiscoveryNotice.Checking(strings).Title);
        Assert.Equal("Discovery is in progress. No session is being opened.", DiscoveryNotice.Checking(strings).Message);
        Assert.All(new[] { DiscoveryNotice.Initial(strings), DiscoveryNotice.Checking(strings) }, notice =>
        {
            Assert.Equal("Discover", notice.ActionLabel);
            Assert.False(notice.IsError);
            Assert.DoesNotContain("modify containers", notice.Message);
        });
    }

    [Fact]
    public void ShellObservesViewModelCheckingBeforeDiscoveryFinishes()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        Assert.Contains("viewModel.PropertyChanged += Discovery_PropertyChanged;", source);
        Assert.Contains("viewModel.PropertyChanged -= Discovery_PropertyChanged;", source);
        var handler = source.Split("private void Discovery_PropertyChanged", 2)[1]
            .Split("private async Task DiscoverAsync", 2)[0];
        Assert.Contains("args.PropertyName != nameof(MainViewModel.Discovery)", handler);
        Assert.Contains("viewModel.Discovery == DiscoveryNotice.Checking(strings)", handler);
        Assert.Contains("ApplyNoticeChrome();", handler);
        Assert.Contains("SetNotice(InfoBarSeverity.Informational, viewModel.Discovery.Title, viewModel.Discovery.Message, discoveryNotice: true);",
            handler);
    }

    [Fact]
    public void ShellProjectsDisplayedPrerequisiteStateToEveryPage()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        var body = source.Split("private void ApplyNoticeChrome()", 2)[1]
            .Split("private async Task DiscoverAsync", 2)[0];

        Assert.Contains("viewModel.RuntimeAvailability", body, StringComparison.Ordinal);
        Assert.Contains("chrome.ShowChecklist", body, StringComparison.Ordinal);
        Assert.Contains("viewModel.Discovery.RuntimeAvailability", body, StringComparison.Ordinal);
        Assert.Contains("pages.AgentSandboxes.RuntimeAvailability", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ArchitectureOnlyPrerequisiteNoticeIsOpenAndInformational()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        var failureHandler = source.Split("private async Task RunOperationAsync", 2)[1]
            .Split("private void ApplyInventory", 2)[0];
        var setNotice = source.Split("private void SetNotice", 2)[1]
            .Split("private void ShowOperationFailureNotice", 2)[0];

        Assert.Contains("notice is { IsError: false }", failureHandler, StringComparison.Ordinal);
        Assert.Contains("InfoBarSeverity.Informational", failureHandler, StringComparison.Ordinal);
        Assert.Contains("RuntimeAvailability.UnavailableOnThisPc", setNotice, StringComparison.Ordinal);
        Assert.Contains("Notice.IsOpen =", setNotice, StringComparison.Ordinal);
    }

    [Fact]
    public void MixedArchitectureAndFixableIssuesKeepTheChecklistSummary()
    {
        var notice = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.UnsupportedArchitecture), new(PrerequisiteFailure.WslMissing)]));

        Assert.Equal(2, notice.Checklist.Count);
        Assert.Equal("Prerequisites need attention", notice.Title);
        Assert.Equal(
            "The prerequisite check reported 2 items that block discovery. PodWin has not changed Windows, WSL, or WSLc.",
            notice.Message);
        Assert.NotEqual(strings.GetString("DiscoveryRuntimeUnavailableSummary"), notice.Message);
        Assert.True(notice.IsError);
        Assert.False(notice.CanRetryPrerequisites);
    }

    [Theory]
    [InlineData(true, true, true, true, true, false)]
    [InlineData(false, true, true, false, false, false)]
    [InlineData(true, false, true, false, false, true)]
    [InlineData(false, false, true, false, false, false)]
    [InlineData(true, false, false, false, false, false)]
    public void PrerequisiteChromeFollowsOnlyTheDisplayedDiscoveryNotice(
        bool displayedIsDiscovery, bool hasChecklist, bool hasHelpLink,
        bool showChecklist, bool showActions, bool showHelpLink)
    {
        var visibility = PrerequisiteNoticeVisibility.For(displayedIsDiscovery, hasChecklist, hasHelpLink);
        Assert.Equal(showChecklist, visibility.ShowChecklist);
        Assert.Equal(showActions, visibility.ShowActions);
        Assert.Equal(showHelpLink, visibility.ShowHelpLink);
    }

    [Fact]
    public void PrerequisiteChromeIsHiddenWhileAnUnrelatedNoticeIsDisplayedAndRestoredWithDiscovery()
    {
        const bool hasChecklist = true;
        Assert.True(PrerequisiteNoticeVisibility.For(displayedIsDiscoveryNotice: true, hasChecklist, hasHelpLink: true).ShowChecklist);
        var replaced = PrerequisiteNoticeVisibility.For(displayedIsDiscoveryNotice: false, hasChecklist, hasHelpLink: true);
        Assert.Equal(new PrerequisiteNoticeVisibility(false, false, false), replaced);
        var restored = PrerequisiteNoticeVisibility.For(displayedIsDiscoveryNotice: true, hasChecklist, hasHelpLink: true);
        Assert.Equal(new PrerequisiteNoticeVisibility(true, true, false), restored);
    }


    [Fact]
    public void FailuresHaveSpecificSafeMessagesAndRetryActions()
    {
        const string privateOutput = "private runtime output";
        (Exception[] Errors, string Title, string Message)[] cases =
        [
            ([new FileNotFoundException(privateOutput), new DirectoryNotFoundException(privateOutput),
                new Win32Exception(2, privateOutput), new Win32Exception(3, privateOutput)],
                "WSLc executable not found",
                "WSLc is unavailable at the configured Microsoft WSL installation location. Review official WSLc setup instructions, then retry discovery."),
            ([new UnauthorizedAccessException(privateOutput), new Win32Exception(5, privateOutput)],
                "WSLc access denied",
                "Windows denied access to WSLc. Review installation permissions with your administrator, then retry discovery. PodWin will not elevate."),
            ([new TimeoutException(privateOutput)], "WSLc discovery timed out",
                "WSLc did not finish discovery in time. Review official setup guidance and retry discovery. Runtime readiness is unknown."),
            ([new JsonException(privateOutput), new FormatException(privateOutput), new InvalidDataException(privateOutput)],
                "WSLc response could not be read",
                "WSLc returned an unreadable or unsupported discovery response. Review official setup guidance and retry discovery. No inventory result was applied."),
            ([new WslcCommandException(5, privateOutput)], "WSLc discovery failed",
                "WSLc reported a discovery failure. Review official setup guidance and retry discovery. This does not mean there are no sessions."),
            ([new IOException(privateOutput), new Win32Exception(193, privateOutput)], "WSLc readiness is unknown",
                "PodWin could not verify WSLc. Review official setup guidance and retry discovery. No inventory result was applied.")
        ];
        foreach (var (errors, title, message) in cases)
        foreach (var error in errors)
        {
            var notice = DiscoveryNotice.FromFailure(strings, error);
            Assert.Equal(title, notice.Title);
            Assert.Equal(message, notice.Message);
            Assert.True(notice.IsError);
            Assert.Equal("Retry discovery", notice.ActionLabel);
            Assert.DoesNotContain(privateOutput, notice.ToString());
        }
    }

    [Fact]
    public void EmptyDiscoveryIsNotHealthOrOtherEngineInventory()
    {
        var empty = DiscoveryNotice.FromEnvironment(strings, new("3.0.4", "3.0.4", []));
        Assert.Equal("No existing WSLc sessions", empty.Title);
        Assert.Equal("Discovery succeeded, but no sessions were found. Discovery never creates a session. Review the intended runtime and session details; Docker Desktop, Podman, and Rancher Desktop inventories are separate.", empty.Message);
        Assert.Equal("Retry discovery", empty.ActionLabel);
        Assert.False(empty.IsError);
        var unreviewed = DiscoveryNotice.FromEnvironment(strings, new("3.0.2", "3.0.2", []));
        Assert.Equal("WSLc version is not supported", unreviewed.Title);
        Assert.Equal("PodWin requires WSLc client 3.0.3 or later, and the reported version is missing, malformed, or older. Follow official setup guidance to update WSL, then retry discovery. No session will be opened.", unreviewed.Message);
        Assert.Equal("Retry discovery", unreviewed.ActionLabel);
    }

    [Fact]
    public void SetupLinkPointsToOfficialGuidanceWithoutPromisingOwnedEnvironments()
    {
        Assert.Equal(DiscoveryNotice.Initial(strings).Message, strings.GetString("ShellDiscoveryNotice.Message"));
        Assert.Equal("https://learn.microsoft.com/windows/wsl/wsl-container", DiscoveryNotice.SetupUri.AbsoluteUri);
        Assert.Equal("Discovery only", DiscoveryNotice.Initial(strings).Title);
        Assert.Equal("Discover checks WSLc without opening a session. No inventory has been read.", DiscoveryNotice.Initial(strings).Message);
    }

    [Theory]
    [MemberData(nameof(FailureGuidance))]
    public void EachPrerequisiteFailureHasDistinctActionableGuidanceAndOneApprovedLink(
        PrerequisiteFailure failure, string expectedTitle, string expectedMessage, string? expectedHelpUri,
        string? expectedHelpLabel)
    {
        var notice = DiscoveryNotice.FromPrerequisites(strings, new([new(failure)]));
        var item = Assert.Single(notice.Checklist);

        Assert.Equal(failure == PrerequisiteFailure.UnsupportedArchitecture
            ? "Container features aren't available on this PC"
            : "Prerequisites need attention", notice.Title);
        Assert.Equal(expectedTitle, item.Title);
        Assert.Equal(expectedMessage, item.Detail);
        Assert.DoesNotContain("Discover to re-check", item.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(failure != PrerequisiteFailure.UnsupportedArchitecture, notice.IsError);
        if (failure == PrerequisiteFailure.UnsupportedArchitecture)
        {
            Assert.Equal(RuntimeAvailability.UnavailableOnThisPc, notice.RuntimeAvailability);
            Assert.Equal("Discover", notice.ActionLabel);
            Assert.False(notice.CanRetryPrerequisites);
            Assert.False(notice.HasHelpLink);
            Assert.Null(notice.HelpUri);
            Assert.Null(notice.HelpLabel);
            Assert.False(item.HasHelpLink);
            Assert.Null(item.HelpUri);
            Assert.Null(item.HelpLabel);
            Assert.Equal("Unavailable in this version", item.Status);
            Assert.Equal(
                "PodWin can't recognize this PC's processor architecture, so container features are turned off. PodWin has not changed Windows, WSL, or WSLc.",
                notice.Message);
            Assert.NotEqual(
                strings.GetString("DiscoveryPrerequisiteChecklistSummaryOne"),
                notice.Message);
            Assert.DoesNotContain("Check again", item.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("setup", item.Detail, StringComparison.OrdinalIgnoreCase);
            var chrome = PrerequisiteNoticeVisibility.For(
                displayedIsDiscoveryNotice: true, hasChecklist: true, hasHelpLink: false,
                canRetry: notice.CanRetryPrerequisites);
            Assert.True(chrome.ShowChecklist);
            Assert.False(chrome.ShowActions);
            Assert.False(chrome.ShowHelpLink);
        }
        else
        {
            Assert.Equal(
                strings.GetString("DiscoveryPrerequisiteChecklistSummaryOne"),
                notice.Message);
            Assert.Contains("choose Check again", item.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Retry discovery", notice.ActionLabel);
            Assert.True(notice.CanRetryPrerequisites);
            Assert.True(notice.HasHelpLink);
            Assert.NotNull(notice.HelpUri);
            Assert.Equal(expectedHelpUri, notice.HelpUri.AbsoluteUri);
            Assert.Equal(expectedHelpLabel, notice.HelpLabel);
            Assert.Equal(expectedHelpUri, item.HelpUri!.AbsoluteUri);
            Assert.Equal(expectedHelpLabel, item.HelpLabel);
            Assert.True(item.HasHelpLink);
            Assert.Equal(Uri.UriSchemeHttps, notice.HelpUri.Scheme);
            Assert.Contains(notice.HelpUri.Host, approvedHelpHosts);
            Assert.False(string.IsNullOrWhiteSpace(notice.HelpLabel));
        }
        Assert.DoesNotContain("install", item.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("repair", item.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("elevat", item.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PodWin will", item.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(ReportedMissingByFailure))]
    public void OnlyVerifiedMissingPrerequisitesAreReportedMissing(PrerequisiteFailure failure, bool reportedMissing)
    {
        var item = Assert.Single(DiscoveryNotice.FromPrerequisites(strings, new([new(failure)])).Checklist);

        Assert.Equal(reportedMissing, item.IsReportedMissing);
        var statusKey = failure == PrerequisiteFailure.UnsupportedArchitecture
            ? "PrerequisiteStatusUnavailable"
            : reportedMissing ? "PrerequisiteStatusNeedsAttention" : "PrerequisiteStatusNotVerified";
        Assert.Equal(
            strings.GetString(statusKey),
            item.Status);
    }

    [Fact]
    public void EqualPrerequisiteNoticesAreEqualIncludingChecklistHash()
    {
        var first = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.WslcMissing), new(PrerequisiteFailure.SdkProbe)]));
        var second = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.SdkProbe), new(PrerequisiteFailure.WslcMissing)]));

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void PrerequisiteNoticesWithDifferentChecklistDetailsAreNotEqual()
    {
        var first = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.Configuration, "first detail")]));
        var second = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.Configuration, "second detail")]));

        Assert.NotEqual(first.Checklist[0].Detail, second.Checklist[0].Detail);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void RepeatedFailureKindsGetSequentialHelpAutomationIds()
    {
        var notice = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.Configuration, "first"), new(PrerequisiteFailure.Configuration, "second"),
                new(PrerequisiteFailure.Configuration, "third")]));

        Assert.Equal(["PrerequisiteHelpConfiguration", "PrerequisiteHelpConfiguration2", "PrerequisiteHelpConfiguration3"],
            notice.Checklist.Select(item => item.HelpAutomationId));
        Assert.Equal([1, 2, 3], notice.Checklist.Select(item => item.Occurrence));
    }

    [Fact]
    public void MultiplePrerequisiteFailuresUseExplicitPriorityAndStableOrdering()
    {
        var report = new RuntimePrerequisiteReport(
        [
            new(PrerequisiteFailure.SdkProbe),
            new(PrerequisiteFailure.Configuration, "configuration detail"),
            new(PrerequisiteFailure.PlatformMissing),
            new(PrerequisiteFailure.WslcMissing),
            new(PrerequisiteFailure.WslMissing)
        ]);

        var notice = DiscoveryNotice.FromPrerequisites(strings, report);
        var expected = new[]
        {
            (PrerequisiteFailure.WslcMissing, "WSLc was not found"),
            (PrerequisiteFailure.WslMissing, "Windows WSL was not found"),
            (PrerequisiteFailure.PlatformMissing, "Virtual Machine Platform is missing"),
            (PrerequisiteFailure.Configuration, "Runtime configuration is not qualified"),
            (PrerequisiteFailure.SdkProbe, "WSLc component check failed")
        };

        Assert.Equal("Prerequisites need attention", notice.Title);
        Assert.Equal(expected.Select(entry => entry.Item1), notice.Checklist.Select(item => item.Failure));
        Assert.Equal(expected.Select(entry => entry.Item2), notice.Checklist.Select(item => item.Title));
        Assert.Equal(5, notice.Checklist.Count);
        Assert.Equal(DiscoveryNotice.SetupUri, notice.HelpUri);
    }

    [Theory]
    [InlineData("https://example.com/help")]
    [InlineData("http://learn.microsoft.com/windows/wsl/install")]
    [InlineData("https://learn.microsoft.com@evil.com/")]
    [InlineData("https://user:pass@learn.microsoft.com/")]
    [InlineData("https://learn.microsoft.com:8443/")]
    [InlineData("https://learn.microsoft.com.evil.com/")]
    [InlineData("https://evil-microsoft.com/")]
    [InlineData("relative/path")]
    public void DocumentationLinkAllowListRejectsInvalidUris(string uriString)
    {
        Assert.Throws<ArgumentException>(() =>
            DiscoveryNotice.ValidateDocumentationUri(new Uri(uriString, UriKind.RelativeOrAbsolute)));
    }

    [Theory]
    [InlineData("https://learn.microsoft.com:443/windows/wsl/install")]
    [InlineData("https://LEARN.MICROSOFT.COM/windows/wsl/install")]
    public void DocumentationLinkAllowListAcceptsNormalizedUris(string uriString)
    {
        var uri = DiscoveryNotice.ValidateDocumentationUri(new Uri(uriString, UriKind.RelativeOrAbsolute));

        Assert.Equal("https://learn.microsoft.com/windows/wsl/install", uri.AbsoluteUri);
    }

    [Fact]
    public void PrerequisiteHResultRetainsDecimalAndHexFormatting()
    {
        const int hresult = unchecked((int)0x80004005);
        var notice = DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.WslProbe, HResult: hresult)]));

        Assert.Contains($"HResult={hresult} (0x80004005).", Assert.Single(notice.Checklist).Detail, StringComparison.Ordinal);
    }
}
