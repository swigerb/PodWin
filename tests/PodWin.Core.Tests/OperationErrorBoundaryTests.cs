using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;
using System.Globalization;

namespace PodWin.Core.Tests;

public sealed class OperationErrorBoundaryTests
{
    private const string secret = "PODWIN-TEST-SECRET-DO-NOT-RENDER";

    [Theory]
    [MemberData(nameof(SafeOperationFailures))]
    public async Task HandledFailuresProduceOnlyFixedLocalizedNotices(Exception failure, string key, string message)
    {
        var notices = new List<(string Title, string Message)>();
        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure),
            error => notices.Add(OperationErrorBoundary.OperationFailureNotice(error, LocalizationTests.English)));

        var notice = Assert.Single(notices);
        Assert.Equal("Operation failed", notice.Title);
        Assert.Equal(message, notice.Message);
        Assert.DoesNotContain(secret, notice.Title + notice.Message);
        var translated = OperationErrorBoundary.OperationFailureNotice(failure,
            new ResourceStrings(resourceKey => "translated:" + resourceKey));
        Assert.Equal(("translated:OperationFailedTitle", "translated:" + key), translated);
    }

    public static TheoryData<Exception, string, string> SafeOperationFailures => new()
    {
        { new WslcCommandException(5, secret), "OperationFailedRuntime",
            "WSLc reported a failure. Its outcome is unknown. Refresh the exact session before deciding whether to retry." },
        { new ImagePullException(unchecked((int)0x80070005)), "OperationFailedImagePull",
            "Image pull failed. Check the repository and tag, registry access, network connection, and available disk space. Private registry sign-in is not available in PodWin yet. Refresh inventory before retrying; partial layers may remain." },
        { new IOException(secret), "OperationFailedIo",
            "PodWin could not complete the input or output operation. Choose Discover and reconnect to the exact session before trying again." },
        { new IOException("outer " + secret, new InvalidOperationException("inner " + secret)), "OperationFailedIo",
            "PodWin could not complete the input or output operation. Choose Discover and reconnect to the exact session before trying again." },
        { new SessionOwnerException(secret, new IOException("inner " + secret)), "OperationFailedIo",
            "PodWin could not complete the input or output operation. Choose Discover and reconnect to the exact session before trying again." },
        { new System.Text.Json.JsonException(secret), "OperationFailedResponse",
            "The response could not be read. No current result was established. Choose Discover and reconnect to the exact session before trying again." },
        { new FormatException(secret), "OperationFailedResponse",
            "The response could not be read. No current result was established. Choose Discover and reconnect to the exact session before trying again." },
        { new InvalidDataException(secret), "OperationFailedResponse",
            "The response could not be read. No current result was established. Choose Discover and reconnect to the exact session before trying again." },
        { new TimeoutException(secret), "OperationFailedTimeout",
            "The operation did not finish in time. Its outcome is unknown. Refresh the exact session before deciding whether to retry." },
        { new System.ComponentModel.Win32Exception(87, secret), "OperationFailedWindows",
            "Windows could not complete the operation. Review the runtime installation and choose Discover before trying again." },
        { new UnauthorizedAccessException(secret), "OperationFailedAccessDenied",
            "Access was denied. Review permissions with your administrator before trying again. PodWin will not elevate." },
        { new System.ComponentModel.Win32Exception(5, secret), "OperationFailedAccessDenied",
            "Access was denied. Review permissions with your administrator before trying again. PodWin will not elevate." },
        { new FileNotFoundException(secret, secret), "OperationFailedUnavailable",
            "A required file or runtime component is unavailable. Review the installation and choose Discover before trying again." },
        { new DirectoryNotFoundException(secret), "OperationFailedUnavailable",
            "A required file or runtime component is unavailable. Review the installation and choose Discover before trying again." },
        { new System.ComponentModel.Win32Exception(2, secret), "OperationFailedUnavailable",
            "A required file or runtime component is unavailable. Review the installation and choose Discover before trying again." },
        { new System.ComponentModel.Win32Exception(3, secret), "OperationFailedUnavailable",
            "A required file or runtime component is unavailable. Review the installation and choose Discover before trying again." },
        { new ArgumentException(secret, secret), "OperationFailedValidation",
            "The request is not valid. Review the entered values and select an exact current target before trying again." },
        { new ArgumentOutOfRangeException(secret, secret, secret), "OperationFailedValidation",
            "The request is not valid. Review the entered values and select an exact current target before trying again." },
        { new ImagePullRefusedException(secret), "OperationFailedPullRefused",
            "The image pull was refused. Use a specific public image tag, confirm the exact running PodWin-owned environment, and review runtime availability before trying again." }
    };

    [Fact]
    public void UnknownFailureNoticeIsFixed()
    {
        var notice = OperationErrorBoundary.OperationFailureNotice(
            new InvalidOperationException(secret), LocalizationTests.English);
        Assert.Equal("Operation failed", notice.Title);
        Assert.Equal("PodWin could not complete the operation. Its outcome is unknown. Choose Discover and reconnect to the exact session before trying again.",
            notice.Message);
        Assert.DoesNotContain(secret, notice.Title + notice.Message);
    }

    [Fact]
    public async Task OutputLimitFailureIsReportedByTheOperationBoundary()
    {
        var failure = new InvalidDataException(secret);
        var reported = new List<Exception>();

        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure), reported.Add);

        Assert.Same(failure, Assert.Single(reported));
        var notice = OperationErrorBoundary.OperationFailureNotice(Assert.Single(reported), LocalizationTests.English);
        Assert.Equal("Operation failed", notice.Title);
        Assert.DoesNotContain(secret, notice.Title + notice.Message);
    }

    [Fact]
    public void DiscoveryFailurePreservesExistingSafeErrorNotice()
    {
        var current = DiscoveryNotice.FromFailure(LocalizationTests.English, new TimeoutException());

        Assert.Same(current, OperationErrorBoundary.DiscoveryFailureNotice(current,
            new InvalidOperationException("private runtime payload"), LocalizationTests.English));
    }

    [Fact]
    public void DiscoveryFailureReplacesCheckingNoticeWithSafeError()
    {
        var failure = new InvalidOperationException("private runtime payload");

        var notice = OperationErrorBoundary.DiscoveryFailureNotice(DiscoveryNotice.Checking(LocalizationTests.English), failure, LocalizationTests.English);

        Assert.Equal(DiscoveryNotice.FromFailure(LocalizationTests.English, failure), notice);
        Assert.True(notice.IsError);
        Assert.Equal("Retry discovery", notice.ActionLabel);
        Assert.DoesNotContain("private runtime payload", notice.Title + notice.Message);
    }

    [Theory]
    [MemberData(nameof(HandledOperationFailures))]
    public async Task KnownOperationFailuresAreReported(Exception failure)
    {
        var reported = new List<Exception>();

        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure), reported.Add);

        Assert.Same(failure, Assert.Single(reported));
    }

    public static TheoryData<Exception> HandledOperationFailures => new()
    {
        new IOException("operation message"),
        new System.Text.Json.JsonException("operation message"),
        new FormatException("operation message"),
        new TimeoutException("operation message"),
        new System.ComponentModel.Win32Exception(5, "operation message"),
        new UnauthorizedAccessException("operation message")
    };

    [Theory]
    [MemberData(nameof(UnlistedOperationFailures))]
    public async Task UnlistedOperationFailuresAreReportedWithSafeNotices(Exception failure)
    {
        var reported = new List<Exception>();

        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure), reported.Add);

        Assert.Same(failure, Assert.Single(reported));
        var notice = OperationErrorBoundary.OperationFailureNotice(failure, LocalizationTests.English);
        Assert.Equal("Operation failed", notice.Title);
        Assert.DoesNotContain(secret, notice.Title + notice.Message);
    }

    public static TheoryData<Exception> UnlistedOperationFailures => new()
    {
        new InvalidOperationException(secret),
        new NotSupportedException(secret),
        new UnlistedOperationException(secret)
    };

    private sealed class UnlistedOperationException(string message) : Exception(message) { }

    [Fact]
    public async Task ImagePullValidationFailureIsReportedByTheOperationBoundary()
    {
        var reported = new List<Exception>();
        var notices = new List<(string Title, string Message)>();

        await OperationErrorBoundary.RunAsync(() =>
        {
            new ImagePullRequest("https://registry.example/" + secret).Validate();
            return Task.CompletedTask;
        }, failure =>
        {
            reported.Add(failure);
            notices.Add(OperationErrorBoundary.OperationFailureNotice(failure, LocalizationTests.English,
                imagePullValidation: true));
        });

        var failure = Assert.IsType<ArgumentException>(Assert.Single(reported));
        Assert.Contains("Enter a repository", failure.Message);
        var notice = Assert.Single(notices);
        Assert.Equal("Operation failed", notice.Title);
        Assert.Equal("Enter a repository with an optional tag or sha256 digest, without a URL scheme or credentials. Review the reference before trying again.",
            notice.Message);
        Assert.DoesNotContain(secret, notice.Title + notice.Message);
        Assert.Equal(("translated:OperationFailedTitle", "translated:OperationFailedPullReference"),
            OperationErrorBoundary.OperationFailureNotice(failure,
                new ResourceStrings(key => "translated:" + key), imagePullValidation: true));
        Assert.Equal(("translated:OperationFailedTitle", "translated:OperationFailedValidation"),
            OperationErrorBoundary.OperationFailureNotice(failure, new ResourceStrings(key => "translated:" + key)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(unchecked((int)0x80070005))]
    public async Task ImagePullFailureReportsFixedRecoveryWithoutExceptionData(int nativeHResult)
    {
        var failure = new ImagePullException(nativeHResult);
        failure.Data["runtime details"] = secret;
        var notices = new List<(string Title, string Message)>();

        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure),
            error => notices.Add(OperationErrorBoundary.OperationFailureNotice(error, LocalizationTests.English)));

        var notice = Assert.Single(notices);
        Assert.Equal("Operation failed", notice.Title);
        Assert.Equal("Image pull failed. Check the repository and tag, registry access, network connection, and available disk space. Private registry sign-in is not available in PodWin yet. Refresh inventory before retrying; partial layers may remain.",
            notice.Message);
        Assert.DoesNotContain(secret, notice.Title + notice.Message);
        Assert.DoesNotContain(nativeHResult.ToString("X8", CultureInfo.InvariantCulture), notice.Title + notice.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("registry-token=PODWIN-SYNTHETIC-TOKEN")]
    [InlineData("C:\\private\\PODWIN-SYNTHETIC-PATH")]
    [InlineData("PODWIN-SYNTHETIC-LOG\u001b[31m")]
    public async Task RuntimeStderrDoesNotReachNotice(string untrustedText)
    {
        var notices = new List<(string Title, string Message)>();
        await OperationErrorBoundary.RunAsync(() => Task.FromException(new WslcCommandException(5, untrustedText)),
            error => notices.Add(OperationErrorBoundary.OperationFailureNotice(error, LocalizationTests.English)));

        var notice = Assert.Single(notices);
        Assert.Equal("Operation failed", notice.Title);
        Assert.Equal("WSLc reported a failure. Its outcome is unknown. Refresh the exact session before deciding whether to retry.",
            notice.Message);
        Assert.DoesNotContain(untrustedText, notice.Title + notice.Message);
    }

    [Fact]
    public async Task UnsupportedAllTagsIsReportedAsAnExpectedPullRefusal()
    {
        var reported = new List<Exception>();
        await OperationErrorBoundary.RunAsync(() =>
        {
            new ImagePullRequest("alpine", AllTags: true).Validate();
            return Task.CompletedTask;
        }, reported.Add);

        Assert.Contains("Pull a specific tag", Assert.IsType<ImagePullRefusedException>(Assert.Single(reported)).Message);
    }

    [Theory]
    [InlineData("Explicit consent for this exact image and owned environment is required.")]
    [InlineData("A confirmed running PodWin-owned environment is required. Pull will not create or start one.")]
    [InlineData("An owner operation is already in progress.")]
    public async Task ExpectedPullRefusalIsReportedByTheOperationBoundary(string message)
    {
        var failure = new ImagePullRefusedException(message);
        var reported = new List<Exception>();
        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure), reported.Add);
        Assert.Same(failure, Assert.Single(reported));
    }

    [Fact]
    public async Task UnsupportedOperationIsReported()
    {
        var failure = new NotSupportedException("unexpected failure");
        var reported = new List<Exception>();
        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure), reported.Add);
        Assert.Same(failure, Assert.Single(reported));
    }

    [Fact]
    public async Task ArgumentFailureIsReported()
    {
        var failure = new ArgumentException("unexpected argument failure");
        var reported = new List<Exception>();

        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure), reported.Add);

        Assert.Same(failure, Assert.Single(reported));
    }

    [Fact]
    public async Task CancellationStillPropagatesWithoutReporting()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var reported = new List<Exception>();
        var pending = OperationErrorBoundary.RunAsync(() => Task.FromCanceled(cancellation.Token), reported.Add);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.True(pending.IsCanceled);
        Assert.Empty(reported);
    }

    [Fact]
    public async Task SuccessDoesNotReportFailure()
    {
        var ran = false;
        var reported = new List<Exception>();

        await OperationErrorBoundary.RunAsync(() =>
        {
            ran = true;
            return Task.CompletedTask;
        }, reported.Add);

        Assert.True(ran);
        Assert.Empty(reported);
    }

    [Fact]
    public async Task FailureInDisplayCallbackIsNotSilentlyCaught()
    {
        var displayFailure = new InvalidOperationException("display failure");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OperationErrorBoundary.RunAsync(() => Task.FromException(new IOException()),
                _ => throw displayFailure));

        Assert.Same(displayFailure, actual);
    }
}
