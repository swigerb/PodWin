using System.Collections.Immutable;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Tests.Catalog;
using PodWin.Core.Tests.RegistryLookup;
using PodWin.Presentation;
using static PodWin.Core.Tests.RunFormFixtures;

namespace PodWin.Core.Tests;

// "Pull & run" with fakes for the window and the runtime, and the real run flow in the middle. Every test that ends before the
// second confirmation also proves that the runtime was never asked to create anything.
public sealed class StarterLaunchFlowTests
{
    private static readonly StarterLaunchState[] wholeJourney =
    [
        StarterLaunchState.ReviewPull, StarterLaunchState.Pulling, StarterLaunchState.ReadingImage, StarterLaunchState.RunForm,
        StarterLaunchState.ReviewRun, StarterLaunchState.Starting, StarterLaunchState.Done
    ];

    private static StarterImageItem Item(string id) =>
        ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.Id == id);

    private static StarterLaunchBanner Banner(StarterLaunchResult result) =>
        StarterLaunchOutcome.For(LocalizationTests.English, result) ?? throw new InvalidOperationException("The launch has no banner.");

    // What the page shows for a banner: the same rule as every other result.
    private static OutcomePresentation Shown(StarterLaunchBanner banner) =>
        OutcomeRule.Present(LocalizationTests.English, banner.Report, banner.Refresh);

    private sealed class ImmediateUi : IRunUiThread
    {
        public Task<T> InvokeAsync<T>(Func<Task<T>> work) => work();
    }

    private sealed class Journey
    {
        public const string PulledId = "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
        public const string OtherId = "sha256:dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";
        private static readonly DateTimeOffset epoch = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        public Journey(string starterId = "nginx-alpine", params int[] portsInUse)
        {
            Starter = Item(starterId);
            Clock = new(epoch);
            HostPorts = new(portsInUse);
            Pulled = Listed(Starter.PullReference, PulledId);
            ImagesAfterPull = () => [Listed("alpine:3", OtherId), Pulled, Listed("nginx:stable", OtherId)];
            ImagesAtCreate = () => [Pulled];
            Flow = new(new StarterLaunchPorts(
                () => OwnerReady(), ReviewAndPullAsync, WaitUntilVisibleAsync, CreateRunModel, ShowRunFormAsync, RunContainerAsync), Clock);
            Flow.StateChanged += (_, state) => States.Add(state);
        }

        public StarterImageItem Starter { get; }
        public ManualTimeProvider Clock { get; }
        public StarterLaunchFlow Flow { get; }
        public FakePorts HostPorts { get; }
        public List<StarterLaunchState> States { get; } = [];

        // What the machine and the person do.
        public bool ConfirmPull { get; set; } = true;
        public bool PullSucceeds { get; set; } = true;
        public bool ListReadSucceeds { get; set; } = true;
        // The window skipped the read of the list, because the session ended or PodWin was closing while the image was pulled.
        public bool ListNotRead { get; set; }
        public ImageSummary Pulled { get; set; }
        public Func<IReadOnlyList<ImageSummary>> ImagesAfterPull { get; set; }
        public IReadOnlyList<ContainerSummary> ContainersAfterPull { get; set; } = [];
        public TimeSpan ListAge { get; set; } = TimeSpan.Zero;
        public Func<bool> OwnerReady { get; set; } = () => true;
        public TaskCompletionSource? PageIsAway { get; set; }
        public bool FormIsAvailable { get; set; } = true;
        public bool NoForm { get; set; }
        public Action<ContainerRunViewModel>? Fill { get; set; }
        public bool AcceptForm { get; set; } = true;
        public bool ConfirmRun { get; set; } = true;
        public Func<IReadOnlyList<ImageSummary>> ImagesAtCreate { get; set; }
        public Func<OrdinaryContainerRunPlan, OrdinaryContainerRunResult> RunResult { get; set; } =
            _ => new(OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, "c1", null, null);
        public bool ListReadAfterRunFails { get; set; }
        public Func<ContainerRunFlowResult>? RunFlowAnswer { get; set; }
        // Acts as a run flow that reaches the runtime without a confirmed review, through the ports that the flow handed it.
        public Func<ContainerRunHostPorts, Task>? RunHook { get; set; }

        // What the fakes saw.
        public int PullReviews { get; private set; }
        public int Pulls { get; private set; }
        public int ListReads { get; private set; }
        public int Waits { get; private set; }
        public int FormsShown { get; private set; }
        public int RunReviews { get; private set; }
        public int Dispatches { get; private set; }
        public int DispatchesAtRunReview { get; private set; } = -1;
        public ConsentContent? RunReview { get; private set; }
        public OrdinaryContainerRunPlan? Created { get; private set; }
        public ContainerRunViewModel? Form { get; private set; }
        public bool ReviewWasOnWhenTheFormOpened { get; private set; }
        public string HintWhenTheFormOpened { get; private set; } = "";
        public StarterLaunchState? StateWhenTheFormOpened { get; private set; }

        public Task<StarterLaunchResult> RunAsync(CancellationToken cancellationToken = default) =>
            Flow.RunAsync(Starter, Target, cancellationToken);

        // The way that Docker inside WSLc lists an image: Docker Hub's official images by their short name.
        public static ImageSummary Listed(string reference, string id)
        {
            var colon = reference.LastIndexOf(':');
            var repository = reference[..colon];
            var tag = reference[(colon + 1)..];
            const string official = "docker.io/library/";
            repository = repository.StartsWith(official, StringComparison.Ordinal) ? repository[official.Length..]
                : repository.StartsWith("docker.io/", StringComparison.Ordinal) ? repository["docker.io/".Length..]
                : repository;
            return new(id, repository, tag, "10 MB");
        }

        private Task<StarterPullResult> ReviewAndPullAsync(StarterPullRequest request, Action confirmed, CancellationToken token)
        {
            PullReviews++;
            Assert.Same(Starter, request.Starter);
            Assert.Equal(Target, request.Target);
            if (!ConfirmPull)
                return Task.FromResult(StarterPullResult.Declined);
            confirmed();
            Pulls++;
            if (!PullSucceeds)
                return Task.FromResult(StarterPullResult.NotCompleted);
            Clock.Advance(TimeSpan.FromSeconds(30));
            if (ListNotRead)
                return Task.FromResult(new StarterPullResult(StarterPullStatus.Pulled));
            ListReads++;
            if (!ListReadSucceeds)
                return Task.FromResult(new StarterPullResult(StarterPullStatus.Pulled, null, InventoryRefresh.Failed));
            var inventory = new Inventory(ContainersAfterPull, ImagesAfterPull(), Clock.GetUtcNow() - ListAge);
            return Task.FromResult(new StarterPullResult(StarterPullStatus.Pulled, inventory, InventoryRefresh.Succeeded));
        }

        private async Task WaitUntilVisibleAsync(CancellationToken token)
        {
            Waits++;
            if (PageIsAway is { } away)
                await away.Task.WaitAsync(token);
        }

        private ContainerRunViewModel? CreateRunModel(ImageSummary image)
        {
            Assert.Equal(Pulled.Id, image.Id);
            if (NoForm)
                return null;
            var services = new RunFormServices
            {
                Ports = HostPorts,
                Folders = new FakeFolders(_ => RunFolderProblem.None),
                CurrentVolumeNames = () => []
            };
            return new ContainerRunViewModel(
                LocalizationTests.English, image, Target, Capabilities(), FormIsAvailable, FormIsAvailable ? "" : "not available", services);
        }

        private Task<bool> ShowRunFormAsync(ContainerRunViewModel model, CancellationToken token)
        {
            FormsShown++;
            Form = model;
            StateWhenTheFormOpened = Flow.State;
            ReviewWasOnWhenTheFormOpened = model.IsRunEnabled;
            HintWhenTheFormOpened = model.ReviewHint;
            Fill?.Invoke(model);
            // The Review button of the real dialog is off while the form can't be reviewed.
            return Task.FromResult(AcceptForm && model.IsRunEnabled);
        }

        private async Task<ContainerRunFlowResult> RunContainerAsync(
            ContainerRunViewModel model, Func<ContainerRunHostPorts, ContainerRunHostPorts> observe, CancellationToken token)
        {
            if (RunFlowAnswer is { } answer)
                return answer();
            var host = new ContainerRunHostPorts(
                IsOwnerReady: () => OwnerReady(),
                Confirm: (content, _) =>
                {
                    RunReviews++;
                    RunReview = content;
                    DispatchesAtRunReview = Dispatches;
                    return Task.FromResult(ConfirmRun);
                },
                ReadInventory: (_, _) => Task.FromResult(new Inventory([], ImagesAtCreate(), Clock.GetUtcNow())),
                Run: (plan, _, _, _) =>
                {
                    Dispatches++;
                    Created = plan;
                    return Task.FromResult(RunResult(plan));
                },
                RefreshContainers: _ => ListReadAfterRunFails
                    ? Task.FromException<Inventory>(new InvalidOperationException("The list could not be read."))
                    : Task.FromResult(new Inventory([], ImagesAtCreate(), Clock.GetUtcNow())),
                InspectContainer: (_, _) => Task.FromResult<ContainerInspect?>(Inspect(Created!)));
            if (RunHook is { } hook)
            {
                await hook(observe(host));
                return new(ContainerRunFlowStatus.Completed,
                    new(OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, null, null, null),
                    null, ContainerRunPostRun.NotAttempted);
            }
            return await ContainerRunComposition.RunAsync(new ContainerRunFlow(), model, observe(host), new ImmediateUi(), token);
        }

        // What the runtime reports about the container that the reviewed plan created.
        private static ContainerInspect Inspect(OrdinaryContainerRunPlan plan) => new()
        {
            Id = "c1", Name = plan.Name, Created = "", Image = plan.ImageReference,
            State = new() { Status = "running", Running = true, ExitCode = 0, StartedAt = "", FinishedAt = "" },
            HostConfig = new() { NetworkMode = "bridge", Memory = 0, NanoCpus = 0, Ulimits = [] },
            Config = new() { Image = plan.ImageReference, User = "", WorkingDir = "", Labels = [] },
            Ports = plan.Ports.ToDictionary(
                port => $"{port.ContainerPort}/tcp",
                port => new[] { new ContainerInspectPortBinding { HostIp = port.HostAddress, HostPort = port.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture) } }),
            Mounts = [], Labels = [],
            NetworkSettings = new() { Networks = [] }
        };
    }

    [Fact]
    public async Task ADeclinedReviewOfThePullPullsNothingAndCreatesNothingAndShowsNoBanner()
    {
        var journey = new Journey { ConfirmPull = false };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.PullReviewDeclined, result.Exit);
        Assert.Equal((1, 0, 0, 0, 0), (journey.PullReviews, journey.Pulls, journey.ListReads, journey.FormsShown, journey.Dispatches));
        Assert.Equal([StarterLaunchState.ReviewPull, StarterLaunchState.Done], journey.States);
        Assert.Null(StarterLaunchOutcome.For(LocalizationTests.English, result));
    }

    [Fact]
    public async Task APullThatFailedOrWasCanceledEndsTheFlowWithTheResultOfThePullAndNoSecondBanner()
    {
        var journey = new Journey { PullSucceeds = false };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.PullNotCompleted, result.Exit);
        Assert.Equal((1, 0, 0, 0), (journey.Pulls, journey.ListReads, journey.FormsShown, journey.Dispatches));
        Assert.Equal([StarterLaunchState.ReviewPull, StarterLaunchState.Pulling, StarterLaunchState.Done], journey.States);
        Assert.Null(StarterLaunchOutcome.For(LocalizationTests.English, result));
    }

    [Fact]
    public async Task AnImageThatIsNotInTheListAfterThePullIsNotStartedAndTheBannerSaysBothThings()
    {
        var journey = new Journey { ImagesAfterPull = () => [Journey.Listed("alpine:3", Journey.OtherId)] };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Null(result.Image);
        Assert.Equal((1, 1, 0, 0), (journey.Pulls, journey.ListReads, journey.FormsShown, journey.Dispatches));
        Assert.Equal(
            [StarterLaunchState.ReviewPull, StarterLaunchState.Pulling, StarterLaunchState.ReadingImage, StarterLaunchState.Done],
            journey.States);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Warning, shown.Severity);
        Assert.Equal(T("StarterLaunchOutcomeNotIdentifiedTitle"), shown.Title);
        Assert.Equal("Image pulled. No container was started, because PodWin couldn't identify the image", shown.Title);
        Assert.StartsWith(T("StarterLaunchOutcomeNotIdentifiedMessage"), shown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("quay.io/library/nginx", "alpine")]
    [InlineData("someone/nginx", "alpine")]
    [InlineData("nginx", "stable")]
    [InlineData("nginx", "alpine-slim")]
    public async Task ARowWithTheSameTagFromAnotherRegistryOrRepositoryIsNeverTaken(string repository, string tag)
    {
        var journey = new Journey();
        journey.ImagesAfterPull = () => [new ImageSummary(Journey.PulledId, repository, tag, "10 MB")];

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    [Fact]
    public async Task TwoRowsThatAreBothThePulledReferenceAreNotTakenEither()
    {
        var journey = new Journey();
        journey.ImagesAfterPull = () => [journey.Pulled, journey.Pulled with { Id = Journey.OtherId }];

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    [Fact]
    public async Task ARowWhoseIdIsNotAFullDigestIsNotTaken()
    {
        var journey = new Journey();
        journey.Pulled = journey.Pulled with { Id = "sha256:abc" };
        journey.ImagesAfterPull = () => [journey.Pulled];

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    [Fact]
    public async Task AListThatWasReadBeforeThePullWasConfirmedIsNotCurrentAndNamesNoImage()
    {
        var journey = new Journey { ListAge = TimeSpan.FromMinutes(5) };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    [Fact]
    public async Task AFailedReadOfTheListLeavesNothingToIdentifyAndTheBannerOffersTheRefresh()
    {
        var journey = new Journey { ListReadSucceeds = false };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Equal(InventoryRefresh.Failed, result.PullRefresh);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Warning, shown.Severity);
        Assert.True(shown.OffersRefresh);
        Assert.Contains(T("OutcomeRefreshFailed"), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASessionThatEndedAfterThePullNeverGetsStepTwoAndNothingIsCreated()
    {
        var journey = new Journey();
        journey.OwnerReady = () => journey.Pulls == 0;

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.SessionChanged, result.Exit);
        Assert.Equal((0, 0, 0), (journey.Waits, journey.FormsShown, journey.Dispatches));
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Warning, shown.Severity);
        Assert.Equal(T("StarterLaunchOutcomeChangedTitle"), shown.Title);
    }

    // The session ended, or PodWin was closing and the person chose to keep it open, while the image was pulled. The window then
    // never read the list. The banner says that the session changed, and not that PodWin couldn't identify the image, which would
    // send the person to a list that they can't read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionThatEndedDuringThePullLeavesNoListAndTheBannerSaysSoAndNotThatTheImageCouldNotBeIdentified(
        bool ownerIsReadyAgain)
    {
        var journey = new Journey { ListNotRead = true };
        journey.OwnerReady = () => ownerIsReadyAgain || journey.Pulls == 0;

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.SessionChanged, result.Exit);
        Assert.Equal(InventoryRefresh.NotRun, result.PullRefresh);
        Assert.Equal((1, 0, 0, 0, 0), (journey.Pulls, journey.ListReads, journey.Waits, journey.FormsShown, journey.Dispatches));
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Warning, shown.Severity);
        Assert.Equal("Image pulled. No container was started, because the session or its image list changed", shown.Title);
        Assert.True(shown.OffersRefresh);
        Assert.Contains(T("OutcomeRefreshNeeded"), shown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("identify", shown.Title, StringComparison.Ordinal);
    }

    // The session is the first thing that the banner has to get right: when it has gone, it says so, also for an image that is not in
    // the list.
    [Fact]
    public async Task ASessionThatEndedAfterTheListWasReadIsNamedBeforeAnImageThatIsNotInTheList()
    {
        var journey = new Journey { ImagesAfterPull = () => [Journey.Listed("alpine:3", Journey.OtherId)] };
        journey.OwnerReady = () => journey.Pulls == 0;

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.SessionChanged, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    // A list that was never read because nothing could read it is not a list that was read and lacks the image: with the session still
    // there and a read that failed, the banner stays the one about the image.
    [Fact]
    public async Task AReadThatFailedWhileTheSessionIsStillThereIsAnImageThatCouldNotBeIdentifiedAndNotAChangedSession()
    {
        var journey = new Journey { ListReadSucceeds = false };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ImageNotIdentified, result.Exit);
        Assert.Equal(InventoryRefresh.Failed, result.PullRefresh);
    }

    [Theory]
    [InlineData("no-form")]
    [InlineData("not-available")]
    public async Task AWindowThatCannotMakeTheFormForTheImageEndsTheFlowWithoutAForm(string why)
    {
        var journey = new Journey { NoForm = why == "no-form", FormIsAvailable = why != "not-available" };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.SessionChanged, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    [Fact]
    public async Task LeavingThePageDuringThePullMakesStepTwoWaitUntilThePageIsBackAndNothingHappensMeanwhile()
    {
        var journey = new Journey { PageIsAway = new(TaskCreationOptions.RunContinuationsAsynchronously) };

        var running = journey.RunAsync();
        await WaitUntil(() => journey.Waits == 1);

        Assert.False(running.IsCompleted);
        Assert.Equal(StarterLaunchState.ReadingImage, journey.Flow.State);
        Assert.Equal((0, 0, 0), (journey.FormsShown, journey.RunReviews, journey.Dispatches));

        journey.PageIsAway.SetResult();
        var result = await running;

        Assert.Equal(StarterLaunchExit.Started, result.Exit);
        Assert.Equal((1, 1, 1), (journey.FormsShown, journey.RunReviews, journey.Dispatches));
    }

    [Fact]
    public async Task ASessionThatEndsWhileTheFlowWaitsForThePageNeverGetsStepTwo()
    {
        var journey = new Journey { PageIsAway = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var ended = false;
        journey.OwnerReady = () => !ended;

        var running = journey.RunAsync();
        await WaitUntil(() => journey.Waits == 1);
        ended = true;
        journey.PageIsAway.SetResult();
        var result = await running;

        Assert.Equal(StarterLaunchExit.SessionChanged, result.Exit);
        Assert.Equal((0, 0), (journey.FormsShown, journey.Dispatches));
    }

    [Fact]
    public async Task ClosingTheAppWhileTheFlowWaitsForThePageEndsItWithoutStepTwoAndWithoutACreate()
    {
        using var closing = new CancellationTokenSource();
        var journey = new Journey { PageIsAway = new(TaskCreationOptions.RunContinuationsAsynchronously) };

        var running = journey.RunAsync(closing.Token);
        await WaitUntil(() => journey.Waits == 1);
        await closing.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(StarterLaunchState.Done, journey.Flow.State);
        Assert.Equal((0, 0, 0), (journey.FormsShown, journey.RunReviews, journey.Dispatches));
    }

    [Fact]
    public async Task ClosingTheAppDuringThePullEndsTheFlowBeforeAnyForm()
    {
        using var closing = new CancellationTokenSource();
        var flow = new StarterLaunchFlow(new StarterLaunchPorts(
            () => true,
            async (_, confirmed, token) =>
            {
                confirmed();
                await closing.CancelAsync();
                token.ThrowIfCancellationRequested();
                return StarterPullResult.NotCompleted;
            },
            _ => throw new InvalidOperationException("The page must not be waited for."),
            _ => throw new InvalidOperationException("No form may be made."),
            (_, _) => throw new InvalidOperationException("No form may be shown."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run.")));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => flow.RunAsync(Item("nginx-alpine"), Target, closing.Token));

        Assert.Equal(StarterLaunchState.Done, flow.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeclinedFormOrReviewOfStepTwoStartsNothingAndTheBannerSaysTheImageIsPulled(bool declinesTheReview)
    {
        var journey = new Journey { AcceptForm = declinesTheReview, ConfirmRun = false };

        var result = await journey.RunAsync();

        Assert.Equal(declinesTheReview ? StarterLaunchExit.RunReviewDeclined : StarterLaunchExit.RunFormCanceled, result.Exit);
        Assert.Equal(declinesTheReview ? 1 : 0, journey.RunReviews);
        Assert.Equal(0, journey.Dispatches);
        Assert.Equal(1, journey.FormsShown);
        Assert.Null(journey.Form!.ConfirmedPlan);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Success, shown.Severity);
        Assert.Equal("Image pulled. No container was started", shown.Title);
        Assert.StartsWith(T("StarterLaunchOutcomeDeclinedMessage"), shown.Message, StringComparison.Ordinal);
        Assert.Contains(T("OutcomeRefreshed"), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeclinedReviewStillHasTheImageAndTheFlowRanThroughEveryStateUpToTheReview()
    {
        var journey = new Journey { ConfirmRun = false };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunReviewDeclined, result.Exit);
        Assert.Equal(
            [StarterLaunchState.ReviewPull, StarterLaunchState.Pulling, StarterLaunchState.ReadingImage, StarterLaunchState.RunForm,
                StarterLaunchState.ReviewRun, StarterLaunchState.Done],
            journey.States);
        Assert.Equal(Journey.PulledId, result.Image!.Id);
    }

    [Fact]
    public async Task ARunThatWasRefusedStartsNothingAndTheBannerIsAnErrorWithTheReason()
    {
        var journey = new Journey
        {
            RunResult = _ => new(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.PortRefused, null, null, null)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Equal("Image pulled. The container didn't start", shown.Title);
        Assert.StartsWith(
            T("StarterLaunchOutcomeReason", T("ContainerRunOutcomeRefusedTitle"), T("ContainerRunOutcomeRefusedPortMessage")),
            shown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunFailure.NameConflict, "ContainerRunOutcomeCreateNameConflictMessage")]
    [InlineData(OrdinaryContainerRunFailure.PortConflict, "ContainerRunOutcomeCreatePortConflictMessage")]
    [InlineData(OrdinaryContainerRunFailure.None, "ContainerRunOutcomeCreateFailedMessage")]
    public async Task AContainerThatCouldNotBeCreatedIsAnErrorThatSaysWhy(OrdinaryContainerRunFailure failure, string messageKey)
    {
        var journey = new Journey
        {
            RunResult = _ => new(OrdinaryContainerRunOutcome.CreateFailed, failure, null, null, null)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Contains(T(messageKey), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AContainerThatWasCreatedButCouldNotStartIsAnErrorAndSaysItWasLeftInPlace()
    {
        var journey = new Journey
        {
            RunResult = _ => new(OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.None, "c1", null, null)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Contains(T("ContainerRunOutcomeCreatedStartFailedMessage"), shown.Message, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunOutcomeContainerId", "c1"), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABusyRunFlowIsARefusalWithTheReasonThatAnotherOperationRuns()
    {
        var journey = new Journey
        {
            RunFlowAnswer = () => new(ContainerRunFlowStatus.Busy, null, null, ContainerRunPostRun.NotAttempted)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Contains(T("ContainerRunOutcomeRefusedOwnerBusyMessage"), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AContainerThatEndedRightAwayIsAWarningThatPointsToItsLogs()
    {
        var journey = new Journey
        {
            RunResult = _ => new(OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "c1", 1, null)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.ExitedQuickly, result.Exit);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Warning, shown.Severity);
        Assert.Equal("Image pulled. The container started and ended right away", shown.Title);
        Assert.StartsWith("Open its logs to see why. ", shown.Message, StringComparison.Ordinal);
        Assert.Contains(T("ContainerRunOutcomeExitedQuicklyCodeMessage", 1), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOutcomeThatNobodyKnowsIsAWarningThatSaysSo()
    {
        var journey = new Journey
        {
            RunResult = _ => new(OrdinaryContainerRunOutcome.Unknown, OrdinaryContainerRunFailure.SessionLost, null, null, null)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunUnknown, result.Exit);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Warning, shown.Severity);
        Assert.Equal(T("StarterLaunchOutcomeUnknownTitle"), shown.Title);
        Assert.Contains(T("ContainerRunOutcomeUnknownMessage"), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStartedContainerIsASuccessThatNamesTheImageAndTheContainerAndOffersTheLoopbackLinkOfTheWebPort()
    {
        var journey = new Journey();

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.Started, result.Exit);
        Assert.Equal(wholeJourney, journey.States);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Success, shown.Severity);
        Assert.Equal("Image pulled. nginx-web is running", shown.Title);
        Assert.Equal(T("OutcomeRefreshed"), shown.Message);
        Assert.Equal("http://127.0.0.1:8080/", result.Run!.Link!.Url!.AbsoluteUri);
        Assert.Equal(ContainerRunPostRun.Refreshed, result.Run.PostRun);
    }

    [Fact]
    public async Task AStarterWithoutAWebPageHasNoLinkEvenThoughItsPortIsPublishedOnLoopback()
    {
        var journey = new Journey("redis-7");

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.Started, result.Exit);
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 6379, 6379), Assert.Single(journey.Created!.Ports));
        Assert.Null(result.Run!.Link);
        Assert.Equal("Image pulled. redis-dev is running", Shown(Banner(result)).Title);
    }

    [Fact]
    public async Task ARunThatStartedButWhoseListCouldNotBeReadIsAWarningWithTheRefreshAndAnUnstartedRunStaysAnError()
    {
        var started = new Journey { ListReadAfterRunFails = true };
        var startedResult = await started.RunAsync();
        var failed = new Journey
        {
            ListReadAfterRunFails = true,
            RunResult = _ => new(OrdinaryContainerRunOutcome.CreatedStartFailed, OrdinaryContainerRunFailure.None, "c1", null, null)
        };
        var failedResult = await failed.RunAsync();

        Assert.Equal(StarterLaunchExit.Started, startedResult.Exit);
        var warning = Shown(Banner(startedResult));
        Assert.Equal(OutcomeSeverity.Warning, warning.Severity);
        Assert.True(warning.OffersRefresh);
        Assert.StartsWith("Image pulled. nginx-web is running. Inventory refresh failed.", warning.Title, StringComparison.Ordinal);
        Assert.Equal(StarterLaunchExit.RunNotStarted, failedResult.Exit);
        var error = Shown(Banner(failedResult));
        Assert.Equal(OutcomeSeverity.Error, error.Severity);
        Assert.True(error.OffersRefresh);
    }

    [Fact]
    public async Task ARunThatCreatedNothingKeepsTheListThatThePullLeft()
    {
        var journey = new Journey
        {
            ListReadAfterRunFails = true,
            RunResult = _ => new(OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.PortRefused, null, null, null)
        };

        var result = await journey.RunAsync();

        // The run changed nothing, so the one read that matters is the one after the pull, and it worked.
        Assert.Equal(InventoryRefresh.Succeeded, Banner(result).Refresh);
    }

    [Fact]
    public async Task TheRunUsesTheFullIdAndTheReferenceOfExactlyThePulledImage()
    {
        var journey = new Journey();

        var result = await journey.RunAsync();

        Assert.Equal(Journey.PulledId, result.Image!.Id);
        Assert.Equal(Journey.PulledId, journey.Form!.FullImageId);
        Assert.Equal(Journey.PulledId, journey.Created!.ImageId);
        Assert.Equal("nginx:alpine", journey.Created.ImageReference);
        Assert.Equal(journey.Form.FullImageId, journey.Created.ImageId);
    }

    [Fact]
    public async Task AnImageIdThatChangedBetweenTheReadAndTheCreateStartsNothingAndTheBannerIsAnError()
    {
        var journey = new Journey { ImagesAtCreate = () => [Journey.Listed("docker.io/library/nginx:alpine", Journey.OtherId)] };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        Assert.Equal(1, journey.RunReviews);
        Assert.Equal(0, journey.Dispatches);
        Assert.Equal(OrdinaryContainerRunOutcome.ImageChanged, result.Run!.Result!.Outcome);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Contains(T("ContainerRunOutcomeImageChangedMessage"), shown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnImageThatWasRemovedBetweenTheReadAndTheCreateStartsNothing()
    {
        var journey = new Journey { ImagesAtCreate = () => [] };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        Assert.Equal(0, journey.Dispatches);
    }

    [Fact]
    public async Task TheRuntimeIsNeverAskedToCreateAnythingBeforeTheSecondConfirmationInAnyExitThatComesBeforeIt()
    {
        var scripts = new (string Name, Action<Journey> Script)[]
        {
            ("pull review declined", j => j.ConfirmPull = false),
            ("pull failed", j => j.PullSucceeds = false),
            ("image not in the list", j => j.ImagesAfterPull = () => []),
            ("list read failed", j => j.ListReadSucceeds = false),
            ("list never read", j => j.ListNotRead = true),
            ("session ended", j => j.OwnerReady = () => j.Pulls == 0),
            ("no form", j => j.NoForm = true),
            ("form canceled", j => j.AcceptForm = false),
            ("review declined", j => j.ConfirmRun = false),
            ("run never began", j => j.RunFlowAnswer = () => new(ContainerRunFlowStatus.Completed,
                new(OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, null, null, null),
                null, ContainerRunPostRun.NotAttempted))
        };

        foreach (var (name, script) in scripts)
        {
            var journey = new Journey();
            script(journey);

            var result = await journey.RunAsync();

            Assert.True(result.Exit != StarterLaunchExit.Started, name);
            Assert.True(journey.Dispatches == 0, $"{name}: the runtime was asked to create something.");
            Assert.True(journey.Created is null, name);
            Assert.True(journey.Form?.ConfirmedPlan is null, $"{name}: a plan was confirmed.");
        }
    }

    // The run flow only dispatches after its review was confirmed. The flow does not rely on that: a dispatch that no confirmation
    // preceded is refused by the flow itself, before it reaches the runtime, and a dispatch after a declined review as well.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADispatchThatNoConfirmedReviewPrecededIsRefusedByTheFlowBeforeItReachesTheRuntime(bool afterADeclinedReview)
    {
        InvalidOperationException? refused = null;
        var journey = new Journey
        {
            ConfirmRun = false,
            RunHook = async host =>
            {
                var plan = new OrdinaryContainerRunPlan(Target, "nginx:alpine", Journey.PulledId, "nginx-web", ImmutableArray<string>.Empty, null);
                if (afterADeclinedReview)
                    Assert.False(await host.Confirm(ContainerRunConsentText.Review(LocalizationTests.English, plan, afterPull: true), default));
                refused = await Assert.ThrowsAsync<InvalidOperationException>(() => host.Run(plan, plan, Target, default));
            }
        };

        await journey.RunAsync();

        Assert.NotNull(refused);
        Assert.Equal(0, journey.Dispatches);
        Assert.Null(journey.Created);
    }

    [Fact]
    public async Task WhenTheSecondReviewOpensNothingHasBeenDispatchedAndItIsTheReviewOfThePlanOfTheForm()
    {
        var journey = new Journey();

        await journey.RunAsync();

        Assert.Equal(0, journey.DispatchesAtRunReview);
        Assert.Equal(
            StarterLaunchText.WithStep(LocalizationTests.English, 2, T("ContainerRunConsentTitle", journey.Created!.Name)),
            journey.RunReview!.Title);
        Assert.Equal(ContainerRunConsentText.Review(LocalizationTests.English, journey.Created!, afterPull: true), journey.RunReview);
    }

    [Fact]
    public async Task TheFlowVisitsEachStateInOrderAndTheFormOpensInTheRunFormState()
    {
        var journey = new Journey();

        await journey.RunAsync();

        Assert.Equal(wholeJourney, journey.States);
        Assert.Equal(StarterLaunchState.RunForm, journey.StateWhenTheFormOpened);
        Assert.Equal(StarterLaunchState.Done, journey.Flow.State);
    }

    [Fact]
    public async Task ANameThatTheListOfContainersAlreadyHasGetsANumberInTheFormAndInTheRun()
    {
        var journey = new Journey
        {
            ContainersAfterPull = [new("id1", "nginx-web", "nginx:alpine", "running", "Up", "")]
        };

        var result = await journey.RunAsync();

        Assert.Equal("nginx-web-2", journey.Form!.Name);
        Assert.Equal("nginx-web-2", journey.Created!.Name);
        Assert.Equal("Image pulled. nginx-web-2 is running", Shown(Banner(result)).Title);
    }

    [Fact]
    public async Task APortInUseIsMovedToTheNextFreeOneAndTheFormSaysSoAndTheLinkFollowsIt()
    {
        var journey = new Journey("nginx-alpine", 8080);

        var result = await journey.RunAsync();

        Assert.Equal(8081, journey.Form!.HostPort);
        Assert.Equal(T("ContainerRunPortMovedInUse", 8080, 8081), journey.Form.HostPortNote);
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8081, 80), Assert.Single(journey.Created!.Ports));
        Assert.Equal("http://127.0.0.1:8081/", result.Run!.Link!.Url!.AbsoluteUri);
    }

    [Fact]
    public async Task WhenTwentyPortsAboveTheSuggestionAreInUseTheFormKeepsTheSuggestionKeepsReviewOffAndNothingIsCreated()
    {
        var journey = new Journey("nginx-alpine", [.. Enumerable.Range(8080, 21)]);

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunFormCanceled, result.Exit);
        Assert.Equal(8080, journey.Form!.HostPort);
        Assert.False(journey.ReviewWasOnWhenTheFormOpened);
        Assert.NotEqual("", journey.HintWhenTheFormOpened);
        Assert.Equal(0, journey.Dispatches);
    }

    [Fact]
    public async Task ALicenseThatIsNotAcceptedAndAPasswordThatIsMissingKeepReviewOffAndEachNamesItsField()
    {
        var journey = new Journey("mssql-server-2022") { AcceptForm = true };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunFormCanceled, result.Exit);
        Assert.False(journey.ReviewWasOnWhenTheFormOpened);
        var license = journey.Form!.EnvironmentValues.Single(row => row.HasLicense);
        var password = journey.Form.EnvironmentValues.Single(row => row.Name == "MSSQL_SA_PASSWORD");
        Assert.Equal(T("ContainerRunErrorEnvironmentLicenseNotAccepted", "SQL Server 2022 (Linux)"), license.LicenseMessage);
        Assert.Equal(T("ContainerRunErrorEnvironmentValueRequired", "MSSQL_SA_PASSWORD"), password.ValueMessage);
        Assert.Contains(T("ContainerRunErrorEnvironmentLicenseNotAccepted", "SQL Server 2022 (Linux)"), journey.HintWhenTheFormOpened, StringComparison.Ordinal);
        Assert.Equal(0, journey.Dispatches);
        Assert.Equal(0, journey.RunReviews);
    }

    [Fact]
    public async Task ARequiredPasswordTheStarterLeavesEmptyIsNeverMadeUpAndTheRunIsOnlyReviewedOnceThePersonTypedIt()
    {
        var typed = "typed-by-the-person";
        var journey = new Journey("postgres-17")
        {
            Fill = form => form.EnvironmentValues.Single(row => row.Name == "POSTGRES_PASSWORD").Value = typed
        };

        var result = await journey.RunAsync();

        Assert.False(journey.ReviewWasOnWhenTheFormOpened);
        Assert.Equal(StarterLaunchExit.Started, result.Exit);
        Assert.Equal(typed, journey.Created!.Environment.Single(value => value.Name == "POSTGRES_PASSWORD").Value.Reveal());
        Assert.DoesNotContain(typed, string.Join('\n', journey.RunReview!.Fields.Select(field => field.Value)), StringComparison.Ordinal);
        Assert.Null(result.Run!.Link);
    }

    [Fact]
    public async Task APersonWhoAcceptsTheLicenseAndTypesThePasswordGetsAReviewThatSaysTheLicenseWasAccepted()
    {
        var journey = new Journey("mssql-server-2022")
        {
            Fill = form =>
            {
                form.EnvironmentValues.Single(row => row.Name == "MSSQL_SA_PASSWORD").Value = "typed";
                form.EnvironmentValues.Single(row => row.HasLicense).LicenseAccepted = true;
            }
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.Started, result.Exit);
        Assert.Equal("Y", journey.Created!.Environment.Single(value => value.Name == "ACCEPT_EULA").Value.Reveal());
        Assert.Contains(
            journey.RunReview!.Fields,
            field => field.Value.Contains("SQL Server 2022 (Linux)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFormThatCannotTakeTheValuesOfTheStarterEndsInARefusalThatSaysWhyAndShowsNoForm()
    {
        var item = Item("nginx-alpine");
        var tooMany = Enumerable.Range(0, OrdinaryContainerRunPlan.MaximumPorts + 1)
            .Select(index => new StarterPortPreset(80 + index, 8080 + index, "tcp", "web"))
            .ToImmutableArray();
        var journey = new Journey();
        var flow = new StarterLaunchFlow(new StarterLaunchPorts(
            () => true,
            (request, confirmed, _) =>
            {
                confirmed();
                var inventory = new Inventory([], [journey.Pulled], journey.Clock.GetUtcNow());
                return Task.FromResult(new StarterPullResult(StarterPullStatus.Pulled, inventory, InventoryRefresh.Succeeded));
            },
            _ => Task.CompletedTask,
            image => new ContainerRunViewModel(LocalizationTests.English, image, Target, Capabilities()),
            (_, _) => throw new InvalidOperationException("No form may be shown."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run.")), journey.Clock);

        var result = await flow.RunAsync(item with { RunPreset = item.RunPreset with { Ports = tooMany } }, Target, default);

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        Assert.Equal(T("ContainerRunApplyTooMany"), result.Problem);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Equal("Image pulled. The container didn't start", shown.Title);
        Assert.StartsWith(T("ContainerRunApplyTooMany"), shown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("alpine-latest")]
    [InlineData("dotnet-sdk-10")]
    [InlineData("dotnet-runtime-10")]
    public async Task AStarterThatDoesNotKeepRunningNeverStartsAFlowAndNothingIsPulled(string id)
    {
        var item = Shipped().Single(candidate => candidate.Id == id);
        Assert.NotEqual(StarterLaunchKind.Service, item.LaunchKind);
        var journey = new Journey();

        await Assert.ThrowsAsync<ArgumentException>(() => journey.Flow.RunAsync(item, Target, default));

        Assert.Equal((0, 0, 0), (journey.PullReviews, journey.Pulls, journey.Dispatches));
        Assert.Equal(StarterLaunchState.Idle, journey.Flow.State);
    }

    [Fact]
    public async Task AFlowRunsOnce()
    {
        var journey = new Journey { ConfirmPull = false };
        await journey.RunAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => journey.RunAsync());

        Assert.Equal(1, journey.PullReviews);
    }

    // A run that never began, because another operation was running or PodWin was closing, is not a review that the person declined: the
    // banner is the error that no container was started, with the reason that the run gave, and not the green one of a declined step.
    [Fact]
    public async Task ARunThatNeverBeganIsAnErrorWithTheReasonAndNotADeclinedReview()
    {
        var journey = new Journey
        {
            RunFlowAnswer = () => new(ContainerRunFlowStatus.Completed,
                new(OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, null, null, null),
                null, ContainerRunPostRun.NotAttempted)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunNotStarted, result.Exit);
        Assert.Equal(0, journey.Dispatches);
        var shown = Shown(Banner(result));
        Assert.Equal(OutcomeSeverity.Error, shown.Severity);
        Assert.Equal("Image pulled. The container didn't start", shown.Title);
        Assert.StartsWith(
            T("StarterLaunchOutcomeReason", T("ContainerRunOutcomeNotStartedTitle"), T("ContainerRunOutcomeNotStartedMessage")),
            shown.Message, StringComparison.Ordinal);
        Assert.Contains(T("OutcomeRefreshed"), shown.Message, StringComparison.Ordinal);
    }

    // The person's own Cancel is the only way to a declined review, in the form and in the review.
    [Fact]
    public async Task OnlyAConsentThatThePersonCanceledIsADeclinedReview()
    {
        var journey = new Journey
        {
            RunFlowAnswer = () => new(ContainerRunFlowStatus.ConsentCanceled, null, null, ContainerRunPostRun.NotAttempted)
        };

        var result = await journey.RunAsync();

        Assert.Equal(StarterLaunchExit.RunReviewDeclined, result.Exit);
        Assert.Equal(OutcomeSeverity.Success, Shown(Banner(result)).Severity);
    }

    [Fact]
    public async Task EveryBannerNamesBothFactsInItsTitleAndNeverEndsInAFullStop()
    {
        var starts = new (StarterLaunchExit Exit, Action<Journey> Script)[]
        {
            (StarterLaunchExit.ImageNotIdentified, j => j.ImagesAfterPull = () => []),
            (StarterLaunchExit.SessionChanged, j => j.OwnerReady = () => j.Pulls == 0),
            (StarterLaunchExit.SessionChanged, j => j.ListNotRead = true),
            (StarterLaunchExit.RunFormCanceled, j => j.AcceptForm = false),
            (StarterLaunchExit.RunReviewDeclined, j => j.ConfirmRun = false),
            (StarterLaunchExit.RunNotStarted, j => j.RunResult = _ => new(OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.None, null, null, null)),
            (StarterLaunchExit.RunNotStarted, j => j.RunFlowAnswer = () => new(ContainerRunFlowStatus.Completed,
                new(OrdinaryContainerRunOutcome.NotStarted, OrdinaryContainerRunFailure.None, null, null, null),
                null, ContainerRunPostRun.NotAttempted)),
            (StarterLaunchExit.RunUnknown, j => j.RunResult = _ => new(OrdinaryContainerRunOutcome.Unknown, OrdinaryContainerRunFailure.SessionLost, null, null, null)),
            (StarterLaunchExit.ExitedQuickly, j => j.RunResult = _ => new(OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "c1", null, null)),
            (StarterLaunchExit.Started, _ => { })
        };

        foreach (var (exit, script) in starts)
        {
            var journey = new Journey();
            script(journey);

            var result = await journey.RunAsync();

            Assert.Equal(exit, result.Exit);
            var title = Banner(result).Report.Title;
            Assert.StartsWith("Image pulled.", title, StringComparison.Ordinal);
            Assert.False(title.EndsWith('.'), title);
        }
    }

    private static ImmutableArray<StarterImageItem> Shipped() => ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items;

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
            await Task.Delay(5, limit.Token);
    }
}
