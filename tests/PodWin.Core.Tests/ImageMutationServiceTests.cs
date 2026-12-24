using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageMutationServiceTests
{
    private static readonly string usedId = Digest('a');
    private static readonly string danglingId = Digest('b');
    private static readonly string taggedUnusedId = Digest('c');

    [Fact]
    public void RemovePlanUsesExactImageIdsAndReportsStoppedContainerUsage()
    {
        var inventory = Inventory(
            [
                Image(usedId, "example/web", "stable"),
                Image(usedId, "example/web", "latest"),
                Image(danglingId, "<none>", "<none>")
            ],
            [Container("stopped", "example/web:stable", "exited")]);

        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [usedId, danglingId]);

        Assert.Equal(ImageMutationKind.Remove, plan.Kind);
        Assert.Equal([usedId, danglingId], plan.Targets.Select(target => target.ImageId));
        Assert.Equal(1, plan.Targets[0].ReferencingContainerCount);
        Assert.True(plan.Targets[0].IsInUse);
        Assert.Equal(0, plan.Targets[1].ReferencingContainerCount);
        Assert.False(plan.Targets[1].IsInUse);
    }

    [Fact]
    public async Task RemovalWithUnknownUsageFailsClosedUntilForceIsSeparatelyConfirmed()
    {
        var inventory = Inventory(
            [Image(usedId, "example/web", "stable")],
            [Container("unresolved", "missing/image:latest", "running")]);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [usedId]);
        Assert.True(Assert.Single(plan.Targets).IsUsageUnknown);

        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);
        var ordinaryConfirmation = service.Confirm(plan);
        await Assert.ThrowsAsync<ImageMutationInUseException>(() =>
            service.ExecuteAsync(plan, ordinaryConfirmation, CancellationToken.None));
        Assert.Empty(port.Mutations);

        var forcePlan = ImageMutationPlanner.CreateRemovePlan(inventory, [usedId], force: true);
        Assert.Throws<InvalidOperationException>(() => service.Confirm(forcePlan));
        var confirmation = service.ConfirmForce(forcePlan);
        var result = await service.ExecuteAsync(forcePlan, confirmation, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal((usedId, true), Assert.Single(port.Mutations));
    }

    [Fact]
    public async Task MissingOrReusedConfirmationDispatchesNothing()
    {
        var inventory = Inventory(
            [Image(danglingId, "<none>", "<none>"), Image(usedId, "example/web", "stable")],
            []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        var otherPlan = ImageMutationPlanner.CreateRemovePlan(inventory, [usedId]);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);

        await Assert.ThrowsAsync<ImageMutationConfirmationRequiredException>(() =>
            service.ExecuteAsync(plan, null, CancellationToken.None));
        Assert.Empty(port.Reads);
        Assert.Empty(port.Mutations);

        var confirmation = service.Confirm(plan);
        await Assert.ThrowsAsync<ImageMutationConfirmationRequiredException>(() =>
            service.ExecuteAsync(otherPlan, confirmation, CancellationToken.None));
        Assert.Empty(port.Reads);

        await service.ExecuteAsync(plan, confirmation, CancellationToken.None);
        await Assert.ThrowsAsync<ImageMutationConfirmationRequiredException>(() =>
            service.ExecuteAsync(plan, confirmation, CancellationToken.None));
        Assert.Single(port.Mutations);
    }

    [Fact]
    public async Task PrunePreviewListsOnlyUnusedDanglingImagesAndStaleInventoryNeverDispatches()
    {
        var inventory = Inventory(
            [
                Image(usedId, "<none>", "<none>"),
                Image(danglingId, "<none>", "<none>"),
                Image(taggedUnusedId, "example/web", "unused"),
                Image(taggedUnusedId, "<none>", "<none>")
            ],
            [Container("stopped", usedId, "exited")]);
        var plan = ImageMutationPlanner.CreatePrunePreview(inventory);
        Assert.Equal(ImageMutationKind.Prune, plan.Kind);
        Assert.Equal([danglingId], plan.Targets.Select(target => target.ImageId));

        var changed = Inventory(
            [
                Image(usedId, "<none>", "<none>"),
                Image(danglingId, "<none>", "<none>"),
                Image(taggedUnusedId, "example/web", "unused"),
                Image(taggedUnusedId, "<none>", "<none>"),
                Image(Digest('d'), "<none>", "<none>")
            ],
            [Container("stopped", usedId, "exited")]);
        var port = new FakePort(changed);
        var service = new ImageMutationService(port);

        await Assert.ThrowsAsync<ImageMutationPlanStaleException>(() =>
            service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None));
        Assert.Empty(port.Mutations);
    }

    [Fact]
    public async Task PruneExecutesOnlyTheExactPreviewedImageIdsWithoutForce()
    {
        var secondDanglingId = Digest('d');
        var inventory = Inventory(
            [
                Image(usedId, "example/web", "stable"),
                Image(danglingId, "<none>", "<none>"),
                Image(secondDanglingId, "<none>", "<none>"),
                Image(taggedUnusedId, "example/web", "unused")
            ],
            [Container("stopped", usedId, "exited")]);
        var plan = ImageMutationPlanner.CreatePrunePreview(inventory);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(
            plan, service.Confirm(plan), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([danglingId, secondDanglingId],
            port.Mutations.Select(mutation => mutation.ImageId));
        Assert.All(port.Mutations, mutation => Assert.False(mutation.Force));
    }

    [Fact]
    public async Task InUseResultMidwayPreservesCompletedAndReportsUnattemptedItems()
    {
        var secondDanglingId = Digest('d');
        var thirdDanglingId = Digest('e');
        var inventory = Inventory(
            [
                Image(danglingId, "<none>", "<none>"),
                Image(secondDanglingId, "<none>", "<none>"),
                Image(thirdDanglingId, "<none>", "<none>")
            ],
            []);
        var plan = ImageMutationPlanner.CreatePrunePreview(inventory);
        var port = new FakePort(inventory)
        {
            OnRemove = (_, index) =>
            {
                if (index == 1)
                    throw new ImageMutationInUseException();
            }
        };
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(
            plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal(
            [
                ImageMutationItemStatus.Succeeded,
                ImageMutationItemStatus.Failed,
                ImageMutationItemStatus.NotAttempted
            ],
            result.Items.Select(item => item.Status));
        Assert.Equal([null, "ImageInUse", null],
            result.Items.Select(item => item.ErrorCode));
        Assert.Equal([danglingId, secondDanglingId, thirdDanglingId],
            result.Items.Select(item => item.ImageId));
        Assert.Equal(2, port.Mutations.Count);
        Assert.Equal(ImageMutationOverallStatus.PartialFailure, result.Status);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task FirstTargetInUseReportsFailedInsteadOfPartialFailure()
    {
        var inventory = Inventory(
            [Image(danglingId, "<none>", "<none>"), Image(Digest('e'), "<none>", "<none>")], []);
        var plan = ImageMutationPlanner.CreatePrunePreview(inventory);
        var port = new FakePort(inventory)
        {
            OnRemove = (_, _) => throw new ImageMutationInUseException()
        };
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(
            plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal(
            [ImageMutationItemStatus.Failed, ImageMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal(ImageMutationOverallStatus.Failed, result.Status);
        Assert.Single(port.Mutations);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task PruneFingerprintIgnoresInventoryOrderButTracksTagsAndContainerReferences()
    {
        var first = Inventory(
            [
                Image(usedId, "example/web", "stable"),
                Image(usedId, "example/web", "latest"),
                Image(danglingId, "<none>", "<none>")
            ],
            [Container("one", "example/web:stable", "exited")]);
        var reordered = Inventory(
            [
                Image(danglingId, "<none>", "<none>"),
                Image(usedId, "example/web", "latest"),
                Image(usedId, "example/web", "stable")
            ],
            [Container("one", "example/web:stable", "running")]);
        var stale = Inventory(
            [
                Image(usedId, "example/web", "changed"),
                Image(usedId, "example/web", "latest"),
                Image(danglingId, "<none>", "<none>")
            ],
            [Container("one", "example/web:changed", "exited")]);
        var plan = ImageMutationPlanner.CreatePrunePreview(first);

        var port = new FakePort(reordered);
        var service = new ImageMutationService(port);
        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Single(port.Mutations);

        port = new FakePort(stale);
        service = new ImageMutationService(port);
        await Assert.ThrowsAsync<ImageMutationPlanStaleException>(() =>
            service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None));
        Assert.Empty(port.Mutations);
    }

    [Theory]
    [InlineData("example/web:latest")]
    [InlineData("example/web:release_1")]
    [InlineData("registry.example:5000/team/image:Release_1")]
    public async Task TagRequiresValidatedReferenceAndTargetsTheExactImageIdentity(string targetReference)
    {
        var inventory = Inventory([Image(usedId, "example/web", "stable")], []);
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, usedId, targetReference);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);
        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal(ImageMutationKind.Tag, plan.Kind);
        Assert.Equal(targetReference, plan.TargetReference);
        Assert.Equal(usedId, Assert.Single(plan.Targets).ImageId);
        Assert.True(result.IsSuccess);
        Assert.Equal((usedId, targetReference), Assert.Single(port.Tags));
        Assert.Equal(3, port.Reads.Count);
        Assert.Empty(port.Mutations);
    }

    [Theory]
    [InlineData("example/web:latest")]
    [InlineData("example/web:release_1")]
    [InlineData("registry.example:5000/team/image:Release_1")]
    public async Task TagRejectsDigestDestinationsBeforeConfirmationOrDispatch(string reference)
    {
        var targetReference = $"{reference}@{Digest('d')}";
        Assert.True(ImageReferenceValidator.IsValid(targetReference));
        var inventory = Inventory([Image(usedId, "example/web", "stable")], []);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);

        var error = await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            var plan = ImageMutationPlanner.CreateTagPlan(inventory, usedId, targetReference);
            await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);
        });

        Assert.Equal("targetReference", error.ParamName);
        Assert.Empty(port.Reads);
        Assert.Empty(port.Tags);
        Assert.Empty(port.Mutations);
    }

    [Fact]
    public void TagRejectsInvalidOrConflictingReferences()
    {
        var inventory = Inventory([Image(usedId, "example/web", "stable")], []);
        Assert.Throws<ArgumentException>(() =>
            ImageMutationPlanner.CreateTagPlan(inventory, usedId, "example/web"));
        Assert.Throws<ArgumentException>(() =>
            ImageMutationPlanner.CreateTagPlan(inventory, usedId, "EXAMPLE/web:bad"));
        Assert.Throws<ArgumentException>(() =>
            ImageMutationPlanner.CreateTagPlan(
                Inventory([Image(usedId, "example/web", "stable"), Image(danglingId, "example/web", "release")], []),
                usedId,
                "example/web:release"));
    }

    [Fact]
    public async Task TagAlreadyPresentReportsWithoutMutation()
    {
        var inventory = Inventory(
            [Image(usedId, "example/web", "stable"),
             Image(usedId, "example/web", "release")], []);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, usedId, "example/web:release");

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("AlreadyTagged", Assert.Single(result.Items).ErrorCode);
        Assert.Empty(port.Tags);
        Assert.Single(port.Reads);
    }

    [Fact]
    public async Task TagRevalidatesImmediatelyBeforeDispatch()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var changed = Inventory(
            [Image(usedId, "example/web", "stable"),
             Image(danglingId, "example/web", "changed")], []);
        var port = new SequencedPort([initial, changed], (_, _) =>
            throw new Xunit.Sdk.XunitException("A stale tag must not be dispatched."));
        var service = new ImageMutationService(port);
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");

        await Assert.ThrowsAsync<ImageMutationPlanStaleException>(() =>
            service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None));

        Assert.Equal(2, port.ReadCount);
        Assert.Equal(0, port.TagCount);
    }

    [Fact]
    public void TagReportDistinguishesEveryPreAndPostDispatchState()
    {
        var model = new ImageTagViewModel(
            new KeyStrings(), new([], [], DateTimeOffset.UtcNow),
            Image(usedId, "example/web", "stable"), new(70, "PodWin"), true, "");
        OperationReport Report(ImageMutationExecutionResult result) => model.Report(new(result, InventoryRefresh.NotRun));

        var already = Report(TagResult(ImageMutationItemStatus.Succeeded, nameof(ImageTagExecutionOutcome.AlreadyTagged)));
        Assert.Equal(("ImageTagTitleAlreadyTagged", "ImageTagResultAlreadyTagged", OperationResult.Succeeded, true),
            (already.Title, already.Detail, already.Result, already.NothingChanged));
        var added = Report(TagResult(ImageMutationItemStatus.Succeeded));
        Assert.Equal(("ImageTagTitleAdded", "ImageTagResultAdded", OperationResult.Succeeded, false),
            (added.Title, added.Detail, added.Result, added.NothingChanged));
        // Everything that stopped before WSLc was asked says so, and is no unknown result.
        foreach (var (code, text) in new[]
        {
            (nameof(ImageTagExecutionOutcome.TagPlanStale), "ImageTagPlanStale"),
            (nameof(ImageTagExecutionOutcome.SessionUnavailable), "ImageTagSessionUnavailable"),
            (nameof(ImageTagExecutionOutcome.NotStarted), "ImageTagNotStarted"),
            (ImageTagNotSentReasons.NoOwner, "ImageTagSessionUnavailable"),
            (ImageTagNotSentReasons.OwnerSessionMismatch, "ImageTagSessionUnavailable"),
            (ImageTagNotSentReasons.SessionGone, "ImageTagSessionUnavailable"),
            (ImageTagNotSentReasons.OwnerBusy, "ImageTagOwnerBusy"),
            (ImageTagNotSentReasons.NotSent, "ImageTagNotStarted")
        })
        {
            var stopped = Report(TagResult(ImageMutationItemStatus.NotAttempted, code));
            Assert.Equal(("ImageTagTitleNotAdded", text, OperationResult.Failed, true),
                (stopped.Title, stopped.Detail, stopped.Result, stopped.NothingChanged));
        }
        var canceled = Report(TagResult(ImageMutationItemStatus.NotAttempted, wasCanceled: true));
        Assert.Equal((OperationResult.Canceled, "ImageTagCanceled", true),
            (canceled.Result, canceled.Detail, canceled.NothingChanged));
        // After WSLc was asked, what can't be confirmed is unknown. It never says nothing changed, and it never asks for a repeat.
        foreach (var unknown in new[]
        {
            TagResult(ImageMutationItemStatus.Unknown, "PortOutcomeUnknown"),
            TagResult(ImageMutationItemStatus.Unknown, "CanceledDuringMutation", wasCanceled: true)
        })
        {
            var report = Report(unknown);
            Assert.Equal((OperationResult.Unknown, false), (report.Result, report.NothingChanged));
            Assert.Equal("OutcomeUnknownTitle", report.Title);
        }
    }

    [Fact]
    public void TagOutcomeFactoryPreservesPreDispatchFacts()
    {
        AssertPreDispatchOutcome(
            ImageTagOutcomeFactory.ConsentCanceled(usedId),
            wasCanceled: true);
        AssertPreDispatchOutcome(
            ImageTagOutcomeFactory.SessionUnavailable(usedId),
            nameof(ImageTagExecutionOutcome.SessionUnavailable));
        AssertPreDispatchOutcome(
            ImageTagOutcomeFactory.PlanStale(usedId),
            nameof(ImageTagExecutionOutcome.TagPlanStale));
        AssertPreDispatchOutcome(
            ImageTagOutcomeFactory.NotStarted(usedId),
            nameof(ImageTagExecutionOutcome.NotStarted));
    }

    [Fact]
    public void ImageTagDraftErrorsHideNonArgumentDetails()
    {
        var model = ImageTagModel();

        Assert.Equal("ImageTagInvalidReference",
            model.DraftError(new ArgumentException("invalid detail")));
        Assert.Equal("ImageTagDraftError",
            model.DraftError(new InvalidOperationException("private runtime detail")));
    }

    [Fact]
    public async Task CancellationAfterTagDispatchRemainsAnUnknownOutcome()
    {
        var inventory = Inventory([Image(usedId, "example/web", "stable")], []);
        var port = new CancelingTagPort(inventory);
        var service = new ImageMutationService(port);
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, usedId, "example/web:release");

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.True(result.WasCanceled);
        var item = Assert.Single(result.Items);
        Assert.Equal(ImageMutationItemStatus.Unknown, item.Status);
        Assert.Equal("CanceledDuringMutation", item.ErrorCode);
        Assert.Equal(OperationResult.Unknown, ImageTagModel().Report(new(result, InventoryRefresh.NotRun)).Result);
    }

    [Fact]
    public async Task CancellationDuringTagVerificationRemainsAnUnknownOutcome()
    {
        var inventory = Inventory([Image(usedId, "example/web", "stable")], []);
        var port = new SequencedPort(
            [inventory, inventory, new OperationCanceledException("verification canceled")],
            (_, _) => { });
        var service = new ImageMutationService(port);
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, usedId, "example/web:release");

        var result = await service.ExecuteAsync(
            plan, service.Confirm(plan), CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal(ImageMutationItemStatus.Unknown, item.Status);
        Assert.Equal("CanceledDuringTagVerification", item.ErrorCode);
        Assert.Equal(OperationResult.Unknown, ImageTagModel().Report(new(result, InventoryRefresh.NotRun)).Result);
        Assert.Equal(1, port.TagCount);
    }

    [Fact]
    public async Task TagFailedRefreshReportsUnknownRatherThanSuccess()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var port = new SequencedPort(
            [initial, initial, new IOException("refresh failed")], (imageId, reference) =>
            {
                Assert.Equal(usedId, imageId);
                Assert.Equal("example/web:release", reference);
            });
        var service = new ImageMutationService(port);
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("TagRefreshFailed", Assert.Single(result.Items).ErrorCode);
        Assert.Equal(1, port.TagCount);
    }

    [Fact]
    public async Task TagUnverifiableMappingIsUnknown()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var wrong = Inventory(
            [Image(usedId, "example/web", "stable"),
             Image(danglingId, "example/web", "release")], []);
        var port = new SequencedPort([initial, initial, wrong], (_, _) => { });

        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");
        var service = new ImageMutationService(port);
        var result = await service.ExecuteAsync(
            plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Unknown, Assert.Single(result.Items).Status);
        Assert.Equal("TagOutcomeUnverifiable", Assert.Single(result.Items).ErrorCode);
    }

    [Fact]
    public async Task TagRequiresAllExistingSourceReferencesToRemain()
    {
        var initial = Inventory(
            [Image(usedId, "example/web", "stable"),
             Image(usedId, "example/web", "latest")], []);
        var after = Inventory(
            [Image(usedId, "example/web", "stable"),
             Image(usedId, "example/web", "release")], []);
        var port = new SequencedPort([initial, initial, after], (_, _) => { });
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Unknown, Assert.Single(result.Items).Status);
        Assert.Equal("TagOutcomeUnverifiable", Assert.Single(result.Items).ErrorCode);
        Assert.Equal(1, port.TagCount);
    }

    [Fact]
    public async Task APortThatSentNoTagEndsAsNotAttemptedWithItsReasonAndNothingIsReadAfterIt()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var port = new SequencedPort([initial, initial], (_, _) => { })
        {
            Result = new(ImageMutationItemStatus.Failed, ImageTagNotSentReasons.SessionGone)
        };
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal((ImageMutationItemStatus.NotAttempted, ImageTagNotSentReasons.SessionGone), (item.Status, item.ErrorCode));
        Assert.False(result.IsSuccess);
        Assert.False(result.WasCanceled);
        // The list was read twice before the tag could go out, and not again: there was nothing to prove.
        Assert.Equal(2, port.ReadCount);
        Assert.Equal(1, port.TagCount);
    }

    [Fact]
    public async Task ACallThatThrewAfterSendingIsDecidedByTheListAlone()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var tagged = Inventory([Image(usedId, "example/web", "stable"), Image(usedId, "example/web", "release")], []);
        var failure = new IOException("The SDK call came back with an error after it went out.");
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");

        var proven = new SequencedPort([initial, initial, tagged], (_, _) => { }) { ThrowsAfterSending = failure };
        var provenService = new ImageMutationService(proven);
        var provenResult = await provenService.ExecuteAsync(plan, provenService.Confirm(plan), CancellationToken.None);
        Assert.True(provenResult.IsSuccess);

        var unproven = new SequencedPort([initial, initial, initial], (_, _) => { }) { ThrowsAfterSending = failure };
        var unprovenService = new ImageMutationService(unproven);
        var unprovenResult = await unprovenService.ExecuteAsync(plan, unprovenService.Confirm(plan), CancellationToken.None);
        var item = Assert.Single(unprovenResult.Items);
        Assert.Equal((ImageMutationItemStatus.Unknown, "PortOutcomeUnknown"), (item.Status, item.ErrorCode));
        Assert.Same(failure, item.Error);
    }

    [Fact]
    public async Task AReadThatFailsRightBeforeTheSendEndsTheCallBecauseNothingWasSent()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var port = new SequencedPort([initial, new IOException("The list could not be read.")], (_, _) => { });
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "example/web:release");
        var service = new ImageMutationService(port);

        await Assert.ThrowsAsync<IOException>(() =>
            service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None));

        Assert.Equal(0, port.TagCount);
    }

    // Docker reads every spelling of a name as one name and lists the short one. The plan carries the name the way the list shows
    // it, so what is sent and what the proof looks for are that name, and a list that shows it proves the tag.
    [Fact]
    public async Task ATagTypedInTheLongSpellingIsSentAsTheListedNameAndAListThatShowsItProvesTheTag()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var tagged = Inventory([Image(usedId, "example/web", "stable"), Image(usedId, "nginx", "mine")], []);
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "docker.io/library/nginx:mine");
        var sent = new List<string>();
        var port = new SequencedPort([initial, initial, tagged], (_, name) => sent.Add(name));
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal("nginx:mine", plan.TargetReference);
        Assert.Equal(["nginx:mine"], sent);
        Assert.True(result.IsSuccess);
        Assert.Null(Assert.Single(result.Items).ErrorCode);
    }

    [Theory]
    [InlineData("docker.io/library/nginx:latest")]
    [InlineData("library/nginx:latest")]
    [InlineData("index.docker.io/library/nginx:latest")]
    [InlineData("nginx:latest")]
    public async Task AnImageThatHasTheNameInTheListedFormIsAlreadyTaggedWhicheverWayTheNameIsTyped(string typed)
    {
        var inventory = Inventory([Image(usedId, "nginx", "latest")], []);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, usedId, typed);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.Equal("AlreadyTagged", Assert.Single(result.Items).ErrorCode);
        Assert.Empty(port.Tags);
    }

    // The proof asks for the names that the image had before. A row without a name is no name, and it goes away when the image
    // gets its first tag, so it must not make the tag look lost.
    [Fact]
    public async Task AnImageWithoutANameCanBeTaggedAndHasNoNameThatMustStay()
    {
        var initial = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var tagged = Inventory([Image(danglingId, "example/web", "release")], []);
        var port = new SequencedPort([initial, initial, tagged], (_, _) => { });
        var plan = ImageMutationPlanner.CreateTagPlan(initial, danglingId, "example/web:release");
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task AListThatShowsANameOfAnotherRegistryWithTheSamePathIsNoProofOfTheTag()
    {
        var initial = Inventory([Image(usedId, "example/web", "stable")], []);
        var other = Inventory([Image(usedId, "example/web", "stable"), Image(usedId, "quay.io/nginx", "mine")], []);
        var plan = ImageMutationPlanner.CreateTagPlan(initial, usedId, "docker.io/library/nginx:mine");
        var port = new SequencedPort([initial, initial, other], (_, _) => { });
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal((ImageMutationItemStatus.Unknown, "TagOutcomeUnverifiable"), (item.Status, item.ErrorCode));
    }

    [Fact]
    public void GeneralReferenceValidationRemainsConservative()
    {
        Assert.True(ImageReferenceValidator.IsValid("registry.example:5000/team/image:tag"));
        Assert.False(ImageReferenceValidator.IsValid("UPPER/image:tag"));
        Assert.False(ImageReferenceValidator.IsValid("image@sha512:" + new string('a', 128)));
    }

    [Fact]
    public async Task FailedAndUnknownItemsPreventOverallSuccess()
    {
        var inventory = Inventory(
            [Image(usedId, "example/web", "stable"), Image(danglingId, "example/api", "stable")],
            []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [usedId, danglingId]);
        var port = new FakePort(inventory)
        {
            RemoveResults =
            [
                new(ImageMutationItemStatus.Succeeded),
                new(ImageMutationItemStatus.Failed, "Rejected")
            ]
        };
        var service = new ImageMutationService(port);

        var failed = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);
        Assert.Equal(ImageMutationOverallStatus.PartialFailure, failed.Status);
        Assert.False(failed.IsSuccess);
        Assert.Equal(
            [ImageMutationItemStatus.Succeeded, ImageMutationItemStatus.Failed],
            failed.Items.Select(item => item.Status));
        Assert.Equal([usedId, danglingId], failed.Items.Select(item => item.ImageId));

        port = new FakePort(inventory)
        {
            RemoveResults =
            [
                new(ImageMutationItemStatus.Succeeded),
                new(ImageMutationItemStatus.Unknown, "UnknownRuntimeOutcome")
            ]
        };
        service = new ImageMutationService(port);
        var unknown = await service.ExecuteAsync(plan, service.Confirm(plan), CancellationToken.None);
        Assert.False(unknown.IsSuccess);
        Assert.Equal(ImageMutationItemStatus.Unknown, unknown.Items[1].Status);
        Assert.Equal(danglingId, unknown.Items[1].ImageId);
    }

    [Fact]
    public async Task CancellationMidwayReportsUnknownCurrentItemAndUnattemptedRemainder()
    {
        var thirdId = Digest('d');
        var inventory = Inventory(
            [
                Image(usedId, "example/web", "stable"),
                Image(danglingId, "example/api", "stable"),
                Image(thirdId, "example/worker", "stable")
            ],
            []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [usedId, danglingId, thirdId]);
        using var cancellation = new CancellationTokenSource();
        var port = new FakePort(inventory)
        {
            OnRemove = (_, index) =>
            {
                if (index == 1)
                    cancellation.Cancel();
            }
        };
        var service = new ImageMutationService(port);

        var result = await service.ExecuteAsync(plan, service.Confirm(plan), cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.Equal(ImageMutationOverallStatus.Canceled, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(
            [
                ImageMutationItemStatus.Succeeded,
                ImageMutationItemStatus.Unknown,
                ImageMutationItemStatus.NotAttempted
            ],
            result.Items.Select(item => item.Status));
        Assert.Equal(2, port.Mutations.Count);
    }

    [Fact]
    public async Task ReissuingTheSamePlanInvalidatesThePreviousToken()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);

        var firstToken = service.Confirm(plan);
        var secondToken = service.Confirm(plan);

        await Assert.ThrowsAsync<ImageMutationConfirmationRequiredException>(() =>
            service.ExecuteAsync(plan, firstToken, CancellationToken.None));
        Assert.Empty(port.Reads);
        Assert.Empty(port.Mutations);

        var result = await service.ExecuteAsync(plan, secondToken, CancellationToken.None);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task TokenJustBeforeExpiryStillExecutes()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        var clock = new ManualClock();
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port, clock);

        var token = service.Confirm(plan);
        clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromTicks(1));

        var result = await service.ExecuteAsync(plan, token, CancellationToken.None);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task TokenAtExactExpiryIsRefusedBeforeAnyRead()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        var clock = new ManualClock();
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port, clock);

        var token = service.Confirm(plan);
        clock.Advance(TimeSpan.FromMinutes(10));

        await Assert.ThrowsAsync<ImageMutationConfirmationRequiredException>(() =>
            service.ExecuteAsync(plan, token, CancellationToken.None));
        Assert.Empty(port.Reads);
        Assert.Empty(port.Mutations);

        var freshToken = service.Confirm(plan);
        var result = await service.ExecuteAsync(plan, freshToken, CancellationToken.None);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task CapacityRefusesTheNextPlanWithoutEvictingLiveConfirmations()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);

        var plans = new ImageMutationPlan[128];
        var tokens = new ImageMutationConfirmationToken[128];
        for (var i = 0; i < 128; i++)
        {
            plans[i] = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
            tokens[i] = service.Confirm(plans[i]);
        }

        var overflowPlan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        Assert.Throws<ImageMutationConfirmationRequiredException>(() => service.Confirm(overflowPlan));
        Assert.Empty(port.Reads);
        Assert.Empty(port.Mutations);

        var result = await service.ExecuteAsync(plans[0], tokens[0], CancellationToken.None);
        Assert.True(result.IsSuccess);

        var recoveredToken = service.Confirm(overflowPlan);
        var recovered = await service.ExecuteAsync(overflowPlan, recoveredToken, CancellationToken.None);
        Assert.True(recovered.IsSuccess);
    }

    [Fact]
    public async Task ReconfirmingAPlanAtCapacityReplacesOnlyThatPlansToken()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port);

        var plans = new ImageMutationPlan[128];
        var tokens = new ImageMutationConfirmationToken[128];
        for (var i = 0; i < 128; i++)
        {
            plans[i] = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
            tokens[i] = service.Confirm(plans[i]);
        }

        var newToken5 = service.Confirm(plans[5]);
        Assert.NotEqual(tokens[5].Id, newToken5.Id);

        await Assert.ThrowsAsync<ImageMutationConfirmationRequiredException>(() =>
            service.ExecuteAsync(plans[5], tokens[5], CancellationToken.None));
        Assert.Empty(port.Reads);
        Assert.Empty(port.Mutations);

        var result5 = await service.ExecuteAsync(plans[5], newToken5, CancellationToken.None);
        Assert.True(result5.IsSuccess);

        var result6 = await service.ExecuteAsync(plans[6], tokens[6], CancellationToken.None);
        Assert.True(result6.IsSuccess);
    }

    [Fact]
    public void ExpiredConfirmationsArePrunedBeforeCapacityIsChecked()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var clock = new ManualClock();
        var port = new FakePort(inventory);
        var service = new ImageMutationService(port, clock);

        for (var i = 0; i < 128; i++)
            service.Confirm(ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]));

        clock.Advance(TimeSpan.FromMinutes(10));

        for (var i = 0; i < 128; i++)
            service.Confirm(ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]));
    }

    [Fact]
    public async Task ConcurrentConfirmationsOfOnePlanLeaveExactlyOneUsableToken()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        var port = new CountingPort(inventory);
        var service = new ImageMutationService(port);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmations = new Task<ImageMutationConfirmationToken>[16];
        for (var i = 0; i < 16; i++)
            confirmations[i] = Task.Run(async () =>
            {
                await start.Task;
                return service.Confirm(plan);
            });
        start.SetResult();
        var tokens = await Task.WhenAll(confirmations);

        var successes = 0;
        foreach (var token in tokens)
        {
            try
            {
                var result = await service.ExecuteAsync(plan, token, CancellationToken.None);
                if (result.IsSuccess)
                    successes++;
            }
            catch (ImageMutationConfirmationRequiredException)
            {
            }
        }

        Assert.Equal(1, successes);
        Assert.Equal(1, port.Removals);
    }

    [Fact]
    public async Task ConcurrentExecutionOfOneTokenDispatchesOnce()
    {
        var inventory = Inventory([Image(danglingId, "<none>", "<none>")], []);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [danglingId]);
        var port = new CountingPort(inventory);
        var service = new ImageMutationService(port);

        var token = service.Confirm(plan);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executions = new Task<bool>[16];
        for (var i = 0; i < 16; i++)
            executions[i] = Task.Run(async () =>
            {
                await start.Task;
                try
                {
                    var result = await service.ExecuteAsync(plan, token, CancellationToken.None);
                    return result.IsSuccess;
                }
                catch (ImageMutationConfirmationRequiredException)
                {
                    return false;
                }
            });
        start.SetResult();
        var outcomes = await Task.WhenAll(executions);

        Assert.Equal(1, outcomes.Count(outcome => outcome));
        Assert.Equal(1, port.Removals);
    }

    private static Inventory Inventory(IReadOnlyList<ImageSummary> images, IReadOnlyList<ContainerSummary> containers) =>
        new(containers, images, DateTimeOffset.UtcNow);

    private static ImageSummary Image(string id, string repository, string tag) =>
        new(id, repository, tag, "size");

    private static ContainerSummary Container(string id, string image, string state) =>
        new(id, id, image, state, state, "");

    private static string Digest(char character) => "sha256:" + new string(character, 64);

    private static ImageTagViewModel ImageTagModel() => new(
        new KeyStrings(), new([], [], DateTimeOffset.UtcNow),
        Image(usedId, "example/web", "stable"), new(70, "PodWin"), true, "");

    private static ImageMutationExecutionResult TagResult(
        ImageMutationItemStatus status,
        string? errorCode = null,
        bool wasCanceled = false) =>
        new([new(usedId, status, errorCode)], wasCanceled);

    private sealed class FakePort(Inventory inventory) : IImageMutationPort
    {
        private Inventory current = inventory;
        private int removeCount;
        public List<(string ImageId, bool Force)> Mutations { get; } = [];
        public List<(string ImageId, string TargetReference)> Tags { get; } = [];
        public List<ImageMutationPortResult> RemoveResults { get; set; } = [];
        public Action<string, int>? OnRemove { get; set; }
        public List<int> Reads { get; } = [];

        public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reads.Add(1);
            return Task.FromResult(current);
        }

        public Task<ImageMutationPortResult> RemoveImageAsync(
            string exactImageId,
            bool force,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = removeCount++;
            Mutations.Add((exactImageId, force));
            OnRemove?.Invoke(exactImageId, index);
            if (index < RemoveResults.Count)
            {
                var result = RemoveResults[index];
                return Task.FromResult(new ImageMutationPortResult(result.Status, result.ErrorCode));
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId,
            string targetReference,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Tags.Add((exactImageId, targetReference));
            var separator = targetReference.LastIndexOf(':');
            var images = current.Images.ToList();
            images.Add(Image(exactImageId, targetReference[..separator], targetReference[(separator + 1)..]));
            current = new Inventory(current.Containers, images, current.CapturedAt);
            return Task.FromResult(new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class KeyStrings : IUiStrings
    {
        public string GetString(string key) => key;
    }

    private static void AssertPreDispatchOutcome(
        ImageMutationExecutionResult result,
        string? errorCode = null,
        bool wasCanceled = false)
    {
        var item = Assert.Single(result.Items);
        Assert.Equal(usedId, item.ImageId);
        Assert.Equal(ImageMutationItemStatus.NotAttempted, item.Status);
        Assert.Equal(errorCode, item.ErrorCode);
        Assert.Equal(wasCanceled, result.WasCanceled);
    }

    private sealed class CancelingTagPort(Inventory inventory) : IImageMutationPort
    {
        public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken) =>
            Task.FromResult(inventory);

        public Task<ImageMutationPortResult> RemoveImageAsync(
            string exactImageId, bool force, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId, string targetReference, CancellationToken cancellationToken) =>
            Task.FromException<ImageMutationPortResult>(new OperationCanceledException());
    }

    private sealed class CountingPort(Inventory inventory) : IImageMutationPort
    {
        private int removals;
        public int Removals => Volatile.Read(ref removals);

        public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(inventory);
        }

        public Task<ImageMutationPortResult> RemoveImageAsync(
            string exactImageId,
            bool force,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref removals);
            return Task.FromResult(new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId,
            string targetReference,
            CancellationToken cancellationToken)
            => throw new InvalidOperationException("Tag is not used by these tests.");
    }

    private sealed class SequencedPort(
        IEnumerable<object> reads, Action<string, string> onTag) : IImageMutationPort
    {
        private readonly Queue<object> readQueue = new(reads);
        public int ReadCount { get; private set; }
        public int TagCount { get; private set; }

        /// <summary>What the port says about the tag. The default is that the call came back.</summary>
        public ImageMutationPortResult? Result { get; init; }

        /// <summary>When set, the call goes out and then throws.</summary>
        public Exception? ThrowsAfterSending { get; init; }

        public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
        {
            ReadCount++;
            var next = readQueue.Dequeue();
            return next is Exception error ? Task.FromException<Inventory>(error) : Task.FromResult((Inventory)next);
        }

        public Task<ImageMutationPortResult> RemoveImageAsync(
            string exactImageId, bool force, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId, string targetReference, CancellationToken cancellationToken)
        {
            TagCount++;
            onTag(exactImageId, targetReference);
            if (ThrowsAfterSending is not null)
                throw ThrowsAfterSending;
            return Task.FromResult(Result ?? new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }
    }
}
