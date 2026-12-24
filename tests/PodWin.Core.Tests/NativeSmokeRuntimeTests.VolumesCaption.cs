using System.Text.Json;

namespace PodWin.Core.Tests;

// The count line of the Volumes page sits below the buttons and the notice, in an area that the page caps at 60% of its
// height. At 200% text in the pseudo-locale in the smallest window the area holds more than it shows, and the count line is
// off screen until a person scrolls the area (the hosted run of 54acb2ea: "The volume snapshot caption was not visible in
// Ready"). The step reads down the area to its end as a person does, where the count line (its last element) is whole, measures
// the line against the filter, and puts the area back.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheCountLineBelowTheCappedControlsIsReadDownToAndTheAreaGoesBackToItsTop()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Get-VolumesControlsScroll", "Reset-VolumesControlsScroll", "Show-VolumesControl",
                "Assert-VolumesSnapshotCaption"
            ],
            """
            Add-Type -AssemblyName WindowsBase
            [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::InvariantCulture
            $TimeoutSeconds = 5
            $script:log = [System.Collections.Generic.List[string]]::new()
            function Start-Sleep { param([int] $Milliseconds) }
            function Write-Host { $script:log.Add(($args -join ' ')) }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 3; $attempt++) { $result = & $Condition; if ($result) { return $result } }
                throw "Timed out waiting for $Description."
            }
            function Get-NativeScale { [pscustomobject]@{ Text = $script:o.TextScale; Rasterization = 1.0 } }
            $window = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(360, 116, 900, 640) } }

            # The area scrolls down by pages. The filter is at its top, and the count line is on the page that the case names.
            function New-Fake([System.Windows.Rect] $Rect, [bool] $Offscreen, [string] $Tag) {
                [pscustomobject]@{ Tag = $Tag; Current = [pscustomobject]@{ BoundingRectangle = $Rect; IsOffscreen = $Offscreen } }
            }
            $script:scrollPattern = [pscustomobject]@{}
            $script:scrollPattern | Add-Member ScriptProperty Current {
                [pscustomobject]@{
                    VerticallyScrollable = ($script:o.Pages -gt 0)
                    VerticalScrollPercent = if ($script:o.Pages -gt 0) { 100.0 * $script:o.Offset / $script:o.Pages } else { 0.0 } } }
            $script:scrollPattern | Add-Member ScriptMethod SetScrollPercent {
                param($Horizontal, $Vertical) $script:log.Add("to-top:${Horizontal},${Vertical}"); if ($Vertical -eq 0) { $script:o.Offset = 0 } }
            $script:scrollPattern | Add-Member ScriptMethod ScrollVertical {
                param($Amount) $script:log.Add("page-down:$Amount"); $script:o.Offset = [Math]::Min($script:o.Offset + 1, $script:o.Pages) }
            $script:viewport = [pscustomobject]@{}
            $script:viewport | Add-Member ScriptMethod TryGetCurrentPattern {
                param($Pattern, [ref] $Out) if ($script:o.Pages -le 0) { return $false }; $Out.Value = $script:scrollPattern; $true }
            # The area is the viewer above the filter, found as the viewport of the details is found.
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label) {
                if ($Element.Tag -cne 'VolumesSearch') { throw "The viewer was looked for above '$($Element.Tag)', not above the filter." }
                [pscustomobject]@{ Element = $Element; Rect = [System.Windows.Rect]::Empty; Viewers = @($script:viewport) }
            }
            function By-Id([string] $Id) {
                $o = $script:o
                switch ($Id) {
                    'VolumesInventoryCount' {
                        if ($o.Offset -eq $o.CaptionPage) {
                            return New-Fake ([System.Windows.Rect]::new($o.CaptionLeft, 300, $o.CaptionWidth, $o.CaptionHeight)) $false 'count'
                        }
                        # UI Automation reports only the part of a line that shows: a page before the end can show a sliver of it.
                        if ($o.Offset -eq $o.PartialPage) {
                            return New-Fake ([System.Windows.Rect]::new($o.CaptionLeft, 300, $o.CaptionWidth, $o.PartialHeight)) $false 'count'
                        }
                        return New-Fake ([System.Windows.Rect]::Empty) $true 'count'
                    }
                    # The filter is out of view as soon as the area has scrolled, and is still there.
                    'VolumesSearch' {
                        if ($o.Offset -eq 0) { return New-Fake ([System.Windows.Rect]::new($o.SearchLeft, 200, $o.SearchWidth, 40)) $false 'VolumesSearch' }
                        return New-Fake ([System.Windows.Rect]::Empty) $true 'VolumesSearch'
                    }
                }
                $null
            }
            function Read-ElementText($Element) { $script:o.Text }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $element = & $Find
                if (-not $element -or $element.Current.IsOffscreen) { throw "$Description is not on screen." }
                $script:log.Add("in-view:$Description$(if ($PreserveFocus) { '|focus-kept' })")
                $element
            }

            function Try-Caption([hashtable] $Case) {
                $o = @{
                    Pages = 1; CaptionPage = 1; Offset = 0; Text = 'Snapshot · 40 of 40 volumes · 12:00 PM'
                    CaptionLeft = 441.0; CaptionWidth = 300.0; CaptionHeight = 18.0; SearchLeft = 441.0; SearchWidth = 300.0
                    TextScale = 1.0; PartialPage = -1; PartialHeight = 9.0
                }
                foreach ($key in $Case.Keys) { $o[$key] = $Case[$key] }
                $script:o = $o
                $script:RightToLeft = $Case.ContainsKey('RightToLeft') -and [bool] $Case['RightToLeft']
                $script:log.Clear()
                $failure = ''
                try { Assert-VolumesSnapshotCaption 'Snapshot · 40 of 40 volumes' } catch { $failure = $_.Exception.Message }
                [pscustomobject]@{ Log = @($script:log); Failure = $failure; Offset = $script:o.Offset }
            }
            $RightToLeft = $false
            [pscustomobject]@{
                Below = Try-Caption @{}
                Fits = Try-Caption @{ Pages = 0; CaptionPage = 0 }
                NeverShows = Try-Caption @{ CaptionPage = 5 }
                SliverFirst = Try-Caption @{ Pages = 2; CaptionPage = 2; PartialPage = 1 }
                WrappedSeenInPartFirst = Try-Caption @{ Pages = 2; CaptionPage = 2; PartialPage = 1; CaptionHeight = 66.0; PartialHeight = 12.0 }
                Wrapped = Try-Caption @{ CaptionHeight = 66.0 }
                WrappedAtLargeText = Try-Caption @{ CaptionHeight = 66.0; TextScale = 2.0 }
                Misaligned = Try-Caption @{ CaptionLeft = 460.0 }
                NotMerged = Try-Caption @{ Text = 'Snapshot · 39 of 39 volumes' }
                Mirrored = Try-Caption @{ RightToLeft = $true; SearchLeft = 341.0; SearchWidth = 400.0 }
                MirroredOnTheRightEdge = Try-Caption @{ RightToLeft = $true; CaptionWidth = 200.0 }
            } | ConvertTo-Json -Depth 6 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The count line run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string[] Log(string name) => result.GetProperty(name).GetProperty("Log").EnumerateArray().Select(e => e.GetString()!).ToArray();
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;
        int Offset(string name) => result.GetProperty(name).GetProperty("Offset").GetInt32();

        // The line is a page down from the top. The filter was measured before the area scrolled, and the area is back at its top.
        Assert.Equal("", Failure("Below"));
        Assert.Equal(
            [
                "to-top:-1,0", "to-top:-1,0", "page-down:LargeIncrement", "in-view:the volume snapshot caption in Ready|focus-kept",
                "MEASURED: volume caption window=900x640; edgeDelta=0.0px; height=18.0DIP; single-line max=24.0DIP.", "to-top:-1,0"
            ],
            Log("Below"));
        Assert.Equal(0, Offset("Below"));

        // The paging goes to the end of the area, where the count line (the last element) is whole. A page before it shows a
        // sliver, which UI Automation reports as a line of 9 DIP: it must neither pass for the line nor stop the paging.
        Assert.Equal("", Failure("SliverFirst"));
        Assert.Equal(
            [
                "to-top:-1,0", "to-top:-1,0", "page-down:LargeIncrement", "page-down:LargeIncrement",
                "in-view:the volume snapshot caption in Ready|focus-kept",
                "MEASURED: volume caption window=900x640; edgeDelta=0.0px; height=18.0DIP; single-line max=24.0DIP.", "to-top:-1,0"
            ],
            Log("SliverFirst"));
        Assert.Equal(0, Offset("SliverFirst"));

        // The part of a wrapped line that shows first is no longer than a line. Measured there, two lines would pass.
        Assert.Equal(
            "The volume snapshot caption wrapped across multiple lines; height=66 DIP, limit=24 DIP.", Failure("WrappedSeenInPartFirst"));
        Assert.Equal(
            [
                "to-top:-1,0", "to-top:-1,0", "page-down:LargeIncrement", "page-down:LargeIncrement",
                "in-view:the volume snapshot caption in Ready|focus-kept"
            ],
            Log("WrappedSeenInPartFirst"));

        // Controls that fit are not scrolled.
        Assert.Equal("", Failure("Fits"));
        Assert.Equal(
            [
                "in-view:the volume snapshot caption in Ready|focus-kept",
                "MEASURED: volume caption window=900x640; edgeDelta=0.0px; height=18.0DIP; single-line max=24.0DIP."
            ],
            Log("Fits"));

        // A line that never shows fails in the words of the wait, and names the element.
        Assert.Equal("the volume snapshot caption in Ready is not on screen.", Failure("NeverShows"));

        // What the step has always required still holds: one line (24 DIP of height for each 100% of text), the same
        // edge as the filter (the right edge when the page is mirrored), and the state and the count in one line.
        Assert.Equal("The volume snapshot caption wrapped across multiple lines; height=66 DIP, limit=24 DIP.", Failure("Wrapped"));
        Assert.Equal("The volume snapshot caption wrapped across multiple lines; height=66 DIP, limit=48 DIP.", Failure("WrappedAtLargeText"));
        Assert.Equal("The volume snapshot caption leading edge is misaligned by 19 DIP.", Failure("Misaligned"));
        Assert.Equal("The volume snapshot caption did not merge state and count.", Failure("NotMerged"));
        Assert.Equal("", Failure("Mirrored"));
        Assert.Equal("The volume snapshot caption leading edge is misaligned by 100 DIP.", Failure("MirroredOnTheRightEdge"));
    }

    // The step goes through the helpers, and the call stands where the check always stood: after the double-click on a row, and
    // before the sort of the sizes, which opens a combo box in the controls and needs the area at its top.
    [Fact]
    public void TheVolumesJourneyReadsTheCountLineThroughTheHelperBetweenTheDoubleClickAndTheSort()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        var doubleClick = journey.IndexOf("closing details returned focus to the row.'", StringComparison.Ordinal);
        var caption = journey.IndexOf("Assert-VolumesSnapshotCaption (", doubleClick, StringComparison.Ordinal);
        var sort = journey.IndexOf("$sort = Wait-ForUi { By-Id 'VolumesSort' } 'enabled volume size sorting'", caption, StringComparison.Ordinal);
        Assert.True(doubleClick > 0 && caption > doubleClick && sort > caption,
            "the count line is checked after the double-click and before the sort of the sizes");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(journey, "Assert-VolumesSnapshotCaption"));

        var check = FunctionBody(source, "function Assert-VolumesSnapshotCaption(");
        var reset = check.IndexOf("Reset-VolumesControlsScroll", StringComparison.Ordinal);
        var anchor = check.IndexOf("$anchor = $captionSearch.Current.BoundingRectangle", reset, StringComparison.Ordinal);
        var show = check.IndexOf("Show-VolumesControl 'VolumesInventoryCount'", anchor, StringComparison.Ordinal);
        var back = check.LastIndexOf("Reset-VolumesControlsScroll", StringComparison.Ordinal);
        Assert.True(reset > 0 && anchor > reset && show > anchor && back > show,
            "the filter is measured at the top of the controls, then the line is brought into view, and the area goes back");

        // The paging stops only at the end of the area. A page that shows some of the line is no place to measure its height,
        // so the loop does not look at the line.
        var paging = FunctionBody(source, "function Show-VolumesControl(");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(paging, @"\bbreak\b"));
        Assert.Contains("VerticalScrollPercent -ge 99", paging, StringComparison.Ordinal);
        Assert.DoesNotContain("IsOffscreen", paging, StringComparison.Ordinal);
    }
}
