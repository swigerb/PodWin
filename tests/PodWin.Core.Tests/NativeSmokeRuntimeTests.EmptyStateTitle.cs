namespace PodWin.Core.Tests;

// -MinimumSize checks, in each theme, that the empty-state title of Agent Sandboxes is on the first screen at 900 x 640. At 200%
// text the card "Agent connection" fills the window, so no title can be on the first screen, and the check failed for a window
// that is fine. At normal text the check is as it was. At larger text the harness scrolls to the title, as a person does, and the
// title must then be whole in the window. These tests run the real function against a fake page.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheEmptyStateTitleOfAgentSandboxesIsOnTheFirstScreenAtNormalTextAndScrolledToAtLargerText()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-AgentSandboxesEmptyStateTitleReachable"],
            """
            Add-Type -AssemblyName WindowsBase
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            # The window is 0..900 wide and 0..640 high. The title is where the fake page puts it: below the window until the page
            # is scrolled to it (a title that the tree has but that is offscreen), or on the first screen.
            $window = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 900, 640) } }
            $script:log = [System.Collections.Generic.List[string]]::new()
            $script:text = 1.0
            $script:place = 'first-screen'
            $script:scrolled = $false
            $script:scrollFails = $false
            $script:afterScroll = 'whole'
            function New-Title([bool] $Offscreen, [double] $Top) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    IsOffscreen = $Offscreen; BoundingRectangle = [System.Windows.Rect]::new(100, $Top, 400, 40) } }
            }
            function By-Id([string] $Id) {
                if ($Id -ne 'AgentSandboxesEmptyStateTitle') { return }
                $script:log.Add('find')
                switch ($script:place) {
                    'missing' { return }
                    'first-screen' { return (New-Title $false 300) }
                    'below' {
                        if (-not $script:scrolled) { return (New-Title $true 900) }
                        switch ($script:afterScroll) {
                            'whole' { return (New-Title $false 320) }
                            'outside' { return (New-Title $false 700) }
                        }
                    }
                }
            }
            function Get-NativeScale { [pscustomobject]@{ Text = $script:text; Rasterization = 1.0 } }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:log.Add("scroll:$Description")
                if ($script:scrollFails) { throw "$Description must settle with positive, on-screen bounds wholly inside its viewport." }
                $script:scrolled = $true
                & $Find
            }
            # The real one takes an element of UI Automation. This one says the same, for an element of the fake page.
            function Assert-VisibleBounds($Element, [System.Windows.Rect] $ViewportRect, [string] $Description) {
                $script:log.Add("bounds:$Description")
                $bounds = $Element.Current.BoundingRectangle
                $inside = -not $Element.Current.IsOffscreen -and $bounds.Left -ge $ViewportRect.Left -and $bounds.Top -ge $ViewportRect.Top -and
                    $bounds.Right -le $ViewportRect.Right -and $bounds.Bottom -le $ViewportRect.Bottom
                if (-not $inside) { throw "$Description must have positive, on-screen bounds wholly inside its viewport." }
            }
            function Reset-Page([double] $Text, [string] $Place) {
                $script:log.Clear()
                $script:text = $Text
                $script:place = $Place
                $script:scrolled = $false
                $script:scrollFails = $false
                $script:afterScroll = 'whole'
            }
            function Try-Reach([string] $Theme = 'Light') {
                try { Assert-AgentSandboxesEmptyStateTitleReachable $Theme; 'passed' } catch { $_.Exception.Message }
            }
            $fold = 'The Light Agent Sandboxes empty-state title is below the fold at 900x640.'

            # Normal text: the title is on the first screen, found as it was, and there is no scrolling.
            Reset-Page 1.0 'first-screen'
            Assert-True ((Try-Reach) -ceq 'passed') 'A title on the first screen must pass at normal text.'
            Assert-True (@($script:log | Where-Object { $_ -like 'scroll:*' }).Count -eq 0) 'Normal text must not scroll to the title.'
            Assert-True ($script:log -contains 'bounds:AgentSandboxesEmptyStateTitle Light') "The bounds are asked: $($script:log -join ' | ')"
            # Normal text: a title below the first screen is a fault of the page, and it is not scrolled to.
            Reset-Page 1.0 'below'
            Assert-True ((Try-Reach) -ceq $fold) 'A title below the fold must fail at normal text.'
            Assert-True (@($script:log | Where-Object { $_ -like 'scroll:*' }).Count -eq 0) 'Normal text must not scroll to hide a title below the fold.'
            Reset-Page 1.0 'missing'
            Assert-True ((Try-Reach) -ceq $fold) 'A title that is not there must fail at normal text.'
            Assert-True ((Try-Reach 'Dark') -ceq 'The Dark Agent Sandboxes empty-state title is below the fold at 900x640.') 'The message names the theme.'

            # Larger text: the title is below the fold, and the check goes there like a person, then asks for it whole in the window.
            Reset-Page 2.0 'below'
            Assert-True ((Try-Reach) -ceq 'passed') 'A title that is reached by scrolling must pass at 200% text.'
            $order = @($script:log | Where-Object { $_ -cne 'find' } | ForEach-Object { if ($_ -like 'scroll:*') { 'scroll' } else { 'bounds' } })
            Assert-True (($order -join '>') -ceq 'scroll>bounds') "Scroll, then bounds: $($script:log -join ' | ')"
            Assert-True ($script:log -contains 'scroll:the Light Agent Sandboxes empty-state title scrolled into view') "The scroll says what it is for: $($script:log -join ' | ')"
            Reset-Page 1.25 'below'
            Assert-True ((Try-Reach 'Dark') -ceq 'passed') 'Any text above 100% scrolls to the title.'
            # A title that is on the first screen at 200% text passes too.
            Reset-Page 2.0 'first-screen'
            Assert-True ((Try-Reach) -ceq 'passed') 'A title on the first screen must pass at 200% text.'

            # Larger text: the page can't be scrolled to the title, or the title is not whole in the window after the scroll.
            Reset-Page 2.0 'below'
            $script:scrollFails = $true
            $stuck = Try-Reach
            Assert-True ($stuck -like '*must settle with positive, on-screen bounds wholly inside its viewport.') "A title that can't be scrolled to must fail: $stuck"
            Reset-Page 2.0 'below'
            $script:afterScroll = 'outside'
            $outside = Try-Reach
            Assert-True ($outside -ceq 'AgentSandboxesEmptyStateTitle Light must have positive, on-screen bounds wholly inside its viewport.') "A title outside the window after the scroll must fail: $outside"
            Reset-Page 2.0 'missing'
            $script:scrollFails = $true
            Assert-True ((Try-Reach) -like '*must settle with positive*') 'A title that is not there must fail at 200% text.'
            """);

        Assert.True(run.ExitCode == 0, $"The empty-state title was judged wrongly: {run.Output}\n{run.Error}");
    }
}
