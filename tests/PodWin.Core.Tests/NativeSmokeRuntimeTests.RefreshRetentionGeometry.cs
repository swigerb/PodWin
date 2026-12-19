namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    // The real Assert-RefreshRetention runs against stub UIA elements. Offsets and bounds follow a
    // 72 DIP row pitch with the anchor row half clipped at 35964, as in the hosted x64 failure.
    [Fact]
    public async Task RefreshRetentionRecordsGeometryTraceWithoutChangingTheVerdict()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Get-InventoryViewport", "Get-InventoryOffset", "Get-InventoryExtentHeight",
                "Get-RefreshRetentionGeometry", "Assert-RefreshRetention"
            ],
            $$"""
            $TimeoutSeconds = 10
            $global:State = @{}

            function New-Rect([double] $Left, [double] $Top, [double] $Width, [double] $Height) {
                [pscustomobject]@{ Left = $Left; Top = $Top; Width = $Width; Height = $Height }
            }

            function New-Element([string] $Id, [string] $Name, [string] $Kind) {
                $current = [pscustomobject]@{
                    AutomationId = $Id; Name = $Name; IsEnabled = $true; IsOffscreen = $false
                }
                $current | Add-Member -MemberType ScriptProperty -Name ItemStatus -Value {
                    'NativeSmoke;Reads=2;Scrolls=ContainerInventory/ScrollViewer:Viewport=1319x72,Extent=1319x72000,' +
                        "Offset=0x$($global:State.Offset),Scrollable=0x71928|" +
                        'ContainersPageViewport:Viewport=915x569,Extent=915x900,Offset=0x0,Scrollable=0x331'
                }
                $current | Add-Member -MemberType ScriptProperty -Name BoundingRectangle -Value {
                    if ($this.AutomationId -like 'ContainerRow_*') {
                        New-Rect 10 (100 + 36000 - $global:State.Offset) 1300 72
                    }
                    else { New-Rect 10 100 1300 72 }
                }
                $element = [pscustomobject]@{ Current = $current }
                $element | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
                $element | Add-Member -MemberType ScriptMethod -Name SetFocus -Value {}
                $element | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                    param($Pattern)
                    $pattern = [pscustomobject]@{ Current = [pscustomobject]@{} }
                    $pattern.Current | Add-Member -MemberType ScriptProperty -Name IsSelected -Value {
                        $global:State.Selected
                    }
                    $pattern | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value { param($a, $b) }
                    $pattern | Add-Member -MemberType ScriptMethod -Name Select -Value {}
                    $pattern | Add-Member -MemberType ScriptMethod -Name Invoke -Value {
                        $global:State.Offset += $global:State.Drift
                        $global:State.Selected = $global:State.SelectedAfter
                        $global:State.Focus = $global:State.FocusAfter
                    }
                    $pattern
                }
                $element
            }

            $global:Elements = @{
                PageTitle = New-Element 'PageTitle' 'Containers'
                ContainerInventory = New-Element 'ContainerInventory' 'Containers'
                RefreshButton = New-Element 'RefreshButton' 'Refresh'
                ContainerRow_1 = New-Element 'ContainerRow_1' 'smoke-web-0500'
                ContainerInspectorName = New-Element 'ContainerInspectorName' 'smoke-web-0500'
            }
            $window = $global:Elements.PageTitle
            function By-Id([string] $Id) { $global:Elements[$Id] }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $result = & $Condition
                if ($result) { $result } else { $true }
            }
            function Wait-ForStableOffset([string] $ListId) { $global:State.Offset }
            function Set-RefreshAnchorClippedAtBottom($ListId, $RowAutomationId, $RowText, $Fraction) { $global:State.Offset }
            function Get-ListItems($List) { @($global:Elements.ContainerRow_1) }
            function Find-RowByText($List, [string] $RowText) { $global:Elements.ContainerRow_1 }
            function Get-RowTexts($Row) { @('smoke-web-0500') }
            function Test-VisibleBounds($Element, $Bounds) { $true }
            function Test-FocusOnRow([string] $RowText) { $global:State.Focus }
            function Test-UiElementUnavailable($Exception) { $false }
            function Assert-Calls($Expected, $Calls) {}
            function Wait-ContainerCaption($Text, $Description) {}
            function Format-FocusedElementFailureDetails($Element, [switch] $IncludeControlType) { 'Id=FocusStub' }
            function Write-Host { param([Parameter(ValueFromRemainingArguments)] $Text) $global:Hosted += ($Text -join ' ') }
            function Start-Sleep {
                param([int] $Milliseconds)
                $global:Slept += $Milliseconds
                if ($global:State.SleepOffsets.Count -gt 0) {
                    $global:State.Offset = $global:State.SleepOffsets[0]
                    $global:State.SleepOffsets = @($global:State.SleepOffsets | Select-Object -Skip 1)
                }
            }

            function Invoke-Case(
                [double] $Drift, [bool] $Mouse = $true, [bool] $Clipped = $true,
                [bool] $FocusAfter = $true, [bool] $SelectedAfter = $true, [double[]] $SleepOffsets = @()) {
                $global:State = @{
                    Offset = 35964.0; Drift = $Drift; Selected = $true; SelectedAfter = $SelectedAfter
                    Focus = $true; FocusAfter = $FocusAfter; SleepOffsets = $SleepOffsets
                }
                $global:Hosted = @()
                $global:Slept = @()
                $MinimumSize = $Clipped
                $caught = $null
                try {
                    Assert-RefreshRetention 'Containers mouse' 'ContainerInventory' '^smoke-web-\d{4}$' `
                        { By-Id 'RefreshButton' } 4 'trace' 'ContainerInspectorName' '1,000 of 1,000 containers' `
                        -FocusRefreshButton:$Mouse
                }
                catch { $caught = $_.Exception.Message }
                [pscustomobject]@{ Error = $caught; Hosted = ($global:Hosted -join "`n"); Slept = @($global:Slept) }
            }

            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            foreach ($mouse in $true, $false) {
                $pass = Invoke-Case 0 $mouse
                Assert-True ($null -eq $pass.Error) "Unchanged offset must pass (mouse=$mouse): $($pass.Error)"
                Assert-True ($pass.Slept.Count -eq 0) 'The success path must not sleep or retry.'
                foreach ($point in 'a-anchor-captured', 'b-refresh-finished', 'c-offset-settled', 'd-assertion') {
                    Assert-True ($pass.Hosted -match "RefreshGeometry\[$point\]: Offset=35964; Extent=72000; ViewportDip=72; Row=10,136 1300x72; List=10,100 1300x72; Focused=Id=FocusStub; Scrolls=ContainerInventory/ScrollViewer:Viewport=1319x72") `
                        "Pass trace is missing or wrong for $point (mouse=$mouse): $($pass.Hosted)"
                }
                Assert-True ($pass.Hosted -notmatch 'e1-after-failure') 'Failure-only samples ran on a passing case.'
                Assert-True ($pass.Hosted -match 'ContainersPageViewport:Viewport=915x569') 'The page scroll metrics are missing.'
                $edge = Invoke-Case 1.0 $mouse
                Assert-True ($null -eq $edge.Error) 'A 1.0 DIP delta stays inside the exact tolerance.'
                $over = Invoke-Case 1.5 $mouse
                Assert-True ($null -ne $over.Error) 'A 1.5 DIP drift must still fail.'

                $drift = Invoke-Case 64 $mouse -SleepOffsets 36028, 36028, 36040, 36040, 36040
                Assert-True ($null -ne $drift.Error -and $drift.Error -match 'lost scroll offset, focus, or selection\.') `
                    "A +64 drift must fail (mouse=$mouse): $($drift.Error)"
                Assert-True ($drift.Slept.Count -eq 5 -and (($drift.Slept | Measure-Object -Sum).Sum -eq 2000)) 'Failure samples must be five 400 ms steps.'
                $messages = @{
                    'a-anchor-captured' = 'Offset=35964; Extent=72000; ViewportDip=72; Row=10,136 1300x72'
                    'b-refresh-finished' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'c-offset-settled' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'd-assertion' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'e1-after-failure' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'e2-after-failure' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'e3-after-failure' = 'Offset=36040; Extent=72000; ViewportDip=72; Row=10,60 1300x72'
                    'e4-after-failure' = 'Offset=36040; Extent=72000; ViewportDip=72; Row=10,60 1300x72'
                    'e5-after-failure' = 'Offset=36040; Extent=72000; ViewportDip=72; Row=10,60 1300x72'
                }
                foreach ($point in $messages.Keys) {
                    Assert-True ($drift.Error.Contains("RefreshGeometry[$point]: $($messages[$point]); List=10,100 1300x72; Focused=")) `
                        "Failure message lacks sample $point with its numbers: $($drift.Error)"
                }

                foreach ($negative in @(
                        (Invoke-Case -64 $mouse), (Invoke-Case 0 $mouse -FocusAfter $false),
                        (Invoke-Case 0 $mouse -SelectedAfter $false))) {
                    Assert-True ($null -ne $negative.Error) 'A negative delta, lost focus or lost selection must fail.'
                    Assert-True ($negative.Slept.Count -eq 5) 'Every clipped failure records the extra samples.'
                }
            }

            $plain = Invoke-Case 64 $true -Clipped $false
            Assert-True ($null -ne $plain.Error -and $plain.Error -notmatch 'RefreshGeometry') `
                'The non-clipped variant must keep the exact check and carry no clipped-anchor trace.'
            Assert-True ($plain.Slept.Count -eq 0) 'The non-clipped variant must not sample.'
            $plainPass = Invoke-Case 0 $true -Clipped $false
            Assert-True ($null -eq $plainPass.Error -and $plainPass.Hosted -notmatch 'RefreshGeometry') `
                'The non-clipped passing variant must not trace.'
            """);

        Assert.True(run.ExitCode == 0,
            $"Refresh retention geometry trace behavior failed: {run.Output}\n{run.Error}");
    }
}
