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
    public async Task StagingStalePlanRefusesWithoutDispatchAndReportsStagingCleanup()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Staging.StalePlan = true;
        rig.Staging.StageCleanup = new(ArchiveCleanupState.Failed, 5);
        var result = await rig.LoadAsync();
        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan), (result.Outcome, result.Refusal));
        Assert.Equal(new ArchiveCleanupResult(ArchiveCleanupState.Failed, 5), result.Cleanup);
        Assert.Empty(rig.Owner.Paths);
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
    public async Task RequestMismatchRefusesStalePlan()
    {
        await using var rig = await Rig.CreateAsync();
        var result = await rig.LoadAsync(confirmed: request with { Length = 11 });
        Assert.Equal(ImageLoadRefusal.StalePlan, result.Refusal);
        Assert.Equal(0, rig.Staging.Calls);
    }

    [Fact]
    public async Task NullStagingRefusesUnavailableAndNeverCallsOwner()
    {
        await using var rig = await Rig.CreateAsync();
        var result = await rig.Service.LoadImageAsync(
            request, request, rig.Target, null, noProgress, CancellationToken.None);
        Assert.Equal((ImageLoadOutcome.Refused, ImageLoadRefusal.Unavailable), (result.Outcome, result.Refusal));
        Assert.Empty(rig.Owner.Paths);
    }

    [Theory]
    [InlineData(ArchiveStageFailure.ReparsePoint)]
    [InlineData(ArchiveStageFailure.NotDisk)]
    [InlineData(ArchiveStageFailure.TooLarge)]
    [InlineData(ArchiveStageFailure.AccessDenied)]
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

    [Fact]
    public async Task PinnedStagingRefusesWhenLengthChangedAfterConsent()
    {
        using var temp = new TempDir();
        var source = temp.Write("source.tar", 10);
        var staging = new PinnedImageLoadStaging(Path.Combine(temp.Path, "stage"));
        var result = await staging.StageAsync(new(source, "source.tar", 11), null, CancellationToken.None);
        Assert.True(result.StalePlan);
        Assert.Null(result.Staged);
    }

    [Fact]
    public async Task PinnedStagingCopiesIntoPrivateRootAndRejectsJunctionSource()
    {
        using var temp = new TempDir();
        var root = Path.Combine(temp.Path, "stage");
        var staging = new PinnedImageLoadStaging(root);
        var source = temp.Write("source.tar", 10);
        var staged = await staging.StageAsync(new(source, "source.tar", 10), null, CancellationToken.None);
        Assert.Equal((ArchiveStageFailure.None, false), (staged.Failure, staged.StalePlan));
        using (var archive = Assert.IsAssignableFrom<IStagedArchive>(staged.Staged))
        {
            Assert.StartsWith(root, archive.Path, StringComparison.OrdinalIgnoreCase);
            Assert.NotEqual(source, archive.Path);
            Assert.Equal(10, new FileInfo(archive.Path).Length);
        }

        var junction = Path.Combine(temp.Path, "junction");
        var target = Directory.CreateDirectory(Path.Combine(temp.Path, "target")).FullName;
        try { PrivateSessionStorageTests.CreateJunction(junction, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"SKIPPED junction fixture unavailable: {ex.GetType().Name}: {ex.Message}");
            return;
        }
        var rejected = await staging.StageAsync(new(junction, "junction", 10), null, CancellationToken.None);
        Assert.Equal(ArchiveStageFailure.ReparsePoint, rejected.Failure);
    }

    [Fact]
    public void ImageLoadIsUnqualifiedAndArm64NeverAvailable()
    {
        Assert.False(ImageLoadQualification.IsQualified);
        Assert.True(ImageLoadQualification.IsAvailable(true, Architecture.X64));
        Assert.False(ImageLoadQualification.IsAvailable(true, Architecture.Arm64));
        Assert.False(ImageLoadQualification.IsAvailable(false, Architecture.X64));

        foreach (var host in new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64, RuntimeArchitecture.Unknown })
        {
            var context = new RuntimeCapabilityContext("3.1.0", "3.1.0", "3.0.3", 26300, host, RuntimeChannel.Store);
            Assert.False(RuntimeCapabilities.EvaluateBeforeRuntimeRead(context, RuntimeOperation.LoadImage).IsAvailable);
            var result = RuntimeCapabilities.Evaluate(context, RuntimeOperation.LoadImage);
            Assert.False(result.IsAvailable);
            Assert.Equal(RuntimeRoute.None, result.Route);
        }
    }

    [Fact]
    public void ChannelCapabilitiesHideImageLoadByDefaultAndWithoutOwnedSessions()
    {
        Assert.False(PodWinChannelCapabilities.Direct.ShowsImageLoad);
        Assert.False(PodWinChannelCapabilities.Store.ShowsImageLoad);
        Assert.True(new PodWinChannelCapabilities(RuntimeChannel.Direct, supportsImageLoad: true).ShowsImageLoad);
        Assert.False(new PodWinChannelCapabilities(RuntimeChannel.Direct, supportsImageLoad: false).ShowsImageLoad);
    }

    [Fact]
    public void ProductionAppServicesSupportsImageLoadOnlyUnderSmoke()
    {
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        Assert.Matches(new Regex(
            @"SupportsImageLoad =>\s*#if PODWIN_UI_SMOKE\s*true;\s*#else\s*" +
            @"DistributionChannel == RuntimeChannel\.Store && HostArchitecture\.Current\(\) == RuntimeArchitecture\.X64 &&\s*" +
            @"ImageLoadQualification\.IsAvailable\(" +
            @"ImageLoadQualification\.IsQualified, RuntimeInformation\.ProcessArchitecture\);\s*#endif"), services);
    }

    [Fact]
    public void RealLoadRequiresItsOwnCapabilityBeforeNativeDispatch()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.App\SdkSessionOwnerFactory.cs");
        var check = source.IndexOf("RequireCapability(RuntimeOperation.LoadImage, channelCapabilities);",
            StringComparison.Ordinal);
        Assert.True(check >= 0);
        Assert.True(check < source.IndexOf("session.LoadImageAsync(stagedPath)", StringComparison.Ordinal));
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

        public Task<ImageLoadResult> LoadAsync(
            RuntimeSession? target = null, ImageLoadRequest? confirmed = null, CancellationToken token = default) =>
            Service.LoadImageAsync(request, confirmed ?? request, target ?? Target, Staging, noProgress, token);

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private sealed class HrException : Exception
    {
        public HrException(int hr) : base("native") { HResult = hr; }
    }

    private sealed class FakeOwner : ISessionOwner, IImageLoadOwner
    {
        public event Action? Terminated;
        public bool Registered { get; private set; }
        public SessionState ObservedState { get; init; }
        public List<string> Paths { get; } = [];
        public Func<string, CancellationToken, Task<ImageLoadNativeResult>>? OnLoad { get; set; }
        public void RaiseTerminated() => Terminated?.Invoke();
        public void Start() => Registered = true;
        public SessionState ObserveState() => ObservedState;
        public void Terminate() { }
        public void Dispose() { }

        public Task<ImageLoadNativeResult> LoadImageAsync(
            string stagedPath, IProgress<ImagePullProgress> progress, CancellationToken token)
        {
            Paths.Add(stagedPath);
            return OnLoad?.Invoke(stagedPath, token) ?? Task.FromResult(ImageLoadNativeResult.Succeeded());
        }
    }

    private sealed class FakeStaging : IImageLoadStaging
    {
        public int Calls { get; private set; }
        public List<string> Log { get; } = [];
        public ArchiveStageFailure Failure { get; set; }
        public bool StalePlan { get; set; }
        public ArchiveCleanupResult? StageCleanup { get; set; }
        public ArchiveCleanupResult CleanupResult { get; set; } = new(ArchiveCleanupState.Succeeded);

        public Task<ImageLoadStageResult> StageAsync(
            ImageLoadRequest request, IProgress<ArchiveCopyProgress>? progress, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new ImageLoadStageResult(
                Failure, StalePlan ? null : new Staged(this), StalePlan, StageCleanup));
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

        public void Dispose()
        {
            try { ArchiveStagerTests.DeleteWorkspace(Path); }
            catch (IOException) { /* Best-effort temp cleanup. */ }
        }
    }
}
