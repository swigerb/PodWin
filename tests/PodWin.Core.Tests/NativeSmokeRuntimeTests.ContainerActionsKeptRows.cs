using System.Text.Json;

namespace PodWin.Core.Tests;

// The hosted run of ec41c01e at 200% text with the pseudo-locale: "The refresh dropped the containers that were not deleted",
// while the page said "5 of 5 containers". The health containers make the list longer than the window, the page leaves the
// list where the Delete put it, and By-IdPrefix finds only a row that is in view.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task ARowThatTheRefreshKeptIsFoundAndScrolledToAlthoughItIsOutOfView()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable", "Find-DescendantByIdPrefix", "By-IdPrefix", "Get-KeptContainerActions"],
            """
            $keptId = 'ContainerActions_' + ('5' * 64)
            $outOfView = [pscustomobject]@{ Current = [pscustomobject]@{ AutomationId = $keptId; IsOffscreen = $true } }
            $elsewhere = [pscustomobject]@{ Current = [pscustomobject]@{ AutomationId = 'ContainerFilter'; IsOffscreen = $false } }
            $list = [pscustomobject]@{}
            $list | Add-Member -MemberType ScriptMethod -Name FindAll -Value { param($Scope, $Condition) @($elsewhere, $outOfView) }
            $window = $list
            function By-Id([string] $Id) { if ($Id -ceq 'ContainerInventory') { $list } }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            $script:scrolledTo = @()
            $script:focusKept = $false
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:focusKept = [bool] $PreserveFocus
                $found = & $Find
                $script:scrolledTo += $found.Current.AutomationId
                $found
            }

            $before = By-IdPrefix 'ContainerActions_'
            $kept = Get-KeptContainerActions
            [pscustomobject]@{
                ByIdPrefixSeesNothing = [bool] ($null -eq $before)
                Kept = [string] $kept.Current.AutomationId
                ScrolledTo = @($script:scrolledTo)
                FocusKept = $script:focusKept
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        // The lookup that the journey used found no row, although the list holds five.
        Assert.True(document.RootElement.GetProperty("ByIdPrefixSeesNothing").GetBoolean());
        var expected = "ContainerActions_" + new string('5', 64);
        Assert.Equal(expected, document.RootElement.GetProperty("Kept").GetString());
        Assert.Equal([expected], document.RootElement.GetProperty("ScrolledTo").EnumerateArray().Select(item => item.GetString()));
        Assert.True(document.RootElement.GetProperty("FocusKept").GetBoolean());
    }

    [Fact]
    public void TheLastStepOfTheContainerActionsJourneyScrollsToARowInsteadOfAskingWhatIsInView()
    {
        var source = HarnessSource.StripComments(HarnessSource.ReadSource()).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ContainerActions {");

        Assert.Contains("$null = Get-KeptContainerActions", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("-not (By-IdPrefix 'ContainerActions_')", journey, StringComparison.Ordinal);
        var kept = FunctionBody(source, "function Get-KeptContainerActions {");
        Assert.Contains("Find-DescendantByIdPrefix $list 'ContainerActions_' -IncludeOffscreen", kept, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport", kept, StringComparison.Ordinal);
    }
}
