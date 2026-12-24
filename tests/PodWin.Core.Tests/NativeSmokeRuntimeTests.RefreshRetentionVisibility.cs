namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    // Find-RowByText skips rows that are off screen. Before, one wait covered the row, its selection, its focus and its place
    // on screen, so the hosted run said "selected and focused" about a row that was both and only lay below the list. The
    // first two waits name what is missing, and the last one needs all three at the same moment: a bring-back that drops the
    // selection or the focus after the second wait must not pass, and its timeout says which of the three was missing.
    [Fact]
    public async Task RefreshRetentionNamesTheMissingPartWhenTheRowIsNotWhereItShouldBe()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-RefreshRetention"],
            """
            $TimeoutSeconds = 10
            $MinimumSize = $false
            $global:Case = @{}

            function New-Element([string] $Id, [string] $Name) {
                $element = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        AutomationId = $Id; Name = $Name; IsEnabled = $true; IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 10; Top = 100; Width = 1300; Height = 72 }
                    }
                }
                $element | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
                $element | Add-Member -MemberType ScriptMethod -Name SetFocus -Value {}
                $element | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                    param($Pattern)
                    $pattern = [pscustomobject]@{ Current = [pscustomobject]@{ IsSelected = $global:Case.Selected } }
                    $pattern | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value { param($a, $b) }
                    $pattern | Add-Member -MemberType ScriptMethod -Name Select -Value {}
                    $pattern
                }
                $element
            }

            $global:Elements = @{
                ContainerInventory = New-Element 'ContainerInventory' 'Containers'
                ContainerRow_1 = New-Element 'ContainerRow_1' 'smoke-web-0500'
            }
            $window = $global:Elements.ContainerInventory
            function By-Id([string] $Id) {
                if ($Id -eq 'ContainerRow_1' -and -not $global:Case.InTree) { return $null }
                $global:Elements[$Id]
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $result = & $Condition
                if ($result) { return $result }
                throw "Timed out waiting for $Description"
            }
            function Wait-ForStableOffset([string] $ListId) { 0 }
            function Get-ListItems($List) { @($global:Elements.ContainerRow_1) }
            function Get-RowTexts($Row) { @('smoke-web-0500') }
            function Test-VisibleBounds($Element, $Bounds) { $true }
            # The last wait looks for the row first. A bring-back that drops the focus or the selection does it by then.
            function Find-RowByText($List, [string] $RowText) {
                if ($global:Case.DropFocusAtLook) { $global:Case.Focused = $false }
                if ($global:Case.DropSelectionAtLook) { $global:Case.Selected = $false }
                if ($global:Case.Visible) { $global:Elements.ContainerRow_1 }
            }
            function Test-FocusOnRow([string] $RowText) { $global:Case.Focused }

            function Invoke-Case(
                [bool] $InTree, [bool] $Selected, [bool] $Focused, [bool] $Visible,
                [bool] $DropFocusAtLook = $false, [bool] $DropSelectionAtLook = $false) {
                $global:Case = @{
                    InTree = $InTree; Selected = $Selected; Focused = $Focused; Visible = $Visible
                    DropFocusAtLook = $DropFocusAtLook; DropSelectionAtLook = $DropSelectionAtLook
                }
                $message = 'the call did not throw'
                $original = [Console]::Error
                $captured = [System.IO.StringWriter]::new()
                [Console]::SetError($captured)
                try {
                    try {
                        Assert-RefreshRetention 'Containers' 'ContainerInventory' '^smoke-web-\d{4}$' `
                            { By-Id 'RefreshButton' } 1 'trace' '' ''
                    }
                    catch { $message = $_.Exception.Message }
                }
                finally { [Console]::SetError($original) }
                [pscustomobject]@{ Message = $message; Reading = $captured.ToString() }
            }

            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            $notInTree = Invoke-Case $false $true $true $true
            Assert-True ($notInTree.Message -match 'row smoke-web-0500 in the UI Automation tree$') "Not in the tree: $($notInTree.Message)"
            Assert-True ($notInTree.Reading -eq '') "A row that is not in the tree prints no reading: $($notInTree.Reading)"

            foreach ($case in @(@($true, $false, $true, $true, 'not selected'), @($true, $true, $false, $true, 'not focused'))) {
                $result = Invoke-Case $case[0] $case[1] $case[2] $case[3]
                Assert-True ($result.Message -match 'row smoke-web-0500 selected and focused$') "Row $($case[4]): $($result.Message)"
                Assert-True ($result.Reading -eq '') "Row $($case[4]) prints no reading: $($result.Reading)"
            }

            $atTheSameMoment = 'row smoke-web-0500 in view, selected and focused at the same moment$'
            $notVisible = Invoke-Case $true $true $true $false
            Assert-True ($notVisible.Message -match $atTheSameMoment) "Selected and focused but not visible: $($notVisible.Message)"
            Assert-True ($notVisible.Reading -match 'RefreshRetentionRowFailed; Label=Containers; Row=smoke-web-0500; InView=False; Selected=True; Focused=True') `
                "The reading says that only the place on screen was missing: $($notVisible.Reading)"

            # The last wait asked only for the place on screen, so a row that was selected and focused at the second wait and
            # was in view but lost one of them by the last look passed. Now it fails, and the reading names what was lost.
            $focusDropped = Invoke-Case $true $true $true $true -DropFocusAtLook $true
            Assert-True ($focusDropped.Message -match $atTheSameMoment) "A row that lost the focus: $($focusDropped.Message)"
            Assert-True ($focusDropped.Reading -match 'InView=True; Selected=True; Focused=False') "Lost focus: $($focusDropped.Reading)"
            $selectionDropped = Invoke-Case $true $true $true $true -DropSelectionAtLook $true
            Assert-True ($selectionDropped.Message -match $atTheSameMoment) "A row that lost the selection: $($selectionDropped.Message)"
            Assert-True ($selectionDropped.Reading -match 'InView=True; Selected=False; Focused=True') "Lost selection: $($selectionDropped.Reading)"

            # A row that is there, selected, focused and in view passes all three waits and goes on to the refresh button.
            $inView = Invoke-Case $true $true $true $true
            Assert-True ($inView.Message -match 'refresh button$') "In view: $($inView.Message)"
            Assert-True ($inView.Reading -eq '') "A row that is in place prints no reading: $($inView.Reading)"
            """);

        Assert.True(run.ExitCode == 0,
            $"Refresh retention did not name the missing part of the row: {run.Output}\n{run.Error}");
    }
}
