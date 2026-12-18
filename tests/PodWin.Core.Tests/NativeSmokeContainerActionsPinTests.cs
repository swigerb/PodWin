using System.Text.Json;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task ContainerActionsM4UsesResolvedLocalizedRunningStateAndRejectsMismatch()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerActions"], """
            $journey = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Assert-ContainerActions'
            }, $true)
            $delete = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.IfStatementAst] -and
                $node.Clauses[0].Item1.Extent.Text.Trim() -ceq '$action -eq ''Delete'''
            }, $true))
            if ($delete.Count -ne 1) { throw "Expected one Delete clause; found $($delete.Count)." }
            $statements = @($delete[0].Clauses[0].Item2.Statements)
            $resolved = @($statements | Where-Object {
                $_ -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $_.Extent.Text.Contains('$expectedRunning =')
            })
            $guard = @($statements | Where-Object {
                $_ -is [System.Management.Automation.Language.IfStatementAst] -and
                $_.Extent.Text.Contains('ConsentFieldValue3')
            })
            if ($resolved.Count -ne 1 -or $guard.Count -ne 1) {
                throw "M4 expected one localized assignment and one running-state guard."
            }
            $probe = [scriptblock]::Create(
                $resolved[0].Extent.Text + "`n" + $guard[0].Extent.Text)
            $script:resourceCalls = 0
            $script:expectCalls = 0
            $script:resourceKey = ''
            function Get-ResourceValue([string] $Key) {
                $script:resourceCalls++
                $script:resourceKey = $Key
                'raw-running'
            }
            function Get-ExpectedUiText([string] $Text) {
                $script:expectCalls++
                if ($Text -cne 'raw-running') { throw "Unexpected raw resource: $Text" }
                '[pseudo running]'
            }
            function By-Id([string] $Id) {
                if ($Id -cne 'ConsentFieldValue3') { throw "Unexpected lookup: $Id" }
                [pscustomobject]@{ Id = $Id }
            }
            function Read-ElementText($Element) { $script:actualRunning }

            $script:actualRunning = '[pseudo running]'
            . $probe
            $script:actualRunning = 'Yes'
            $rejectedMismatch = $false
            try { . $probe } catch { $rejectedMismatch = $true }
            [pscustomobject]@{
                ResourceCalls = $script:resourceCalls
                ExpectedUiCalls = $script:expectCalls
                ResourceKey = $script:resourceKey
                RejectedMismatch = $rejectedMismatch
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(2, document.RootElement.GetProperty("ResourceCalls").GetInt32());
        Assert.Equal(2, document.RootElement.GetProperty("ExpectedUiCalls").GetInt32());
        Assert.Equal(
            "ContainersDeleteStateRunning",
            document.RootElement.GetProperty("ResourceKey").GetString());
        Assert.True(document.RootElement.GetProperty("RejectedMismatch").GetBoolean());
    }

    [Fact]
    public async Task ContainerActionsM8RequiresExactlyOneVolumeInspect()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-VolumesJourney"], """
            $journey = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Assert-VolumesJourney'
            }, $true)
            $guard = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.IfStatementAst] -and
                $node.Clauses[0].Item1.Extent.Text.Contains('Get-VolumeInspectCount') -and
                $node.Clauses[0].Item1.Extent.Text.Contains('$volumeInspectBefore')
            }, $true))
            if ($guard.Count -ne 1) { throw "Expected one M8 inspect-count guard; found $($guard.Count)." }
            $probe = [scriptblock]::Create($guard[0].Extent.Text)
            $script:inspectCalls = 0
            $script:inspectCount = 8
            function Get-VolumeInspectCount {
                $script:inspectCalls++
                $script:inspectCount
            }

            $volumeInspectBefore = 7
            . $probe
            $script:inspectCount = 7
            $rejectedWrongCount = $false
            try { . $probe } catch { $rejectedWrongCount = $true }
            $script:inspectCount = 9
            $rejectedOverCount = $false
            try { . $probe } catch { $rejectedOverCount = $true }
            $script:inspectCount = 8
            $acceptedOne = $false
            try { . $probe; $acceptedOne = $true } catch { }
            [pscustomobject]@{
                InspectCalls = $script:inspectCalls
                RejectedWrongCount = $rejectedWrongCount
                RejectedOverCount = $rejectedOverCount
                AcceptedOne = $acceptedOne
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(4, document.RootElement.GetProperty("InspectCalls").GetInt32());
        Assert.True(document.RootElement.GetProperty("RejectedWrongCount").GetBoolean());
        Assert.True(document.RootElement.GetProperty("RejectedOverCount").GetBoolean());
        Assert.True(document.RootElement.GetProperty("AcceptedOne").GetBoolean());
    }

    [Fact]
    public async Task ContainerActionsM10UsesAndValidatesLocalizedPlaceholder()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-VolumesJourney"], """
            $journey = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Assert-VolumesJourney'
            }, $true)
            $placeholderBlock = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.IfStatementAst] -and
                $node.Clauses[0].Item1.Extent.Text.Trim() -ceq '$PseudoLocale' -and
                $node.Extent.Text.Contains('Find-DescendantByExactName') -and
                $node.Extent.Text.Contains('volumes-pseudo-locale-filter')
            }, $true))
            if ($placeholderBlock.Count -ne 1) {
                throw "Expected one M10 placeholder block; found $($placeholderBlock.Count)."
            }
            $probe = [scriptblock]::Create($placeholderBlock[0].Extent.Text)
            $script:resourceCalls = 0
            $script:expectedCalls = 0
            $script:visibilityCalls = 0
            $script:screenshotCalls = 0
            $script:placeholderName = '[localized placeholder]'
            $script:placeholder = [pscustomobject]@{
                Current = [pscustomobject]@{ Name = $script:placeholderName }
            }
            function Get-ResourceValue([string] $Key) {
                $script:resourceCalls++
                $Key
            }
            function Get-ExpectedUiText([string] $Text) {
                $script:expectedCalls++
                if ($Text -cne 'VolumesSearch.PlaceholderText') { throw "Unexpected resource: $Text" }
                '[localized placeholder]'
            }
            function By-Id([string] $Id) {
                if ($Id -cne 'VolumesSearch') { throw "Unexpected lookup: $Id" }
                [pscustomobject]@{ Id = $Id }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function Find-DescendantByExactName($Root, [string] $Name) {
                $script:placeholder.Current.Name = $script:placeholderName
                $script:placeholder
            }
            function Assert-VisibleBounds($Element, $Bounds, [string] $Description) {
                $script:visibilityCalls++
            }
            function Save-DetailsScreenshot([string] $Name) { $script:screenshotCalls++ }
            function Write-Host($Object) { }
            $PseudoLocale = $true
            $window = [pscustomobject]@{
                Current = [pscustomobject]@{ BoundingRectangle = 'window-bounds' }
            }

            . $probe
            $script:placeholderName = 'english placeholder'
            $rejectedMismatch = $false
            try { . $probe } catch { $rejectedMismatch = $true }
            [pscustomobject]@{
                ResourceCalls = $script:resourceCalls
                ExpectedUiCalls = $script:expectedCalls
                VisibilityCalls = $script:visibilityCalls
                ScreenshotCalls = $script:screenshotCalls
                RejectedMismatch = $rejectedMismatch
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(2, document.RootElement.GetProperty("ResourceCalls").GetInt32());
        Assert.Equal(2, document.RootElement.GetProperty("ExpectedUiCalls").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("VisibilityCalls").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("ScreenshotCalls").GetInt32());
        Assert.True(document.RootElement.GetProperty("RejectedMismatch").GetBoolean());
    }

    [Fact]
    public async Task ContainerActionsCallsRowLookupBeforeOpeningTheActionMenu()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerActions"], """
            $journey = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Assert-ContainerActions'
            }, $true)
            $commands = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst]
            }, $true))
            $resolve = @($commands | Where-Object {
                $_.GetCommandName() -ceq 'Resolve-ContainerActionRow'
            })
            $invoke = @($commands | Where-Object {
                $_.GetCommandName() -ceq 'Invoke-Button' -and
                $_.Extent.Text.Contains("'ContainerActions_'")
            })
            if ($resolve.Count -ne 1 -or $invoke.Count -lt 1) {
                throw "Expected one row lookup and at least one ContainerActions menu invocation."
            }
            if ($resolve[0].Extent.StartOffset -ge $invoke[0].Extent.StartOffset) {
                throw "Resolve-ContainerActionRow must precede opening the ContainerActions menu."
            }
            $script:calls = @()
            function Resolve-ContainerActionRow($Action) {
                $script:calls += 'resolve'
            }
            function Invoke-Button([string] $Id, [switch] $Prefix) {
                if ($Id -ceq 'ContainerActions_') { $script:calls += 'invoke' }
            }
            $containerActions = [pscustomobject]@{ Current = [pscustomobject]@{ AutomationId = 'ContainerActions_target' } }
            . ([scriptblock]::Create($resolve[0].Extent.Text))
            . ([scriptblock]::Create($invoke[0].Extent.Text))
            [pscustomobject]@{ Calls = ($script:calls -join ',') } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("resolve,invoke", document.RootElement.GetProperty("Calls").GetString());
    }

    [Fact]
    public async Task ContainerActionsRowLookupReturnsTheActionsOwnListViewItem()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Resolve-ContainerActionRow"], """
            function New-Node([string] $Id, [string] $ClassName) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        AutomationId = $Id
                        ClassName = $ClassName
                    }
                }
            }
            $action = New-Node 'ContainerActions_target' 'Button'
            $inner = New-Node 'ActionHost' 'Grid'
            $otherRow = New-Node 'ContainerRow_other' 'ListViewItem'
            $wrongClassRow = New-Node 'ContainerRow_target' 'Grid'
            $ownRow = New-Node 'ContainerRow_target' 'ListViewItem'
            $result = Resolve-ContainerActionRow $action {
                param($Candidate)
                if ([object]::ReferenceEquals($Candidate, $action)) { $inner }
                elseif ([object]::ReferenceEquals($Candidate, $inner)) { $otherRow }
                elseif ([object]::ReferenceEquals($Candidate, $otherRow)) { $wrongClassRow }
                elseif ([object]::ReferenceEquals($Candidate, $wrongClassRow)) { $ownRow }
                else { $null }
            }
            [pscustomobject]@{
                Id = $result.Current.AutomationId
                ClassName = $result.Current.ClassName
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("ContainerRow_target", document.RootElement.GetProperty("Id").GetString());
        Assert.Equal("ListViewItem", document.RootElement.GetProperty("ClassName").GetString());
    }
}
