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
    public async Task EmptyPickerArgumentReportsNoExternalSessions()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.EmptyPickerArgument]);

        var result = await runtime.RunAsync(["info", "--format", "json"], CancellationToken.None);

        using var document = JsonDocument.Parse(result.StandardOutput);
        Assert.Empty(document.RootElement
            .GetProperty("Server")
            .GetProperty("Sessions")
            .EnumerateArray());
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.EmptyPickerArgument, NativeSmokeRuntime.ConsentPreviewArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.EmptyPickerArgument, NativeSmokeRuntime.VolumesArgument]));
        NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.EmptyPickerArgument, NativeSmokeRuntime.OwnedSessionArgument]);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.LanguageArgument + "=de-DE")]
    [InlineData(NativeSmokeRuntime.PseudoLocaleArgument)]
    [InlineData(NativeSmokeRuntime.RightToLeftArgument)]
    public void EmptyPickerAcceptsPresentationModifiersInEitherOrder(string modifier)
    {
        NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.EmptyPickerArgument, modifier]);
        NativeSmokeRuntime.FromArguments(
            [modifier, NativeSmokeRuntime.EmptyPickerArgument]);
    }

    [Fact]
    public void EmptyPickerHarnessAssertsDiscoveryThenVisibleAccessiblePlaceholder()
    {
        var harness = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        var assertion = FunctionBody(harness, "function Assert-EmptySessionPicker(");

        Assert.DoesNotContain("SessionPickerEmptyPlaceholder", assertion, StringComparison.Ordinal);
        Assert.Contains(
            "[string] $TextResourceKey = 'SessionPickerNoExternalSessions'",
            assertion, StringComparison.Ordinal);
        Assert.Contains(
            "$resourceLanguage = if ($Language -and $Language -ine 'qps-ploc') { $Language } else { 'en-US' }",
            assertion,
            StringComparison.Ordinal);
        Assert.Contains(
            "Get-ExpectedUiText (Get-ResourceValue $TextResourceKey -Language $resourceLanguage)",
            assertion,
            StringComparison.Ordinal);
        Assert.Contains(
            "Get-ResourceValue 'SessionPickerHeaderText' -Language $resourceLanguage",
            assertion, StringComparison.Ordinal);
        Assert.Contains("$picker.Current.IsEnabled", assertion, StringComparison.Ordinal);
        Assert.Contains("Current.HelpText", assertion, StringComparison.Ordinal);
        Assert.Contains("$pickerRect.IsEmpty", assertion, StringComparison.Ordinal);
        Assert.Contains("SessionPickerHeader", assertion, StringComparison.Ordinal);
        Assert.Contains("$pickerRect.IntersectsWith($headerRect)", assertion, StringComparison.Ordinal);
        Assert.Contains("$visibleText.Count -ne 1", assertion, StringComparison.Ordinal);
        var gatedStartup = harness.IndexOf("Assert-Calls 0 $startupTrace", StringComparison.Ordinal);
        var emptyCall = harness.IndexOf(
            "Assert-EmptySessionPicker 'Disconnected with no external sessions'",
            gatedStartup, StringComparison.Ordinal);
        Assert.True(gatedStartup >= 0 && emptyCall > gatedStartup);
        Assert.Contains("--native-smoke-empty-picker", harness, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'empty-picker owned session stopped' $true",
            harness, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyPickerHarnessHasOneAstDefinitionPerExtractedFunction()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ResourceValue", "Get-PseudoText", "Get-ExpectedUiText", "Assert-EmptySessionPicker"],
            """
            $expectedNames = @(
                'Get-ResourceValue',
                'Get-PseudoText',
                'Get-ExpectedUiText',
                'Assert-EmptySessionPicker'
            )
            $emptyPickerTokens = $null
            $emptyPickerErrors = $null
            $definitionAst = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$emptyPickerTokens, [ref]$emptyPickerErrors)
            if ($emptyPickerErrors.Count -ne 0) {
                throw "Harness parse failed: $($emptyPickerErrors -join '; ')"
            }
            foreach ($expectedName in $expectedNames) {
                $matches = @($definitionAst.FindAll(
                    {
                        param($node)
                        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name.Equals($expectedName, [StringComparison]::OrdinalIgnoreCase)
                    },
                    $true))
                if ($matches.Count -ne 1) {
                    throw "$expectedName has $($matches.Count) function definitions; expected exactly one."
                }
            }
            """);

        Assert.True(
            run.ExitCode == 0,
            $"Empty picker definition pin failed: {run.Output}\n{run.Error}");
    }

    [Fact]
    public Task EmptyPickerHarnessRejectsTheWrongName() =>
        EmptyPicker205AssertBehaviorAsync("wrong-name", "name was");

    [Fact]
    public Task EmptyPickerHarnessRejectsAnEnabledPicker() =>
        EmptyPicker205AssertBehaviorAsync("enabled", "must be disabled");

    [Fact]
    public Task EmptyPickerHarnessRejectsAnOverlappingHeader() =>
        EmptyPicker205AssertBehaviorAsync("overlap", "intersects its header");

    [Fact]
    public Task EmptyPickerHarnessRejectsAPickerAboveTheHeaderBottom() =>
        EmptyPicker205AssertBehaviorAsync("above-header", "intersects its header");

    [Fact]
    public Task EmptyPickerHarnessAcceptsPickerTopAtHeaderBottom() =>
        EmptyPicker205AssertBehaviorAsync("top-at-header-bottom", shouldThrow: false);

    [Fact]
    public Task EmptyPickerHarnessRejectsPickerHalfPixelAboveHeaderBottom() =>
        EmptyPicker205AssertBehaviorAsync("half-pixel-above-header", "intersects its header");

    [Fact]
    public Task EmptyPickerHarnessRejectsEnglishTextForGerman() =>
        EmptyPicker205AssertBehaviorAsync("english-for-german", "name was", language: "de-DE");

    [Fact]
    public Task EmptyPickerHarnessAcceptsEnglishWithUnsetLanguage() =>
        EmptyPicker205AssertBehaviorAsync("correct", language: null, shouldThrow: false);

    [Fact]
    public Task EmptyPickerHarnessPreservesPseudoLocaleText() =>
        EmptyPicker205AssertBehaviorAsync("correct", language: null, pseudoLocale: true, shouldThrow: false);

    [Fact]
    public Task EmptyPickerHarnessAcceptsPseudoLocaleAlias() =>
        EmptyPicker205AssertBehaviorAsync("correct", language: "qps-ploc", pseudoLocale: true, shouldThrow: false);

    [Fact]
    public Task EmptyPickerHarnessAcceptsCorrectGermanText() =>
        EmptyPicker205AssertBehaviorAsync("correct", language: "de-DE", shouldThrow: false);

    [Fact]
    public void PrerequisiteRetryHarnessPinsTheFailedSessionPickerState()
    {
        var harness = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-PrerequisiteRetry {");

        Assert.Matches(
            @"Select-Navigation 'NavigateContainers' 'Containers navigation after blocked destination checks'\s*" +
            @"Open-SessionFlyout\s*" +
            @"Assert-EmptySessionPicker 'PrerequisiteRetry failed discovery'\s*" +
            @"-TextResourceKey 'SessionPickerDiscoveryFailed'\s*" +
            @"\$null = Wait-ForUi",
            journey);
        var failedState = journey.IndexOf("SessionPickerDiscoveryFailed",
            StringComparison.Ordinal);
        var failedWaitEnd = journey.IndexOf(
            "'the WSLc-unavailable flyout state with Retry discovery'",
            failedState, StringComparison.Ordinal);
        Assert.True(failedState >= 0 && failedWaitEnd > failedState);
        Assert.DoesNotContain("$picker.Current.IsEnabled",
            journey[failedState..failedWaitEnd], StringComparison.Ordinal);
    }

    [Fact]
    public void MainJourneyReopensTheFlyoutImmediatelyBeforeConfirmingTheConnection()
    {
        var harness = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        var phase = harness.IndexOf("$phase = 'confirmed fake inventory'\n", StringComparison.Ordinal);
        Assert.True(phase >= 0);
        Assert.Equal(phase, harness.LastIndexOf("$phase = 'confirmed fake inventory'\n", StringComparison.Ordinal));
        var invoke = harness.IndexOf("Invoke-Button 'ConnectButton'", phase, StringComparison.Ordinal);
        Assert.True(invoke > phase);

        var statements = harness[phase..invoke].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith('#'))
            .ToArray();

        Assert.Equal(["$phase = 'confirmed fake inventory'", "Open-SessionFlyout"], statements);
    }

    private static string CodeOnly(string harness, string function)
    {
        var text = harness.ReplaceLineEndings("\n");
        var start = text.IndexOf($"function {function}", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = text.IndexOf("\nfunction ", start + 1, StringComparison.Ordinal);
        var body = end < 0 ? text[start..] : text[start..end];
        return string.Join('\n', body.Split('\n').Where(line => !line.TrimStart().StartsWith('#')));
    }

    [Fact]
    public void ContainerRunReopensTheRowMenuBeforeInvokingTheRunAction()
    {
        var body = CodeOnly(HarnessSource.ReadSource(), "Open-ContainerRunDialog");
        var loop = body.IndexOf(
            "for ($attempt = 1; $attempt -le 3 -and -not $runItem; $attempt++) {", StringComparison.Ordinal);
        var open = body.IndexOf(
            "$more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()",
            StringComparison.Ordinal);
        var probe = body.IndexOf("$runItem = By-IdPrefix 'ImageRunAction_'", StringComparison.Ordinal);
        var invoke = body.IndexOf("Invoke-Button 'ImageRunAction_' -Prefix -Popup", StringComparison.Ordinal);

        Assert.True(loop >= 0, "The bounded reopen loop is missing.");
        Assert.True(loop < open && open < probe && probe < invoke, "The reopen must precede the run-action invoke.");
        Assert.Equal(open, body.LastIndexOf(
            "$more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()",
            StringComparison.Ordinal));
        Assert.EndsWith("}", body[..invoke].TrimEnd());
        Assert.DoesNotContain("while ($true)", body, StringComparison.Ordinal);
        Assert.Contains("$menuDeadline = [DateTime]::UtcNow.AddSeconds(5)", body, StringComparison.Ordinal);
        Assert.Contains(
            "} while (-not $runItem -and [DateTime]::UtcNow -lt $menuDeadline)", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SessionFlyoutStatusBadge")]
    [InlineData("SessionCapabilityText")]
    [InlineData("SessionFlyoutGuidance")]
    public void SessionFlyoutCapabilityWaitsReopenTheFlyoutOnEveryProbe(string id)
    {
        var body = CodeOnly(HarnessSource.ReadSource(), "Assert-SessionFlyoutCapability");
        Assert.Matches(
            $@"Wait-ForUi \{{\n\s*Open-SessionFlyout\n\s*\$element = By-Id '{id}'\n",
            body);
        Assert.StartsWith("function Assert-SessionFlyoutCapability(", body, StringComparison.Ordinal);
        Assert.Contains("\n    Open-SessionFlyout\n", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionPickerHarnessNeverDiscoversWhileOpeningTheFlyout()
    {
        var harness = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        var openReady = FunctionBody(harness, "function Open-SessionPickerReady {");

        Assert.DoesNotContain("DiscoverButton", openReady, StringComparison.Ordinal);
        Assert.Contains("Open-SessionFlyout", openReady, StringComparison.Ordinal);
        Assert.Contains("The session picker is disabled", openReady, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagePullHarnessSwitchesExternalToOwnedThroughDisconnectThenConnect()
    {
        var harness = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-ImagePullJourney {");
        var disconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", StringComparison.Ordinal);
        var connect = journey.IndexOf("Invoke-Button 'ConnectButton'", disconnect, StringComparison.Ordinal);
        var pass = journey.IndexOf(
            "PASS: ImagePull Disconnect -> Connect switched external to the owned PodWin session.",
            connect, StringComparison.Ordinal);

        Assert.True(disconnect >= 0 && connect > disconnect && pass > connect);
        Assert.DoesNotContain("Find-PodWinPickerItem", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsentAndUpdateHarnessWaitsForViewportAndStableDialogState()
    {
        var harness = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        var updateStatus = FunctionBody(harness, "function Wait-UpdateStatus(");
        var appearance = FunctionBody(harness, "function Set-DialogAppearance(");

        Assert.Contains("Wait-InViewport { By-Name 'Update status' } $What -PreserveFocus", updateStatus,
            StringComparison.Ordinal);
        Assert.Contains("if ($ConsentPreview)", appearance, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 500", appearance, StringComparison.Ordinal);
        Assert.Contains("Wait-ForSettingsLayoutToSettle \"$Theme Settings layout\"", appearance,
            StringComparison.Ordinal);
    }

    private static string NormalizeWhitespace(string text) =>
        Regex.Replace(text.ReplaceLineEndings(" "), @"\s+", " ", RegexOptions.CultureInvariant).Trim();

    private static async Task EmptyPicker205AssertBehaviorAsync(
        string fakeKind,
        string? expectedThrowText = null,
        string? language = "en-US",
        bool pseudoLocale = false,
        bool shouldThrow = true)
    {
        var toolsPath = RepoFile("tools").Replace("'", "''");
        var languageValue = language is null ? "$null" : $"'{language.Replace("'", "''")}'";
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ResourceValue", "Get-PseudoText", "Get-ExpectedUiText", "Assert-EmptySessionPicker"],
            $$"""
            Add-Type -AssemblyName WindowsBase

            class FakeEmptyPickerElement {
                [object] $Current
                [object[]] $Items
                [int[]] $Identity

                FakeEmptyPickerElement([object] $current, [object[]] $items, [int[]] $identity) {
                    $this.Current = $current
                    $this.Items = $items
                    $this.Identity = $identity
                }

                [object[]] FindAll([object] $scope, [object] $condition) { return $this.Items }
                [int[]] GetRuntimeId() { return $this.Identity }
            }

            $realHarnessTokens = $null
            $realHarnessErrors = $null
            $realHarnessAst = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$realHarnessTokens, [ref]$realHarnessErrors)
            if ($realHarnessErrors.Count -ne 0) {
                throw "Harness parse failed: $($realHarnessErrors -join '; ')"
            }
            foreach ($realName in @('Get-ResourceValue', 'Get-PseudoText')) {
                $realFunction = $realHarnessAst.Find(
                    {
                        param($node)
                        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $realName
                    },
                    $true)
                if (-not $realFunction) { throw "$realName was not found in the harness." }
                . ([scriptblock]::Create(
                    $realFunction.Extent.Text.Replace('$PSScriptRoot', "'{{toolsPath}}'")))
            }

            $Language = {{languageValue}}
            $PseudoLocale = {{(pseudoLocale ? "$true" : "$false")}}
            $EvidenceDirectory = $null

            function New-FakeRect([double] $Top, [double] $Bottom, [bool] $Intersects) {
                $rect = [pscustomobject]@{
                    IsEmpty = $false
                    Top = $Top
                    Bottom = $Bottom
                    Intersects = $Intersects
                }
                $rect | Add-Member -MemberType ScriptMethod -Name IntersectsWith -Value {
                    param($Other)
                    return $this.Intersects
                }
                return $rect
            }

            function Open-SessionFlyout {}
            function Wait-ForUi([scriptblock] $Action, [string] $Description) { & $Action }
            function Find-VisibleSessionFlyoutElement([string] $Id) {
                if ($Id -ceq 'SessionPicker') { return $script:picker }
                if ($Id -ceq 'SessionPickerHeader') { return $script:header }
                if ($Id -ceq 'SessionFlyout') { return $script:flyout }
                throw "Unexpected fake element '$Id'."
            }

            $fakeResourceLanguage = if ($Language -and $Language -ine 'qps-ploc') {
                $Language
            } else {
                'en-US'
            }
            $pickerName = Get-ExpectedUiText (
                Get-ResourceValue 'SessionPickerNoExternalSessions' -Language $fakeResourceLanguage)
            $headerName = Get-ExpectedUiText (
                Get-ResourceValue 'SessionPickerHeaderText' -Language $fakeResourceLanguage)
            $enabled = $false
            $pickerRect = New-FakeRect 24 44 $false
            $headerRect = New-FakeRect 0 20 $false

            switch ('{{fakeKind}}') {
                'wrong-name' { $pickerName = 'Wrong picker name' }
                'enabled' { $enabled = $true }
                'overlap' { $pickerRect = New-FakeRect 24 44 $true }
                'above-header' { $pickerRect = New-FakeRect 18 38 $false }
                'top-at-header-bottom' { $pickerRect = New-FakeRect 20 40 $false }
                'half-pixel-above-header' { $pickerRect = New-FakeRect 19.5 39.5 $false }
                'english-for-german' {
                    $pickerName = Get-ResourceValue 'SessionPickerNoExternalSessions' -Language 'en-US'
                    $headerName = Get-ResourceValue 'SessionPickerHeaderText' -Language 'en-US'
                }
                'correct' {}
                default { throw "Unknown fake kind '$_'." }
            }

            $script:picker = [FakeEmptyPickerElement]::new(
                [pscustomobject]@{
                    IsEnabled = $enabled
                    Name = $pickerName
                    HelpText = $pickerName
                    BoundingRectangle = $pickerRect
                },
                [object[]]@(),
                [int[]]@(10))
            $script:header = [FakeEmptyPickerElement]::new(
                [pscustomobject]@{
                    IsEnabled = $true
                    Name = $headerName
                    HelpText = $headerName
                    BoundingRectangle = $headerRect
                },
                [object[]]@(),
                [int[]]@(20))
            $script:flyout = [FakeEmptyPickerElement]::new(
                [pscustomobject]@{},
                [object[]]@(),
                [int[]]@(30))

            $threw = $false
            $message = $null
            try {
                Assert-EmptySessionPicker 'behavioral fake'
            }
            catch {
                $threw = $true
                $message = $_.Exception.Message
            }

            if ({{(shouldThrow ? "$true" : "$false")}}) {
                if (-not $threw) { throw 'Assert-EmptySessionPicker did not reject the fake.' }
                if ($message -notlike '*{{expectedThrowText ?? string.Empty}}*') {
                    throw "Assert-EmptySessionPicker threw the wrong error: $message"
                }
            }
            elseif ($threw) {
                throw "Assert-EmptySessionPicker rejected the correct fake: $message"
            }
            """);

        Assert.True(
            run.ExitCode == 0,
            $"Empty picker behavioral fake failed: {run.Output}\n{run.Error}");
    }
}
