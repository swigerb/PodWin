using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageTagFlowTests
{
    private static readonly string sourceId = "sha256:" + new string('a', 64);
    private static readonly string otherId = "sha256:" + new string('b', 64);
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static Dictionary<string, string> Strings(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);

    private static ImageSummary Image(string id, string repository, string tag) => new(id, repository, tag, "size");

    private static Inventory Listing(params ImageSummary[] images) => new([], images, DateTimeOffset.UtcNow);

    private static ImageTagViewModel Model(
        Inventory inventory, string typed = "", bool available = true, StepGuard? guard = null) =>
        new(LocalizationTests.English, inventory, Image(sourceId, "example/web", "stable"), session, available, "",
            guard ?? StepGuard.Off())
        {
            TargetReference = typed
        };

    private static Inventory WithOtherImage() => Listing(
        Image(sourceId, "example/web", "stable"),
        Image(otherId, "example/web", "release"),
        Image(otherId, "example/api", "v1"));

    [Fact]
    public void TheHolderOfANameIsAnotherImageAndNeverTheImageThatGetsIt()
    {
        var inventory = WithOtherImage();

        Assert.Equal(otherId, ImageTagHolder.Of(inventory, sourceId, "example/web:release")!.Id);
        // The same image already has the name: nothing holds it from another image.
        Assert.Null(ImageTagHolder.Of(inventory, otherId, "example/web:release"));
        Assert.Null(ImageTagHolder.Of(inventory, sourceId, "example/web:local"));
        // The name is compared whole, as the list shows it.
        Assert.Null(ImageTagHolder.Of(inventory, sourceId, "example/web:releas"));
    }

    [Fact]
    public void TheOtherNameOfAHolderIsItsFirstOtherReferenceOrNothing()
    {
        var inventory = Listing(
            Image(otherId, "example/web", "release"), Image(otherId, "example/db", "v3"), Image(otherId, "example/api", "v1"),
            Image(sourceId, "example/web", "stable"));
        var holder = Image(otherId, "example/web", "release");

        Assert.Equal("example/api:v1", ImageTagHolder.OtherNameOf(inventory, holder, "example/web:release"));
        Assert.Null(ImageTagHolder.OtherNameOf(
            Listing(Image(otherId, "example/web", "release")), holder, "example/web:release"));
    }

    [Fact]
    public void ANameThatAnotherImageHasIsRefusedBesideTheFieldWithThatImagesNameAndShortId()
    {
        var model = Model(WithOtherImage(), " example/web:release ");

        Assert.False(model.TryReview());

        Assert.Equal(ImageTagStep.Edit, model.Step);
        Assert.True(model.HasError);
        Assert.Contains("example/web:release", model.Error, StringComparison.Ordinal);
        Assert.Contains("example/api:v1", model.Error, StringComparison.Ordinal);
        Assert.Contains(otherId[7..19], model.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(otherId, model.Error, StringComparison.Ordinal);
        Assert.False(model.CanConfirm);
    }

    [Fact]
    public void AHolderThatHasOnlyThatNameIsNamedByItsShortIdAlone()
    {
        var model = Model(
            Listing(Image(sourceId, "example/web", "stable"), Image(otherId, "example/web", "release")), "example/web:release");

        Assert.False(model.TryReview());

        Assert.Contains(otherId[7..19], model.Error, StringComparison.Ordinal);
        Assert.Contains("different image", model.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void AValidNameMovesToTheReviewThatNamesTheExactImageNameAndSessionAndBackKeepsWhatWasTyped()
    {
        var model = Model(Listing(Image(sourceId, "example/web", "stable")), "  example/web:local ");

        Assert.True(model.TryReview());

        Assert.Equal(ImageTagStep.Review, model.Step);
        Assert.Equal("", model.Error);
        Assert.True(model.CanConfirm);
        Assert.False(model.CanReview);
        // The full ID and the name without the spaces around it: what the person confirms is what is sent.
        Assert.StartsWith("Add example/web:local to image " + sourceId + " in session PodWin?", model.ReviewMessage, StringComparison.Ordinal);

        model.Back();

        Assert.Equal(ImageTagStep.Edit, model.Step);
        Assert.Equal("  example/web:local ", model.TargetReference);
        Assert.True(model.CanReview);
        Assert.False(model.CanConfirm);
    }

    [Theory]
    [InlineData("example/web")]
    [InlineData("EXAMPLE/web:bad")]
    [InlineData("example/web:tag@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void ANameThatCannotBeATagIsRefusedBesideTheFieldAndTheDialogStaysInTheEditStep(string name)
    {
        var model = Model(Listing(Image(sourceId, "example/web", "stable")), name);

        Assert.False(model.TryReview());

        Assert.Equal(ImageTagStep.Edit, model.Step);
        Assert.Equal(LocalizationTests.English.GetString("ImageTagInvalidReference"), model.Error);
    }

    [Fact]
    public void TypingAgainRemovesTheErrorBesideTheField()
    {
        var model = Model(WithOtherImage(), "example/web:release");
        Assert.False(model.TryReview());
        Assert.True(model.HasError);

        model.TargetReference = "example/web:release2";

        Assert.False(model.HasError);
        Assert.Equal("", model.Error);
    }

    [Fact]
    public void WithTaggingUnavailableNothingMovesAndNothingIsChecked()
    {
        var model = Model(Listing(Image(sourceId, "example/web", "stable")), "example/web:local", available: false);

        Assert.False(model.CanReview);
        Assert.False(model.TryReview());
        Assert.Equal(ImageTagStep.Edit, model.Step);
        Assert.Equal("", model.Error);
    }

    // The list shows nginx:latest on another image. Docker reads each of these spellings as that one name, and it would move the
    // tag from the other image without a word. So each of them is held by that image, and the list that shows the long spelling
    // holds the short name just the same.
    [Theory]
    [InlineData("nginx:latest")]
    [InlineData("library/nginx:latest")]
    [InlineData("docker.io/nginx:latest")]
    [InlineData("docker.io/library/nginx:latest")]
    [InlineData("index.docker.io/nginx:latest")]
    [InlineData("index.docker.io/library/nginx:latest")]
    public void EverySpellingOfANameThatAnotherImageHasIsHeldByThatImageWhicheverWayTheListWritesIt(string typed)
    {
        foreach (var listedRepository in new[] { "nginx", "docker.io/library/nginx", "index.docker.io/library/nginx" })
        {
            var inventory = Listing(
                Image(sourceId, "example/web", "stable"), Image(otherId, listedRepository, "latest"), Image(otherId, "example/api", "v1"));

            var holder = ImageTagHolder.Of(inventory, sourceId, typed);

            Assert.Equal(otherId, holder!.Id);
            Assert.Equal("example/api:v1", ImageTagHolder.OtherNameOf(inventory, holder, typed));
            var error = Assert.Throws<ArgumentException>(() => ImageMutationPlanner.CreateTagPlan(inventory, sourceId, typed));
            Assert.Equal("targetReference", error.ParamName);
        }
    }

    [Theory]
    [InlineData("quay.io/nginx:latest")]
    [InlineData("quay.io/library/nginx:latest")]
    [InlineData("registry-1.docker.io/library/nginx:latest")]
    [InlineData("localhost/nginx:latest")]
    [InlineData("example/nginx:latest")]
    [InlineData("nginx:stable")]
    public void ANameOnAnotherRegistryWithTheSamePathOrWithAnotherTagIsNotTheNameThatAnotherImageHas(string typed)
    {
        var inventory = Listing(Image(sourceId, "example/web", "stable"), Image(otherId, "nginx", "latest"));

        Assert.Null(ImageTagHolder.Of(inventory, sourceId, typed));
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, sourceId, typed);
        Assert.Equal(typed, plan.TargetReference);
        Assert.True(Model(inventory, typed).TryReview());
    }

    [Theory]
    [InlineData("docker.io/library/nginx:latest")]
    [InlineData("library/nginx:latest")]
    public void ANameThatTheImageHasItselfIsNeverHeldByItself(string typed)
    {
        var inventory = Listing(Image(sourceId, "nginx", "latest"), Image(otherId, "example/api", "v1"));

        Assert.Null(ImageTagHolder.Of(inventory, sourceId, typed));
        Assert.Equal("nginx:latest", ImageMutationPlanner.CreateTagPlan(inventory, sourceId, typed).TargetReference);
    }

    [Fact]
    public void AnImageWithoutANameHoldsNoNameAndIsNotAnOtherNameOfAHolder()
    {
        var inventory = Listing(
            Image(sourceId, "example/web", "stable"), Image(otherId, "<none>", "<none>"), Image(otherId, "nginx", "latest"));
        var holder = ImageTagHolder.Of(inventory, sourceId, "docker.io/library/nginx:latest")!;

        Assert.Equal(otherId, holder.Id);
        Assert.Null(ImageTagHolder.OtherNameOf(inventory, holder, "nginx:latest"));
        Assert.Null(ImageTagHolder.Of(inventory, sourceId, "example/other:1"));
    }

    // docker.io/localhost/app:1 would be sent as localhost/app:1, which is a name on another registry.
    [Fact]
    public void ADockerHubNameThatTheListWouldShowAsAnotherRegistryIsRefusedBesideTheFieldAndNeverSent()
    {
        var inventory = Listing(Image(sourceId, "example/web", "stable"));
        var model = Model(inventory, "docker.io/localhost/app:1");

        Assert.False(model.TryReview());

        Assert.Equal(LocalizationTests.English.GetString("ImageTagInvalidReference"), model.Error);
        Assert.Equal(ImageTagStep.Edit, model.Step);
        var error = Assert.Throws<ArgumentException>(
            () => ImageMutationPlanner.CreateTagPlan(inventory, sourceId, "docker.io/localhost/app:1"));
        Assert.Equal("targetReference", error.ParamName);
    }

    [Fact]
    public void ANameThatAnotherImageHasIsRefusedBesideTheFieldWithTheNameThatTheListShowsWhateverWasTyped()
    {
        var model = Model(
            Listing(Image(sourceId, "example/web", "stable"), Image(otherId, "nginx", "latest")),
            "docker.io/library/nginx:latest");

        Assert.False(model.TryReview());

        Assert.Equal(ImageTagStep.Edit, model.Step);
        Assert.Equal(
            string.Format(System.Globalization.CultureInfo.CurrentCulture,
                LocalizationTests.English.GetString("ImageTagHeldByAnotherUnnamed"), "nginx:latest", otherId[7..19]),
            model.Error);
    }

    [Fact]
    public void TheReviewNamesTheNameTheWayWslcListsItAndSaysSoInOneLineOnlyWhenTheTypedNameWasLonger()
    {
        var model = Model(Listing(Image(sourceId, "example/web", "stable")), "  docker.io/library/nginx:mine ");
        Assert.Equal("", model.ListedNote);

        Assert.True(model.TryReview());

        Assert.Equal("nginx:mine", model.Reference);
        Assert.StartsWith("Add nginx:mine to image " + sourceId + " in session PodWin?", model.ReviewMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("docker.io", model.ReviewMessage, StringComparison.Ordinal);
        Assert.Equal("WSLc lists this name as nginx:mine.", model.ListedNote);

        // A name that is written the way the list shows it, with spaces around it or not, needs no note.
        model.Back();
        model.TargetReference = " nginx:mine ";
        Assert.True(model.TryReview());
        Assert.Equal("", model.ListedNote);
        Assert.StartsWith("Add nginx:mine to image", model.ReviewMessage, StringComparison.Ordinal);
    }

    // The dialog shows these without asking again, so each change of the name or the step must tell about them. A review text
    // that was not told about stays as it was when the dialog opened, with no name in it.
    [Fact]
    public void TheReviewTheNameAndTheNoteAreRaisedWhenTheNameAndTheStepChange()
    {
        var model = Model(Listing(Image(sourceId, "example/web", "stable")));
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.TargetReference = "docker.io/library/nginx:mine";
        string[] ofTheName =
            [nameof(ImageTagViewModel.Reference), nameof(ImageTagViewModel.ReviewMessage), nameof(ImageTagViewModel.ListedNote)];
        Assert.All(ofTheName, name => Assert.Contains(name, changed));

        // The review and its note depend on the step as well: they are empty or not, and the name in them was typed before.
        string[] ofTheStep = [nameof(ImageTagViewModel.ReviewMessage), nameof(ImageTagViewModel.ListedNote)];
        changed.Clear();
        Assert.True(model.TryReview());
        Assert.All(ofTheStep, name => Assert.Contains(name, changed));
        Assert.Contains(nameof(ImageTagViewModel.PrimaryIsDefault), changed);
        Assert.Contains(nameof(ImageTagViewModel.CanPrimary), changed);

        changed.Clear();
        model.Back();
        Assert.All(ofTheStep, name => Assert.Contains(name, changed));
    }

    // Enter in the name step reviews the name, and in the consent Cancel is the default. A name that is typed is never lost to
    // an Enter that closes the dialog.
    [Fact]
    public void EnterReviewsTheNameInTheFirstStepAndCancelIsTheDefaultInTheConsentAndWhenNothingCanBeReviewed()
    {
        var model = Model(Listing(Image(sourceId, "example/web", "stable")));
        Assert.True(model.PrimaryIsDefault);
        // Nothing typed yet: Enter has nothing to review, and it does not close the dialog.
        Assert.False(model.EnterReviews(isRepeat: false));

        model.TargetReference = "example/web:local";
        Assert.True(model.EnterReviews(isRepeat: false));
        // A held key repeats, and a repeat is not another press.
        Assert.False(model.EnterReviews(isRepeat: true));

        Assert.True(model.TryReview());
        Assert.False(model.PrimaryIsDefault);
        Assert.False(model.EnterReviews(isRepeat: false));

        var unavailable = Model(Listing(Image(sourceId, "example/web", "stable")), "example/web:local", available: false);
        Assert.False(unavailable.PrimaryIsDefault);
        Assert.False(unavailable.EnterReviews(isRepeat: false));
    }

    // The first button of the consent is in the place of the button that opened it, so a second click of a double click must not
    // find it on. It turns on when the double-click time of Windows has passed, and the focus is on Cancel meanwhile.
    [Fact]
    public void TheButtonThatAddsTheTagStaysOffForTheDoubleClickTimeAfterEachChangeOfStep()
    {
        var clock = new ManualClock();
        var model = Model(
            Listing(Image(sourceId, "example/web", "stable")), "example/web:local",
            guard: new StepGuard(clock, TimeSpan.FromMilliseconds(500)));
        // Opening the dialog is no change of step, and the first button is on as soon as a name is typed.
        Assert.True(model.CanPrimary);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.True(model.TryReview());

        Assert.True(model.CanConfirm);
        Assert.False(model.CanPrimary);
        Assert.Equal(TimeSpan.FromMilliseconds(500), model.PrimaryHoldRemaining);
        clock.Advance(TimeSpan.FromMilliseconds(499));
        Assert.False(model.CanPrimary);
        Assert.Equal(TimeSpan.FromMilliseconds(1), model.PrimaryHoldRemaining);

        changed.Clear();
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(model.CanPrimary);
        Assert.Equal(TimeSpan.Zero, model.PrimaryHoldRemaining);
        // The dialog is told when the hold ran out, so its button turns on without another change.
        model.PrimaryHoldEnded();
        Assert.Contains(nameof(ImageTagViewModel.CanPrimary), changed);

        // Back is a change of step too: Review tag… is off for a moment, and Enter in the name box waits with it.
        model.Back();
        Assert.False(model.CanPrimary);
        Assert.False(model.EnterReviews(isRepeat: false));
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.True(model.CanPrimary);
        Assert.True(model.EnterReviews(isRepeat: false));
    }

    // A name that cannot be reviewed leaves the step as it is, so the hold does not begin again for it.
    [Fact]
    public void ANameThatIsRefusedDoesNotChangeTheStepAndStartsNoHold()
    {
        var clock = new ManualClock();
        var model = Model(
            WithOtherImage(), "example/web:release", guard: new StepGuard(clock, TimeSpan.FromMilliseconds(500)));

        Assert.False(model.TryReview());

        Assert.True(model.CanPrimary);
        Assert.Equal(TimeSpan.Zero, model.PrimaryHoldRemaining);
    }

    [Fact]
    public void TheHoldIsAtMostASecondWhateverTheDoubleClickTimeIs()
    {
        var clock = new ManualClock();
        Assert.Equal(TimeSpan.FromMilliseconds(500), StepGuard.ForDoubleClickTime(clock, 500).Hold);
        Assert.Equal(TimeSpan.FromMilliseconds(200), StepGuard.ForDoubleClickTime(clock, 200).Hold);
        Assert.Equal(TimeSpan.FromSeconds(1), StepGuard.ForDoubleClickTime(clock, 5000).Hold);
        Assert.Equal(TimeSpan.Zero, StepGuard.ForDoubleClickTime(clock, 0).Hold);
        Assert.Equal(TimeSpan.FromSeconds(1), new StepGuard(clock, TimeSpan.FromMinutes(1)).Hold);
        Assert.Equal(TimeSpan.Zero, new StepGuard(clock, TimeSpan.FromSeconds(-1)).Hold);
        // Without a step that changed there is nothing to hold, and starting again begins the hold again.
        var guard = new StepGuard(clock, TimeSpan.FromMilliseconds(500));
        Assert.False(guard.IsHolding);
        guard.Start();
        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.True(guard.IsHolding);
        guard.Start();
        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.True(guard.IsHolding);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(guard.IsHolding);
    }

    private sealed class ScriptedPort(Func<int, Inventory> reads) : IImageMutationPort
    {
        public List<string> Calls { get; } = [];
        public List<(string ImageId, string Reference)> Tags { get; } = [];
        public Exception? ReadFailure { get; init; }

        public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add("read");
            if (ReadFailure is not null)
                throw ReadFailure;
            return Task.FromResult(reads(Calls.Count(call => call == "read") - 1));
        }

        public Task<ImageMutationPortResult> RemoveImageAsync(string exactImageId, bool force, CancellationToken cancellationToken) =>
            throw new Xunit.Sdk.XunitException("Adding a tag never removes an image.");

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId, string targetReference, CancellationToken cancellationToken)
        {
            Calls.Add("tag");
            Tags.Add((exactImageId, targetReference));
            return Task.FromResult(new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }
    }

    [Fact]
    public async Task TheListIsReadRightBeforeTheChangeAndTheTagGoesOutOnceWithTheReviewedNames()
    {
        var before = Listing(Image(sourceId, "example/web", "stable"));
        var after = Listing(Image(sourceId, "example/web", "stable"), Image(sourceId, "example/web", "local"));
        // The reads: the one of the flow, the two of the service before it sends, and the one that proves the result.
        var port = new ScriptedPort(index => index < 3 ? before : after);

        var run = await ImageTagFlow.RunAsync(port, sourceId, "example/web:local", CancellationToken.None);

        Assert.True(run.Result.IsSuccess);
        Assert.Equal(["read", "read", "read", "tag", "read"], port.Calls);
        Assert.Equal([(sourceId, "example/web:local")], port.Tags);
    }

    [Fact]
    public async Task ANameThatAnotherImageGotAfterTheDialogOpenedIsRefusedFromTheListReadRightBeforeAndNothingIsSent()
    {
        var port = new ScriptedPort(_ => WithOtherImage());

        var run = await ImageTagFlow.RunAsync(port, sourceId, "example/web:release", CancellationToken.None);

        Assert.Equal(["read"], port.Calls);
        Assert.Empty(port.Tags);
        Assert.Equal(nameof(ImageTagExecutionOutcome.HeldByAnotherImage), run.Result.Items.Single().ErrorCode);
        Assert.Equal((otherId, "example/api:v1"), (run.Holder!.ImageId, run.Holder.OtherName));
        var report = Model(Listing(Image(sourceId, "example/web", "stable")), "example/web:release").Report(run);
        Assert.Equal((OperationResult.Failed, true), (report.Result, report.NothingChanged));
        Assert.Contains(otherId[7..19], report.Detail, StringComparison.Ordinal);
        Assert.Contains("example/api:v1", report.Detail, StringComparison.Ordinal);
        Assert.Contains(LocalizationTests.English.GetString("OutcomeNothingChanged"), report.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedReadStopsBeforeAnythingIsSentAndSaysNothingWasStarted()
    {
        var port = new ScriptedPort(_ => WithOtherImage()) { ReadFailure = new IOException("private runtime detail") };

        var run = await ImageTagFlow.RunAsync(port, sourceId, "example/web:local", CancellationToken.None);

        Assert.Equal(["read"], port.Calls);
        Assert.Equal(nameof(ImageTagExecutionOutcome.NotStarted), run.Result.Items.Single().ErrorCode);
        Assert.Empty(port.Tags);
    }

    [Fact]
    public async Task AnImageThatLeftTheListStopsTheTagAsAChangedList()
    {
        var port = new ScriptedPort(_ => Listing(Image(otherId, "example/api", "v1")));

        var run = await ImageTagFlow.RunAsync(port, sourceId, "example/web:local", CancellationToken.None);

        Assert.Equal(nameof(ImageTagExecutionOutcome.TagPlanStale), run.Result.Items.Single().ErrorCode);
        Assert.Empty(port.Tags);
    }

    [Fact]
    public async Task AListThatChangesBetweenThePlanAndTheSendStopsTheTagBeforeItIsSent()
    {
        var first = Listing(Image(sourceId, "example/web", "stable"));
        var changed = Listing(Image(sourceId, "example/web", "stable"), Image(otherId, "example/api", "v1"));
        var port = new ScriptedPort(index => index == 0 ? first : changed);

        var run = await ImageTagFlow.RunAsync(port, sourceId, "example/web:local", CancellationToken.None);

        Assert.Equal(["read", "read"], port.Calls);
        Assert.Equal(nameof(ImageTagExecutionOutcome.TagPlanStale), run.Result.Items.Single().ErrorCode);
        Assert.Empty(port.Tags);
    }

    [Fact]
    public async Task AClosingWindowCancelsTheTagInsteadOfBecomingAResult()
    {
        using var closing = new CancellationTokenSource();
        await closing.CancelAsync();
        var port = new ScriptedPort(_ => Listing(Image(sourceId, "example/web", "stable")));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ImageTagFlow.RunAsync(port, sourceId, "example/web:local", closing.Token));

        Assert.Empty(port.Tags);
    }

    // What the person reviewed is what is sent and what the list shows. The engine lists a name on Docker Hub in its short form,
    // whichever way the name was sent, and the list below is written that way by hand.
    [Theory]
    [InlineData("docker.io/library/nginx:mine")]
    [InlineData("index.docker.io/library/nginx:mine")]
    [InlineData("library/nginx:mine")]
    [InlineData("docker.io/nginx:mine")]
    [InlineData("nginx:mine")]
    public async Task TheNameThatWasReviewedIsTheNameThatIsSentAndTheNameThatTheListShows(string typed)
    {
        var before = Listing(Image(sourceId, "example/web", "stable"));
        var after = Listing(Image(sourceId, "example/web", "stable"), Image(sourceId, "nginx", "mine"));
        var model = Model(before, typed);
        Assert.True(model.TryReview());
        var reviewed = model.ReviewMessage;
        var port = new ScriptedPort(index => index < 3 ? before : after);

        var run = await ImageTagFlow.RunAsync(port, sourceId, model.Reference, CancellationToken.None);

        Assert.Equal([(sourceId, "nginx:mine")], port.Tags);
        Assert.Contains("nginx:mine", reviewed, StringComparison.Ordinal);
        Assert.DoesNotContain("docker.io", reviewed, StringComparison.Ordinal);
        Assert.True(run.Result.IsSuccess);
        var report = model.Report(run);
        Assert.Equal(OperationResult.Succeeded, report.Result);
        Assert.Contains("nginx:mine", report.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("docker.io", report.Detail, StringComparison.Ordinal);
    }

    // A caller that passes a name in another spelling than the one that was reviewed has not been through the review.
    [Fact]
    public async Task ANameThatIsNotWrittenTheWayTheReviewWroteItIsNeverSent()
    {
        var port = new ScriptedPort(_ => Listing(Image(sourceId, "example/web", "stable")));

        var run = await ImageTagFlow.RunAsync(port, sourceId, "docker.io/library/nginx:mine", CancellationToken.None);

        Assert.Empty(port.Tags);
        Assert.Equal(nameof(ImageTagExecutionOutcome.NotStarted), run.Result.Items.Single().ErrorCode);
        Assert.False(run.MayHaveChanged);
    }

    [Fact]
    public async Task AnImageThatHasTheNameAlreadyIsNotTaggedAgainWhicheverWayTheNameWasTyped()
    {
        var has = Listing(Image(sourceId, "nginx", "latest"));
        var model = Model(has, "docker.io/library/nginx:latest");
        Assert.True(model.TryReview());
        var port = new ScriptedPort(_ => has);

        var run = await ImageTagFlow.RunAsync(port, sourceId, model.Reference, CancellationToken.None);

        Assert.Equal(nameof(ImageTagExecutionOutcome.AlreadyTagged), run.Result.Items.Single().ErrorCode);
        Assert.Empty(port.Tags);
        Assert.False(run.MayHaveChanged);
        var report = model.Report(run);
        Assert.Equal((OperationResult.Succeeded, true), (report.Result, report.NothingChanged));
        Assert.Contains("nginx:latest", report.Detail, StringComparison.Ordinal);
    }

    // The window reads the list once after a tag that can have gone out. A tag that stopped before WSLc was asked changed nothing,
    // and nothing reads the list again after it.
    [Fact]
    public async Task NothingIsReadAfterATagThatStoppedBeforeWslcWasAskedAndOneListIsReadAfterATagThatCanHaveGone()
    {
        var plain = Listing(Image(sourceId, "example/web", "stable"));
        var tagged = Listing(Image(sourceId, "example/web", "stable"), Image(sourceId, "example/web", "local"));
        var scenarios = new (string Name, ScriptedPort Port, string Reference, int Reads)[]
        {
            ("a name that another image has", new ScriptedPort(_ => WithOtherImage()), "example/web:release", 0),
            ("an image that left the list", new ScriptedPort(_ => Listing(Image(otherId, "example/api", "v1"))), "example/web:local", 0),
            ("a name that the image has", new ScriptedPort(_ => plain), "example/web:stable", 0),
            ("a read that failed", new ScriptedPort(_ => plain) { ReadFailure = new IOException() }, "example/web:local", 0),
            ("a tag that was sent and shows", new ScriptedPort(index => index < 3 ? plain : tagged), "example/web:local", 1),
            ("a tag that was sent and does not show", new ScriptedPort(_ => plain), "example/web:local", 1)
        };

        foreach (var (name, port, reference, expected) in scenarios)
        {
            var reads = 0;
            var run = await ImageTagFlow.RunAsync(port, sourceId, reference, CancellationToken.None);

            var after = await ImageTagFlow.ReadAfterAsync(
                run, _ => { reads++; return Task.FromResult(InventoryRefresh.Succeeded); }, CancellationToken.None);

            Assert.True(reads == expected, $"{name}: {reads} reads after it, expected {expected}.");
            Assert.Equal(expected == 1 ? InventoryRefresh.Succeeded : InventoryRefresh.NotRun, after.Refresh);
            Assert.Same(run.Result, after.Result);
        }
    }

    // The window decides nothing about that read: it hands the read to the flow, and the flow says whether it runs.
    [Fact]
    public void TheWindowReadsTheListAfterATagOnlyThroughTheFlowThatDecidesWhetherItRuns()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var body = System.Text.RegularExpressions.Regex.Match(
            window, @"(?ms)^    private async Task<ImageTagRun> TagImageAsync\(.*?^    \}").Value;

        Assert.NotEmpty(body);
        Assert.Contains("run = await ImageTagFlow.ReadAfterAsync(", body, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(body, "TryReadResultInventoryAsync"));
        Assert.DoesNotContain("MayHaveChanged", body, StringComparison.Ordinal);
        Assert.Contains("ImageTagFlow.RunAsync(port, model.SourceId, model.Reference, token)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLineThatSaysWhatTheListShowsExistsInEveryLanguageWithItsPlaceholderAndIsNotTheEnglishText()
    {
        var english = Strings("en-US")["ImageTagListedAs"];
        Assert.Equal("WSLc lists this name as {0}.", english);
        foreach (var locale in locales.Skip(1))
        {
            var text = Strings(locale)["ImageTagListedAs"];
            Assert.Contains("{0}", text, StringComparison.Ordinal);
            Assert.DoesNotContain("{1}", text, StringComparison.Ordinal);
            Assert.NotEqual(english, text);
        }
    }

    // The new texts of French use the typographic apostrophe, as the other texts of 2.0.0 do. The tag texts had the straight one.
    [Fact]
    public void TheFrenchTextsOfTheTagAndLoadDialogsUseTheTypographicApostropheOnly()
    {
        var offenders = Strings("fr-FR")
            .Where(entry => (entry.Key.StartsWith("ImageTag", StringComparison.Ordinal) ||
                entry.Key.StartsWith("ImageLoad", StringComparison.Ordinal)) && entry.Value.Contains('\''))
            .Select(entry => entry.Key)
            .ToArray();

        Assert.Empty(offenders);
        Assert.Contains("’", Strings("fr-FR")["ImageTagReviewButton"], StringComparison.Ordinal);
    }
}
