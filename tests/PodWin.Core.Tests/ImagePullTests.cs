using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagePullTests
{
    private static readonly RuntimeSession session = new(70, "PodWin");
    private readonly OutcomeBannerViewModel outcome = new(LocalizationTests.English);

    [Theory]
    [InlineData("alpine")]
    [InlineData("docker.io/library/alpine:latest")]
    [InlineData("localhost:5000/team/my__image:Stable-1")]
    public void ValidReferencesRemainExact(string reference)
    {
        var request = new ImagePullRequest(reference);
        request.Validate();
        Assert.Equal(reference, request.Reference);
        new ImagePullRequest(reference + "@sha256:" + new string('A', 64)).Validate();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" alpine")]
    [InlineData("alpine\n")]
    [InlineData("-a")]
    [InlineData("https://registry.example/repo")]
    [InlineData("user:password@registry.example/repo")]
    [InlineData("Repo:tag")]
    [InlineData("repo;echo")]
    [InlineData("repo@sha256:abc")]
    public void InvalidReferencesFailWithoutEchoingInput(string reference)
    {
        var error = Assert.Throws<ArgumentException>(() => new ImagePullRequest(reference).Validate());
        Assert.Contains("without a URL scheme or credentials", error.Message);
        Assert.DoesNotContain("user:password", error.Message);
    }

    [Fact]
    public void AllTagsIsRejectedInsteadOfSilentlyPullingOneTag() =>
        Assert.Contains("specific tag", Assert.Throws<ImagePullRefusedException>(() =>
            new ImagePullRequest("alpine", true).Validate()).Message);

    [Theory]
    [InlineData(512, true)]
    [InlineData(513, false)]
    public void PullUsesTheSharedReferenceLengthLimit(int length, bool valid)
    {
        var reference = new string('a', length);
        Assert.Equal(valid, ImageReferenceValidator.IsValid(reference));
        var request = new ImagePullRequest(reference);
        if (valid)
            request.Validate();
        else
            Assert.Throws<ArgumentException>(request.Validate);
    }

    [Theory]
    [InlineData(0, ImagePullStage.Unknown)]
    [InlineData(1, ImagePullStage.Pulling)]
    [InlineData(2, ImagePullStage.Waiting)]
    [InlineData(3, ImagePullStage.Downloading)]
    [InlineData(4, ImagePullStage.Verifying)]
    [InlineData(5, ImagePullStage.Extracting)]
    [InlineData(6, ImagePullStage.Complete)]
    [InlineData(99, ImagePullStage.Unknown)]
    public void ParsesTypedNativeStagesWithoutInferringOperationSuccess(int native, ImagePullStage expected)
    {
        var progress = ImagePullProgress.FromNative(native, 5, 10);
        Assert.Equal(expected, progress.Stage);
        Assert.Equal(5UL, progress.CurrentBytes);
        Assert.Equal(10UL, progress.TotalBytes);
        Assert.Null(ImagePullProgress.FromNative(native, ulong.MaxValue, 0).TotalBytes);
        Assert.Null(ImagePullProgress.FromNative(native, 11, 10).TotalBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDoesNotAbandonNativeCompletion(bool nativeFails)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var cancelCalls = 0;
        var waiting = ImagePullCompletion.WaitAsync(completion.Task, () => cancelCalls++, cancellation.Token);
        cancellation.Cancel();
        Assert.Equal(1, cancelCalls);
        Assert.False(waiting.IsCompleted);
        if (nativeFails)
        {
            completion.SetException(new ImagePullException(unchecked((int)0x81234567)));
            var failure = await Assert.ThrowsAsync<ImagePullException>(() => waiting);
            Assert.Equal(unchecked((int)0x81234567), failure.NativeHResult);
        }
        else
        {
            completion.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
    }

    [Fact]
    public async Task PublicPullDisplaysOnlyLatestProgressAndNativeCompletionControlsSuccess()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (progress, _) =>
        {
            for (var index = 0; index < 10000; index++)
                progress.Report(ImagePullProgress.FromNative(3, (ulong)index, 0));
            progress.Report(ImagePullProgress.FromNative(6, 1024, 2048));
            return completion.Task;
        }, CancellationToken.None);
        model.UpdateProgress();
        Assert.Contains("Layer complete", model.Status);
        Assert.Contains("1 KB / 2 KB", model.Status);
        Assert.DoesNotContain("bytes", model.Status);
        Assert.Contains("not overall progress", model.Status);
        Assert.True(model.IsPulling);
        Assert.False(model.CanPull);
        Assert.Equal("Pulling…", model.OpenButtonText);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            model.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None));
        completion.SetResult();
        await pending;
        model.UpdateProgress();
        Assert.Equal("Image pulled", outcome.Title);
        Assert.False(model.IsPulling);
        Assert.True(model.CanPull);
        Assert.Equal("Pull image…", model.OpenButtonText);
    }

    [Fact]
    public async Task TheStatusNamesItsPhaseSoAMovingByteCountIsNotAnnouncedEachTime()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        Assert.Equal("", model.StatusPhase);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IProgress<ImagePullProgress>? updates = null;
        var pending = model.RunAsync(session, (progress, _) => { updates = progress; return completion.Task; },
            CancellationToken.None);
        Assert.Equal("Starting", model.StatusPhase);

        updates!.Report(ImagePullProgress.FromNative(6, 1024, 2048));
        model.UpdateProgress();
        var earlier = model.Status;
        updates.Report(ImagePullProgress.FromNative(6, 2048, 4096));
        model.UpdateProgress();
        Assert.NotEqual(earlier, model.Status);
        Assert.Equal("Pulling", model.StatusPhase);

        model.CancelCommand.Execute(null);
        Assert.Equal("Canceling", model.StatusPhase);

        completion.SetResult();
        await pending;
        Assert.Equal("", model.StatusPhase);
    }

    [Fact]
    public async Task CancellationKeepsBusyUntilSettledAndDoesNotClaimSuccess()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IProgress<ImagePullProgress>? updates = null;
        var cancelCalls = 0;
        var pending = model.RunAsync(session, (progress, token) =>
        {
            updates = progress;
            return ImagePullCompletion.WaitAsync(completion.Task, () => cancelCalls++, token);
        }, CancellationToken.None);
        model.CancelCommand.Execute(null);
        updates!.Report(ImagePullProgress.FromNative(6, 10, 10));
        model.UpdateProgress();
        Assert.Contains("Waiting for the native operation", model.Status);
        Assert.True(model.IsPulling);
        Assert.False(pending.IsCompleted);
        Assert.Equal(1, cancelCalls);
        completion.SetResult();
        await pending;
        Assert.Contains("may already have been pulled", outcome.Message);
        Assert.False(model.IsPulling);
    }

    [Fact]
    public async Task FailureIsNotEmptySuccessAndLifetimeCancellationIsPropagated()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome);
        var failure = new ImagePullException(unchecked((int)0x81234567));
        await model.RunAsync(session, (_, _) => Task.FromException(failure), CancellationToken.None);
        Assert.Equal("Image not pulled", outcome.Title);
        Assert.Contains("0x81234567", failure.Message);
        Assert.Contains("registry", failure.Message);
        Assert.Null(failure.InnerException);

        using var cancellation = new CancellationTokenSource();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), cancellation.Token);
        cancellation.Cancel();
        Assert.False(pending.IsCompleted);
        completion.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Theory]
    [InlineData("", ImagePullDraftIssue.InvalidReference)]
    [InlineData("https://registry.example/repo", ImagePullDraftIssue.InvalidReference)]
    [InlineData("alpine", ImagePullDraftIssue.None)]
    public void CheckDraftClassifiesTheReferenceWithoutStartingAPull(string reference, ImagePullDraftIssue expected)
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { Reference = reference, HasRunningOwner = true };

        Assert.Equal(expected, model.CheckDraft());
        Assert.False(model.IsPulling);
        Assert.False(outcome.IsOpen);
    }

    [Fact]
    public void CheckDraftRefusesAllTagsForAnyReferenceWithoutStartingAPull()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { Reference = "alpine", AllTags = true, HasRunningOwner = true };

        Assert.Equal(ImagePullDraftIssue.InvalidReference, model.CheckDraft());
        Assert.False(model.IsPulling);
        Assert.False(outcome.IsOpen);
    }

    [Fact]
    public async Task ResetIfIdleKeepsTheDraftWhilePullIsInFlight()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { Reference = "alpine", AllTags = false, HasRunningOwner = true };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (_, _) => completion.Task, CancellationToken.None);

        model.ResetIfIdle();

        Assert.True(model.IsPulling);
        Assert.Equal("alpine", model.Reference);

        completion.SetResult();
        await pending;
        model.ResetIfIdle();

        // Only the draft is dropped. The result has its own session and decides for itself.
        Assert.Equal("", model.Reference);
        Assert.Equal("Image pulled", outcome.Title);
    }

    [Fact]
    public void PullAvailabilityRequiresProvenRunningOwnerAndStartsUnavailable()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome);
        Assert.False(model.CanPull);
        Assert.Equal(model.UnavailableMessage, model.Status);
        model.HasRunningOwner = true;
        Assert.True(model.CanPull);
        model.HasRunningOwner = false;
        Assert.False(model.CanPull);
    }

    [Fact]
    public void AccentReadinessTracksTheOwnerWithoutFollowingTransientRuntimeBusyState()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome);
        model.IsOwnerRunning = true;
        model.HasRunningOwner = false;

        Assert.True(model.IsOwnerRunning);
        Assert.False(model.CanPull);

        model.HasRunningOwner = true;
        Assert.True(model.CanPull);
        model.IsOwnerRunning = false;
        model.HasRunningOwner = false;
        Assert.False(model.IsOwnerRunning);
        Assert.False(model.CanPull);
    }

    [Fact]
    public async Task OwnerLossDuringPullStillAllowsSettledCancellationAndKeepsPullUnavailable()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelCalls = 0;
        var pending = model.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => cancelCalls++, token), CancellationToken.None);
        model.HasRunningOwner = false;
        model.CancelCommand.Execute(null);
        Assert.Equal(1, cancelCalls);
        Assert.True(model.IsPulling);
        Assert.False(model.CanPull);
        completion.SetResult();
        await pending;
        Assert.Contains("may already have been pulled", outcome.Message);
        Assert.DoesNotContain("Image pulled", outcome.Title);
        Assert.False(model.IsPulling);
        Assert.False(model.CanPull);
    }

    [Fact]
    public async Task FailedPullSettlesAndAllowsRetryOnlyWithRunningOwner()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        await model.RunAsync(session, (_, _) => throw new InvalidOperationException("consent changed"), CancellationToken.None);
        Assert.Contains("Check the image name and tag", outcome.Message);
        Assert.False(model.IsPulling);
        Assert.True(outcome.IsOpen);
        Assert.Equal("Image not pulled", outcome.Title);
        Assert.True(model.CanPull);
        model.HasRunningOwner = false;
        Assert.False(model.CanPull);
    }

    [Theory]
    [MemberData(nameof(PullFailureMessages))]
    public async Task FailedPullSaysWhatWentWrongAndAsksForARead(Exception failure, OutcomeSeverity severity, string expected)
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { Reference = "alpine", HasRunningOwner = true };

        await model.RunAsync(session, (_, _) => Task.FromException(failure), CancellationToken.None);

        Assert.Equal(severity, outcome.Severity);
        Assert.StartsWith(expected, outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private", outcome.Message, StringComparison.Ordinal);
        Assert.True(outcome.OffersRefresh);
    }

    // A timeout or an unreadable answer proves nothing, so those results are unknown and never called failures.
    public static TheoryData<Exception, OutcomeSeverity, string> PullFailureMessages => new()
    {
        { new UnauthorizedAccessException(), OutcomeSeverity.Error, "Access was denied. Review permissions with your administrator before trying again. PodWin will not elevate." },
        { new TimeoutException(), OutcomeSeverity.Warning, "PodWin couldn't confirm what happened to alpine. Check the list before you continue." },
        { new IOException(), OutcomeSeverity.Error, "PodWin could not complete the input or output operation." },
        { new WslcCommandException(5, "private stderr"), OutcomeSeverity.Warning, "PodWin couldn't confirm what happened to alpine." },
        { new InvalidDataException("private payload"), OutcomeSeverity.Warning, "PodWin couldn't confirm what happened to alpine." },
        { new ImagePullException(unchecked((int)0x80070057)), OutcomeSeverity.Error, "Check the image name and tag" },
    };

    [Fact]
    public async Task CancelRequestDisablesCancelButKeepsOutcomeUnknownUntilNativeSettles()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelCalls = 0;
        var pending = model.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => cancelCalls++, token), CancellationToken.None);

        model.CancelCommand.Execute(null);
        Assert.Equal(1, cancelCalls);
        Assert.True(model.IsCancelRequested);
        Assert.False(model.CanCancel);
        Assert.True(model.IsPulling);
        Assert.False(outcome.IsOpen);

        completion.SetResult();
        await pending;
        Assert.Equal(OutcomeSeverity.Warning, outcome.Severity);
        Assert.Equal("Pull canceled", outcome.Title);
        Assert.Contains("may already have been pulled", outcome.Message);
        Assert.False(model.IsPulling);
        Assert.False(model.IsCancelRequested);
        Assert.False(model.CanCancel);
    }

    [Fact]
    public async Task OutcomeFollowsNativeResultAndResetsOnTheNextPull()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        Assert.False(outcome.IsOpen);

        await model.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None);
        Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
        Assert.Equal("Image pulled", outcome.Title);
        Assert.False(model.IsPulling);
        Assert.True(outcome.IsOpen);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), CancellationToken.None);
        Assert.False(outcome.IsOpen);
        Assert.True(model.IsPulling);
        Assert.False(outcome.IsOpen);
        completion.SetException(new InvalidOperationException("registry rejected the reference"));
        await pending;
        Assert.Equal(OutcomeSeverity.Error, outcome.Severity);
        Assert.Equal("Image not pulled", outcome.Title);
        Assert.True(outcome.IsOpen);

        using var cancellation = new CancellationTokenSource();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifetime = model.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(second.Task, () => { }, token), cancellation.Token);
        cancellation.Cancel();
        second.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lifetime);
        // The window is closing, so there is nobody to show a result to.
        Assert.False(outcome.IsOpen);
        Assert.True(model.IsIdle);
    }

    [Fact]
    public async Task IdleReferenceEditClearsThePreviousResult()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome)
        {
            HasRunningOwner = true,
            Reference = "docker.io/library/alpine:latest",
        };
        var calls = 0;
        await model.RunAsync(session, (_, _) => { calls++; return Task.CompletedTask; }, CancellationToken.None);
        Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
        Assert.Equal(1, calls);

        model.Reference = "INVALID REF";
        Assert.False(outcome.IsOpen);
        Assert.Equal(1, calls);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (_, token) =>
        {
            calls++;
            return ImagePullCompletion.WaitAsync(completion.Task, () => { }, token);
        }, CancellationToken.None);
        var pendingStatus = model.Status;
        model.Reference = "docker.io/library/busybox:latest";
        Assert.True(model.IsPulling);
        Assert.False(outcome.IsOpen);
        Assert.Equal(pendingStatus, model.Status);
        completion.SetResult();
        await pending;
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task FaultAfterCancelRequestReportsFailure()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), CancellationToken.None);
        model.CancelCommand.Execute(null);
        Assert.True(model.IsCancelRequested);

        completion.SetException(new InvalidOperationException("native pull faulted during cancellation"));
        await pending;
        Assert.Equal(OutcomeSeverity.Error, outcome.Severity);
        Assert.Equal("Image not pulled", outcome.Title);
        Assert.True(outcome.IsOpen);
        Assert.False(model.IsPulling);
        Assert.False(model.CanCancel);
    }

    [Fact]
    public void PullDialogCollapsesDraftControlsWhenTheOwnerIsUnavailable()
    {
        var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(
            SourceTree.Root(), @"src\PodWin.App\ImagePullDialog.xaml"));
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var reference = Assert.Single(xaml.Descendants(), element =>
            (string?)element.Attribute(x + "Uid") == "ImagePullReference");
        var signpost = Assert.Single(xaml.Descendants(), element =>
            (string?)element.Attribute(x + "Uid") == "ImagePullSignpost");

        Assert.Equal("ImagePullSignpost",
            (string?)signpost.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind ViewModel.HasRunningOwner, Mode=OneWay}",
            (string?)reference.Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.HasRunningOwner, Mode=OneWay}",
            (string?)signpost.Attribute("Visibility"));
        Assert.DoesNotContain(xaml.Descendants(), element =>
            (string?)element.Attribute(x + "Uid") == "ImagePullAllTags");
        Assert.Contains("primary.Visibility = ViewModel.HasRunningOwner ?",
            SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void PullPathStartsNoProcessAndClosesTheNativeOperation()
    {
        var forbidden = new[] { "ProcessStartInfo", "Process.Start", "ICommandRunner", "CommandRunner", "WslcProcessStream", "ArgumentList" };
        var ownedSession = SourceTree.Read(Path.Combine("src", "PodWin.Core", "OwnedSession.cs"));
        var factory = SourceTree.Read(Path.Combine("src", "PodWin.App", "SdkSessionOwnerFactory.cs"));
        var mainWindow = SourceTree.Read(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs"));
        var imagesPage = SourceTree.Read(Path.Combine("src", "PodWin.App", "ImagesPage.xaml.cs"));
        var pull = SourceTree.Read(Path.Combine("src", "PodWin.Core", "ImagePull.cs"));
        var viewModel = SourceTree.Read(Path.Combine("src", "PodWin.Presentation", "ImagePullViewModel.cs"));

        var ownedPull = Assert.Single(System.Text.RegularExpressions.Regex.Matches(ownedSession,
            @"(?ms)^    public async Task PullImageAsync\(.*?^    \}")).Value;
        var sdkPull = Assert.Single(System.Text.RegularExpressions.Regex.Matches(factory,
            @"(?ms)^        public async Task PullImageAsync\(.*?^        \}")).Value;
        var windowPull = Assert.Single(System.Text.RegularExpressions.Regex.Matches(mainWindow,
            @"(?ms)^    private async Task PullImageAsync\(\)\r?\n    \{.*?^    \}")).Value;
        var pageClick = Assert.Single(System.Text.RegularExpressions.Regex.Matches(imagesPage,
            @"(?ms)^    private async void Pull_Click\(.*?^    \}")).Value;

        foreach (var body in new[] { ownedPull, sdkPull, windowPull, pageClick, pull, viewModel })
        {
            foreach (var token in forbidden)
            {
                Assert.DoesNotContain(token, body);
            }
        }

        Assert.Contains("operation.Cancel", sdkPull);
        Assert.Matches(@"finally\s*\{\s*operation\.Close\(\);\s*\}", sdkPull);
        Assert.Matches(@"operation\.AsTask\(\)", sdkPull);
        Assert.DoesNotContain("operation.AsTask(token", sdkPull);
    }

    [Fact]
    public void StalePullFailureNoticeClosesOnlyAfterConsentAndBeforeTheRunStarts()
    {
        var mainWindow = SourceTree.Read(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs"));
        var windowPull = Assert.Single(System.Text.RegularExpressions.Regex.Matches(mainWindow,
            @"(?ms)^    private async Task PullImageAsync\(\)\r?\n    \{.*?^    \}")).Value;
        var setNotice = Assert.Single(System.Text.RegularExpressions.Regex.Matches(mainWindow,
            @"(?ms)^    private void SetNotice\(.*?^    \}")).Value;

        var consent = windowPull.IndexOf("ContentDialogPresenter.ShowAsync(dialog", StringComparison.Ordinal);
        var recheck = windowPull.IndexOf("throw new ImagePullRefusedException", consent, StringComparison.Ordinal);
        var close = windowPull.IndexOf("CloseStalePullFailureNotice();", StringComparison.Ordinal);
        var run = windowPull.IndexOf("model.RunAsync(", StringComparison.Ordinal);
        Assert.True(consent >= 0 && recheck > consent && close > recheck && run > close,
            "CloseStalePullFailureNotice must run after consent and the re-check, and before model.RunAsync");

        Assert.Contains("noticeIsPullFailure = false;", setNotice, StringComparison.Ordinal);
        Assert.Contains("noticeIsPullFailure = validation && notice is null;", mainWindow, StringComparison.Ordinal);
        Assert.Contains("viewModel.Containers.StaleReason", mainWindow, StringComparison.Ordinal);
        var footer = SourceTree.Read(@"src\PodWin.Presentation\ShellFooterText.cs");
        Assert.Contains("staleReason == InventoryStaleReason.ImagePull", footer, StringComparison.Ordinal);
        Assert.Contains("ShellSnapshotStaleAfterPull", footer, StringComparison.Ordinal);
    }
}
