using PodWin.App;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Theory]
    [InlineData(NativeSmokeRuntime.PseudoLocaleArgument)]
    [InlineData(NativeSmokeRuntime.RightToLeftArgument)]
    public void ContainerActionsAllowsOnePresentationModifier(string modifier)
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument, modifier]);

        Assert.NotNull(runtime);
    }

    [Fact]
    public void ContainerActionsAllowsBothPresentationModifiers()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
        [
            NativeSmokeRuntime.ContainerActionsArgument,
            NativeSmokeRuntime.PseudoLocaleArgument,
            NativeSmokeRuntime.RightToLeftArgument
        ]);

        Assert.NotNull(runtime);
    }

    [Fact]
    public void ContainerActionsStillRejectsAnotherScenario()
    {
        var error = Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument, NativeSmokeRuntime.LargeInventoryArgument]));

        Assert.StartsWith(
            "The container-actions native smoke scenario runs alone.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerActionsRunsAlonePredicateExcludesOnlyPresentationModifiers()
    {
        var nativeRuntime = SourceTree.Read(
            Path.Combine("src", "PodWin.App", "NativeSmokeRuntime.cs"));
        var guardStart = nativeRuntime.IndexOf(
            "if (containerActions && arguments.Count",
            StringComparison.Ordinal);
        var guardEnd = nativeRuntime.IndexOf(
            "if (containerStart && arguments.Count",
            guardStart,
            StringComparison.Ordinal);

        Assert.True(guardStart >= 0 && guardEnd > guardStart);
        var guard = nativeRuntime[guardStart..guardEnd];
        Assert.Contains("argument != PseudoLocaleArgument", guard, StringComparison.Ordinal);
        Assert.Contains("argument != RightToLeftArgument", guard, StringComparison.Ordinal);
        Assert.DoesNotContain("argument != ImageTagArgument", guard, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerActionsDeleteUsesLocalizedExpectedRunningText()
    {
        var script = HarnessSource.ReadSource().ReplaceLineEndings("\n");

        Assert.DoesNotContain("-cne 'Yes'", script, StringComparison.Ordinal);
        Assert.Matches(
            @"Get-ExpectedUiText\s+\(\s*Get-ResourceValue 'ContainersDeleteStateRunning'\)",
            script);
    }

    [Fact]
    public async Task ContainerActionsInvokesTheFlyoutItemAsAPopupThatMayExtendPastTheWindow()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
        ["Assert-ContainerActions", "Invoke-Button", "Test-VisibleBounds", "Test-BoundsInViewport"],
        """
        $calls = @((Get-Command Assert-ContainerActions).ScriptBlock.Ast.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -ceq 'Invoke-Button' -and
                $node.Extent.Text.Contains('$actionId')
        }, $true))
        if ($calls.Count -ne 1) { throw "Expected one flyout item invocation; found $($calls.Count)." }
        $callText = $calls[0].Extent.Text
        # Keep the real bounds logic but accept the UIA stub (the real parameter type needs a live element).
        $untyped = (Get-Command Test-VisibleBounds).ScriptBlock.Ast.Extent.Text.Replace(
            '[System.Windows.Automation.AutomationElement] $Element', '$Element')
        if ($untyped -notmatch 'Test-VisibleBounds') { throw 'Test-VisibleBounds was not extracted.' }
        . ([scriptblock]::Create($untyped))

        Add-Type -AssemblyName WindowsBase
        $window = [pscustomobject]@{ Current = [pscustomobject]@{
            BoundingRectangle = [System.Windows.Rect]::new(0, 0, 900, 640) } }
        $SessionFlyoutControlIds = @()
        $script:invoked = 0
        $pattern = [pscustomobject]@{}
        $pattern | Add-Member -MemberType ScriptMethod -Name Invoke -Value { $script:invoked++ }
        $item = [pscustomobject]@{
            Current = [pscustomobject]@{
                IsEnabled = $true
                IsOffscreen = $false
                ControlType = [System.Windows.Automation.ControlType]::MenuItem
                BoundingRectangle = [System.Windows.Rect]::new(820, 300, 240, 32)
            }
        }
        $item | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value { param($p) $pattern }
        function By-IdPrefix([string] $Prefix) { $item }
        function Test-PodWinOwnedElement($Element) { $true }
        function Show-Element($Element) { }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            $result = & $Condition
            if (-not $result) { throw "Native UI assertion timed out: $Description" }
            $result
        }

        $actionId = 'ContainerDeleteAction_'
        $log = (Invoke-Expression $callText 6>&1 | Out-String)
        if ($script:invoked -ne 1) { throw "The partly clipped flyout item was invoked $script:invoked times." }
        if ($log -notmatch 'Popup ContainerDeleteAction_ bounds=.*; owner=') {
            throw "The popup invocation did not log the item bounds and owner rect: $log"
        }
        """);

        Assert.True(run.ExitCode == 0, $"Container flyout popup invocation failed: {run.Output}\n{run.Error}");
    }
}
