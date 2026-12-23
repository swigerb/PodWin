using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ImageLoadTests
{
    private static readonly SessionCreationRequest session = new("PodWin Direct & exact", 1, 1024);
    private static readonly ImageLoadRequest request = new(@"C:\picked\source.tar", "source.tar", 10);
    private static readonly IProgress<ImageLoadProgress> noProgress = new Progress<ImageLoadProgress>();
    private const string stagedPath = @"C:\staging\archive";

    [Fact]
    public async Task LoadDispatchesTheStagedPathNeverTheSourcePath()
    {
        await using var rig = await Rig.CreateAsync();
        var result = await rig.LoadAsync();
        Assert.Equal(ImageLoadOutcome.Succeeded, result.Outcome);
        Assert.Equal([stagedPath], rig.Owner.Paths);
    }

    [Theory]
    [InlineData(ImageLoadOutcome.Succeeded)]
    [InlineData(ImageLoadOutcome.Failed)]
    [InlineData(ImageLoadOutcome.Canceled)]
    public async Task StagedArchiveIsCleanedUpAfterSuccessFailureAndCancel(ImageLoadOutcome outcome)
    {
        await using var rig = await Rig.CreateAsync();
        rig.Owner.OnLoad = (_, _) => Task.FromResult(new ImageLoadNativeResult(outcome, 5));
        var result = await rig.LoadAsync();
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(5, result.HResult);
        Assert.Equal(["cleanup"], rig.Log);
        Assert.Equal(ArchiveCleanupState.Succeeded, result.Cleanup.State);
    }

    [Fact]
    public async Task CleanupRunsOnlyAfterNativeSettles()
    {
        await using var rig = await Rig.CreateAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        rig.Owner.OnLoad = async (_, _) =>
        {
            entered.SetResult();
            await release.Task;
            rig.Log.Add("settled");
            return ImageLoadNativeResult.Canceled();
        };
        var pending = rig.LoadAsync(token: cts.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await cts.CancelAsync();
            Assert.Empty(rig.Log);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(ImageLoadOutcome.Canceled, (await pending).Outcome);
        Assert.Equal(["settled", "cleanup"], rig.Log);
    }

    [Fact]
    public async Task LateCancelAfterNativeSuccessReportsSucceeded()
    {
        var native = new TaskCompletionSource();
        using var cts = new CancellationTokenSource();
        var settled = ImageLoadCompletion.SettleAsync(native.Task, () => { }, cts.Token);
        await cts.CancelAsync();
        native.SetResult();
        Assert.Equal(ImageLoadOutcome.Succeeded, (await settled).Outcome);
    }

    [Fact]
    public async Task CancelDuringLoadCallsNativeCancelAndWaitsForSettlement()
    {
        var native = new TaskCompletionSource();
        var cancelCalls = 0;
        using var cts = new CancellationTokenSource();
        var settled = ImageLoadCompletion.SettleAsync(native.Task, () => cancelCalls++, cts.Token);
        await cts.CancelAsync();
        await Task.Delay(50);
        Assert.Equal(1, cancelCalls);
        Assert.False(settled.IsCompleted);
        native.SetCanceled();
        Assert.Equal(ImageLoadOutcome.Canceled, (await settled).Outcome);
    }

    [Fact]
    public async Task ThrowingNativeCancelStillWaitsForSettlement()
    {
        var hr = unchecked((int)0x80004005);
        var native = new TaskCompletionSource();
        using var cts = new CancellationTokenSource();
        var settled = ImageLoadCompletion.SettleAsync(native.Task, () => throw new HrException(hr), cts.Token);
        await cts.CancelAsync();
        Assert.False(settled.IsCompleted);
        native.SetResult();
        Assert.Equal(ImageLoadNativeResult.Succeeded(), await settled);

        var alreadyCanceled = new TaskCompletionSource();
        var pending = ImageLoadCompletion.SettleAsync(alreadyCanceled.Task, () => throw new HrException(hr), cts.Token);
        Assert.False(pending.IsCompleted);
        alreadyCanceled.SetException(new HrException(hr));
        Assert.Equal(ImageLoadNativeResult.Canceled(hr), await pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OwnerThrowMapsToFailedWithoutThrowingAndKeepsCleanup(bool synchronous)
    {
        await using var rig = await Rig.CreateAsync();
        var hr = unchecked((int)0x80004005);
        rig.Staging.CleanupResult = new(ArchiveCleanupState.Failed, 32);
        rig.Owner.OnLoad = (_, _) => synchronous
            ? throw new HrException(hr)
            : Task.FromException<ImageLoadNativeResult>(new HrException(hr));
        var result = await rig.LoadAsync();
        Assert.Equal(new ImageLoadResult(ImageLoadOutcome.Failed, ImageLoadRefusal.None, ArchiveStageFailure.None, hr,
            new(ArchiveCleanupState.Failed, 32)), result);
        Assert.Equal(["cleanup"], rig.Log);
    }

    [Fact]
    public async Task OwnerCancellationThrowMapsToCanceled()
    {
        await using var rig = await Rig.CreateAsync();
        using var cts = new CancellationTokenSource();
        rig.Owner.OnLoad = (_, token) =>
        {
            cts.Cancel();
            return Task.FromCanceled<ImageLoadNativeResult>(token);
        };
        var result = await rig.LoadAsync(token: cts.Token);
        Assert.Equal(ImageLoadOutcome.Canceled, result.Outcome);
        Assert.Equal(["cleanup"], rig.Log);
    }

    [Fact]
    public async Task AFileThatChangedAfterConsentRefusesWithoutStagingOrDispatch()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.StalePlan = true;

        var result = await rig.LoadAsync();

        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan, false),
            (result.Outcome, result.Refusal, result.Dispatched));
        Assert.Equal(new ArchiveCleanupResult(ArchiveCleanupState.NotNeeded), result.Cleanup);
        Assert.Equal(["check"], rig.Staging.Order);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task TheFileIsCheckedThenTheSpaceIsMeasuredThenTheCopyIsMadeFromThatCheckAndTheFileIsHeldUntilTheLoadIsOver()
    {
        await using var rig = await Rig.CreateAsync();
        var releasedWhenWslcWasAsked = new List<bool>();
        rig.Owner.OnLoad = (_, _) =>
        {
            releasedWhenWslcWasAsked.Add(rig.Staging.LastCheck!.IsDisposed);
            return Task.FromResult(ImageLoadNativeResult.Succeeded());
        };

        var result = await rig.LoadAsync();

        Assert.Equal(ImageLoadOutcome.Succeeded, result.Outcome);
        Assert.Equal(["check", "space", "stage", "dispose"], rig.Staging.Order);
        Assert.Equal(request, rig.Staging.CheckedRequest);
        // The check holds the person's file from the first read to the end of the load.
        Assert.Equal([false], releasedWhenWslcWasAsked);
    }

    [Fact]
    public async Task ProgressNamesTheCheckThenTheCopyThenTheReadOfTheCopy()
    {
        await using var rig = await Rig.CreateAsync();
        var seen = new List<(ImageLoadPhase Phase, long Done, long Total)>();
        var progress = new ImmediateProgress<ImageLoadProgress>(p => seen.Add((p.Phase, p.CopiedBytes, p.TotalBytes)));

        await ImageLoadFlow.RunAsync(rig.Service, rig.Staging, request, rig.Target, progress, CancellationToken.None);

        Assert.Equal(
            [(ImageLoadPhase.Checking, 5L, 10L), (ImageLoadPhase.Staging, 7L, 10L), (ImageLoadPhase.Verifying, 10L, 10L)], seen);
    }

    [Theory]
    [InlineData(ArchiveStageFailure.Missing)]
    [InlineData(ArchiveStageFailure.AccessDenied)]
    [InlineData(ArchiveStageFailure.SharingViolation)]
    [InlineData(ArchiveStageFailure.InvalidPath)]
    [InlineData(ArchiveStageFailure.ReparsePoint)]
    [InlineData(ArchiveStageFailure.NotFile)]
    [InlineData(ArchiveStageFailure.NotDisk)]
    [InlineData(ArchiveStageFailure.TooLarge)]
    [InlineData(ArchiveStageFailure.UnsupportedFormat)]
    [InlineData(ArchiveStageFailure.Failed)]
    public async Task AFileThatCannotBeCheckedFailsBeforeAnythingIsCopied(ArchiveStageFailure failure)
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.CheckFailure = failure;

        var result = await rig.LoadAsync();

        Assert.Equal((ImageLoadOutcome.Failed, failure, false), (result.Outcome, result.StageFailure, result.Dispatched));
        Assert.Equal(new ArchiveCleanupResult(ArchiveCleanupState.NotNeeded), result.Cleanup);
        Assert.Equal(["check"], rig.Staging.Order);
        Assert.Equal(0, rig.Staging.Calls);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task ARefusedArchiveCarriesItsNameAndDetailToTheResult()
    {
        await using var rig = await Rig.CreateAsync();
        var refusal = new ImageArchiveRefusalInfo(ImageArchiveRefusal.NoPlatformForThisPc, null, "linux/arm64, linux/s390x");
        rig.Staging.CheckFailure = ArchiveStageFailure.UnsupportedFormat;
        rig.Staging.CheckRefusal = refusal;

        var result = await rig.LoadAsync();

        Assert.Equal(refusal, result.Archive);
        Assert.Equal(ArchiveStageFailure.UnsupportedFormat, result.StageFailure);
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task AStopDuringTheCheckIsACancelAndNothingIsCopied()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.CheckFailure = ArchiveStageFailure.Canceled;

        var result = await rig.LoadAsync();

        Assert.Equal((ImageLoadOutcome.Canceled, ArchiveStageFailure.Canceled, false),
            (result.Outcome, result.StageFailure, result.Dispatched));
        Assert.Equal(0, rig.Staging.Calls);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task AFailedCopyStillReleasesTheCheck()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.Failure = ArchiveStageFailure.Failed;
        rig.Staging.StageCleanup = new(ArchiveCleanupState.Succeeded);

        var result = await rig.LoadAsync();

        Assert.Equal((ImageLoadOutcome.Failed, ArchiveStageFailure.Failed), (result.Outcome, result.StageFailure));
        Assert.Equal(["check", "space", "stage", "dispose"], rig.Staging.Order);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task ACopyThatThrowsStillReleasesTheCheck()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.AfterCopy = () => throw new InvalidOperationException("The copy failed in an unexpected way.");

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.LoadAsync());

        Assert.Equal(["check", "space", "stage", "dispose"], rig.Staging.Order);
    }

    [Fact]
    public async Task ACheckThatTheCallerHoldsIsCopiedWithoutCheckingAgainAndStaysOpenForTheCaller()
    {
        await using var rig = await Rig.CreateAsync();
        var checkResult = await rig.Staging.CheckAsync(request, null, CancellationToken.None);
        using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);

        var result = await rig.Service.LoadImageAsync(
            check, ArchiveRun.PlentyOfSpace(check), request, rig.Target, rig.Staging, noProgress, CancellationToken.None);

        Assert.Equal(ImageLoadOutcome.Succeeded, result.Outcome);
        Assert.Equal(["check", "stage"], rig.Staging.Order);
        Assert.False(rig.Staging.LastCheck!.IsDisposed);
    }

    [Fact]
    public async Task ACheckOfAnotherFileThanTheConfirmedOneIsRefusedWithoutCopying()
    {
        await using var rig = await Rig.CreateAsync();
        var checkResult = await rig.Staging.CheckAsync(request with { Length = 11 }, null, CancellationToken.None);
        using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);

        var result = await rig.Service.LoadImageAsync(
            check, ArchiveRun.PlentyOfSpace(check), request, rig.Target, rig.Staging, noProgress, CancellationToken.None);

        Assert.Equal(ImageLoadRefusal.StalePlan, result.Refusal);
        Assert.Equal(0, rig.Staging.Calls);
        Assert.False(rig.Staging.LastCheck!.IsDisposed);
    }

    [Fact]
    public async Task StagingCanceledReportsCanceledWithoutDispatch()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.Failure = ArchiveStageFailure.Canceled;
        rig.Staging.StageCleanup = new(ArchiveCleanupState.Succeeded);
        var result = await rig.LoadAsync();
        Assert.Equal((ImageLoadOutcome.Canceled, ArchiveStageFailure.Canceled), (result.Outcome, result.StageFailure));
        Assert.Equal(new ArchiveCleanupResult(ArchiveCleanupState.Succeeded), result.Cleanup);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task SessionNotRunningAtDispatchRefusesStalePlanWithoutStaging()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Owner.RaiseTerminated();
        var result = await rig.LoadAsync();
        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan), (result.Outcome, result.Refusal));
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task LoadAfterShutdownRefusesStalePlanWithoutStaging()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.Service.ShutdownAsync(rig.Target, CancellationToken.None);
        var result = await rig.LoadAsync();
        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan), (result.Outcome, result.Refusal));
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task NativeFailureMapsHResultAndIsNotCanceled()
    {
        var hr = unchecked((int)0x80070057);
        var failed = await ImageLoadCompletion.SettleAsync(
            Task.FromException(new HrException(hr)), () => { }, CancellationToken.None);
        Assert.Equal(ImageLoadNativeResult.Failed(hr), failed);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var canceled = await ImageLoadCompletion.SettleAsync(
            Task.FromException(new HrException(hr)), () => { }, cts.Token);
        Assert.Equal(ImageLoadNativeResult.Canceled(hr), canceled);
    }

    [Fact]
    public async Task BusyGateRefusesWithoutQueuing()
    {
        await using var rig = await Rig.CreateAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Owner.OnLoad = async (_, _) =>
        {
            entered.SetResult();
            await release.Task;
            return ImageLoadNativeResult.Succeeded();
        };
        var first = rig.LoadAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var second = await rig.LoadAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.OwnerBusy), (second.Outcome, second.Refusal));
            Assert.Equal(1, rig.Staging.Calls);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(ImageLoadOutcome.Succeeded, (await first).Outcome);
    }

    [Fact]
    public async Task TargetChangedAfterConsentRefusesStalePlanWithoutStaging()
    {
        await using var rig = await Rig.CreateAsync();
        var result = await rig.LoadAsync(target: new(rig.Target.Id + 1, rig.Target.Name));
        Assert.Equal(ImageLoadRefusal.StalePlan, result.Refusal);
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task OwnerLostWhileStagingRefusesDispatchAndReportsCleanup()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.AfterCopy = rig.Owner.RaiseTerminated;
        rig.Staging.CleanupResult = new(ArchiveCleanupState.Failed, 32);
        var result = await rig.LoadAsync();
        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan, false),
            (result.Outcome, result.Refusal, result.Dispatched));
        Assert.Empty(rig.Owner.Paths);
        Assert.Equal(["cleanup"], rig.Log);
        Assert.Equal(rig.Staging.CleanupResult, result.Cleanup);
    }

    [Fact]
    public async Task OwnerLostDuringNativePreflightIsNotDispatched()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Owner.Preflight = rig.Owner.RaiseTerminated;
        var result = await rig.LoadAsync();
        Assert.Equal(ImageLoadRefusal.StalePlan, result.Refusal);
        Assert.False(result.Dispatched);
        Assert.Empty(rig.Owner.Paths);
        Assert.Equal(["cleanup"], rig.Log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationBeforeDispatchDoesNotCallOwner(bool beforeStaging)
    {
        await using var rig = await Rig.CreateAsync();
        using var cancel = new CancellationTokenSource();
        if (beforeStaging)
            await cancel.CancelAsync();
        else
            rig.Staging.AfterCopy = cancel.Cancel;
        var result = await rig.LoadAsync(token: cancel.Token);
        Assert.Equal(ImageLoadOutcome.Canceled, result.Outcome);
        Assert.False(result.Dispatched);
        Assert.Empty(rig.Owner.Paths);
        Assert.Equal(beforeStaging ? 0 : 1, rig.Staging.Calls);
        Assert.Equal(beforeStaging ? 0 : 1, rig.Log.Count);
    }

    [Fact]
    public async Task RequestMismatchRefusesStalePlan()
    {
        await using var rig = await Rig.CreateAsync();
        var result = await rig.LoadCheckedAsync(confirmed: request with { Length = 11 });
        Assert.Equal(ImageLoadRefusal.StalePlan, result.Refusal);
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task NullStagingRefusesUnavailableAndNeverCallsOwner()
    {
        await using var rig = await Rig.CreateAsync();
        var checkResult = await rig.Staging.CheckAsync(request, null, CancellationToken.None);
        using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
        var result = await rig.Service.LoadImageAsync(
            check, ArchiveRun.PlentyOfSpace(check), request, rig.Target, null, noProgress, CancellationToken.None);
        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.Unavailable), (result.Outcome, result.Refusal));
        Assert.Empty(rig.Owner.Paths);
    }

    [Theory]
    [InlineData(ArchiveStageFailure.ReparsePoint)]
    [InlineData(ArchiveStageFailure.NotDisk)]
    [InlineData(ArchiveStageFailure.TooLarge)]
    [InlineData(ArchiveStageFailure.AccessDenied)]
    [InlineData(ArchiveStageFailure.UnsupportedFormat)]
    public async Task StageFailurePropagatesAndSkipsDispatch(ArchiveStageFailure failure)
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.Failure = failure;
        var result = await rig.LoadAsync();
        Assert.Equal((ImageLoadOutcome.Failed, failure), (result.Outcome, result.StageFailure));
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task CleanupFailureIsReportedAlongsideSuccess()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.CleanupResult = new(ArchiveCleanupState.Failed, 32);
        var result = await rig.LoadAsync();
        Assert.Equal(ImageLoadOutcome.Succeeded, result.Outcome);
        Assert.Equal(new ArchiveCleanupResult(ArchiveCleanupState.Failed, 32), result.Cleanup);
    }

    private const long gib = 1024L * 1024 * 1024;

    [Fact]
    public async Task AnImageThatNeedsMoreDiskSpaceThanThereIsIsRefusedBeforeAByteIsWritten()
    {
        // The attack: a tar of 32 MB that unpacks to 32 GiB, on a drive with 1 GiB free. It was copied without a look at the disk.
        await using var rig = await Rig.CreateAsync();
        rig.Staging.UnpackedBytes = 32 * gib;
        rig.Staging.FreeBytes = 1 * gib;

        var result = await rig.LoadAsync();

        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.NotEnoughSpace, false),
            (result.Outcome, result.Refusal, result.Dispatched));
        Assert.False(result.Space!.IsEnough);
        Assert.All(result.Space.Volumes, volume => Assert.Equal(1 * gib, volume.FreeBytes));
        Assert.Equal(["check", "space", "dispose"], rig.Staging.Order);
        Assert.Equal(0, rig.Staging.Calls);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task ARequestAloneIsNotAWayToLoadAndNothingIsCheckedStagedOrLoaded()
    {
        await using var rig = await Rig.CreateAsync();

        var result = await rig.Service.LoadImageAsync(request, request, rig.Target, rig.Staging, noProgress, CancellationToken.None);

        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.NotChecked, false), (result.Outcome, result.Refusal, result.Dispatched));
        Assert.Empty(rig.Staging.Order);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task ALoadWithADiskSpaceResultThatIsNotEnoughIsRefusedWithoutStaging()
    {
        await using var rig = await Rig.CreateAsync();

        var result = await rig.LoadCheckedAsync(space: check =>
            ImageLoadDiskSpace.Calculate(check.Facts.UnpackedBytes, new(@"C:\", 1 * gib), new(@"D:\", 100 * gib)));

        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.NotEnoughSpace), (result.Outcome, result.Refusal));
        Assert.Equal([false, true], result.Space!.Volumes.Select(volume => volume.IsEnough));
        Assert.Equal(0, rig.Staging.Calls);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public async Task ALoadWithADiskSpaceResultForAnotherArchiveIsRefusedEvenWhenItIsEnough()
    {
        // The result that fits a small archive cannot stand for the one that is checked.
        await using var rig = await Rig.CreateAsync();

        var result = await rig.LoadCheckedAsync(space: check => ImageLoadDiskSpace.Calculate(
            check.Facts.UnpackedBytes - 1, new(@"C:\", 100 * gib), new(@"D:\", 100 * gib)));

        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.NotChecked), (result.Outcome, result.Refusal));
        Assert.Equal(0, rig.Staging.Calls);
        Assert.Empty(rig.Owner.Paths);
    }

    [Fact]
    public void OnlyCalculateMakesADiskSpaceResultSoThereIsNoResultWithoutADriveToBeShortOn()
    {
        Assert.Empty(typeof(ImageLoadDiskSpace).GetConstructors());
        Assert.NotEmpty(ImageLoadDiskSpace.Calculate(0, new(@"C:\", 100 * gib), new(@"C:\", 100 * gib)).Volumes);
    }

    [Fact]
    public async Task WhenWindowsCannotSayHowMuchSpaceIsFreeNothingIsWrittenAndTheResultSaysSo()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.SpaceFailure = new IOException("Windows could not say which volume holds the folder.");

        var result = await rig.LoadAsync();

        Assert.Equal((ImageLoadOutcome.Failed, ArchiveStageFailure.SpaceUnknown, false),
            (result.Outcome, result.StageFailure, result.Dispatched));
        Assert.Null(result.Space);
        Assert.Equal(["check", "space", "dispose"], rig.Staging.Order);
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task TheSpaceIsMeasuredForTheFolderOfTheDataOfTheOwnedSession()
    {
        await using var rig = await Rig.CreateAsync();

        await rig.LoadAsync();

        Assert.Equal("private-storage", rig.Staging.MeasuredFor);
        Assert.Equal("private-storage", rig.Service.SessionDataFolder);
    }

    [Fact]
    public void EveryWayToWriteTheCopyAsksForTheDiskSpaceResult()
    {
        // A caller cannot forget the result if there is no call without it.
        var stage = typeof(IImageLoadStaging).GetMethods().Where(method => method.Name == "StageAsync").ToList();
        Assert.NotEmpty(stage);
        Assert.All(stage, method => Assert.Contains(method.GetParameters(), parameter => parameter.ParameterType == typeof(ImageLoadDiskSpace)));

        var load = typeof(OwnedSessionService).GetMethods().Where(method => method.Name == "LoadImageAsync").ToList();
        Assert.All(load.Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(IImageArchiveCheck))),
            method => Assert.Contains(method.GetParameters(), parameter => parameter.ParameterType == typeof(ImageLoadDiskSpace)));
        // The only other call takes a request, and it refuses (the test above).
        Assert.Single(load, method => !method.GetParameters().Any(parameter => parameter.ParameterType == typeof(IImageArchiveCheck)));
    }

    [Fact]
    public async Task PinnedStagingRefusesWhenLengthChangedAfterConsent()
    {
        using var temp = new TempDir();
        var fixture = ImageArchiveBuilder.Flat(new TinyImage()).ToTar();
        var source = temp.WriteBytes("source.tar", fixture);
        var staging = new PinnedImageLoadStaging(Path.Combine(temp.Path, "stage"));
        var result = await staging.CheckAsync(new(source, "source.tar", fixture.Length + 1), null, CancellationToken.None);
        Assert.True(result.StalePlan);
        Assert.Null(result.Check);
    }

    [Fact]
    public async Task PinnedStagingWritesItsOwnArchiveIntoThePrivateRootAndRejectsJunctionSource()
    {
        using var temp = new TempDir();
        var root = Path.Combine(temp.Path, "stage");
        var staging = new PinnedImageLoadStaging(root);
        var image = new TinyImage();
        var fixture = ImageArchiveBuilder.Flat(image).ToTar();
        var source = temp.WriteBytes("source.tar", fixture);
        var checkResult = await staging.CheckAsync(new(source, "source.tar", fixture.Length), null, CancellationToken.None);
        using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
        var staged = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), null, CancellationToken.None);
        Assert.Equal((ArchiveStageFailure.None, false), (staged.Failure, staged.StalePlan));
        using (var archive = Assert.IsAssignableFrom<IStagedArchive>(staged.Staged))
        {
            Assert.StartsWith(root, archive.Path, StringComparison.OrdinalIgnoreCase);
            Assert.NotEqual(source, archive.Path);
            Assert.Equal(ArchiveRun.Expected(image), await File.ReadAllBytesAsync(archive.Path));
        }

        var junction = Path.Combine(temp.Path, "junction");
        var target = Directory.CreateDirectory(Path.Combine(temp.Path, "target")).FullName;
        try { PrivateSessionStorageTests.CreateJunction(junction, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"SKIPPED junction fixture unavailable: {ex.GetType().Name}: {ex.Message}");
            return;
        }
        var rejected = await staging.CheckAsync(new(junction, "junction", 10), null, CancellationToken.None);
        Assert.Equal(ArchiveStageFailure.ReparsePoint, rejected.Failure);
    }

    [Fact]
    public async Task PinnedStagingWritesNothingWhenTheResultSaysThereIsNoRoomOrIsForAnotherArchive()
    {
        using var temp = new TempDir();
        var root = Path.Combine(temp.Path, "stage");
        var staging = new PinnedImageLoadStaging(root);
        var fixture = ImageArchiveBuilder.Flat(new TinyImage()).ToTar();
        var source = temp.WriteBytes("source.tar", fixture);
        var checkResult = await staging.CheckAsync(new(source, "source.tar", fixture.Length), null, CancellationToken.None);
        using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
        var unpacked = check.Facts.UnpackedBytes;

        var noRoom = ImageLoadDiskSpace.Calculate(unpacked, new(@"C:\", 1), new(@"D:\", 1));
        var otherArchive = ImageLoadDiskSpace.Calculate(unpacked + 1, new(@"C:\", 100 * gib), new(@"D:\", 100 * gib));
        foreach (var space in new[] { noRoom, otherArchive })
        {
            var refused = await staging.StageAsync(check, space, null, CancellationToken.None);

            Assert.Equal(ArchiveStageFailure.NotEnoughSpace, refused.Failure);
            Assert.Null(refused.Staged);
            // Not even the private folder was made.
            Assert.False(Directory.Exists(root));
        }
    }

    [Fact]
    public async Task PinnedStagingMeasuresTheRealDriveOfItsPrivateFolderAndTheRealDriveOfTheSessionData()
    {
        using var temp = new TempDir();
        var fixture = ImageArchiveBuilder.Flat(new TinyImage()).ToTar();
        var source = temp.WriteBytes("source.tar", fixture);
        var request = new ImageLoadRequest(source, "source.tar", fixture.Length);
        var staging = new PinnedImageLoadStaging(Path.Combine(temp.Path, "stage"));
        var checkResult = await staging.CheckAsync(request, null, CancellationToken.None);
        using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);

        // The private folder does not exist yet, and the session data is on the same drive: one drive with both copies.
        var space = await staging.MeasureDiskSpaceAsync(check, Path.Combine(temp.Path, "session"), CancellationToken.None);
        Assert.Equal(check.Facts.UnpackedBytes, space.UnpackedBytes);
        var volume = Assert.Single(space.Volumes);
        Assert.True(volume.FreeBytes > 0);

        // A folder on a drive that does not exist cannot be measured, so Windows could not say: an error, never an empty drive.
        var missing = Enumerable.Range('A', 26).Select(letter => $@"{(char)letter}:\").FirstOrDefault(drive => !Directory.Exists(drive));
        if (missing is null)
            return;
        await Assert.ThrowsAnyAsync<IOException>(() => staging.MeasureDiskSpaceAsync(check, missing + "data", CancellationToken.None));
        var elsewhere = new PinnedImageLoadStaging(missing + "stage");
        await Assert.ThrowsAnyAsync<IOException>(() => elsewhere.MeasureDiskSpaceAsync(check, temp.Path, CancellationToken.None));
    }

    [Fact]
    public void LoadNeedsTheQualifiedStoreHostAndWslc310OrLater()
    {
        // Today the table has one row: Load passed on x64 with one Windows build and one SDK.
        var row = Assert.Single(ImageLoadQualification.QualifiedHosts);
        Assert.Equal((RuntimeArchitecture.X64, 26300), (row.Architecture, row.WindowsBuild));
        var cell = new RuntimeCapabilityContext("3.1.0.0", "3.1.0", row.SdkVersion, row.WindowsBuild,
            HostArchitecture.Map(Architecture.X64, Architecture.X64), RuntimeChannel.Store);
        Assert.True(ImageLoadQualification.IsQualified(cell with { InstalledRuntimeVersion = null }, false));
        string[] accepted = ["3.1.0", "3.1.0.0", "3.1.0.1", "3.1.1", "4.0.0"];
        foreach (var client in accepted)
        foreach (var runtime in accepted)
            Assert.True(ImageLoadQualification.IsQualified(
                cell with { ClientVersion = client, InstalledRuntimeVersion = runtime }, true), $"{client} {runtime}");
        foreach (var unsupported in new[]
        {
            cell with { Architecture = HostArchitecture.Map(Architecture.Arm64, Architecture.X64) },
            cell with { Architecture = RuntimeArchitecture.Unknown }, cell with { Architecture = RuntimeArchitecture.Arm64 },
            cell with { Channel = RuntimeChannel.Unknown }, cell with { WindowsBuild = null },
            cell with { WindowsBuild = 26200 }, cell with { WindowsBuild = 26301 }, cell with { WindowsBuild = 28000 },
            cell with { SdkPackageVersion = "4.0.0" }, cell with { SdkPackageVersion = null },
            cell with { Channel = RuntimeChannel.Direct }
        })
        {
            Assert.False(ImageLoadQualification.IsQualified(unsupported, false));
            Assert.False(ImageLoadQualification.IsQualified(unsupported, true));
        }
        foreach (var bad in new string?[] { null, "", "3.0.5", "3.1.0-preview" })
        {
            Assert.False(ImageLoadQualification.IsQualified(cell with { ClientVersion = bad }, false));
            Assert.False(ImageLoadQualification.IsQualified(cell with { ClientVersion = bad }, true));
            Assert.False(ImageLoadQualification.IsQualified(cell with { InstalledRuntimeVersion = bad }, true));
        }
    }

    [Fact]
    public void LoadIsAvailableOnlyWhenItWasProvenWithTheBundledSdk()
    {
        var proven = ImageLoadQualification.IsProvenWith(WslcSdk.PackageVersion);
        var store = new RuntimeCapabilityContext(
            "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

        var capability = RuntimeCapabilities.Evaluate(store, RuntimeOperation.LoadImage);
        Assert.Equal(proven, capability.IsAvailable);
        Assert.Equal(proven ? RuntimeRoute.SdkOwner : RuntimeRoute.None, capability.Route);
        Assert.Equal(proven,
            RuntimeCapabilities.EvaluateBeforeRuntimeRead(store, RuntimeOperation.LoadImage).IsAvailable);
        Assert.Equal(proven, ImageLoadQualification.IsHostQualified(
            RuntimeChannel.Store, RuntimeArchitecture.X64, 26300, WslcSdk.PackageVersion));

        Assert.Equal($"Loading saved images is off until it is qualified with WSLc SDK {WslcSdk.PackageVersion}.",
            ImageLoadQualification.UnavailableReason(store with { SdkPackageVersion = "4.0.0" }));
        Assert.Contains("requires Store on native x64",
            ImageLoadQualification.UnavailableReason(store with { WindowsBuild = 26200 }), StringComparison.Ordinal);
    }

    [Fact]
    public void TheUserGuideSaysWhetherLoadIsOnOrOff()
    {
        var proven = ImageLoadQualification.IsProvenWith(WslcSdk.PackageVersion);
        var guide = Regex.Replace(SourceTree.Read(@"docs\user-guide.rst"), @"\s+", " ");
        var start = guide.IndexOf("Load a saved image", StringComparison.Ordinal);
        var end = guide.IndexOf("Try an image in a sandbox", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var section = guide[start..end];

        // Load is off until it is proven with the bundled SDK, and the guide that ships in the app must say so.
        Assert.Equal(!proven, section.Contains("is turned off in this version of PodWin", StringComparison.Ordinal));
        Assert.Equal(proven, section.Contains("**Load archive…** is available in the Microsoft Store app",
            StringComparison.Ordinal));
        Assert.Contains("native x64 PCs with Windows 11 build 26300", section, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.6.0", "3.0.3", "3.1.0", true)]
    [InlineData("2.0.0", "3.0.3", "3.1.0", false)]
    [InlineData("2.1.0", "3.0.3", "3.1.0", false)]
    [InlineData("2.0.0", "3.1.0", "3.1.0", true)]
    public void AMajorReleaseNeedsLoadProvenWithTheBundledSdk(
        string product, string qualified, string bundled, bool allowed) =>
        Assert.Equal(allowed, ReleaseMayShip(Version.Parse(product), qualified == bundled));

    [Fact]
    public void ThisVersionMayShipWithTheCurrentLoadQualification()
    {
        var props = SourceTree.Read("Directory.Build.props");
        var version = Version.Parse(Regex.Match(props, @"<Version>(?<v>\d+\.\d+\.\d+)</Version>").Groups["v"].Value);

        Assert.True(
            ReleaseMayShip(version, ImageLoadQualification.IsProvenWith(WslcSdk.PackageVersion)),
            $"PodWin {version} bundles WSLc SDK {WslcSdk.PackageVersion}, but Load has not been proven with it on any kind of " +
            "PC. Repeat the real-host Load check and add its row to ImageLoadQualification, or change this gate on purpose " +
            "after the owner decides to ship 2.0.0 with Load off.");
    }

    // 2.0.0 must not ship before Load is proven with the SDK it bundles; this is a recorded decision, not a rule of WSLc.
    private static bool ReleaseMayShip(Version product, bool loadIsProvenWithTheBundledSdk) =>
        product.Major < 2 || loadIsProvenWithTheBundledSdk;

    [Fact]
    public void StoreNeedsExplicitImageLoadQualification()
    {
        Assert.False(PodWinChannelCapabilities.Store.ShowsImageLoad);
        Assert.True(new PodWinChannelCapabilities(RuntimeChannel.Store, supportsImageLoad: true).ShowsImageLoad);
        Assert.False(new PodWinChannelCapabilities(RuntimeChannel.Store, supportsImageLoad: false).ShowsImageLoad);
    }

    [Fact]
    public void ChannelCapabilitiesHideImageLoadByDefaultAndWithoutOwnedSessions()
    {
        Assert.False(PodWinChannelCapabilities.Direct.ShowsImageLoad);
        Assert.True(new PodWinChannelCapabilities(RuntimeChannel.Direct, supportsImageLoad: true).ShowsImageLoad);
        Assert.False(new PodWinChannelCapabilities(RuntimeChannel.Direct, supportsImageLoad: false).ShowsImageLoad);
    }

    [Fact]
    public void ProductionImageLoadUsesTheHostGateAndValidatedStoreStaging()
    {
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        Assert.Matches(new Regex(
            @"SupportsImageLoad =>\s*#if PODWIN_UI_SMOKE\s*true;\s*#else\s*" +
            @"ImageLoadQualification\.IsHostQualified\(DistributionChannel, HostArchitecture\.Current\(\),\s*" +
            @"Environment\.OSVersion\.Version\.Build, WslcSdk\.PackageVersion\);\s*#endif"), services);
        Assert.Contains("if (SupportsImageLoad)", services, StringComparison.Ordinal);
        Assert.Contains("new StoreImageLoadStaging(", services, StringComparison.Ordinal);
        Assert.Contains("() => Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path", services, StringComparison.Ordinal);
    }

    [Fact]
    public void RealLoadRequiresItsOwnCapabilityBeforeNativeDispatch()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.App\SdkSessionOwnerFactory.cs");
        var check = source.IndexOf("if (!IsCapabilityAvailable(RuntimeOperation.LoadImage, channelCapabilities))",
            StringComparison.Ordinal);
        Assert.True(check >= 0);
        var canceled = source.IndexOf("cancellationToken.ThrowIfCancellationRequested();", check, StringComparison.Ordinal);
        var recheck = source.IndexOf("if (!stillCurrent())", check, StringComparison.Ordinal);
        Assert.True(check < canceled && canceled < recheck &&
            recheck < source.IndexOf("session.LoadImageAsync(stagedPath)", StringComparison.Ordinal));
        Assert.Contains("!channelCapabilities.SupportsImageLoad", source, StringComparison.Ordinal);
        Assert.Contains("AppServices.ReadRuntimeContext()", source, StringComparison.Ordinal);
    }

    private sealed class Rig : IAsyncDisposable
    {
        public OwnedSessionService Service { get; private init; } = null!;
        public RuntimeSession Target { get; private init; } = null!;
        public FakeOwner Owner { get; private init; } = null!;
        public FakeStaging Staging { get; } = new();
        public List<string> Log => Staging.Log;

        public static async Task<Rig> CreateAsync()
        {
            var owner = new FakeOwner { ObservedState = SessionState.Running };
            var service = new OwnedSessionService(new FakeStorage(), new FakeFactory(owner), new(new FakeRunner(owner)));
            var lifecycle = await service.CreateAsync(session, session, CancellationToken.None);
            await lifecycle.ObserveAsync(CancellationToken.None);
            return new() { Service = service, Target = lifecycle.Target, Owner = owner };
        }

        // The three steps of a screen that asks once, the way the app runs them.
        public Task<ImageLoadResult> LoadAsync(RuntimeSession? target = null, CancellationToken token = default) =>
            ImageLoadFlow.RunAsync(Service, Staging, request, target ?? Target, noProgress, token);

        // The call that loads, with a check and a disk-space result that the test made.
        public async Task<ImageLoadResult> LoadCheckedAsync(
            ImageLoadRequest? confirmed = null, Func<IImageArchiveCheck, ImageLoadDiskSpace>? space = null,
            RuntimeSession? target = null)
        {
            var checkResult = await Staging.CheckAsync(request, null, CancellationToken.None);
            using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            return await Service.LoadImageAsync(
                check, space?.Invoke(check) ?? ArchiveRun.PlentyOfSpace(check), confirmed ?? request, target ?? Target,
                Staging, noProgress, CancellationToken.None);
        }

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private sealed class HrException : Exception
    {
        public HrException(int hr) : base("native") { HResult = hr; }
    }

    // Progress that reports on the calling thread, so that a test sees the calls in the order they were made.
    private sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class FakeOwner : ISessionOwner, IImageLoadOwner
    {
        public event Action? Terminated;
        public bool Registered { get; private set; }
        public SessionState ObservedState { get; init; }
        public List<string> Paths { get; } = [];
        public Action? Preflight { get; set; }
        public Func<string, CancellationToken, Task<ImageLoadNativeResult>>? OnLoad { get; set; }
        public void RaiseTerminated() => Terminated?.Invoke();
        public void Start() => Registered = true;
        public SessionState ObserveState() => ObservedState;
        public void Terminate() { }
        public void Dispose() { }

        public Task<ImageLoadNativeResult> LoadImageAsync(
            string stagedPath, IProgress<ImagePullProgress> progress, Func<bool> stillCurrent, CancellationToken token)
        {
            Preflight?.Invoke();
            if (!stillCurrent())
                return Task.FromResult(ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Refused));
            Paths.Add(stagedPath);
            return OnLoad?.Invoke(stagedPath, token) ?? Task.FromResult(ImageLoadNativeResult.Succeeded());
        }
    }

    // As strict as the real staging: only a check that it issued, and that is still open, can be staged. A failed stage
    // leaves no private archive behind.
    private sealed class FakeStaging : IImageLoadStaging
    {
        public Action? AfterCopy { get; set; }

        /// <summary>The number of times a private archive was asked for.</summary>
        public int Calls { get; private set; }

        /// <summary>The size of the layers unpacked that the next check says, and the free bytes of each of the two drives.</summary>
        public long UnpackedBytes { get; set; } = 10;

        public long FreeBytes { get; set; } = long.MaxValue / 4;

        /// <summary>Set to make the measuring of the drives fail, as it does when Windows cannot say which drive a folder is on.</summary>
        public Exception? SpaceFailure { get; set; }

        /// <summary>The folder of the session's data that the last measuring was asked for.</summary>
        public string? MeasuredFor { get; private set; }

        public int Checks { get; private set; }
        public List<string> Log { get; } = [];

        /// <summary>The calls and the release of the check, in the order they happened.</summary>
        public List<string> Order { get; } = [];

        public List<(ImageLoadPhase Phase, long Done)> Progress { get; } = [];
        public ArchiveStageFailure Failure { get; set; }
        public ArchiveStageFailure CheckFailure { get; set; }
        public ImageArchiveRefusalInfo? CheckRefusal { get; set; }
        public ImageLoadRequest? CheckedRequest { get; private set; }
        public FakeCheck? LastCheck { get; private set; }

        /// <summary>The file is not the one that was confirmed. The check says so.</summary>
        public bool StalePlan { get; set; }

        public ArchiveCleanupResult? StageCleanup { get; set; }
        public ArchiveCleanupResult CleanupResult { get; set; } = new(ArchiveCleanupState.Succeeded);

        public Task<ImageArchiveCheckResult> CheckAsync(
            ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken token)
        {
            Checks++;
            Order.Add("check");
            CheckedRequest = request;
            progress?.Report(new(5, 10));
            if (StalePlan)
                return Task.FromResult(new ImageArchiveCheckResult(ArchiveStageFailure.None, StalePlan: true));
            if (CheckFailure != ArchiveStageFailure.None)
                return Task.FromResult(new ImageArchiveCheckResult(CheckFailure, Refusal: CheckRefusal));
            LastCheck = new FakeCheck(this, request);
            return Task.FromResult(new ImageArchiveCheckResult(ArchiveStageFailure.None, LastCheck));
        }

        public Task<ImageLoadDiskSpace> MeasureDiskSpaceAsync(
            IImageArchiveCheck check, string sessionDataFolder, CancellationToken token)
        {
            Order.Add("space");
            MeasuredFor = sessionDataFolder;
            if (SpaceFailure is not null)
                throw SpaceFailure;
            return Task.FromResult(ImageLoadDiskSpace.Calculate(
                check.Facts.UnpackedBytes, new(@"C:\", FreeBytes), new(@"D:\", FreeBytes)));
        }

        // As strict as the real one: nothing is written unless the result is for this check and says that there is room.
        public Task<ImageLoadStageResult> StageAsync(
            IImageArchiveCheck check, ImageLoadDiskSpace diskSpace, IProgress<ArchiveCopyProgress>? progress,
            CancellationToken token)
        {
            if (!ReferenceEquals(check, LastCheck))
                throw new ArgumentException("The check did not come from this staging.", nameof(check));
            ObjectDisposedException.ThrowIf(LastCheck!.IsDisposed, check);
            if (!diskSpace.IsEnough || diskSpace.UnpackedBytes != check.Facts.UnpackedBytes)
                return Task.FromResult(new ImageLoadStageResult(ArchiveStageFailure.NotEnoughSpace));
            Calls++;
            Order.Add("stage");
            progress?.Report(new(7, 10));
            progress?.Report(new(10, 10, ReadingBack: true));
            AfterCopy?.Invoke();
            return Task.FromResult(new ImageLoadStageResult(
                Failure, Failure == ArchiveStageFailure.None ? new Staged(this) : null, Cleanup: StageCleanup));
        }

        internal sealed class FakeCheck(FakeStaging owner, ImageLoadRequest request) : IImageArchiveCheck
        {
            public bool IsDisposed { get; private set; }
            public ImageLoadRequest Request => request;

            public ImageArchiveFacts Facts { get; } = new(
                ImageArchiveFormat.Flat, ImageArchiveCompression.None, ["example.invalid/base:local"], "linux", "amd64", null,
                ArchitectureSupport.Supported, 1, owner.UnpackedBytes, 10);

            public void Dispose()
            {
                if (IsDisposed)
                    return;
                IsDisposed = true;
                owner.Order.Add("dispose");
            }
        }

        private sealed class Staged(FakeStaging owner) : IStagedArchive
        {
            public string Path => stagedPath;
            public ArchiveCleanupResult CleanupResult => owner.CleanupResult;
            public ArchiveCleanupResult Cleanup() { owner.Log.Add("cleanup"); return owner.CleanupResult; }
            public void Dispose() { }
        }
    }

    private sealed class FakeFactory(FakeOwner owner) : ISessionOwnerFactory
    {
        public ISessionOwner Create(SessionCreationRequest request, string storagePath) => owner;
    }

    private sealed class FakeRunner(FakeOwner owner) : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            if (!arguments.SequenceEqual(["info", "--format", "json"]))
                return Task.FromResult(new CommandResult(0, "", ""));
            var sessions = owner.Registered ? "[{\"ID\":29,\"Name\":\"PodWin Direct & exact\"}]" : "[]";
            return Task.FromResult(new CommandResult(0,
                "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" +
                sessions + "}}", ""));
        }
    }

    private sealed class FakeStorage : ISessionStorage, ISessionStorageLease
    {
        public string StoragePath => "private-storage";
        public RuntimeSession? ExpectedSession { get; private set; }
        public ISessionStorageLease CreateNew(SessionCreationRequest request) => this;
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) => this;
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        public void Dispose() { }
    }

    private sealed class TempDir : IDisposable
    {
        // Staging requires a user-owned parent; elevated hosts (CI: admin, UAC off) default new folders to Administrators.
        public string Path { get; } = ArchiveStagerTests.NewWorkspace();

        public string Write(string name, int length)
        {
            var path = System.IO.Path.Combine(Path, name);
            File.WriteAllBytes(path, new byte[length]);
            return path;
        }

        public string WriteBytes(string name, byte[] bytes)
        {
            var path = System.IO.Path.Combine(Path, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void Dispose()
        {
            try { ArchiveStagerTests.DeleteWorkspace(Path); }
            catch (IOException) { /* Best-effort temp cleanup. */ }
        }
    }
}
