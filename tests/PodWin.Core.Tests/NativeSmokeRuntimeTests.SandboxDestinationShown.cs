namespace PodWin.Core.Tests;

// -SandboxDestinations confirms a destination and then asks that its row is visible exactly once. At 100% text a person sees the
// new row at once, so the check does not scroll, and a row below the visible part fails. At larger text the list lies below the
// visible part of Settings and the page does not scroll to the new row yet, which is a fault of the app that #344 fixes, so the
// row exists but is offscreen until a person scrolls to it. There the check scrolls to it with Wait-InViewport, which leaves
// the focus where it is (it would move to Remove), and only then asks for the row: there exactly once, its name and its Remove
// button whole inside the visible part of the window. These tests run the real functions against a fake page.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task AConfirmedSandboxDestinationIsScrolledToAndThenMustBeThereExactlyOnceAndWhole()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-SandboxDestinationShown", "Get-SandboxDestinationEntryTexts", "Test-RectInside", "Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName WindowsBase
            function Write-Host { }
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            # Settings: the destination that was added is the last row of the list. Its name and its Remove button exist in the
            # tree, and they are offscreen until the page is scrolled to them. The visible part of the page is 100..600. The focus
            # is on Add, where the confirmation leaves it, and a scroll moves it to Remove unless the scroll keeps it.
            $script:scrolled = $false
            $script:scrollFails = $false
            $script:staleReads = 0
            $script:crash = $false
            $script:log = [System.Collections.Generic.List[string]]::new()
            $script:view = [System.Windows.Rect]::new(0, 100, 1000, 500)
            $script:names = @()
            $script:shown = $null
            $script:scale = $null
            $script:focus = $null
            function New-Element([string] $Name, [double] $Top, [double] $Height, [bool] $Offscreen) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    Name = $Name; IsOffscreen = $Offscreen
                    BoundingRectangle = if ($Offscreen) { [System.Windows.Rect]::new(0, 900, 300, $Height) } else { [System.Windows.Rect]::new(50, $Top, 300, $Height) } } }
            }
            function Get-Texts {
                if ($script:crash) { throw [System.InvalidOperationException]::new('the page broke') }
                if ($script:staleReads -gt 0) {
                    $script:staleReads--
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                $row = 0
                foreach ($name in $script:names) {
                    $isLast = $name -ceq 'registry.npmjs.org'
                    if ($isLast -and -not $script:scrolled) { New-Element "<$name>" 0 32 $true }
                    elseif ($isLast) {
                        $top = if ($script:shown.Text -ceq 'outside') { 590 } else { 480 }
                        New-Element "<$name>" $top $script:shown.Height ($script:shown.Text -ceq 'offscreen')
                    }
                    else { New-Element "<$name>" (140 + 40 * $row) 32 $false }
                    $row++
                }
            }
            $script:list = [pscustomobject]@{}
            $script:list | Add-Member -MemberType ScriptMethod -Name FindAll -Value { param($Scope, $Condition) @(Get-Texts) }
            function Get-RemoveButton {
                if (-not $script:scrolled) { return New-Element 'Remove registry.npmjs.org' 0 64 $true }
                switch ($script:shown.Remove) {
                    'visible' { New-Element 'Remove registry.npmjs.org' 470 64 $false }
                    'outside' { New-Element 'Remove registry.npmjs.org' 560 64 $false }
                    'offscreen' { New-Element 'Remove registry.npmjs.org' 470 64 $true }
                }
            }
            function By-Id([string] $Id) {
                if ($Id -eq 'SettingsSandboxDestinationsList') { return $script:list }
                if ($Id -eq 'SettingsSandboxDestinationRemove_registry_npmjs_org') { $script:log.Add('tree'); return (Get-RemoveButton) }
            }
            # Three looks at the most, so that a wait that never ends is a timeout and not a hang.
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($probe = 0; $probe -lt 3; $probe++) { $result = & $Condition; if ($result) { return $result } }
                throw "Timed out waiting for $Description."
            }
            function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
                for ($probe = 0; $probe -lt 3; $probe++) { $result = & $Condition; if ($result) { return $result } }
                $null
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:log.Add("scroll:$Description")
                if (-not $PreserveFocus) { $script:focus = 'Remove' }
                if ($script:scrollFails) { throw "$Description must settle with positive, on-screen bounds wholly inside its viewport." }
                $script:scrolled = $true
                & $Find
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label) {
                [pscustomobject]@{ Element = $Element; Rect = $script:view; Viewers = @() }
            }
            function Get-ResourceValue([string] $Key) { '<{0}>' }
            function Get-ExpectedUiText([string] $Text) { $Text }
            function Get-NativeScale { $script:scale }
            # A page that shows the row from the start, as at 100% text, needs no scroll: InView.
            function Reset-Page([double] $Text = 2.0, [bool] $InView = $false) {
                $script:scrolled = $InView
                $script:scrollFails = $false
                $script:staleReads = 0
                $script:crash = $false
                $script:focus = 'Add'
                $script:log.Clear()
                $script:names = @('pypi.org', '*.githubusercontent.com', 'registry.npmjs.org')
                $script:shown = @{ Text = 'visible'; Remove = 'visible'; Height = 32.0 }
                $script:scale = [pscustomobject]@{ Text = $Text; Rasterization = 1.0 }
            }
            function Try-Shown {
                try { Assert-SandboxDestinationShown 'registry.npmjs.org' 'SettingsSandboxDestinationRemove_registry_npmjs_org'; 'passed' }
                catch { $_.Exception.Message }
            }
            $once = "The confirmed sandbox destination 'registry.npmjs.org' was not visible exactly once."

            # Larger text: the row is below the visible part until the page is scrolled to it, and it is scrolled to before it must be
            # visible. The scroll leaves the focus where it was: a person who scrolls to the row does not move to its Remove button.
            Reset-Page
            Assert-True ((Try-Shown) -ceq 'passed') 'A row below the visible part must be scrolled to, and then pass.'
            $order = @($script:log | ForEach-Object { if ($_ -like 'scroll:*') { 'scroll' } else { $_ } })
            Assert-True ($order[0] -ceq 'tree' -and ($order -contains 'scroll')) "The row is found in the tree, then scrolled to: $($order -join ' > ')"
            Assert-True ($script:log -contains "scroll:the confirmed sandbox destination 'registry.npmjs.org' scrolled into view") "The scroll says what it scrolls to: $($script:log -join ' | ')"
            Assert-True ($script:focus -ceq 'Add') "The scroll must leave the focus on Add, and it moved to $($script:focus)."

            # 100% text: a person sees the new row at once, so the check does not scroll. A row that is in view passes as it is, and a
            # row below the visible part fails, because nothing brings it into view.
            Reset-Page 1.0 $true
            Assert-True ((Try-Shown) -ceq 'passed') 'A row that is in view at 100% text must pass.'
            Assert-True (@($script:log | Where-Object { $_ -like 'scroll:*' }).Count -eq 0) "The check must not scroll at 100% text: $($script:log -join ' | ')"
            Assert-True ($script:focus -ceq 'Add') "The focus must stay on Add, and it moved to $($script:focus)."
            Reset-Page 1.0
            Assert-True ((Try-Shown) -ceq $once) 'A row below the visible part must fail at 100% text.'
            Assert-True (@($script:log | Where-Object { $_ -like 'scroll:*' }).Count -eq 0) "A row below the visible part is not scrolled to at 100% text: $($script:log -join ' | ')"

            # The page can't be scrolled to the row: the scroll fails in its own words.
            Reset-Page
            $script:scrollFails = $true
            $stuck = Try-Shown
            Assert-True ($stuck -like '*must settle with positive, on-screen bounds wholly inside its viewport.') "A row that can't be scrolled to must fail: $stuck"

            # Not once: two rows with the text, or none.
            Reset-Page
            $script:names += 'registry.npmjs.org'
            Assert-True ((Try-Shown) -ceq $once) 'Two rows with the text must fail.'
            Reset-Page
            $script:names = @('pypi.org', '*.githubusercontent.com')
            $none = Try-Shown
            Assert-True ($none -ceq $once) "No row with the text must fail: $none"

            # Not whole after the scroll: the name is offscreen, cut off, or outside the visible part, or the Remove button is.
            foreach ($case in @(
                    @{ Text = 'offscreen' }, @{ Text = 'outside' }, @{ Height = 10.0 }, @{ Remove = 'outside' }, @{ Remove = 'offscreen' })) {
                Reset-Page
                foreach ($key in $case.Keys) { $script:shown[$key] = $case[$key] }
                Assert-True ((Try-Shown) -ceq $once) "$($case.Keys): a row that is not whole must fail."
            }

            # One line of the caption text is 12 DIP at the text scale: 24 px at 200% text, 12 px at 100%. A name below that is cut.
            Reset-Page 2.0
            $script:shown.Height = 26.0
            Assert-True ((Try-Shown) -ceq 'passed') 'A name of one line at 200% text must pass.'
            Reset-Page 2.0
            $script:shown.Height = 20.0
            Assert-True ((Try-Shown) -ceq $once) 'A name below one line at 200% text must fail.'
            Reset-Page 1.0 $true
            $script:shown.Height = 16.0
            Assert-True ((Try-Shown) -ceq 'passed') 'A name of one line at 100% text must pass.'
            Reset-Page 1.0 $true
            $script:shown.Height = 10.0
            Assert-True ((Try-Shown) -ceq $once) 'A name below one line at 100% text must fail.'

            # A row that goes stale while it is read is read again. One that never can be read fails like any row that is not there.
            Reset-Page
            $script:staleReads = 1
            Assert-True ((Try-Shown) -ceq 'passed') 'A row that went stale once must be read again.'
            Reset-Page
            $script:staleReads = 99
            Assert-True ((Try-Shown) -ceq $once) 'A row that can never be read must fail.'
            # A failure that is not a stale element is not hidden.
            Reset-Page
            $script:crash = $true
            Assert-True ((Try-Shown) -like '*the page broke*') 'A failure that is not a stale element must not be hidden.'
            """);

        Assert.True(run.ExitCode == 0, $"The confirmed sandbox destination was judged wrongly: {run.Output}\n{run.Error}");
        // A failure says what it saw: how many names, how many whole, where they are and where the visible part is.
        Assert.Contains(
            "SandboxDestinationShownFailed; Entry=registry.npmjs.org; Texts=1; WholeTexts=0; TextBounds=[",
            run.Error, StringComparison.Ordinal);
        Assert.Contains("; OneLine=24; RemoveWhole=True; RemoveBounds=", run.Error, StringComparison.Ordinal);
        Assert.Contains(
            "SandboxDestinationShownFailed; Entry=registry.npmjs.org; Texts=2; WholeTexts=2; TextBounds=[", run.Error,
            StringComparison.Ordinal);
        Assert.Contains("SandboxDestinationShownFailed; Entry=registry.npmjs.org; the row was not read", run.Error,
            StringComparison.Ordinal);
    }

    // The journey asks for the confirmed row through that check and no longer reads the list by itself, where it could look at a
    // row that is below the visible part.
    [Fact]
    public void TheSandboxDestinationsJourneyAsksForTheConfirmedRowThroughTheCheckThatScrollsToIt()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-SandboxDestinationsJourney {");
        AssertOrdered(journey,
        [
            "    Add-SandboxDestinationViaUi $entry\n",
            "    Assert-SandboxDestinationShown $entry $removeId\n",
            "    Wait-SandboxDestinationCount 3\n",
            "    Invoke-Button $removeId\n",
        ], "the sandbox destinations journey");
        Assert.DoesNotContain("FindAll", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("IsOffscreen", journey, StringComparison.Ordinal);
        var check = FunctionBody(source, "function Assert-SandboxDestinationShown(");
        AssertOrdered(check,
        [
            "Wait-InViewport { By-Id $RemoveId }",
            "Get-SandboxDestinationEntryTexts $Entry",
            "was not visible exactly once.",
        ], "the check of the confirmed destination");
    }
}
