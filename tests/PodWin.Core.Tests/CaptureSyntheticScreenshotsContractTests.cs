using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;

namespace PodWin.Core.Tests;

public sealed class CaptureSyntheticScreenshotsContractTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static string Script => SourceTree.Read(@"tools\Capture-SyntheticScreenshots.ps1")
        .ReplaceLineEndings("\n");

    private static string[] Quoted(string text) =>
        [.. Regex.Matches(text, "'([^']+)'").Select(match => match.Groups[1].Value)];

    // The owner's release check, the capture script and every caption file name the six pictures of the listing. A rename that
    // misses one of them makes the check refuse the pictures, or pairs a caption with the wrong picture.
    [Fact]
    public void TheSixListingPicturesHaveTheSameNamesInTheScriptTheReleaseCheckAndEveryCaptionFile()
    {
        var fromScript = Quoted(Regex.Match(Script, @"\$listingShots = @\((?<names>[^)]*)\)").Groups["names"].Value)
            .Select(name => name + ".png").ToArray();
        Assert.Equal(6, fromScript.Length);
        Assert.Equal("01-containers-light.png", fromScript[0]);

        var check = SourceTree.Read(@"tools\Invoke-StoreReleaseCheck.ps1").ReplaceLineEndings("\n");
        Assert.Equal(fromScript, Quoted(Regex.Match(check, @"\$shots = (?<names>[^\n]*,\n[^\n]*)").Groups["names"].Value));
        foreach (var locale in locales)
        {
            var captions = SourceTree.Read($@"store-submission\screenshot-captions\{locale}.txt").ReplaceLineEndings("\n")
                .Split('\n').Where(line => line.EndsWith(".png", StringComparison.Ordinal));
            Assert.Equal(fromScript, captions);
        }
    }

    [Fact]
    public void TheListingScenarioIsLaunchedAndThePictureIsCroppedToTheVisibleFrameOfTheWindow()
    {
        var script = Script;

        Assert.Contains($"$startInfo.Arguments = '{NativeSmokeRuntime.ListingArgument}'", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-language=$Language", script, StringComparison.Ordinal);
        Assert.Contains("Set-VisibleWindowSize $handle $width $height", script, StringComparison.Ordinal);
        // DWMWA_EXTENDED_FRAME_BOUNDS is the visible frame; GetWindowRect also holds the invisible resize border.
        Assert.Contains("DwmGetWindowAttribute($Handle, 9, [ref] $frame, $size)", script, StringComparison.Ordinal);
        var crop = script.IndexOf("$bitmap = $full.Clone($visible, $full.PixelFormat)", StringComparison.Ordinal);
        var blackEdge = script.IndexOf("$blackEdge = Test-BlackEdge $bitmap", StringComparison.Ordinal);
        Assert.True(crop > 0 && blackEdge > crop && blackEdge < script.IndexOf("$out.Save($path", StringComparison.Ordinal),
            "A picture is cropped to the visible frame, then checked for a black edge, and only then saved.");
    }

    // The promotion review: no picture may show what the Store app of 2.0.0 does not have, or text that only a test says.
    [Fact]
    public void NoPictureIsTakenThatShowsAFeatureThatShipsOffOrTestText()
    {
        var script = Script;

        var guard = script.IndexOf("if (-not $Subfolder) { Assert-NothingForbiddenOnScreen $Name }", StringComparison.Ordinal);
        Assert.True(guard > 0 && guard < script.IndexOf("PrintWindow($compositeHandle", StringComparison.Ordinal),
            "The elements on screen are read before a picture is taken.");
        var ids = Quoted(Regex.Match(script, @"\$offFeatureIdPrefixes = @\((?<ids>[^)]*)\)").Groups["ids"].Value);
        foreach (var feature in new[]
                 { "ImageTagDialog", "ContainerShellAction", "EnvironmentStorageCompact", "SandboxDestinations" })
            Assert.Contains(feature, ids);
        // Load archive is on for the x64 PC that the pictures show.
        Assert.DoesNotContain("ImagesLoad", ids);
        // The tag column of the Images page is not the feature: its cells are ImageTagCell_<key>.
        Assert.DoesNotContain(ids, id => "ImageTagCell_".StartsWith(id, StringComparison.Ordinal));
        foreach (var text in new[] { "NativeSmoke", "fake only", "UI smoke", "smoke-", "sandbox-a" })
            Assert.Contains($"'{text}'", script, StringComparison.Ordinal);

        // The labels are the app's own texts, so every language of the pictures must have each one. Which features they stand for is
        // kept in step with the table of SwitchedOffFeatureTextTests by that class.
        var keys = Quoted(Regex.Match(script, @"\$offFeatureLabelKeys = @\((?<keys>[^)]*)\)").Groups["keys"].Value);
        Assert.NotEmpty(keys);
        foreach (var locale in locales)
        {
            var resources = XDocument.Parse(SourceTree.Read($@"src\PodWin.App\Strings\{locale}\Resources.resw"))
                .Descendants("data").ToDictionary(data => (string)data.Attribute("name")!, data => (string?)data.Element("value"));
            foreach (var key in keys)
                Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                    $"{locale}: the capture script reads {key}, which the app does not have.");
        }
    }

    // The Run form scrolls, and a picture of it must not begin or end in the middle of a line: the form is scrolled to a position whose
    // edge rows are blank, with the masked password and its choice whole, and a picture is refused before it is taken when they are not.
    [Fact]
    public void ThePictureOfTheRunFormIsScrolledBetweenTwoLinesAndRefusedWhenItIsNot()
    {
        var script = Script;

        const string scroll = "$form = Set-FormBetweenLines $environment @('ContainerRunEnvName1', 'ContainerRunEnvValue1', 'ContainerRunEnvHidden1')";
        var scrolled = script.IndexOf(scroll, StringComparison.Ordinal);
        Assert.True(scrolled > 0 && script.IndexOf("Save-Shot $listingShots[2] -Form $form", StringComparison.Ordinal) > scrolled,
            "The Run form is scrolled before its picture is saved with the form that was scrolled.");
        var guard = script.IndexOf("if ($Form -and -not $Subfolder) { Assert-FormBetweenLines $Name $Form }", StringComparison.Ordinal);
        Assert.True(guard > 0 && guard < script.IndexOf("PrintWindow($compositeHandle", StringComparison.Ordinal),
            "The edges of the form are read before a picture is taken.");
        // The ids are the ones that the form gives its rows: a row part that is renamed would leave the tool looking for nothing.
        var xaml = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml");
        foreach (var part in new[] { "EnvName", "EnvValue", "EnvHidden" })
            Assert.Contains($"RowId('{part}', Number)", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"ContainerRunGroupEnvironment\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentationModeKeepsItsCaptureDefaults()
    {
        var script = Script;

        Assert.Contains("[int] $WindowWidth = 1280", script);
        Assert.Contains("[int] $WindowHeight = 800", script);
        Assert.Contains("[int] $MaxWidth = 1280", script);
        Assert.Contains("[int] $MaxBytes = 300000", script);
        Assert.Contains("[ValidateRange(50000, 50000000)]", script);
        Assert.Contains("else {\n        Join-Path $PSScriptRoot '..\\docs\\images\\synthetic'", script);
        Assert.Contains(
            "$scale = if ($MaxWidth -gt 0) { [math]::Min(1.0, $MaxWidth / [double]$w) } else { 1.0 }",
            script);
        Assert.Contains("[math]::Round($WindowWidth * $dpi / 96)", script);
        Assert.Contains("[math]::Round($WindowHeight * $dpi / 96)", script);
        Assert.Contains("Save-Shot \"container-logs-", script);
        Assert.Contains("Wait-ForUi { $e = By-Id 'ContainerLogsFollowPrompt'", script);
        Assert.DoesNotContain(
            "Wait-ForUi { $e = By-Id 'ContainerLogsFollow'; if ($e -and -not $e.Current.IsOffscreen)",
            script);
        Assert.Contains("Save-Shot \"session-flyout-", script);
    }

    [Fact]
    public void StoreModeUsesAnArtifactDirectoryAndRejectsUndersizedPngs()
    {
        var script = Script;

        Assert.Contains("[switch] $Store", script);
        Assert.Contains("Join-Path $PSScriptRoot '..\\artifacts\\store-screenshots'", script);
        Assert.Contains("Store screenshot capture cannot write under docs\\images.", script);
        Assert.Contains("if ($Store) {", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('WindowWidth')) { $WindowWidth = 1366 }", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('WindowHeight')) { $WindowHeight = 768 }", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('MaxWidth')) { $MaxWidth = 0 }", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('MaxBytes')) { $MaxBytes = 50000000 }", script);
        Assert.Contains("if ($Store -and ($outWidth -lt 1366 -or $outHeight -lt 768))", script);
        Assert.Contains("Store screenshots must be at least 1366x768", script);
        Assert.True(script.IndexOf("Store screenshots must be at least 1366x768", StringComparison.Ordinal) <
                    script.IndexOf("$out.Save($path", StringComparison.Ordinal),
            "The Store dimensions must be checked before the final PNG is saved.");
    }
}
