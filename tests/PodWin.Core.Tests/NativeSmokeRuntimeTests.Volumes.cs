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
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public async Task DiscoveryThenInventoryThenFailureUsesProductionParserWithoutProcesses()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var environment = await client.DiscoverAsync(CancellationToken.None);
        Assert.True(environment.MeetsBaseline);
        var session = Assert.Single(environment.Sessions);
        Assert.Equal(new RuntimeSession(69, "UI smoke"), session);
        Assert.Equal(0, fake.InventoryReads);
        var inventory = await client.ReadInventoryAsync(session, CancellationToken.None);
        Assert.Equal("smoke-web", Assert.Single(inventory.Containers).Name);
        Assert.Equal(NativeSmokeRuntime.SmokeImageId, Assert.Single(inventory.Images).Id);
        Assert.Equal(2, fake.InventoryReads);
        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => client.ReadInventoryAsync(session, CancellationToken.None));
        Assert.Equal(5, failure.ExitCode);
        Assert.Equal(3, fake.InventoryReads);
        (string Title, string Message)? notice = null;
        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure),
            error => notice = OperationErrorBoundary.OperationFailureNotice(error, LocalizationTests.English));
        Assert.NotNull(notice);
        Assert.Equal("Operation failed", notice.Value.Title);
        Assert.Equal("WSLc reported a failure. Its outcome is unknown. Refresh the exact session before deciding whether to retry.",
            notice.Value.Message);
        var harness = HarnessSource.ReadOutput();
        Assert.Contains("Wait-ForUi { Visible-Name 'Operation failed' } 'visible failure notice'", harness);
        Assert.Contains("Assert-VisibleBounds (By-Name 'Operation failed')", harness);
    }

    [Fact]
    public async Task FixedVolumeListAndInspectUseTheProductionParsersWithoutInventoryReads()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var environment = await client.DiscoverAsync(default);
        var session = Assert.Single(environment.Sessions);

        var summary = Assert.Single(await client.ReadVolumesAsync(session, default));
        var inspect = await client.InspectVolumeAsync(session, summary.Name, default);

        Assert.Equal(NativeSmokeRuntime.SmokeVolumeName, summary.Name);
        Assert.Equal("4 GB", summary.Size);
        Assert.Equal(summary.Name, inspect.Name);
        Assert.Equal("synthetic-volume-option-secret", inspect.Options!["device"]);
        Assert.Equal("synthetic-volume-label-secret", inspect.Labels!["token"]);
        Assert.Equal("synthetic-volume-status-secret", inspect.Status!["owner"]);
        Assert.Equal(0, fake.InventoryReads);
        Assert.Equal("info,volumes,volume-inspect", fake.Trace);
    }

    [Fact]
    public async Task VolumesScenarioAllowsTheReconnectInventoryAfterTheDefaultThirdReadStillFails()
    {
        var defaultFake = NativeSmokeRuntime.FromArguments([]);
        var defaultClient = new WslcClient(defaultFake);
        var defaultSession = Assert.Single((await defaultClient.DiscoverAsync(default)).Sessions);
        await defaultClient.ReadInventoryAsync(defaultSession, default);
        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => defaultClient.ReadInventoryAsync(defaultSession, default));
        Assert.Equal(5, failure.ExitCode);
        Assert.Equal(3, defaultFake.InventoryReads);
        Assert.EndsWith("containers-fail", defaultFake.Trace, StringComparison.Ordinal);

        var volumesFake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var volumesClient = new WslcClient(volumesFake);
        var model = new MainViewModel(
            volumesClient, NullLogger<MainViewModel>.Instance, LocalizationTests.English, volumesFake);
        await model.DiscoverCommand.ExecuteAsync(null);
        var volumesSession = Assert.Single(model.Environment!.Sessions);
        var connection = new ConnectionService(volumesClient, new ScriptedDialogs(true, true), volumesFake);
        Assert.NotNull(await connection.ConnectAsync(volumesSession, default));
        connection.Disconnect();
        Assert.NotNull(await connection.ConnectAsync(volumesSession, default));

        Assert.Equal(4, volumesFake.InventoryReads);
        Assert.Equal(
            "gate:Discover,info,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images",
            volumesFake.Trace);
    }

    [Fact]
    public void VolumeDetailsCloseUsesADedicatedCompletedDialogToken()
    {
        var fake = new NativeSmokeRuntime();

        fake.RecordVolumeDetailsClosed();

        Assert.Equal("volume-details:closed", fake.Trace);
    }

    [Fact]
    public void VolumeMountpointCopyUsesOnlyTheFixtureSink()
    {
        var fake = new NativeSmokeRuntime();

        fake.CopyInspectText("/synthetic/volumes/smoke-volume");

        Assert.Equal("copy:volume-mountpoint", fake.Trace);
        var before = fake.Trace;
        Assert.Throws<InvalidOperationException>(() => fake.CopyInspectText("/sensitive/other"));
        Assert.Equal(before, fake.Trace);
    }

    [Fact]
    public void VolumeReconnectSelectsTheExactSessionBeforeConnect()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        source = source.ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        var disconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", StringComparison.Ordinal);
        var open = journey.IndexOf("Open-SessionFlyout", disconnect, StringComparison.Ordinal);
        var picker = journey.IndexOf("ExpandCollapsePattern", open, StringComparison.Ordinal);
        var select = journey.IndexOf("By-Name 'UI smoke'", open, StringComparison.Ordinal);
        var connect = journey.IndexOf("Invoke-Button 'ConnectButton'", open, StringComparison.Ordinal);

        Assert.True(disconnect >= 0 && open > disconnect);
        Assert.True(picker > open && select > picker);
        Assert.True(connect > select);
    }

    [Fact]
    public void VolumeHarnessPinsClearAndReconnectStateBeforeAnotherRefresh()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        source = source.ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        var reveal = journey.IndexOf("Invoke-Button 'VolumeDetailsReveal'", StringComparison.Ordinal);
        var firstClose = journey.IndexOf(
            "Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'",
            reveal, StringComparison.Ordinal);
        var firstClosed = journey.IndexOf(
            "$inspectTrace += ',volume-details:closed'", firstClose, StringComparison.Ordinal);
        var firstCalls = journey.IndexOf("Assert-Calls 3 $inspectTrace", firstClosed, StringComparison.Ordinal);
        var reopen = journey.IndexOf("reopened volume details", StringComparison.Ordinal);
        var secondClose = journey.IndexOf(
            "Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'",
            reopen, StringComparison.Ordinal);
        var secondClosed = journey.IndexOf(
            "$reopenedInspectTrace += ',volume-details:closed'", secondClose, StringComparison.Ordinal);
        var secondCalls = journey.IndexOf(
            "Assert-Calls 3 $reopenedInspectTrace", secondClosed, StringComparison.Ordinal);
        var rowOpen = journey.IndexOf(
            "Invoke-Button 'VolumesRowDetails_' -Prefix", secondCalls, StringComparison.Ordinal);
        var rowClose = journey.IndexOf(
            "Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix",
            rowOpen, StringComparison.Ordinal);
        var rowClosed = journey.IndexOf(
            "$rowInspectTrace += ',volume-details:closed'", rowClose, StringComparison.Ordinal);
        var rowCalls = journey.IndexOf(
            "Assert-Calls 3 $rowInspectTrace", rowClosed, StringComparison.Ordinal);
        var disconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", StringComparison.Ordinal);
        var reconnect = journey.IndexOf("$reconnectedTrace", StringComparison.Ordinal);

        Assert.True(reveal >= 0 && firstClose > reveal && firstClosed > firstClose &&
            firstCalls > firstClosed && reopen > firstCalls && secondClose > reopen &&
            secondClosed > secondClose && secondCalls > secondClosed &&
            rowOpen > secondCalls && rowClose > rowOpen && rowClosed > rowClose &&
            rowCalls > rowClosed && disconnect > rowCalls && reconnect > disconnect,
            "each volume close token must be awaited before the journey continues");
        Assert.Equal(5, Regex.Count(journey, @"\bvolume-details:closed\b"));
        Assert.DoesNotContain("\n    $phase =", journey, StringComparison.Ordinal);
        Assert.Contains("$script:phase = 'reopened volume details remain redacted'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesEmptyTitleNotRead'", journey,
            StringComparison.Ordinal);
        Assert.Contains("VolumeDetailsOverviewValue_Mountpoint", journey, StringComparison.Ordinal);
        Assert.Contains("VolumeDetailsOverviewCopy_Mountpoint", journey, StringComparison.Ordinal);
        Assert.Contains("copy:volume-mountpoint", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumeDetailsValuesRevealedAccessibleName'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumeDetailsRevealed'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'VolumeDetailsOptions'", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'VolumesReadInventory'", journey, StringComparison.Ordinal);
        Assert.Contains("$inventory = Wait-ForUi {", journey, StringComparison.Ordinal);
        Assert.Contains("$currentList = By-Id 'VolumeInventory'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$currentRows = @(Get-ListItems $currentList)", journey,
            StringComparison.Ordinal);
        Assert.Contains(
            "$_.Exception -isnot [System.Management.Automation.RuntimeException]",
            journey, StringComparison.Ordinal);
        Assert.Contains("$focusedId -eq 'VolumeInventory'", journey, StringComparison.Ordinal);
        Assert.Contains("$focusedId -like 'VolumesRow_*'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesCount'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesSortSizeLargest.Content'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesSortSizeSmallest.Content'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$largestFirst", journey, StringComparison.Ordinal);
        Assert.Contains("$smallestFirst", journey, StringComparison.Ordinal);
        Assert.Contains("'smoke-volume-002'", journey, StringComparison.Ordinal);
        // The count line is measured by its own step; NativeSmokeRuntimeTests.VolumesCaption pins where the journey calls it.
        var caption = FunctionBody(source, "function Assert-VolumesSnapshotCaption(");
        Assert.Contains("$captionEdgeDelta", caption, StringComparison.Ordinal);
        Assert.Contains("$captionHeightDip", caption, StringComparison.Ordinal);
        Assert.Contains("$singleLineMaxDip = 24 * $captionScale.Text", caption,
            StringComparison.Ordinal);
        Assert.Contains("volume caption window=", caption, StringComparison.Ordinal);
        Assert.Contains("$captionWindow.Width, $captionWindow.Height", caption,
            StringComparison.Ordinal);
        Assert.Contains("'VolumesInventoryStatus'", caption, StringComparison.Ordinal);
        Assert.Contains("name sort restored after volume size checks", journey,
            StringComparison.Ordinal);
        Assert.Contains("the smoke volume row after restoring name sort",
            journey, StringComparison.Ordinal);
        Assert.Contains("foreach ($card in Get-VolumeDetailsCards)",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'VolumesDetails'", journey, StringComparison.Ordinal);
        Assert.Contains("in-use volume deletion guard", journey, StringComparison.Ordinal);
        Assert.Contains("dark volume delete confirmation", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesDeleteTitle'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'CloseButton'", journey, StringComparison.Ordinal);
        Assert.Contains("volume-delete-confirm-dark", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 3 $volumeTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-PinnedInventory 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory'",
            journey, StringComparison.Ordinal);
        var pinned = FunctionBody(source, "function Assert-PinnedInventory(");
        Assert.Contains("$midpoint = Wait-ForUi {", pinned, StringComparison.Ordinal);
        Assert.Contains("$currentList = By-Id $ListId", pinned, StringComparison.Ordinal);
        Assert.Contains("$currentRow = Get-ListItems $currentList", pinned,
            StringComparison.Ordinal);
        Assert.Contains(
            "$_.Exception -isnot [System.Management.Automation.RuntimeException]",
            pinned, StringComparison.Ordinal);
        Assert.Contains("VolumesRowDetails_' -Prefix", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesEmptyTitleNotConnected'", journey,
            StringComparison.Ordinal);
        Assert.Contains("-not (By-Id 'VolumesDetails')", journey, StringComparison.Ordinal);
        var reconnectBlock = journey[reconnect..];
        var noRows = reconnectBlock.IndexOf(
            "not (By-Id 'VolumeInventory')", StringComparison.Ordinal);
        var calls = reconnectBlock.IndexOf(
            "Assert-Calls 5 $reconnectedTrace", StringComparison.Ordinal);
        Assert.True(noRows >= 0 && calls > noRows);
        Assert.Contains(
            "if ($Volumes) { $startInfo.Arguments = '--native-smoke-volumes' }",
            source, StringComparison.Ordinal);
    }

    // The rows of the Options, Labels and Status data cards are realized only near the visible part of the dialog, and an
    // element that is off screen has no rectangle to scroll to. At 900 x 640 and at 200% text a card below the visible
    // part has no row at all until a person has scrolled to it, which is where the reopened details timed out
    // (wave1g-t200, -Volumes -MinimumSize and -Volumes -PseudoLocale). The harness reads down the dialog a page at a
    // time until some of the card shows.
    [Fact]
    public async Task TheVolumeDetailsAreReadDownAPageAtATimeUntilTheCardShowsAndThenItsRowIsThere()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Get-VolumeDetailsCards", "Get-VolumeDetailsScroll", "Show-VolumeDetailsElement",
                "Show-VolumeDetailsValue", "Show-VolumeDetailsOverview"
            ],
            """
            $TimeoutSeconds = 5
            $script:log = [System.Collections.Generic.List[string]]::new()
            # Four pages of content: the overview, then the Options, Labels and Status data cards.
            $script:pages = @{
                VolumeDetailsOverviewValue_Mountpoint = 0; VolumeDetailsOptions = 1; VolumeDetailsLabels = 2
                VolumeDetailsInspectStatus = 3
            }
            $script:cardOfRow = @{
                VolumeDetailsOverviewValue_Mountpoint = 'VolumeDetailsOverviewValue_Mountpoint'
                VolumeDetailsOptionsValue_0 = 'VolumeDetailsOptions'; VolumeDetailsLabelsValue_0 = 'VolumeDetailsLabels'
                VolumeDetailsInspectStatusValue_0 = 'VolumeDetailsInspectStatus'
            }
            $script:page = 3
            $script:scrollable = $true
            function Start-Sleep { param([int] $Milliseconds) }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function New-Fake([int] $Page) {
                $element = [pscustomobject]@{ Page = $Page }
                $element | Add-Member ScriptProperty Current { [pscustomobject]@{ IsOffscreen = ($script:page -ne $this.Page) } }
                $element
            }
            # A heading is always there. A row is realized only while its card is on the page that the dialog shows.
            function By-Id([string] $Id) {
                if ($Id -eq 'VolumeDetailsStatus') { return New-Fake 0 }
                if ($script:cardOfRow.ContainsKey($Id)) {
                    $page = $script:pages[$script:cardOfRow[$Id]]
                    if ($script:page -eq $page) { return New-Fake $page }
                    return $null
                }
                New-Fake $script:pages[$Id]
            }
            $script:scrollPattern = [pscustomobject]@{}
            $script:scrollPattern | Add-Member ScriptProperty Current {
                [pscustomobject]@{ VerticallyScrollable = $script:scrollable; VerticalScrollPercent = 100.0 * $script:page / 3 } }
            $script:scrollPattern | Add-Member ScriptMethod SetScrollPercent {
                param($Horizontal, $Vertical) $script:log.Add("to-top:${Horizontal},${Vertical}"); if ($Vertical -eq 0) { $script:page = 0 } }
            $script:scrollPattern | Add-Member ScriptMethod ScrollVertical {
                param($Amount) $script:log.Add("page-down:$Amount"); $script:page = [Math]::Min($script:page + 1, 3) }
            $script:viewer = [pscustomobject]@{}
            $script:viewer | Add-Member ScriptMethod TryGetCurrentPattern {
                param($Pattern, [ref] $Out) $Out.Value = $script:scrollPattern; $true }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label) {
                [pscustomobject]@{ Element = $Element; Rect = $null; Viewers = @($script:viewer) }
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $element = & $Find
                if (-not $element -or $element.Current.IsOffscreen) { throw "$Description is not on screen." }
                $script:log.Add("in-view:$Description$(if ($PreserveFocus) { '|focus-kept' })")
                $element
            }
            function Try-Show([scriptblock] $Show, [int] $StartPage, [bool] $Scrollable = $true) {
                $script:log.Clear()
                $script:page = $StartPage
                $script:scrollable = $Scrollable
                $failure = ''
                try { $null = & $Show } catch { $failure = $_.Exception.Message }
                [pscustomobject]@{ Log = @($script:log); Failure = $failure; Page = $script:page }
            }

            [pscustomobject]@{
                Cards = @(Get-VolumeDetailsCards | ForEach-Object { "$($_.Heading)|$($_.Value)" })
                FromTheTop = Try-Show { Show-VolumeDetailsValue 'VolumeDetailsLabels' 'VolumeDetailsLabelsValue_0' 'redacted volume labels' } 0
                FromTheBottom = Try-Show { Show-VolumeDetailsValue 'VolumeDetailsOptions' 'VolumeDetailsOptionsValue_0' 'redacted volume options' } 3
                TheLastCard = Try-Show { Show-VolumeDetailsValue 'VolumeDetailsInspectStatus' 'VolumeDetailsInspectStatusValue_0' 'redacted volume status data' } 0
                Overview = Try-Show { Show-VolumeDetailsOverview } 3
                NothingToScroll = Try-Show { Show-VolumeDetailsValue 'VolumeDetailsOptions' 'VolumeDetailsOptionsValue_0' 'redacted volume options' } 1 $false
                WrongRow = Try-Show { Show-VolumeDetailsValue 'VolumeDetailsLabels' 'VolumeDetailsOptionsValue_0' 'a row of another card' } 0
            } | ConvertTo-Json -Depth 6 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Volume details scrolling run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string[] Log(string name) => result.GetProperty(name).GetProperty("Log").EnumerateArray().Select(e => e.GetString()!).ToArray();
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;

        Assert.Equal(
            [
                "VolumeDetailsOptions|VolumeDetailsOptionsValue_0", "VolumeDetailsLabels|VolumeDetailsLabelsValue_0",
                "VolumeDetailsInspectStatus|VolumeDetailsInspectStatusValue_0"
            ],
            result.GetProperty("Cards").EnumerateArray().Select(e => e.GetString()!));

        // From the top, two pages down show the Labels heading, and its row is there once the heading is in view. Focus stays.
        Assert.Equal(
            [
                "to-top:-1,0", "page-down:LargeIncrement", "page-down:LargeIncrement",
                "in-view:the redacted volume labels card|focus-kept", "in-view:redacted volume labels|focus-kept"
            ],
            Log("FromTheTop"));
        Assert.Equal("", Failure("FromTheTop"));
        // Wherever the dialog was left, the look starts from the top, so the result doesn't depend on it.
        Assert.Equal(
            [
                "to-top:-1,0", "page-down:LargeIncrement", "in-view:the redacted volume options card|focus-kept",
                "in-view:redacted volume options|focus-kept"
            ],
            Log("FromTheBottom"));
        Assert.Equal(3, Log("TheLastCard").Count(entry => entry == "page-down:LargeIncrement"));
        Assert.Equal("", Failure("TheLastCard"));
        // The overview is at the top already: nothing is paged.
        Assert.Equal(
            ["to-top:-1,0", "in-view:the structured volume mountpoint|focus-kept"], Log("Overview"));
        // A dialog that needs no scrolling is not scrolled.
        Assert.Equal(
            ["in-view:the redacted volume options card|focus-kept", "in-view:redacted volume options|focus-kept"],
            Log("NothingToScroll"));
        // A row that its card doesn't show fails, and the failure says which element it was.
        Assert.Equal("a row of another card is not on screen.", Failure("WrongRow"));
    }

    // Every look at a row of the three cards goes through the helper, so that none of them depends on where the dialog was
    // left: the first look, the look after Reveal and the look at the reopened details.
    [Fact]
    public void EveryLookAtAVolumeDetailsRowScrollsToItsCardFirst()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        var first = journey.IndexOf("$script:phase = 'volume details and default redaction'", StringComparison.Ordinal);
        var reveal = journey.IndexOf("Invoke-Button 'VolumeDetailsReveal'", first, StringComparison.Ordinal);
        var reopened = journey.IndexOf("$script:phase = 'reopened volume details remain redacted'", reveal, StringComparison.Ordinal);
        var rows = journey.IndexOf("$script:phase = 'row volume details'", reopened, StringComparison.Ordinal);
        Assert.True(first > 0 && reveal > first && reopened > reveal && rows > reopened);

        Assert.Contains("Show-VolumeDetailsValue $card.Heading $card.Value \"redacted $($card.What)\"", journey[first..reveal], StringComparison.Ordinal);
        Assert.Contains("Show-VolumeDetailsValue $card.Heading $card.Value \"revealed $($card.What)\"", journey[reveal..reopened], StringComparison.Ordinal);
        Assert.Contains("Show-VolumeDetailsValue $card.Heading $card.Value \"redacted reopened $($card.What)\"", journey[reopened..rows], StringComparison.Ordinal);
        Assert.Contains("$null = Show-VolumeDetailsOverview", journey[first..reveal], StringComparison.Ordinal);

        // The ids of the rows are named in one place, and the journey no longer finds a row without scrolling to it.
        foreach (var id in new[] { "VolumeDetailsOptionsValue_0", "VolumeDetailsLabelsValue_0", "VolumeDetailsInspectStatusValue_0" })
            Assert.DoesNotContain(id, journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-ForUi { By-Id $elementId }", journey, StringComparison.Ordinal);

        // The helper names what the dialog has: the heading of each card and the prefix of its rows.
        var xaml = File.ReadAllText(RepoFile("src", "PodWin.App", "VolumeDetailsDialog.xaml"));
        foreach (var heading in new[] { "VolumeDetailsOptions", "VolumeDetailsLabels", "VolumeDetailsInspectStatus" })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{heading}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"AutomationIdPrefix=\"{heading}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"'{heading}'; Value = '{heading}Value_0'", source, StringComparison.Ordinal);
        }
    }

    // Pressing Reveal disables it, and the page then puts focus on the Options heading. The looks at the revealed values page
    // through the dialog for seconds, and the check that waited behind them found focus on Delete (-Volumes at 100% text,
    // wave1k-light100). So the focus is asserted first, directly after the press, and nothing that scrolls or reads comes
    // between the two. The looks only measure where the focus is afterwards.
    [Fact]
    public void TheFocusAfterRevealIsAssertedRightAfterThePressBeforeAnyLookScrollsOrReads()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        const string press = "Invoke-Button 'VolumeDetailsReveal'\n";
        var reveal = journey.IndexOf(press, StringComparison.Ordinal);
        Assert.True(reveal > 0);

        // The first statement after the press is the check, comments aside.
        var afterPress = journey[(reveal + press.Length)..].Split('\n').Select(line => line.Trim())
            .First(line => line.Length > 0 && !line.StartsWith('#'));
        Assert.Equal("Assert-FocusedId 'VolumeDetailsOptions' 'volume details options after Reveal'", afterPress);

        // It is the only check of that focus, so that no copy of it waits behind the looks.
        Assert.Equal(1, Regex.Count(journey, @"Assert-FocusedId 'VolumeDetailsOptions'"));
        var check = journey.IndexOf("Assert-FocusedId 'VolumeDetailsOptions'", reveal, StringComparison.Ordinal);
        var looks = journey.IndexOf(
            "Show-VolumeDetailsValue $card.Heading $card.Value \"revealed $($card.What)\"", reveal, StringComparison.Ordinal);
        var measured = journey.IndexOf(
            "MEASURED: after the looks at the revealed values the focus is on", looks, StringComparison.Ordinal);
        Assert.True(check > reveal && looks > check && measured > looks);
        var close = journey.IndexOf("Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix", reveal, StringComparison.Ordinal);
        Assert.True(close > measured);
    }

    [Fact]
    public void VolumeHarnessChecksDarkAccessibleNameBeforeMidpointVirtualization()
    {
        var source = File.ReadAllText(Path.Combine(
                HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        var darkStart = journey.IndexOf(
            "try {\n        Set-DialogAppearance 'Dark'", StringComparison.Ordinal);
        var darkEnd = journey.IndexOf("\n    }\n    catch {", darkStart, StringComparison.Ordinal);
        Assert.True(darkStart >= 0 && darkEnd > darkStart);
        var darkBlock = journey[darkStart..darkEnd];

        Assert.True(DarkVolumeAccessibleNamePrecedesMidpoint(darkBlock));

        const string accessibleName =
            "Assert-RowAccessibleName $darkList 'smoke-volume' $expectedRowName 'VolumeListItem'";
        const string midpoint =
            "Assert-PinnedInventory 'Volumes Dark' 'VolumeInventoryHeader' 'VolumeInventory'";
        var accessibleStart = darkBlock.IndexOf(accessibleName, StringComparison.Ordinal);
        var midpointStart = darkBlock.IndexOf(midpoint, accessibleStart, StringComparison.Ordinal);
        var accessibleEnd = darkBlock.LastIndexOf(
            '\n', midpointStart - 1, midpointStart - accessibleStart);
        var midpointEnd = darkBlock.IndexOf('\n', midpointStart);
        Assert.True(accessibleStart >= 0 && midpointStart > accessibleStart &&
            accessibleEnd > accessibleStart && midpointEnd > midpointStart);
        var mutation = darkBlock[..accessibleStart] +
            darkBlock[midpointStart..midpointEnd] +
            darkBlock[accessibleEnd..midpointStart] +
            darkBlock[accessibleStart..accessibleEnd] +
            darkBlock[midpointEnd..];
        Assert.NotEqual(darkBlock, mutation);
        Assert.False(DarkVolumeAccessibleNamePrecedesMidpoint(mutation));

        var deleteStart = journey.IndexOf(
            "$script:phase = 'dark volume delete confirmation'", StringComparison.Ordinal);
        var deleteEnd = journey.IndexOf(
            "$script:phase = 'volume details and default redaction'",
            deleteStart, StringComparison.Ordinal);
        Assert.True(deleteStart >= 0 && deleteEnd > deleteStart);
        var deleteBlock = journey[deleteStart..deleteEnd];
        var reset = deleteBlock.IndexOf(
            "$deleteScroll.SetScrollPercent(", StringComparison.Ordinal);
        var top = deleteBlock.IndexOf(
            "[System.Windows.Automation.ScrollPattern]::NoScroll, 0)", reset, StringComparison.Ordinal);
        var smoke = deleteBlock.IndexOf(
            "Wait-ForUi {\n        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume'",
            top, StringComparison.Ordinal);
        Assert.True(reset >= 0 && top > reset && smoke > top);
    }

    [Fact]
    public void VolumeRowsKeepTheirFormattedAccessibleNameWhenRealized()
    {
        var source = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "VolumesPage.xaml.cs"));

        Assert.True(VolumeRowsUseFormattedAccessibleName(source));
        Assert.False(VolumeRowsUseFormattedAccessibleName(source.Replace(
            "VolumesViewModel.RowAccessibleName(item, pages.Strings)",
            "item.ToString()",
            StringComparison.Ordinal)));
        Assert.False(VolumeRowsUseFormattedAccessibleName(source.Replace(
            "!args.InRecycleQueue && args.Item is VolumeListItem item",
            "args.Item is VolumeListItem item",
            StringComparison.Ordinal)));
    }

    private static bool DarkVolumeAccessibleNamePrecedesMidpoint(string darkBlock)
    {
        const string accessibleName =
            "Assert-RowAccessibleName $darkList 'smoke-volume' $expectedRowName 'VolumeListItem'";
        const string midpoint =
            "Assert-PinnedInventory 'Volumes Dark' 'VolumeInventoryHeader' 'VolumeInventory'";
        var scrollIndex = darkBlock.IndexOf(
            "$darkScroll.SetScrollPercent(", StringComparison.Ordinal);
        var topIndex = darkBlock.IndexOf(
            "[System.Windows.Automation.ScrollPattern]::NoScroll, 0)",
            scrollIndex, StringComparison.Ordinal);
        var accessibleIndex = darkBlock.IndexOf(accessibleName, StringComparison.Ordinal);
        var midpointIndex = darkBlock.IndexOf(midpoint, StringComparison.Ordinal);
        return scrollIndex >= 0 && topIndex > scrollIndex &&
            accessibleIndex > topIndex && midpointIndex > accessibleIndex;
    }

    private static bool VolumeRowsUseFormattedAccessibleName(string source)
    {
        var handlerStart = source.IndexOf(
            "private void VolumeList_ContainerContentChanging(", StringComparison.Ordinal);
        if (handlerStart < 0)
            return false;
        var handlerEnd = source.IndexOf(
            "\n    private void EmptyStateConnect_Click(", handlerStart, StringComparison.Ordinal);
        if (handlerEnd <= handlerStart)
            return false;
        var handler = source[handlerStart..handlerEnd];
        return handler.Contains(
                "!args.InRecycleQueue && args.Item is VolumeListItem item", StringComparison.Ordinal) &&
            handler.Contains("AutomationProperties.SetName(args.ItemContainer,", StringComparison.Ordinal) &&
            handler.Contains(
                "VolumesViewModel.RowAccessibleName(item, pages.Strings)", StringComparison.Ordinal) &&
            handler.Contains("""
                        : "");
                """, StringComparison.Ordinal);
    }

    [Fact]
    public void HarnessH2cPinsDarkAlignmentAndPseudoLocaleLogsEvidence()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var volumes = FunctionBody(source, "function Assert-VolumesJourney {");
        Assert.Contains("H2cVolumesDarkLayoutFailed", volumes, StringComparison.Ordinal);
        Assert.Contains("volumes-inventory-dark", volumes, StringComparison.Ordinal);
        Assert.Contains(
            "try {\n        Set-DialogAppearance 'Dark'\n        (Wait-ForUi { By-Id 'NavigateVolumes' }",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Set-DialogAppearance $volumeOriginalAppearance\n    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring appearance').`",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Set-DialogAppearance $volumeOriginalAppearance\n    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring detail appearance').",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-PinnedInventory 'Volumes Dark' 'VolumeInventoryHeader' 'VolumeInventory'",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-H2cVolumeDetailsLayout 'Dark'", volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-H2cVolumeDetailsLayout $volumeOriginalAppearance",
            volumes, StringComparison.Ordinal);

        var volumeDetails = FunctionBody(
            source, "function Assert-H2cVolumeDetailsLayout(");
        Assert.Contains(
            "H2cVolumeDetails$($Theme)LayoutFailed", volumeDetails,
            StringComparison.Ordinal);
        Assert.Contains("VolumeDetailsInspectStatusValue_0", volumeDetails,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($title -and $title.Current.ItemStatus.Contains(\";Theme=$Theme;\")) { $title }",
            volumeDetails, StringComparison.Ordinal);
        Assert.Contains("\"$Theme theme for Volume details\"", volumeDetails,
            StringComparison.Ordinal);

        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains("H2cNetworksDarkMinimumLayoutFailed", owned,
            StringComparison.Ordinal);
        Assert.Contains("networks-inventory-minimum-dark", owned,
            StringComparison.Ordinal);
        Assert.Contains(
            "$ownedNetworkOriginalBounds = $window.Current.BoundingRectangle\n        Set-MinimumWindow\n        $networkList",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "$ownedNetworkAppearance = Get-Variable dialogAppearance -Scope Script -ErrorAction SilentlyContinue\n" +
            "    $ownedNetworkOriginalAppearance = if ($ownedNetworkAppearance -and $ownedNetworkAppearance.Value)",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "Set-DialogAppearance $ownedNetworkOriginalAppearance\n" +
            "    (Wait-ForUi { By-Id 'NavigateNetworks' } 'Networks navigation after Dark evidence').`",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "[Math]::Abs($bounds.Width - $ownedNetworkOriginalBounds.Width) -le 2 -and\n" +
            "                [Math]::Abs($bounds.Height - $ownedNetworkOriginalBounds.Height) -le 2",
            owned, StringComparison.Ordinal);
        Assert.True(
            Regex.Count(owned, @"Assert-NetworkColumnAlignment \$networkList") >= 3,
            "Networks alignment must run for Dark, 900x640, and restored Light.");

        var selectedHeader = FunctionBody(
            source, "function Assert-H2cSelectedContainerHeaderAlignment(");
        Assert.Contains("H2cMaximizeContainerHeaderFailed", selectedHeader,
            StringComparison.Ordinal);
        Assert.Contains(
            "H2cMinimumSizeContainerHeaderFailed", selectedHeader,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-InventoryHeaderColumnsAligned 'ContainerInventoryHeader' $list $row",
            selectedHeader, StringComparison.Ordinal);
        Assert.Contains(
            "$row = Wait-ForUi { Find-RowByText $list 'smoke-web' }",
            selectedHeader, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Name 'smoke-web'", selectedHeader,
            StringComparison.Ordinal);
        Assert.Contains(
            "$row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()",
            selectedHeader, StringComparison.Ordinal);
        var selection = selectedHeader.IndexOf(
            "$row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()",
            StringComparison.Ordinal);
        var reacquire = selectedHeader.IndexOf(
            "$row = Wait-ForUi {\n            Find-RowByText $list 'smoke-web'\n        } \"$Context selected container row after selection\"",
            StringComparison.Ordinal);
        Assert.True(selection >= 0 && reacquire > selection,
            "The selected row must be reacquired after selection and before header alignment.");
        Assert.Contains(
            "if ($Maximize) {\n        Assert-H2cSelectedContainerHeaderAlignment 'Maximize'\n    }",
            source, StringComparison.Ordinal);
        var minimum = FunctionBody(
            source, "function Assert-MinimumSizeContainerToolbar {");
        Assert.Contains(
            "Assert-H2cSelectedContainerHeaderAlignment 'MinimumSize'",
            minimum, StringComparison.Ordinal);

        var logs = FunctionBody(
            source, "function Assert-PseudoLocaleContainerDetails {");
        Assert.Contains("H2cPseudoLocaleLogsFailed", logs, StringComparison.Ordinal);
        Assert.Contains("container-logs-ploc", logs, StringComparison.Ordinal);
        Assert.Contains(
            "Select-DialogTab 'ContainerDetailsLogsTab'\n        $tabResources",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "ContainerDetailsLogsTab.AutomationProperties.Name",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "Get-ExpectedUiText (Get-ResourceValue $controlResources[$controlId])",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "if ($control.Current.Name -cne $expected) {\n" +
            "                throw \"$controlId name '$($control.Current.Name)' did not equal '$expected'.\"\n" +
            "            }",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "$options.GetCurrentPattern(\n" +
            "            [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()",
            logs, StringComparison.Ordinal);
        Assert.Contains("Assert-TextElementFits $textElement", logs,
            StringComparison.Ordinal);
        var logsScreenshot = logs.IndexOf(
            "Save-DetailsScreenshot 'container-logs-ploc'", StringComparison.Ordinal);
        var finalDispatch = logs.IndexOf("Assert-Calls 2 $trace", logsScreenshot,
            StringComparison.Ordinal);
        var close = logs.IndexOf("Invoke-Button 'CloseButton'", finalDispatch,
            StringComparison.Ordinal);
        Assert.True(logsScreenshot >= 0 && finalDispatch > logsScreenshot &&
            close > finalDispatch,
            "Logs must prove zero extra dispatch before closing Container details.");
    }

    [Fact]
    public async Task VolumesScenarioProvidesAMultirowScrollableFixtureThroughProductionParsing()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);

        var rows = await client.ReadVolumesAsync(session, default);

        Assert.Equal(40, rows.Count);
        Assert.Equal(NativeSmokeRuntime.SmokeVolumeName, rows[0].Name);
        Assert.Equal("8 GB", rows[0].Size);
        Assert.Equal("512 MB", rows[1].Size);
        Assert.Equal("N/A", rows[2].Size);
        Assert.All(rows.Skip(1), row => Assert.StartsWith(NativeSmokeRuntime.SmokeVolumeName + "-", row.Name));
        Assert.Equal("info,volumes", fake.Trace);
    }

    [Fact]
    public async Task VolumesScenarioProvidesUsageEvidenceAndRefusesNoSyntheticMutation()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var context = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        var inventory = await client.ReadVolumeInventoryAsync(session, context, default);

        Assert.Equal(0, inventory.Items.Single(item =>
            item.Volume.Name == NativeSmokeRuntime.SmokeVolumeName).ReferencingContainerCount);
        Assert.Equal(1, inventory.Items.Single(item =>
            item.Volume.Name == NativeSmokeRuntime.SmokeInUseVolumeName).ReferencingContainerCount);
        Assert.Equal(0, fake.VolumeMutations);
        Assert.Equal("info,volumes,containers,inspect", fake.Trace);
    }
}
