namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    // Find-RowByText skips rows that are off screen. Before, one wait covered the row, its selection, its focus and its place
    // on screen, so the hosted run said "selected and focused" about a row that was both and only lay below the list.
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
            function Find-RowByText($List, [string] $RowText) { if ($global:Case.Visible) { $global:Elements.ContainerRow_1 } }
            function Test-FocusOnRow([string] $RowText) { $global:Case.Focused }

            function Invoke-Case([bool] $InTree, [bool] $Selected, [bool] $Focused, [bool] $Visible) {
                $global:Case = @{ InTree = $InTree; Selected = $Selected; Focused = $Focused; Visible = $Visible }
                try {
                    Assert-RefreshRetention 'Containers' 'ContainerInventory' '^smoke-web-\d{4}$' `
                        { By-Id 'RefreshButton' } 1 'trace' '' ''
                }
                catch { return $_.Exception.Message }
                'the call did not throw'
            }

            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            $notInTree = Invoke-Case $false $true $true $true
            Assert-True ($notInTree -match 'row smoke-web-0500 in the UI Automation tree$') "Not in the tree: $notInTree"

            foreach ($case in @(@($true, $false, $true, $true, 'not selected'), @($true, $true, $false, $true, 'not focused'))) {
                $message = Invoke-Case $case[0] $case[1] $case[2] $case[3]
                Assert-True ($message -match 'row smoke-web-0500 selected and focused$') "Row $($case[4]): $message"
            }

            $notVisible = Invoke-Case $true $true $true $false
            Assert-True ($notVisible -match 'row smoke-web-0500 to come into view \(it is selected and focused, but not visible\)$') `
                "Selected and focused but not visible: $notVisible"

            # A row that is there, selected, focused and in view passes all three waits and goes on to the refresh button.
            $inView = Invoke-Case $true $true $true $true
            Assert-True ($inView -match 'refresh button$') "In view: $inView"
            """);

        Assert.True(run.ExitCode == 0,
            $"Refresh retention did not name the missing part of the row: {run.Output}\n{run.Error}");
    }
}
