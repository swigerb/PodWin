using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageTagFlowTests
{
    private static readonly string sourceId = "sha256:" + new string('a', 64);
    private static readonly string otherId = "sha256:" + new string('b', 64);
    private static readonly RuntimeSession session = new(70, "PodWin");

    private static ImageSummary Image(string id, string repository, string tag) => new(id, repository, tag, "size");

    private static Inventory Listing(params ImageSummary[] images) => new([], images, DateTimeOffset.UtcNow);

    private static ImageTagViewModel Model(Inventory inventory, string typed = "", bool available = true) =>
        new(LocalizationTests.English, inventory, Image(sourceId, "example/web", "stable"), session, available, "")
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
}
