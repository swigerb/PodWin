using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public async Task TextFitDecisionFailsClosedForInvalidAndOverflowingRanges()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        Assert.Contains("TextFitFailed; ElementLeft={0:0.000000}", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RawRange={2}", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByUnit", source, StringComparison.Ordinal);
        Assert.Contains("TrimmedLineText", source, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-TextFitDecision", "Test-TextLineFitDecision"],
            """
            [pscustomobject]@{
                GenuineOverflow = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1514 1098 0 0 1
                TrimmedRangeHypothesis = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 1 1 1
                OnePixelRoundingPass = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1506 1098 1148 1032 1506 1098 0 0 1
                BeyondOnePixelRoundingFail = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1506.1 1098 1148 1032 1506.1 1098 0 0 1
                AllZero = Test-TextFitDecision 0 0 0 0 0 0 0 0 0 0 0 0 0
                MissingRange = Test-TextFitDecision
                EmptyElement = Test-TextFitDecision 100 100 100 100 101 101 150 130 101 101 150 130 0
                ZeroWidthRaw = Test-TextFitDecision 100 100 200 200 150 100 150 130 150 100 150 130 0
                ZeroWidthTrimmed = Test-TextFitDecision 100 100 200 200 101 101 150 130 150 101 150 130 0
                TrimmedOutsideOwnRawLine = Test-TextFitDecision 0 0 100 30 0 10 200 20 0 0 50 10 0 0 8
                TrimmedPairedWithinOwnRawLine = Test-TextFitDecision 0 0 100 30 0 10 90 20 0 10 70 20 0 0 8
                TrimmedOnePixelPairingPass = Test-TextFitDecision 0 0 100 30 0 10 90 20 -1 9 91 21 0 0 8
                ElementNaN = Test-TextFitDecision ([double]::NaN) 100 200 200 101 101 150 130 101 101 150 130 0
                ElementInfinity = Test-TextFitDecision 100 100 ([double]::PositiveInfinity) 200 101 101 150 130 101 101 150 130 0
                RawNaN = Test-TextFitDecision 100 100 200 200 ([double]::NaN) 101 150 130 101 101 150 130 0
                RawInfinity = Test-TextFitDecision 100 100 200 200 101 101 ([double]::PositiveInfinity) 130 101 101 150 130 0
                TrimmedNaN = Test-TextFitDecision 100 100 200 200 101 101 150 130 ([double]::NaN) 101 150 130 0
                TrimmedInfinity = Test-TextFitDecision 100 100 200 200 101 101 150 130 101 101 ([double]::PositiveInfinity) 130 0
                ToleranceNaN = Test-TextFitDecision 100 100 200 200 101 101 150 130 101 101 150 130 0 0 ([double]::NaN)
                ToleranceInfinity = Test-TextFitDecision 100 100 200 200 101 101 150 130 101 101 150 130 0 0 ([double]::PositiveInfinity)
                TrimmedWhitespaceStillOverflows = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1514 1098 9 9
                MismatchedMoveUsesRawAndFails = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 9 1
                LineWhitespaceAccepted = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 'warning  ' 'warning' 2 1
                LineWhitespaceRawOverflow = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 'warning  ' 'warning' 1 1
                LineWhitespaceMismatchRawFits = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1504 1098 1148 1032 1505 1098 'warning  ' 'warning' 1 1
                LineGenuineGlyphRemoved = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 'warningX' 'warning' 1 1
                LineNoWhitespaceAccepted = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1504 1098 1148 1032 1504 1098 'warning' 'warning' 0 1
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Text fit decision failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("GenuineOverflow").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedRangeHypothesis").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OnePixelRoundingPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("BeyondOnePixelRoundingFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("AllZero").GetBoolean());
        Assert.False(document.RootElement.GetProperty("MissingRange").GetBoolean());
        Assert.False(document.RootElement.GetProperty("EmptyElement").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ZeroWidthRaw").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ZeroWidthTrimmed").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedOutsideOwnRawLine").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedPairedWithinOwnRawLine").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedOnePixelPairingPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ElementNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ElementInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("RawNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("RawInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ToleranceNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ToleranceInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedWhitespaceStillOverflows").GetBoolean());
        Assert.False(document.RootElement.GetProperty("MismatchedMoveUsesRawAndFails").GetBoolean());
        Assert.True(document.RootElement.GetProperty("LineWhitespaceAccepted").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineWhitespaceRawOverflow").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineWhitespaceMismatchRawFits").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineGenuineGlyphRemoved").GetBoolean());
        Assert.True(document.RootElement.GetProperty("LineNoWhitespaceAccepted").GetBoolean());
    }

    [Fact]
    public async Task TextElementCallerReproducesShortMoveCounterexampleAndFailsClosed()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        Assert.Contains("ExpandToEnclosingUnit", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByUnit", source, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.Text.TextUnit]::Line", source, StringComparison.Ordinal);
        Assert.DoesNotContain("$lineRange.Collapse(", source, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-TextFitDecision", "Test-TextLineFitDecision", "Assert-TextElementFits"],
            """
            function New-FakeRect([double]$L,[double]$T,[double]$R,[double]$B) {
                [pscustomobject]@{Left=$L;Top=$T;Right=$R;Bottom=$B;Width=$R-$L;Height=$B-$T;IsEmpty=$false}
            }
            function New-FakeRange([string[]]$Texts,[object[]]$Raw,[object[]]$Trimmed,[int[]]$Moves,[int[]]$Endpoints,[string]$Full,[int]$LineIndex=-1,[bool]$TrimmedState=$false,[bool]$Degenerate=$false,[object[]]$LineRaw=$null) {
                $text=if($LineIndex -ge 0 -and $LineIndex -lt $Texts.Count){$Texts[$LineIndex]}elseif($Degenerate){''}else{$Full}
                $range=[pscustomobject]@{Texts=$Texts;RawRects=$Raw;TrimmedRects=$Trimmed;MoveResults=$Moves;EndpointResults=$Endpoints;LineIndex=$LineIndex;Trimmed=$TrimmedState;FullText=$Full;Text=$text;LineRawRects=$LineRaw}
                $range|Add-Member ScriptMethod Clone {
                    New-FakeRange -Texts $this.Texts -Raw $this.RawRects -Trimmed $this.TrimmedRects -Moves $this.MoveResults -Endpoints $this.EndpointResults -Full $this.FullText -LineIndex $this.LineIndex -TrimmedState $this.Trimmed -Degenerate ($this.Text -eq '' -and $this.LineIndex -lt 0) -LineRaw $this.LineRawRects
                }
                $range|Add-Member ScriptMethod MoveEndpointByRange { param($Endpoint,$Range,$TargetEndpoint) }
                $range|Add-Member ScriptMethod ExpandToEnclosingUnit {
                    param($Unit)
                    if($this.LineIndex -lt 0){$this.LineIndex=0}
                    if($this.LineIndex -lt $this.Texts.Count){$this.Text=$this.Texts[$this.LineIndex]}
                }
                $range|Add-Member ScriptMethod Move {
                    param($Unit,[int]$Count)
                    $index=$this.LineIndex
                    $result=if($index -ge 0 -and $index -lt $this.MoveResults.Count){[int]$this.MoveResults[$index]}else{0}
                    if($Count -eq 1 -and $result -eq 1){
                        $this.LineIndex=$index+1
                        if($this.LineIndex -lt $this.Texts.Count){$this.Text=$this.Texts[$this.LineIndex]}
                    }
                    [int]$result
                }
                $range|Add-Member ScriptMethod MoveEndpointByUnit {
                    param($Endpoint,$Unit,[int]$Count)
                    $index=[Math]::Max(0,[int]$this.LineIndex)
                    $requested=[Math]::Abs([int]$Count)
                    $result=if($index -lt $this.EndpointResults.Count){[int]$this.EndpointResults[$index]}else{$requested}
                    if($result -eq $requested){
                        $this.Text=$this.Text.TrimEnd()
                        $this.Trimmed=$true
                    }elseif($result -eq 1 -and $requested -eq 2){
                        $this.Text='A'
                        $this.Trimmed=$true
                    }
                    [int]$result
                }
                $range|Add-Member ScriptMethod GetText { param([int]$MaxLength) $this.Text }
                $range|Add-Member ScriptMethod GetBoundingRectangles {
                    if($this.Trimmed){
                        $index=[Math]::Max(0,[int]$this.LineIndex)
                        if($index -lt $this.TrimmedRects.Count){return @($this.TrimmedRects[$index])};return @()
                    }
                    if($null -ne $this.LineRawRects -and $this.LineIndex -ge 0){return @($this.LineRawRects)}
                    if($this.LineIndex -ge 0){
                        if($this.LineIndex -lt $this.RawRects.Count){return @($this.RawRects[$this.LineIndex])};return @()
                    }
                    return @($this.RawRects)
                }
                $range
            }
            function New-FakeElement([object]$Bounds,[object]$Range,$nullPattern=$false) {
                $pattern=if($nullPattern){$null}else{[pscustomobject]@{DocumentRange=$Range}}
                $element=[pscustomobject]@{Current=[pscustomobject]@{BoundingRectangle=$Bounds;IsOffscreen=$false};Pattern=$pattern}
                $element|Add-Member ScriptMethod TryGetCurrentPattern {param($AutomationPattern,[ref]$Value);if($null -ne $this.Pattern){$Value.Value=$this.Pattern;return $true};return $false}
                $element
            }
            function Invoke-Fit([object]$Bounds,[string[]]$Texts,[object[]]$Raw,[object[]]$Trimmed,[int[]]$Moves,[int[]]$Endpoints,[object[]]$LineRaw=$null,[bool]$NullRange=$false) {
                $full=$Texts -join ''
                $range=if($NullRange){$null}else{New-FakeRange $Texts $Raw $Trimmed $Moves $Endpoints $full -1 $false $false $LineRaw}
                $element=New-FakeElement $Bounds $range
                try{Assert-TextElementFits $element 'fixed';$true}catch{$script:lastFitError=$_.Exception.Message;$false}
            }
            function Invoke-NullElementFit {
                try{Assert-TextElementFits $null 'fixed';$true}catch{$false}
            }
            function Invoke-NullPatternFit([object]$Bounds) {
                try{Assert-TextElementFits (New-FakeElement $Bounds $null $true) 'fixed';$true}catch{$false}
            }
            $bounds=New-FakeRect 0 0 100 30
            $rawOverflow=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 110 10))
            $trimOverflow=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 110 10))
            $softRaw=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 90 20))
            $crossLineRaw=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 200 20))
            $crossLineTrimmed=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 0 50 10))
            $pairedTrimmed=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 70 20))
            $softWrapRaw=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 90 20))
            $left7=New-FakeRect 1094 720 2146 800
            $raw7=@(New-FakeRect 1087 720 1944 799)
            $left9=New-FakeRect 1094 720 2146 800
            $raw9=@(New-FakeRect 1085 720 1944 799)
            $script:lastFitError=$null
            $softWrap=(Invoke-Fit $bounds @('first','second') $softRaw $softRaw @(1,0) @(0,0))
            $softWrapError=$script:lastFitError
            [pscustomobject]@{
                SecondLineOverflowRejected=(Invoke-Fit $bounds @('first','LONGX') $rawOverflow $trimOverflow @(1,0) @(0,0))
                ShortMoveRejected=(Invoke-Fit $bounds @('first','LONGX') $rawOverflow $trimOverflow @(0,0) @(0,0))
                SoftWrapAccepted=$softWrap
                SoftWrapError=$softWrapError
                SevenLeftAccepted=(Invoke-Fit $left7 @('text') $raw7 $raw7 @(0) @(0))
                NineLeftRejected=(Invoke-Fit $left9 @('text') $raw9 $raw9 @(0) @(0))
                NegativeFiveLeftAccepted=(Invoke-Fit (New-FakeRect 5 0 105 30) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                NegativeNineLeftRejected=(Invoke-Fit (New-FakeRect 5 0 105 30) @('text') @(New-FakeRect -4 0 80 10) @(New-FakeRect -4 0 80 10) @(0) @(0))
                TrailingWhitespaceAccepted=(Invoke-Fit $bounds @('AB  ') @(New-FakeRect 0 0 110 10) @(New-FakeRect 0 0 80 10) @(0) @(2))
                WhitespaceOnlyOverflowTrimmedAccepted=(Invoke-Fit $bounds @('  ') @(New-FakeRect 0 0 110 10) @(New-FakeRect 0 0 80 10) @(0) @(2))
                OverTrimRejected=(Invoke-Fit $bounds @('AB  ') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(1))
                ElementNaNRejected=(Invoke-Fit ([pscustomobject]@{Left=[double]::NaN;Top=0;Right=100;Bottom=30;Width=100;Height=30;IsEmpty=$false}) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                ElementInfinityRejected=(Invoke-Fit ([pscustomobject]@{Left=0;Top=0;Right=[double]::PositiveInfinity;Bottom=30;Width=[double]::PositiveInfinity;Height=30;IsEmpty=$false}) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                ZeroWidthRejected=(Invoke-Fit (New-FakeRect 0 0 0 30) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                MissingRectsRejected=(Invoke-Fit $bounds @('text') @() @() @(0) @(0))
                NullRangeRejected=(Invoke-Fit $bounds @('text') $softRaw $softRaw @(1,0) @(0,0) $null $true)
                NullElementRejected=(Invoke-NullElementFit)
                NullPatternRejected=(Invoke-NullPatternFit $bounds)
                CrossLineTrimmedRejected=(Invoke-Fit $bounds @('first','second') $crossLineRaw $crossLineTrimmed @(1,0) @(0,0))
                PairedTrimmedAccepted=(Invoke-Fit $bounds @('first','second') $softWrapRaw $pairedTrimmed @(1,0) @(0,0))
                LineRectMismatchRejected=(Invoke-Fit $bounds @('first','second') $rawOverflow $rawOverflow @(1,0) @(0,0) @(New-FakeRect 0 10 110 10))
            }|ConvertTo-Json -Compress
            """);
        Assert.True(run.ExitCode == 0, $"Visual-line caller probe failed: {run.Output}\n{run.Error}");
        var jsonOutput = run.Output[(run.Output.LastIndexOf('{'))..];
        using var document = JsonDocument.Parse(jsonOutput);
        Assert.False(document.RootElement.GetProperty("SecondLineOverflowRejected").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("ShortMoveRejected").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("SoftWrapAccepted").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("SevenLeftAccepted").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("NineLeftRejected").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("NegativeFiveLeftAccepted").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("NegativeNineLeftRejected").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("TrailingWhitespaceAccepted").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("WhitespaceOnlyOverflowTrimmedAccepted").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("OverTrimRejected").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("ElementNaNRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ElementInfinityRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ZeroWidthRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("MissingRectsRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullRangeRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullElementRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullPatternRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("CrossLineTrimmedRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("PairedTrimmedAccepted").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineRectMismatchRejected").GetBoolean());
    }

    [Fact]
    public async Task TextElementInvalidBoundsDiagnosticsUseInvariantNumbersAndExcludeDocumentText()
    {
        var pwsh = FindExecutableOnPath("pwsh.exe");
        var hosts = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")
        };
        if (pwsh is not null)
        {
            hosts.Add(pwsh);
        }

        foreach (var host in hosts)
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Assert-TextElementFits"],
                """
                [System.Threading.Thread]::CurrentThread.CurrentCulture =
                    [System.Globalization.CultureInfo]::GetCultureInfo('de-DE')
                [System.Threading.Thread]::CurrentThread.CurrentUICulture =
                    [System.Globalization.CultureInfo]::GetCultureInfo('de-DE')

                function New-FakeRect([double]$L,[double]$T,[double]$R,[double]$B) {
                    [pscustomobject]@{Left=$L;Top=$T;Right=$R;Bottom=$B;Width=$R-$L;Height=$B-$T;IsEmpty=$false}
                }

                $valid = New-FakeRect 10 20 90 30
                $degenerate = New-FakeRect 10 20 10 30
                $nan = New-FakeRect 10 20 ([double]::NaN) 30
                $range = [pscustomobject]@{
                    Text='DISTINCT_DOCUMENT_TEXT_SENTINEL_162'
                    Rects=@($valid,$degenerate,$nan)
                }
                $range | Add-Member ScriptMethod GetText { param([int]$MaxLength) $this.Text }
                $range | Add-Member ScriptMethod GetBoundingRectangles {
                    @($this.Rects)
                }
                $pattern = [pscustomobject]@{DocumentRange=$range}
                $element = [pscustomobject]@{
                    Current=[pscustomobject]@{
                        BoundingRectangle=(New-FakeRect 10 20 110 50)
                        IsOffscreen=$false
                    }
                    Pattern=$pattern
                }
                $element | Add-Member ScriptMethod TryGetCurrentPattern {
                    param($AutomationPattern,[ref]$Value)
                    $Value.Value=$this.Pattern
                    return $true
                }
                $threw = $false
                try {
                    Assert-TextElementFits $element 'ContainerLogsSecretsWarning.Text'
                } catch {
                    $threw = ($_.Exception.Message -eq 'Text layout range rendered invalid bounds.')
                }
                [pscustomobject]@{Threw=$threw} | ConvertTo-Json -Compress
                """,
                hostExecutable: host);

            Assert.True(run.ExitCode == 0, $"Invalid-bounds diagnostic probe failed on {host}: {run.Output}\n{run.Error}");
            Assert.Contains("\"Threw\":true", run.Output, StringComparison.Ordinal);
            Assert.Contains(
                "TextFitInvalidBounds; Label=<ContainerLogsSecretsWarning.Text>; " +
                "ElementL=10.000; ElementT=20.000; ElementR=110.000; ElementB=50.000; " +
                "RectIndex=1; RectCount=3; " +
                "Rects=[0:10.000,20.000,90.000,30.000|1:10.000,20.000,10.000,30.000|2:10.000,20.000,NaN,30.000]",
                run.Error,
                StringComparison.Ordinal);
            Assert.DoesNotContain("DISTINCT_DOCUMENT_TEXT_SENTINEL_162", run.Error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TextPatternRangeFakeMethodSetMatchesRealApiShape()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        Assert.DoesNotContain("$lineRange.Collapse(", source, StringComparison.Ordinal);
        Assert.Contains("ExpandToEnclosingUnit", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByUnit", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByRange", source, StringComparison.Ordinal);
        Assert.Contains("GetBoundingRectangles", source, StringComparison.Ordinal);

        var testSource = HarnessSource.ReadNativeSmokeRuntimeTestsSource().ReplaceLineEndings("\n");
        Assert.Contains("Add-Member ScriptMethod Clone", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod ExpandToEnclosingUnit", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod Move", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod MoveEndpointByUnit", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod MoveEndpointByRange", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod GetText", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod GetBoundingRectangles", testSource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerRowFitDecisionAllowsOnePixelDpiRoundingButRejectsClipping()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-ContainerRowFitDecision"],
            """
            [pscustomobject]@{
                RoundingPass = Test-ContainerRowFitDecision 184 183 92 92 0 $true $false 92
                OnePixelViewportFail = Test-ContainerRowFitDecision 184 182 91.5 91.5 0 $true $false 92
                ShortViewportFail = Test-ContainerRowFitDecision 184 132 66 66 0 $true $false 92
                OuterAncestorFail = Test-ContainerRowFitDecision 184 182 92 92 0 $true $false 92
                InnerScrollableFail = Test-ContainerRowFitDecision 184 183 92 184 92 $true $true 92
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row fit decision failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("RoundingPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("OnePixelViewportFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ShortViewportFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("OuterAncestorFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("InnerScrollableFail").GetBoolean());
    }

    // A row with its selection is 92 DIP high at 200% text and the same row without it 90, so the check follows the height
    // that was measured for the row it looks at, and no height of its own.
    [Fact]
    public async Task ContainerRowFitDecisionFollowsTheMeasuredHeightOfTheRow()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-ContainerRowFitDecision"],
            """
            [pscustomobject]@{
                UnselectedRowPass = Test-ContainerRowFitDecision 180 179 90 90 0 $true $false 90
                UnselectedRowViewportShortFail = Test-ContainerRowFitDecision 180 179 89.5 89.5 0 $true $false 90
                SelectedRowPass = Test-ContainerRowFitDecision 184 183 92 92 0 $true $false 92
                SelectedRowViewportOfTheUnselectedRowFail = Test-ContainerRowFitDecision 184 183 90 90 0 $true $false 92
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row fit decision failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("UnselectedRowPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("UnselectedRowViewportShortFail").GetBoolean());
        Assert.True(document.RootElement.GetProperty("SelectedRowPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("SelectedRowViewportOfTheUnselectedRowFail").GetBoolean());
    }
}
