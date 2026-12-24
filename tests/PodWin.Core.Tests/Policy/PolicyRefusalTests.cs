using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Policy;

/// <summary>
/// The organization turns off WSL containers while PodWin is connected. WSLc then refuses every call, and PodWin asks it
/// once before each action (the check of the session), so the refusal arrives before anything was sent. Every surface
/// that can meet it says why, in the words of the other places (the Run result, Create session, the shell notice), and
/// says that nothing changed. Before this, the banners of the page actions said "Result unknown" and asked for a check of
/// a list that could not be read either.
/// </summary>
public sealed class PolicyRefusalTests
{
    private const string sentence = "Your organization has turned off WSL containers on this PC. Contact your administrator.";
    private static readonly IUiStrings english = LocalizationTests.English;

    [Fact]
    public void OnlyTheRefusalForTurnedOffContainersIsTheirsToSay()
    {
        var cli = new WslcCommandException(1, RefusedPc.Refusal);

        Assert.True(PolicyRefusal.Is(cli));
        Assert.True(PolicyRefusal.Is(new IOException("A wrapper.", cli)));
        Assert.True(PolicyRefusal.Is(new IOException("The SDK.", unchecked((int)0x8004060C))));
        // Another refusal and another failure are other sentences, or none.
        Assert.False(PolicyRefusal.Is(new IOException("The SDK.", unchecked((int)0x8004060D))));
        Assert.False(PolicyRefusal.Is(new WslcCommandException(1, "Error code: WSLC_E_OTHER")));
        Assert.False(PolicyRefusal.Is(new WslcCommandException(1, "Error code: WSLC_E_CONTAINER_DISABLED_LATER")));
        Assert.False(PolicyRefusal.Is(new IOException("An ordinary failure.")));
        Assert.Null(PolicyRefusal.Message(english, new IOException()));
        Assert.Null(PolicyRefusal.Report(english, "VolumesDeleteFailed", new IOException()));
        Assert.Equal(sentence, PolicyRefusal.Message(english, cli));
    }

    [Fact]
    public void AReportNamesTheFailureOfTheActionTheReasonAndThatNothingChanged()
    {
        var report = PolicyRefusal.Report(english, "VolumesDeleteFailed", new WslcCommandException(1, RefusedPc.Refusal));

        Assert.Equal(new OperationReport(OperationResult.Failed, "Volume not deleted", sentence, NothingChanged: true), report);
        Assert.False(report!.MayHaveChanged);
        // The presentation of a result that changed nothing carries no check of the list and offers no refresh.
        var presented = OutcomeRule.Present(english, report, InventoryRefresh.Failed);
        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "Volume not deleted", sentence, false), presented);
    }

    [Theory]
    [InlineData(ContainerMutationAction.Start, "Container not started")]
    [InlineData(ContainerMutationAction.Stop, "Container not stopped")]
    [InlineData(ContainerMutationAction.Restart, "Container not restarted")]
    [InlineData(ContainerMutationAction.Delete, "Container not deleted")]
    public async Task EveryContainerActionSaysWhyWslcRefusedAndNothingButTheCheckReachedWslc(
        ContainerMutationAction action, string title)
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.ContainerAsync(action);

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, title, sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingAnImageAndPruningSayWhyWslcRefusedAndNothingButTheCheckReachedWslc(bool prune)
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.ImageAsync(prune);

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "Image not removed", sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public async Task DeletingAVolumeSaysWhyWslcRefusedAndNothingButTheCheckReachedWslc()
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.VolumeAsync();

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "Volume not deleted", sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public async Task DeletingANetworkSaysWhyWslcRefusedAndNothingButTheCheckReachedWslc()
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.NetworkAsync();

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "Network not deleted", sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public async Task CreatingAVolumeSaysWhyWslcRefusedAndNothingButTheCheckReachedWslc()
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.VolumeCreateAsync();

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "Volume not created", sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public async Task CreatingANetworkSaysWhyWslcRefusedAndNothingButTheCheckReachedWslc()
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.NetworkCreateAsync();

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "Network not created", sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Theory]
    [InlineData(NetworkAttachmentAction.Connect, "Container not connected")]
    [InlineData(NetworkAttachmentAction.Disconnect, "Container not disconnected")]
    public async Task ConnectingAndDisconnectingAContainerSayWhyWslcRefusedAndNothingButTheCheckReachedWslc(
        NetworkAttachmentAction action, string title)
    {
        var pc = await RefusedPc.OpenAsync();

        var banner = await pc.NetworkAttachmentAsync(action);

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, title, sentence, false), banner);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public void ACheckThatWslcRefusedForPolicySaysSoAndAnyOtherStoppedCheckKeepsItsOwnWords()
    {
        // The change flows of volumes and networks wrap what stopped their check, so the cause is the inner exception.
        var refused = new CommandNotStartedException(
            CommandNotStartedReason.Unchecked, new WslcCommandException(1, RefusedPc.Refusal));
        var other = new CommandNotStartedException(CommandNotStartedReason.Unchecked, new IOException("Another failure."));
        var gone = new CommandNotStartedException(CommandNotStartedReason.Connection, new InvalidOperationException());

        Assert.Equal(
            new OperationReport(OperationResult.Failed, "Volume not created", sentence, NothingChanged: true),
            CommandNotStartedText.Report(english, "VolumesCreateFailed", refused));
        Assert.Equal(
            new OperationReport(OperationResult.NotStarted, "Volume not created",
                english.GetString("OutcomeNotStartedUnchecked")),
            CommandNotStartedText.Report(english, "VolumesCreateFailed", other));
        Assert.Equal(
            new OperationReport(OperationResult.NotStarted, "Volume not created",
                english.GetString("OutcomeNotStartedConnection")),
            CommandNotStartedText.Report(english, "VolumesCreateFailed", gone));
    }

    [Fact]
    public async Task TheContainerDetailsDialogSaysWhyWslcRefused() =>
        Assert.Equal(sentence, await (await RefusedPc.OpenAsync()).ContainerDetailsAsync());

    [Fact]
    public async Task TheImageDetailsDialogSaysWhyWslcRefused() =>
        Assert.Equal(sentence, await (await RefusedPc.OpenAsync()).ImageDetailsAsync());

    [Fact]
    public async Task TheVolumeDetailsDialogSaysWhyWslcRefused() =>
        Assert.Equal(sentence, await (await RefusedPc.OpenAsync()).VolumeDetailsAsync());

    [Fact]
    public async Task TheLogsDialogSaysWhyWslcRefusedAndStartsNoLogProcess()
    {
        var pc = await RefusedPc.OpenAsync();

        Assert.Equal(sentence, await pc.LogsAsync());

        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public async Task TheNetworksPageSaysWhyItCouldNotReadItsList()
    {
        var pc = await RefusedPc.OpenAsync();

        Assert.Equal(sentence, await pc.NetworkReadAsync());

        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Fact]
    public async Task TheResourceUsageDialogSaysWhyWslcRefusedWhereItsStreamNamedTheCode()
    {
        Assert.Equal(sentence, await (await RefusedPc.OpenAsync()).UsageAsync());
    }

    [Fact]
    public async Task LiveUsageEndsWithTheReasonWhenWslcRefusesItsReading() =>
        Assert.Equal(sentence, (await RefusedPc.OpenAsync()).LiveUsage());

    [Fact]
    public void ARefusedLiveRunIsForgottenWhenTheNextRunEndsForAnotherReason()
    {
        var reads = 0;
        var model = new ContainerResourceUsageViewModel(english, (_, _) =>
        {
            if (++reads == 1)
                throw new WslcJsonLineStreamException(
                    WslcJsonLineStreamFailureKind.ProcessFailed, "The WSLc process exited unsuccessfully.", exitCode: 1,
                    innerException: new WslcCommandException(1, RefusedPc.Refusal));
            throw new IOException("An ordinary failure.");
        }, new LiveClock(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero)));
        model.UpdateContext(new(RefusedPc.Session, RefusedPc.Session, SessionState.Running, true));

        Assert.True(model.StartLive(RefusedPc.Session));
        Assert.Equal(sentence, model.Status);

        // The next run ends because a reading failed for another reason: the general text, and not the refusal of the run before.
        Assert.True(model.StartLive(RefusedPc.Session));

        Assert.Equal(english.GetString("ResourceUsageLiveStoppedFailed"), model.Status);
    }

    [Fact]
    public async Task OpenShellSaysWhyWslcRefusedTheReadBeforeItsReviewAndAsksNothingElse()
    {
        var pc = await RefusedPc.OpenAsync();

        var run = await pc.OpenShellAsync(goodReads: 0, startFails: false);

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "The shell wasn't opened", sentence, false), run.Banner);
        Assert.Equal(0, run.Launches);
        pc.AssertOnlyTheCheckReachedWslc();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task OpenShellSaysWhyWslcRefusedTheReadJustBeforeTheRequestOrAfterAFailedStart(int goodReads, bool startFails)
    {
        var pc = await RefusedPc.OpenAsync();

        var run = await pc.OpenShellAsync(goodReads, startFails);

        Assert.Equal(new OutcomePresentation(OutcomeSeverity.Error, "The shell wasn't opened", sentence, false), run.Banner);
        Assert.Equal(1, run.Launches);
    }

    [Fact]
    public async Task OpenShellAndLiveUsageKeepTheirOwnWordsForAFailureThatIsNoRefusal()
    {
        var pc = await RefusedPc.OpenAsync();
        var other = new IOException("An ordinary failure.");

        var review = await pc.OpenShellAsync(goodReads: 0, startFails: false, other);
        var guard = await pc.OpenShellAsync(goodReads: 1, startFails: false, other);
        var started = await pc.OpenShellAsync(goodReads: 2, startFails: true, other);

        Assert.Equal(english.GetString("ContainerShellDetailNotRead"), review.Banner.Message);
        Assert.Equal(english.GetString("ContainerShellDetailChanged"), guard.Banner.Message);
        Assert.Equal(english.GetString("ContainerShellResultStartFailedDetail"), started.Banner.Message);
        Assert.All(new[] { review, guard, started }, run => Assert.DoesNotContain("administrator", run.Banner.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void PullAndRunPutsTheReasonOfARefusedRunInItsBanner()
    {
        var report = RefusedPc.PullAndRunBannerOfARefusedRun(english);

        Assert.Equal(OperationResult.Failed, report.Result);
        Assert.Equal(english.GetString("StarterLaunchOutcomeNotStartedTitle"), report.Title);
        Assert.Contains(sentence, report.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailureThatIsNoRefusalKeepsTheGeneralTextOfEachSurface()
    {
        // The filter is narrow: an ordinary failure is still unknown for an action and general for a dialog.
        var inventory = new VolumeInventory(
            RefusedPc.Session, [new(new VolumeSummary
            {
                Availability = "N/A", Driver = "local", Group = "N/A", Labels = "", Links = "N/A", Mountpoint = "/data",
                Name = "data", Scope = "local", Size = "1 GB", Status = "N/A"
            }, 0)], DateTimeOffset.UtcNow, null);
        var volumes = new VolumesViewModel(english);
        volumes.SetSessionConnected(true, RefusedPc.Session);
        volumes.Apply(inventory, RefusedPc.ResourceContext);
        volumes.CanRefresh = false;

        await volumes.DeleteAsync(
            Assert.Single(volumes.Items), (_, _) => Task.FromResult(true),
            (_, _, _) => throw new IOException("An ordinary failure."),
            _ => Task.FromResult(inventory), RefusedPc.ResourceContext, CancellationToken.None);

        Assert.Equal("Result unknown", volumes.Outcome.Title);
        Assert.DoesNotContain("administrator", volumes.Outcome.Message, StringComparison.Ordinal);

        var details = new ContainerDetailsViewModel(english, _ => throw new IOException("An ordinary failure."));
        await details.LoadAsync(CancellationToken.None);
        Assert.Equal(english.GetString("ContainerDetailsFailed"), details.Status);

        var logs = new ContainerLogsViewModel((_, _) => throw new IOException("An ordinary failure."));
        await logs.StartAsync();
        Assert.Equal(ContainerLogsFailure.SourceFailed, logs.Failure);
        Assert.Equal("ContainerLogsStateFailed", ContainerLogsViewModel.StatusKey(logs.State, logs.Failure));

        var usage = new ContainerResourceUsageViewModel(english, (_, _) => throw new IOException("An ordinary failure."));
        usage.UpdateContext(new(RefusedPc.Session, RefusedPc.Session, SessionState.Running, true));
        await usage.ReadWithConsentAsync((_, _) => Task.FromResult(true), CancellationToken.None);
        Assert.Equal(english.GetString("ResourceUsageFailed"), usage.Status);
    }

    [Fact]
    public async Task ARefusedReadOfTheUsageIsForgottenWhenAnotherStateComes()
    {
        var reads = 0;
        var model = new ContainerResourceUsageViewModel(english, (_, _) =>
        {
            if (++reads == 1)
                throw new WslcJsonLineStreamException(
                    WslcJsonLineStreamFailureKind.ProcessFailed, "The WSLc process exited unsuccessfully.", exitCode: 1,
                    innerException: new WslcCommandException(1, RefusedPc.Refusal));
            throw new IOException("An ordinary failure.");
        });
        var context = new ContainerResourceUsageContext(RefusedPc.Session, RefusedPc.Session, SessionState.Running, true);
        model.UpdateContext(context);
        await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), CancellationToken.None);
        Assert.Equal(sentence, model.Status);

        // The next read fails for another reason: the general text, and not the refusal of the one before.
        await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), CancellationToken.None);
        Assert.Equal(english.GetString("ResourceUsageFailed"), model.Status);

        // The person declines the next read: the status says that, and not the failure of the one before.
        await model.ReadWithConsentAsync((_, _) => Task.FromResult(false), CancellationToken.None);

        Assert.Equal(english.GetString("ResourceUsageCanceled"), model.Status);
    }

    [Fact]
    public void TheStatusKeyOfTheLogsNamesTheRefusalOnlyForARefusal()
    {
        Assert.Equal("WslcFailureContainersBlocked",
            ContainerLogsViewModel.StatusKey(ContainerLogsState.Failed, ContainerLogsFailure.ContainersBlockedByPolicy));
        Assert.Equal("ContainerLogsStateFailed",
            ContainerLogsViewModel.StatusKey(ContainerLogsState.Failed, ContainerLogsFailure.SourceFailed));
        Assert.Equal("ContainerLogsStateStopTimedOut",
            ContainerLogsViewModel.StatusKey(ContainerLogsState.Failed, ContainerLogsFailure.StopTimedOut));
        // A state other than Failed never shows the refusal, whatever the failure field still holds.
        Assert.Equal("ContainerLogsStateReading",
            ContainerLogsViewModel.StatusKey(ContainerLogsState.Reading, ContainerLogsFailure.ContainersBlockedByPolicy));
        Assert.Equal("ContainerLogsStateIdle",
            ContainerLogsViewModel.StatusKey(ContainerLogsState.Idle, ContainerLogsFailure.None));
    }
}
