using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Archives;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public async Task NativeSmokeImageTagUsesTheOwnedSessionAndVerifiesTheAlias()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ImageTagArgument]);
        using var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        using var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        var session = new RuntimeSession(70, "PodWin");
        var port = new NativeSmokeImageMutationPort(fake, session, NativeSmokeRuntime.TagAliasReference);
        var inventory = await port.ReadInventoryAsync(default);
        var plan = ImageMutationPlanner.CreateTagPlan(
            inventory, NativeSmokeRuntime.SmokeImageId, NativeSmokeRuntime.TagAliasReference);

        var service = new ImageMutationService(port);
        var result = await service.ExecuteAsync(plan, service.Confirm(plan), default);

        Assert.True(result.IsSuccess);
        Assert.Contains("owned:image-tag", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeSmokeImageTagFakeHoldsAndTakesNamesTheWayWslcListsThem()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ImageTagArgument]);
        using var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        using var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        var session = new RuntimeSession(70, "PodWin");
        const string freeLong = "docker.io/library/podwin-long:latest";
        var port = new NativeSmokeImageMutationPort(fake, session, NativeSmokeRuntime.TagFreeHubName);
        var inventory = await port.ReadInventoryAsync(default);

        // Another image holds held:hub, and every spelling of it is that name.
        foreach (var spelling in new[]
                 {
                     "held:hub", "library/held:hub", "docker.io/library/held:hub", "index.docker.io/library/held:hub"
                 })
        {
            Assert.Equal(NativeSmokeRuntime.TagHeldHubImageId,
                ImageTagHolder.Of(inventory, NativeSmokeRuntime.SmokeImageId, spelling)!.Id);
            Assert.Throws<ArgumentException>(() =>
                ImageMutationPlanner.CreateTagPlan(inventory, NativeSmokeRuntime.SmokeImageId, spelling));
        }

        // The fake takes only a name that is written the way WSLc lists it: a caller that sends the typed spelling fails.
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await port.TagImageAsync(NativeSmokeRuntime.SmokeImageId, freeLong, default));
        Assert.DoesNotContain("owned:image-tag", fake.Trace, StringComparison.Ordinal);

        // The plan of a long spelling is the listed name, so that is what goes out, and the list shows it afterwards.
        var plan = ImageMutationPlanner.CreateTagPlan(inventory, NativeSmokeRuntime.SmokeImageId, freeLong);
        Assert.Equal(NativeSmokeRuntime.TagFreeHubName, plan.TargetReference);
        var service = new ImageMutationService(port);
        Assert.True((await service.ExecuteAsync(plan, service.Confirm(plan), default)).IsSuccess);
        var after = await port.ReadInventoryAsync(default);
        Assert.Contains(after.Images, image => image.Id == NativeSmokeRuntime.SmokeImageId &&
            image.Repository == "podwin-long" && image.Tag == "latest");
    }

    [Fact]
    public async Task NativeSmokeImageLoadRunsAloneAndRecordsCleanupForEveryPath()
    {
        var error = Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ImageLoadArgument, NativeSmokeRuntime.EventsArgument]));
        Assert.StartsWith("The image-load native smoke scenario runs alone.", error.Message, StringComparison.Ordinal);

        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ImageLoadArgument]);
        using var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        using var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        var load = Assert.IsAssignableFrom<IImageLoadOwner>(owner);
        var picker = NativeSmokeRuntime.CreateImageArchivePicker();
        var staging = fake.CreateImageLoadStaging();
        using var cancel = new CancellationTokenSource();
        foreach (var (expected, name) in new[]
        {
            (ImageLoadOutcome.Succeeded, NativeSmokeRuntime.ImageLoadOkName),
            (ImageLoadOutcome.Failed, NativeSmokeRuntime.ImageLoadFailName),
            (ImageLoadOutcome.Canceled, NativeSmokeRuntime.ImageLoadCancelName)
        })
        {
            var pick = await PickNamedAsync(picker, name);
            var checkResult = await staging.CheckAsync(new(pick.Path, pick.FileName, pick.Length), null, default);
            using var check = checkResult.Check!;
            var staged = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), null, default);
            var pending = load.LoadImageAsync(staged.Staged!.Path, new Progress<ImagePullProgress>(), () => true, cancel.Token);
            if (expected == ImageLoadOutcome.Canceled)
            {
                Assert.False(pending.IsCompleted);
                cancel.Cancel();
            }
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            staged.Staged.Cleanup();
            Assert.Equal(expected, result.Outcome);
        }

        Assert.Equal(3, fake.Trace.Split(',').Count(e => e == "owned:image-load"));
        Assert.Equal(3, fake.Trace.Split(',').Count(e => e == "owned:image-load-cleanup"));
        Assert.Contains("owned:image-load-fail", fake.Trace, StringComparison.Ordinal);
        Assert.Contains("owned:image-load-cancel", fake.Trace, StringComparison.Ordinal);

        string[] imageList = ["--session", "PodWin", "image", "list", "--all", "--no-trunc", "--format", "json"];
        Assert.Equal(0, (await fake.RunAsync(imageList, default)).ExitCode);
        var loaded = Assert.Single(fake.Trace.Split(','), e => e == "owned:images");
        Assert.NotNull(loaded);

        var okPick = await PickNamedAsync(picker, NativeSmokeRuntime.ImageLoadOkName);
        Assert.Equal(NativeSmokeRuntime.ImageLoadOkName, okPick.FileName);
        var failPick = await PickNamedAsync(picker, NativeSmokeRuntime.ImageLoadReadFailName);
        Assert.Equal(NativeSmokeRuntime.ImageLoadReadFailName, failPick.FileName);
        var readFail = await load.LoadImageAsync(
            "smoke://staged/" + failPick.FileName, new Progress<ImagePullProgress>(), () => true, default);
        Assert.Equal(ImageLoadOutcome.Succeeded, readFail.Outcome);

        var client = new WslcClient(fake);
        var target = new RuntimeSession(70, "PodWin");
        int before = fake.Trace.Split(',').Length;
        await Assert.ThrowsAsync<WslcCommandException>(() => client.ReadInventoryAsync(target, default));
        var failedRead = fake.Trace.Split(',').Skip(before).ToArray();
        // Only the image read fails, after the container read has already succeeded (a partial read).
        Assert.Equal("owned:images-fail", failedRead[^1]);
        Assert.DoesNotContain("owned:containers-fail", failedRead);
        Assert.Contains("owned:containers", failedRead);
        Assert.Equal(1, failedRead.Count(e => e.EndsWith("-fail", StringComparison.Ordinal)));

        before = fake.Trace.Split(',').Length;
        var recovered = await client.ReadInventoryAsync(target, default);
        Assert.NotNull(recovered);
        Assert.DoesNotContain(fake.Trace.Split(',').Skip(before), e => e.EndsWith("-fail", StringComparison.Ordinal));
    }

    // The picker offers the names of the journey in its own order and then starts again. A test takes the next one that it needs.
    private static async Task<ImageArchivePick> PickNamedAsync(IImageArchivePicker picker, string name)
    {
        for (var attempt = 0; attempt < 32; attempt++)
        {
            var pick = (await picker.PickAsync(default))!;
            if (pick.FileName == name)
                return pick;
        }
        throw new InvalidOperationException($"The picker did not offer {name}.");
    }

    // The journey of Load asks for these names one after the other: it declines the first, cancels at the facts of the second,
    // and so on. A change of this order breaks the journey, so the order is pinned here and nowhere else.
    [Fact]
    public async Task TheImageArchivePickerOffersTheNamesInTheOrderThatTheJourneyAsksForThem()
    {
        var picker = NativeSmokeRuntime.CreateImageArchivePicker();
        var offered = new List<string>();
        for (var i = 0; i < 11; i++)
            offered.Add((await picker.PickAsync(default))!.FileName);

        Assert.Equal(
        [
            NativeSmokeRuntime.ImageLoadOkName, NativeSmokeRuntime.ImageLoadOkName, NativeSmokeRuntime.ImageLoadRefusedName,
            NativeSmokeRuntime.ImageLoadOtherArchitectureName, NativeSmokeRuntime.ImageLoadLowDiskName,
            NativeSmokeRuntime.ImageLoadSlowName, NativeSmokeRuntime.ImageLoadFailName, NativeSmokeRuntime.ImageLoadCancelName,
            NativeSmokeRuntime.ImageLoadOkName, NativeSmokeRuntime.ImageLoadTaggedName, NativeSmokeRuntime.ImageLoadReadFailName
        ], offered);
    }

    [Fact]
    public async Task TheFakeStagingGivesEachArchiveOfTheJourneyItsOwnBehaviorAndRecordsWhenTheFileIsLetGo()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ImageLoadArgument]);
        var staging = fake.CreateImageLoadStaging();
        static ImageLoadRequest Named(string name) => new("smoke://picked/" + name, name, 1024 * 1024);
        int Count(string entry) => fake.Trace.Split(',').Count(e => e == entry);

        var refused = await staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadRefusedName), null, default);
        Assert.Null(refused.Check);
        Assert.Equal(ImageArchiveRefusal.SeveralImages, refused.Refusal!.Reason);

        using (var other = (await staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadOtherArchitectureName), null, default)).Check!)
        {
            Assert.Equal(ArchitectureSupport.NotSupported, other.Facts.ThisPc);
            Assert.Equal("arm64", other.Facts.Architecture);
        }
        Assert.Equal(1, Count("owned:image-check-release"));

        // Only the archive that is made not to fit is short of room, and only on the drive that the fake measures.
        using (var fits = (await staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadOkName), null, default)).Check!)
        {
            Assert.True((await staging.MeasureDiskSpaceAsync(fits, @"C:\", default)).IsEnough);
            Assert.Equal(["smoke/example:latest"], fits.Facts.Tags);
        }
        using (var tight = (await staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadLowDiskName), null, default)).Check!)
            Assert.False((await staging.MeasureDiskSpaceAsync(tight, @"C:\", default)).IsEnough);

        using (var tagged = (await staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadTaggedName), null, default)).Check!)
            Assert.Equal([NativeSmokeRuntime.OwnedPullReference], tagged.Facts.Tags);

        // The first check of the slow archive waits for the person to stop it. The next one ends by itself.
        using var stop = new CancellationTokenSource();
        var slow = staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadSlowName), null, stop.Token);
        Assert.False(slow.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow);
        Assert.Equal(1, Count("owned:image-check-stop"));
        using (var again = (await staging.CheckAsync(Named(NativeSmokeRuntime.ImageLoadSlowName), null, default)).Check!)
            Assert.NotNull(again);

        // Every check that was accepted was let go of once, and none twice.
        Assert.Equal(5, Count("owned:image-check-release"));
        Assert.Equal(0, Count("owned:image-check-released-twice"));
        Assert.Equal(0, Count("owned:image-stage"));
    }

    [Fact]
    public void NativeSmokeImageTagRunsAlone()
    {
        var error = Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ImageTagArgument, NativeSmokeRuntime.EventsArgument]));
        Assert.StartsWith(
            "The image-tag native smoke scenario runs alone.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeImageTagJourneyIsPinned()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");

        Assert.Contains("[switch] $ImageTag", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-image-tag", script, StringComparison.Ordinal);
        foreach (var scenario in new[]
                 {
                     "collision", "already-tagged", "alias success", "stale-plan",
                     "uncertain outcome", "Enter in the name box", "long spelling of a held name",
                     "long spelling already on the image", "long spelling of a free name"
                 })
            Assert.Contains(scenario, script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PASS: local tag cancel", script, StringComparison.Ordinal);

        // The journey also runs in the pseudo-locale, where every text of the app is a transformed one: a name that is looked
        // for must be the transformed text, so no resource is read without Get-ExpectedUiText.
        foreach (var function in new[]
                 {
                     "function Open-ImageTagDialog(", "function Assert-ImageTagReviewStep(",
                     "function Invoke-ImageTagReview(", "function Assert-ImageTagJourney {"
                 })
        {
            var body = FunctionBody(script, function);
            Assert.Equal(
                Regex.Count(body, "Get-ResourceValue", RegexOptions.CultureInvariant),
                Regex.Count(body, @"Get-ExpectedUiText \(Get-ResourceValue", RegexOptions.CultureInvariant));
        }

        // What the page does for a person who presses Enter or double-clicks: the first button is waited for, and Enter is
        // pressed on the element that has the focus.
        var journey = FunctionBody(script, "function Assert-ImageTagJourney {");
        Assert.Contains("Invoke-ImageTagReview 'cancel'", journey, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(journey, @"Send-ImageTagEnter\r?\n", RegexOptions.CultureInvariant));
        Assert.Contains("Assert-ConsentFocusedId 'ImageTagTarget' 'the name box before Enter'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-ImageTagReviewStep $freeListed 'long spelling of a free name' -Listed", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-ImageListShowsName 'podwin-long' 'latest'", journey, StringComparison.Ordinal);
        // A result of the page has a Close button with the AutomationId of the Close button of a dialog: it is closed before a
        // dialog is closed with Close.
        var closedOutcome = journey.IndexOf("Close-ImagesOutcome 'alias success'", StringComparison.Ordinal);
        Assert.True(closedOutcome > 0 &&
            journey.IndexOf("Open-ImageTagDialog $heldLong", StringComparison.Ordinal) > closedOutcome);
        Assert.Contains("Find-OutcomeCloseButton $bar", FunctionBody(script, "function Close-ImagesOutcome("),
            StringComparison.Ordinal);
        var review = FunctionBody(script, "function Invoke-ImageTagReview(");
        Assert.Contains("elseif ($elapsed -lt 150)", review, StringComparison.Ordinal);
        Assert.Contains("Add local tag to come on after the hold", review, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagesHarnessPinsPseudoLocaleMenuFocusAndSingleLineHeaders()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var pseudo = FunctionBody(source, "function Assert-PseudoLocaleImageEnvironmentFit {");
        Assert.Contains("$smokeRow = Get-SelectionItemFromAncestor", pseudo, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'pseudo image details' 'ImagesRowActions_' -OpenerPrefix -GoneId 'ImageDetailsTabs'",
            pseudo, StringComparison.Ordinal);
        Assert.Contains("PASS: qps-ploc Image details opened from the row menu, closed, and restored focus to its row menu button.",
            pseudo, StringComparison.Ordinal);

        // The row itself is checked with the long text once its details are closed: name, identifier and actions whole and
        // in reading order, no squeezed cell, no overlap. A call that is only commented out doesn't count.
        var code = FunctionBody(HarnessSource.ReadOutputCode().ReplaceLineEndings("\n"),
            "function Assert-PseudoLocaleImageEnvironmentFit {");
        var detailsClosed = code.IndexOf("Close-Dialog 'pseudo image details'", StringComparison.Ordinal);
        var rowChecked = code.IndexOf(
            "Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader' $imageList $cellRow", StringComparison.Ordinal);
        Assert.True(detailsClosed > 0 && rowChecked > detailsClosed,
            "The pseudo-locale Images check looks at the row's own cells after the details dialog closed.");

        var headers = FunctionBody(source, "function Assert-ImageHeaderSingleLine(");
        Assert.Contains("$singleLineMaxDip = 24 * $HeaderScale.Text", headers,
            StringComparison.Ordinal);
        Assert.Contains("Where-Object { $_.Value -gt $singleLineMaxDip }", headers,
            StringComparison.Ordinal);
        Assert.Contains("if ($wrapped.Count -gt 0)", headers, StringComparison.Ordinal);
        Assert.Contains("throw \"Images headers exceeded one caption line:", headers,
            StringComparison.Ordinal);
        Assert.Contains("MEASURED: Images headers single-line limit=", headers,
            StringComparison.Ordinal);
        Assert.Contains("PASS: every ImagesColumn header rendered on one line within the caption-line height limit.",
            headers, StringComparison.Ordinal);
        var alignment = FunctionBody(source, "function Assert-InventoryHeaderColumnsAligned(");
        Assert.Equal(1, alignment.Split("Get-NativeScale").Length - 1);
        Assert.Contains("Assert-ImageHeaderSingleLine $imageHeaderLineHeights $headerScale",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$imageHeaderLineHeights[$column.Header] =\n" +
            "                $headerBounds.Height / $headerScale.Rasterization",
            alignment, StringComparison.Ordinal);

        var large = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains("Assert-PinnedInventory 'Images' 'ImageInventoryHeader' 'ImageInventory'",
            large, StringComparison.Ordinal);
        Assert.Contains("Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader'", source,
            StringComparison.Ordinal);
    }
    [Fact]
    public void ImagePullHarnessPinsSignpostBoundsAndCapture()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains("Wait-ForUi { By-Id 'ImagePullSignpost' }", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body,
            @"Wait-ForUi \{ By-Id 'ImagePullSignpost' \}", RegexOptions.CultureInvariant));
        Assert.Contains("$dialogCardBounds = $dialogParts.Host.Current.BoundingRectangle",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("$dialogParts.Root.Current.BoundingRectangle", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $signpost $dialogCardBounds 'the image pull signpost in the dialog card' -UseRoundingTolerance",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$overlaps = Assert-ImagePullSignpostNoOverlap `\n" +
            "        $signpostBounds $referenceBounds $reviewBounds $closeBounds",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "overlaps=$($overlaps.Reference),$($overlaps.Review),$($overlaps.Close).",
            body, StringComparison.Ordinal);
        Assert.Contains("MEASURED: image pull signpost card=$dialogCardBounds;", body,
            StringComparison.Ordinal);
        Assert.Contains("PASS: image pull signpost is fully inside the dialog card and does not overlap the reference box or dialog buttons.",
            body, StringComparison.Ordinal);
        Assert.Contains("uniqueTops.Count -lt 2", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body,
            @"Save-DetailsScreenshot 'image-pull-signpost'", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("Save-DetailsScreenshot 'image-pull-signpost-light'", body,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$overlapsReference =",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("$overlapsButtons =",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImagePullHarnessPinsRealOverlapCallByAst()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePullSignpostNoOverlap"],
            """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $journey = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Assert-ImagePullJourney'
            }, $true)
            if (-not $journey) { throw 'Assert-ImagePullJourney was not found.' }
            $assignments = @($journey.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $node.Left.Extent.Text -ceq '$overlaps'
            }, $true))
            if ($assignments.Count -ne 1) {
                throw "Expected one overlap result assignment, found $($assignments.Count)."
            }
            $commands = @($assignments[0].Right.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Assert-ImagePullSignpostNoOverlap'
            }, $true))
            if ($commands.Count -ne 1) {
                throw "Expected the real overlap call, found $($commands.Count)."
            }
            $members = @($journey.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.MemberExpressionAst] -and
                    $node.Expression.Extent.Text -ceq '$overlaps'
            }, $true) | ForEach-Object { $_.Member.Value } | Sort-Object)
            [pscustomobject]@{
                Arguments = @($commands[0].CommandElements | Select-Object -Skip 1 |
                    ForEach-Object { $_.Extent.Text })
                Members = $members
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull overlap AST pin failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
            ["$signpostBounds", "$referenceBounds", "$reviewBounds", "$closeBounds"],
            document.RootElement.GetProperty("Arguments").EnumerateArray()
                .Select(value => value.GetString()));
        Assert.Equal(
            ["Close", "Reference", "Review"],
            document.RootElement.GetProperty("Members").EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Fact]
    public async Task ImagePullHarnessPinsVisibleBoundsToleranceDelegationByAst()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-VisibleBounds", "Test-BoundsInViewport", "Test-RectInside"],
            """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $visible = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Test-VisibleBounds'
            }, $true)
            if (-not $visible) { throw 'Test-VisibleBounds was not found.' }
            $commands = @($visible.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Test-BoundsInViewport'
            }, $true))
            if ($commands.Count -ne 1) {
                throw "Expected one bounds helper call, found $($commands.Count)."
            }
            $returns = @($visible.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.ReturnStatementAst]
            }, $true) | ForEach-Object { $_.Extent.Text } | Sort-Object)
            [pscustomobject]@{
                Arguments = @($commands[0].CommandElements | Select-Object -Skip 1 |
                    ForEach-Object { $_.Extent.Text })
                Returns = $returns
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Visible bounds delegation AST pin failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
            ["$bounds", "$ViewportRect", "-UseRoundingTolerance:$UseRoundingTolerance"],
            document.RootElement.GetProperty("Arguments").EnumerateArray()
                .Select(value => value.GetString()));
        Assert.Equal(
            ["return $false", "return Test-BoundsInViewport $bounds $ViewportRect -UseRoundingTolerance:$UseRoundingTolerance"],
            document.RootElement.GetProperty("Returns").EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Fact]
    public async Task ImagePullSignpostRoundingToleranceRejectsOutsideBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-BoundsInViewport", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $card = [System.Windows.Rect]::new(685, 411, 549, 150)
            [pscustomobject]@{
                OnePixelStrict = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(686, 534, 549, 16)) $card
                OnePixelTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(686, 534, 549, 16)) $card -UseRoundingTolerance
                TwoPixelsRightTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(687, 534, 549, 16)) $card -UseRoundingTolerance
                TwoPixelsBottomTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(685, 545, 549, 18)) $card -UseRoundingTolerance
                EmptyStrict = Test-BoundsInViewport ([System.Windows.Rect]::Empty) $card
                EmptyTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::Empty) $card -UseRoundingTolerance
                InsideStrict = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(685, 534, 549, 16)) $card
                InsideTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(685, 534, 549, 16)) $card -UseRoundingTolerance
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull tolerance behavior failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("OnePixelStrict").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OnePixelTolerant").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TwoPixelsRightTolerant").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TwoPixelsBottomTolerant").GetBoolean());
        Assert.False(document.RootElement.GetProperty("EmptyStrict").GetBoolean());
        Assert.False(document.RootElement.GetProperty("EmptyTolerant").GetBoolean());
        Assert.True(document.RootElement.GetProperty("InsideStrict").GetBoolean());
        Assert.True(document.RootElement.GetProperty("InsideTolerant").GetBoolean());
    }

    [Fact]
    public async Task ImagePullSignpostOverlapGuardRejectsSyntheticIntersection()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePullSignpostNoOverlap"],
            """
            Add-Type -AssemblyName WindowsBase
            $cases = @(
                @(
                    [System.Windows.Rect]::new(0, 0, 10, 10),
                    [System.Windows.Rect]::new(5, 5, 10, 10),
                    [System.Windows.Rect]::new(20, 20, 10, 10),
                    [System.Windows.Rect]::new(30, 30, 10, 10)),
                @(
                    [System.Windows.Rect]::new(0, 0, 10, 10),
                    [System.Windows.Rect]::new(20, 20, 10, 10),
                    [System.Windows.Rect]::new(5, 5, 10, 10),
                    [System.Windows.Rect]::new(30, 30, 10, 10)),
                @(
                    [System.Windows.Rect]::new(0, 0, 10, 10),
                    [System.Windows.Rect]::new(20, 20, 10, 10),
                    [System.Windows.Rect]::new(30, 30, 10, 10),
                    [System.Windows.Rect]::new(5, 5, 10, 10)))
            $caught = @()
            foreach ($case in $cases) {
                try {
                    Assert-ImagePullSignpostNoOverlap $case[0] $case[1] $case[2] $case[3] |
                        Out-Null
                    $caught += '<none>'
                }
                catch {
                    $caught += $_.Exception.Message
                }
            }
            [pscustomobject]@{ Caught = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull overlap guard failed: {run.Output}\n{run.Error}");
        Assert.Contains(
            "Image pull signpost overlaps dialog content: reference=True; review=False; close=False.",
            run.Output, StringComparison.Ordinal);
        Assert.Contains(
            "Image pull signpost overlaps dialog content: reference=False; review=True; close=False.",
            run.Output, StringComparison.Ordinal);
        Assert.Contains(
            "Image pull signpost overlaps dialog content: reference=False; review=False; close=True.",
            run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImagePullSignpostOverlapGuardRejectsEmptyBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePullSignpostNoOverlap"],
            """
            Add-Type -AssemblyName WindowsBase
            $empty = [System.Windows.Rect]::Empty
            $valid = [System.Windows.Rect]::new(0, 0, 10, 10)
            $cases = @(
                @($empty, $valid, $valid, $valid),
                @($valid, $empty, $valid, $valid),
                @($valid, $valid, $empty, $valid),
                @($valid, $valid, $valid, $empty))
            $caught = @()
            foreach ($case in $cases) {
                try {
                    Assert-ImagePullSignpostNoOverlap $case[0] $case[1] $case[2] $case[3] |
                        Out-Null
                    $caught += '<none>'
                }
                catch {
                    $caught += $_.Exception.Message
                }
            }
            [pscustomobject]@{ Caught = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull empty bounds guard failed: {run.Output}\n{run.Error}");
        foreach (var name in new[] { "signpost", "reference", "review", "close" })
            Assert.Contains(
                $"Image pull signpost overlap check requires positive {name} bounds.",
                run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImageHeaderGuardRejectsSyntheticWrappedHeader()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImageHeaderSingleLine"],
            """
            try {
                Assert-ImageHeaderSingleLine `
                    ([ordered]@{ Repository = 19.0; Actions = 24.1 }) `
                    ([pscustomobject]@{ Text = 1.0 })
                $caught = '<none>'
            }
            catch {
                $caught = $_.Exception.Message
            }
            [pscustomobject]@{ Caught = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image header guard failed: {run.Output}\n{run.Error}");
        Assert.Contains("MEASURED: Images headers single-line limit=24 DIP;", run.Output,
            StringComparison.Ordinal);
        Assert.Contains(
            "Images headers exceeded one caption line: Actions=24.1DIP; limit=24 DIP.",
            run.Output, StringComparison.Ordinal);
    }
    [Fact]
    public void ImagePullHarnessPinsTruthfulContainersStaleWarning()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains(
            "Select-Navigation 'NavigateContainers' 'Containers after owned image pull'",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$containersStale = Get-ExpectedUiText (Get-ResourceValue 'ContainersStaleSnapshotAfterPull')",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$pullStaleWarning.Current.Name.StartsWith($containersStalePrefix,",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "if ([string]::IsNullOrWhiteSpace($pullStaleWarning.Current.Name))",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Select-Navigation 'NavigateContainers' 'Containers after owned image pull'\n" +
            "    Select-Navigation",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedImagePullJourneyDisconnectsBeforeConnectingTheOwnedSession()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");
        var externalConnect = journey.IndexOf("Assert-Calls 2 $externalConnectTrace", StringComparison.Ordinal);
        var disconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", externalConnect, StringComparison.Ordinal);
        var cleared = journey.IndexOf("PASS: ImagePull Disconnect cleared the external picker selection.",
            disconnect, StringComparison.Ordinal);
        var connect = journey.IndexOf("Invoke-Button 'ConnectButton'", cleared, StringComparison.Ordinal);
        var switched = journey.IndexOf("Assert-Calls 2 $switchTrace", connect, StringComparison.Ordinal);

        Assert.DoesNotContain(-1, new[] { externalConnect, disconnect, cleared, connect, switched });
        Assert.True(new[] { externalConnect, disconnect, cleared, connect, switched }
            .Zip(new[] { externalConnect, disconnect, cleared, connect, switched }.Skip(1))
            .All(pair => pair.First < pair.Second));
        var accent = FunctionBody(source, "function Measure-CommandPaletteAccentFill([string] $Theme) {");
        Assert.Contains(
            "Close-Dialog 'Command palette accent reference' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'",
            accent, StringComparison.Ordinal);
        var accentUse = journey.IndexOf(
            "$lightAccentFill = Measure-CommandPaletteAccentFill 'Light'", StringComparison.Ordinal);
        var pullReferenceOpen = journey.IndexOf(
            "$pullReference = Open-ImagePullDialog $reference", accentUse, StringComparison.Ordinal);
        Assert.True(accentUse >= 0 && pullReferenceOpen > accentUse);
    }

    [Fact]
    public async Task CommandPaletteAccentAnchorFocusIsAssertedBeforeTheChord()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Measure-CommandPaletteAccentFill"],
            """
            $global:paletteEvents = [Collections.Generic.List[string]]::new()
            class PaletteFocusAnchor {
                SetFocus() { $global:paletteEvents.Add('set-focus') }
            }
            function Wait-ForUi([scriptblock] $Predicate, [string] $Description) {
                if ($Description -like '*accent anchor') { return [PaletteFocusAnchor]::new() }
                [pscustomobject]@{}
            }
            function Assert-FocusedId([string] $Id, [string] $Description) {
                $global:paletteEvents.Add('assert-focus')
            }
            function Send-Chord([uint16[]] $Modifiers, [uint16] $Key) {
                $global:paletteEvents.Add('send-chord')
            }
            function Measure-DialogButtonFill { [pscustomobject]@{} }
            function Close-Dialog {}

            $function = (Get-Command Measure-CommandPaletteAccentFill).ScriptBlock.Ast
            $focus = @($function.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
                    $node.Member.Value -ceq 'SetFocus'
            }, $true))
            $asserts = @($function.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Assert-FocusedId'
            }, $true))
            $chords = @($function.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Send-Chord'
            }, $true))
            if ($focus.Count -ne 1 -or $asserts.Count -ne 1 -or $chords.Count -ne 1) {
                throw "Expected one SetFocus, focus assertion, and chord; found $($focus.Count), $($asserts.Count), $($chords.Count)."
            }
            if ($focus[0].Extent.StartOffset -ge $asserts[0].Extent.StartOffset -or
                $asserts[0].Extent.StartOffset -ge $chords[0].Extent.StartOffset) {
                throw 'The palette focus assertion must run after SetFocus and before Send-Chord.'
            }

            $null = Measure-CommandPaletteAccentFill 'Light'
            $actual = $global:paletteEvents -join ','
            if ($actual -cne 'set-focus,assert-focus,send-chord') {
                throw "Unexpected palette focus sequence: $actual"
            }
            """);

        Assert.True(run.ExitCode == 0, $"Palette focus ordering failed: {run.Output}\n{run.Error}");
    }

    [Fact]
    public void OwnedImagePullJourneyDeclinesThenConfirmsAndListsOnlyTheFixtureThroughTheFake()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains("$reference = 'example.invalid/podwin/pulled:fixture'", journey, StringComparison.Ordinal);
        Assert.Contains("$pullTrace = \"$connectTrace,owned:image-pull\"", journey, StringComparison.Ordinal);
        Assert.Contains("$refreshTrace = \"$pullTrace,gate:Inventory,info,owned:containers,owned:images\"", journey,
            StringComparison.Ordinal);
        Assert.Contains(
            "$expectedReviewName = Get-ExpectedUiText (Get-ResourceValue 'ImagePullDialog.PrimaryButtonText')",
            journey, StringComparison.Ordinal);
        Assert.Contains("Get-ExpectedUiText (", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ImagePullReference.AutomationProperties.HelpText'", journey,
            StringComparison.Ordinal);

        var consent = journey.IndexOf(
            "Visible-Name $pullConsentTitle } 'pull consent title'", StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", consent, StringComparison.Ordinal);
        var declineTrace = journey.IndexOf("Assert-Calls 2 $connectTrace", decline, StringComparison.Ordinal);
        var declinedStatus = journey.IndexOf(
            "if (By-Name $pullCompleted) { throw 'Declined pull reported completion.' }",
            declineTrace, StringComparison.Ordinal);
        var declinedRead = journey.IndexOf("$null = Read-OwnedStatus $declinedMessage 'declined check state (before the confirmed pull)'",
            declinedStatus, StringComparison.Ordinal);
        var confirm = journey.IndexOf("'pull consent title (confirm)'", declinedRead, StringComparison.Ordinal);
        var confirmButton = journey.IndexOf("Invoke-Button 'PrimaryButton'", confirm, StringComparison.Ordinal);
        var completion = journey.IndexOf("'pull completion status'", confirmButton, StringComparison.Ordinal);
        var pullTrace = journey.IndexOf("Assert-Calls 2 $pullTrace", completion, StringComparison.Ordinal);
        var absentBeforeRefresh = journey.IndexOf("if (By-Name 'example.invalid/podwin/pulled') { throw 'The pulled image appeared before inventory was refreshed.' }",
            pullTrace, StringComparison.Ordinal);
        var refresh = journey.IndexOf("Invoke-Button 'ImagesOutcomeRefresh'", absentBeforeRefresh, StringComparison.Ordinal);
        var refreshTrace = journey.IndexOf("Assert-Calls 2 $refreshTrace", refresh, StringComparison.Ordinal);
        var imageList = journey.IndexOf("Assert-InventoryViewport 'ImageInventory'", refreshTrace, StringComparison.Ordinal);
        var withinList = journey.IndexOf("Test-VisibleBounds $element $imageList.Current.BoundingRectangle", imageList, StringComparison.Ordinal);
        var rowVisible = journey.IndexOf("Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'pulled image row'",
            withinList, StringComparison.Ordinal);
        var shown = journey.IndexOf("Write-Host \"PASS: image pull declined without dispatch, then confirmed, completed, and listed after refresh; $refreshTrace\"",
            rowVisible, StringComparison.Ordinal);
        int[] steps = [consent, decline, declineTrace, declinedStatus, declinedRead, confirm, confirmButton, completion,
            pullTrace, absentBeforeRefresh, refresh, refreshTrace, imageList, withinList, rowVisible, shown];
        Assert.DoesNotContain(-1, steps);
        Assert.True(steps.Zip(steps.Skip(1)).All(pair => pair.First < pair.Second),
            "image pull steps must run in the harness order: decline, dispatch-free check, declined status, confirm, completion, absent, refresh, on-screen");
        Assert.DoesNotContain("Invoke-Button 'RefreshButton'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellSnapshotStaleAfterPull'", journey,
            StringComparison.Ordinal);
        Assert.Contains("-not $status -or $status.Current.IsOffscreen", journey, StringComparison.Ordinal);

        var fake = File.ReadAllText(RepoFile("src", "PodWin.App", "NativeSmokeRuntime.cs")).ReplaceLineEndings("\n");
        Assert.Contains("internal const string OwnedPullReference = \"example.invalid/podwin/pulled:fixture\";", fake,
            StringComparison.Ordinal);
        Assert.Contains("private sealed class OwnedOwner(NativeSmokeRuntime fixture) : ISessionOwner, IImagePullOwner", fake,
            StringComparison.Ordinal);
        var pullStart = fake.IndexOf("private void PullOwnedImage(", StringComparison.Ordinal);
        var pullEnd = fake.IndexOf("private sealed class OwnedOwner", pullStart, StringComparison.Ordinal);
        Assert.True(pullStart >= 0 && pullEnd > pullStart, "the fake pull must stay in PullOwnedImage");
        var pullBody = fake[pullStart..pullEnd];
        var reject = pullBody.IndexOf("if (request != new ImagePullRequest(OwnedPullReference))", StringComparison.Ordinal);
        var record = pullBody.IndexOf("trace.Add(\"owned:image-pull\");", StringComparison.Ordinal);
        Assert.True(reject >= 0 && record > reject, "the fake must reject any other reference before it records the pull");
        Assert.Contains("throw new InvalidOperationException(\"Native smoke accepts one synthetic pull reference.\");", pullBody,
            StringComparison.Ordinal);
        Assert.Contains("ownedImagePulled ? pulledImageList : \"\"", fake, StringComparison.Ordinal);

        var appSources = Directory.EnumerateFiles(RepoFile("src", "PodWin.App"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith($"{Path.DirectorySeparatorChar}NativeSmokeRuntime.cs", StringComparison.OrdinalIgnoreCase));
        foreach (var path in appSources)
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("example.invalid/podwin/pulled", text, StringComparison.Ordinal);
            Assert.DoesNotContain("owned:image-pull", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AResultCutOffAtItsBottomEdgeFailsTheBottomEdgeCheck()
    {
        // wave1c-t200: the failed pull's refresh button ends at 918 px and the visible part of the bar at 922. A whole bar
        // ends 38 px below the button (18 DIP of padding and the border). Twelve DIP at 2x are the least that must show.
        // A button beside the text, as InfoBar lays out a short result at 100% text, has 8 DIP under it, and 6 are the least
        // there. The check knows which one it reads only from the text of the result.
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-OutcomeBottomEdgeOnScreen", "Get-OutcomeBottomGap", "Save-OutcomeTimeoutScreenshot"],
            """
            Add-Type -AssemblyName WindowsBase
            function Write-Host { }
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0; Rasterization = 2.0 } }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                if (-not (& $Condition)) { throw "Timed out waiting for $Description." }
            }
            function New-Element([double] $Top, [double] $Bottom) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(0, $Top, 100, $Bottom - $Top) } }
            }
            $script:found = @{}
            $script:text = $null
            function By-Id([string] $Id) { $script:found[$Id] }
            function Find-DescendantByExactName($Bar, [string] $Name) { $script:text }
            function Try-Check($Bar, $Refresh, $Text = $null, [string] $Message = '') {
                $script:found = @{ ImagesOutcome = $Bar; ImagesOutcomeRefresh = $Refresh }
                $script:text = $Text
                try {
                    if ($Message) { Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' 'failed pull' $Message }
                    else { Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' 'failed pull' }
                    'passed'
                }
                catch { $_.Exception.Message }
            }
            $refresh = New-Element 830 918
            # One line of text with the button beside it: the button starts above the end of the text.
            $line = New-Element 700 740
            $besideButton = New-Element 690 754
            [pscustomobject]@{
                Cut = Try-Check (New-Element 443 922) $refresh
                OneBelowTheLeastThatMustShow = Try-Check (New-Element 443 941) $refresh
                TheLeastThatMustShow = Try-Check (New-Element 443 942) $refresh
                Whole = Try-Check (New-Element 443 956) $refresh
                NoBar = Try-Check $null $refresh
                NoButton = Try-Check (New-Element 443 956) $null
                BesideWhole = Try-Check (New-Element 640 770) $besideButton $line 'M'
                BesideTheLeastThatMustShow = Try-Check (New-Element 640 766) $besideButton $line 'M'
                BesideOneBelow = Try-Check (New-Element 640 765) $besideButton $line 'M'
                BesideWithoutItsText = Try-Check (New-Element 640 770) $besideButton
                BelowTheTextCutLikeBeside = Try-Check (New-Element 443 934) $refresh (New-Element 760 800) 'M'
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Bottom edge check run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string timeout = "Timed out waiting for the bottom edge of the failed pull result on screen below its refresh button.";
        Assert.Equal(timeout, result.GetProperty("Cut").GetString());
        Assert.Equal(timeout, result.GetProperty("OneBelowTheLeastThatMustShow").GetString());
        Assert.Equal("passed", result.GetProperty("TheLeastThatMustShow").GetString());
        Assert.Equal("passed", result.GetProperty("Whole").GetString());
        Assert.Equal(timeout, result.GetProperty("NoBar").GetString());
        Assert.Equal(timeout, result.GetProperty("NoButton").GetString());
        // Beside the text, 8 DIP (16 px) are whole, and 6 DIP (12 px) are the least. Without the text, the layout is not
        // known, and the button is taken as below it.
        Assert.Equal("passed", result.GetProperty("BesideWhole").GetString());
        Assert.Equal("passed", result.GetProperty("BesideTheLeastThatMustShow").GetString());
        Assert.Equal(timeout, result.GetProperty("BesideOneBelow").GetString());
        Assert.Equal(timeout, result.GetProperty("BesideWithoutItsText").GetString());
        // A button below its text still needs 12 DIP, with the text given.
        Assert.Equal(timeout, result.GetProperty("BelowTheTextCutLikeBeside").GetString());
    }

    [Fact]
    public void OwnedImagePullFailureAndCancelContractIsPinnedThroughTheHarnessAndFake()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains("$failTrace = \"$refreshTrace,owned:image-pull-fail\"", journey, StringComparison.Ordinal);
        Assert.Contains("$cancelTrace = \"$failTrace,owned:image-pull-cancel\"", journey, StringComparison.Ordinal);
        Assert.Contains("$finalTrace = \"$cancelTrace,gate:Inventory,info,owned:containers,owned:images\"", journey,
            StringComparison.Ordinal);

        Assert.Contains(
            "$completed = $pullCompleted", journey, StringComparison.Ordinal);
        Assert.Contains(
            "$failedNotice = (Get-OutcomeText 'ImagePullFailed') + ' ' + $refreshNeeded",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$canceledStatus = (Get-OutcomeText 'ImagePullCanceled') + ' ' + $refreshNeeded",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("$failedStatus", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("the image pull failure status", journey, StringComparison.Ordinal);

        int Step(string needle, int from)
        {
            var index = from < 0 ? -1 : journey.IndexOf(needle, from, StringComparison.Ordinal);
            Assert.True(index >= 0, $"the harness must still contain, in order: {needle}");
            return index;
        }

        var completedOutcome = Step(
            "Assert-OperationOutcome 'ImagesOutcome' 'Success' $pullCompleted $refreshNeeded 'completed pull' -OffersRefresh", 0);
        var framingFocus = Step("$null = Wait-InViewport { By-Id 'ImagesPullOpenButton' } 'the Pull image button in the completed framing'", completedOutcome);
        var framingJoint = Step("'the Pull image button and result notice share one viewport'", framingFocus);
        var completedShot = Step("Save-DetailsScreenshot 'image-pull-completed'", framingJoint);
        var completedCalls = Step("Assert-Calls 2 $pullTrace", completedShot);
        var failBox = Step("Open-ImagePullDialog 'example.invalid/podwin/failing:fixture'", completedCalls);
        var failConsent = Step("'pull consent title (failure)'", failBox);
        var failNotice = Step(
            "Assert-OperationOutcome 'ImagesOutcome' 'Error' $operationFailedTitle $failedNotice 'failed pull' -OffersRefresh",
            failConsent);
        var failEdge = Step(
            "if ((Get-OutcomeFramingNow $failedPullFraming) -eq 'Legacy' -and -not $PseudoLocale) {", failNotice);
        var failStatus = Step("'the duplicate stale inventory sentence hidden behind the failed pull outcome'", failEdge);
        var failCalls = Step("Assert-Calls 2 $failTrace", failStatus);
        var failNoCompletion = Step("if (By-Name $completed) { throw 'A failed pull reported completion.' }", failCalls);
        var cancelBox = Step("Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'", failNoCompletion);
        var declineConsent = Step("'pull consent title (decline before cancel)'", cancelBox);
        var declineNotice = Step("-not (By-Id 'ImagesOutcome') -and -not (By-Name $failedNotice)", declineConsent);
        var declineMessage = Step("'the declined new pull draft leaves no stale outcome'", declineNotice);
        var declineCalls = Step("Assert-Calls 2 $failTrace", declineMessage);
        var cancelConfirm = Step("'pull consent title (cancel)'", declineCalls);
        var cancelProgress = Step(
            "Wait-ForUi { By-NamePrefix $progressPrefix } 'the in-flight pull progress'",
            cancelConfirm);
        var clearedNotice = Step("'the previous pull failure notice cleared on the confirmed retry'", cancelProgress);
        var inProgressShot = Step("Save-DetailsScreenshot 'image-pull-in-progress'", clearedNotice);
        var cancelInvoke = Step("Invoke-Button 'ImagePullCancel'", inProgressShot);
        var cancelStatus = Step("Wait-ForUi { By-Name $canceledStatus } 'the shipped cancellation status'", cancelInvoke);
        var cancelAbsent = Step("throw 'The previous pull failure notice reappeared after the cancellation settled.'", cancelStatus);
        var canceledShot = Step("Save-DetailsScreenshot 'image-pull-canceled'", cancelAbsent);
        var cancelCalls = Step("Assert-Calls 2 $cancelTrace", canceledShot);
        var cancelNoCompletion = Step("if (By-Name $completed) { throw 'A canceled pull reported completion.' }", cancelCalls);
        var finalRefresh = Step("Invoke-Button 'ImagesRefreshButton'", cancelNoCompletion);
        var finalCalls = Step("Assert-Calls 2 $finalTrace", finalRefresh);
        var notListed = Step("if ((By-Name 'example.invalid/podwin/failing') -or (By-Name 'example.invalid/podwin/cancelable')) {", finalCalls);
        var shown = Step("Write-Host \"PASS: failed pull showed the honest error", notListed);
        int[] steps = [completedOutcome, framingFocus, framingJoint, completedShot, completedCalls, failBox, failConsent,
            failNotice, failEdge, failStatus, failCalls, failNoCompletion, cancelBox, declineConsent, declineNotice,
            declineMessage, declineCalls, cancelConfirm, cancelProgress, clearedNotice, inProgressShot, cancelInvoke,
            cancelStatus, cancelAbsent, canceledShot, cancelCalls, cancelNoCompletion, finalRefresh, finalCalls, notListed, shown];
        Assert.True(steps.Zip(steps.Skip(1)).All(pair => pair.First < pair.Second),
            "completed framing, failure, decline, cancel, cleared-notice, absence, final refresh, and not-listed steps must run in harness order");
        Step("ImagePullProgress", completedOutcome);

        var fake = File.ReadAllText(RepoFile("src", "PodWin.App", "NativeSmokeRuntime.cs")).ReplaceLineEndings("\n");
        Assert.Contains("internal const string FailingPullReference = \"example.invalid/podwin/failing:fixture\";", fake,
            StringComparison.Ordinal);
        Assert.Contains("internal const string CancelablePullReference = \"example.invalid/podwin/cancelable:fixture\";", fake,
            StringComparison.Ordinal);
        var pullStart = fake.IndexOf("public async Task PullImageAsync(ImagePullRequest request", StringComparison.Ordinal);
        var pullEnd = fake.IndexOf("public void Terminate()", pullStart, StringComparison.Ordinal);
        Assert.True(pullStart >= 0 && pullEnd > pullStart, "the fake owner's PullImageAsync must be present");
        var owner = fake[pullStart..pullEnd];
        var failing = owner.IndexOf("if (request == new ImagePullRequest(FailingPullReference))", StringComparison.Ordinal);
        var cancelable = owner.IndexOf("if (request == new ImagePullRequest(CancelablePullReference))", failing + 1,
            StringComparison.Ordinal);
        var delegation = owner.IndexOf("fixture.PullOwnedImage(request, progress);", cancelable + 1, StringComparison.Ordinal);
        Assert.True(failing >= 0 && cancelable > failing && delegation > cancelable,
            "the failing and cancelable references must be handled before the success path");
        var failBlock = owner[failing..cancelable];
        var cancelBlock = owner[cancelable..delegation];
        var failRecord = failBlock.IndexOf("fixture.Record(\"owned:image-pull-fail\");", StringComparison.Ordinal);
        var failThrow = failBlock.IndexOf("throw new ImagePullException(", failRecord + 1, StringComparison.Ordinal);
        Assert.True(failRecord >= 0 && failThrow > failRecord,
            "the failing reference must record owned:image-pull-fail and then throw ImagePullException");
        Assert.Contains("try { await Task.Delay(Timeout.Infinite, cancellationToken); }", cancelBlock, StringComparison.Ordinal);
        var cancelRecord = cancelBlock.IndexOf("fixture.Record(\"owned:image-pull-cancel\");", StringComparison.Ordinal);
        var rethrow = cancelBlock.IndexOf("throw;", cancelRecord + 1, StringComparison.Ordinal);
        Assert.True(cancelRecord > 0 && rethrow > cancelRecord && cancelBlock.Contains("catch (OperationCanceledException)"),
            "the cancelable reference must record owned:image-pull-cancel from its token cancellation and rethrow");

        var boundary = File.ReadAllText(RepoFile("src", "PodWin.App", "OperationErrorBoundary.cs"));
        Assert.Contains("ImagePullException => \"OperationFailedImagePull\"", boundary, StringComparison.Ordinal);
    }
}
