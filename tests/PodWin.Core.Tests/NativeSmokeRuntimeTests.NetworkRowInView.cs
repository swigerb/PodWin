using System.Text.Json;

namespace PodWin.Core.Tests;

// The page leaves the network list where its last change put it, at the new row after a create, so at 200% text the first of four
// rows can be above what shows (the hosted run of 4507de07: "the network row podwin-smoke" in "Connect and Disconnect: last
// network"). UI Automation still lists that row, with its cells, but not among the rows that are not offscreen. The step scrolls
// to the row, as a person does, and then to the button that it needs.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task ARowOfTheNetworkListThatIsScrolledOutIsFoundByItsNameAndScrolledToBeforeItIsUsed()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Find-RowByTextAnywhere", "Get-NetworkRowNamePrefix", "Find-NetworkRowAnywhere", "Get-NetworkRow",
                "Get-NetworkRowButton", "Test-UiElementUnavailable"
            ],
            """
            $script:log = [System.Collections.Generic.List[string]]::new()
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 3; $attempt++) { $result = & $Condition; if ($result) { return $result } }
                throw "Timed out waiting for $Description."
            }
            function Get-ResourceValue([string] $Key) {
                if ($Key -cne 'NetworksRowAccessibleName') { throw "Unexpected resource $Key." }
                $script:o.Format
            }
            function Get-ExpectedUiText([string] $Text) { $Text }
            function By-Id([string] $Id) {
                if ($Id -cne 'NetworkInventory') { throw "Unexpected id $Id." }
                [pscustomobject]@{ Id = $Id }
            }
            # A row that is not realized has no cells and no buttons, and is not among the rows that are not offscreen either.
            function Get-RealizedListItems($List) { $script:o.Items }
            function Get-RowTexts($Row) { if ($Row.Realized) { $Row.Texts } else { @() } }
            function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
                if (-not $Root.Realized -or $script:o.NoButtons) { return }
                $Root.Buttons | Where-Object { $_.Id.StartsWith($Prefix, [StringComparison]::Ordinal) -and ($IncludeOffscreen -or -not $_.Offscreen) } |
                    Select-Object -First 1
            }
            # The real one scrolls what it is given into view and answers it when it is whole there. The fake says what it got.
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $element = & $Find
                if (-not $element) { throw "Timed out waiting for $Description." }
                $script:log.Add("in-view:$($element.Id)|offscreen=$($element.Offscreen)$(if ($PreserveFocus) { '|focus-kept' })")
                $element
            }
            function New-Row([string] $Name, [string[]] $Texts, [bool] $Realized, [bool] $ButtonOffscreen = $false) {
                $id = $Name.Split(',')[0]
                $row = [pscustomobject]@{
                    Texts = $Texts; Realized = $Realized; Current = [pscustomobject]@{ Name = $Name }
                    Buttons = @([pscustomobject]@{ Id = "NetworkActions_$id"; Offscreen = $ButtonOffscreen })
                }
                $row | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    $scroller = [pscustomobject]@{ Owner = $this }
                    $scroller | Add-Member ScriptMethod ScrollIntoView {
                        $script:log.Add("scroll:$($this.Owner.Current.Name)")
                        $this.Owner.Realized = $true
                    }
                    $scroller
                }
                $row
            }
            function Try-Row([hashtable] $Case, [string] $Name) {
                $script:o = @{ Format = '{0}, {1}'; NoButtons = $false }
                foreach ($key in $Case.Keys) { $script:o[$key] = $Case[$key] }
                $script:log.Clear()
                $found = ''
                $failure = ''
                try { $found = (Get-NetworkRow $Name).Current.Name } catch { $failure = $_.Exception.Message }
                [pscustomobject]@{ Found = $found; Failure = $failure; Log = @($script:log) }
            }
            function Try-Button($Row, [string] $Prefix) {
                $script:o = @{ Format = '{0}, {1}'; NoButtons = $false }
                $script:log.Clear()
                $found = ''
                $failure = ''
                try { $found = (Get-NetworkRowButton $Row $Prefix "the $Prefix button").Id } catch { $failure = $_.Exception.Message }
                [pscustomobject]@{ Found = $found; Failure = $failure; Log = @($script:log) }
            }
            $four = @(
                (New-Row 'podwin-smoke, bridge / local' @('podwin-smoke', '0123456789ab') $true)
                (New-Row 'zz-lag, bridge / local' @('zz-lag', 'ae79eaa7f415') $true)
                (New-Row 'zz-net, bridge / local' @('zz-net', 'e0f20de997d5') $true)
                (New-Row 'zz-refresh-fails, bridge / local' @('zz-refresh-fails', '0e0ce11ea383') $true))
            [pscustomobject]@{
                InView = Try-Row @{ Items = $four } 'zz-net'
                ScrolledOut = Try-Row @{ Items = $four } 'podwin-smoke'
                NotRealized = Try-Row @{ Items = @((New-Row 'podwin-smoke, bridge / local' @('podwin-smoke') $false)) } 'podwin-smoke'
                NeverGetsButtons = Try-Row @{ Items = $four; NoButtons = $true } 'zz-net'
                OtherNameWithTheSameStart = Try-Row @{ Items = @((New-Row 'zz-net-2, bridge / local' @('zz-net-2') $true)) } 'zz-net'
                NameOfAnotherKind = Try-Row @{ Items = @((New-Row 'x, zz-net' @('x') $true)) } 'zz-net'
                Pseudo = Try-Row @{
                    Format = '[{0}, {1}~~]'
                    Items = @((New-Row '[zz-net, bridge / local~~]' @('zz-net') $false)) } 'zz-net'
                NoList = Try-Row @{ Items = @() } 'zz-net'
                OffscreenButton = Try-Button (New-Row 'zz-net, bridge / local' @('zz-net') $true $true) 'NetworkActions_'
                NoSuchButton = Try-Button (New-Row 'zz-net, bridge / local' @('zz-net') $true) 'NetworkEndpoints_'
            } | ConvertTo-Json -Depth 5 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The network row run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string Found(string name) => result.GetProperty(name).GetProperty("Found").GetString()!;
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;
        string[] Log(string name) => result.GetProperty(name).GetProperty("Log").EnumerateArray().Select(e => e.GetString()!).ToArray();

        // The row is scrolled to, whether it is in view or above it, and only then handed on.
        Assert.Equal("zz-net, bridge / local", Found("InView"));
        Assert.Equal(["scroll:zz-net, bridge / local"], Log("InView"));
        Assert.Equal("podwin-smoke, bridge / local", Found("ScrolledOut"));
        Assert.Equal(["scroll:podwin-smoke, bridge / local"], Log("ScrolledOut"));

        // A row that is not realized has no cells, and its name says whose it is: the network, then its kind, in the language of
        // the run. It gets its buttons from the scroll, and a row that does not get them is not handed on. A name that only
        // starts like it, or has it in another place, is another row.
        Assert.Equal("podwin-smoke, bridge / local", Found("NotRealized"));
        Assert.Equal(["scroll:podwin-smoke, bridge / local"], Log("NotRealized"));
        Assert.Equal("[zz-net, bridge / local~~]", Found("Pseudo"));
        Assert.Equal("Timed out waiting for the network row zz-net, scrolled to.", Failure("NeverGetsButtons"));
        Assert.Equal("Timed out waiting for the network row zz-net, scrolled to.", Failure("OtherNameWithTheSameStart"));
        Assert.Equal("Timed out waiting for the network row zz-net, scrolled to.", Failure("NameOfAnotherKind"));
        Assert.Equal("Timed out waiting for the network row zz-net, scrolled to.", Failure("NoList"));
        Assert.Empty(Log("NoList"));

        // A button that is out of view is scrolled to, without moving the keyboard focus, and one that is not there is a timeout.
        Assert.Equal("NetworkActions_zz-net", Found("OffscreenButton"));
        Assert.Equal(["in-view:NetworkActions_zz-net|offscreen=True|focus-kept"], Log("OffscreenButton"));
        Assert.Equal("Timed out waiting for the NetworkEndpoints_ button.", Failure("NoSuchButton"));
    }

    // Every step that uses a network row gets the row, and then the button that it needs, through the steps that scroll to them.
    [Fact]
    public void EveryStepThatUsesANetworkRowGetsItAndItsButtonInViewFirst()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");

        var get = FunctionBody(source, "function Get-NetworkRow(");
        Assert.Contains("Find-NetworkRowAnywhere $list $Name", get, StringComparison.Ordinal);
        Assert.Contains("ScrollItemPattern]::Pattern).ScrollIntoView()", get, StringComparison.Ordinal);
        Assert.Contains("Find-DescendantByIdPrefix $row 'NetworkActions_' -IncludeOffscreen", get, StringComparison.Ordinal);
        Assert.DoesNotContain("Find-RowByText ", get, StringComparison.Ordinal);

        var button = FunctionBody(source, "function Get-NetworkRowButton(");
        Assert.Contains("Wait-InViewport { Find-DescendantByIdPrefix $Row $Prefix -IncludeOffscreen }", button, StringComparison.Ordinal);
        Assert.Contains("-PreserveFocus", button, StringComparison.Ordinal);

        var menu = FunctionBody(source, "function Open-NetworkRowMenu(");
        Assert.Contains("$row = Get-NetworkRow $Name", menu, StringComparison.Ordinal);
        Assert.Contains("Get-NetworkRowButton $row 'NetworkActions_'", menu, StringComparison.Ordinal);

        // An open row can push the button of its endpoints below what shows, so that button is asked for after the row opened.
        var endpoints = FunctionBody(source, "function Open-NetworkEndpointList(");
        var row = endpoints.IndexOf("$row = Get-NetworkRow $Network", StringComparison.Ordinal);
        var expanded = endpoints.IndexOf("Set-StackedRowExpanded $row 'NetworkMore_' $true", StringComparison.Ordinal);
        var button2 = endpoints.IndexOf("Get-NetworkRowButton $row 'NetworkEndpoints_'", StringComparison.Ordinal);
        Assert.True(row >= 0 && expanded > row && button2 > expanded, "the endpoint button is scrolled to after its row was opened");
    }
}
