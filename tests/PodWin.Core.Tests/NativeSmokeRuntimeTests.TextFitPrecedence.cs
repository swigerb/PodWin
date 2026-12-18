namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task NativeSmokeWidthFailureFormatsEveryDiagnosticValue()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-NativeSmokeTextLayoutProbe"],
            """
            $status = 'NativeSmokeTextLayout;NaturalWidth=70;RenderedWidth=73.3;IsTextTrimmed=False;RasterizationScale=1'
            try {
                Assert-NativeSmokeTextLayoutProbe $status 120 1 'Endpoints' 'NetworksEndpointsLabel' '2 endpoints'
            } catch { }
            """);

        Assert.Contains("Label=Endpoints", run.Error, StringComparison.Ordinal);
        Assert.Contains("AutomationId=NetworksEndpointsLabel", run.Error, StringComparison.Ordinal);
        Assert.Contains("Name=2 endpoints", run.Error, StringComparison.Ordinal);
        Assert.Contains("UIAWidthPixels=120.000", run.Error, StringComparison.Ordinal);
        Assert.Contains("UIAWidthDip=120.000", run.Error, StringComparison.Ordinal);
        Assert.Contains("ComparisonWidthDip=73.300", run.Error, StringComparison.Ordinal);
        Assert.Contains("TextRenderedWidthDip=73.300", run.Error, StringComparison.Ordinal);
        Assert.Contains("DeltaDip=46.700", run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("{1}", run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("{2}", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeSmokeWidthComparisonUsesTextLayoutSlotAndRejectsParentGridWidth()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-NativeSmokeTextLayoutProbe"],
            """
            $status = 'NativeSmokeTextLayout;ProbeInstance=17;NaturalWidth=70;RenderedWidth=73.3;ParentSlotWidth=73.3;IsTextTrimmed=False;RasterizationScale=1'
            try {
                Assert-NativeSmokeTextLayoutProbe $status 73.3 1 'Endpoints'
                $slotAccepted = $true
            } catch {
                $slotAccepted = $false
            }
            try {
                Assert-NativeSmokeTextLayoutProbe ($status -replace 'ParentSlotWidth=73.3', 'ParentSlotWidth=120') 73.3 1 'Endpoints'
                $parentWidthRejected = $false
            } catch {
                $parentWidthRejected = $true
            }
            try {
                Assert-NativeSmokeTextLayoutProbe ($status -replace 'False', 'True') 73.3 1 'Endpoints'
                $trimmedRejected = $false
            } catch {
                $trimmedRejected = $true
            }
            [pscustomobject]@{
                SlotAccepted = $slotAccepted
                ParentWidthRejected = $parentWidthRejected
                TrimmedRejected = $trimmedRejected
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var json = run.Output.ReplaceLineEndings("\n")
            .Split('\n')
            .Last(line => line.StartsWith('{'));
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.True(document.RootElement.GetProperty("SlotAccepted").GetBoolean());
        Assert.True(document.RootElement.GetProperty("ParentWidthRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedRejected").GetBoolean());
    }

    [Fact]
    public async Task NativeSmokeWidthClippingUsesRenderedTextInsteadOfComparisonSlot()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-NativeSmokeTextLayoutProbe"],
            """
            $status = 'NativeSmokeTextLayout;ProbeInstance=17;NaturalWidth=100;RenderedWidth=73.3;ParentSlotWidth=120;IsTextTrimmed=False;RasterizationScale=1'
            Assert-NativeSmokeTextLayoutProbe $status 120 1 'Endpoints'
            """);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "NativeSmokeTextClipped; Label=Endpoints; NaturalWidth=100; RenderedWidth=73.3; Lines=1",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeWidthProbePublishesTheTextBlockLayoutSlot()
    {
        var source = SourceTree.Read(@"src\PodWin.App\NativeSmokeTextLayoutProbe.cs");

        Assert.Contains("LayoutInformation.GetLayoutSlot(text).Width", source, StringComparison.Ordinal);
        Assert.DoesNotContain("VisualTreeHelper.GetParent(text)", source, StringComparison.Ordinal);
        Assert.Contains("ParentSlotWidth={Format(parentSlotWidth)}", source, StringComparison.Ordinal);
    }
}
