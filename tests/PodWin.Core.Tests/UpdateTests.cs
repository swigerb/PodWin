using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.App.DirectUpdates;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class UpdateTests
{
    [Fact]
    public void QueuedProgressCannotOverwriteTerminalCompletionDuringNotification()
    {
        var context = new QueuedContext();
        context.Run(() =>
        {
            var fixture = new Fixture();
            Assert.True(fixture.Model.CheckCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            fixture.Model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(UpdateViewModel.Progress) && fixture.Model.Progress == 100)
                    context.Drain();
            };

            Assert.True(fixture.Model.DownloadCommand.ExecuteAsync(null).IsCompletedSuccessfully);

            Assert.True(fixture.Model.Downloaded);
            Assert.Equal(100, fixture.Model.Progress);
            context.Drain();
            Assert.Equal(100, fixture.Model.Progress);
        });
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("cancel")]
    [InlineData("fail")]
    public void OldProgressIsInertAfterEveryTerminalBoundaryAndDuringNextDownload(string outcome)
    {
        var context = new QueuedContext();
        context.Run(() =>
        {
            var fixture = new Fixture();
            IProgress<int>? oldProgress = null;
            fixture.DownloadBehavior = (progress, token) =>
            {
                oldProgress = progress;
                progress.Report(42);
                return outcome switch
                {
                    "complete" => Task.CompletedTask,
                    "cancel" => Task.FromCanceled(new CancellationToken(true)),
                    _ => Task.FromException(new IOException("Synthetic download failure"))
                };
            };
            Assert.True(fixture.Model.CheckCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            Assert.True(fixture.Model.DownloadCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            Assert.Equal(outcome == "complete", fixture.Model.Downloaded);
            Assert.True(outcome switch
            {
                "complete" => true,
                "cancel" => fixture.Model.Status.Contains("reach the update server", StringComparison.Ordinal),
                _ => fixture.Model.Status.Contains("failed", StringComparison.Ordinal)
            });
            var terminalProgress = fixture.Model.Progress;
            var terminalStatus = fixture.Model.Status;
            oldProgress!.Report(91);
            context.Drain();
            Assert.Equal(terminalProgress, fixture.Model.Progress);
            Assert.Equal(terminalStatus, fixture.Model.Status);
            Assert.Equal(outcome == "complete" ? 100 : 0, terminalProgress);

            Assert.True(fixture.Model.CheckCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            fixture.DownloadBehavior = (progress, token) =>
            {
                progress.Report(64);
                oldProgress.Report(99);
                context.Drain();
                Assert.Equal(64, fixture.Model.Progress);
                Assert.False(fixture.Model.Downloaded);
                return Task.CompletedTask;
            };
            Assert.True(fixture.Model.DownloadCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            oldProgress.Report(11);
            context.Drain();
            Assert.Equal(100, fixture.Model.Progress);
            Assert.True(fixture.Model.Downloaded);
            Assert.DoesNotContain("shutdown", fixture.Events);
            Assert.DoesNotContain("apply", fixture.Events);
            Assert.DoesNotContain("exit", fixture.Events);
        });
    }

    [Fact]
    public async Task ManifestTimeoutFromFakeHttpHandlerIsReportedAsConnectionFailure()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var trust = UpdateTrustRoot.FromBase64(
            Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        using var client = new HttpClient(new BlockingHandler());
        var feed = new VerifiedUpdateFeed(
            client,
            new Uri("https://updates.example.test"),
            trust,
            manifestTimeout: TimeSpan.FromMilliseconds(20));
        var backend = new ManifestFeedCheckBackend(feed);
        var model = new UpdateViewModel(
            LocalizationTests.English, backend, new AcceptConsent(),
            _ => Task.CompletedTask, static () => { });

        await model.CheckCommand.ExecuteAsync(null);

        Assert.Equal(
            LocalizationTests.English.GetString("UpdatesConnectionFailed"),
            model.Status);
    }

    [Fact]
    public async Task CallerCancellationDuringManifestCheckIsReportedAsCanceled()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var trust = UpdateTrustRoot.FromBase64(
            Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        using var client = new HttpClient(new BlockingHandler());
        var feed = new VerifiedUpdateFeed(
            client,
            new Uri("https://updates.example.test"),
            trust,
            manifestTimeout: TimeSpan.FromMinutes(1));
        var backend = new ManifestFeedCheckBackend(feed);
        var model = new UpdateViewModel(
            LocalizationTests.English, backend, new AcceptConsent(),
            _ => Task.CompletedTask, static () => { });
        var check = model.CheckCommand.ExecuteAsync(null);

        model.CheckCommand.Cancel();
        await check;

        Assert.Equal(LocalizationTests.English.GetString("UpdatesCanceled"), model.Status);
    }

    [Fact]
    public void ProgressIsDeliveredOnCapturedContextAndClampedBeforeCompletion()
    {
        var context = new QueuedContext();
        context.Run(() =>
        {
            var fixture = new Fixture();
            Assert.True(fixture.Model.CheckCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            fixture.Model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(UpdateViewModel.Progress))
                    Assert.Same(context, SynchronizationContext.Current);
            };
            fixture.DownloadBehavior = (progress, token) =>
            {
                QueuedContext.RunWithoutContext(() => progress.Report(42));
                Assert.Equal(0, fixture.Model.Progress);
                context.Drain();
                Assert.Equal(42, fixture.Model.Progress);
                progress.Report(-10);
                context.Drain();
                Assert.Equal(0, fixture.Model.Progress);
                progress.Report(200);
                context.Drain();
                Assert.Equal(100, fixture.Model.Progress);
                return Task.CompletedTask;
            };
            Assert.True(fixture.Model.DownloadCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            Assert.Equal(100, fixture.Model.Progress);
        });
    }

    [Fact]
    public void WithoutSynchronizationContextProgressIsInlineAndCannotQueueAWorkerOverwrite()
    {
        QueuedContext.RunWithoutContext(() =>
        {
            var fixture = new Fixture();
            var reportingThread = Environment.CurrentManagedThreadId;
            Assert.True(fixture.Model.CheckCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            fixture.Model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(UpdateViewModel.Progress))
                    Assert.Equal(reportingThread, Environment.CurrentManagedThreadId);
            };
            fixture.DownloadBehavior = (progress, token) =>
            {
                progress.Report(42);
                Assert.Equal(42, fixture.Model.Progress);
                return Task.CompletedTask;
            };
            Assert.True(fixture.Model.DownloadCommand.ExecuteAsync(null).IsCompletedSuccessfully);
            Assert.Equal(100, fixture.Model.Progress);
        });
    }

    [Fact]
    public async Task ConsentDownloadVerifyShutdownApplyAndExitAreOrdered()
    {
        var fixture = new Fixture();
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        Assert.Equal("1.2.3", fixture.Model.AvailableVersion);
        Assert.False(fixture.Model.Downloaded);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        Assert.True(fixture.Model.Downloaded);
        Assert.Equal(100, fixture.Model.Progress);
        Assert.DoesNotContain("apply", fixture.Events);
        await fixture.Model.RestartCommand.ExecuteAsync(null);
        Assert.Equal(["check", "consent-download:1.2.3", "download",
            "consent-restart:1.2.3", "verify", "shutdown", "apply", "exit"], fixture.Events);
    }

    [Fact]
    public async Task VerificationFailureBeforeTeardownLeavesUpdateDownloadableAndRetryable()
    {
        var fixture = new Fixture();
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        fixture.FailingStep = "verify";

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal("1.2.3", fixture.Model.AvailableVersion);
        Assert.False(fixture.Model.Downloaded);
        Assert.True(fixture.Model.DownloadCommand.CanExecute(null));
        Assert.False(fixture.Model.RestartCommand.CanExecute(null));
        Assert.Equal(LocalizationTests.English.GetString("UpdatesVerificationFailed"), fixture.Model.Status);
        Assert.DoesNotContain("shutdown", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.DoesNotContain("exit", fixture.Events);

        fixture.FailingStep = null;
        fixture.Events.Clear();
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(["consent-download:1.2.3", "download"], fixture.Events);
        Assert.True(fixture.Model.Downloaded);

        await fixture.Model.RestartCommand.ExecuteAsync(null);
        Assert.Equal(["consent-download:1.2.3", "download",
            "consent-restart:1.2.3", "verify", "shutdown", "apply", "exit"], fixture.Events);
    }

    [Fact]
    public async Task ApplyFailureAfterTeardownReportsFailureAndExits()
    {
        var fixture = new Fixture { FailingStep = "apply" };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(["check", "consent-download:1.2.3", "download",
            "consent-restart:1.2.3", "verify", "shutdown", "apply", "report-restart-failed", "exit"],
            fixture.Events);
        Assert.False(fixture.Model.IsBusy);
    }

    [Fact]
    public async Task ShutdownFailureAfterTeardownReportsFailureWithoutApplyingAndExits()
    {
        var fixture = new Fixture { FailingStep = "shutdown" };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(["check", "consent-download:1.2.3", "download",
            "consent-restart:1.2.3", "verify", "shutdown", "report-restart-failed", "exit"],
            fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.False(fixture.Model.IsBusy);
    }

    [Fact]
    public async Task ShutdownRefusalBeforeTeardownRemainsDownloadableAndRetryable()
    {
        var fixture = new Fixture { FailingStep = "shutdown-refused" };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.True(fixture.Model.Downloaded);
        Assert.True(fixture.Model.RestartCommand.CanExecute(null));
        Assert.Equal(LocalizationTests.English.GetString("UpdatesRestartRefused"), fixture.Model.Status);
        Assert.DoesNotContain("report-restart-failed", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.DoesNotContain("exit", fixture.Events);

        fixture.FailingStep = null;
        fixture.Events.Clear();
        await fixture.Model.RestartCommand.ExecuteAsync(null);
        Assert.Equal(["consent-restart:1.2.3", "verify", "shutdown", "apply", "exit"], fixture.Events);
    }

    [Fact]
    public async Task OwnerBusyRestartIsRefusedBeforeTeardownAndCanBeRetried()
    {
        var runtime = new BusyOnceOwnedRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        var released = 0;
        var fixture = new Fixture
        {
            ShutdownBehavior = token => UpdateRestartPreparation.PrepareAsync(
                lifecycle, runtime.Target, _ =>
                {
                    released++;
                    return Task.CompletedTask;
                }, token),
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(0, released);
        Assert.Equal(0, runtime.Terminations);
        Assert.True(fixture.Model.Downloaded);
        Assert.Equal(LocalizationTests.English.GetString("UpdatesRestartRefused"), fixture.Model.Status);
        Assert.DoesNotContain("report-restart-failed", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.DoesNotContain("exit", fixture.Events);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(1, released);
        Assert.Equal(1, runtime.Terminations);
        Assert.Contains("exit", fixture.Events);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(SessionOwnerException))]
    [InlineData(typeof(IOException))]
    public async Task FailureAfterRestartTeardownBeginsStillReportsFailureAndExits(Type failureType)
    {
        var runtime = new FailingTerminationOwnedRuntime(failureType);
        var lifecycle = new SessionLifecycle(runtime);
        var fixture = new Fixture
        {
            ShutdownBehavior = token => UpdateRestartPreparation.PrepareAsync(
                lifecycle, runtime.Target, _ => Task.CompletedTask, token),
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(1, runtime.Terminations);
        Assert.Contains("report-restart-failed", fixture.Events);
        Assert.Contains("exit", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
    }

    [Fact]
    public async Task RestartTeardownWithoutConfirmedStoppedStateStillReportsFailureAndExits()
    {
        var runtime = new FakeOwnedRuntime { Result = SessionState.Unknown };
        var lifecycle = new SessionLifecycle(runtime);
        var fixture = new Fixture
        {
            ShutdownBehavior = token => UpdateRestartPreparation.PrepareAsync(
                lifecycle, runtime.Target, _ => Task.CompletedTask, token),
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.True(runtime.Terminated);
        Assert.Contains("report-restart-failed", fixture.Events);
        Assert.Contains("exit", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
    }

    [Fact]
    public async Task BusyReleaseOwnerAfterSuccessfulTerminationStillReportsFailureAndExits()
    {
        var runtime = new FakeOwnedRuntime { Result = SessionState.Stopped };
        var lifecycle = new SessionLifecycle(runtime);
        var fixture = new Fixture
        {
            ShutdownBehavior = token => UpdateRestartPreparation.PrepareAsync(
                lifecycle, runtime.Target,
                _ => Task.FromException(new SessionOperationBusyException()), token),
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.True(runtime.Terminated);
        Assert.Contains("report-restart-failed", fixture.Events);
        Assert.Contains("exit", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
    }

    [Theory]
    [InlineData(SessionState.Stopped)]
    [InlineData(SessionState.Unknown)]
    public async Task BusyRestartRefusalRestoresPreviousLifecycleState(SessionState previousState)
    {
        var runtime = new BusyTerminationOwnedRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        if (previousState == SessionState.Stopped)
            await lifecycle.ObserveAsync(CancellationToken.None);
        Assert.Equal(previousState, lifecycle.State);

        await Assert.ThrowsAsync<UpdateRestartRefusedException>(() =>
            UpdateRestartPreparation.PrepareAsync(
                lifecycle, runtime.Target, _ => Task.CompletedTask, CancellationToken.None));

        Assert.Equal(previousState, lifecycle.State);
    }

    [Theory]
    [InlineData("SessionBusy", "UpdatesRestartRefused")]
    [InlineData("NotReady", "UpdatesRestartNotReady")]
    public async Task RestartRefusalReasonUsesHonestStatus(
        string reasonName, string expectedKey)
    {
        var reason = Enum.Parse<UpdateRestartRefusalReason>(reasonName);
        var fixture = new Fixture
        {
            ShutdownBehavior = _ => Task.FromException(new UpdateRestartRefusedException(reason)),
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationTests.English.GetString(expectedKey), fixture.Model.Status);
        Assert.True(fixture.Model.Downloaded);
        Assert.DoesNotContain("report-restart-failed", fixture.Events);
        Assert.DoesNotContain("exit", fixture.Events);
    }

    [Fact]
    public async Task RestartFailureDialogExceptionStillExitsAfterTeardownFailure()
    {
        var fixture = new Fixture
        {
            FailingStep = "shutdown",
            RestartFailureDialogThrows = true,
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(["check", "consent-download:1.2.3", "download",
            "consent-restart:1.2.3", "verify", "shutdown", "report-restart-failed", "exit"],
            fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.False(fixture.Model.IsBusy);
    }

    [Fact]
    public async Task CancellationAfterTeardownReportsFailureWithoutApplyingAndExits()
    {
        var fixture = new Fixture();
        fixture.ShutdownBehavior = _ =>
        {
            fixture.Model.RestartCommand.Cancel();
            return Task.CompletedTask;
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);

        await fixture.Model.RestartCommand.ExecuteAsync(null);

        Assert.Equal(["check", "consent-download:1.2.3", "download",
            "consent-restart:1.2.3", "verify", "shutdown", "report-restart-failed", "exit"],
            fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.False(fixture.Model.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeclinedConsentNeverDownloadsOrRestarts(bool restart)
    {
        var fixture = new Fixture();
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        fixture.Consent = restart;
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        if (restart)
        {
            fixture.Consent = false;
            await fixture.Model.RestartCommand.ExecuteAsync(null);
        }
        Assert.Equal(restart, fixture.Model.Downloaded);
        Assert.DoesNotContain("shutdown", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.DoesNotContain("exit", fixture.Events);
        Assert.Equal(restart, fixture.Events.Contains("download"));
    }

    [Fact]
    public async Task DeclinedDownloadRaisesConsentDeclinedOnceAfterTheCommandSettles()
    {
        var fixture = new Fixture { Consent = false };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        var seen = new List<(UpdateOpener Opener, bool Busy, bool CanDownload)>();
        fixture.Model.ConsentDeclined += opener =>
            seen.Add((opener, fixture.Model.IsBusy, fixture.Model.DownloadCommand.CanExecute(null)));
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        Assert.Equal([(UpdateOpener.Download, false, true)], seen);
        Assert.DoesNotContain("download", fixture.Events);
        Assert.False(fixture.Model.Downloaded);
    }

    [Fact]
    public async Task DeclinedRestartRaisesConsentDeclinedWithoutShuttingDown()
    {
        var fixture = new Fixture();
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        var openers = new List<UpdateOpener>();
        fixture.Model.ConsentDeclined += openers.Add;
        fixture.Consent = false;
        await fixture.Model.RestartCommand.ExecuteAsync(null);
        Assert.Equal([UpdateOpener.Restart], openers);
        Assert.DoesNotContain("shutdown", fixture.Events);
        Assert.DoesNotContain("apply", fixture.Events);
        Assert.DoesNotContain("exit", fixture.Events);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("accepted")]
    [InlineData("failed")]
    public async Task OnlyADeclinedConsentRaisesConsentDeclined(string scenario)
    {
        var fixture = new Fixture
        {
            OutcomeOverride = scenario switch
            {
                "refused" => ConsentOutcome.Refused,
                "accepted" => ConsentOutcome.Accepted,
                _ => null,
            },
            FailingStep = scenario == "failed" ? "download" : null,
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        var raised = 0;
        fixture.Model.ConsentDeclined += _ => raised++;
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(0, raised);
        Assert.Equal(scenario != "refused", fixture.Events.Contains("download"));
    }

    [Fact]
    public async Task CancellingTheConsentPromptIsNotADecline()
    {
        var fixture = new Fixture { ConsentPending = true };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        var raised = 0;
        fixture.Model.ConsentDeclined += _ => raised++;
        var downloading = fixture.Model.DownloadCommand.ExecuteAsync(null);
        fixture.Model.DownloadCommand.Cancel();
        await downloading;
        Assert.Equal(0, raised);
        Assert.DoesNotContain("download", fixture.Events);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("download")]
    [InlineData("shutdown-refused")]
    public async Task FailureIsVisibleAndNeverExits(string failingStep)
    {
        var fixture = new Fixture { FailingStep = failingStep };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        if (failingStep != "check")
            await fixture.Model.DownloadCommand.ExecuteAsync(null);
        if (failingStep == "shutdown-refused")
            await fixture.Model.RestartCommand.ExecuteAsync(null);
        Assert.Contains(failingStep == "shutdown-refused" ? "couldn't restart" : "Update failed", fixture.Model.Status);
        Assert.DoesNotContain("exit", fixture.Events);
        if (failingStep != "apply")
            Assert.DoesNotContain("apply", fixture.Events);
        Assert.False(fixture.Model.IsBusy);
    }

    [Fact]
    public async Task NoUpdateAndUninstalledBuildCannotDownloadOrRestart()
    {
        var fixture = new Fixture { Version = null };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        Assert.Contains("No newer stable", fixture.Model.Status);
        Assert.False(fixture.Model.DownloadCommand.CanExecute(null));
        Assert.False(fixture.Model.RestartCommand.CanExecute(null));
        fixture.Installed = false;
        Assert.False(fixture.Model.CheckCommand.CanExecute(null));
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        Assert.Equal(["check"], fixture.Events);
    }

    [Fact]
    public async Task CanceledDownloadCannotApplyAndCanBeRetried()
    {
        var fixture = new Fixture();
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        fixture.PendingDownload = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UpdateViewModel.Progress) && fixture.Model.Progress == 42)
                progressObserved.TrySetResult();
        };
        var downloading = fixture.Model.DownloadCommand.ExecuteAsync(null);
        await progressObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(42, fixture.Model.Progress);
        Assert.True(fixture.Model.IsBusy);
        Assert.False(fixture.Model.CheckCommand.CanExecute(null));
        Assert.False(fixture.Model.RestartCommand.CanExecute(null));
        fixture.Model.DownloadCommand.Cancel();
        await downloading;
        Assert.False(fixture.Model.Downloaded);
        Assert.Contains("canceled", fixture.Model.Status);
        fixture.PendingDownload = null;
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        Assert.True(fixture.Model.Downloaded);
    }

    [Fact]
    public async Task CanceledCheckDrainsBeforeAllowingRetryAndDoesNotExposeASelection()
    {
        var fixture = new Fixture { PendingCheck = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var checking = fixture.Model.CheckCommand.ExecuteAsync(null);
        fixture.Model.CheckCommand.Cancel();
        Assert.True(fixture.Model.IsBusy);
        Assert.False(checking.IsCompleted);
        Assert.False(fixture.Model.DownloadCommand.CanExecute(null));
        fixture.PendingCheck.SetResult();
        await checking;
        Assert.Null(fixture.Model.AvailableVersion);
        Assert.Contains("canceled", fixture.Model.Status);
        Assert.True(fixture.Model.CheckCommand.CanExecute(null));
    }

    [Fact]
    public async Task ActionVisibilityFollowsTheCheckAndDownloadLifecycle()
    {
        var fixture = new Fixture { PendingCheck = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var model = fixture.Model;
        List<string> names = [];
        var progressObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            names.Add(args.PropertyName!);
            if (args.PropertyName == nameof(UpdateViewModel.Progress) && model.Progress == 42)
                progressObserved.TrySetResult();
        };
        Assert.True(model.IsInstalled);
        Assert.False(model.IsChecking);
        Assert.False(model.IsDownloading);
        Assert.False(model.IsDownloadAvailable);
        Assert.False(model.Downloaded);

        var checking = model.CheckCommand.ExecuteAsync(null);
        Assert.True(model.IsChecking);
        Assert.False(model.IsDownloading);
        Assert.False(model.IsDownloadAvailable);
        fixture.PendingCheck.SetResult();
        await checking;
        Assert.False(model.IsChecking);
        Assert.True(model.IsDownloadAvailable);
        // x:Bind reads the computed visibility only when it is notified, so each step must raise it on its own.
        Assert.Contains(nameof(UpdateViewModel.IsChecking), names);
        Assert.Contains(nameof(UpdateViewModel.IsDownloadAvailable), names);
        names.Clear();

        fixture.PendingDownload = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloading = model.DownloadCommand.ExecuteAsync(null);
        await progressObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(model.IsDownloading);
        Assert.False(model.IsChecking);
        Assert.True(model.IsDownloadAvailable);
        fixture.PendingDownload.SetResult();
        await downloading;
        Assert.False(model.IsDownloading);
        Assert.True(model.Downloaded);
        Assert.False(model.IsDownloadAvailable);
        Assert.Contains(nameof(UpdateViewModel.IsDownloading), names);
        Assert.Contains(nameof(UpdateViewModel.Downloaded), names);
        Assert.Contains(nameof(UpdateViewModel.IsDownloadAvailable), names);
    }

    [Fact]
    public async Task NoNewerReleaseAndNotInstalledBuildsRevealNoDownloadOrCheckAction()
    {
        var fixture = new Fixture { Version = null };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        Assert.False(fixture.Model.IsDownloadAvailable);
        Assert.False(fixture.Model.IsChecking);
        var uninstalled = new Fixture(installed: false);
        Assert.False(uninstalled.Model.IsInstalled);
        Assert.False(uninstalled.Model.IsDownloadAvailable);
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("cancel")]
    [InlineData("fail")]
    public async Task DownloadIndicatorsClearOnEveryUnsuccessfulOutcome(string outcome)
    {
        var fixture = new Fixture();
        var model = fixture.Model;
        await model.CheckCommand.ExecuteAsync(null);
        var sawDownloading = false;
        var progressObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            sawDownloading |= model.IsDownloading;
            if (args.PropertyName == nameof(UpdateViewModel.Progress) && model.Progress == 42)
                progressObserved.TrySetResult();
        };
        if (outcome == "decline")
            fixture.Consent = false;
        else if (outcome == "fail")
            fixture.FailingStep = "download";
        else
            fixture.PendingDownload = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloading = model.DownloadCommand.ExecuteAsync(null);
        if (outcome == "cancel")
        {
            await progressObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
            model.DownloadCommand.Cancel();
            fixture.PendingDownload!.SetResult();
        }
        await downloading;
        Assert.False(model.IsDownloading);
        Assert.False(model.Downloaded);
        Assert.True(model.IsDownloadAvailable);
        Assert.Equal(outcome != "decline", sawDownloading);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("fail")]
    public async Task CheckIndicatorClearsOnCancelAndFailure(string outcome)
    {
        var fixture = new Fixture();
        if (outcome == "fail")
            fixture.FailingStep = "check";
        else
            fixture.PendingCheck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = fixture.Model.CheckCommand.ExecuteAsync(null);
        if (outcome == "cancel")
        {
            Assert.True(fixture.Model.IsChecking);
            fixture.Model.CheckCommand.Cancel();
            fixture.PendingCheck!.SetResult();
        }
        await checking;
        Assert.False(fixture.Model.IsChecking);
        Assert.False(fixture.Model.IsDownloadAvailable);
        Assert.Contains(outcome == "cancel" ? "canceled" : "failed", fixture.Model.Status);
    }

    [Fact]
    public void UpdatesSectionRevealsEachActionOnlyWhenApplicable()
    {
        var document = System.Xml.Linq.XDocument.Parse(
            SourceTree.Read(@"src\PodWin.App\DirectUpdates\UpdatesSection.xaml"));
        System.Xml.Linq.XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var actual = document.Descendants()
            .Where(element => element.Attribute(xaml + "Uid") is not null)
            .Select(element => ((string)element.Attribute(xaml + "Uid")!, (string?)element.Attribute("Visibility")))
            .ToArray();
        (string Uid, string? Visibility)[] expected =
        [
            ("UpdatesTitle", null),
            ("UpdatesDescription", null),
            ("UpdatesCheck", "{x:Bind ViewModel.IsInstalled, Mode=OneWay}"),
            ("UpdatesDownload", "{x:Bind ViewModel.IsDownloadAvailable, Mode=OneWay}"),
            ("UpdatesCancelCheck", "{x:Bind ViewModel.IsChecking, Mode=OneWay}"),
            ("UpdatesApply", "{x:Bind ViewModel.Downloaded, Mode=OneWay}"),
            ("UpdatesCancelDownload", "{x:Bind ViewModel.IsDownloading, Mode=OneWay}"),
            ("UpdatesDownloadProgress", "{x:Bind ViewModel.IsDownloading, Mode=OneWay}"),
            ("UpdatesStatus", null),
        ];
        Assert.Equal(expected, actual);

        System.Xml.Linq.XNamespace presentation =
            "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var actions = document.Descendants(presentation + "Button")
            .Where(button => (string?)button.Attribute("AutomationProperties.AutomationId") is
                "CheckUpdates" or "DownloadUpdate" or "ApplyUpdate")
            .ToArray();
        Assert.All(actions, button =>
            Assert.Equal("StackPanel", button.Parent!.Name.LocalName));
        Assert.Null(actions[0].Attribute("Style"));
        Assert.Equal("{StaticResource AccentButtonStyle}", (string?)actions[1].Attribute("Style"));
        Assert.Equal("{StaticResource AccentButtonStyle}", (string?)actions[2].Attribute("Style"));
    }

    [Fact]
    public void UpdateRestartRefusalsGateEveryEntryWhileASessionOperationIsRunning()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var confirm = Slice(source,
            "async Task<bool> DirectUpdates.IUpdateConsent.ConfirmRestartAsync",
            "async Task<DirectUpdates.ConsentOutcome> DirectUpdates.IUpdateConsent.RequestDownloadAsync");
        var request = Slice(source,
            "async Task<DirectUpdates.ConsentOutcome> DirectUpdates.IUpdateConsent.RequestRestartAsync",
            "async Task DirectUpdates.IUpdateConsent.ReportRestartFailedAsync");
        var prepare = Slice(source,
            "private async Task PrepareUpdateRestartAsync",
            "#endif");

        Assert.Contains("sessionFlow.IsBusy", confirm);
        Assert.Contains("sessionFlow.IsBusy", request);
        Assert.Contains("sessionFlow.IsBusy", prepare);
        Assert.Contains("token.IsCancellationRequested", prepare);
    }

    [Fact]
    public void MainWindowPinsUpdateRestartRefusalReasonToEachGuard()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var prepare = Slice(source, "private async Task PrepareUpdateRestartAsync", "#endif");
        var guards = Regex.Matches(prepare,
            @"if\s*\((?<condition>[^)]*)\)\s*throw\s+new\s+DirectUpdates\.UpdateRestartRefusedException\(\s*DirectUpdates\.UpdateRestartRefusalReason\.(?<reason>\w+)\s*\)\s*;");
        var busyGuard = Assert.Single(guards.Cast<Match>(), guard =>
            guard.Groups["condition"].Value.Contains("sessionFlow.IsBusy", StringComparison.Ordinal));
        var readyGuard = Assert.Single(guards.Cast<Match>(), guard =>
            guard.Groups["condition"].Value.Contains("busy", StringComparison.Ordinal)
            && guard.Groups["condition"].Value.Contains("closing", StringComparison.Ordinal)
            && guard.Groups["condition"].Value.Contains("closePending", StringComparison.Ordinal)
            && guard.Groups["condition"].Value.Contains("token.IsCancellationRequested", StringComparison.Ordinal)
            && Regex.IsMatch(guard.Groups["condition"].Value,
                @"Lifecycle\?\.\s*Target\s*!=\s*updateConfirmedTarget"));
        Assert.Equal("SessionBusy", busyGuard.Groups["reason"].Value);
        Assert.DoesNotContain("NotReady", busyGuard.Value);
        Assert.Equal("NotReady", readyGuard.Groups["reason"].Value);
        Assert.DoesNotContain("SessionBusy", readyGuard.Value);
        var preparation = prepare.IndexOf(
            "DirectUpdates.UpdateRestartPreparation.PrepareAsync(", StringComparison.Ordinal);
        Assert.True(preparation > busyGuard.Index && preparation > readyGuard.Index,
            "Every refusal guard must precede restart teardown dispatch.");
    }

    [Fact]
    public async Task RestartCommandCanExecuteTracksSessionAvailability()
    {
        var canRestart = true;
        var fixture = new Fixture(canRestart: () => canRestart);
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        Assert.True(fixture.Model.RestartCommand.CanExecute(null));

        canRestart = false;
        fixture.Model.RestartCommand.NotifyCanExecuteChanged();
        Assert.False(fixture.Model.RestartCommand.CanExecute(null));

        canRestart = true;
        fixture.Model.RestartCommand.NotifyCanExecuteChanged();
        Assert.True(fixture.Model.RestartCommand.CanExecute(null));
    }

    [Fact]
    public void MainWindowRefreshesRestartAvailabilityWhenSessionFlowChanges()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var controls = Slice(window, "private void UpdateControls()", "private bool CanUseRuntime()");
        var presenter = SourceTree.Read(
            @"src\PodWin.App\Shell\SessionFlyoutPresenter.cs").ReplaceLineEndings("\n");

        Assert.Contains("Close, () => !sessionFlow.IsBusy", window);
        Assert.Contains("pages.Updates.RestartCommand.NotifyCanExecuteChanged();", controls);
        Assert.Contains("callbacks.UpdateControls();", presenter);
    }

    // The expected English values are the removed UpdateViewModel literals, copied verbatim.
    [Fact]
    public async Task StatusTextKeepsItsEnglishWording() => Assert.Equal(
    [
        "Updates require an installed Direct build. This development or folder build cannot update.",
        "Updates are checked only when requested. GitHub Releases is contacted without an account or token.",
        "Checking GitHub Releases...",
        "Version 1.2.3 is available. Download requires your approval.",
        "Downloading 1.2.3...",
        "Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.",
        "Preparing to restart...",
        "Update couldn't restart because a session operation is still running. Try again when it finishes.",
        "Checking GitHub Releases...",
        "No newer stable release is available.",
        "Checking GitHub Releases...",
        "Update operation canceled. No restart was requested."
    ], await WalkStatusText(LocalizationTests.English));

    [Fact]
    public async Task StatusTextComesFromLocalizedResources()
    {
        static string Pseudo(string key) => LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(key));
        static string P(string key, object value) => string.Format(CultureInfo.CurrentCulture, Pseudo(key), value);
        Assert.Equal(
        [
            Pseudo("UpdatesNotInstalled"), Pseudo("UpdatesIdle"), Pseudo("UpdatesChecking"), P("UpdatesAvailable", "1.2.3"),
            P("UpdatesDownloading", "1.2.3"), P("UpdatesReady", "1.2.3"), Pseudo("UpdatesPreparingRestart"),
            Pseudo("UpdatesRestartRefused"),
            Pseudo("UpdatesChecking"), Pseudo("UpdatesNoNewerRelease"),
            Pseudo("UpdatesChecking"), Pseudo("UpdatesCanceled")
        ], await WalkStatusText(new ResourceStrings(Pseudo)));
    }

    private static async Task<string[]> WalkStatusText(IUiStrings strings)
    {
        List<string> text = [new Fixture(strings, installed: false).Model.Status];
        var fixture = new Fixture(strings);
        text.Add(fixture.Model.Status);
        fixture.Model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UpdateViewModel.Status))
                text.Add(fixture.Model.Status);
        };
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        fixture.FailingStep = "shutdown-refused";
        await fixture.Model.RestartCommand.ExecuteAsync(null);
        fixture.FailingStep = null;
        fixture.Version = null;
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        fixture.PendingCheck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = fixture.Model.CheckCommand.ExecuteAsync(null);
        fixture.Model.CheckCommand.Cancel();
        fixture.PendingCheck.SetResult();
        await checking;
        return [.. text];
    }

    private static string Slice(string source, string start, string end)
    {
        var startIndex = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(startIndex >= 0, $"Missing start marker: {start}");
        var endIndex = source.IndexOf(end, startIndex + start.Length, StringComparison.Ordinal);
        Assert.True(endIndex >= 0, $"Missing end marker: {end}");
        return source[startIndex..endIndex];
    }

    [Fact]
    public async Task RecheckInvalidatesDownloadedSelectionAndFailuresDoNotMasqueradeAsNoUpdate()
    {
        var fixture = new Fixture();
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        await fixture.Model.DownloadCommand.ExecuteAsync(null);
        fixture.FailingStep = "check";
        await fixture.Model.CheckCommand.ExecuteAsync(null);
        Assert.Null(fixture.Model.AvailableVersion);
        Assert.False(fixture.Model.Downloaded);
        Assert.False(fixture.Model.RestartCommand.CanExecute(null));
        Assert.Contains("failed", fixture.Model.Status);
    }

    [Theory]
    [InlineData(SessionState.Stopped, true)]
    [InlineData(SessionState.Unknown, true)]
    [InlineData(SessionState.Running, true)]
    [InlineData(SessionState.Stopped, false)]
    public async Task PreparationRequiresExactConsentAndConfirmedStopBeforeRelease(SessionState state, bool exact)
    {
        var runtime = new FakeOwnedRuntime { Result = state };
        var lifecycle = new SessionLifecycle(runtime);
        var released = false;
        var preparation = UpdateRestartPreparation.PrepareAsync(lifecycle,
            exact ? runtime.Target : new RuntimeSession(2, "external"),
            _ => { released = true; return Task.CompletedTask; }, CancellationToken.None);
        if (exact && state == SessionState.Stopped)
            await preparation;
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => preparation);
        Assert.Equal(exact, runtime.Terminated);
        Assert.Equal(exact && state == SessionState.Stopped, released);
    }

    [Fact]
    public async Task NoOwnerReleasesWithoutAnyRuntimeOperation()
    {
        var released = false;
        await UpdateRestartPreparation.PrepareAsync(null, null,
            _ => { released = true; return Task.CompletedTask; }, CancellationToken.None);
        Assert.True(released);
    }

    [Fact]
    public void StartupAndAdapterPreserveConsentAndSourceContracts()
    {
        var startup = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "Program.cs"));
        Assert.Contains("SetAutoApplyOnStartup(false)", startup);
        var adapter = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", "VelopackUpdateBackend.cs"));
        Assert.Contains("new VerifiedUpdateSource", adapter);
        Assert.DoesNotContain("GithubSource", adapter);
        Assert.Contains("GetMetadata(\"PodWinUpdateRepositoryUrl\")", adapter);
        Assert.Contains("AssemblyMetadataAttribute", adapter);
        Assert.DoesNotContain("https://github.com/swigerb/PodWin", adapter);
        Assert.Contains("MaximumDeltasBeforeFallback = -1", adapter);
        int reverificationCallCount = Regex.Count(adapter, "ReverifyPackageBeforeApply");
        Assert.True(reverificationCallCount == 2,
            $"Expected ReverifyPackageBeforeApply in both VerifyBeforeRestart and ApplyOnExit; found {reverificationCallCount} call(s).");
        string applyOnExit = ExtractMethodBody(adapter, "public void ApplyOnExit()");
        Assert.Contains("ReverifyPackageBeforeApply(selected)", applyOnExit);
        Assert.True(
            applyOnExit.IndexOf("ReverifyPackageBeforeApply", StringComparison.Ordinal) <
            applyOnExit.IndexOf("WaitExitThenApplyUpdates", StringComparison.Ordinal),
            "ApplyOnExit must re-verify the cached package before it calls WaitExitThenApplyUpdates.");
        string verifyBeforeRestart = ExtractMethodBody(adapter, "public void VerifyBeforeRestart()");
        Assert.Contains("ReverifyPackageBeforeApply", verifyBeforeRestart);
        Assert.Contains("WaitExitThenApplyUpdates", adapter);
        Assert.Contains("silent: false, restart: true", adapter);
        Assert.DoesNotContain("ApplyUpdatesAndRestart", adapter);
        var project = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        var document = System.Xml.Linq.XDocument.Parse(project);
        var storeItems = document.Root!.Elements("ItemGroup").Single(group =>
            group.Elements("Compile").Any(item => (string?)item.Attribute("Remove") == @"DirectUpdates\**\*.cs"));
        Assert.Equal("'$(PodWinChannel)' == 'Store'", (string?)storeItems.Attribute("Condition"));
        Assert.Contains(storeItems.Elements("Page"), item =>
            (string?)item.Attribute("Remove") == @"DirectUpdates\**\*.xaml");
        var smokeItems = document.Root!.Elements("ItemGroup").Single(group =>
            (string?)group.Attribute("Condition") == "'$(Configuration)' == 'NativeSmoke'" &&
            group.Elements("Compile").Any());
        string smokeRemovals = Assert.Single(
            smokeItems.Elements("Compile"), item =>
                ((string?)item.Attribute("Remove"))?.Contains(
                    @"DirectUpdates\VelopackUpdateBackend.cs", StringComparison.Ordinal) == true)
            .Attribute("Remove")!.Value;
        Assert.Contains(@"DirectUpdates\VerifiedUpdateSource.cs", smokeRemovals);
        Assert.Contains(@"DirectUpdates\VerifiedUpdateManager.cs", smokeRemovals);
    }

    [Fact]
    public void DirectUpdateRepositoryHasPinnedDefaultAndBuildOverride()
    {
        var props = XDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Contracts", "Directory.Build.props")));
        var repository = Assert.Single(props.Descendants("PodWinUpdateRepositoryUrl"));
        Assert.Equal("https://github.com/swigerb/PodWin", repository.Value);
        Assert.Equal("'$(PodWinUpdateRepositoryUrl)' == ''", (string?)repository.Attribute("Condition"));
        var publicKeys = Assert.Single(props.Descendants("PodWinUpdatePublicKeys"));
        Assert.Equal("'$(PodWinUpdatePublicKeys)' == ''", (string?)publicKeys.Attribute("Condition"));
        Assert.Equal(2, publicKeys.Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Length);

        var project = XDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj")));
        var metadata = Assert.Single(project.Descendants("AssemblyMetadata"),
            element => (string?)element.Attribute("Include") == "PodWinUpdateRepositoryUrl");
        Assert.Equal("$(PodWinUpdateRepositoryUrl)", (string?)metadata.Attribute("Value"));
        var keyMetadata = Assert.Single(project.Descendants("AssemblyMetadata"),
            element => (string?)element.Attribute("Include") == "PodWinUpdatePublicKeys");
        Assert.Equal("$(PodWinUpdatePublicKeys)", (string?)keyMetadata.Attribute("Value"));
        var validation = Assert.Single(project.Descendants("Error"), error =>
            (string?)error.Attribute("Text") == "PodWinUpdateRepositoryUrl must be an https://github.com/<owner>/<repo> URL.");
        Assert.Contains("PodWinUpdateRepositoryUrlIsValid",
            (string?)validation.Attribute("Condition"));
        var expression = Assert.Single(project.Descendants("PodWinUpdateRepositoryUrlIsValid")).Value;
        var pattern = Regex.Match(expression,
            @"IsMatch\('\$\(PodWinUpdateRepositoryUrl\)', '(?<pattern>[^']+)'\)")
            .Groups["pattern"].Value;
        Assert.NotEmpty(pattern);
        var accepted = new Regex(pattern);
        Assert.Matches(accepted, repository.Value);
        Assert.Matches(accepted, "https://github.com/swigerb/podwin-releases");
        Assert.DoesNotMatch(accepted, "http://github.com/swigerb/PodWin");
        Assert.DoesNotMatch(accepted, "https://example.com/swigerb/PodWin");
        Assert.DoesNotMatch(accepted, "https://github.com/swigerb/PodWin/");
        var keyExpression = Assert.Single(project.Descendants("PodWinUpdatePublicKeysIsValid")).Value;
        Assert.Contains("PodWinUpdatePublicKeys", keyExpression);
        string keyPattern = Regex.Match(keyExpression,
            @"IsMatch\('\$\(PodWinUpdatePublicKeys\)', '(?<pattern>[^']+)'\)")
            .Groups["pattern"].Value;
        var keyList = new Regex(keyPattern);
        Assert.Matches(keyList, publicKeys.Value);
        Assert.DoesNotMatch(keyList, "a");
        Assert.DoesNotMatch(keyList, "abcde");
        Assert.DoesNotMatch(keyList, string.Join(',', Enumerable.Repeat("YWJjZA==", 5)));

        var workflow = SourceTree.Read(@".github\workflows\release.yml");
        Assert.Contains(
            "PODWIN_UPDATE_REPOSITORY_URL: ${{ vars.PODWIN_UPDATE_REPOSITORY_URL || 'https://github.com/swigerb/PodWin' }}",
            workflow);
        Assert.Contains(
            @"""-p:PodWinUpdateRepositoryUrl=$env:PODWIN_UPDATE_REPOSITORY_URL""", workflow);
    }

    [Theory]
    [InlineData(@".github\workflows\release.yml")]
    [InlineData(@"tools\Package-Direct.ps1")]
    public void DirectPackagingDisablesDeltaGeneration(string path)
        => Assert.Contains("--delta None", SourceTree.Read(path));

    [Fact]
    public void DirectReleaseWorkflowShipsOnlyAuthenticatedManifests()
    {
        string workflow = SourceTree.Read(@".github\workflows\release.yml");
        int signingStart = workflow.IndexOf("  sign-update-manifests:", StringComparison.Ordinal);
        int storeStart = workflow.IndexOf("\n  store:", signingStart, StringComparison.Ordinal);
        Assert.True(signingStart >= 0 && storeStart > signingStart);
        string signingJob = workflow[signingStart..storeStart];
        Assert.Contains("environment: direct-release", signingJob);
        Assert.Contains("PODWIN_UPDATE_SIGNING_KEY: ${{ secrets.PODWIN_UPDATE_SIGNING_KEY }}", signingJob);
        Assert.Equal(1, workflow.Split(
            "secrets.PODWIN_UPDATE_SIGNING_KEY", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("releases.$env:RID.json", workflow);
        Assert.DoesNotContain("\"releases.$rid.json\"", workflow);
        Assert.Contains("\"podwin-update.$rid.json\"", workflow);
        Assert.Contains("name: update-manifests", workflow);
        Assert.Contains("needs: [validate, direct]", signingJob);
        Assert.Contains("--delta None", workflow);
    }

    private static string ExtractMethodBody(string source, string signature)
    {
        int signatureIndex = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(signatureIndex >= 0,
            $"Expected to find the '{signature}' method signature in VelopackUpdateBackend.cs.");

        int openingBrace = source.IndexOf('{', signatureIndex);
        Assert.True(openingBrace >= 0,
            $"Expected to find the opening brace for '{signature}' in VelopackUpdateBackend.cs.");

        int depth = 0;
        for (int index = openingBrace; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}' && --depth == 0)
            {
                return source[(openingBrace + 1)..index];
            }
        }

        Assert.Fail($"Expected to find the closing brace for '{signature}' in VelopackUpdateBackend.cs.");
        return string.Empty;
    }

    private sealed class FakeOwnedRuntime : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; } = new(1, "owned");
        public SessionState Result { get; init; }
        public bool Terminated { get; private set; }
        public Task<SessionState> ObserveAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> StartAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> TerminateAsync(CancellationToken token)
        {
            Terminated = true;
            return Task.FromResult(Result);
        }
    }

    private sealed class BusyOnceOwnedRuntime : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; } = new(1, "owned");
        public int Terminations { get; private set; }
        private bool refused;
        public Task<SessionState> ObserveAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> StartAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> TerminateAsync(CancellationToken token)
        {
            if (!refused)
            {
                refused = true;
                throw new SessionOperationBusyException();
            }
            Terminations++;
            return Task.FromResult(SessionState.Stopped);
        }
    }

    private sealed class FailingTerminationOwnedRuntime(Type failureType) : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; } = new(1, "owned");
        public int Terminations { get; private set; }
        public Task<SessionState> ObserveAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> StartAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> TerminateAsync(CancellationToken token)
        {
            Terminations++;
            if (failureType == typeof(InvalidOperationException))
                return Task.FromException<SessionState>(
                    new InvalidOperationException("Synthetic post-teardown failure."));
            Exception failure = failureType == typeof(SessionOwnerException)
                ? new SessionOwnerException("terminate", new IOException("Synthetic SDK failure."))
                : new IOException("Synthetic post-teardown failure.");
            return Task.FromException<SessionState>(failure);
        }
    }

    private sealed class BusyTerminationOwnedRuntime : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; } = new(1, "owned");
        public Task<SessionState> ObserveAsync(CancellationToken token) =>
            Task.FromResult(SessionState.Stopped);
        public Task<SessionState> StartAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<SessionState> TerminateAsync(CancellationToken token) =>
            Task.FromException<SessionState>(new SessionOperationBusyException());
    }

    [Fact]
    public void FreshTokenRestoresFocusWhenTheOpenerIsLoadedUsableAndUncovered()
    {
        var restoration = new FocusRestoration();
        var token = restoration.Begin();
        Assert.True(restoration.ShouldRestore(token, targetLoaded: true, targetUsable: true, otherDialogOpen: false));
    }

    [Fact]
    public void CancelledTokenDoesNotRestoreFocus()
    {
        var restoration = new FocusRestoration();
        var token = restoration.Begin();
        restoration.Cancel();
        Assert.False(restoration.ShouldRestore(token, targetLoaded: true, targetUsable: true, otherDialogOpen: false));
    }

    [Fact]
    public void TokenSupersededByNewerBeginDoesNotRestoreFocus()
    {
        var restoration = new FocusRestoration();
        var older = restoration.Begin();
        var newer = restoration.Begin();
        Assert.False(restoration.ShouldRestore(older, targetLoaded: true, targetUsable: true, otherDialogOpen: false));
        Assert.True(restoration.ShouldRestore(newer, targetLoaded: true, targetUsable: true, otherDialogOpen: false));
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void FocusIsNotRestoredWhenTheOpenerIsUnloadedUnusableOrCoveredByAnotherDialog(
        bool loaded, bool usable, bool otherDialogOpen)
    {
        var restoration = new FocusRestoration();
        var token = restoration.Begin();
        Assert.False(restoration.ShouldRestore(token, loaded, usable, otherDialogOpen));
    }

    private sealed class Fixture : IUpdateBackend, IUpdateConsent
    {
        public List<string> Events { get; } = [];
        public UpdateViewModel Model { get; }
        public bool Consent { get; set; } = true;
        public bool Installed { get; set; } = true;
        public bool IsInstalled => Installed;
        public string? Version { get; set; } = "1.2.3";
        public string? FailingStep { get; set; }
        public TaskCompletionSource? PendingDownload { get; set; }
        public TaskCompletionSource? PendingCheck { get; set; }
        public Func<IProgress<int>, CancellationToken, Task>? DownloadBehavior { get; set; }
        public ConsentOutcome? OutcomeOverride { get; set; }
        public bool ConsentPending { get; set; }
        public Func<CancellationToken, Task>? ShutdownBehavior { get; set; }
        public bool RestartFailureDialogThrows { get; set; }
        public Fixture(IUiStrings? strings = null, bool installed = true, Func<bool>? canRestart = null)
        {
            Installed = installed;
            Model = new(strings ?? LocalizationTests.English, this, this,
                async token =>
                {
                    Step("shutdown");
                    if (ShutdownBehavior is not null)
                        await ShutdownBehavior(token);
                }, () => Step("exit"), canRestart);
        }

        private void Step(string step)
        {
            Events.Add(step);
            if (step == FailingStep ||
                (step == "shutdown" && FailingStep == "shutdown-refused"))
            {
                if (FailingStep == "shutdown-refused")
                    throw new UpdateRestartRefusedException(UpdateRestartRefusalReason.SessionBusy);
                throw new IOException("Synthetic failure");
            }
        }
        public async Task<string?> CheckAsync(CancellationToken cancellationToken)
        {
            Step("check");
            if (PendingCheck is not null)
                await PendingCheck.Task;
            return Version;
        }
        public async Task DownloadAsync(IProgress<int> progress, CancellationToken cancellationToken)
        {
            Step("download");
            if (DownloadBehavior is not null)
            {
                await DownloadBehavior(progress, cancellationToken);
                return;
            }
            progress.Report(42);
            if (PendingDownload is not null)
                await PendingDownload.Task.WaitAsync(cancellationToken);
        }
        public void VerifyBeforeRestart() => Step("verify");
        public void ApplyOnExit() => Step("apply");
        public Task<bool> ConfirmDownloadAsync(string version, CancellationToken cancellationToken)
        {
            Step($"consent-download:{version}");
            return Task.FromResult(Consent);
        }
        public Task<bool> ConfirmRestartAsync(string version, CancellationToken cancellationToken)
        {
            Step($"consent-restart:{version}");
            return Task.FromResult(Consent);
        }
        public async Task<ConsentOutcome> RequestDownloadAsync(string version, CancellationToken cancellationToken)
        {
            if (OutcomeOverride is { } outcome) return outcome;
            if (ConsentPending) await Task.Delay(Timeout.Infinite, cancellationToken);
            return await ConfirmDownloadAsync(version, cancellationToken) ? ConsentOutcome.Accepted : ConsentOutcome.Declined;
        }
        public async Task<ConsentOutcome> RequestRestartAsync(string version, CancellationToken cancellationToken)
        {
            if (OutcomeOverride is { } outcome) return outcome;
            return await ConfirmRestartAsync(version, cancellationToken) ? ConsentOutcome.Accepted : ConsentOutcome.Declined;
        }
        public Task ReportRestartFailedAsync(CancellationToken cancellationToken)
        {
            Step("report-restart-failed");
            return RestartFailureDialogThrows
                ? Task.FromException(new OperationCanceledException(cancellationToken))
                : Task.CompletedTask;
        }
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ManifestFeedCheckBackend(VerifiedUpdateFeed feed) : IUpdateBackend
    {
        public bool IsInstalled => true;

        public async Task<string?> CheckAsync(CancellationToken cancellationToken)
        {
            var manifest = await feed.FetchManifestAsync("win-x64", cancellationToken);
            return manifest.Version;
        }

        public Task DownloadAsync(IProgress<int> progress, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public void VerifyBeforeRestart() { }
        public void ApplyOnExit() { }
    }

    private sealed class AcceptConsent : IUpdateConsent
    {
        public Task<bool> ConfirmDownloadAsync(string version, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> ConfirmRestartAsync(string version, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> callbacks = new();
        public override void Post(SendOrPostCallback d, object? state) => callbacks.Enqueue((d, state));
        public void Run(Action action)
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try { action(); }
            finally { SetSynchronizationContext(previous); }
        }
        public void Drain()
        {
            while (callbacks.TryDequeue(out var callback))
                Run(() => callback.Callback(callback.State));
        }

        public static void RunWithoutContext(Action action)
        {
            var previous = Current;
            SetSynchronizationContext(null);
            try { action(); }
            finally { SetSynchronizationContext(previous); }
        }
    }
}
