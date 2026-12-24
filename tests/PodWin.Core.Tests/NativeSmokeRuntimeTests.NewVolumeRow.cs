using System.Text.Json;

namespace PodWin.Core.Tests;

// The driver of a new volume row is where the row shows it. At 200% text the list is too narrow for its columns, the rows
// stack, and a stacked row shows only its name and path: the driver is with the other fields behind the button that opens
// them (the hosted run of 27e5c478: "The new row zz-guest did not show the driver guest."). Every row says its driver in its
// accessible name at every size, so a stacked row is read there.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task ThePlaceWhereTheDriverOfANewVolumeRowIsReadFollowsTheLayoutOfTheList()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-NewVolumeRowDriver"],
            """
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $result = & $Condition
                if ($result) { return $result }
                throw "Timed out waiting for $Description."
            }
            function By-Id([string] $Id) { [pscustomobject]@{ Id = $Id } }
            function Test-StackedRowsExpected([string] $HeaderId, $List) {
                if ($HeaderId -cne 'VolumeInventoryHeader') { throw "Unexpected header $HeaderId." }
                $script:o.Stacked
            }
            function Get-RowTexts($Row) { $script:o.Texts }
            function Get-ResourceValue([string] $Key) {
                if ($Key -cne 'VolumesRowAccessibleName') { throw "Unexpected resource $Key." }
                $script:o.Format
            }
            function Get-ExpectedUiText([string] $Text) { $Text }

            $english = '{0}, driver {1}, scope {2}, mountpoint {3}, size {4}'
            $pseudo = '[{0}, dr!ver {1}, sc0pe {2}, m0unt {3}, s!ze {4}~~~~~~~~~~~~~~~]'
            function Try-Driver([hashtable] $Case) {
                $o = @{
                    Stacked = $false; Format = $english; Driver = 'guest'
                    Texts = @('zz-guest', 'guest', 'local', '/synthetic/volumes/zz-guest')
                    Name = 'zz-guest, driver guest, scope local, mountpoint /synthetic/volumes/zz-guest, size N/A'
                }
                foreach ($key in $Case.Keys) { $o[$key] = $Case[$key] }
                $script:o = $o
                $row = [pscustomobject]@{ Current = [pscustomobject]@{ Name = $o.Name } }
                try { Assert-NewVolumeRowDriver $row 'zz-guest' $o.Driver; '' } catch { $_.Exception.Message }
            }
            [pscustomobject]@{
                WideShowsTheCell = Try-Driver @{}
                WideWithoutTheCell = Try-Driver @{ Texts = @('zz-guest', 'local') }
                WideOtherCell = Try-Driver @{ Texts = @('zz-guest', 'vhd') }
                StackedSaysItInTheName = Try-Driver @{ Stacked = $true; Texts = @('zz-guest', '/synthetic/volumes/zz-guest') }
                StackedOtherDriver = Try-Driver @{ Stacked = $true; Name = 'zz-guest, driver vhd, scope local, mountpoint /x, size N/A' }
                StackedNameWithoutDriver = Try-Driver @{ Stacked = $true; Name = 'zz-guest' }
                StackedAnotherVolume = Try-Driver @{ Stacked = $true; Name = 'zz-vhd, driver guest, scope local, mountpoint /x, size N/A' }
                StackedCellIsNoProof = Try-Driver @{ Stacked = $true; Name = 'zz-guest, driver vhd, scope local, mountpoint /x, size N/A'; Texts = @('guest') }
                StackedPseudo = Try-Driver @{
                    Stacked = $true; Format = $pseudo
                    Name = '[zz-guest, dr!ver guest, sc0pe local, m0unt /synthetic/volumes/zz-guest, s!ze N/A~~~~~~~~~~~~~~~]' }
                StackedPseudoWithEnglishName = Try-Driver @{ Stacked = $true; Format = $pseudo }
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The driver run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string Message(string name) => result.GetProperty(name).GetString()!;

        // Where the list shows its columns, the cell of the row says the driver, as before.
        Assert.Equal("", Message("WideShowsTheCell"));
        Assert.Equal("The new row zz-guest did not show the driver guest.", Message("WideWithoutTheCell"));
        Assert.Equal("The new row zz-guest did not show the driver guest.", Message("WideOtherCell"));

        // A stacked row has no cell for it. Its name says the volume and the driver, in the language of the run.
        Assert.Equal("", Message("StackedSaysItInTheName"));
        Assert.Equal("", Message("StackedPseudo"));
        static string Stacked(string actual, string expected) =>
            $"The new stacked row zz-guest did not say the driver guest in its name: '{actual}' does not start with '{expected}'.";
        Assert.Equal(
            Stacked("zz-guest, driver vhd, scope local, mountpoint /x, size N/A", "zz-guest, driver guest, scope "),
            Message("StackedOtherDriver"));
        Assert.Equal(Stacked("zz-guest", "zz-guest, driver guest, scope "), Message("StackedNameWithoutDriver"));
        Assert.Equal(
            Stacked("zz-vhd, driver guest, scope local, mountpoint /x, size N/A", "zz-guest, driver guest, scope "),
            Message("StackedAnotherVolume"));
        // A text with the same words in a stacked row is no proof: the name is what says it.
        Assert.StartsWith("The new stacked row zz-guest did not say the driver guest in its name:", Message("StackedCellIsNoProof"), StringComparison.Ordinal);
        Assert.Contains("does not start with '[zz-guest, dr!ver guest, sc0pe '.", Message("StackedPseudoWithEnglishName"), StringComparison.Ordinal);
    }

    // The check of a new row reads the driver through the step that knows where the layout of the list puts it.
    [Fact]
    public void TheCheckOfANewRowReadsItsDriverThroughTheStepThatKnowsTheLayout()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var selected = FunctionBody(source, "function Assert-NewVolumeRowSelected(");
        Assert.Contains("Assert-NewVolumeRowDriver $row $Name $Driver", selected, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-RowTexts", selected, StringComparison.Ordinal);
    }
}
