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

    [Theory]
    [InlineData(-11, -11, 1942, 1102, 0, 0, 1920, 1080, 8, 8)]
    [InlineData(-1931, -11, 1942, 1102, -1920, 0, 3840, 1080, -1912, 8)]
    [InlineData(100, 200, 700, 500, 0, 0, 1920, 1080, 108, 208)]
    public async Task PointerResetPointStaysInsideTheWindowAndOwningMonitor(
        int windowLeft, int windowTop, int windowWidth, int windowHeight,
        int monitorLeft, int monitorTop, int monitorWidth, int monitorHeight,
        int expectedX, int expectedY)
    {
        var body = $$"""
            $window = [pscustomobject]@{
                Left = {{windowLeft}}
                Top = {{windowTop}}
                Right = {{windowLeft + windowWidth}}
                Bottom = {{windowTop + windowHeight}}
            }
            $monitor = [pscustomobject]@{
                Left = {{monitorLeft}}
                Top = {{monitorTop}}
                Right = {{monitorLeft + monitorWidth}}
                Bottom = {{monitorTop + monitorHeight}}
            }
            Get-PointerResetPoint $window $monitor | ConvertTo-Json -Compress
            """;
        var run = await RunExtractedPointerResetPointAsync(body);

        Assert.True(run.ExitCode == 0, $"Pointer reset helper failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var x = document.RootElement.GetProperty("X").GetInt32();
        var y = document.RootElement.GetProperty("Y").GetInt32();
        Assert.Equal(expectedX, x);
        Assert.Equal(expectedY, y);

        var intersectionLeft = Math.Max(windowLeft, monitorLeft);
        var intersectionTop = Math.Max(windowTop, monitorTop);
        var intersectionRight = Math.Min(windowLeft + windowWidth, monitorLeft + monitorWidth);
        var intersectionBottom = Math.Min(windowTop + windowHeight, monitorTop + monitorHeight);
        Assert.True(x >= intersectionLeft && x < intersectionRight, "the reset point must be inside the window and monitor");
        Assert.True(y >= intersectionTop && y < intersectionBottom, "the reset point must be inside the window and monitor");
        Assert.True(x - 3 >= monitorLeft && x < monitorLeft + monitorWidth,
            "the complete pointer sweep must remain on the owning monitor");
        Assert.True(y >= monitorTop && y < monitorTop + monitorHeight,
            "the pointer sweep must remain on the owning monitor vertically");
    }

    [Fact]
    public async Task PointerResetPointUsesTheOwningMonitorWhenVirtualScreenCornerIsUncovered()
    {
        var run = await RunExtractedPointerResetPointAsync("""
            $window = [pscustomobject]@{ Left = -11; Top = -11; Right = 1931; Bottom = 1091 }
            $owningMonitor = [pscustomobject]@{ Left = 0; Top = 0; Right = 1920; Bottom = 1080 }
            function Get-WindowMonitorRectangle($WindowHandle) { $owningMonitor }
            $point = Get-WindowPointerResetPoint ([IntPtr]1) $window
            $point | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Pointer reset helper failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(8, document.RootElement.GetProperty("X").GetInt32());
        Assert.Equal(8, document.RootElement.GetProperty("Y").GetInt32());

        var virtualScreen = new { Left = -1920, Top = 0, Right = 1920, Bottom = 1380 };
        var oldPoint = new { X = Math.Ceiling(Math.Max(-11d, virtualScreen.Left) + 8), Y = Math.Ceiling(Math.Max(-11d, virtualScreen.Top) + 8) };
        Assert.Equal(-3d, oldPoint.X);
        Assert.Equal(8d, oldPoint.Y);
        var onPrimary = oldPoint.X >= 0 && oldPoint.X < 1920 && oldPoint.Y >= 0 && oldPoint.Y < 1080;
        var onLeft = oldPoint.X >= -1920 && oldPoint.X < 0 && oldPoint.Y >= 300 && oldPoint.Y < 1380;
        Assert.False(onPrimary || onLeft,
            "the old virtual-screen intersection point is in an uncovered corner between the monitors");
    }

    [Theory]
    [InlineData(2000, 0, 100, 100, 0, 0, 1920, 1080)]
    [InlineData(4, 4, 8, 100, 0, 0, 1920, 1080)]
    public async Task PointerResetPointRejectsAnUnusableWindowMonitorIntersection(
        int windowLeft, int windowTop, int windowWidth, int windowHeight,
        int monitorLeft, int monitorTop, int monitorWidth, int monitorHeight)
    {
        var body = $$"""
            $window = [pscustomobject]@{
                Left = {{windowLeft}}
                Top = {{windowTop}}
                Right = {{windowLeft + windowWidth}}
                Bottom = {{windowTop + windowHeight}}
            }
            $monitor = [pscustomobject]@{
                Left = {{monitorLeft}}
                Top = {{monitorTop}}
                Right = {{monitorLeft + monitorWidth}}
                Bottom = {{monitorTop + monitorHeight}}
            }
            try {
                $null = Get-PointerResetPoint $window $monitor
                'NO-ERROR'
            }
            catch {
                $_.Exception.Message
            }
            """;
        var run = await RunExtractedPointerResetPointAsync(body);

        Assert.True(run.ExitCode == 0, $"Pointer reset helper failed unexpectedly: {run.Output}\n{run.Error}");
        Assert.Equal(
            "Cannot reset the pointer: the window and monitor intersection is too small for an 8-pixel inset and 3-pixel sweep.",
            run.Output.Trim());
    }

    [Fact]
    public void HoverTooltipUsesOneBoundedRetryAndSanitizedFailureDiagnostic()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var start = source.IndexOf(
            "Set-PointerPosition $centerX $centerY", StringComparison.Ordinal);
        var end = source.IndexOf(
            "# Find-PodWinToolTip matched the exact text; confirm the captured element still reads it.",
            start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var block = source[start..end];

        var firstWait = block.IndexOf(
            "Find-PodWinToolTip $expectedRowActionsTooltip", StringComparison.Ordinal);
        var retry = block.IndexOf(
            "if (-not $toolTip)", firstWait, StringComparison.Ordinal);
        var reset = block.IndexOf(
            "$resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds",
            retry, StringComparison.Ordinal);
        var dismissed = block.IndexOf(
            "\"hover tooltip [$hoverTheme] dismissed before retry\"", reset, StringComparison.Ordinal);
        var rehover = block.IndexOf(
            "Set-PointerPosition $centerX $centerY", reset, StringComparison.Ordinal);
        var secondWait = block.IndexOf(
            "Find-PodWinToolTip $expectedRowActionsTooltip", rehover, StringComparison.Ordinal);
        var failed = block.IndexOf(
            "\"HoverTooltipFailed; Theme=$diagnosticTheme; Attempts=2; PodWinForeground=$podWinForeground\"",
            secondWait, StringComparison.Ordinal);
        Assert.True(firstWait >= 0 && retry > firstWait && reset > retry &&
            dismissed > reset && rehover > dismissed && secondWait > rehover && failed > secondWait,
            "the tooltip check must wait five seconds, reset and dismiss, re-hover once, wait again, then report failure");
        Assert.Equal(2, block.Split(
            "Set-PointerPosition $centerX $centerY", StringSplitOptions.None).Length - 1);
        Assert.Equal(2, Regex.Count(block,
            @"Wait-ForUiOptional\s*\{\s*Find-PodWinToolTip\s+\$expectedRowActionsTooltip",
            RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(block, @"\}\s+5000", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("for (", block, StringComparison.Ordinal);
        Assert.Contains("$diagnosticTheme = ([string] $hoverTheme) -replace '[\\r\\n;]', ' '",
            block, StringComparison.Ordinal);
        Assert.Contains(
            "$podWinForeground = [PodWinSmoke.Keyboard]::GetForegroundWindow() -eq $process.MainWindowHandle",
            block, StringComparison.Ordinal);
        Assert.Contains("throw 'The exact hover tooltip did not appear after one re-hover.'",
            block, StringComparison.Ordinal);
        Assert.DoesNotContain("DIAG top-level:", block, StringComparison.Ordinal);
        var foregroundGate = source.LastIndexOf("Assert-ForegroundWindow", start,
            StringComparison.Ordinal);
        var hoverComment = source.LastIndexOf(
            "# UIA focus does not raise tooltips, so move the real pointer", start,
            StringComparison.Ordinal);
        Assert.True(hoverComment >= 0 && foregroundGate > hoverComment && foregroundGate < start,
            "the hover proof must fail before moving the pointer unless PodWin is foreground");

        var tooltip = FunctionBody(source, "function Find-PodWinToolTip(");
        Assert.Contains("(Get-PodWinToolTipText $candidate) -ceq $Text", tooltip,
            StringComparison.Ordinal);
        Assert.Contains("(Test-PodWinOwnedElement $candidate)", tooltip,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ProcessIdProperty", tooltip,
            StringComparison.Ordinal);
        Assert.DoesNotContain("navigation accelerator cue", tooltip, StringComparison.Ordinal);

        var emptyRest = source.IndexOf("Set-PointerPosition $emptyPageX $emptyPageY", end,
            StringComparison.Ordinal);
        var emptyWait = source.IndexOf("Start-Sleep -Milliseconds 2000", emptyRest, StringComparison.Ordinal);
        var emptyCheck = source.IndexOf("Find-PodWinToolTip 'Ctrl+1'", emptyWait, StringComparison.Ordinal);
        var emptyReset = source.IndexOf(
            "$resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds",
            emptyCheck, StringComparison.Ordinal);
        Assert.True(emptyRest >= 0 && emptyWait > emptyRest && emptyCheck > emptyWait && emptyReset > emptyCheck,
            "the Images pointer-rest check must wait two seconds, reject Ctrl+1, and reset the pointer");
    }

    [Fact]
    public void HoverTooltipResetUsesThePointerResetPointHelper()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var reset = source.IndexOf("# Move away from the button, then wait for the tooltip to close before the next step.",
            StringComparison.Ordinal);
        var end = source.IndexOf(
            "\n    }\n\n    $imageRow = Wait-ForUi {\n        $row = Find-RowByText $hoverInventory 'smoke'",
            reset, StringComparison.Ordinal);
        Assert.True(reset >= 0 && end > reset);
        var block = source[reset..end];

        var resetCall = block.IndexOf("$resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds",
            StringComparison.Ordinal);
        var move = block.IndexOf("Set-PointerPosition $resetPoint.X $resetPoint.Y", resetCall, StringComparison.Ordinal);
        var wait = block.IndexOf(
            "Wait-ForUi { if (-not (Find-PodWinToolTip $expectedRowActionsTooltip)) { $true } }",
            StringComparison.Ordinal);
        Assert.True(resetCall >= 0 && move > resetCall && wait > move);
        Assert.DoesNotContain("Set-PointerPosition ([int]$windowBounds.Left + 8)", block, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-VirtualScreenRectangle", block, StringComparison.Ordinal);
        Assert.Contains("\"hover tooltip [$hoverTheme] dismissed\"", block, StringComparison.Ordinal);

        var monitor = FunctionBody(source, "function Get-WindowMonitorRectangle(");
        Assert.Contains("[PodWinSmoke.Pointer]::MonitorFromWindow($WindowHandle, 2)", monitor, StringComparison.Ordinal);
        Assert.Contains("[PodWinSmoke.Pointer]::GetMonitorInfo($monitor, [ref]$info)", monitor,
            StringComparison.Ordinal);
        Assert.Contains("$info.Monitor", monitor, StringComparison.Ordinal);
        Assert.Contains("Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MaximizedPaneGapUsesThePaneWidthThatTheAppReports()
    {
        var script = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "$paneEdgeDip = $paneRect.Left / $scale.Rasterization + $scale.OpenPaneLength\n",
            script, StringComparison.Ordinal);
        Assert.Contains("OpenPaneLength={Navigation.OpenPaneLength};",
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"), StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-NativeScale"],
            """
            function Wait-ForUi([scriptblock] $Probe, [string] $Name) { & $Probe }
            function By-Id([string] $Id) { [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus = $status } } }
            $status = 'NativeSmoke;RasterizationScale=2;TextScale=2;HighContrast=False;OpenPaneLength=400;Frame=1x1'
            [Console]::Out.WriteLine((Get-NativeScale).OpenPaneLength)
            $status = 'NativeSmoke;RasterizationScale=2;TextScale=2;HighContrast=False;Frame=1x1'
            try { $null = Get-NativeScale; [Console]::Out.WriteLine('accepted') }
            catch { [Console]::Out.WriteLine($_.Exception.Message) }
            """);
        Assert.True(run.ExitCode == 0, $"Native scale probe failed: {run.Output}\n{run.Error}");
        var lines = run.Output.Trim().Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("400", lines[0]);
        Assert.StartsWith("The native smoke status does not report RasterizationScale, TextScale and OpenPaneLength",
            lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task RowBodyPointerPointUsesTheLeftEdgeLeftToRight()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-RowBodyPointerPoint"],
            """
            $RightToLeft = $false
            $p = Get-RowBodyPointerPoint ([pscustomobject]@{ Left = 100; Top = 50; Width = 600; Height = 40 })
            "$($p.X),$($p.Y)"
            """
        );
        Assert.True(run.ExitCode == 0,
            $"Row body pointer point probe failed: {run.Output}\n{run.Error}");
        Assert.Equal("112,70", run.Output.Trim());
    }

    [Fact]
    public async Task RowBodyPointerPointUsesTheRightEdgeRightToLeft()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-RowBodyPointerPoint"],
            """
            $RightToLeft = $true
            $p = Get-RowBodyPointerPoint ([pscustomobject]@{ Left = 100; Top = 50; Width = 600; Height = 40 })
            "$($p.X),$($p.Y)"
            """
        );
        Assert.True(run.ExitCode == 0,
            $"Row body pointer point probe failed: {run.Output}\n{run.Error}");
        Assert.Equal("688,70", run.Output.Trim());
    }

    [Fact]
    public async Task RowDoubleClickPinsAimAtTheFlowAwareRowBody()
    {
        var script = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");

        Assert.Equal(0, Regex.Count(script, @"Invoke-PointerDoubleClick \(\[int\]\(\$\w+\.Left \+ 12\)\)"));

        var contract = """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }

            function Test-WriteTarget($Node, $Name) {
                if ($Node -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    $targetName = $Node.VariablePath.UserPath -replace '^(?:local|private):', ''
                    return $targetName -ieq $Name
                }
                if ($Node -is [System.Management.Automation.Language.ConvertExpressionAst]) {
                    return Test-WriteTarget $Node.Child $Name
                }
                if ($Node -is [System.Management.Automation.Language.ParenExpressionAst]) {
                    foreach ($element in @($Node.Pipeline.PipelineElements)) {
                        if ($element -is [System.Management.Automation.Language.CommandExpressionAst] -and
                            (Test-WriteTarget $element.Expression $Name)) {
                            return $true
                        }
                    }
                    return $false
                }
                if ($Node -is [System.Management.Automation.Language.ArrayLiteralAst]) {
                    foreach ($element in @($Node.Elements)) {
                        if (Test-WriteTarget $element $Name) {
                            return $true
                        }
                    }
                }
                return $false
            }

            function Test-VariableWrite($Node, $Name) {
                if ($Node -is [System.Management.Automation.Language.AssignmentStatementAst]) {
                    return Test-WriteTarget $Node.Left $Name
                }
                if ($Node -is [System.Management.Automation.Language.ForEachStatementAst]) {
                    return Test-WriteTarget $Node.Variable $Name
                }
                return $false
            }

            $helpers = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ieq 'Get-RowBodyPointerPoint'
            }, $true))
            if ($helpers.Count -ne 1) {
                throw "Helper uniqueness check failed at line $($ast.Extent.StartLineNumber): expected exactly one Get-RowBodyPointerPoint function, found $($helpers.Count)"
            }

            $volumeScopes = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ieq 'Assert-VolumesJourney'
            }, $true))
            if ($volumeScopes.Count -ne 1) {
                throw "Volume scope check failed: expected exactly one Assert-VolumesJourney function, found $($volumeScopes.Count)"
            }
            $volume = $volumeScopes[0]

            $volumeCalls = @($volume.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Invoke-PointerDoubleClick'
            }, $true) | Where-Object {
                (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                    'Invoke-PointerDoubleClick $volumeRowPoint.X $volumeRowPoint.Y'
            })
            if ($volumeCalls.Count -ne 1) {
                $bad = @($volume.Body.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.CommandAst] -and
                        $node.GetCommandName() -ceq 'Invoke-PointerDoubleClick'
                }, $true) | Select-Object -First 1)
                $line = if ($bad.Count -ne 0) { $bad[0].Extent.StartLineNumber } else { $volume.Extent.StartLineNumber }
                throw "Volume call check failed at line ${line}: expected exactly one canonical Invoke-PointerDoubleClick $volumeRowPoint.X $volumeRowPoint.Y"
            }
            $volumeCall = $volumeCalls[0]

            $volumeAssignments = @($volume.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -or
                    $node -is [System.Management.Automation.Language.ForEachStatementAst]
            }, $true) | Where-Object {
                Test-VariableWrite $_ 'volumeRowPoint'
            })
            if ($volumeAssignments.Count -ne 1) {
                $lines = if ($volumeAssignments.Count -ne 0) {
                    ($volumeAssignments | ForEach-Object { $_.Extent.StartLineNumber }) -join ', '
                } else { $volume.Extent.StartLineNumber }
                throw "Volume point assignment check failed at line(s) ${lines}: expected exactly one write to volumeRowPoint"
            }
            $volumePoint = $volumeAssignments[0]
            $volumePointRight = (($volumePoint.Right.Extent.Text -replace '\s+', ' ').Trim())
            if ($volumePointRight -cne 'Get-RowBodyPointerPoint $smokeVolumeBounds') {
                throw "Volume point assignment right-side check failed at line $($volumePoint.Extent.StartLineNumber): $($volumePoint.Extent.Text)"
            }
            if ($volumePoint.Extent.StartOffset -ge $volumeCall.Extent.StartOffset) {
                throw "Volume assignment order check failed at line $($volumePoint.Extent.StartLineNumber): point assignment must start before call"
            }

            $volumeBounds = @($volume.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst]
            }, $true) | Where-Object {
                (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                    '$smokeVolumeBounds = $smokeVolume.Current.BoundingRectangle'
            })
            if ($volumeBounds.Count -ne 1) {
                $bad = if ($volumeBounds.Count -ne 0) { $volumeBounds[0] } else { $volume }
                throw "Volume bounds order check failed at line $($bad.Extent.StartLineNumber): expected exactly one canonical smokeVolume bounds assignment"
            }
            if ($volumeBounds[0].Extent.StartOffset -ge $volumePoint.Extent.StartOffset) {
                throw "Volume bounds order check failed at line $($volumeBounds[0].Extent.StartLineNumber): bounds assignment must precede point assignment"
            }
            $volumeBoundsAssignments = @($volume.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -or
                    $node -is [System.Management.Automation.Language.ForEachStatementAst]
            }, $true) | Where-Object {
                Test-VariableWrite $_ 'smokeVolumeBounds'
            })
            if ($volumeBoundsAssignments.Count -ne 1) {
                $lines = if ($volumeBoundsAssignments.Count -ne 0) {
                    ($volumeBoundsAssignments | ForEach-Object { $_.Extent.StartLineNumber }) -join ', '
                } else { $volume.Extent.StartLineNumber }
                throw "Volume bounds exclusivity check failed at line(s) ${lines}: expected exactly one write to smokeVolumeBounds"
            }

            $imageWaits = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Wait-ForUi'
            }, $true) | Where-Object {
                $_.CommandElements | Where-Object {
                    $_ -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
                        $_.Value -ceq 'the smoke image row before double-tap'
                }
            })
            if ($imageWaits.Count -ne 1) {
                throw "Image start anchor check failed: expected exactly one Wait-ForUi anchor for 'the smoke image row before double-tap', found $($imageWaits.Count)"
            }
            $imageDetailsWaits = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Wait-ForUi'
            }, $true) | Where-Object {
                $_.CommandElements | Where-Object {
                    $_ -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
                        $_.Value -ceq 'Image details after a row double-tap'
                }
            })
            if ($imageDetailsWaits.Count -ne 1) {
                throw "Image end anchor check failed: expected exactly one Wait-ForUi anchor for 'Image details after a row double-tap', found $($imageDetailsWaits.Count)"
            }
            $windowStart = $imageWaits[0].Extent.EndOffset
            $windowEnd = $imageDetailsWaits[0].Extent.StartOffset

            $imageCalls = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Invoke-PointerDoubleClick'
            }, $true) | Where-Object {
                $_.Extent.StartOffset -ge $windowStart -and
                    $_.Extent.EndOffset -le $windowEnd -and
                    (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                        'Invoke-PointerDoubleClick $imageRowPoint.X $imageRowPoint.Y'
            })
            if ($imageCalls.Count -ne 1) {
                $line = if ($imageCalls.Count -ne 0) { $imageCalls[0].Extent.StartLineNumber } else { $imageWaits[0].Extent.StartLineNumber }
                throw "Image call check failed at line ${line}: window must contain exactly one canonical Invoke-PointerDoubleClick $imageRowPoint.X $imageRowPoint.Y"
            }
            $imageCall = $imageCalls[0]

            $imageAssignments = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -or
                    $node -is [System.Management.Automation.Language.ForEachStatementAst]
            }, $true) | Where-Object {
                $_.Extent.StartOffset -ge $windowStart -and $_.Extent.EndOffset -le $windowEnd
            } | Where-Object {
                Test-VariableWrite $_ 'imageRowPoint'
            })
            if ($imageAssignments.Count -ne 1) {
                $lines = if ($imageAssignments.Count -ne 0) {
                    ($imageAssignments | ForEach-Object { $_.Extent.StartLineNumber }) -join ', '
                } else { $imageWaits[0].Extent.StartLineNumber }
                throw "Image point assignment check failed at line(s) ${lines}: window must contain exactly one write to imageRowPoint"
            }
            $imagePoint = $imageAssignments[0]
            $imagePointRight = (($imagePoint.Right.Extent.Text -replace '\s+', ' ').Trim())
            if ($imagePointRight -cne 'Get-RowBodyPointerPoint $rowBounds') {
                throw "Image point assignment right-side check failed at line $($imagePoint.Extent.StartLineNumber): $($imagePoint.Extent.Text)"
            }
            if ($imagePoint.Extent.StartOffset -ge $imageCall.Extent.StartOffset) {
                throw "Image assignment order check failed at line $($imagePoint.Extent.StartLineNumber): point assignment must start before call"
            }

            $imageBounds = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst]
            }, $true) | Where-Object {
                $_.Extent.StartOffset -ge $windowStart -and $_.Extent.EndOffset -le $windowEnd -and
                    (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                        '$rowBounds = $imageRow.Current.BoundingRectangle'
            })
            if ($imageBounds.Count -ne 1) {
                throw "Image bounds order check failed at line $($imageWaits[0].Extent.StartLineNumber): window must contain exactly one canonical rowBounds assignment"
            }
            if ($imageBounds[0].Extent.StartOffset -ge $imagePoint.Extent.StartOffset) {
                throw "Image bounds order check failed at line $($imageBounds[0].Extent.StartLineNumber): bounds assignment must precede point assignment"
            }
            $imageBoundsAssignments = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -or
                    $node -is [System.Management.Automation.Language.ForEachStatementAst]
            }, $true) | Where-Object {
                $_.Extent.StartOffset -ge $windowStart -and $_.Extent.EndOffset -le $windowEnd
            } | Where-Object {
                Test-VariableWrite $_ 'rowBounds'
            })
            if ($imageBoundsAssignments.Count -ne 1) {
                $lines = if ($imageBoundsAssignments.Count -ne 0) {
                    ($imageBoundsAssignments | ForEach-Object { $_.Extent.StartLineNumber }) -join ', '
                } else { $imageWaits[0].Extent.StartLineNumber }
                throw "Image bounds exclusivity check failed at line(s) ${lines}: window must contain exactly one write to rowBounds"
            }

            foreach ($site in @(
                @{ Name = 'Volume'; Scope = $volume.Body; Root = $volume.Body; Call = $volumeCall; Point = $volumePoint; Start = $volume.Extent.StartOffset; End = $volumeCall.Extent.StartOffset }
            )) {
                foreach ($pin in @($site.Call, $site.Point)) {
                    $ancestor = $pin.Parent
                    while ($null -ne $ancestor -and $ancestor -ne $site.Root) {
                        if ($ancestor -isnot [System.Management.Automation.Language.PipelineAst] -and
                            $ancestor -isnot [System.Management.Automation.Language.StatementBlockAst] -and
                            $ancestor -isnot [System.Management.Automation.Language.NamedBlockAst]) {
                            throw "$($site.Name) liveness check failed at line $($pin.Extent.StartLineNumber): ancestor $($ancestor.GetType().Name) is not live"
                        }
                        $ancestor = $ancestor.Parent
                    }
                }
                $terminators = @($site.Scope.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.ReturnStatementAst] -or
                        $node -is [System.Management.Automation.Language.ThrowStatementAst] -or
                        $node -is [System.Management.Automation.Language.ExitStatementAst] -or
                        $node -is [System.Management.Automation.Language.BreakStatementAst] -or
                        $node -is [System.Management.Automation.Language.ContinueStatementAst]
                }, $true) | Where-Object {
                    $_.Extent.StartOffset -ge $site.Start -and $_.Extent.StartOffset -lt $site.End
                } | Where-Object {
                    $node = $_
                    if ($node -is [System.Management.Automation.Language.ExitStatementAst]) { $true }
                    else {
                        $nearestScriptBlock = $null
                        $ancestor = $node.Parent
                        while ($null -ne $ancestor -and $ancestor -ne $site.Root) {
                            if ($ancestor -is [System.Management.Automation.Language.ScriptBlockAst]) {
                                $nearestScriptBlock = $ancestor
                                break
                            }
                            $ancestor = $ancestor.Parent
                        }
                        $waitUiScriptBlock = $false
                        if ($null -ne $nearestScriptBlock) {
                            $ancestor = $nearestScriptBlock.Parent
                            while ($null -ne $ancestor -and $ancestor -ne $site.Root) {
                                if ($ancestor -is [System.Management.Automation.Language.CommandAst]) {
                                    $waitUiScriptBlock =
                                        $ancestor.GetCommandName() -ceq 'Wait-ForUi'
                                    break
                                }
                                $ancestor = $ancestor.Parent
                            }
                        }
                        -not $waitUiScriptBlock
                    }
                })
                $badTerminators = @($terminators | Where-Object {
                    $node = $_
                    if ($node -isnot [System.Management.Automation.Language.ThrowStatementAst]) { $true }
                    else {
                        $allowedThrow = $false
                        foreach ($ifNode in @($site.Scope.FindAll({
                            param($candidate)
                            $candidate -is [System.Management.Automation.Language.IfStatementAst]
                        }, $true))) {
                            foreach ($clause in @($ifNode.Clauses)) {
                                foreach ($statement in $clause.Item2.Statements) {
                                    if ($statement -is [System.Management.Automation.Language.ThrowStatementAst] -and
                                        $statement.Extent.StartOffset -eq $node.Extent.StartOffset) {
                                        $condition = (($clause.Item1.Extent.Text -replace '\s+', ' ').Trim())
                                        $constantCondition =
                                            $condition -ceq '$true' -or
                                            $condition -ceq '1' -or
                                            $condition -ceq '-not $false'
                                        $allowedThrow = -not $constantCondition
                                    }
                                }
                            }
                        }
                        -not $allowedThrow
                    }
                })
                if ($badTerminators.Count -ne 0) {
                    $bad = $badTerminators[0]
                    throw "$($site.Name) preceding terminator check failed at line $($bad.Extent.StartLineNumber): $($bad.Extent.Text)"
                }
            }

            $imageTry = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.TryStatementAst] -and
                    $node.Extent.StartOffset -le $imageCall.Extent.StartOffset -and
                    $node.Extent.EndOffset -ge $imageCall.Extent.EndOffset
            }, $true))
            if ($imageTry.Count -ne 1) {
                throw "Image liveness check failed at line $($imageCall.Extent.StartLineNumber): expected exactly one enclosing TryStatementAst"
            }
            $imageRoot = $imageTry[0].Body
            foreach ($pin in @($imageCall, $imagePoint)) {
                $ancestor = $pin.Parent
                while ($null -ne $ancestor -and $ancestor -ne $imageRoot) {
                    if ($ancestor -isnot [System.Management.Automation.Language.PipelineAst] -and
                        $ancestor -isnot [System.Management.Automation.Language.StatementBlockAst] -and
                        $ancestor -isnot [System.Management.Automation.Language.NamedBlockAst] -and
                        $ancestor -isnot [System.Management.Automation.Language.TryStatementAst]) {
                        throw "Image liveness check failed at line $($pin.Extent.StartLineNumber): ancestor $($ancestor.GetType().Name) is not live"
                    }
                    $ancestor = $ancestor.Parent
                }
            }
            $imageTerminators = @($imageRoot.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.ReturnStatementAst] -or
                    $node -is [System.Management.Automation.Language.ThrowStatementAst] -or
                    $node -is [System.Management.Automation.Language.ExitStatementAst] -or
                    $node -is [System.Management.Automation.Language.BreakStatementAst] -or
                    $node -is [System.Management.Automation.Language.ContinueStatementAst]
            }, $true) | Where-Object {
                $_.Extent.StartOffset -ge $windowStart -and $_.Extent.StartOffset -lt $imageCall.Extent.StartOffset
            })
            $badImageTerminators = @($imageTerminators | Where-Object {
                $node = $_
                if ($node -isnot [System.Management.Automation.Language.ThrowStatementAst]) { $true }
                else {
                    $allowedThrow = $false
                    foreach ($ifNode in @($imageRoot.FindAll({
                        param($candidate)
                        $candidate -is [System.Management.Automation.Language.IfStatementAst]
                    }, $true))) {
                        foreach ($clause in @($ifNode.Clauses)) {
                            foreach ($statement in $clause.Item2.Statements) {
                                if ($statement -is [System.Management.Automation.Language.ThrowStatementAst] -and
                                    $statement.Extent.StartOffset -eq $node.Extent.StartOffset) {
                                    $condition = (($clause.Item1.Extent.Text -replace '\s+', ' ').Trim())
                                    $constantCondition =
                                        $condition -ceq '$true' -or
                                        $condition -ceq '1' -or
                                        $condition -ceq '-not $false'
                                    $allowedThrow = -not $constantCondition
                                }
                            }
                        }
                    }
                    -not $allowedThrow
                }
            })
            if ($badImageTerminators.Count -ne 0) {
                $bad = $badImageTerminators[0]
                throw "Image preceding terminator check failed at line $($bad.Extent.StartLineNumber): $($bad.Extent.Text)"
            }
            """;

        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_HARNESS"] = Path.Combine(
            HarnessSource.ExpandedOutputPath());
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", contract })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(cancellation.Token);
        Assert.True(
            process.ExitCode == 0,
            $"PowerShell 5.1 row double-click AST contract failed:\n{await error}\n{await output}");
    }

    [Fact]
    public void AddedNativeHarnessPinsArePreserved()
    {
        var script = HarnessSource.ReadOutput().ReplaceLineEndings("\n");
        var containerDetails = FunctionBody(script, "function Assert-ContainerDetails {");

        Assert.Contains("Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'",
            script, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $connect $viewport 'EnvironmentSessionConnect_69'",
            script, StringComparison.Ordinal);
        Assert.Contains("$row = $null", script, StringComparison.Ordinal);
        Assert.Contains("$depth -lt 16", script, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.ControlType]::Group",
            script, StringComparison.Ordinal);
        Assert.Contains(
            "throw 'The environment session Connect action was not contained by a discoverable session row.'",
            script, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'environment-session-row'",
            script, StringComparison.Ordinal);
        Assert.Contains("MEASURED: $destination PageTitle-to-pane gap=$($gapDip.ToString('F1')) DIP",
            script, StringComparison.Ordinal);
        Assert.Matches(@"if \(\[Math\]::Abs\(\$gapDip - 24\) -gt 4\)", script);
        Assert.Contains("$pane = Wait-ForUi { By-Id 'ShellNavigation' }", script, StringComparison.Ordinal);
        Assert.Contains("MEASURED: Settings last-item bottom clearance=$($bottomGapDip.ToString('F1')) DIP",
            script, StringComparison.Ordinal);
        Assert.Matches(@"if \(\$bottomGapDip -lt 8\)", script);
        Assert.Contains(
            "$inspectWidthDelta = [Math]::Abs($inspectCardWidth - $overviewCardWidth)",
            containerDetails, StringComparison.Ordinal);
        Assert.Contains("if ($inspectWidthDelta -gt 1) {", containerDetails,
            StringComparison.Ordinal);
        Assert.Contains("if ($environmentCardWidth -gt $inspectContainerWidth) {",
            containerDetails, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-TextElementFits $revealLabel 'Container details Reveal environment values label'",
            containerDetails, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $revealLabel $environmentCard.Current.BoundingRectangle `",
            containerDetails, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-NativeSmokeTextElementFits $revealLabel 'Container details Reveal environment values label'",
            containerDetails, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"Container details Inspect width $inspectCardWidth DIP differs from Overview width $overviewCardWidth DIP by $inspectWidthDelta DIP.\"",
            containerDetails, StringComparison.Ordinal);
        var probe = FunctionBody(script, "function Assert-NativeSmokeTextLayoutProbe(");
        Assert.Contains(
            "$uiaWidthDip = $UiWidthPixels / $scale",
            probe, StringComparison.Ordinal);
        Assert.Contains(
            "if ([Math]::Abs($uiaWidthDip - $renderedWidth) -gt 2) {",
            probe, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"$Label UIA width $uiaWidthDip DIP does not match rendered width $renderedWidth DIP.\"",
            probe, StringComparison.Ordinal);
        Assert.Contains(
            "if ($LineCount -le 1 -and $naturalWidth -gt ($renderedWidth + 1)) {",
            probe, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"$Label natural width $naturalWidth DIP exceeds rendered width $renderedWidth DIP on one line.\"",
            probe, StringComparison.Ordinal);
        var pseudoDetails = FunctionBody(script, "function Assert-PseudoLocaleContainerDetails {");
        Assert.Contains(
            "$action = Wait-InViewport { By-Id $actionId } \"pseudo $actionId\"",
            pseudoDetails, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $action $window.Current.BoundingRectangle \"pseudo $actionId\"",
            pseudoDetails, StringComparison.Ordinal);
        Assert.Contains(
            "$revealLabel = Wait-InViewport {\n" +
            "                By-Id 'ContainerDetailsRevealLabel'\n" +
            "            } 'pseudo Reveal environment values label'",
            pseudoDetails, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-NativeSmokeTextElementFits $revealLabel 'pseudo Reveal environment values label'",
            pseudoDetails, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $revealLabel $card.Current.BoundingRectangle `\n" +
            "                'pseudo Reveal environment values label'",
            pseudoDetails, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'pseudo-details-inspect-environment'",
            pseudoDetails, StringComparison.Ordinal);
        Assert.Contains("Initialize-KeyboardInput\n    Initialize-PointerInput\n    (Wait-ForUi", script, StringComparison.Ordinal);
        var volumeJourney = FunctionBody(script, "function Assert-VolumesJourney");
        Assert.DoesNotContain("$smokeVolume.SetFocus()", volumeJourney, StringComparison.Ordinal);
        Assert.Matches(@"Assert-FocusedId \$smokeVolume\.Current\.AutomationId 'keyboard focus returned to the double-clicked volume row'",
            volumeJourney);
        Assert.Contains("PASS: double-clicking the Images row More button opened no dialog",
            script, StringComparison.Ordinal);
        Assert.Contains("Pointer double-clicking the image row More button added an image-inspect trace",
            script, StringComparison.Ordinal);
        Assert.Contains("Get-VolumeInspectCount",
            script, StringComparison.Ordinal);
        Assert.Contains("Pointer double-clicking a volume row did not add exactly one volume-inspect trace",
            script, StringComparison.Ordinal);
        Assert.Contains("keyboard focus returned to the double-clicked volume row",
            script, StringComparison.Ordinal);
        var doubleClickTrace = volumeJourney.IndexOf(
            "$doubleClickTrace = \"$volumeTrace,gate:Inspect,info,volume-inspect,volume-details:closed\"",
            StringComparison.Ordinal);
        Assert.True(doubleClickTrace >= 0, "the double-click trace must be explicit");
        var downstreamJourney = volumeJourney[doubleClickTrace..];
        Assert.Contains("Assert-Calls 3 $doubleClickTrace", downstreamJourney,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-Calls 3 $volumeTrace", downstreamJourney,
            StringComparison.Ordinal);
        Assert.Contains(
            "$deleteTrace = \"$doubleClickTrace,gate:Inspect,info,volume-inspect,volume-details:closed\"",
            downstreamJourney, StringComparison.Ordinal);
        Assert.Contains(
            "Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')",
            script, StringComparison.Ordinal);
        Assert.Contains(
            "(Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'",
            volumeJourney, StringComparison.Ordinal);
        Assert.Contains("Get-FilterEdit 'VolumesSearch' $volumeFilterName", volumeJourney,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'volume connection consent'",
            volumeJourney, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImagePullSignpost'",
            script, StringComparison.Ordinal);
        Assert.Contains("MEASURED: image pull signpost card=$dialogCardBounds;",
            script, StringComparison.Ordinal);
        Assert.Contains("uniqueTops.Count -lt 2",
            script, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesSearch.PlaceholderText'",
            volumeJourney, StringComparison.Ordinal);
        Assert.Contains(
            "PASS: pseudo-locale Volumes Filter placeholder is localized and visible.",
            volumeJourney, StringComparison.Ordinal);
        Assert.DoesNotContain("Current.Name -cne $volumeFilterName",
            volumeJourney, StringComparison.Ordinal);
        Assert.Contains("pseudo-locale volume details header",
            script, StringComparison.Ordinal);

        var badge = FunctionBody(script, "function Assert-SessionFlyoutBadge(");
        Assert.DoesNotContain(".IndexOf(", badge, StringComparison.Ordinal);
        Assert.Contains("Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityBadgeName')",
            badge, StringComparison.Ordinal);
        Assert.Contains("$pseudoBadge = Get-ExpectedUiText $Expected",
            badge, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'SessionStatusConnected'",
            badge, StringComparison.Ordinal);
        Assert.Contains("if ($observed -ceq $pseudoBadge) { return }",
            badge, StringComparison.Ordinal);
        Assert.Contains(
            "Get-ResourceValue 'SessionCapabilityBadgeName'",
            badge, StringComparison.Ordinal);

        var dialog = XDocument.Load(RepoFile("src", "PodWin.App", "ImagePullDialog.xaml"));
        var signpost = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagePullSignpost");
        Assert.Equal("ImagePullSignpost", (string?)signpost.Attribute("AutomationProperties.AutomationId"));
        Assert.Contains("By-Id 'ImagePullSignpost'", script, StringComparison.Ordinal);
    }
}
