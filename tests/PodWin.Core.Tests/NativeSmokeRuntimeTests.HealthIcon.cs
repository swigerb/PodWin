using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// The hosted run of ec41c01e at 200% text: -ContainerDetails said that the health word starts 24.0 DIP after the other values
// "but its icon is about 32.0 DIP wide". The icon was a FontIcon, which keeps its 16 DIP at large text, and the check had
// worked the 32 DIP out from the text size. The icon is text in the icon font now, so it grows with the word, and the check
// reads the width of the icon from where the word starts.
public sealed partial class NativeSmokeRuntimeTests
{
    [Theory]
    // 100% text: an icon of 16 DIP and a gap of 8 DIP.
    [InlineData(24.0, true, 1.0, false)]
    // 200% text: the icon grows to 32 DIP, and the word starts after 40 DIP. This is what the app does.
    [InlineData(40.0, true, 2.0, false)]
    [InlineData(32.0, true, 1.5, false)]
    // The icon that kept its 16 DIP at 200% text, as the hosted PC measured it, and at 150%.
    [InlineData(24.0, true, 2.0, true)]
    [InlineData(24.0, true, 1.5, true)]
    // Text below 100% asks no more than 100% does.
    [InlineData(24.0, true, 0.9, false)]
    [InlineData(18.0, true, 1.0, true)]
    // A state without an icon lines up with the other values.
    [InlineData(0.0, false, 2.0, false)]
    [InlineData(0.5, false, 1.0, false)]
    [InlineData(24.0, false, 1.0, true)]
    public async Task TheInsetOfAHealthWordTellsWhetherItsIconGrewWithTheText(
        double insetDip, bool hasIcon, double textScale, bool problem)
    {
        var inset = insetDip.ToString("R", CultureInfo.InvariantCulture);
        var scale = textScale.ToString("R", CultureInfo.InvariantCulture);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-HealthIconProblem"],
            $$"""
            [pscustomobject]@{ Problem = [string] (Get-HealthIconProblem {{inset}} ${{hasIcon.ToString().ToLowerInvariant()}} {{scale}}) } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var reported = document.RootElement.GetProperty("Problem").GetString();
        Assert.Equal(problem, !string.IsNullOrEmpty(reported));
        if (problem && hasIcon)
        {
            // The message says what was measured and what the text size asks for, so the run can be read without the picture.
            // A decimal comma is as good as a point: the PC that runs this decides.
            Assert.Matches($@"\b{Regex.Escape((insetDip - 8).ToString("F1", CultureInfo.InvariantCulture)).Replace(@"\.", "[.,]")} DIP wide", reported);
            Assert.Matches(
                $@"at least {Regex.Escape((12 * Math.Max(1, textScale)).ToString("F1", CultureInfo.InvariantCulture)).Replace(@"\.", "[.,]")} DIP",
                reported);
        }
    }

    [Fact]
    public void TheHealthCheckOfDetailsReadsTheWidthOfTheIconFromWhereTheWordStarts()
    {
        var source = HarnessSource.StripComments(HarnessSource.ReadSource()).ReplaceLineEndings("\n");
        var check = FunctionBody(source, "function Assert-ContainerHealthDetails(");

        // The width is not worked out from the text size any more.
        Assert.DoesNotContain("16 *", check, StringComparison.Ordinal);
        Assert.DoesNotContain("$iconDip", check, StringComparison.Ordinal);
        Assert.Contains(
            "Get-HealthIconProblem $insetDip ([bool] $healthContainer.Icon) $nativeScale.Text", check, StringComparison.Ordinal);

        // Bringing the state into view can move the health, so the health is brought into view after it, and both are read
        // only then.
        var stateWait = check.IndexOf("Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_State' }", StringComparison.Ordinal);
        var healthWait = check.IndexOf(
            "Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_Health' } \"the health value of $containerName, beside the state\"",
            stateWait + 1, StringComparison.Ordinal);
        var read = check.IndexOf("$healthRect = $healthValue.Current.BoundingRectangle", StringComparison.Ordinal);
        Assert.True(stateWait >= 0 && healthWait > stateWait && read > healthWait,
            "the state and the health must be in view before either rectangle is read");
        Assert.Contains("$stateRect.IsEmpty -or $healthRect.IsEmpty", check, StringComparison.Ordinal);

        // The gap that the check takes off is the gap that the app leaves behind the icon.
        var gap = Regex.Match(FunctionBody(source, "function Get-HealthIconProblem("), @"\$gapDip = (?<gap>\d+)\b");
        Assert.True(gap.Success, "Get-HealthIconProblem names the gap behind the icon.");
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
        var margin = Assert.Single(resources.Descendants(), element =>
            element.Name.LocalName == "Thickness" &&
            (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "PodWinPropertyGlyphMargin");
        // A thickness reads left, top, right, bottom: the icon is followed by the gap on its right.
        Assert.Equal(margin.Value.Split(',')[2].Trim(), gap.Groups["gap"].Value);
    }
}
