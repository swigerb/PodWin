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
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task ImageDetailsEnvironmentValueWaitsForStableViewportAtTextScale(double textScale)
    {
        var scaleText = textScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ImageDetailsEnvironmentValue"],
            $$"""
            $TimeoutSeconds = 1.5
            Add-Type -AssemblyName WindowsBase
            $script:assertRuns = 0
            $script:scrollCalls = 0
            $script:preservedFocus = $false
            function Assert-Running { $script:assertRuns++ }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:preservedFocus = [bool] $PreserveFocus
                $result = & $Find
                if ($result) {
                    $script:scrollCalls++
                    $result.Current.IsOffscreen = $false
                    $result.Current.BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
                    return $result
                }
                throw "missing $Description"
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire) {
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                -not $Inner.IsEmpty -and -not $Outer.IsEmpty -and
                    $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            $script:value = [pscustomobject]@{
                Current = [pscustomobject]@{
                    IsOffscreen = $true
                    BoundingRectangle = [System.Windows.Rect]::new(120, 10, 80, 20)
                    Name = 'PATH=<redacted>'
                }
            }
            $script:list = [pscustomobject]@{ Current = [pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 100)
            } }
            function By-Id([string] $Id) {
                if ($Id -eq 'ImageDetailsEnvironmentValue') { $script:value }
                elseif ($Id -eq 'ImageDetailsEnvironmentList') { $script:list }
            }
            $result = Wait-ImageDetailsEnvironmentValue 'PATH=<redacted>' {{scaleText}}
            [pscustomobject]@{
                Name = $result.Current.Name
                Visible = (-not $result.Current.IsOffscreen)
                StableCount = $script:imageEnvironmentStableCount
                ScrollCalls = $script:scrollCalls
                PreservedFocus = $script:preservedFocus
                AssertRuns = $script:assertRuns
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Scale {textScale}: {run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("PATH=<redacted>", document.RootElement.GetProperty("Name").GetString());
        Assert.True(document.RootElement.GetProperty("Visible").GetBoolean());
        Assert.True(document.RootElement.GetProperty("StableCount").GetInt32() >= 2);
        Assert.True(document.RootElement.GetProperty("ScrollCalls").GetInt32() >= 2);
        Assert.True(document.RootElement.GetProperty("PreservedFocus").GetBoolean());
        Assert.True(document.RootElement.GetProperty("AssertRuns").GetInt32() >= 2);
    }

    [Fact]
    public async Task ImageDetailsEnvironmentValueRejectsValueOutsideListBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ImageDetailsEnvironmentValue"],
            """
            $TimeoutSeconds = 0.25
            Add-Type -AssemblyName WindowsBase
            function Assert-Running { }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                & $Find
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire) {
                [pscustomobject]@{ Element = $Element; Rect = [System.Windows.Rect]::new(0, 0, 200, 100) }
            }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                -not $Inner.IsEmpty -and -not $Outer.IsEmpty -and
                    $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            $script:value = [pscustomobject]@{ Current = [pscustomobject]@{
                IsOffscreen = $false
                BoundingRectangle = [System.Windows.Rect]::new(110, 10, 20, 20)
                Name = 'PATH=<redacted>'
            } }
            $script:list = [pscustomobject]@{ Current = [pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 100)
            } }
            function By-Id([string] $Id) {
                if ($Id -eq 'ImageDetailsEnvironmentValue') { $script:value }
                elseif ($Id -eq 'ImageDetailsEnvironmentList') { $script:list }
            }
            $rejected = $false
            try { $null = Wait-ImageDetailsEnvironmentValue 'PATH=<redacted>' 1.0 }
            catch {
                $rejected = $_.Exception.Message -like '*did not become stable inside the environment list*'
            }
            [pscustomobject]@{ Rejected = $rejected } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Outside-list probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Rejected").GetBoolean());
    }

    [Fact]
    public async Task ImageDetailsEnvironmentValueDoesNotMaskProcessExit()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ImageDetailsEnvironmentValue"],
            """
            $TimeoutSeconds = 1
            function Assert-Running { throw 'PodWin exited before geometry completed.' }
            $caught = $null
            try { $null = Wait-ImageDetailsEnvironmentValue 'PATH=<redacted>' 1.0 }
            catch { $caught = $_.Exception.Message }
            [pscustomobject]@{ Message = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Process-exit probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Contains("PodWin exited", document.RootElement.GetProperty("Message").GetString());
    }

    [Fact]
    public async Task CloseDialogChecksFocusUnlessOpenerIsDefinitelyMissingOrDisabled()
    {
        var script = """
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            $TimeoutSeconds = 1
            $script:phase = "closing`nunsafe;phase"
            $script:mode = 'enabled'
            $script:focusChecks = 0
            $script:openerReads = 0
            function Assert-Running { }

            function By-Id {
                param($Id)
                if ($Id -eq 'ContentScrollViewer') { return $null }
                throw "Unexpected lookup: $Id"
            }
            function Send-Chord { }
            function Wait-ForUi {
                param([scriptblock] $Condition, [string] $Description)
                $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                $latest = $null
                while ([DateTime]::UtcNow -lt $deadline) {
                    $latest = & $Condition
                    if ($latest) { return $latest }
                    Start-Sleep -Milliseconds 20
                }
                throw "timeout: $Description"
            }
            function By-IdPrefix {
                param($Id)
                $script:openerReads++
                if ($script:mode -eq 'missing') { return $null }
                if ($script:mode -eq 'unreadable') {
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                if ($script:mode -eq 'transient' -and $script:openerReads -eq 1) {
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                $enabled = $script:mode -ne 'disabled'
                [pscustomobject]@{ Current = [pscustomobject]@{ IsEnabled = $enabled } }
            }
            function Assert-FocusedId {
                param($Id, $Description, [switch] $Prefix)
                $script:focusChecks++
                [pscustomobject]@{ Id = $Id; Prefix = [bool]$Prefix; Description = $Description }
            }

            $enabledResult = Close-Dialog 'Enabled dialog' 'EnabledOpener_' -Escape -OpenerPrefix
            $enabledReads = $script:openerReads
            $enabledChecks = $script:focusChecks

            $script:mode = 'transient'
            $script:openerReads = 0
            $script:focusChecks = 0
            $transientResult = Close-Dialog 'Transient dialog' 'TransientOpener_' -Escape -OpenerPrefix
            $transientReads = $script:openerReads
            $transientChecks = $script:focusChecks

            $script:mode = 'disabled'
            $script:openerReads = 0
            $script:focusChecks = 0
            $disabledResultCount = @(Close-Dialog 'Disabled dialog' 'DisabledOpener_' -Escape -OpenerPrefix).Count
            $disabledChecks = $script:focusChecks

            $script:mode = 'missing'
            $script:openerReads = 0
            $script:focusChecks = 0
            $missingResultCount = @(Close-Dialog 'Missing dialog' 'MissingOpener_' -Escape -OpenerPrefix).Count
            $missingChecks = $script:focusChecks

            $script:mode = 'unreadable'
            $script:openerReads = 0
            $script:focusChecks = 0
            $unreadableFailed = $false
            try { Close-Dialog 'Unreadable dialog' 'UnreadableOpener_' -Escape -OpenerPrefix }
            catch { $unreadableFailed = $true }

            [pscustomobject]@{
                EnabledResult = $enabledResult; EnabledReads = $enabledReads; EnabledChecks = $enabledChecks
                TransientResult = $transientResult; TransientReads = $transientReads
                TransientChecks = $transientChecks
                DisabledResultCount = $disabledResultCount; DisabledChecks = $disabledChecks
                MissingResultCount = $missingResultCount; MissingChecks = $missingChecks
                UnreadableFailed = $unreadableFailed
                UnreadableChecks = $script:focusChecks
            } | ConvertTo-Json -Compress
            """;
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable", "Wait-DialogOpenerState", "Close-Dialog"], script);

        Assert.True(run.ExitCode == 0, $"Close-Dialog behavior failed: {run.Output}\n{run.Error}");
        var outputLines = run.Output.ReplaceLineEndings("\n").Split(
            '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Contains(outputLines, line => line.StartsWith(
            "NOTE: DialogOpenerDisabled; Label=Disabled dialog; Id=DisabledOpener_; Phase=",
            StringComparison.Ordinal));
        Assert.Contains(outputLines, line => line.StartsWith(
            "NOTE: DialogOpenerMissing; Label=Missing dialog; Id=MissingOpener_; Phase=",
            StringComparison.Ordinal));
        using var document = JsonDocument.Parse(outputLines[^1]);
        Assert.Equal(1, document.RootElement.GetProperty("EnabledReads").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("EnabledChecks").GetInt32());
        Assert.Equal("EnabledOpener_", document.RootElement.GetProperty("EnabledResult")
            .GetProperty("Id").GetString());
        Assert.True(document.RootElement.GetProperty("EnabledResult").GetProperty("Prefix").GetBoolean());
        Assert.Equal(2, document.RootElement.GetProperty("TransientReads").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("TransientChecks").GetInt32());
        Assert.Equal("TransientOpener_", document.RootElement.GetProperty("TransientResult")
            .GetProperty("Id").GetString());
        Assert.Equal(0, document.RootElement.GetProperty("DisabledChecks").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("DisabledResultCount").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("MissingChecks").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("MissingResultCount").GetInt32());
        Assert.True(document.RootElement.GetProperty("UnreadableFailed").GetBoolean());
        Assert.Equal(0, document.RootElement.GetProperty("UnreadableChecks").GetInt32());

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var close = FunctionBody(source, "function Close-Dialog(");
        var wait = close.IndexOf(
            "$openerState = Wait-DialogOpenerState", StringComparison.Ordinal);
        var found = close.IndexOf("if (-not $openerState.Found)", wait, StringComparison.Ordinal);
        var disabled = close.IndexOf("if (-not $openerState.Enabled)", found, StringComparison.Ordinal);
        var focus = close.IndexOf("Assert-FocusedId $OpenerId", disabled, StringComparison.Ordinal);
        Assert.True(wait >= 0 && found > wait && disabled > found && focus > disabled,
            "Close-Dialog must distinguish missing and disabled openers before checking focus");
        Assert.DoesNotContain("Get-UiDiagnosticValue", close, StringComparison.Ordinal);
        Assert.Contains("DialogOpenerMissing;", close, StringComparison.Ordinal);
        Assert.Contains("DialogOpenerDisabled;", close, StringComparison.Ordinal);
        var openerWait = FunctionBody(source, "function Wait-DialogOpenerState(");
        Assert.Contains("DialogOpenerStateFailed;", openerWait, StringComparison.Ordinal);
        Assert.Contains("$deadline = [DateTime]::UtcNow.AddSeconds", openerWait, StringComparison.Ordinal);
        Assert.Contains("if ($opener)", openerWait, StringComparison.Ordinal);
        Assert.Contains("$lastReadSucceeded", openerWait, StringComparison.Ordinal);
        Assert.Contains("throw 'The dialog opener remained unreadable after the dialog closed.'",
            openerWait, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiagnosticReadsNeverFailPassingScenariosOnTransientUiLoss()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiDiagnosticItemStatus", "Get-UiDiagnosticValue"],
            """
            function By-Id {
                param($Id)
                if ($script:mode -eq 'missing') { return $null }
                if ($script:mode -eq 'failed') { throw 'UI tree unavailable' }
                [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus = 'NativeSmoke;Trace=steady' } }
            }
            $script:mode = 'missing'
            $missing = Get-UiDiagnosticItemStatus
            $script:mode = 'failed'
            $failed = Get-UiDiagnosticItemStatus
            $script:mode = 'present'
            $present = Get-UiDiagnosticItemStatus
            $genericMissing = Get-UiDiagnosticValue { throw 'unavailable detail' }
            $genericPresent = Get-UiDiagnosticValue { 'safe detail' }
            $tokens = $null
            $errors = $null
            $harnessAst = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw 'Harness parse failed.' }
            $unsafeDiagnosticWrites = @(
                $harnessAst.FindAll({
                    param($node)
                    if ($node -is [System.Management.Automation.Language.CommandAst]) {
                        $name = $node.GetCommandName()
                        if ($name -notin @('Write-Host', 'Write-Output')) { return $false }
                    }
                    elseif ($node -is [System.Management.Automation.Language.InvokeMemberExpressionAst]) {
                        if ($node.Member.Value -notin @('Write', 'WriteLine')) { return $false }
                    }
                    else { return $false }
                    $node.Extent.Text -match '\b(?:PASS|NOTE|MEASURED):' -and
                        $node.Extent.Text -match '\.Current\b'
                }, $true) | ForEach-Object { $_.Extent.Text } | Sort-Object -Unique
            )
            [pscustomobject]@{
                Missing = $missing; Failed = $failed; Present = $present
                GenericMissing = $genericMissing; GenericPresent = $genericPresent
                UnsafeDiagnosticWrites = $unsafeDiagnosticWrites
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Diagnostic UI read failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("<unavailable>", document.RootElement.GetProperty("Missing").GetString());
        Assert.Equal("<unavailable>", document.RootElement.GetProperty("Failed").GetString());
        Assert.Equal("NativeSmoke;Trace=steady", document.RootElement.GetProperty("Present").GetString());
        Assert.Equal("<unavailable>", document.RootElement.GetProperty("GenericMissing").GetString());
        Assert.Equal("safe detail", document.RootElement.GetProperty("GenericPresent").GetString());
        Assert.Empty(document.RootElement.GetProperty("UnsafeDiagnosticWrites").EnumerateArray());

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.DoesNotMatch(@"\(By-Id\s+[^)\r\n]+\)\.(?:Current|GetCurrentPattern)", source);
        Assert.DoesNotMatch(
            @"(?m)^.*Write-Host.*(?:PASS|MEASURED):.*\bBy-Id\b.*$", source);
        var unsafeDiagnosticWrites = source.Split('\n')
            .Where(line => line.Contains("Write-Host", StringComparison.Ordinal) &&
                (line.Contains("PASS:", StringComparison.Ordinal) ||
                    line.Contains("NOTE:", StringComparison.Ordinal) ||
                    line.Contains("MEASURED:", StringComparison.Ordinal)) &&
                Regex.IsMatch(line, @"\.Current\b"))
            .ToArray();
        Assert.Empty(unsafeDiagnosticWrites);

        var diagnostic = FunctionBody(source, "function Get-UiDiagnosticItemStatus(");
        Assert.Contains("catch { }", diagnostic, StringComparison.Ordinal);
        Assert.Contains("'<unavailable>'", diagnostic, StringComparison.Ordinal);
        var tolerant = FunctionBody(source, "function Get-UiDiagnosticValue(");
        Assert.Contains("[\\x00-\\x1F\\x7F;]", tolerant, StringComparison.Ordinal);
        Assert.Contains("$Placeholder", tolerant, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticItemStatus",
            FunctionBody(source, "function Assert-ContainerDetails {"), StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticItemStatus",
            FunctionBody(source, "function Assert-DialogGeometryJourney {"), StringComparison.Ordinal);

        var pseudo = FunctionBody(source, "function Assert-PseudoLocaleJourney(");
        Assert.Contains(
            "$snapshot = Wait-ForUi { By-Id 'SnapshotText' } \"$destination status row after pseudo navigation\"",
            pseudo, StringComparison.Ordinal);
        Assert.Contains(
            "$ready = Wait-VisiblePageContent $destination $readyId `\n" +
            "            \"$destination readiness marker after pseudo navigation\"",
            pseudo, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Assert-VisibleBounds\s+\(By-Id\s", pseudo);

        var geometry = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("$guideBody = By-Id 'UserGuideText'", geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$text = if ($guideBody) { Remove-UserGuideLinkGlyphs ((Read-ElementText $guideBody) -join '') } else { '' }",
            geometry, StringComparison.Ordinal);
        // The body must start with the section's own first line, read from the guide that ships with the app. Rewording
        // the guide can't break the check, and another section can't pass it.
        Assert.Contains("$gettingStartedStart = Get-UserGuideSectionStart 'Getting started'", geometry,
            StringComparison.Ordinal);
        Assert.Contains("$text.StartsWith($gettingStartedStart, [StringComparison]::Ordinal) -and", geometry,
            StringComparison.Ordinal);
        Assert.Contains("$text -cne $guideFirstText", geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$guideSecondText = Wait-ForUi {",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$text = (Read-ElementText $guideBody) -join ''", geometry, StringComparison.Ordinal);
        Assert.Contains(
            "\"$theme Getting started user guide text\"",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "Send-Text 'palette'",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$paletteItem = $items | Where-Object { $_.Current.Name -eq 'Command palette' } |",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$text.StartsWith('Press Ctrl+K to open the command palette.', [StringComparison]::Ordinal)",
            geometry, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-ElementText (By-Id 'UserGuideText')", geometry,
            StringComparison.Ordinal);

        var calls = FunctionBody(source, "function Assert-Calls(");
        Assert.Equal(2, Regex.Count(calls, @"Wait-ForUi\s*\{", RegexOptions.CultureInvariant));
        Assert.Contains(
            "\"exactly $Count fake inventory calls to remain settled after trace $Trace\"",
            calls, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheGuideSectionStartIsReadFromTheShippedGuideAndShowsALinkAsItsLabel()
    {
        var guide = RepoFile("docs", "user-guide.rst");
        var root = Path.Combine(AppContext.BaseDirectory, $"payload-{Guid.NewGuid():N}");
        var emptyRoot = Path.Combine(AppContext.BaseDirectory, $"payload-empty-{Guid.NewGuid():N}");
        var fixture = Path.Combine(root, "fixture.rst");
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        Directory.CreateDirectory(emptyRoot);
        File.Copy(guide, Path.Combine(root, "docs", "user-guide.rst"));
        const string fixtureText =
            "Title\n=====\n\nIntro\n\n" +
            "Link\n----\n\nRead `the guide <https://learn.microsoft.com/windows/wsl/wsl-container>`_ first.\n\n" +
            "Unknown\n-------\n\nOpen `a page <https://example.test/page>`__ now.\n\n" +
            "Strong\n------\n\n* **Bold** item\n\n" +
            "Literal\n-------\n\nRun ``wslc`` first.\n";
        File.WriteAllText(fixture, fixtureText);
        var realTitles = UserGuideDocument.Parse(File.ReadAllText(guide), "PodWin user guide", "Warning")
            .Select(section => $"'{section.Title.Replace("'", "''")}'");
        try
        {
            // The payload has no docs folder beside tools\, so the guide comes from the folder of the executable.
            var run = await RunExtractedHarnessFunctionsAsync(
                [
                    "Get-ShippedUserGuidePath", "Get-UserGuideShownText", "Get-UserGuideSectionBody",
                    "Get-UserGuideSectionStart", "Remove-UserGuideLinkGlyphs"
                ],
                $$"""
                function Show([string] $Label, [scriptblock] $Read) {
                    try {
                        $text = & $Read
                        Write-Output ("ok`t$Label`t" + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)))
                    }
                    catch { Write-Output "refused`t$Label`t$($_.Exception.Message)" }
                }
                $path = '{{Path.Combine(root, "PodWin.exe")}}'
                foreach ($title in @({{string.Join(", ", realTitles)}})) {
                    Show "real $title" { Get-UserGuideSectionStart $title }
                }
                foreach ($title in 'Link', 'Unknown', 'Strong', 'Literal', 'No such section') {
                    Show "fixture $title" { Get-UserGuideSectionStart $title '{{fixture}}' }
                }
                $path = '{{Path.Combine(emptyRoot, "PodWin.exe")}}'
                Show 'empty payload' { Get-UserGuideSectionStart 'Getting started' }
                $icon = [string][char]0xE8A7
                Write-Output ("glyph`t" +
                    ((Remove-UserGuideLinkGlyphs "Install from the Microsoft Store $icon. The Store keeps it up to date.") -ceq
                        'Install from the Microsoft Store. The Store keeps it up to date.') + "`t" +
                    ((Remove-UserGuideLinkGlyphs "Open the guide$icon now.") -ceq 'Open the guide now.') + "`t" +
                    ((Remove-UserGuideLinkGlyphs 'No icon here.') -ceq 'No icon here.'))
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            var lines = run.Output.ReplaceLineEndings("\n").TrimEnd().Split('\n').Select(line => line.Split('\t')).ToArray();
            string[]? Find(string kind, string label) =>
                lines.SingleOrDefault(parts => parts[0] == kind && parts.Length > 1 && parts[1] == label);
            string Text(string label)
            {
                var parts = Find("ok", label);
                Assert.True(parts is not null, label);
                return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts![2]));
            }

            // A link is its label, and the guide window draws that label for a link whose host the app doesn't open too.
            Assert.Equal("Read the guide first.", Text("fixture Link"));
            Assert.Equal("Open a page now.", Text("fixture Unknown"));
            // Other markup would need the renderer's rules, so it is refused.
            foreach (var refused in new[] { "Strong", "Literal", "No such section" })
                Assert.NotNull(Find("refused", $"fixture {refused}"));
            // An icon that the window draws after a link is not guide text.
            Assert.Equal(["glyph", "True", "True", "True"], Assert.Single(lines, parts => parts[0] == "glyph"));
            // A payload without the guide fails with a message, not with a missing folder.
            var missing = Find("refused", "empty payload");
            Assert.NotNull(missing);
            Assert.Contains("The payload has no user guide at", missing[2], StringComparison.Ordinal);
            Assert.DoesNotContain("DirectoryNotFound", missing[2], StringComparison.Ordinal);

            // The text that the harness expects is what the renderer turns the section into, link labels included.
            var accepted = 0;
            foreach (var section in UserGuideDocument.Parse(File.ReadAllText(guide), "PodWin user guide", "Warning"))
            {
                if (Find("ok", $"real {section.Title}") is not { } parts)
                    continue;
                accepted++;
                Assert.StartsWith(Text($"real {section.Title}"), section.Text, StringComparison.Ordinal);
            }
            Assert.NotNull(Find("ok", "real Getting started"));
            Assert.True(accepted >= 3, $"Only {accepted} guide sections start with plain text.");
            foreach (var section in UserGuideDocument.Parse(fixtureText, "Title", "Warning").Where(
                         section => section.Title is "Link" or "Unknown"))
                Assert.StartsWith(Text($"fixture {section.Title}"), section.Text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(emptyRoot, recursive: true);
        }
    }

    [Fact]
    public async Task TheFirstLinkOfASectionIsTheFirstOneTheGuideWindowOpensAndHasTheNameTheWindowGivesIt()
    {
        var guide = RepoFile("docs", "user-guide.rst");
        var root = Path.Combine(AppContext.BaseDirectory, $"payload-link-{Guid.NewGuid():N}");
        var fixture = Path.Combine(root, "fixture.rst");
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.Copy(guide, Path.Combine(root, "docs", "user-guide.rst"));
        const string fixtureText =
            "Title\n=====\n\nIntro with `a link <https://podwin.app>`_ before any section.\n\n" +
            "First\n-----\n\nSee `an unlisted page <https://example.test/page>`__, `a relative one <troubleshooting.rst>`_, then\n" +
            "`the Microsoft\nstore <https://apps.microsoft.com/detail/9P48Q1CXZ8KH>`_ and `a later one <https://podwin.app>`_.\n\n" +
            "Subheading section\n------------------\n\nIntro text.\n\nSub\n~~~\n\n" +
            "Read `the setup guide <https://learn.microsoft.com/windows/wsl/wsl-container>`_.\n\n" +
            "Plain\n-----\n\nNo link here.\n\n" +
            "Next\n----\n\nOpen `the site <https://podwin.app>`_.\n";
        File.WriteAllText(fixture, fixtureText);
        string[] targets =
        [
            "https://learn.microsoft.com/windows/wsl/wsl-container", "https://apps.microsoft.com/detail/9P48Q1CXZ8KH",
            "https://podwin.app", "https://podwin.app/privacy#support", "HTTPS://PODWIN.APP/x",
            "https://learn.microsoft.com./x", "https://learn.microsoft.com:443/x", "http://learn.microsoft.com/x",
            "https://learn.microsoft.com:8443/x", "https://user@learn.microsoft.com/x",
            "https://learn.microsoft.com.evil.test/x", "https://evil-learn.microsoft.com/x", "https://sub.podwin.app/x",
            "https://example.test/page", "https://127.0.0.1/x", "troubleshooting.rst", "troubleshooting.rst#closing-podwin",
            "https://learn.microsoft.com/a b", "https://learn.microsoft.com/a\\b", "https://xn--lear-9ma.microsoft.com/x",
            "mailto:someone@learn.microsoft.com", "//learn.microsoft.com/x", ""
        ];
        var sections = UserGuideDocument.Parse(File.ReadAllText(guide), "PodWin user guide", "Warning");
        var format = LocalizationTests.English.GetString("UserGuideExternalLinkName");
        var model = new UserGuideViewModel(LocalizationTests.English, _ => Task.FromResult("Guide\n=====\n\nBody."));
        static string? FirstLabel(UserGuideSection section) => section.Blocks.SelectMany(block => block.Inlines)
            .FirstOrDefault(inline => inline.Kind == UserGuideInlineKind.Hyperlink)?.Text;
        static string Quote(string value) => $"'{value.Replace("'", "''")}'";
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                [
                    "Get-ShippedUserGuidePath", "Get-UserGuideShownText", "Get-UserGuideSectionBody",
                    "Get-UserGuideSectionStart", "Test-UserGuideLinkTarget", "Get-UserGuideFirstLinkLabel",
                    "Get-UserGuideFirstLinkName", "Get-UserGuideSectionSamples"
                ],
                $$"""
                function Show([string] $Label, [scriptblock] $Read) {
                    try {
                        $value = & $Read
                        Write-Output ("ok`t$Label`t" + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string] $value)))
                    }
                    catch { Write-Output "refused`t$Label`t$($_.Exception.Message)" }
                }
                $path = '{{Path.Combine(root, "PodWin.exe")}}'
                foreach ($title in @({{string.Join(", ", sections.Select(section => Quote(section.Title)))}})) {
                    Show "label $title" { Get-UserGuideFirstLinkLabel $title }
                }
                Show 'name' { Get-UserGuideFirstLinkName 'Getting started' '{{format}}' }
                foreach ($title in 'First', 'Subheading section', 'Plain', 'No such section') {
                    Show "fixture $title" { Get-UserGuideFirstLinkLabel $title '{{fixture}}' }
                }
                foreach ($target in @({{string.Join(", ", targets.Select(Quote))}})) {
                    Write-Output "target`t$target`t$(Test-UserGuideLinkTarget $target)"
                }
                $samples = Get-UserGuideSectionSamples 'Getting started'
                foreach ($kind in 'Start', 'Bullet', 'Literal') {
                    Write-Output ("sample`t$kind`t" + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string] $samples.$kind)))
                }
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            var lines = run.Output.ReplaceLineEndings("\n").TrimEnd().Split('\n').Select(line => line.Split('\t')).ToArray();
            string[]? Find(string kind, string label) =>
                lines.SingleOrDefault(parts => parts[0] == kind && parts.Length > 1 && parts[1] == label);
            string Text(string kind, string label)
            {
                var parts = Find(kind, label);
                Assert.True(parts is not null, $"{kind} {label}");
                return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts![2]));
            }

            // Every section of the shipped guide: the harness finds the link that the renderer makes the first hyperlink, or
            // none where the renderer makes none.
            foreach (var section in sections)
            {
                var expected = FirstLabel(section);
                if (expected is null)
                    Assert.NotNull(Find("refused", $"label {section.Title}"));
                else
                    Assert.Equal(expected, Text("ok", $"label {section.Title}"));
            }
            Assert.NotNull(FirstLabel(Assert.Single(sections, section => section.Title == "Getting started")));
            // The name is the one that the window gives the link: the app's format with the label.
            Assert.Equal(
                model.ExternalLinkAccessibleName(FirstLabel(Assert.Single(sections, section => section.Title == "Getting started"))!),
                Text("ok", "name"));

            // Only links that the window opens count, a label may break across lines, a subheading doesn't end the section,
            // and the next section doesn't lend its link.
            var parsed = UserGuideDocument.Parse(fixtureText, "Title", "Warning");
            Assert.Equal("the Microsoft store", FirstLabel(Assert.Single(parsed, section => section.Title == "First")));
            Assert.Equal("the Microsoft store", Text("ok", "fixture First"));
            Assert.Equal("the setup guide", FirstLabel(Assert.Single(parsed, section => section.Title == "Subheading section")));
            Assert.Equal("the setup guide", Text("ok", "fixture Subheading section"));
            Assert.Null(FirstLabel(Assert.Single(parsed, section => section.Title == "Plain")));
            Assert.Contains("has no link that the guide window opens", Find("refused", "fixture Plain")![2], StringComparison.Ordinal);
            Assert.Contains("has no section titled", Find("refused", "fixture No such section")![2], StringComparison.Ordinal);

            // The harness and the app agree on which targets open.
            foreach (var target in targets)
            {
                var parts = Assert.Single(lines, parts => parts[0] == "target" && parts[1] == target);
                Assert.True(
                    UserGuideDocument.TryCreateSafeHttpsUri(target, out _) == (parts[2] == "True"),
                    $"The harness and the app disagree about '{target}'.");
            }

            // The pseudo-locale journey asks for a line, a bullet and a literal of the section as the window draws them.
            var gettingStarted = Assert.Single(sections, section => section.Title == "Getting started");
            foreach (var kind in new[] { "Start", "Bullet", "Literal" })
            {
                var sample = Text("sample", kind);
                Assert.NotEmpty(sample);
                Assert.Contains(sample, gettingStarted.Text, StringComparison.Ordinal);
            }
            Assert.StartsWith(Text("sample", "Start"), gettingStarted.Text, StringComparison.Ordinal);
            Assert.StartsWith("\u2022 ", Text("sample", "Bullet"), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task UiElementEnumerationsSkipVanishedElementsAndRethrowOtherFailures()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Test-UiElementUnavailable",
                "Test-PodWinOwnedElement",
                "Find-DescendantByIdPrefix",
                "Find-SessionFlyoutCondition",
                "Find-PodWinPickerItem",
                "Get-PodWinToolTipText",
                "Find-PodWinToolTip",
                "Test-UiFocusRefused",
                "Show-ButtonThatTakesFocus",
                "Invoke-Button"
            ],
            """
            Add-Type -AssemblyName WindowsBase
            $process = [pscustomobject]@{ Id = 42 }
            $SessionFlyoutControlIds = @()
            $unavailable = [System.Windows.Automation.ElementNotAvailableException]::new()
            $other = [InvalidOperationException]::new('not a UIA failure')

            function New-FakeElement([object] $Current, [System.Exception] $Failure = $null) {
                [pscustomobject]@{ Current = $Current; TestFailure = $Failure }
            }

            function New-FakeRoot(
                [object[]] $Items = @(), [object] $Current = $null, [object] $First = $null,
                [System.Exception] $FindFailure = $null) {
                $root = New-FakeElement -Current $Current
                $root | Add-Member NoteProperty TestItems $Items
                $root | Add-Member NoteProperty TestFirst $First
                $root | Add-Member NoteProperty TestFindFailure $FindFailure
                $root | Add-Member ScriptMethod FindAll {
                    param($Scope, $Condition)
                    if ($this.TestFindFailure) { throw $this.TestFindFailure }
                    @($this.TestItems)
                }
                $root | Add-Member ScriptMethod FindFirst {
                    param($Scope, $Condition)
                    if ($this.TestFindFailure) { throw $this.TestFindFailure }
                    $this.TestFirst
                }
                $root
            }

            function New-FailingText([System.Exception] $Failure) {
                $text = [pscustomobject]@{ TestFailure = $Failure }
                $text | Add-Member ScriptMethod StartsWith {
                    param($Value, $Comparison)
                    throw $this.TestFailure
                }
                $text
            }

            function Test-OtherFailure([scriptblock] $Action) {
                try {
                    & $Action
                    $false
                }
                catch {
                    -not (Test-UiElementUnavailable $_.Exception) -and
                        $_.Exception.ToString().Contains('not a UIA failure')
                }
            }

            $vanishedDescendant = New-FakeElement -Current ([pscustomobject]@{
                AutomationId = (New-FailingText $unavailable); IsOffscreen = $false
            })
            $descendantMatch = New-FakeElement -Current ([pscustomobject]@{
                AutomationId = 'ContainerDetails_match'; IsOffscreen = $false
            })
            $window = New-FakeRoot -Items @($vanishedDescendant, $descendantMatch)
            $descendantFound = [object]::ReferenceEquals(
                $descendantMatch, (Find-DescendantByIdPrefix $window 'ContainerDetails_'))
            $descendantOther = Test-OtherFailure {
                $invalid = New-FakeElement -Current ([pscustomobject]@{
                    AutomationId = (New-FailingText $other); IsOffscreen = $false
                })
                Find-DescendantByIdPrefix (New-FakeRoot -Items @($invalid)) 'ContainerDetails_'
            }

            $condition = [System.Windows.Automation.Condition]::TrueCondition
            $window = New-FakeRoot -Items @()
            $flyoutMatch = [pscustomobject]@{ Name = 'flyout match' }
            $flyoutPopup = New-FakeRoot -Items @() `
                -Current ([pscustomobject]@{ ProcessId = 42; NativeWindowHandle = 0 }) -First $flyoutMatch
            $flyoutFound = [object]::ReferenceEquals(
                $flyoutMatch,
                (Find-SessionFlyoutCondition $condition @(
                    (New-FakeRoot -Current ([pscustomobject]@{ ProcessId = 42; NativeWindowHandle = 0 }) `
                        -FindFailure $unavailable), $flyoutPopup)))
            $flyoutOther = Test-OtherFailure {
                $invalid = New-FakeRoot -Current ([pscustomobject]@{ ProcessId = 42; NativeWindowHandle = 0 }) `
                    -FindFailure $other
                Find-SessionFlyoutCondition $condition @($invalid)
            }

            $vanishedPickerItem = New-FakeElement -Current ([pscustomobject]@{
                Name = (New-FailingText $unavailable)
            })
            $pickerMatch = New-FakeElement -Current ([pscustomobject]@{ Name = 'PodWin session' })
            $window = New-FakeRoot -Items @($vanishedPickerItem, $pickerMatch)
            $pickerItemFound = [object]::ReferenceEquals(
                $pickerMatch, (Find-PodWinPickerItem @()))
            $pickerOther = Test-OtherFailure {
                $window = New-FakeRoot -Items @((New-FakeElement -Current ([pscustomobject]@{
                    Name = (New-FailingText $other)
                })))
                Find-PodWinPickerItem @()
            }
            $window = New-FakeRoot -Items @()
            $pickerPopup = New-FakeRoot -Items @($pickerMatch) `
                -Current ([pscustomobject]@{ ProcessId = 42; NativeWindowHandle = 0 })
            $pickerPopupFound = [object]::ReferenceEquals(
                $pickerMatch,
                (Find-PodWinPickerItem @(
                    (New-FakeRoot -Current ([pscustomobject]@{ ProcessId = 42; NativeWindowHandle = 0 }) `
                        -FindFailure $unavailable), $pickerPopup)))

            $tooltipText = 'Actions for image smoke:latest'
            function Get-PodWinToolTipText($ToolTip) {
                if ($ToolTip.TestFailure) { throw $ToolTip.TestFailure }
                $ToolTip.Current.Name
            }
            $tooltipMatch = New-FakeElement -Current ([pscustomobject]@{
                Name = $tooltipText; ProcessId = 42; NativeWindowHandle = 0
            })
            $window = New-FakeRoot -Items @()
            $tooltipFound = [object]::ReferenceEquals(
                $tooltipMatch,
                (Find-PodWinToolTip $tooltipText @(
                    (New-FakeElement -Current $null -Failure $unavailable), $tooltipMatch)))
            $tooltipOther = Test-OtherFailure {
                $window = New-FakeRoot -Items @()
                Find-PodWinToolTip $tooltipText @(
                    (New-FakeElement -Current ([pscustomobject]@{
                        Name = $tooltipText; ProcessId = 42; NativeWindowHandle = 0
                    }) -Failure $other))
            }

            function By-Id([string] $Id) {
                if ($Id -eq 'ContainerDetailsTabs') { $script:tabs }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function Test-VisibleBounds($Element, $Bounds) {
                if ($Element.TestFailure) { throw $Element.TestFailure }
                $true
            }
            function Assert-VisibleBounds { }
            function Show-Element { }
            function Wait-ForStableBounds([scriptblock] $Find, [string] $Description) {
                $element = & $Find
                if ($element -and (Test-VisibleBounds $element $null)) { $element }
            }

            $script:invokeCount = 0
            $script:tabs = New-FakeElement -Current ([pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 10)
            })
            $pattern = [pscustomobject]@{}
            $pattern | Add-Member ScriptMethod Invoke { $script:invokeCount++ }
            $buttonMatch = New-FakeElement -Current ([pscustomobject]@{
                ControlType = [System.Windows.Automation.ControlType]::Button
                IsEnabled = $true
                BoundingRectangle = [System.Windows.Rect]::new(10, 20, 20, 20)
            })
            $buttonMatch | Add-Member NoteProperty TestPattern $pattern
            $buttonMatch | Add-Member ScriptMethod GetCurrentPattern {
                param($PatternType)
                $this.TestPattern
            }
            $window = New-FakeRoot `
                -Items @((New-FakeElement -Current $buttonMatch.Current -Failure $unavailable), $buttonMatch) `
                -Current ([pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 100)
            })
            Invoke-Button 'CloseButton' -DialogFooter
            $buttonInvokeCount = $script:invokeCount
            $buttonOther = Test-OtherFailure {
                $window = New-FakeRoot `
                    -Items @((New-FakeElement -Current $buttonMatch.Current -Failure $other), $buttonMatch) `
                    -Current ([pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 100)
                })
                Invoke-Button 'CloseButton' -DialogFooter
            }

            [pscustomobject]@{
                DescendantFound = $descendantFound
                DescendantOther = $descendantOther
                FlyoutFound = $flyoutFound
                FlyoutOther = $flyoutOther
                PickerItemFound = $pickerItemFound
                PickerPopupFound = $pickerPopupFound
                PickerOther = $pickerOther
                TooltipFound = $tooltipFound
                TooltipOther = $tooltipOther
                ButtonInvokes = $buttonInvokeCount
                ButtonOther = $buttonOther
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"UIA enumeration contract failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        foreach (var name in new[]
                 {
                     "DescendantFound", "DescendantOther", "FlyoutFound", "FlyoutOther",
                     "PickerItemFound", "PickerPopupFound", "PickerOther", "TooltipFound",
                     "TooltipOther", "ButtonOther"
                 })
        {
            Assert.True(document.RootElement.GetProperty(name).GetBoolean(), name);
        }
        Assert.Equal(1, document.RootElement.GetProperty("ButtonInvokes").GetInt32());

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        foreach (var function in new[]
                 {
                     "Find-DescendantByIdPrefix(", "Find-SessionFlyoutCondition(",
                     "Find-PodWinPickerItem(", "Find-PodWinToolTip(", "Invoke-Button("
                 })
        {
            Assert.Contains("Test-UiElementUnavailable $_.Exception",
                FunctionBody(source, $"function {function}"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task WaitInViewportRejectsBoundsOutsideTheViewportChain()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-InViewport", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 0.7
            function Assert-Running { }
            $viewport = [System.Windows.Rect]::new(100, 100, 400, 300)
            $bounds = [System.Windows.Rect]::new(500, 100, 100, 50)
            $current = [pscustomobject]@{
                IsOffscreen = $false
                IsKeyboardFocusable = $false
                BoundingRectangle = $bounds
            }
            $element = [pscustomobject]@{ Current = $current }
            $element | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
            $element | Add-Member -MemberType ScriptMethod -Name SetFocus -Value { }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{ Element = $Element; Rect = $viewport; Viewers = @() }
            }
            try {
                Wait-InViewport { $element } 'outside test' -PreserveFocus
            }
            catch {
                Write-Output "Caught=$($_.Exception.Message)"
            }
            """);

        Assert.True(run.ExitCode == 0, $"Wait-InViewport outside-bound test failed: {run.Output}\n{run.Error}");
        Assert.Contains("Caught=outside test must settle with positive, on-screen bounds wholly inside its viewport.",
            run.Output, StringComparison.Ordinal);
        Assert.Contains("ViewportWaitFailed", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WaitInViewportAcceptsFullyContainedBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-InViewport", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 2
            function Assert-Running { }
            $viewport = [System.Windows.Rect]::new(100, 100, 400, 300)
            $bounds = [System.Windows.Rect]::new(150, 150, 100, 50)
            $current = [pscustomobject]@{
                IsOffscreen = $false
                IsKeyboardFocusable = $false
                BoundingRectangle = $bounds
            }
            $element = [pscustomobject]@{ Current = $current }
            $element | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
            $element | Add-Member -MemberType ScriptMethod -Name SetFocus -Value { }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{ Element = $Element; Rect = $viewport; Viewers = @() }
            }
            try {
                Wait-InViewport { $element } 'contained test' -PreserveFocus | Out-Null
            }
            catch {
                throw "Contained bounds unexpectedly failed: $($_.Exception.Message)"
            }
            """);

        Assert.True(run.ExitCode == 0, $"Wait-InViewport contained-bound test failed: {run.Output}\n{run.Error}");
    }

    [Fact]
    public async Task ViewportWalkRetriesUiElementLossOnceAndReportsExhaustion()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            $direct = [System.Windows.Automation.ElementNotAvailableException]::new()
            $wrapped = [System.Management.Automation.MethodInvocationException]::new('wrapped UIA call', $direct)
            [pscustomobject]@{
                Direct = Test-UiElementUnavailable $direct
                Wrapped = Test-UiElementUnavailable $wrapped
                Other = Test-UiElementUnavailable ([InvalidOperationException]::new('other'))
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"UI-change classifier failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Direct").GetBoolean());
        Assert.True(document.RootElement.GetProperty("Wrapped").GetBoolean());
        Assert.False(document.RootElement.GetProperty("Other").GetBoolean());

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var classifier = FunctionBody(source, "function Test-UiElementUnavailable(");
        Assert.Contains("[System.Windows.Automation.ElementNotAvailableException]", classifier,
            StringComparison.Ordinal);
        Assert.Contains("$current = $current.InnerException", classifier, StringComparison.Ordinal);

        var listItems = FunctionBody(source, "function Get-ListItems(");
        Assert.Contains("catch {", listItems, StringComparison.Ordinal);
        Assert.Contains("Test-UiElementUnavailable $_.Exception", listItems,
            StringComparison.Ordinal);
        Assert.Contains("if ([DateTime]::UtcNow -ge $deadline) { throw }", listItems,
            StringComparison.Ordinal);

        var chain = FunctionBody(source, "function Get-ViewportChain(");
        var loop = chain.IndexOf("for ($attempt = 1; $attempt -le 2; $attempt++)",
            StringComparison.Ordinal);
        Assert.True(loop >= 0, "the viewport walk must allow one retry after the first UI tree walk");
        var walk = chain.IndexOf("$parent = $walker.GetParent($parent)", loop, StringComparison.Ordinal);
        var unavailable = chain.IndexOf(
            "if (-not (Test-UiElementUnavailable $_.Exception)) { throw }", walk,
            StringComparison.Ordinal);
        var exhausted = chain.IndexOf("if ($attempt -eq 2)", unavailable, StringComparison.Ordinal);
        var diagnostic = chain.IndexOf(
            "ViewportWalkFailed; Label=$diagnosticLabel; Phase=$diagnosticPhase", exhausted,
            StringComparison.Ordinal);
        var retryNote = chain.IndexOf(
            "NOTE: ViewportWalkRetry; Label=$retryLabel; Phase=$retryPhase", unavailable,
            StringComparison.Ordinal);
        var retry = chain.IndexOf("if ($Reacquire)", diagnostic, StringComparison.Ordinal);
        Assert.True(walk > loop && unavailable > walk && exhausted > unavailable &&
            retryNote > exhausted && diagnostic > exhausted && retry > diagnostic,
            "the viewport walk must log its retry, retry the complete chain once, then sanitize and report exhaustion");
        Assert.Contains("$retryLabel = ([string] $Label) -replace '[\\r\\n;]', ' '",
            chain, StringComparison.Ordinal);
        Assert.Contains("$retryPhase = ([string] $script:phase) -replace '[\\r\\n;]', ' '",
            chain, StringComparison.Ordinal);
        Assert.Contains("$replacement = & $Reacquire", chain, StringComparison.Ordinal);
        Assert.Contains("$diagnosticLabel = ([string] $Label) -replace '[\\r\\n;]', ' '",
            chain, StringComparison.Ordinal);
        Assert.Contains("$diagnosticPhase = ([string] $script:phase) -replace '[\\r\\n;]', ' '",
            chain, StringComparison.Ordinal);
        var wait = FunctionBody(source, "function Wait-InViewport(");
        Assert.Contains("Get-ViewportChain $element { & $Find } $Description",
            wait, StringComparison.Ordinal);
        Assert.Contains("$element = $chain.Element", wait, StringComparison.Ordinal);
    }

    [Fact]
    public void RefreshRetentionWaitsForTheInventoryListBeforeReadingItsPattern()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-RefreshRetention(");
        var wait = body.IndexOf(
            "$list = Wait-ForUi { By-Id $ListId } \"$ListId inventory list before refresh retention\"",
            StringComparison.Ordinal);
        var pattern = body.IndexOf(
            "$scroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)",
            StringComparison.Ordinal);
        var refreshFinished = body.IndexOf(
            "$null = Wait-ForUi { $element = & $FindRefresh; $element -and $element.Current.IsEnabled }",
            StringComparison.Ordinal);
        var stableAfterRefresh = body.IndexOf(
            "$actual = Wait-ForStableOffset $ListId", refreshFinished, StringComparison.Ordinal);
        var retainedRow = body.IndexOf(
            "$retainedState = Wait-ForUi {", stableAfterRefresh, StringComparison.Ordinal);
        var realize = body.IndexOf(
            "if (-not $retainedRow) { return }", retainedRow, StringComparison.Ordinal);
        var compare = body.IndexOf(
            "$sameOffset = $null -ne $offsetDelta -and $offsetDelta -le 1.0", realize,
            StringComparison.Ordinal);
        Assert.True(wait >= 0 && pattern > wait,
            "refresh retention must reacquire the inventory list before reading its ScrollPattern");
        Assert.True(refreshFinished > pattern && stableAfterRefresh > refreshFinished &&
            retainedRow > stableAfterRefresh && realize > retainedRow && compare > realize,
            "refresh retention must finish, settle the actual offset, realize the retained row, then compare");
        Assert.DoesNotContain("$list = By-Id $ListId", body, StringComparison.Ordinal);
        Assert.DoesNotContain("$offset = Get-InventoryOffset $title.Current.ItemStatus $ListId",
            body, StringComparison.Ordinal);
        Assert.Contains("RefreshRetentionSettleFailed; Label=$diagnosticLabel; Phase=$diagnosticPhase",
            body, StringComparison.Ordinal);
        Assert.Contains("$diagnosticLabel = ([string] $Label) -replace '[\\r\\n;]', ' '",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StableScrollOffsetAcceptsZeroWithoutWaitingForTheExpectedOffset()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForUi", "Wait-ForStableOffset"],
            """
            $TimeoutSeconds = 1
            function Assert-Running { }
            function By-Id([string] $Id) {
                [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus = 'NativeSmoke' } }
            }
            function Get-InventoryOffset([string] $Status, [string] $ListId) { 0 }

            $offset = Wait-ForStableOffset 'ContainerInventory'
            [pscustomobject]@{ Offset = $offset } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Stable zero offset failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(0, document.RootElement.GetProperty("Offset").GetInt32());

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        var stable = FunctionBody(source, "function Wait-ForStableOffset(");
        Assert.Contains(
            "if ($stable) { [pscustomobject]@{ Offset = $offset } }", stable,
            StringComparison.Ordinal);
        Assert.Contains("$stableState.Offset", stable, StringComparison.Ordinal);
        Assert.DoesNotContain("$expected", stable, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FocusFailureDiagnosticsOnlyExposePodWinProcessDetails()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable", "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails"],
            """
            Add-Type -AssemblyName UIAutomationClient
            $process = [pscustomobject]@{ Id = 42 }
            function Test-PodWinOwnedElement($Element) {
                $Element.Current.ProcessId -eq $process.Id
            }
            function Get-Process {
                [CmdletBinding()]
                param([int] $Id)
                if ($Id -eq 7) {
                    [pscustomobject]@{
                        ProcessName = 'HostedShell'
                        MainWindowTitle = 'Hosted window'
                    }
                }
                elseif ($Id -eq 9) {
                    throw [System.UnauthorizedAccessException]::new('Denied')
                }
            }
            $owned = [pscustomobject]@{
                Current = [pscustomobject]@{
                    ProcessId = 42; AutomationId = 'OwnedId'; ClassName = 'Button'; Name = 'PodWin control'
                    ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Button' }
                }
            }
            $other = [pscustomobject]@{
                Current = [pscustomobject]@{
                    ProcessId = 7; AutomationId = 'SecretId'; ClassName = 'SecretClass'; Name = 'Private document'
                    ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Secret' }
                }
            }
            $otherExited = [pscustomobject]@{
                Current = [pscustomobject]@{
                    ProcessId = 8; AutomationId = 'ExitedSecret'; ClassName = 'SecretClass'; Name = 'Exited document'
                    ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Secret' }
                }
            }
            $otherDenied = [pscustomobject]@{
                Current = [pscustomobject]@{
                    ProcessId = 9; AutomationId = 'DeniedSecret'; ClassName = 'SecretClass'; Name = 'Denied document'
                    ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Secret' }
                }
            }
            [pscustomobject]@{
                Owned = Format-FocusedElementFailureDetails $owned
                OwnedWithControlType = Format-FocusedElementFailureDetails $owned -IncludeControlType
                Other = Format-FocusedElementFailureDetails $other
                OtherWithControlType = Format-FocusedElementFailureDetails $other -IncludeControlType
                OtherExited = Format-FocusedElementFailureDetails $otherExited
                OtherDenied = Format-FocusedElementFailureDetails $otherDenied
                Missing = Format-FocusedElementFailureDetails $null
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Focused-element diagnostics failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("Id=OwnedId; Class=Button; Name=PodWin control",
            document.RootElement.GetProperty("Owned").GetString());
        Assert.Equal("Id=OwnedId; Class=Button; ControlType=ControlType.Button; Name=PodWin control",
            document.RootElement.GetProperty("OwnedWithControlType").GetString());
        Assert.Equal("Process=other; OtherProcess=HostedShell; OtherPid=7; OtherTitle=Hosted window",
            document.RootElement.GetProperty("Other").GetString());
        Assert.Equal("Process=other; OtherProcess=HostedShell; OtherPid=7; OtherTitle=Hosted window",
            document.RootElement.GetProperty("OtherWithControlType").GetString());
        Assert.Equal("Process=other; OtherProcess=unknown; OtherPid=8; OtherTitle=none",
            document.RootElement.GetProperty("OtherExited").GetString());
        Assert.Equal("Process=other; OtherProcess=unknown; OtherPid=9; OtherTitle=none",
            document.RootElement.GetProperty("OtherDenied").GetString());
        Assert.Equal("Process=missing", document.RootElement.GetProperty("Missing").GetString());
        Assert.DoesNotContain("SecretId", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretClass", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ControlType.Secret", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Private document", run.Output, StringComparison.Ordinal);

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains("Format-FocusedElementFailureDetails $actual",
            FunctionBody(source, "function Assert-FocusedId("), StringComparison.Ordinal);
        Assert.Contains("Format-FocusedElementFailureDetails $focused",
            FunctionBody(source, "function Assert-InfoFlyoutKeyboard("), StringComparison.Ordinal);
        Assert.Contains("Format-FocusedElementFailureDetails $settled",
            FunctionBody(source, "function Assert-DialogGeometryJourney {"), StringComparison.Ordinal);
        Assert.Contains("Format-FocusedElementFailureDetails $focused -IncludeControlType",
            FunctionBody(source, "function Assert-RefreshRetention("), StringComparison.Ordinal);
        Assert.Contains("Format-FocusedElementFailureDetails $focused",
            FunctionBody(source, "function Assert-ConsentFocusRestored("), StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(
            FunctionBody(source, "function Assert-ConsentBoundsSettled("),
            @"Format-FocusedElementFailureDetails \$\w+", RegexOptions.CultureInvariant));
    }

    [Fact]
    public async Task FocusedElementDetailsPrintedByHarnessDoNotLeakForeignElements()
    {
        var run = await RunFocusedElementDiagnosticAuditAsync();

        Assert.True(run.ExitCode == 0, $"Focused-element audit failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var findings = document.RootElement.EnumerateArray()
            .Select(element => element.GetString())
            .ToArray();
        Assert.Empty(findings);
    }

    [Theory]
    [InlineData(1.0, 900, 640, 1920, 1080, 1280, 1000, true)]
    [InlineData(1.5, 1350, 960, 3840, 2160, 1920, 1500, true)]
    [InlineData(1.75, 1575, 1120, 3840, 2160, 2240, 1750, true)]
    [InlineData(2.0, 1800, 1280, 3840, 2160, 2560, 2000, true)]
    [InlineData(1.0, 900, 640, 1000, 700, 1000, 700, true)]
    public async Task DialogGeometryResizeTargetUsesEffectivePixelsAndClampsToTheWorkArea(
        double scale, int windowWidth, int windowHeight, int workWidth, int workHeight,
        int expectedWidth, int expectedHeight, bool expectedCanExpand)
    {
        var scaleText = scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var body = $$"""
            $window = [pscustomobject]@{
                Left = 40; Top = 60; Width = {{windowWidth}}; Height = {{windowHeight}}
                Right = 40 + {{windowWidth}}; Bottom = 60 + {{windowHeight}}
            }
            $monitor = [pscustomobject]@{
                Left = -1920; Top = 24
                Right = -1920 + {{workWidth}}; Bottom = 24 + {{workHeight}}
            }
            Get-DialogGeometryResizeTarget $window $monitor {{scaleText}} | ConvertTo-Json -Compress
            """;
        var run = await RunExtractedHarnessFunctionsAsync(["Get-DialogGeometryResizeTarget"], body);

        Assert.True(run.ExitCode == 0, $"Dialog resize target failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(expectedWidth, document.RootElement.GetProperty("Width").GetInt32());
        Assert.Equal(expectedHeight, document.RootElement.GetProperty("Height").GetInt32());
        Assert.Equal(expectedCanExpand, document.RootElement.GetProperty("CanExpand").GetBoolean());
        Assert.Equal(-1920, document.RootElement.GetProperty("Left").GetInt32());
        Assert.Equal(24, document.RootElement.GetProperty("Top").GetInt32());
    }

    [Fact]
    public async Task DialogGeometryResizeTargetRequiresBothDimensionsToGrow()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-DialogGeometryResizeTarget"],
            """
            $window = [pscustomobject]@{
                Left = 0; Top = 0; Width = 1575; Height = 1120; Right = 1575; Bottom = 1120
            }
            $monitor = [pscustomobject]@{ Left = 0; Top = 0; Right = 1700; Bottom = 1120 }
            Get-DialogGeometryResizeTarget $window $monitor 1.75 | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Dialog resize target failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(1700, document.RootElement.GetProperty("Width").GetInt32());
        Assert.Equal(1120, document.RootElement.GetProperty("Height").GetInt32());
        Assert.False(document.RootElement.GetProperty("CanExpand").GetBoolean());
    }

    [Fact]
    public void SessionFlyoutCapabilityIsRepeatedAndCapturedInLightForBothSessionOwners()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var light = FunctionBody(source, "function Assert-SessionFlyoutCapabilityInLight(");
        Assert.Contains("Set-DialogAppearance 'Light'", light, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionFlyoutCapability $Badge $Capability $Guidance", light,
            StringComparison.Ordinal);
        Assert.Contains(
            "Save-HoverTooltipScreenshot $ScreenshotName ($flyout.Current.BoundingRectangle)",
            light, StringComparison.Ordinal);
        Assert.Contains("Test-Path -LiteralPath $screenshot -PathType Leaf", light, StringComparison.Ordinal);
        Assert.DoesNotContain("Save-DetailsScreenshot $ScreenshotName", light, StringComparison.Ordinal);
        Assert.Contains("finally", light, StringComparison.Ordinal);
        Assert.Contains("Set-DialogAppearance $priorAppearance", light, StringComparison.Ordinal);
        Assert.Contains("screen capture was not requested", light, StringComparison.Ordinal);
        Assert.Contains("open flyout screen capture was saved", light, StringComparison.Ordinal);

        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains("Assert-SessionFlyoutCapabilityInLight", owned, StringComparison.Ordinal);
        Assert.Contains("session-flyout-capability-owned-light", owned, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Count(source, @"Assert-SessionFlyoutCapabilityInLight `"));
        Assert.Contains("session-flyout-capability-light", source, StringComparison.Ordinal);
        var switched = FunctionBody(source, "function Assert-SessionSwitchAcceptAndCancel {");
        Assert.Contains("session-flyout-switched-podwin-light", switched, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessAssertsContainmentAndThemeForFakeOnlyDialogs()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains("if ($DialogGeometry -and $Maximize) { throw", source,
            StringComparison.Ordinal);
        Assert.DoesNotMatch(@"if \(\$DialogGeometry\) \{ \$startInfo\.Arguments", source);
        Assert.Contains(
            "if ($MinimumSize -or $DialogGeometry -or $PseudoLocale -or $LongSessionName -or $UnknownArchitecture) { Set-MinimumWindow }",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($DialogGeometry) {\n        $phase = 'dialog geometry and theme'\n" +
            "        Assert-DialogGeometryJourney\n        return\n    }", source, StringComparison.Ordinal);

        var geometry = FunctionBody(source, "function Assert-DialogGeometry(");
        Assert.Contains("Assert-DialogCentered $Label $Theme 'Open' $parts", geometry,
            StringComparison.Ordinal);
        Assert.Contains("dialog root inside the window", geometry, StringComparison.Ordinal);
        Assert.Contains("measured elements outside scrolling body", geometry, StringComparison.Ordinal);
        Assert.DoesNotContain("measured dialog content", geometry, StringComparison.Ordinal);
        Assert.Contains("is wider than the dialog content span", geometry, StringComparison.Ordinal);
        Assert.Contains("$Buttons", geometry, StringComparison.Ordinal);
        Assert.Contains("Assert-ControlReachability $Label \"$Theme dialog\" $parts.Root", geometry,
            StringComparison.Ordinal);
        Assert.Contains("Get-DialogViewportActualHeight $hostStatus", geometry,
            StringComparison.Ordinal);
        Assert.Contains("elseif (-not $measuredDetail)", geometry, StringComparison.Ordinal);
        Assert.Contains("$measuredDetail = $Label -match", geometry, StringComparison.Ordinal);
        Assert.Contains("Pinned=(True|False).*HostActual=", geometry, StringComparison.Ordinal);
        Assert.Contains("$actualHeight -gt $client.Height + $dialogTolerance", geometry,
            StringComparison.Ordinal);
        Assert.Contains("$element = Wait-ForUi { By-Id $id }", geometry,
            StringComparison.Ordinal);
        Assert.Contains("content scroll viewport is wider than the dialog layer", geometry,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$surface = $hostRect", geometry, StringComparison.Ordinal);
        Assert.DoesNotContain("$parts.Host.Current.BoundingRectangle.Height -gt", geometry,
            StringComparison.Ordinal);
        Assert.DoesNotContain("if (Test-RectInside $b $client)", geometry,
            StringComparison.Ordinal);
        Assert.Contains("$outsideScrollingLeaves.Union($b)", geometry, StringComparison.Ordinal);
        Assert.Contains("Get-DialogBodyViewport $element $parts", geometry,
            StringComparison.Ordinal);
        Assert.Contains("if ($viewportInfo.IsScrollingBody)", geometry,
            StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport { By-Id $id }", geometry,
            StringComparison.Ordinal);
        Assert.Contains("-PreserveFocus", geometry, StringComparison.Ordinal);
        Assert.Contains("Assert-DialogElementInside", geometry, StringComparison.Ordinal);
        Assert.DoesNotContain("$leaves.Union($b)", geometry, StringComparison.Ordinal);
        var bodyViewport = FunctionBody(source, "function Get-DialogBodyViewport(");
        Assert.Contains(
            "$isScrolling = $scroll.Current.HorizontallyScrollable -or $scroll.Current.VerticallyScrollable",
            bodyViewport,
            StringComparison.Ordinal);
        var individual = FunctionBody(source, "function Assert-DialogElementInside(");
        Assert.Contains("DialogElementContainmentFailed;", individual,
            StringComparison.Ordinal);
        Assert.Contains("$safeId = ([string] $Id) -replace '[\\r\\n;]', ' '", individual,
            StringComparison.Ordinal);

        var center = FunctionBody(source, "function Assert-DialogCentered(");
        Assert.Contains("Get-DialogCardRect $Parts", center, StringComparison.Ordinal);
        Assert.Contains("$clientRect = $Parts.Root.Current.BoundingRectangle", center,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$window.Current.BoundingRectangle", center,
            StringComparison.Ordinal);
        Assert.Contains("$horizontalDelta", center, StringComparison.Ordinal);
        Assert.Contains("$verticalDelta", center, StringComparison.Ordinal);
        Assert.Contains("[Math]::Ceiling(2.0 * $card.Scale)", center, StringComparison.Ordinal);
        Assert.Contains("dialog card center versus client", center, StringComparison.Ordinal);
        Assert.Contains("DialogCenterFailed;", center, StringComparison.Ordinal);
        var parts = FunctionBody(source, "function Get-DialogParts {");
        Assert.Contains("AutomationIdProperty, 'CloseButton'", parts, StringComparison.Ordinal);
        Assert.Contains("Close = $closeElement", parts, StringComparison.Ordinal);
        Assert.Contains("-IncludeOffscreen", source, StringComparison.Ordinal);

        var theme = FunctionBody(source, "function Measure-DialogBackground(");
        Assert.Contains("$scale = (Get-NativeScale).Rasterization", theme,
            StringComparison.Ordinal);
        Assert.Contains("PrintWindow", source, StringComparison.Ordinal);
        Assert.Contains("-not ($mean -ge 0.80)", theme, StringComparison.Ordinal);
        Assert.Contains("-not ($mean -le 0.30)", theme, StringComparison.Ordinal);

        var close = FunctionBody(source, "function Close-Dialog(");
        Assert.Contains("Assert-FocusedId $OpenerId", close, StringComparison.Ordinal);

        var invoke = FunctionBody(source, "function Invoke-Button(");
        Assert.Contains("$button = Wait-InViewport {", invoke, StringComparison.Ordinal);
        Assert.Contains("HyperlinkButton", invoke, StringComparison.Ordinal);
        Assert.Contains(
            "$button.Current.ControlType -eq [System.Windows.Automation.ControlType]::Hyperlink",
            invoke, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        journey = journey[..journey.IndexOf("\ntry {", StringComparison.Ordinal)];
        foreach (var dialog in new[] { "Command palette", "User guide", "Connection consent", "Container details", "View logs" })
        {
            Assert.Contains($"'{dialog}'", journey, StringComparison.Ordinal);
        }

        Assert.Contains("foreach ($theme in @('Light', 'Dark'))", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls", journey, StringComparison.Ordinal);
        Assert.Contains("'Image details'", journey, StringComparison.Ordinal);
        Assert.Contains("'ImageDetailsTabs'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-DialogGeometry \"Image details/Overview\" $theme", journey, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImageDetailsConfigurationValue_Command'", journey, StringComparison.Ordinal);
        Assert.Contains(
            "Wait-ImageDetailsEnvironmentValue 'PATH=<redacted>'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ImageDetailsReveal'", journey, StringComparison.Ordinal);
        Assert.Contains("Environment values revealed for this image", journey, StringComparison.Ordinal);
        Assert.Contains("the visible image values-revealed label and state", journey, StringComparison.Ordinal);
        Assert.Contains("By-Name 'Values revealed'", journey, StringComparison.Ordinal);
        Assert.Contains(
            "PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/opt/podwin/tools:/home/smoke/.local/bin",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $masked $list.Current.BoundingRectangle",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$list = Wait-ForUi {\n                $element = By-Id $listId",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $revealed $list.Current.BoundingRectangle",
            journey, StringComparison.Ordinal);
        Assert.Contains("$revealedHeight -le $maskedHeight", journey, StringComparison.Ordinal);
        Assert.Contains("Image details environment values fit ImageDetailsEnvironmentList at window",
            journey, StringComparison.Ordinal);
        Assert.Contains("$imageWindow.Width, $imageWindow.Height", journey, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImageDetailsLayerCopy_1'", journey, StringComparison.Ordinal);
        Assert.Contains(
            "} 'the accessible inline image layer Copy button'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Copy layer 1 digest", journey, StringComparison.Ordinal);
        var maximizedImage = FunctionBody(
            source, "function Assert-MaximizedImageDetailsEnvironmentAndLayers {");
        Assert.Contains("By-Id 'ImageDetailsEnvironmentList'", maximizedImage,
            StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImageDetailsEnvironmentValue'", maximizedImage,
            StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ImageDetailsReveal'", maximizedImage,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $masked $list.Current.BoundingRectangle",
            maximizedImage, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $revealed $list.Current.BoundingRectangle",
            maximizedImage, StringComparison.Ordinal);
        Assert.Contains("$revealedHeight -le $maskedHeight", maximizedImage,
            StringComparison.Ordinal);
        Assert.Contains("Image details environment values fit ImageDetailsEnvironmentList",
            maximizedImage, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImageDetailsLayerCopy_1'", maximizedImage,
            StringComparison.Ordinal);
        Assert.Contains(
            "the maximized accessible inline image layer Copy button",
            maximizedImage, StringComparison.Ordinal);
        Assert.Contains(
            "if ($Maximize) { Assert-MaximizedImageDetailsEnvironmentAndLayers }",
            source, StringComparison.Ordinal);
        Assert.Contains("UserGuideInitialFocusFailed;", journey, StringComparison.Ordinal);
        Assert.Equal(2, journey.Split("Write-UserGuideInitialFocusFailure", StringSplitOptions.None).Length - 1);
        Assert.Contains("$focused.Current.ClassName -eq 'ListViewItem'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("$focused.Current.ClassName -eq 'ListView'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Id=$($focusAtLoad.Current.AutomationId)", journey, StringComparison.Ordinal);
        Assert.Contains("$stableState = try", journey, StringComparison.Ordinal);
        Assert.Contains("Focused = $currentItem.Current.HasKeyboardFocus", journey, StringComparison.Ordinal);
        Assert.Contains("Selected = $selection.Current.IsSelected", journey, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "[System.Windows.Automation.Automation]::Compare($firstItem, $settled)",
            journey, StringComparison.Ordinal);

        var focusDetails = FunctionBody(source, "function Format-FocusedElementFailureDetails(");
        Assert.Contains("if (Test-PodWinOwnedElement $Focused)", focusDetails, StringComparison.Ordinal);
        Assert.Contains("Id=$focusedId; Class=$focusedClass; Name=$focusedName", focusDetails,
            StringComparison.Ordinal);
        Assert.Contains("Process=other", focusDetails, StringComparison.Ordinal);
        Assert.Contains("Process=missing", focusDetails, StringComparison.Ordinal);
        Assert.Contains("catch [System.Windows.Automation.ElementNotAvailableException]", focusDetails,
            StringComparison.Ordinal);
        var guideFocusFailure = FunctionBody(source, "function Write-UserGuideInitialFocusFailure(");
        Assert.Contains("Format-FocusedElementFailureDetails $Focused", guideFocusFailure,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeGeometryAssertionsUseTheMirroredLeadingEdgeInRightToLeft()
    {
        var source = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");

        var consent = FunctionBody(source, "function Assert-ConsentLayout(");
        Assert.Contains("if ($RightToLeft)", consent, StringComparison.Ordinal);
        Assert.Contains("$labelRect.Left -lt $valueRect.Right - $dialogTolerance", consent,
            StringComparison.Ordinal);
        Assert.Contains("$labelRect.Left - $valueRect.Right", consent, StringComparison.Ordinal);
        Assert.Contains("$labelRect.Right -gt $valueRect.Left + $dialogTolerance", consent,
            StringComparison.Ordinal);
        Assert.Contains("$valueRect.Left - $labelRect.Right", consent, StringComparison.Ordinal);

        var inventory = FunctionBody(source, "function Get-InventoryHeaderEdgeDeltas(");
        Assert.Contains("$leadingDelta = if ($RightToLeft)", inventory, StringComparison.Ordinal);
        Assert.Contains("$HeaderBounds.Right - $CellBounds.Right", inventory,
            StringComparison.Ordinal);
        Assert.Contains("$HeaderBounds.Left - $CellBounds.Left", inventory,
            StringComparison.Ordinal);
        Assert.Contains("$trailingDelta = if ($RightToLeft)", inventory,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($leadingDelta -gt 2 -or $trailingDelta -gt 2)",
            FunctionBody(source, "function Assert-InventoryHeaderColumnsAligned("),
            StringComparison.Ordinal);

        var networks = FunctionBody(source, "function Assert-NetworkColumnAlignment(");
        Assert.Contains("$delta = if ($RightToLeft)", networks, StringComparison.Ordinal);
        Assert.Contains(
            "$header.Current.BoundingRectangle.Right - $cell.Current.BoundingRectangle.Right",
            networks, StringComparison.Ordinal);
        Assert.Contains(
            "$header.Current.BoundingRectangle.Left - $cell.Current.BoundingRectangle.Left",
            networks, StringComparison.Ordinal);

        var sandboxes = FunctionBody(source, "function Assert-AgentSandboxesJourney {");
        Assert.Contains("$buttonGap = if ($RightToLeft)", sandboxes, StringComparison.Ordinal);
        Assert.Contains("$idBounds.Left - $buttonBounds.Right", sandboxes,
            StringComparison.Ordinal);
        Assert.Contains("$buttonBounds.Left - $idBounds.Right", sandboxes,
            StringComparison.Ordinal);

        var card = FunctionBody(source, "function Get-DialogCardRect(");
        Assert.Contains("$client.Left + $left * $scale", card, StringComparison.Ordinal);
        Assert.DoesNotContain("$client.Right - $left * $scale", card,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InventoryHeaderEdgeDeltasDetectEachPhysicalEdgeInBothDirections()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-InventoryHeaderEdgeDeltas"],
            """
            Add-Type -AssemblyName WindowsBase
            $header = [System.Windows.Rect]::new(100, 100, 400, 50)
            $leftOnly = [System.Windows.Rect]::new(104, 100, 396, 50)
            $rightOnly = [System.Windows.Rect]::new(100, 100, 404, 50)
            $RightToLeft = $false
            $ltrLeft = Get-InventoryHeaderEdgeDeltas $header $leftOnly
            $ltrRight = Get-InventoryHeaderEdgeDeltas $header $rightOnly
            $RightToLeft = $true
            $rtlLeft = Get-InventoryHeaderEdgeDeltas $header $leftOnly
            $rtlRight = Get-InventoryHeaderEdgeDeltas $header $rightOnly
            @(
                [pscustomobject]@{ Name = 'ltr-left'; Leading = $ltrLeft.Leading; Trailing = $ltrLeft.Trailing }
                [pscustomobject]@{ Name = 'ltr-right'; Leading = $ltrRight.Leading; Trailing = $ltrRight.Trailing }
                [pscustomobject]@{ Name = 'rtl-left'; Leading = $rtlLeft.Leading; Trailing = $rtlLeft.Trailing }
                [pscustomobject]@{ Name = 'rtl-right'; Leading = $rtlRight.Leading; Trailing = $rtlRight.Trailing }
            ) | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Inventory edge probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(
            run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last());
        var cases = document.RootElement.EnumerateArray()
            .ToDictionary(element => element.GetProperty("Name").GetString()!,
                element => (
                    element.GetProperty("Leading").GetDouble(),
                    element.GetProperty("Trailing").GetDouble()));
        Assert.Equal((4.0, 0.0), cases["ltr-left"]);
        Assert.Equal((0.0, 4.0), cases["ltr-right"]);
        Assert.Equal((0.0, 4.0), cases["rtl-left"]);
        Assert.Equal((4.0, 0.0), cases["rtl-right"]);
    }

    [Fact]
    public async Task DialogGeometryCenterAssertionRejectsVerticalShift()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-DialogCardRect", "Assert-DialogCentered"],
            """
            Add-Type -AssemblyName WindowsBase
            $RightToLeft = $false
            $centered = [pscustomobject]@{
                Root = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(100, 100, 900, 640)
                    }
                }
                Close = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ItemStatus = 'DialogCardLeft=100;DialogCardTop=40;DialogCardWidth=700;DialogCardHeight=560;RasterizationScale=1'
                    }
                }
            }
            Assert-DialogCentered 'Container details' 'Light' 'Minimum' $centered
            $mirrored = [pscustomobject]@{
                Root = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(100, 100, 900, 640)
                    }
                }
                Close = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ItemStatus = 'DialogCardLeft=125;DialogCardTop=40;DialogCardWidth=650;DialogCardHeight=560;RasterizationScale=1'
                    }
                }
            }
            $RightToLeft = $true
            Assert-DialogCentered 'Container details' 'Light' 'Minimum (RTL)' $mirrored
            $RightToLeft = $false
            $shifted = [pscustomobject]@{
                Root = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(100, 100, 900, 640)
                    }
                }
                Close = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ItemStatus = 'DialogCardLeft=100;DialogCardTop=24;DialogCardWidth=700;DialogCardHeight=560;RasterizationScale=1'
                    }
                }
            }
            $rejected = $false
            try { Assert-DialogCentered 'Container details' 'Light' 'Expanded' $shifted }
            catch { $rejected = $true }
            [pscustomobject]@{ Rejected = $rejected } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Dialog center probe failed: {run.Output}\n{run.Error}");
        string json = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last();
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.GetProperty("Rejected").GetBoolean());
    }

    [Fact]
    public async Task DialogGeometryIndividualContainmentRejectsAClippedBodyElement()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-RectMargins", "Test-RectInsideTolerance", "Assert-DialogElementInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $client = [System.Windows.Rect]::new(0, 0, 900, 640)
            $body = [System.Windows.Rect]::new(100, 100, 500, 300)
            $viewport = [pscustomobject]@{
                IsBody = $true
                BodyViewer = [pscustomobject]@{
                    Current = [pscustomobject]@{ BoundingRectangle = $body }
                }
                Chain = [pscustomobject]@{ Rect = $body }
            }
            $visible = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(150, 150, 120, 60)
                }
            }
            Assert-DialogElementInside `
                'Container details' 'Light' 'ContainerDetailsControl' $visible `
                $client $viewport 4.0 | Out-Null
            $clipped = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(150, 360, 120, 60)
                }
            }
            $rejected = $false
            try {
                Assert-DialogElementInside `
                    'Container details' 'Light' 'PublishedPortSchemePicker' $clipped `
                    $client $viewport 4.0 | Out-Null
            }
            catch { $rejected = $true }
            [pscustomobject]@{ Rejected = $rejected } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Dialog element probe failed: {run.Output}\n{run.Error}");
        string json = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last();
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.GetProperty("Rejected").GetBoolean());
        Assert.Contains(
            "DialogElementContainmentFailed; Label=Container details; Theme=Light; Id=PublishedPortSchemePicker;",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DialogViewportActualHeightUsesNativeLayoutInsteadOfStaleUiaBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-DialogViewportActualHeight"],
            """
            $height = Get-DialogViewportActualHeight `
                'Pinned=True; Header=40.0; Tabs=62.0; HostActual=423; BodyActual=423'
            $failed = $false
            try {
                Get-DialogViewportActualHeight 'Pinned=True; HostUia=810'
            }
            catch {
                $failed = $true
            }
            [pscustomobject]@{ Height = $height; RejectedMissingActual = $failed } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Dialog viewport probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(423, document.RootElement.GetProperty("Height").GetDouble());
        Assert.True(document.RootElement.GetProperty("RejectedMissingActual").GetBoolean());
        Assert.Equal("", run.Error);
    }

    [Fact]
    public void DialogGeometryHarnessPinsDetailHeadersAcrossAClampedResizeCycle()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var target = FunctionBody(source, "function Get-DialogGeometryResizeTarget(");
        Assert.Contains("1280 * $RasterizationScale", target, StringComparison.Ordinal);
        Assert.Contains("1000 * $RasterizationScale", target, StringComparison.Ordinal);
        Assert.Contains("[Math]::Min", target, StringComparison.Ordinal);
        Assert.Contains("$width -gt $WindowRectangle.Width -and $height -gt $WindowRectangle.Height",
            target, StringComparison.Ordinal);

        var resize = FunctionBody(source, "function Resize-DialogGeometryWindow(");
        Assert.Contains("$transform.Move($ResizeTarget.Left, $ResizeTarget.Top)", resize, StringComparison.Ordinal);
        Assert.Contains("$transform.Resize($ResizeTarget.Width, $ResizeTarget.Height)", resize,
            StringComparison.Ordinal);
        Assert.Contains("$transform.Resize($Original.Width, $Original.Height)", resize, StringComparison.Ordinal);
        Assert.Contains("$transform.Move($Original.Left, $Original.Top)", resize, StringComparison.Ordinal);
        Assert.Contains("[Math]::Abs($now.Left - $Original.Left) -le 1", resize, StringComparison.Ordinal);
        Assert.Contains("[Math]::Abs($now.Top - $Original.Top) -le 1", resize, StringComparison.Ordinal);
        Assert.Contains("DialogResizeCanResizeFailed;", resize, StringComparison.Ordinal);
        Assert.Contains("DialogResizeCanMoveFailed;", resize, StringComparison.Ordinal);
        Assert.Contains("DialogResizeFailed;", resize, StringComparison.Ordinal);

        var pinned = FunctionBody(source, "function Assert-PinnedDetailHeader(");
        Assert.Contains("$parts = Wait-ForUiOptional { Get-DialogParts } 5000", pinned,
            StringComparison.Ordinal);
        Assert.Contains("$scrollHost = if ($parts) { $parts.Host } else { $null }", pinned,
            StringComparison.Ordinal);
        Assert.Contains("(Test-ElementWithin $header $scrollHost)", pinned, StringComparison.Ordinal);
        Assert.Contains("(Test-ElementWithin $tabs $scrollHost)", pinned, StringComparison.Ordinal);
        Assert.Contains("$hasScroll = $scrollHost.TryGetCurrentPattern(", pinned, StringComparison.Ordinal);
        Assert.Contains("$verticallyScrollable = $hasScroll -and $scroll.Current.VerticallyScrollable", pinned,
            StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.ScrollPattern]::NoScroll, 100", pinned, StringComparison.Ordinal);
        Assert.Contains("$pinned = $Matches[1] -eq 'True'", pinned, StringComparison.Ordinal);
        Assert.Contains("$viewportStatus = Wait-ForUiOptional {", pinned,
            StringComparison.Ordinal);
        Assert.Contains("$status = Get-DialogViewportStatus $parts", pinned,
            StringComparison.Ordinal);
        Assert.Contains("Assert-DialogCentered $Label $Theme $State $parts", pinned,
            StringComparison.Ordinal);
        Assert.Contains("if (-not $pinned)", pinned, StringComparison.Ordinal);
        Assert.Contains("DetailDialogUnpinnedFailed;", pinned, StringComparison.Ordinal);
        Assert.Contains(
            "$unchangedChrome = $headerDelta -le 1 -and $tabsDelta -le 1",
            pinned, StringComparison.Ordinal);
        Assert.DoesNotContain("whole-body scrolling", pinned, StringComparison.Ordinal);

        var cycle = FunctionBody(source, "function Assert-DetailDialogPinnedResizeCycle(");
        var minimum = cycle.IndexOf("Assert-PinnedDetailHeader $Label $Theme 'Minimum'", StringComparison.Ordinal);
        var original = cycle.IndexOf("$original = $window.Current.BoundingRectangle", minimum,
            StringComparison.Ordinal);
        var targetCall = cycle.IndexOf(
            "$target = Get-DialogGeometryResizeTarget $original $work (Get-NativeScale).Rasterization",
            original, StringComparison.Ordinal);
        var skipped = cycle.IndexOf("DialogResizeSkipped; Reason=NoLargerTarget", targetCall,
            StringComparison.Ordinal);
        var expandedResize = cycle.IndexOf("Resize-DialogGeometryWindow 'Expanded'", minimum, StringComparison.Ordinal);
        var expanded = cycle.IndexOf("Assert-PinnedDetailHeader $Label $Theme 'Expanded'", expandedResize,
            StringComparison.Ordinal);
        var minimumResize = cycle.IndexOf("Resize-DialogGeometryWindow 'Minimum'", expanded, StringComparison.Ordinal);
        var restored = cycle.IndexOf("Assert-PinnedDetailHeader $Label $Theme 'Minimum-restored'", minimumResize,
            StringComparison.Ordinal);
        Assert.True(minimum >= 0 && original > minimum && targetCall > original && skipped > targetCall
            && expandedResize > skipped && expanded > expandedResize
            && minimumResize > expanded && restored > minimumResize,
            "each detail dialog must record its minimum bounds, skip an impossible expansion, or check expanded and restored bounds");
        Assert.Contains("DialogResizeMonitorFailed;", FunctionBody(
            source, "function Get-WindowMonitorWorkRectangle("), StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("Assert-DetailDialogPinnedResizeCycle 'Container details' $theme",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-DetailDialogPinnedResizeCycle 'Image details' $theme",
            journey, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessChoosesUserGuideStripDirectionFromListGeometry()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var direction = FunctionBody(source, "function Get-UserGuideStripDirection");
        Assert.Contains("$rect.Width -ge $rect.Height", direction, StringComparison.Ordinal);
        Assert.Contains("return [uint16] 0x27", direction, StringComparison.Ordinal);
        Assert.Contains("return [uint16] 0x28", direction, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("$stripKey = Get-UserGuideStripDirection $guideSections", journey, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) $stripKey", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessPinsGuideFocusAndCancelsTheUnavailablePullWarning()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("for ($guideAttempt = 1; $guideAttempt -le 3; $guideAttempt++)", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'UserGuideExternalLink' \"$theme user guide hyperlink reached with Tab\"",
            journey, StringComparison.Ordinal);
        // The hyperlink's name comes from the first link of the section in the shipped guide, put into the app's format,
        // and the journey no longer names a link of its own.
        var linkName = journey.IndexOf(
            "$firstLinkName = Get-UserGuideFirstLinkName 'Getting started' `\n" +
            "                (Get-ExpectedUiText (Get-ResourceValue 'UserGuideExternalLinkName'))",
            StringComparison.Ordinal);
        var linkWait = journey.IndexOf("$element.Current.Name -ceq $firstLinkName) {", StringComparison.Ordinal);
        Assert.True(linkName > 0 && linkWait > linkName, "the expected name is read before the link is waited for");
        Assert.Contains("$stillPresent.Current.Name -cne $firstLinkName", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("official WSLc setup guide", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("opens in your browser", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-UserGuideHighContrastForeground $externalLink 'hyperlink text' 0 0.82 'HotTrack'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-UserGuideHighContrastForeground $externalLink 'external-link glyph' 0.82 1 'HotTrack'",
            journey, StringComparison.Ordinal);
        Assert.Contains("PASS: $theme user guide hyperlink reached with Tab and retained focus",
            journey, StringComparison.Ordinal);
        Assert.Contains("without launching (open $guideAttempt).", journey, StringComparison.Ordinal);
        var highContrast = FunctionBody(source,
            "function Assert-UserGuideHighContrastForeground(");
        Assert.Contains("if (-not $ExpectHighContrast) { return }", highContrast,
            StringComparison.Ordinal);
        Assert.Contains("[System.Drawing.SystemColors]::HotTrack", highContrast,
            StringComparison.Ordinal);
        Assert.Contains("[System.Drawing.SystemColors]::WindowText", highContrast,
            StringComparison.Ordinal);
        Assert.Contains("[PodWinSmoke.Capture]::ClosestColor", highContrast,
            StringComparison.Ordinal);
        Assert.Contains("MEASURED: user guide $Label high-contrast $ExpectedSystemColor",
            highContrast, StringComparison.Ordinal);
        Assert.Contains("observed RGB=", highContrast,
            StringComparison.Ordinal);
        Assert.Contains("expected RGB=", highContrast,
            StringComparison.Ordinal);
        Assert.Contains("$focusAtLoad.Current.AutomationId -eq 'UserGuideSections'", journey, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 500", journey, StringComparison.Ordinal);
        Assert.Contains("$stableState = try", journey, StringComparison.Ordinal);
        Assert.Contains("Focused = $currentItem.Current.HasKeyboardFocus", journey, StringComparison.Ordinal);
        Assert.Contains("Selected = $selection.Current.IsSelected", journey, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "[System.Windows.Automation.Automation]::Compare($firstItem, $settled)",
            journey, StringComparison.Ordinal);
        var tab = journey.IndexOf("Assert-FocusedId 'UserGuideText'", StringComparison.Ordinal);
        var shiftTab = journey.IndexOf("Send-Chord @([uint16] 0x10) ([uint16] 0x09)", tab, StringComparison.Ordinal);
        var strip = journey.IndexOf("Send-Chord ([uint16[]] @()) $stripKey", shiftTab, StringComparison.Ordinal);
        Assert.True(tab >= 0 && shiftTab > tab && strip > shiftTab,
            "user guide keyboard assertions must run Tab, Shift+Tab, then the geometry-selected strip key");
        Assert.Contains("ImageDetailsOverviewValue_Id", journey, StringComparison.Ordinal);
        Assert.Contains("1 MB (1,048,576 bytes)", journey, StringComparison.Ordinal);
        var viewContainer = journey.IndexOf("By-IdPrefix 'ImageUsedByView_'", StringComparison.Ordinal);
        var containerPage = journey.IndexOf("Containers after View in Containers", viewContainer,
            StringComparison.Ordinal);
        var selectedFilter = journey.IndexOf("View in Containers did not select the container", containerPage,
            StringComparison.Ordinal);
        Assert.True(viewContainer >= 0 && containerPage > viewContainer && selectedFilter > containerPage,
            "View in Containers must close Image details, navigate, and select the current container without a read");

        var unavailable = FunctionBody(source, "function Assert-ImagePullUnavailable(");
        Assert.Contains("Get-ResourceValue 'ImagePullDialogUnavailable.Title'", unavailable, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'SessionNeedAnotherProgram'", unavailable, StringComparison.Ordinal);
        Assert.Contains("-not $title -or -not (Test-VisibleBounds $title $windowRect)", unavailable,
            StringComparison.Ordinal);
        Assert.Contains("-not $message -or -not (Test-VisibleBounds $message $windowRect)", unavailable,
            StringComparison.Ordinal);
        Assert.Contains("($start -and -not $start.Current.IsOffscreen)", unavailable,
            StringComparison.Ordinal);
        Assert.Contains("($reference -and -not $reference.Current.IsOffscreen)", unavailable,
            StringComparison.Ordinal);
        var cancel = unavailable.IndexOf("Close-Dialog 'Pull unavailable' 'ImagesPullOpenButton'",
            StringComparison.Ordinal);
        var trace = unavailable.IndexOf("Assert-Calls $Calls $Trace", cancel, StringComparison.Ordinal);
        Assert.True(cancel >= 0 && trace > cancel,
            "Cancel must restore the opener before the no-new-dispatch assertion");
        var openAction = unavailable.IndexOf("ImagePullOpenSessionControls", trace, StringComparison.Ordinal);
        var settingsForm = unavailable.IndexOf("Visible-Name $setupFormTitle", openAction, StringComparison.Ordinal);
        var noConsent = unavailable.IndexOf("if (Visible-Name 'Pull this image?')", settingsForm,
            StringComparison.Ordinal);
        var noDispatch = unavailable.IndexOf("Assert-Calls $Calls $Trace", noConsent, StringComparison.Ordinal);
        var cancelSwitch = unavailable.IndexOf("Invoke-Button 'CloseButton'", noDispatch, StringComparison.Ordinal);
        var stillNoDispatch = unavailable.IndexOf("Assert-Calls $Calls $Trace", cancelSwitch,
            StringComparison.Ordinal);
        Assert.True(openAction > trace && settingsForm > openAction && noConsent > settingsForm &&
            noDispatch > noConsent && cancelSwitch > noDispatch && stillNoDispatch > cancelSwitch,
            "The switch action must hand over from the warning to the settings form without consent or dispatch, " +
            "and Cancel must change nothing");
        var pullCall = journey.IndexOf("Assert-ImagePullUnavailable $theme 2 $trace", StringComparison.Ordinal);
        Assert.True(pullCall >= 0 && journey.IndexOf(
            "Select-Navigation 'NavigateContainers'", pullCall, StringComparison.Ordinal) > pullCall,
            "the unavailable pull warning must run on Images in each theme");
    }

    [Fact]
    public void SessionCapabilityPillIsReassertedAfterLightSwitch()
    {
        var source = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var external = source.IndexOf(
            "Save-ShellStatusScreenshots 'shell-status-connected' 'Connected · UI smoke'",
            StringComparison.Ordinal);
        var nextPhase = source.IndexOf(
            "$script:phase = 'external network session action'", external,
            StringComparison.Ordinal);
        Assert.True(external >= 0 && nextPhase > external,
            "the external-connected capability block must exist");

        var block = source[external..nextPhase];
        var systemAssertion = block.IndexOf(
            "Assert-SessionFlyoutCapability `", StringComparison.Ordinal);
        var light = block.IndexOf("Assert-SessionFlyoutCapabilityInLight `", systemAssertion,
            StringComparison.Ordinal);
        var screenshot = block.IndexOf(
            "'session-flyout-capability-light'", light,
            StringComparison.Ordinal);
        var lightProof = FunctionBody(
            source, "function Assert-SessionFlyoutCapabilityInLight(");
        var lightSwitch = lightProof.IndexOf(
            "Set-DialogAppearance 'Light'", StringComparison.Ordinal);
        var lightAssertion = lightProof.IndexOf(
            "Assert-SessionFlyoutCapability $Badge $Capability $Guidance", lightSwitch,
            StringComparison.Ordinal);
        var settled = lightProof.IndexOf(
            "Wait-ForSessionFlyoutToSettle", lightAssertion, StringComparison.Ordinal);
        var capture = lightProof.IndexOf(
            "Save-HoverTooltipScreenshot $ScreenshotName", settled, StringComparison.Ordinal);
        var restore = lightProof.IndexOf(
            "Set-DialogAppearance $priorAppearance", capture, StringComparison.Ordinal);
        Assert.True(
            systemAssertion >= 0 &&
            light > systemAssertion &&
            screenshot > light &&
            lightSwitch >= 0 &&
            lightAssertion > lightSwitch &&
            settled > lightAssertion &&
            capture > settled &&
            restore > capture,
            "the external-connected block must assert in the system theme, switch to Light, " +
            "reassert, wait for settled bounds, capture the open flyout, and restore the prior theme");
    }
}
