using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// The route of one reviewed tag with the real port, from the flow to the owner of the SDK route. The runner only answers the two
/// reads of the list, so a tag can reach WSLc in no other way than through the owner, and the list says what became of it.
/// </summary>
public sealed class ImageTagRouteTests
{
    private const string reference = "example/web:local";
    private static readonly string sourceId = "sha256:" + new string('a', 64);
    private static readonly string otherId = "sha256:" + new string('b', 64);
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

    private static ImageTagViewModel Model() => new(
        LocalizationTests.English, new([], [new(sourceId, "example/web", "stable", "size")], DateTimeOffset.UtcNow),
        new(sourceId, "example/web", "stable", "size"), session, true, "") { TargetReference = reference };

    private static Task<ImageTagRun> RunAsync(ListRunner runner, IImageTagOwner? owner, CancellationToken token = default) =>
        ImageTagFlow.RunAsync(new WslcImageMutationPort(runner, session, capabilities, owner), sourceId, reference, token);

    private static string Text(string key) => LocalizationTests.English.GetString(key);

    [Fact]
    public async Task TheExactImageIdAndReferenceReachTheOwnerOnceAndTheListProvesTheTag()
    {
        var runner = new ListRunner();
        var owner = new FakeOwner(runner, session) { Adds = [(sourceId, reference)] };

        var run = await RunAsync(runner, owner);

        Assert.Equal([(sourceId, reference)], owner.Sent);
        Assert.True(run.Result.IsSuccess);
        // The flow reads, the service reads twice before it sends, and one read after the call proves the result.
        Assert.Equal(4, runner.ImageReads);
        Assert.True(run.MayHaveChanged);
        var report = Model().Report(run);
        Assert.Equal((OperationResult.Succeeded, Text("ImageTagTitleAdded")), (report.Result, report.Title));
    }

    [Fact]
    public async Task NoOwnerSendsNothingAndTheResultSaysTheTagWasNotAddedAndNeverThatItIsUnknown()
    {
        var runner = new ListRunner();

        var run = await RunAsync(runner, owner: null);

        var item = Assert.Single(run.Result.Items);
        Assert.Equal((ImageMutationItemStatus.NotAttempted, ImageTagNotSentReasons.NoOwner), (item.Status, item.ErrorCode));
        // No list is read after a tag that was not sent: the flow and the service read it before, and that is all.
        Assert.Equal(3, runner.ImageReads);
        Assert.False(run.MayHaveChanged);
        AssertNotAdded(Model().Report(run), "ImageTagSessionUnavailable");
    }

    [Fact]
    public async Task AnOwnerForAnotherSessionSendsNothingAndTheResultSaysTheTagWasNotAdded()
    {
        var runner = new ListRunner();
        var owner = new FakeOwner(runner, session with { Id = 71 }) { Adds = [(sourceId, reference)] };

        var run = await RunAsync(runner, owner);

        Assert.Equal(ImageTagNotSentReasons.OwnerSessionMismatch, Assert.Single(run.Result.Items).ErrorCode);
        Assert.Empty(owner.Calls);
        Assert.Equal(3, runner.ImageReads);
        AssertNotAdded(Model().Report(run), "ImageTagSessionUnavailable");
    }

    [Theory]
    [InlineData(ImageTagNotSentReasons.SessionGone, "ImageTagSessionUnavailable")]
    [InlineData(ImageTagNotSentReasons.OwnerBusy, "ImageTagOwnerBusy")]
    [InlineData(ImageTagNotSentReasons.NotSent, "ImageTagNotStarted")]
    public async Task AnOwnerThatThrowsBeforeSendingSentNothingAndTheResultSaysTheTagWasNotAdded(string reason, string textKey)
    {
        var runner = new ListRunner();
        var owner = new FakeOwner(runner, session) { BeforeSending = new ImageTagNotSentException(reason) };

        var run = await RunAsync(runner, owner);

        var item = Assert.Single(run.Result.Items);
        Assert.Equal((ImageMutationItemStatus.NotAttempted, reason), (item.Status, item.ErrorCode));
        Assert.Empty(owner.Sent);
        Assert.Equal(3, runner.ImageReads);
        Assert.False(run.MayHaveChanged);
        AssertNotAdded(Model().Report(run), textKey);
    }

    [Fact]
    public async Task AnOwnerThatThrowsAfterSendingLeavesTheListToDecideAndTheTagIsThere()
    {
        var runner = new ListRunner();
        var owner = new FakeOwner(runner, session)
        {
            Adds = [(sourceId, reference)],
            AfterSending = new InvalidOperationException("The SDK call came back with an error after it went out.")
        };

        var run = await RunAsync(runner, owner);

        Assert.Single(owner.Sent);
        // The list shows the tag on the reviewed image, and that is all that counts.
        Assert.True(run.Result.IsSuccess);
        Assert.Equal(OperationResult.Succeeded, Model().Report(run).Result);
    }

    [Fact]
    public async Task AnOwnerThatThrowsAfterSendingAndAListWithoutTheTagIsUnknownAndNeverNothingChanged()
    {
        var runner = new ListRunner();
        var owner = new FakeOwner(runner, session)
        {
            AfterSending = new InvalidOperationException("The SDK call came back with an error after it went out.")
        };

        var run = await RunAsync(runner, owner);

        var item = Assert.Single(run.Result.Items);
        Assert.Equal((ImageMutationItemStatus.Unknown, "PortOutcomeUnknown"), (item.Status, item.ErrorCode));
        Assert.True(run.MayHaveChanged);
        var report = Model().Report(run);
        Assert.Equal((OperationResult.Unknown, false), (report.Result, report.NothingChanged));
    }

    [Fact]
    public async Task AnOwnerThatReturnsIsNoProofAndAListWithoutTheTagIsUnknown()
    {
        var runner = new ListRunner();
        var owner = new FakeOwner(runner, session);

        var run = await RunAsync(runner, owner);

        Assert.Single(owner.Sent);
        var item = Assert.Single(run.Result.Items);
        Assert.Equal((ImageMutationItemStatus.Unknown, "TagOutcomeUnverifiable"), (item.Status, item.ErrorCode));
        Assert.Equal(OperationResult.Unknown, Model().Report(run).Result);
    }

    [Fact]
    public async Task OnlyTheReviewedImageCountsAReferenceOnAnotherImageIsNoProof()
    {
        var runner = new ListRunner();
        runner.Images.Add((otherId, "example/api", "v1"));
        var owner = new FakeOwner(runner, session) { Adds = [(otherId, reference)] };

        var run = await RunAsync(runner, owner);

        Assert.Equal(ImageMutationItemStatus.Unknown, Assert.Single(run.Result.Items).Status);
        Assert.False(run.Result.IsSuccess);
    }

    [Fact]
    public async Task AReadThatFailsRightBeforeTheSendSentNothingAndIsNotUnknown()
    {
        var runner = new ListRunner { FailImageRead = 3 };
        var owner = new FakeOwner(runner, session) { Adds = [(sourceId, reference)] };

        var run = await RunAsync(runner, owner);

        Assert.Equal(nameof(ImageTagExecutionOutcome.NotStarted), Assert.Single(run.Result.Items).ErrorCode);
        Assert.Empty(owner.Calls);
        AssertNotAdded(Model().Report(run), "ImageTagNotStarted");
    }

    [Fact]
    public async Task ACancellationRightBeforeTheSendSentNothingAndSaysCanceled()
    {
        using var closing = new CancellationTokenSource();
        var runner = new ListRunner { CancelOnImageRead = (3, closing) };
        var owner = new FakeOwner(runner, session) { Adds = [(sourceId, reference)] };

        var run = await RunAsync(runner, owner, closing.Token);

        var item = Assert.Single(run.Result.Items);
        Assert.Equal(ImageMutationItemStatus.NotAttempted, item.Status);
        Assert.True(run.Result.WasCanceled);
        Assert.Empty(owner.Calls);
        Assert.False(run.MayHaveChanged);
        var report = Model().Report(run);
        Assert.Equal((OperationResult.Canceled, true), (report.Result, report.NothingChanged));
    }

    // A table decides whether the entry exists, and the connection decides whether it can finish.
    [Theory]
    [InlineData(false, true, null, false, false, null)]
    [InlineData(false, true, "No owner.", false, false, null)]
    [InlineData(true, true, null, true, true, null)]
    [InlineData(true, true, "No owner.", true, false, "No owner.")]
    [InlineData(true, false, null, true, false, null)]
    [InlineData(true, false, "No owner.", true, false, null)]
    public void TheMenuEntryIsHiddenWithoutARowAndOffWithItsReasonForAnyConnectionWithoutAnOwner(
        bool tableHasRow, bool identityUsable, string? reason, bool visible, bool enabled, string? shown)
    {
        Assert.Equal(new ImageTagMenuState(visible, enabled, shown),
            ImageTagMenuState.For(tableHasRow, identityUsable, reason));
    }

    // A tag that was not sent is a failure that changed nothing, in the words of the result of a tag that was refused.
    private static void AssertNotAdded(OperationReport report, string textKey)
    {
        Assert.Equal(OperationResult.Failed, report.Result);
        Assert.Equal(Text("ImageTagTitleNotAdded"), report.Title);
        Assert.Equal(Text(textKey), report.Detail);
        Assert.True(report.NothingChanged);
        Assert.NotEqual(Text("ImageTagUnknownOutcome"), report.Detail);
    }

    // Answers the two reads of the list, and nothing else: a tag cannot reach WSLc through the command line.
    private sealed class ListRunner : ICommandRunner
    {
        public List<(string Id, string Repository, string Tag)> Images { get; } = [(sourceId, "example/web", "stable")];
        public int ImageReads { get; private set; }
        public int FailImageRead { get; init; }
        public (int Read, CancellationTokenSource Source)? CancelOnImageRead { get; init; }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (arguments is [_, _, "container", "list", ..])
                return Task.FromResult(new CommandResult(0, "", ""));
            if (arguments is not [_, _, "image", "list", ..])
                throw new InvalidOperationException("Only the reads of the list may run: " + string.Join(' ', arguments));
            ImageReads++;
            if (ImageReads == FailImageRead)
                throw new IOException("The list could not be read.");
            if (CancelOnImageRead is { } cancel && ImageReads == cancel.Read)
                cancel.Source.Cancel();
            var lines = Images.Select(image => JsonSerializer.Serialize(new
            {
                ID = image.Id, Repository = image.Repository, Tag = image.Tag, Size = "1 MB"
            }));
            return Task.FromResult(new CommandResult(0, string.Join('\n', lines), ""));
        }
    }

    private sealed class FakeOwner(ListRunner runner, RuntimeSession target) : IImageTagOwner
    {
        public List<(string ImageId, string Reference)> Calls { get; } = [];
        public List<(string ImageId, string Reference)> Sent { get; } = [];
        public RuntimeSession Target { get; } = target;
        public Exception? BeforeSending { get; init; }
        public Exception? AfterSending { get; init; }

        /// <summary>What the list shows after the call went out: the references that WSLc applied.</summary>
        public (string ImageId, string Reference)[] Adds { get; init; } = [];

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId, string targetReference, CancellationToken cancellationToken)
        {
            Calls.Add((exactImageId, targetReference));
            if (BeforeSending is not null)
                throw BeforeSending;
            Sent.Add((exactImageId, targetReference));
            foreach (var (imageId, added) in Adds)
            {
                var separator = added.LastIndexOf(':');
                runner.Images.Add((imageId, added[..separator], added[(separator + 1)..]));
            }
            if (AfterSending is not null)
                throw AfterSending;
            return Task.FromResult(new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }
    }
}
