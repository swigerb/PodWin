using PodWin.App;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class WslcSdkFailureTests
{
    private const int podWinUpdateNeeded = unchecked((int)0x8004060B);
    private const int containersBlocked = unchecked((int)0x8004060C);
    private const int registryBlocked = unchecked((int)0x8004060D);
    private const int wslUpdateNeeded = unchecked((int)0x80040615);
    private const int networkNotFound = unchecked((int)0x80040609);

    public static TheoryData<int, string> KnownFailures => new()
    {
        { podWinUpdateNeeded, "Check the Microsoft Store for a PodWin update." },
        { wslUpdateNeeded, "Run wsl --update in a terminal, then try again." },
        { containersBlocked, "Your organization has turned off WSL containers on this PC." },
        { registryBlocked, "Your organization does not allow images from this registry." }
    };

    // Sessions are in SessionLaunchSdkFailureTests: they reach the user through the launch flow, not through this notice.
    [Theory]
    [MemberData(nameof(KnownFailures))]
    public async Task ImageSandboxTrialAndSetupSurfacesSayWhatToDo(int hresult, string expected)
    {
        var strings = LocalizationTests.English;
        var native = new IOException("native text", hresult);

        AssertPlain(OperationErrorBoundary.OperationFailureNotice(new ImagePullException(hresult), strings).Message);
        var outcome = new OutcomeBannerViewModel(strings);
        await new ImagePullViewModel(strings, outcome).RunAsync(new(70, "PodWin"),
            (_, _) => Task.FromException(new ImagePullException(hresult)), CancellationToken.None);
        AssertPlain(outcome.Message);
        AssertPlain(new ImageLoadViewModel(strings, outcome).Report(new(
            ImageLoadOutcome.Failed, ImageLoadRefusal.None, ArchiveStageFailure.None, hresult, new(ArchiveCleanupState.Succeeded))).Detail);
        AssertPlain(HumanSandboxTrialText.Unexpected(strings, new SessionOwnerException("start", native)));
        // The setup checklist keeps its own guidance and the code, for support.
        var detail = Assert.Single(DiscoveryNotice.FromPrerequisites(strings,
            new([new(PrerequisiteFailure.SdkProbe, HResult: hresult)])).Checklist).Detail;
        Assert.Contains(expected, detail, StringComparison.Ordinal);
        Assert.Contains($"0x{hresult:X8}", detail, StringComparison.Ordinal);

        void AssertPlain(string message)
        {
            Assert.Contains(expected, message, StringComparison.Ordinal);
            Assert.DoesNotContain("0x", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("native text", message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(KnownFailures))]
    public void RunKeepsItsOutcomeAndAddsTheReason(int hresult, string expected)
    {
        var strings = LocalizationTests.English;
        var created = ContainerRunOutcomePresenter.Report(strings, new(
            OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.Unclassified, "abc123", null, hresult));
        Assert.StartsWith("The container was created and left in place. ", created.Detail, StringComparison.Ordinal);
        Assert.Contains(expected, created.Detail, StringComparison.Ordinal);
        Assert.EndsWith("abc123.", created.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ACliFailureThatNamesThePolicyIsClassifiedLikeTheSdkCode()
    {
        var strings = LocalizationTests.English;
        var cli = new WslcCommandException(1, "Error code: WSLC_E_CONTAINER_DISABLED");

        Assert.Equal(WslcSdkFailure.ContainersBlockedByPolicy, WslcSdkFailures.Classify(cli));
        Assert.Equal(WslcSdkFailure.ContainersBlockedByPolicy,
            WslcSdkFailures.Classify(new InvalidOperationException("outer", cli)));
        Assert.Equal(strings.GetString("WslcFailureContainersBlocked"),
            OperationErrorBoundary.OperationFailureNotice(cli, strings).Message);

        var unrelated = new WslcCommandException(1, "unrelated stderr");
        Assert.Equal(WslcSdkFailure.None, WslcSdkFailures.Classify(unrelated));
        Assert.Equal(strings.GetString("OperationFailedRuntime"),
            OperationErrorBoundary.OperationFailureNotice(unrelated, strings).Message);
    }

    [Fact]
    public void OtherCodesKeepTheGeneralMessage()
    {
        var strings = LocalizationTests.English;
        foreach (var hresult in new[] { networkNotFound, unchecked((int)0x80004005), 0 })
        {
            Assert.Equal(WslcSdkFailure.None, WslcSdkFailures.Classify(hresult));
            Assert.Equal(strings.GetString("OperationFailedImagePull"),
                OperationErrorBoundary.OperationFailureNotice(new ImagePullException(hresult), strings).Message);
        }
        Assert.Equal(WslcSdkFailure.None, WslcSdkFailures.Classify((int?)null));
        Assert.Contains("0x80040609", HumanSandboxTrialText.Unexpected(strings, new IOException("", networkNotFound)),
            StringComparison.Ordinal);
    }
}
