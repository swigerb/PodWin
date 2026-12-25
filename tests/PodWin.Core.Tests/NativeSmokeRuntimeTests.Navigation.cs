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
    public void InvokeButtonPopupWaitPinsVisibilityAndOwnedSessionDeleteCallSite()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var invokeButton = FunctionBody(source, "function Invoke-Button(");
        var popup = invokeButton.IndexOf("if ($isPopup) {", StringComparison.Ordinal);
        var popupWait = invokeButton.IndexOf("$button = Wait-ForUi {", popup, StringComparison.Ordinal);
        var popupWaitEnd = invokeButton.IndexOf("} \"$Id visible after focus request\"", popupWait, StringComparison.Ordinal);
        Assert.True(popup >= 0 && popupWait > popup && popupWaitEnd > popupWait,
            "Invoke-Button must contain a popup wait.");
        var sameProcess = invokeButton.IndexOf(
            "(Test-PodWinOwnedElement $element)", popupWait, StringComparison.Ordinal);
        Assert.True(sameProcess > popupWait && sameProcess < popupWaitEnd,
            "the popup wait must pin the target process.");
        var notOffscreen = invokeButton.IndexOf(
            "-not $element.Current.IsOffscreen", sameProcess, StringComparison.Ordinal);
        Assert.True(notOffscreen > sameProcess && notOffscreen < popupWaitEnd,
            "the popup wait must require -not IsOffscreen.");
        var positiveWidth = invokeButton.IndexOf(
            "$bounds.Width -gt 0", notOffscreen, StringComparison.Ordinal);
        Assert.True(positiveWidth > notOffscreen && positiveWidth < popupWaitEnd,
            "the popup wait must require a positive width.");
        var positiveHeight = invokeButton.IndexOf(
            "$bounds.Height -gt 0", positiveWidth, StringComparison.Ordinal);
        Assert.True(positiveHeight > positiveWidth && positiveHeight < popupWaitEnd,
            "the popup wait must require a positive height.");

        Assert.Contains(
            "if ($button.Current.ControlType -ne [System.Windows.Automation.ControlType]::MenuItem)",
            invokeButton, StringComparison.Ordinal);

        var ownedSession = FunctionBody(source, "function Assert-OwnedSessionJourney");
        // One Delete is canceled and one is confirmed. Both open from the popup menu.
        var deletes = Regex.Matches(source, @"Invoke-Button\s+'NetworkDelete_cccccccccccc'[^\n]*");
        Assert.Equal(2, deletes.Count);
        Assert.All(deletes, delete => Assert.Equal("Invoke-Button 'NetworkDelete_cccccccccccc' -Popup", delete.Value));
        Assert.All(deletes, delete => Assert.Contains(delete.Value, ownedSession, StringComparison.Ordinal));
    }

    // -ContainerDetails typed a name into the filter and pressed the button of the row at once. On a hosted PC the list showed
    // its rows again in between, the button that was found first could not take the focus any more, and the journey failed.
    [Fact]
    public async Task InvokeButtonLooksAgainWhenTheAppReplacedTheButtonAndFailsForOneThatNeverTakesTheFocus()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Invoke-Button", "Show-ButtonThatTakesFocus", "Show-Element", "Test-UiFocusRefused", "Test-UiElementUnavailable"],
            """
            $SessionFlyoutControlIds = @()
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($probe = 0; $probe -lt 6; $probe++) { $result = & $Condition; if ($result) { return $result } }
                throw "Timed out waiting for $Description."
            }
            function Wait-ForStableBounds([scriptblock] $Find, [string] $Description) { & $Find }
            function New-Button([string] $Name, [System.Exception] $Refusal) {
                $button = [pscustomobject]@{ Name = $Name; Refusal = $Refusal; Current = [pscustomobject]@{
                    IsEnabled = $true; ControlType = [System.Windows.Automation.ControlType]::Button } }
                $button | Add-Member ScriptMethod GetSupportedPatterns { @() }
                $button | Add-Member ScriptMethod SetFocus { $script:asked += $this.Name; if ($this.Refusal) { throw $this.Refusal } }
                $button | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    $press = [pscustomobject]@{ Name = $this.Name }
                    $press | Add-Member ScriptMethod Invoke { $script:pressed += $this.Name }
                    $press
                }
                $button
            }
            # The lookups find these buttons one after the other, and the last one from then on.
            function By-Id([string] $Id) {
                $index = [Math]::Min($script:lookups, $script:found.Count - 1)
                $script:lookups++
                $script:found[$index]
            }
            function Try-Press([string] $Case, [object[]] $Found) {
                $script:found = $Found; $script:lookups = 0; $script:asked = @(); $script:pressed = @()
                try { Invoke-Button $Case; $outcome = 'pressed' } catch { $outcome = $_.Exception.GetBaseException().Message }
                "$Case=$outcome;asked=$($script:asked -join ',');pressed=$($script:pressed -join ',')"
            }
            $refused = [InvalidOperationException]::new('Target element cannot receive focus.')
            $gone = [System.Windows.Automation.ElementNotAvailableException]::new('The element is gone.')
            $broken = [UnauthorizedAccessException]::new('Access is denied.')

            Try-Press 'steady' @((New-Button 'a' $null))
            Try-Press 'replaced' @((New-Button 'old' $refused), (New-Button 'old' $refused), (New-Button 'new' $null))
            Try-Press 'gone' @((New-Button 'old' $gone), (New-Button 'old' $gone), (New-Button 'new' $null))
            Try-Press 'never' @((New-Button 'stuck' $refused))
            Try-Press 'broken' @((New-Button 'locked' $broken))
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(
            [
                "steady=pressed;asked=a;pressed=a",
                "replaced=pressed;asked=old,new;pressed=new",
                "gone=pressed;asked=old,new;pressed=new",
                // A button that never takes the focus fails, and so does any other fault, at once. Neither is pressed.
                "never=Timed out waiting for never taking the focus.;asked=stuck,stuck,stuck,stuck,stuck,stuck;pressed=",
                "broken=Access is denied.;asked=locked;pressed="
            ],
            run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("FocusRefused; Id=never; Reason=Target element cannot receive focus.", run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Id=replaced", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationSelectionsWaitAfterThemeSwitchAndDialogReRealization()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var selectNavigation = FunctionBody(source, "function Select-Navigation(");
        var wait = selectNavigation.IndexOf("$null = Wait-ForUi {", StringComparison.Ordinal);
        var confirmed = selectNavigation.IndexOf(
            "$state.Selects -gt 0 -and $selection.Current.IsSelected", StringComparison.Ordinal);
        var retryBound = selectNavigation.IndexOf("if ($state.Selects -ge 2) { return }",
            StringComparison.Ordinal);
        var grace = selectNavigation.IndexOf(
            "([DateTime]::UtcNow - $state.LastSelectAt).TotalMilliseconds -lt 1000",
            StringComparison.Ordinal);
        var retryNote = selectNavigation.IndexOf(
            "NOTE: NavigationRetry; Id=$diagnosticId; Phase=$diagnosticPhase",
            StringComparison.Ordinal);
        var attemptTime = selectNavigation.IndexOf(
            "$state.LastSelectAt = [DateTime]::UtcNow", StringComparison.Ordinal);
        var select = selectNavigation.IndexOf("$selection.Select()", StringComparison.Ordinal);
        var completed = selectNavigation.IndexOf("$state.Selects++", select, StringComparison.Ordinal);
        var diagnostic = selectNavigation.IndexOf(
            "NavigationItemMissingFailed; Id=$diagnosticId; Phase=$diagnosticPhase",
            StringComparison.Ordinal);
        var rethrow = selectNavigation.IndexOf("\n        throw", diagnostic, StringComparison.Ordinal);
        Assert.True(wait >= 0 && confirmed > wait && retryBound > confirmed && grace > retryBound &&
            retryNote > grace && attemptTime > retryNote && select > attemptTime &&
            completed > select && diagnostic > completed &&
            rethrow > diagnostic,
            "the navigation helper must confirm selection, grace one retry, count completed selections, log the retry, and rethrow bounded failure");
        Assert.Contains("$state.RetryNoted = $true", selectNavigation, StringComparison.Ordinal);
        Assert.Contains("$state.LastSelectAt = [DateTime]::UtcNow", selectNavigation, StringComparison.Ordinal);
        Assert.Contains("NavigationSelectionFailed; Id=$diagnosticId; Phase=$diagnosticPhase; Selects=",
            selectNavigation, StringComparison.Ordinal);
        Assert.Contains("$diagnosticId = $Id -replace '[\\r\\n;]', ' '", selectNavigation, StringComparison.Ordinal);
        Assert.Contains("$diagnosticPhase = ([string] $script:phase) -replace '[\\r\\n;]', ' '",
            selectNavigation, StringComparison.Ordinal);
        var palette = FunctionBody(source, "function Assert-CommandPalette {");
        var paletteNavigation = palette.IndexOf("$navigation = By-Id 'NavigateVolumes'", StringComparison.Ordinal);
        Assert.True(paletteNavigation >= 0 &&
            palette.IndexOf("$navigation -and $navigation.GetCurrentPattern(", paletteNavigation,
                StringComparison.Ordinal) > paletteNavigation,
            "the post-command-palette selection check must retry when its navigation item is briefly missing");

        var guide = FunctionBody(source, "function Open-AboutUserGuide {");
        Assert.Contains("Select-Navigation 'NavigateSettings' 'Settings navigation'", guide,
            StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        var containerClose = journey.IndexOf(
            "Close-Dialog 'Container details' 'ContainerDetails_'", StringComparison.Ordinal);
        var imageNavigation = journey.IndexOf(
            "Select-Navigation 'NavigateImages' \"Images navigation for $theme image details\"",
            containerClose, StringComparison.Ordinal);
        var unavailablePull = journey.IndexOf(
            "Assert-ImagePullUnavailable $theme 2 $trace", imageNavigation, StringComparison.Ordinal);
        var containerNavigation = journey.IndexOf(
            "Select-Navigation 'NavigateContainers' \"Containers navigation after $theme image dialogs\"",
            unavailablePull, StringComparison.Ordinal);
        Assert.True(containerClose >= 0 && imageNavigation > containerClose &&
            unavailablePull > imageNavigation && containerNavigation > unavailablePull,
            "navigation after detail and pull dialogs must wait for the shell item to be realized");

        var syntheticStart = source.IndexOf("$phase = 'synthetic image inventory'", StringComparison.Ordinal);
        var syntheticEnd = source.IndexOf("$phase = 'image row actions name and tooltip'", syntheticStart,
            StringComparison.Ordinal);
        Assert.True(syntheticStart >= 0 && syntheticEnd > syntheticStart);
        var syntheticConnection = source[syntheticStart..syntheticEnd];
        Assert.Contains("Select-Navigation 'NavigateImages' 'Images navigation after synthetic connection'",
            syntheticConnection, StringComparison.Ordinal);
        Assert.Contains("fedcba987654", syntheticConnection, StringComparison.Ordinal);
        foreach (var prefix in new[] { "ImageDetailsAction_", "ImageCopyIdAction_",
                     "ImageCopyReferenceAction_", "ImageUsedByAction_" })
            Assert.Contains(prefix, source, StringComparison.Ordinal);
        Assert.Contains("Invoke-PointerDoubleClick", source, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ImageDetailsAction_' -Prefix -Popup", source,
            StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ImagesRowActions_' -Prefix", source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'ImageRowActions_' -Prefix", source,
            StringComparison.Ordinal);
        Assert.Contains("Double-tapping an image row did not record exactly one image-inspect.", source,
            StringComparison.Ordinal);

        var hoverStart = source.IndexOf(
            "$phase = \"image row actions hover tooltip [$hoverTheme]\"", StringComparison.Ordinal);
        var hoverEnd = source.IndexOf("$rowActions = Wait-ForUi", hoverStart, StringComparison.Ordinal);
        Assert.True(hoverStart >= 0 && hoverEnd > hoverStart);
        var hoverTransition = source[hoverStart..hoverEnd];
        Assert.Contains("Set-DialogAppearance $hoverTheme", hoverTransition, StringComparison.Ordinal);
        Assert.Contains(
            "Select-Navigation 'NavigateImages' \"Images navigation after $hoverTheme appearance\"",
            hoverTransition, StringComparison.Ordinal);
        Assert.DoesNotContain("(By-Id 'NavigateImages').GetCurrentPattern", hoverTransition,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AboutRevealWaitsForReacquiredBoundsToSettleWithoutScrolling()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForAboutRevealElement"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:lookups = 0
            function Assert-Running { }
            function By-Id([string] $Id) {
                $script:lookups++
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        AutomationId = $Id
                        IsOffscreen = $false
                        BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
                    }
                }
            }
            function Get-ViewportChain($Element) {
                [pscustomobject]@{
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            function Test-VisibleBounds($Element, $ViewportRect) {
                -not $Element.Current.IsOffscreen -and
                    -not $Element.Current.BoundingRectangle.IsEmpty
            }

            $element = Wait-ForAboutRevealElement 'AboutWslcSetupLink' `
                ([Diagnostics.Stopwatch]::StartNew()) 'About setup link' 60000
            [pscustomobject]@{
                Lookups = $script:lookups
                Id = $element.Current.AutomationId
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"About reveal wait failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("AboutWslcSetupLink",
            document.RootElement.GetProperty("Id").GetString());
        Assert.True(document.RootElement.GetProperty("Lookups").GetInt32() >= 3,
            "the About reveal check must prove bounds settle across reacquired UIA elements");
    }

    [Fact]
    public async Task SettingsAppearanceWaitsForLateLayoutResetBeforeContinuing()
    {
        var harnessPath = Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var source = File.ReadAllText(harnessPath);
        var setAppearance = FunctionBody(source, "function Set-DialogAppearance([string] $Theme) {");
        Assert.Contains("Wait-ForSettingsLayoutToSettle", setAppearance, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle", "Get-SettingsScrollPercent"],
            """
            Add-Type -AssemblyName WindowsBase
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            $script:round = 0
            $script:clock = 0
            $script:resetObserved = $false
            function By-Id([string] $Id) {
                if ($Id -ceq 'SettingsAboutDetails') {
                    $script:round++
                    if ($script:round -eq 1) {
                        [Threading.Thread]::Sleep(1100)
                    }
                }
                $top = 20
                if ($Id -ceq 'SettingsAboutDetails' -and $script:round -eq 4) {
                    $top = 40
                    $script:resetObserved = $true
                }
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(10, $top, 80, 20)
                    }
                }
            }
            function Get-SettingsScrollPattern {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        VerticallyScrollable = $true
                        VerticalScrollPercent = 0
                    }
                }
            }
            function Start-Sleep([int] $Milliseconds) {
                $script:clock += $Milliseconds
            }

            Wait-ForSettingsLayoutToSettle 'appearance layout' 250 1000 `
                -Clock { $script:clock }
            [pscustomobject]@{
                Rounds = $script:round
                ResetObserved = $script:resetObserved
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Settings layout wait failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("ResetObserved").GetBoolean());
        Assert.True(document.RootElement.GetProperty("Rounds").GetInt32() >= 9,
            "the wait must survive the late layout reset and settle across a new stable interval");
    }

    [Fact]
    public async Task AboutScreenshotHeadUsesOnlyValidatedCommittedHead()
    {
        const string valid = "1234567890abcdef1234567890abcdef12345678";
        var validScreenshot = "settings-about-expanded-1234567890ab-Behavior";
        await AssertAboutScreenshotHeadAsync($" \r\n{valid}\t\r\n", validScreenshot);

        foreach (var invalid in new[]
        {
            valid.ToUpperInvariant(),
            "1234567",
            $"{valid}\n{valid}",
            ""
        })
        {
            await AssertAboutScreenshotHeadAsync(
                invalid, null, expectExplicitFailure: true);
        }

        await AssertAboutScreenshotHeadAsync(
            null, null, expectExplicitFailure: true);
        await AssertAboutScreenshotHeadAsync(
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", null, preferGit: true);
        await AssertAboutScreenshotHeadAsync(
            valid, validScreenshot,
            redirectedHeadFile: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
    }

    private static async Task AssertAboutScreenshotHeadAsync(
        string? fileContent, string? expectedScreenshot, bool expectExplicitFailure = false,
        bool preferGit = false, string? redirectedHeadFile = null)
    {
        var payloadDirectory = Path.Combine(
            AppContext.BaseDirectory, $"AboutScreenshotHead-{Guid.NewGuid():N}");
        var toolsDirectory = Path.Combine(payloadDirectory, "tools");
        Directory.CreateDirectory(toolsDirectory);
        try
        {
            if (fileContent is not null)
                File.WriteAllText(Path.Combine(payloadDirectory, "podwin-smoke-head.txt"), fileContent);
            var redirectedPath = Path.Combine(payloadDirectory, "caller-selected-head.txt");
            if (redirectedHeadFile is not null)
                File.WriteAllText(redirectedPath, redirectedHeadFile);

            var runnerPath = Path.Combine(toolsDirectory, "Run-AboutScreenshotHead.ps1");
            File.WriteAllText(runnerPath, """
                $ErrorActionPreference = 'Stop'
                Set-StrictMode -Version Latest
                $tokens = $null
                $errors = $null
                $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                    $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
                if ($errors.Count -ne 0) { throw "Harness parse failed: $($errors -join '; ')" }
                $functionAst = $ast.Find(
                    { param($node)
                        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq 'Save-AboutScreenshotAtHead'
                    }, $true)
                if (-not $functionAst) { throw 'Save-AboutScreenshotAtHead was not found.' }
                $implementationPath = Join-Path $PSScriptRoot 'Extracted-AboutScreenshotHead.ps1'
                [IO.File]::WriteAllText($implementationPath, $functionAst.Extent.Text)
                . $implementationPath
                $EvidenceDirectory = 'behavior-test'
                $script:screenshot = $null
                function Save-DetailsScreenshot([string] $Name) { $script:screenshot = $Name }
                $expectedFailure = $env:PODWIN_EXPECT_HEAD_FAILURE -eq 'true'
                $expectedScreenshot = $env:PODWIN_EXPECT_HEAD_SCREENSHOT
                $expectedGit = $null
                if ($env:PODWIN_PREFER_GIT -eq 'true') {
                    Push-Location -LiteralPath (Join-Path $PSScriptRoot '..')
                    try {
                        & git.exe -c commit.gpgsign=false -c core.hooksPath= init -q 2>$null
                        & git.exe -c commit.gpgsign=false -c core.hooksPath= `
                            -c user.name='PodWinTest' `
                            -c user.email='test@example.invalid' `
                            commit -q --allow-empty -m test
                        $expectedGit = (& git.exe -c commit.gpgsign=false -c core.hooksPath= rev-parse --short=12 HEAD).Trim()
                    }
                    finally { Pop-Location }
                    $expectedScreenshot = "settings-about-expanded-$expectedGit-Behavior"
                }
                try {
                    Save-AboutScreenshotAtHead 'Behavior'
                    if ($expectedFailure) {
                        throw 'Save-AboutScreenshotAtHead unexpectedly accepted invalid head input.'
                    }
                    if ($script:screenshot -cne $expectedScreenshot) {
                        throw "Screenshot mismatch; Expected=$expectedScreenshot; Actual=$script:screenshot"
                    }
                    [Console]::Out.WriteLine('BEHAVIOR_PASS')
                }
                catch {
                    if (-not $expectedFailure -or
                        $_.Exception.Message -cne
                            'Could not identify the committed head for the About screenshot.') {
                        throw
                    }
                    [Console]::Out.WriteLine('EXPLICIT_FAILURE_PASS')
                }
                """);

            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
                Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };
            start.Environment["PSModulePath"] =
                Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
            start.Environment["PODWIN_HARNESS"] = Path.Combine(
                HarnessSource.ExpandedOutputPath());
            start.Environment["PODWIN_EXPECT_HEAD_FAILURE"] =
                expectExplicitFailure ? "true" : "false";
            start.Environment["PODWIN_PREFER_GIT"] = preferGit ? "true" : "false";
            start.Environment["PODWIN_EXPECT_HEAD_SCREENSHOT"] = expectedScreenshot ?? "";
            start.Environment["PODWIN_HEAD_FILE"] = redirectedPath;
            if (!preferGit)
                start.Environment["PATH"] = Path.Combine(payloadDirectory, "no-git");
            foreach (var argument in new[]
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", runnerPath
            })
                start.ArgumentList.Add(argument);

            using var process = System.Diagnostics.Process.Start(start)!;
            process.StandardInput.Close();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            var processTimeout = TimeSpan.FromSeconds(120);
            var streamTimeout = TimeSpan.FromSeconds(10);
            using var timeout = new CancellationTokenSource(processTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                try
                {
                    await process.WaitForExitAsync().WaitAsync(streamTimeout);
                }
                catch (TimeoutException)
                {
                }

                string partialOutput;
                string partialError;
                try
                {
                    await Task.WhenAll(outputTask, errorTask).WaitAsync(streamTimeout);
                    partialOutput = outputTask.IsCompletedSuccessfully
                        ? await outputTask
                        : "<stream still open>";
                    partialError = errorTask.IsCompletedSuccessfully
                        ? await errorTask
                        : "<stream still open>";
                }
                catch (Exception)
                {
                    partialOutput = outputTask.IsCompletedSuccessfully
                        ? await outputTask
                        : "<stream still open>";
                    partialError = errorTask.IsCompletedSuccessfully
                        ? await errorTask
                        : "<stream still open>";
                }
                throw new InvalidOperationException(
                    $"About screenshot head behavior test timed out after {processTimeout.TotalSeconds:0} seconds. " +
                    $"Partial stdout: {partialOutput}\nPartial stderr: {partialError}");
            }

            string output;
            string error;
            try
            {
                await Task.WhenAll(outputTask, errorTask).WaitAsync(streamTimeout);
                output = outputTask.IsCompletedSuccessfully
                    ? await outputTask
                    : "<stream still open>";
                error = errorTask.IsCompletedSuccessfully
                    ? await errorTask
                    : "<stream still open>";
            }
            catch (TimeoutException)
            {
                output = outputTask.IsCompletedSuccessfully
                    ? await outputTask
                    : "<stream still open>";
                error = errorTask.IsCompletedSuccessfully
                    ? await errorTask
                    : "<stream still open>";
                throw new InvalidOperationException(
                    $"About screenshot head behavior test stream read timed out after {streamTimeout.TotalSeconds:0} seconds. " +
                    $"Partial stdout: {output}\nPartial stderr: {error}");
            }
            Assert.True(process.ExitCode == 0, $"Output: {output}\nError: {error}");
            Assert.Contains(
                expectExplicitFailure ? "EXPLICIT_FAILURE_PASS" : "BEHAVIOR_PASS",
                output, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var path in Directory.EnumerateFiles(
                payloadDirectory, "*", SearchOption.AllDirectories))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
            Directory.Delete(payloadDirectory, recursive: true);
        }
    }

    [Fact]
    public void MinimumSettingsAboutGateRequiresExpansionToRevealSetupLinkWithoutScrolling()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var visible = FunctionBody(source,
            "function Assert-AboutSetupVisibleWithoutScroll(");
        Assert.Contains("Wait-ForAboutRevealElement 'AboutWslcSetupLink'", visible,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollIntoView", visible, StringComparison.Ordinal);
        Assert.DoesNotContain("SetFocus", visible, StringComparison.Ordinal);
        var wait = FunctionBody(source, "function Wait-ForAboutRevealElement(");
        Assert.Contains("By-Id $Id", wait, StringComparison.Ordinal);
        Assert.Contains("Get-ViewportChain $candidate", wait, StringComparison.Ordinal);
        Assert.Contains("Test-VisibleBounds $candidate $chain.Rect", wait, StringComparison.Ordinal);
        Assert.Contains("[int] $MaximumMilliseconds = 1000", wait, StringComparison.Ordinal);
        Assert.Contains("$ExpandedObserved.ElapsedMilliseconds", wait,
            StringComparison.Ordinal);
        Assert.Contains("$previousBounds.Equals($bounds)", wait, StringComparison.Ordinal);
        Assert.Contains("$stableCount -ge 3", wait, StringComparison.Ordinal);
        var attribution = FunctionBody(
            source, "function Assert-AboutPublisherAttributionVisible(");
        Assert.Contains("'AboutPublisherAttribution'", attribution, StringComparison.Ordinal);
        Assert.Contains("AboutPublisherAttribution.Text", attribution, StringComparison.Ordinal);
        Assert.Contains("PASS: AboutPublisherAttribution", attribution, StringComparison.Ordinal);

        var top = FunctionBody(source, "function Set-SettingsScrollTop {");
        Assert.Contains("Get-SettingsScrollPattern", top, StringComparison.Ordinal);
        Assert.Contains("Get-SettingsScrollPercent (Get-SettingsScrollPattern)", top,
            StringComparison.Ordinal);
        Assert.Contains("-lt 0.1", top, StringComparison.Ordinal);
        var competing = FunctionBody(
            source, "function Assert-AboutRevealHasNoCompetingAnimation {");
        Assert.Contains("StartBringIntoView", competing, StringComparison.Ordinal);
        Assert.Contains("bringExpandedAboutIntoView", competing, StringComparison.Ordinal);
        Assert.Contains("AboutContent_SizeChanged", competing, StringComparison.Ordinal);
        Assert.Contains("must bypass the generic animated bring-into-view path",
            competing, StringComparison.Ordinal);
        var resize = FunctionBody(source, "function Assert-SettingsScrollUnchangedAfterResize {");
        Assert.Contains("$beforePercent", resize, StringComparison.Ordinal);
        Assert.Contains("$transform.Resize", resize, StringComparison.Ordinal);
        Assert.Contains("$afterPercent - $beforePercent", resize, StringComparison.Ordinal);
        var sections = FunctionBody(source, "function Assert-SecondarySections(");
        Assert.Contains("'AboutCopyVersion'", sections, StringComparison.Ordinal);
        Assert.Contains("'AboutHelpGroup'", sections, StringComparison.Ordinal);
        Assert.Contains("'AboutResourcesGroup'", sections, StringComparison.Ordinal);
        Assert.Contains("'AboutLegalGroup'", sections, StringComparison.Ordinal);
        Assert.Contains("'AboutWslcSetupLink'", sections, StringComparison.Ordinal);
        Assert.Contains("if ($id -eq 'SettingsPrivacyDetails')", sections,
            StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport {\n                            By-Id $childId",
            sections, StringComparison.Ordinal);
        Assert.Contains("\"$id child $childId\" -PreserveFocus", sections,
            StringComparison.Ordinal);
        Assert.Contains("Assert-AboutRevealHasNoCompetingAnimation", sections,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-AboutSetupVisibleWithoutScroll 'Light first' $aboutExpandedObserved",
            sections, StringComparison.Ordinal);
        Assert.Contains("Assert-AboutSetupVisibleWithoutScroll 'post-resize' " +
            "$postResizeExpandedObserved", sections, StringComparison.Ordinal);
        Assert.Contains("Assert-AboutPublisherAttributionVisible $aboutExpandedObserved",
            sections, StringComparison.Ordinal);
        Assert.Contains("Save-AboutScreenshotAtHead 'Light-first'", sections,
            StringComparison.Ordinal);
        Assert.Contains("Assert-AboutSetupVisibleWithReleaseNotesOpen", sections,
            StringComparison.Ordinal);
        Assert.Contains("Set-SettingsScrollTop", sections, StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", sections, StringComparison.Ordinal);
        Assert.Contains("Assert-AboutSetupVisibleWithoutScroll $theme", sections, StringComparison.Ordinal);
        Assert.Contains("Assert-SettingsScrollUnchangedAfterResize", sections,
            StringComparison.Ordinal);
        Assert.Contains("settings-about-expanded-$theme", sections, StringComparison.Ordinal);
        var appearance = FunctionBody(source, "function Set-DialogAppearance(");
        var settingsScroll = appearance.IndexOf("Set-SettingsScrollTop", StringComparison.Ordinal);
        var picker = appearance.IndexOf(
            "By-Id 'SettingsAppearancePicker'", settingsScroll, StringComparison.Ordinal);
        Assert.True(settingsScroll >= 0 && picker > settingsScroll,
            "appearance switching must return Settings to the top before reacquiring its picker.");
        var screenshot = FunctionBody(source, "function Save-AboutScreenshotAtHead(");
        Assert.Contains("podwin-smoke-head.txt", screenshot, StringComparison.Ordinal);
        Assert.Contains(
            "throw 'Could not identify the committed head for the About screenshot.'",
            screenshot,
            StringComparison.Ordinal);
        Assert.Contains(
            "$resolvedHead -cnotmatch '^[0-9a-f]{40}$'",
            screenshot,
            StringComparison.Ordinal);
        var releaseNotes = FunctionBody(source,
            "function Assert-AboutSetupVisibleWithReleaseNotesOpen {");
        Assert.Contains("By-Id 'AboutReleaseNotes'", releaseNotes, StringComparison.Ordinal);
        Assert.Contains("$notesPattern.Expand()", releaseNotes, StringComparison.Ordinal);
        Assert.Contains("$sectionPattern.Collapse()", releaseNotes, StringComparison.Ordinal);
        Assert.Contains("Set-SettingsScrollTop", releaseNotes, StringComparison.Ordinal);
        Assert.Contains("$sectionPattern.Expand()", releaseNotes, StringComparison.Ordinal);
        Assert.Contains("Assert-AboutSetupVisibleWithoutScroll 'S4 Release notes open'",
            releaseNotes, StringComparison.Ordinal);
        Assert.Contains("$notesPattern.Collapse()", releaseNotes, StringComparison.Ordinal);
        var userScroll = FunctionBody(source,
            "function Assert-AboutRevealHonorsUserScrollWithinOneSecond {");
        Assert.Contains("$sectionPattern.Expand()", userScroll, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 750", userScroll, StringComparison.Ordinal);
        Assert.Contains(".SetScrollPercent(", userScroll, StringComparison.Ordinal);
        Assert.Contains("$stableUntil = $timer.ElapsedMilliseconds + 2000", userScroll,
            StringComparison.Ordinal);
        Assert.Contains("Settings honored user scroll within 1 s of About expansion", userScroll,
            StringComparison.Ordinal);
        var releaseNotesCall = sections.IndexOf(
            "Assert-AboutSetupVisibleWithReleaseNotesOpen", StringComparison.Ordinal);
        var userScrollCall = sections.IndexOf(
            "Assert-AboutRevealHonorsUserScrollWithinOneSecond", StringComparison.Ordinal);
        Assert.True(releaseNotesCall >= 0 && userScrollCall > releaseNotesCall);
    }

    [Fact]
    public async Task SettingsLayoutSettleScalesTimeoutAndResetsForScrollChangesBeyondTolerance()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        var settle = FunctionBody(source, "function Wait-ForSettingsLayoutToSettle(");
        Assert.Contains("$MaximumMilliseconds * $textScale", settle, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:poll = 0
            $script:clock = 0
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0 } }
            function By-Id([string] $Id) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(10, 20, 300, 400)
                } }
            }
            function Get-SettingsScrollPattern { [pscustomobject]@{} }
            function Get-SettingsScrollPercent($Scroll) {
                $script:poll++
                if ($script:poll -lt 3) { 10.0 } else { 10.1 }
            }
            function Start-Sleep([int] $Milliseconds) {
                $script:clock += 60
            }

            Wait-ForSettingsLayoutToSettle 'scaled fake layout' 80 160 -Clock { $script:clock }
            [pscustomobject]@{ Polls = $script:poll } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Scaled settle probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Polls").GetInt32() >= 6);
    }

    [Fact]
    public async Task SettingsLayoutSettleAllowsSmallScrollPercentageDrift()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:poll = 0
            $script:clock = 0
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            function By-Id([string] $Id) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(10, 20, 300, 400)
                } }
            }
            function Get-SettingsScrollPattern { [pscustomobject]@{} }
            function Get-SettingsScrollPercent($Scroll) {
                $script:poll++
                if ($script:poll -lt 3) { 10.0 } else { 10.005 }
            }
            function Start-Sleep([int] $Milliseconds) {
                $script:clock += 60
            }

            Wait-ForSettingsLayoutToSettle 'tolerant fake layout' 80 4000 -Clock { $script:clock }
            [pscustomobject]@{ Polls = $script:poll } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Tolerant settle probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(4, document.RootElement.GetProperty("Polls").GetInt32());
    }

    [Fact]
    public async Task SettingsLayoutSettleRejectsTransientEmptyBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:poll = 0
            $script:clock = 0
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0 } }
            function By-Id([string] $Id) {
                $bounds = if ($script:poll -lt 5) {
                    [System.Windows.Rect]::Empty
                } else {
                    [System.Windows.Rect]::new(10, 20, 300, 400)
                }
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $bounds } }
            }
            function Get-SettingsScrollPattern { [pscustomobject]@{} }
            function Get-SettingsScrollPercent($Scroll) { $script:poll++; 0.0 }
            function Start-Sleep([int] $Milliseconds) {
                $script:clock += 60
            }

            Wait-ForSettingsLayoutToSettle 'empty-bound fake layout' 80 4000 -Clock { $script:clock }
            [pscustomobject]@{ Polls = $script:poll } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Empty-bound settle probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Polls").GetInt32() >= 9);
    }

    [Fact]
    public async Task SettingsLayoutSettleAllowsUnrealizedAboutBoundsWithStablePicker()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:poll = 0
            $script:clock = 0
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            function By-Id([string] $Id) {
                $bounds = if ($Id -ceq 'SettingsAboutDetails') {
                    [System.Windows.Rect]::Empty
                } else {
                    [System.Windows.Rect]::new(10, 20, 300, 400)
                }
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $bounds } }
            }
            function Get-SettingsScrollPattern { [pscustomobject]@{} }
            function Get-SettingsScrollPercent($Scroll) { $script:poll++; 0.0 }
            function Start-Sleep([int] $Milliseconds) {
                $script:clock += 60
            }

            Wait-ForSettingsLayoutToSettle 'collapsed-about fake layout' 80 4000 -Clock { $script:clock }
            [pscustomobject]@{ Polls = $script:poll } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Collapsed-About settle probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Polls").GetInt32() >= 3);
    }

    [Fact]
    public async Task SettingsLayoutSettleThrowsAndDiagnosesWhenNeverStable()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:poll = 0
            $script:clock = 0
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            function By-Id([string] $Id) {
                $left = 10 + $script:poll
                [pscustomobject]@{ Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new($left, 20, 300, 400)
                } }
            }
            function Get-SettingsScrollPattern { [pscustomobject]@{} }
            function Get-SettingsScrollPercent($Scroll) { $script:poll++; 0.0 }
            function Start-Sleep([int] $Milliseconds) {
                $script:clock += 40
            }

            $thrown = $false
            $timeoutMessage = ''
            try {
                Wait-ForSettingsLayoutToSettle 'never-stable fake layout' 250 100 -Clock { $script:clock }
            } catch {
                $thrown = $true
                $timeoutMessage = $_.Exception.Message
            }
            [pscustomobject]@{
                Thrown = $thrown
                TimeoutMessage = $timeoutMessage
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Never-stable settle probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Thrown").GetBoolean());
        Assert.Contains("SettingsLayoutSettleFailed; Last=", run.Error, StringComparison.Ordinal);
        Assert.Equal(
            "never-stable fake layout did not finish laying out within 100 ms.",
            document.RootElement.GetProperty("TimeoutMessage").GetString());
    }

    [Fact]
    public async Task NavigationRetryCountsCompletedSelectionsAndWaitsForGracePeriod()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForUi", "Test-UiElementUnavailable", "Select-Navigation"],
            """
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            function Assert-Running { }
            function By-Id { param($Id) $script:item }
            $TimeoutSeconds = 4
            $script:phase = "navigation retry`nphase;unsafe"
            $script:item = [pscustomobject]@{}
            $script:item | Add-Member ScriptMethod GetCurrentPattern {
                param($Pattern)
                $script:selection
            }

            $script:selectCalls = 0
            $script:completedSelects = 0
            $script:selectTimes = [System.Collections.Generic.List[DateTime]]::new()
            $script:selection = [pscustomobject]@{
                Current = [pscustomobject]@{ IsSelected = $false }
            }
            $script:selection | Add-Member ScriptMethod Select {
                $script:selectCalls++
                $script:selectTimes.Add([DateTime]::UtcNow)
                if ($script:selectCalls -le 2) {
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                $script:completedSelects++
                $this.Current.IsSelected = $true
            }
            Select-Navigation 'NavigateImages' 'Images navigation'
            $failureCalls = $script:selectCalls
            $failureCompleted = $script:completedSelects
            $failureGapMilliseconds =
                ($script:selectTimes[1] - $script:selectTimes[0]).TotalMilliseconds

            $script:selectCalls = 0
            $script:completedSelects = 0
            $script:selectTimes = [System.Collections.Generic.List[DateTime]]::new()
            $script:selection = [pscustomobject]@{
                Current = [pscustomobject]@{ IsSelected = $false }
            }
            $script:selection | Add-Member ScriptMethod Select {
                $script:selectCalls++
                $script:selectTimes.Add([DateTime]::UtcNow)
                if ($script:selectCalls -eq 2) {
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                $script:completedSelects++
                if ($script:completedSelects -eq 2) { $this.Current.IsSelected = $true }
            }
            Select-Navigation 'NavigateImages' 'Images navigation'
            [pscustomobject]@{
                FailureCalls = $failureCalls
                FailureCompleted = $failureCompleted
                FailureGapMilliseconds = $failureGapMilliseconds
                RetryCalls = $script:selectCalls
                RetryCompleted = $script:completedSelects
                RetryGapMilliseconds = ($script:selectTimes[1] - $script:selectTimes[0]).TotalMilliseconds
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Navigation retry contract failed: {run.Output}\n{run.Error}");
        var outputLines = run.Output.ReplaceLineEndings("\n").Split(
            '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var notes = outputLines.Where(line => line.StartsWith(
            "NOTE: NavigationRetry;", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, notes.Length);
        Assert.All(notes, note => Assert.Equal(
            "NOTE: NavigationRetry; Id=NavigateImages; Phase=navigation retry phase unsafe", note));
        using var document = JsonDocument.Parse(outputLines[^1]);
        Assert.Equal(3, document.RootElement.GetProperty("FailureCalls").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("FailureCompleted").GetInt32());
        Assert.True(document.RootElement.GetProperty("FailureGapMilliseconds").GetDouble() >= 900,
            "a failed Select must still start the retry grace period without consuming the completed-call budget");
        Assert.Equal(3, document.RootElement.GetProperty("RetryCalls").GetInt32());
        Assert.Equal(2, document.RootElement.GetProperty("RetryCompleted").GetInt32());
        Assert.True(document.RootElement.GetProperty("RetryGapMilliseconds").GetDouble() >= 900,
            "the retry Select must be delayed by the approximately one-second grace period");
    }

    [Fact]
    public async Task AssertCallsTimeoutReportsTheLastObservedActualValue()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForUi", "Assert-Calls"],
            """
            $TimeoutSeconds = 1
            $script:phase = 'assert-calls timeout diagnostic'
            function Assert-Running { }
            function By-Id {
                param($Id)
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ItemStatus = 'NativeSmoke;Reads=9;Trace=observed;Theme=Dark'
                    }
                }
            }
            try {
                Assert-Calls 2 'expected'
            }
            catch {
                Write-Output "Caught=$($_.Exception.Message)"
            }
            """);

        Assert.True(run.ExitCode == 0, $"Assert-Calls diagnostic failed: {run.Output}\n{run.Error}");
        Assert.Contains("Caught=Native UI assertion timed out.", run.Output, StringComparison.Ordinal);
        Assert.Contains(
            "Expected=NativeSmoke;Reads=2;Trace=expected;Theme=; " +
            "Actual=NativeSmoke;Reads=9;Trace=observed;Theme=Dark",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task VisibleBoundsHelpersAcceptNullAutomationElements()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-VisibleBounds", "Assert-VisibleBounds"],
            """
            Add-Type -AssemblyName WindowsBase
            $viewport = [System.Windows.Rect]::new(0, 0, 100, 100)
            $visible = Test-VisibleBounds $null $viewport
            try {
                Assert-VisibleBounds $null $viewport 'null element'
                $failure = '<none>'
            }
            catch {
                $failure = $_.Exception.Message
            }
            [pscustomobject]@{ Visible = $visible; Failure = $failure } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Visible-bounds null behavior failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("Visible").GetBoolean());
        Assert.Equal(
            "null element must have positive, on-screen bounds wholly inside its viewport.",
            document.RootElement.GetProperty("Failure").GetString());

        var source = await File.ReadAllTextAsync(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        Assert.Contains(
            "[System.Windows.Automation.AutomationElement] $Element",
            FunctionBody(source, "function Test-VisibleBounds("),
            StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Automation.AutomationElement] $Element",
            FunctionBody(source, "function Assert-VisibleBounds("),
            StringComparison.Ordinal);
    }

    [Fact]
    public void SmokeScriptVisitsEveryNavigationDestination()
    {
        var script = HarnessSource.ReadOutput();
        var block = script[script.IndexOf("$destinations = [ordered]@{", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("\n    }", StringComparison.Ordinal)];
        var visited = Regex.Matches(block, @"^\s+(\w+) = '", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).Order().ToArray();
        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml"));
        var compiledMenu = shell.Descendants(ui + "NavigationViewItem")
            .Select(e => (string?)e.Attribute("AutomationProperties.AutomationId")).OfType<string>()
            .Where(id => id.StartsWith("Navigate", StringComparison.Ordinal))
            .Select(id => id["Navigate".Length..]).Append("Settings").Distinct().Order().ToArray();
        var help = Assert.Single(shell.Descendants(ui + "NavigationViewItem"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "NavigateHelp");
        Assert.Single(help.Ancestors(ui + "NavigationView.FooterMenuItems"));
        compiledMenu = compiledMenu.Where(destination => destination != "Help").ToArray();
        var visibleMenu = compiledMenu
            .Where(destination => destination != "Compose")
            .ToArray();
        Assert.Equal(visibleMenu, visited);
        Assert.Contains("Compose", compiledMenu);
        Assert.DoesNotContain("Compose", visited);
        Assert.Contains("InfoBar-Message 'AgentMcpState' 'NativeSmoke: listener unavailable (fake only).'",
            script, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxesEmptyStateTitle", script, StringComparison.Ordinal);
        Assert.DoesNotContain("AgentMcpStatus", script, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionFlyoutFitPinsRightToLeftPlacementAndSessionAnchor()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var fitBody = FunctionBody(source, "function Assert-SessionFlyoutFit(");

        Assert.Contains("$captionPlacementInvalid = if ($RightToLeft) {", fitBody, StringComparison.Ordinal);
        Assert.Contains("$captionGapDip -lt 0", fitBody, StringComparison.Ordinal);
        Assert.Matches(
            @"(?m)^\s+\[Math\]::Abs\(\$captionGapDip - 16\) -gt 2 -or\r?$",
            fitBody);

        var rtlPlacement = fitBody.IndexOf("$captionPlacementInvalid = if ($RightToLeft) {", StringComparison.Ordinal);
        var ltrRule = fitBody.IndexOf("[Math]::Abs($captionGapDip - 16) -gt 2", rtlPlacement, StringComparison.Ordinal);
        Assert.True(rtlPlacement >= 0 && ltrRule > rtlPlacement,
            "the RTL caption-gap branch must remain separate from the non-RTL 16 DIP rule");

        var rtlAnchor = fitBody.IndexOf(
            "$sessionButton = By-Id 'SessionStatusButton'", rtlPlacement + 1,
            StringComparison.Ordinal);
        var anchorPass = fitBody.IndexOf(
            "PASS: $Label SessionFlyout is anchored to the Session button in right-to-left",
            rtlAnchor, StringComparison.Ordinal);
        Assert.True(rtlAnchor > rtlPlacement && anchorPass > rtlAnchor,
            "the right-to-left anchor check must have its own unique Session button marker and PASS line");
        var rtlAnchorBlock = fitBody[fitBody.LastIndexOf("if ($RightToLeft) {", rtlAnchor,
            StringComparison.Ordinal)..anchorPass];

        Assert.Matches(
            @"(?m)^if \(\$RightToLeft\) \{\r?\n\s+\$sessionButton = By-Id 'SessionStatusButton'\r?$",
            rtlAnchorBlock);
        Assert.Matches(@"(?m)^\s+\$rtlExpectedLeadingGapDip = 16\r?$", rtlAnchorBlock);
        Assert.Matches(@"(?m)^\s+\$rtlAnchorToleranceDip = 2\r?$", rtlAnchorBlock);
        Assert.Matches(@"(?m)^\s+\$rtlVerticalToleranceDip = 16\r?$", rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+\$rtlLeadingGapDip = \(\$sessionRect\.Left - \$flyoutRect\.Left\) / " +
            @"\$scale\.Rasterization\r?$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+\$rtlVerticalGapDip = \(\$flyoutRect\.Top - \$sessionRect\.Bottom\) / " +
            @"\$scale\.Rasterization\r?$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+\$leadingEdgeAligned =\r?\n\s+\[Math\]::Abs\(\$rtlLeadingGapDip - " +
            @"\$rtlExpectedLeadingGapDip\) -le \$rtlAnchorToleranceDip\r?$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+\$belowSessionButton =\r?\n\s+\$rtlVerticalGapDip -ge 0 -and " +
            @"\$rtlVerticalGapDip -le \$rtlVerticalToleranceDip\r?$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+if \(-not \(\$leadingEdgeAligned -and \$belowSessionButton\)\) \{\r?$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+""SessionFlyoutAnchorFailed; Label=\$Label; LeadingGapDip=\$rtlLeadingGapDip; " +
            @"ExpectedLeadingGapDip=\$rtlExpectedLeadingGapDip; LeadingToleranceDip=" +
            @"\$rtlAnchorToleranceDip; VerticalGapDip=\$rtlVerticalGapDip; VerticalToleranceDip=" +
            @"\$rtlVerticalToleranceDip; FlyoutRect=\$flyoutRect; SessionRect=\$sessionRect""\r?\)$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+throw ""\$Label SessionFlyout is not anchored to the Session button in " +
            @"right-to-left\.""\r?$",
            rtlAnchorBlock);
        Assert.Matches(
            @"(?m)^\s+Write-Host ""PASS: \$Label SessionFlyout is anchored to the Session button in " +
            @"right-to-left \(LeadingGapDip=\$rtlLeadingGapDip; ExpectedLeadingGapDip=",
            fitBody);

        Assert.Contains(
            "It runs standalone; combined scenarios are not covered by this",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "system caption buttons remain unmirrored",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeSessionFlyoutWaitsForAnActionBeforeMeasuring()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var fitBody = FunctionBody(source, "function Assert-SessionFlyoutFit(");

        Assert.Matches(
            @"\$null = Wait-ForUi \{[\s\S]*?Find-VisibleSessionFlyoutElement \$actionId[\s\S]*?\} " +
            @"""\$Label SessionFlyout action button visible""",
            fitBody);
        Assert.Contains("$TimeoutSeconds = 5", fitBody, StringComparison.Ordinal);
        Assert.Contains("expected at least one of (looked for): $($actionIds -join ', ')", fitBody,
            StringComparison.Ordinal);
        Assert.Contains("found: $foundActionIdsText", fitBody, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $flyoutRect $windowRect", fitBody, StringComparison.Ordinal);
        Assert.Matches(
            @"(?m)^\s+\[Math\]::Abs\(\$captionGapDip - 16\) -gt 2 -or\r?$",
            fitBody);
        Assert.Contains(
            "$windowCaptionInsetDip = ($windowRect.Right - $captionRight) / $scale.Rasterization",
            fitBody, StringComparison.Ordinal);
        Assert.Contains("[Math]::Abs($windowRightGapDip - $expectedWindowRightGapDip) -gt 2",
            fitBody, StringComparison.Ordinal);
        const string rethrow = "if ($_.Exception.Message -cne 'Native UI assertion timed out.') { throw }";
        Assert.Contains(rethrow, fitBody, StringComparison.Ordinal);
        Assert.Contains("SessionFlyoutActionsFailed; Looked=$($actionIds -join ', '); Found=$foundActionIdsText",
            fitBody, StringComparison.Ordinal);
        var actionWait = fitBody.IndexOf("\"$Label SessionFlyout action button visible\"", StringComparison.Ordinal);
        var actionCatch = fitBody.IndexOf("catch {", actionWait, StringComparison.Ordinal);
        var timeoutRethrow = fitBody.IndexOf(rethrow, actionCatch, StringComparison.Ordinal);
        var diagnostic = fitBody.IndexOf("[Console]::Error.WriteLine(", actionCatch, StringComparison.Ordinal);
        var throwNoAction = fitBody.IndexOf("throw \"$Label SessionFlyout shows no action button to measure;",
            actionCatch, StringComparison.Ordinal);
        var timeoutRestore = fitBody.IndexOf("$TimeoutSeconds = $actionTimeoutSeconds", StringComparison.Ordinal);
        Assert.True(actionCatch > 0 && timeoutRethrow > actionCatch && diagnostic > timeoutRethrow &&
            throwNoAction > diagnostic && timeoutRestore > throwNoAction);
    }

    [Fact]
    public void MinimumSizeSessionFlyoutReopensOnceAfterForegroundLoss()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var fitBody = FunctionBody(source, "function Assert-SessionFlyoutFit(");

        Assert.Contains("$flyoutReopened = $false", fitBody, StringComparison.Ordinal);
        Assert.Equal(1, fitBody.Split("Open-SessionFlyout").Length - 1);
        Assert.Equal(1, fitBody.Split("Restore-PodWinForeground").Length - 1);
        var keptForeground = fitBody.IndexOf(
            "if ($foreground -eq $process.MainWindowHandle) {", StringComparison.Ordinal);
        var keptForegroundDiagnostic = fitBody.IndexOf(
            "SessionFlyoutClosedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened",
            keptForeground, StringComparison.Ordinal);
        var focusLossDiagnostic = fitBody.IndexOf(
            "FlyoutDismissedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened",
            keptForeground, StringComparison.Ordinal);
        var keptForegroundBranch = fitBody[keptForeground..focusLossDiagnostic];
        var keptForegroundThrow = keptForegroundBranch.IndexOf(
            "throw \"$Label SessionFlyout closed while measuring.\"", StringComparison.Ordinal);
        Assert.True(keptForeground > 0 && keptForegroundDiagnostic > keptForeground &&
            focusLossDiagnostic > keptForegroundDiagnostic && keptForegroundThrow > 0);
        Assert.Contains("$foregroundClass = $foregroundClass -replace '[\\x00-\\x1F\\x7F;]', '_'",
            fitBody, StringComparison.Ordinal);
        Assert.Contains("FlyoutDismissedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened",
            fitBody, StringComparison.Ordinal);

        var alreadyUsed = fitBody.IndexOf(
            "if ($flyoutReopened) { throw \"$Label SessionFlyout closed while measuring.\" }",
            StringComparison.Ordinal);
        var markReopened = fitBody.IndexOf("$flyoutReopened = $true", StringComparison.Ordinal);
        var restore = fitBody.IndexOf("Restore-PodWinForeground", StringComparison.Ordinal);
        var reopen = fitBody.IndexOf("Open-SessionFlyout", StringComparison.Ordinal);
        Assert.True(alreadyUsed > 0 && markReopened > alreadyUsed && restore > markReopened && reopen > restore);
    }

    [Fact]
    public void MinimumSizeSessionFlyoutIsMeasuredInsideTheWindowAndItsScrollViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.DoesNotContain("connectMustBeVisible", source, StringComparison.Ordinal);

        var measure = FunctionBody(source, "function Measure-PageLayout(");
        var open = measure.IndexOf("Open-SessionFlyout", StringComparison.Ordinal);
        var fit = measure.IndexOf("Assert-SessionFlyoutFit \"$Destination session flyout\"", StringComparison.Ordinal);
        var close = measure.IndexOf("Close-SessionFlyout", open + 1, StringComparison.Ordinal);
        Assert.True(open > 0 && fit > open && close > fit,
            "Measure-PageLayout must open the session flyout, fit-check it, and then close it");
        Assert.Contains("(Test-RectInside $flyoutBounds $viewport)", measure, StringComparison.Ordinal);

        var fitBody = FunctionBody(source, "function Assert-SessionFlyoutFit(");
        Assert.Contains(
            "'ConnectButton', 'SwitchSessionButton', 'ObserveOwnedSessionButton', 'DisconnectButton', 'CreateOwnedSessionButton'",
            fitBody, StringComparison.Ordinal);
        Assert.Contains("'ReconnectOwnedSessionButton', 'DiscoverButton', 'TerminateOwnedSessionButton'", fitBody, StringComparison.Ordinal);
        Assert.Contains("'SessionCapabilityText', 'SessionFlyoutGuidance'", fitBody, StringComparison.Ordinal);
        Assert.Contains("$checked[$actionId] = $action", fitBody, StringComparison.Ordinal);
        Assert.Contains("$checked.Count -gt 1", fitBody, StringComparison.Ordinal);
        Assert.Contains("foreach ($id in $checked.Keys) {", fitBody, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.ScrollPattern]::Pattern", fitBody, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $bounds $viewer.Current.BoundingRectangle", fitBody, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionFlyoutContentWidth $Label", fitBody, StringComparison.Ordinal);

        var widthBody = FunctionBody(source, "function Assert-SessionFlyoutContentWidth(");
        Assert.Contains("Find-VisibleSessionFlyoutElement 'SessionPicker'", widthBody, StringComparison.Ordinal);
        Assert.Contains("Find-VisibleSessionFlyoutElement 'SessionFlyout'", widthBody, StringComparison.Ordinal);
        Assert.Contains("Find-VisibleSessionFlyoutElement 'SessionFlyoutScroll'", widthBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Find-VisibleSessionFlyoutElement 'DiscoverButton'", widthBody, StringComparison.Ordinal);
        Assert.Contains("$pickerCapDip = $contentCapDip + 0.5", widthBody, StringComparison.Ordinal);
        Assert.Contains("$pickerDip -gt $pickerCapDip", widthBody, StringComparison.Ordinal);
        Assert.Contains("$contentCapDip = 420.0", widthBody, StringComparison.Ordinal);
        Assert.Contains("$contentMeasuredCapDip = $contentCapDip + 0.5", widthBody, StringComparison.Ordinal);
        Assert.Contains("$contentDip -gt $contentMeasuredCapDip", widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterChromeMinPerSideDip = 16.0", widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterChromeMaxPerSideDip = 20.0", widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterChromeSymmetryToleranceDip = [Math]::Max(1.0, 2 / $scale)", widthBody, StringComparison.Ordinal);
        Assert.Contains("$widthToleranceDip = 1.0", widthBody, StringComparison.Ordinal);
        Assert.Contains(
            "$presenterBorderPaddingLeftDip = ($contentRect.Left - $presenterRect.Left) / $scale",
            widthBody, StringComparison.Ordinal);
        Assert.Contains(
            "$presenterBorderPaddingRightDip = ($presenterRect.Right - $contentRect.Right) / $scale",
            widthBody, StringComparison.Ordinal);
        Assert.Contains(
            "$presenterBorderPaddingDip = $presenterBorderPaddingLeftDip + $presenterBorderPaddingRightDip",
            widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterBorderPaddingLeftDip -lt $presenterChromeMinPerSideDip", widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterBorderPaddingRightDip -lt $presenterChromeMinPerSideDip", widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterBorderPaddingLeftDip -gt $presenterChromeMaxPerSideDip", widthBody, StringComparison.Ordinal);
        Assert.Contains("$presenterBorderPaddingRightDip -gt $presenterChromeMaxPerSideDip", widthBody, StringComparison.Ordinal);
        Assert.Contains(
            "[Math]::Abs($presenterBorderPaddingLeftDip - $presenterBorderPaddingRightDip) -gt $presenterChromeSymmetryToleranceDip",
            widthBody, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(
            widthBody,
            @"^\s*\$presenterAllowanceDip = \$contentCapDip \+ \$presenterBorderPaddingDip\s*$",
            RegexOptions.Multiline));
        Assert.Single(Regex.Matches(
            widthBody,
            @"^\s*\$presenterAllowanceDip\s*(?:[+\-*/%]?=|\+\+|--)",
            RegexOptions.Multiline));
        Assert.Contains("""[Console]::Error.WriteLine("SessionFlyoutContentWidthFailed; $widthDetails")""", widthBody, StringComparison.Ordinal);
        Assert.Contains("""[Console]::Error.WriteLine("SessionFlyoutPickerWidthFailed; $widthDetails")""", widthBody, StringComparison.Ordinal);
        Assert.Contains("""[Console]::Error.WriteLine("SessionFlyoutChromeWidthFailed; $widthDetails")""", widthBody, StringComparison.Ordinal);
        Assert.Contains("""[Console]::Error.WriteLine("SessionFlyoutPresenterWidthFailed; $widthDetails")""", widthBody, StringComparison.Ordinal);
        Assert.Contains(
            "BorderPaddingDip=$presenterBorderPaddingDip",
            widthBody, StringComparison.Ordinal);
        Assert.Contains("WidthToleranceDip=$widthToleranceDip", widthBody, StringComparison.Ordinal);
        Assert.Contains(
            "SymmetryToleranceDip=$presenterChromeSymmetryToleranceDip",
            widthBody, StringComparison.Ordinal);
        Assert.DoesNotContain("(2 * 16) + 1", widthBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("18", "420", "18", "420", "PASS", "")]
    [InlineData("17", "420", "18", "420", "PASS", "")]
    [InlineData("18", "420.5", "18", "420.5", "PASS", "")]
    [InlineData("18", "421", "18", "420", "THROW Probe SessionFlyout content is 421 DIP wide", "SessionFlyoutContentWidthFailed;")]
    [InlineData("18", "420", "18", "421", "THROW Probe SessionPicker is 421 DIP wide", "SessionFlyoutPickerWidthFailed;")]
    [InlineData("15", "420", "18", "420", "THROW Probe SessionFlyout presenter chrome is implausible", "SessionFlyoutChromeWidthFailed;")]
    [InlineData("18", "420", "15", "420", "THROW Probe SessionFlyout presenter chrome is implausible", "SessionFlyoutChromeWidthFailed;")]
    [InlineData("20.75", "420", "20", "420", "THROW Probe SessionFlyout presenter chrome is implausible", "SessionFlyoutChromeWidthFailed;")]
    [InlineData("20", "420", "20.75", "420", "THROW Probe SessionFlyout presenter chrome is implausible", "SessionFlyoutChromeWidthFailed;")]
    [InlineData("16.5", "420", "19", "420", "THROW Probe SessionFlyout presenter chrome is implausible", "SessionFlyoutChromeWidthFailed;")]
    [InlineData("18", "420", "19.3", "420", "PASS", "")]
    [InlineData("17.5", "420", "19.6", "420", "THROW Probe SessionFlyout presenter chrome is implausible", "SessionFlyoutChromeWidthFailed;")]
    public async Task SessionFlyoutFitWidthGuardsRunAsExecutedControlFlow(
        string leftChromeDip, string contentDip, string rightChromeDip, string pickerDip,
        string expectedResult, string expectedDiagnostic)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-SessionFlyoutContentWidth"],
            $$"""
            Add-Type -Namespace PodWinSmoke -Name FlyoutDpi -MemberDefinition 'public static uint GetDpiForWindow(System.IntPtr window) { return 144; }'
            $process = [pscustomobject]@{ MainWindowHandle = [IntPtr]::Zero }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            $fixtureScale = 1.5
            $presenterLeft = 100 * $fixtureScale
            $contentLeft = $presenterLeft + {{leftChromeDip}} * $fixtureScale
            $contentRight = $contentLeft + {{contentDip}} * $fixtureScale
            $presenterRight = $contentRight + {{rightChromeDip}} * $fixtureScale
            $pickerRight = $contentLeft + {{pickerDip}} * $fixtureScale
            $rects = @{
                SessionFlyout = [pscustomobject]@{ Left = $presenterLeft; Right = $presenterRight; Width = $presenterRight - $presenterLeft }
                SessionFlyoutScroll = [pscustomobject]@{ Left = $contentLeft; Right = $contentRight; Width = $contentRight - $contentLeft }
                SessionPicker = [pscustomobject]@{ Left = $contentLeft; Right = $pickerRight; Width = $pickerRight - $contentLeft }
            }
            function Find-VisibleSessionFlyoutElement([string] $AutomationId) {
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $rects[$AutomationId] } }
            }
            try { Assert-SessionFlyoutContentWidth 'Probe'; 'RESULT=PASS' } catch { "RESULT=THROW $($_.Exception.Message)" }
            """);

        Assert.True(run.ExitCode == 0, $"Session flyout width probe failed: {run.Output}\n{run.Error}");
        Assert.Contains($"RESULT={expectedResult}", run.Output, StringComparison.Ordinal);
        var diagnostics = Regex.Matches(run.Error, @"SessionFlyout\w+WidthFailed;").Select(match => match.Value).ToArray();
        if (expectedDiagnostic.Length == 0)
            Assert.Empty(diagnostics);
        else
            Assert.Equal(new[] { expectedDiagnostic }, diagnostics);
    }

    [Fact]
    public async Task SessionFlyoutFitSymmetryToleranceIsRoundingAware()
    {
        var astRun = await RunExtractedHarnessFunctionsAsync(
            ["Assert-SessionFlyoutContentWidth"],
            """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $function = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Assert-SessionFlyoutContentWidth'
            }, $true)
            $assignments = @($function.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                $node.Left.VariablePath.UserPath -ceq 'presenterChromeSymmetryToleranceDip'
            }, $true))
            if ($assignments.Count -ne 1) { throw 'Expected one symmetry tolerance assignment.' }
            if ($assignments[0].Right.Extent.Text -cne '[Math]::Max(1.0, 2 / $scale)') {
                throw "Unexpected symmetry tolerance expression: $($assignments[0].Right.Extent.Text)"
            }
            $scaleAssignments = @($function.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                $node.Left.VariablePath.UserPath -ceq 'scale'
            }, $true))
            if ($scaleAssignments.Count -ne 1) { throw 'Expected one scale assignment.' }
            if ($scaleAssignments[0].Extent.StartOffset -ge $assignments[0].Extent.StartOffset) {
                throw 'The scale must be resolved before the symmetry tolerance.'
            }
            $scale = 1.5
            $tolerance = [scriptblock]::Create(
                '$scale = 1.5; $presenterChromeSymmetryToleranceDip = ' +
                $assignments[0].Right.Extent.Text +
                '; [double]$presenterChromeSymmetryToleranceDip').Invoke()[0]
            if ([Math]::Abs(1.33) -gt $tolerance) { throw '1.33 DIP must pass at scale 1.5.' }
            if ([Math]::Abs(2.1) -le $tolerance) { throw '2.1 DIP must fail at scale 1.5.' }
            'RESULT=PASS'
            """);
        Assert.True(astRun.ExitCode == 0, $"S-197-a AST probe failed: {astRun.Output}\n{astRun.Error}");
        Assert.Contains("RESULT=PASS", astRun.Output, StringComparison.Ordinal);

        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var mutantSource = source.Replace(
            "$presenterChromeSymmetryToleranceDip = [Math]::Max(1.0, 2 / $scale)",
            "$presenterChromeSymmetryToleranceDip = 3.0",
            StringComparison.Ordinal);
        var mutantPath = Path.Combine(Path.GetTempPath(), $"PodWin-SessionFlyoutFit-{Guid.NewGuid():N}.ps1");
        try
        {
            File.WriteAllText(mutantPath, mutantSource);
            var mutant = await RunExtractedHarnessFunctionsAsync(
                ["Assert-SessionFlyoutContentWidth"],
                """
                Add-Type -Namespace PodWinSmoke -Name FlyoutDpi -MemberDefinition 'public static uint GetDpiForWindow(System.IntPtr window) { return 144; }'
                $process = [pscustomobject]@{ MainWindowHandle = [IntPtr]::Zero }
                function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
                $presenterLeft = 100 * 1.5
                $contentLeft = $presenterLeft + 18 * 1.5
                $contentRight = $contentLeft + 420 * 1.5
                $presenterRight = $contentRight + 20.5 * 1.5
                $pickerRight = $contentLeft + 420 * 1.5
                $rects = @{
                    SessionFlyout = [pscustomobject]@{ Left = $presenterLeft; Right = $presenterRight; Width = $presenterRight - $presenterLeft }
                    SessionFlyoutScroll = [pscustomobject]@{ Left = $contentLeft; Right = $contentRight; Width = $contentRight - $contentLeft }
                    SessionPicker = [pscustomobject]@{ Left = $contentLeft; Right = $pickerRight; Width = $pickerRight - $contentLeft }
                }
                function Find-VisibleSessionFlyoutElement([string] $AutomationId) {
                    [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $rects[$AutomationId] } }
                }
                try { Assert-SessionFlyoutContentWidth 'Mutant'; 'RESULT=PASS' } catch { "RESULT=THROW $($_.Exception.Message)" }
                """,
                harnessPath: mutantPath);
            Assert.DoesNotContain("RESULT=PASS", mutant.Output, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(mutantPath);
        }
    }

    [Fact]
    public void MinimumSizeHarnessRunsTheDefaultFixtureAloneAndRejectsMaximize()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        const string rejection = "if ($MinimumSize -and $Maximize) { throw 'MinimumSize cannot be combined with Maximize.' }";
        Assert.Equal(1, source.Split(rejection).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var check = source.IndexOf(rejection, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < check && check < launch);
        Assert.DoesNotMatch(@"if \(\$MinimumSize\) \{ \$startInfo\.Arguments", source);
        Assert.Contains("if ($Volumes) { $startInfo.Arguments = '--native-smoke-volumes' }",
            source, StringComparison.Ordinal);
        Assert.Contains("[switch] $Maximize,", source, StringComparison.Ordinal);
        Assert.DoesNotContain("if ($Volumes -and $Maximize)", source, StringComparison.Ordinal);

        var measure = source.IndexOf("if ($MinimumSize) { Measure-PageLayout $destination $destinations[$destination] }",
            StringComparison.Ordinal);
        var connectedToolbar = source.IndexOf("Assert-MinimumSizeContainerToolbar", measure, StringComparison.Ordinal);
        var passReturn = source.IndexOf(
            "Write-Host 'PASS: minimum-size layout measured on all destinations and the connected Containers toolbar.'",
            connectedToolbar, StringComparison.Ordinal);
        var themes = source.IndexOf("foreach ($theme in 'Light', 'Dark') {", passReturn, StringComparison.Ordinal);
        Assert.True(measure >= 0 && measure < connectedToolbar &&
            connectedToolbar < passReturn && passReturn < themes);
    }

    [Fact]
    public void MinimumSizeMeasurementKeepsTheFlyoutClosedPageHeightAndAspectGate()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");

        var measure = FunctionBody(source, "function Measure-PageLayout(");
        var height = measure.IndexOf("$pageHeight = Wait-ForStableHeight $frame \"$Destination page height with the session flyout closed\"",
            StringComparison.Ordinal);
        var open = measure.IndexOf("Open-SessionFlyout", StringComparison.Ordinal);
        var gate = measure.IndexOf("if (-not ($pageHeight / $windowHeight -gt 0.5)) {", StringComparison.Ordinal);
        Assert.True(height > 0 && open > height && gate > open,
            "the page height must be measured with the flyout closed, before the flyout is opened, and gated afterwards");
        Assert.Contains("$headerBottom = $description.Current.BoundingRectangle.Bottom", measure, StringComparison.Ordinal);
        Assert.Contains("$snapshot.Current.BoundingRectangle.Top - $headerBottom", measure, StringComparison.Ordinal);
        Assert.Contains("if (-not $description -or -not $snapshot) { return $null }", measure, StringComparison.Ordinal);
        Assert.DoesNotContain("(By-Name $Sentinel).Current.BoundingRectangle.Top", measure, StringComparison.Ordinal);
        Assert.Contains("The Frame has no UIA peer.", measure, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Id 'PageContent'", measure, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $snapshot $viewport \"$Destination status row (flyout closed)\"",
            measure, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $sentinelElement $viewport \"$Destination readiness marker (flyout closed)\"",
            measure, StringComparison.Ordinal);

        var resize = FunctionBody(source, "function Set-MinimumWindow {");
        Assert.Contains("$transform.Resize(1, 1)", resize, StringComparison.Ordinal);
        Assert.Contains("if ([Math]::Abs($ratio / (900 / 640) - 1) -gt 0.03) {", resize, StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeChecksTheNarrowContainerToolbarEdgesInLightAndDark()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var alignment = FunctionBody(source, "function Assert-ContainerToolbarAlignment(");

        Assert.Contains("$rightDeltaDip -gt 1", alignment, StringComparison.Ordinal);
        Assert.Contains("$leftDeltaDip -gt 1", alignment, StringComparison.Ordinal);
        Assert.Contains("$heightDeltaDip -gt 1", alignment, StringComparison.Ordinal);
        Assert.Contains("$comboBoxAutomationInsetDip = 4", alignment, StringComparison.Ordinal);
        Assert.Contains("$visibleSortRect.Right - $refreshRect.Right", alignment, StringComparison.Ordinal);
        Assert.Contains("$visibleSortRect.Height - $refreshRect.Height", alignment, StringComparison.Ordinal);
        Assert.Contains("$runningRect.Left - $filterRect.Left", alignment, StringComparison.Ordinal);
        var largeInventory = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains("if ($MinimumSize) {\n        foreach ($toolbarTheme in 'Light', 'Dark') {",
            largeInventory, StringComparison.Ordinal);
        Assert.Contains("$toolbarResult = Assert-ContainerToolbarAlignment $toolbarTheme", largeInventory,
            StringComparison.Ordinal);
        Assert.Contains("if ($toolbarResult.Failed) {", largeInventory, StringComparison.Ordinal);
        Assert.Contains("The $toolbarTheme LargeInventory Containers toolbar failed",
            largeInventory, StringComparison.Ordinal);
        Assert.Contains("Set-DialogAppearance 'Light'", largeInventory, StringComparison.Ordinal);
        Assert.Equal(1, source.Split("Assert-ContainerToolbarAlignment $toolbarTheme").Length - 1);
    }

    [Fact]
    public void InventoryHeaderAlignmentMeasuresTheWholeVolumeActionsCellAndMirroredOrder()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var alignment = FunctionBody(source, "function Assert-InventoryHeaderColumnsAligned(");
        var edgeDeltas = FunctionBody(source, "function Get-InventoryHeaderEdgeDeltas(");

        Assert.Contains(
            "Prefix = 'VolumesRowActionsCell_';\n" +
            "                   DetailsCell = Find-DescendantByIdPrefix $Row 'VolumesRowDetails_';\n" +
            "                   MoreCell = Find-DescendantByIdPrefix $Row 'VolumesRowActions_'; Label = 'Actions'",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("RightCell =", alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$edgeDeltas = Get-InventoryHeaderEdgeDeltas $headerBounds $cellBounds",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$leadingDelta = if ($RightToLeft) {\n" +
            "        [Math]::Abs($HeaderBounds.Right - $CellBounds.Right)\n" +
            "    } else {\n" +
            "        [Math]::Abs($HeaderBounds.Left - $CellBounds.Left)\n" +
            "    }",
            edgeDeltas, StringComparison.Ordinal);
        Assert.Contains(
            "$trailingDelta = if ($RightToLeft) {\n" +
            "        [Math]::Abs($HeaderBounds.Left - $CellBounds.Left)\n" +
            "    } else {\n" +
            "        [Math]::Abs($HeaderBounds.Right - $CellBounds.Right)\n" +
            "    }",
            edgeDeltas,
            StringComparison.Ordinal);
        Assert.Contains("if ($leadingDelta -gt 2 -or $trailingDelta -gt 2)", alignment,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($RightToLeft -and $detailsBounds.Left -lt $moreBounds.Right - 2)",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "if (-not $RightToLeft -and $detailsBounds.Right -gt $moreBounds.Left + 2)",
            alignment, StringComparison.Ordinal);
        Assert.Contains("InventoryActionsOrderFailed; Header=$HeaderId; Direction=RightToLeft",
            alignment, StringComparison.Ordinal);
        Assert.Contains("InventoryActionsOrderFailed; Header=$HeaderId; Direction=LeftToRight",
            alignment, StringComparison.Ordinal);
        Assert.Contains("MEASURED: Inventory actions; Header=$HeaderId; HeaderBounds=$headerBounds; " +
            "CellBounds=$cellBounds; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds",
            alignment, StringComparison.Ordinal);
    }

    [Fact]
    public void InventoryHeaderAlignmentUsesStableRowCellAutomationIds()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var alignment = FunctionBody(source, "function Assert-InventoryHeaderColumnsAligned(");

        Assert.DoesNotContain("$texts[", alignment, StringComparison.Ordinal);
        Assert.Contains(
            "if ($HeaderId -ceq 'ImageInventoryHeader') {\n" +
            "        $script:imageHeaderLineHeights = @{}\n" +
            "        $imageHeaderLineHeights = @{}",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$script:imageHeaderLineHeights = @{}\n    }\n" +
            "    if ($HeaderId -ceq 'ImageInventoryHeader')",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("if (-not $script:imageHeaderLineHeights)", alignment,
            StringComparison.Ordinal);
        Assert.Contains(
            "$column.Cell = Wait-ForUi {\n                Find-DescendantByIdPrefix $Row $column.Prefix\n" +
            "            } \"$($column.Label) inventory row cell\"",
            alignment, StringComparison.Ordinal);
        foreach (var prefix in new[]
        {
            ImageRowKeys.RepositoryCellPrefix,
            ImageRowKeys.TagCellPrefix,
            ImageRowKeys.IdCellPrefix,
            ImageRowKeys.CreatedCellPrefix,
            ImageRowKeys.SizeCellPrefix,
            ImageRowKeys.UsageCellPrefix,
            ImageRowKeys.ActionsPrefix,
            VolumeRowKeys.NameCellPrefix,
            VolumeRowKeys.DriverCellPrefix,
            VolumeRowKeys.ScopeCellPrefix,
            VolumeRowKeys.MountpointCellPrefix,
            VolumeRowKeys.SizeCellPrefix,
            VolumeRowKeys.ActionsCellPrefix,
        })
            Assert.Contains($"Prefix = '{prefix}'", alignment,
                StringComparison.Ordinal);
    }

    [Fact]
    public void ImagesVisibleRowMinimumUsesViewportAndOnscreenActionProof()
    {
        var source = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var assertion = FunctionBody(source, "function Assert-ImageRealizedRowMinimum(");

        Assert.Contains("Get-RealizedListItems $List", assertion, StringComparison.Ordinal);
        Assert.Contains(
            "$viewport = $List.Current.BoundingRectangle",
            assertion, StringComparison.Ordinal);
        Assert.Contains("Test-VisibleBounds $_ $viewport", assertion, StringComparison.Ordinal);
        Assert.Contains(
            $"Find-DescendantByIdPrefix $row '{ImageRowKeys.ActionsPrefix}'",
            assertion, StringComparison.Ordinal);
        Assert.Contains("Test-VisibleBounds $action $viewport", assertion,
            StringComparison.Ordinal);
        Assert.Contains("Rows = $visibleRows", assertion, StringComparison.Ordinal);
        Assert.Contains("$visibleRows.Count -ge $Minimum", assertion, StringComparison.Ordinal);
        Assert.Contains(
            "if ($visibleRows.Count -ge $Minimum -and $visibleAction) {",
            assertion, StringComparison.Ordinal);
        Assert.Contains("TextScale=", assertion, StringComparison.Ordinal);
        Assert.DoesNotContain("Text200", assertion, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(source,
            @"Assert-ImageRealizedRowMinimum \$imageList \d+ '[^']+'",
            RegexOptions.CultureInvariant));
        Assert.DoesNotContain("LargeInventory Images Text200", source, StringComparison.Ordinal);
        var largeInventory = FunctionBody(source, "function Assert-LargeInventory {");
        var imagesStart = largeInventory.IndexOf(
            "$script:phase = 'images unchanged refresh retention'",
            StringComparison.Ordinal);
        Assert.True(imagesStart >= 0, "The Images region of Assert-LargeInventory was not found.");
        Assert.DoesNotContain(
            "900x640 Text200",
            largeInventory[imagesStart..],
            StringComparison.Ordinal);
    }

    [Fact]
    public void ImageInventoryRowLookupsResolveTheListItemInsteadOfACell()
    {
        var source = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");

        Assert.DoesNotContain("By-Name 'smoke'", source, StringComparison.Ordinal);
        Assert.Equal(7, Regex.Count(
            source, @"Find-RowByText \$\w+ 'smoke'", RegexOptions.CultureInvariant));
        var humanTrial = FunctionBody(source, "function Open-HumanSandboxTrialConsent {");
        Assert.Contains("Find-RowByText $imageList 'smoke'", humanTrial, StringComparison.Ordinal);
        var openTagDialog = FunctionBody(source, "function Open-ImageTagDialog(");
        var realizedRow = FunctionBody(source, "function Find-RealizedImageRow(");
        Assert.Contains("foreach ($item in Get-RealizedListItems $List)", realizedRow, StringComparison.Ordinal);
        Assert.Contains("if ((Get-RowTexts $item) -contains $Repository) { return $item }", realizedRow,
            StringComparison.Ordinal);
        // The list keeps only the rows near its view, so the row is looked for by scrolling, and it is brought into view.
        var rowSearch = FunctionBody(source, "function Find-ImageRowByRepository(");
        Assert.Contains("foreach ($percent in 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100)", rowSearch,
            StringComparison.Ordinal);
        Assert.Contains("$scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $percent)",
            rowSearch, StringComparison.Ordinal);
        Assert.Contains("$item = Find-ImageRowByRepository 'smoke'", openTagDialog, StringComparison.Ordinal);
        Assert.Contains("Scroll-ElementIntoView $item 'the source image row'", openTagDialog, StringComparison.Ordinal);
        Assert.Contains("Find-DescendantByIdPrefix $item 'ImagesRowActions_' -IncludeOffscreen", openTagDialog,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader' $imageList $imageRow",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void StartupHarnessUsesDisconnectedPageStateForHiddenToolbars()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var cancelStart = source.IndexOf("$phase = 'connection consent cancel'", StringComparison.Ordinal);
        var cancelEnd = source.IndexOf("$phase = 'confirmed fake inventory'", cancelStart, StringComparison.Ordinal);
        Assert.True(cancelStart >= 0 && cancelEnd > cancelStart);
        var canceled = source[cancelStart..cancelEnd];
        Assert.Contains("Assert-Calls 0 $startupTrace", canceled, StringComparison.Ordinal);
        Assert.Contains(
            "foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton')",
            canceled, StringComparison.Ordinal);
        Assert.Contains("Wait-ForUiOptional { By-Id $toolbarId } 1000", canceled, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-ForUi { By-Id 'RefreshButton' }", canceled, StringComparison.Ordinal);

        var minimumStart = source.IndexOf(
            "if ($MinimumSize -and $destination -eq 'Containers')", StringComparison.Ordinal);
        var minimumEnd = source.IndexOf("elseif (-not $Maximize", minimumStart, StringComparison.Ordinal);
        Assert.True(minimumStart >= 0 && minimumEnd > minimumStart);
        var disconnectedMinimum = source[minimumStart..minimumEnd];
        Assert.Contains("ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton",
            disconnectedMinimum, StringComparison.Ordinal);
        Assert.Contains("Wait-ForUiOptional { By-Id $toolbarId } 1000", disconnectedMinimum,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-ContainerToolbarAlignment", disconnectedMinimum,
            StringComparison.Ordinal);

        var pseudo = FunctionBody(source, "function Assert-PseudoLocaleJourney(");
        Assert.Contains("Volumes = 'VolumesEmptyStateTitle'; Networks = 'NetworksEmptyStateTitle'",
            pseudo, StringComparison.Ordinal);
        Assert.DoesNotContain("Networks = 'NetworksSearch'", pseudo, StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeControlReachabilityCoversEveryInteractiveControlInBothSessionStates()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");

        var measure = FunctionBody(source, "function Measure-PageLayout(");
        var closedCheck = measure.IndexOf("Assert-ControlReachability $Destination 'flyout-closed'", StringComparison.Ordinal);
        var openFlyout = measure.IndexOf("Open-SessionFlyout", StringComparison.Ordinal);
        Assert.True(closedCheck > 0 && openFlyout > closedCheck,
            "Measure-PageLayout must check control reachability with the session flyout closed, before it is opened");

        var reach = FunctionBody(source, "function Assert-ControlReachability(");
        var element = FunctionBody(source, "function Measure-Reachability(");
        var chain = FunctionBody(source, "function Get-ViewportChain(");
        var inputs = reach + element + chain;
        Assert.Contains("foreach ($type in $types::Button, $types::ComboBox, $types::Edit, $types::CheckBox, $types::Hyperlink,\n" +
            "            $types::ListItem, $types::DataItem, $types::RadioButton) {", reach, StringComparison.Ordinal);

        // The single enumeration is never truncated; exceeding the only remaining cap (5000) must throw before any measurement.
        Assert.Equal(1, reach.Split("$found = ").Length - 1);
        Assert.Contains("$safetyCap = 5000", reach, StringComparison.Ordinal);
        Assert.DoesNotContain("$cap", reach, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"-First|\[0\.\.", reach);
        var capCheck = reach.IndexOf("if ($found.Count -gt $safetyCap) {", StringComparison.Ordinal);
        var capThrow = reach.IndexOf("throw \"$Destination ($State) enumerated more than $safetyCap controls; reachability cannot be proven.\"", StringComparison.Ordinal);
        var measuring = reach.IndexOf("$failures = [System.Collections.Generic.List[string]]::new()", StringComparison.Ordinal);
        Assert.True(capCheck > 0 && capThrow > capCheck && capThrow < measuring,
            "The safety cap must throw ControlReachabilityFailed before any element is measured.");
        Assert.Contains("[Console]::Error.WriteLine(\"ControlReachabilityFailed; $Destination ($State); enumerated $($found.Count) elements, above the safety cap of $safetyCap.\")",
            reach, StringComparison.Ordinal);

        // Each element is bounded by the window intersected with every ancestor viewer, before and after ScrollIntoView.
        Assert.Contains("$rect = $window.Current.BoundingRectangle", chain, StringComparison.Ordinal);
        Assert.Contains("while ($parent -and -not [System.Windows.Automation.Automation]::Compare($parent, $window)) {", chain, StringComparison.Ordinal);
        Assert.Contains("$viewers.Add($parent)", chain, StringComparison.Ordinal);
        Assert.Contains("$rect = [System.Windows.Rect]::Intersect($rect, $parent.Current.BoundingRectangle)", chain, StringComparison.Ordinal);
        Assert.Contains("$parent = $walker.GetParent($parent)", chain, StringComparison.Ordinal);
        Assert.DoesNotContain("break", chain, StringComparison.Ordinal);
        Assert.DoesNotContain("$parent = $null", chain, StringComparison.Ordinal);
        Assert.Equal(1, chain.Split("return ").Length - 1);
        Assert.Equal(2, element.Split("Get-ViewportChain $Element").Length - 1);
        var firstChain = element.IndexOf("Get-ViewportChain $Element", StringComparison.Ordinal);
        var scrolled = element.IndexOf("$item.ScrollIntoView()", StringComparison.Ordinal);
        var rechecked = element.LastIndexOf("Get-ViewportChain $Element", StringComparison.Ordinal);
        Assert.True(firstChain >= 0 && scrolled > firstChain && rechecked > scrolled,
            "Measure-Reachability must bound the element before and again after ScrollIntoView.");
        Assert.Contains("$settled = Wait-ReachabilityToSettle", element, StringComparison.Ordinal);
        Assert.Contains("$reachable = $settled.Reachable", element, StringComparison.Ordinal);
        Assert.Contains("$current = $snapshot.Current", element, StringComparison.Ordinal);
        Assert.Contains("$current.AutomationId, $current.Name", element, StringComparison.Ordinal);
        Assert.Contains("$now = $Element.Current", element, StringComparison.Ordinal);
        Assert.DoesNotContain("Start-Sleep -Milliseconds 150", element, StringComparison.Ordinal);
        var settle = FunctionBody(source, "function Wait-ReachabilityToSettle(");
        Assert.Contains("$deadline = [DateTime]::UtcNow.AddSeconds(1.5)", settle, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 100", settle, StringComparison.Ordinal);
        Assert.Contains("$stableCount -ge 2", settle, StringComparison.Ordinal);
        Assert.Contains("$previousBounds.Equals($bounds)", settle, StringComparison.Ordinal);
        Assert.Contains("(Test-RectInside $bounds $snapshot.Viewport)", settle, StringComparison.Ordinal);
        Assert.Contains("$stableCount = 0", settle, StringComparison.Ordinal);
        Assert.Contains("$previousBounds = $null", settle, StringComparison.Ordinal);
        Assert.Contains("Reachable = $false", settle, StringComparison.Ordinal);
        Assert.DoesNotContain("AddSeconds(30)", settle, StringComparison.Ordinal);
        var rectInside = FunctionBody(source, "function Test-RectInside(");
        Assert.Contains("-not $Inner.IsEmpty -and $Inner.Width -gt 0 -and $Inner.Height -gt 0 -and", rectInside, StringComparison.Ordinal);
        Assert.Contains("$Inner.Left -ge $Outer.Left - 1 -and $Inner.Top -ge $Outer.Top - 1 -and", rectInside, StringComparison.Ordinal);
        Assert.Contains("$Inner.Right -le $Outer.Right + 1 -and $Inner.Bottom -le $Outer.Bottom + 1", rectInside, StringComparison.Ordinal);

        // Only disabled, caption, and ScrollBar template buttons are skipped; every other element is measured.
        Assert.Contains("if (-not $current.IsEnabled) { return [pscustomobject]@{ Outcome = 'skipped' } }", element, StringComparison.Ordinal);
        Assert.Contains("if ($current.ControlType -eq $types::Button -and $current.Name -in 'Minimize', 'Maximize', 'Restore', 'Close' -and",
            element, StringComparison.Ordinal);
        Assert.Contains("$current.AutomationId -eq '' -and $current.ClassName -ne 'Button') { return [pscustomobject]@{ Outcome = 'skipped' } }",
            element, StringComparison.Ordinal);
        Assert.Contains("try { $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element) } catch { }",
            element, StringComparison.Ordinal);
        Assert.Contains("if ($parent -and $parent.Current.ControlType -eq $types::ScrollBar) { return [pscustomobject]@{ Outcome = 'skipped' } }",
            element, StringComparison.Ordinal);
        Assert.Equal(3, element.Split("Outcome = 'skipped'").Length - 1);

        // Unreadable elements are retried once and then counted as failures, never swallowed.
        Assert.Contains("for ($attempt = 1; $attempt -le 2 -and -not $result; $attempt++) {", reach, StringComparison.Ordinal);
        Assert.Contains("try { $result = Measure-Reachability $element $Destination $State $scrolled $scrolledIn }", reach, StringComparison.Ordinal);
        Assert.Contains("$lastError = $_.Exception.Message", reach, StringComparison.Ordinal);
        Assert.Contains("if (-not $result) {", reach, StringComparison.Ordinal);
        Assert.Contains("$unreadable++", reach, StringComparison.Ordinal);
        Assert.Contains("$failures.Add(\"Unreadable element after retry", reach, StringComparison.Ordinal);
        var loopStart = reach.IndexOf("foreach ($element in $found) {", StringComparison.Ordinal);
        var finallyStart = reach.IndexOf("    finally {", loopStart, StringComparison.Ordinal);
        Assert.True(loopStart > 0 && finallyStart > loopStart, "The measurement loop must end before the restore finally block.");
        var loopBody = reach[loopStart..finallyStart];
        Assert.DoesNotMatch(@"catch\s*\{\s*\}", loopBody);
        Assert.DoesNotContain("continue", loopBody, StringComparison.Ordinal);
        Assert.Contains("elseif ($result.Outcome -eq 'skipped') { $skipped++ }", reach, StringComparison.Ordinal);
        Assert.Contains("elseif ($result.Outcome -eq 'checked') { $checked++ }", reach, StringComparison.Ordinal);
        Assert.Contains("else { $checked++; $failures.Add($result.Detail) }", reach, StringComparison.Ordinal);

        // Accounting must balance and gate the result before failures are reported.
        var accounting = reach.IndexOf("if ($checked + $skipped + $unreadable -ne $found.Count) {", StringComparison.Ordinal);
        var failureGate = reach.IndexOf("if ($failures.Count) {", StringComparison.Ordinal);
        Assert.True(loopStart > 0 && accounting > loopStart && failureGate > accounting,
            "Accounting (checked + skipped + unreadable == enumerated) must run after the loop and before the failure gate.");
        Assert.Contains("throw \"$Destination ($State) left enumerated controls unchecked.\"", reach, StringComparison.Ordinal);

        Assert.Contains("ScrollItemPattern]::Pattern, [ref] $item", element, StringComparison.Ordinal);
        Assert.Contains("$item.ScrollIntoView()", element, StringComparison.Ordinal);
        // Each viewer's original offsets and per-axis scrollability are recorded once, before the first ScrollIntoView.
        var recordOffsets = element.IndexOf("Horizontal = $info.HorizontalScrollPercent; Vertical = $info.VerticalScrollPercent", StringComparison.Ordinal);
        var recordScrollable = element.IndexOf("HorizontallyScrollable = $info.HorizontallyScrollable; VerticallyScrollable = $info.VerticallyScrollable", StringComparison.Ordinal);
        var firstScrollIntoView = element.IndexOf("$item.ScrollIntoView()", StringComparison.Ordinal);
        Assert.Contains("if ($known) { continue }", element, StringComparison.Ordinal);
        Assert.Contains("$Scrolled.Add([pscustomobject]@{", element, StringComparison.Ordinal);
        Assert.True(recordOffsets > 0 && recordScrollable > recordOffsets && firstScrollIntoView > recordScrollable,
            "Original scroll offsets and axis scrollability must be recorded before the first ScrollIntoView.");

        // Both axes are restored from the recorded values inside the finally, after the loop, and never to zero.
        Assert.True(reach.Contains("    finally {\n        $noScroll = [System.Windows.Automation.ScrollPattern]::NoScroll\n" +
            "        foreach ($entry in $scrolled) {\n            try {\n" +
            "                $h = if ($entry.HorizontallyScrollable) { $entry.Horizontal } else { $noScroll }\n" +
            "                $v = if ($entry.VerticallyScrollable) { $entry.Vertical } else { $noScroll }\n" +
            "                $entry.Pattern.SetScrollPercent($h, $v)\n" +
            "            }\n            catch { $restoreErrors.Add($_.Exception.Message) }\n        }\n    }\n    if ($restoreErrors.Count) {\n",
            StringComparison.Ordinal),
            "Both scroll axes must be restored from the recorded offsets and scrollability inside the finally block, after the loop.");
        Assert.DoesNotContain("SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll", reach, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"SetScrollPercent\([^)]*,\s*0\s*\)", reach);
        Assert.DoesNotMatch(@"\{ 0 \}", reach);
        Assert.DoesNotMatch(@"catch\s*\{\s*\}", reach);

        // A failed restore is reported per element and throws; the failure never reaches the accounting as success.
        var restoreGate = reach.IndexOf("if ($restoreErrors.Count) {", StringComparison.Ordinal);
        var restoreThrow = reach.IndexOf("        throw \"$Destination ($State) could not restore the original scroll offsets.\"\n    }\n", restoreGate, StringComparison.Ordinal);
        Assert.True(restoreGate > finallyStart && restoreThrow > restoreGate && accounting > restoreThrow,
            "A failed scroll restore must throw before the accounting check.");
        Assert.Contains("[Console]::Error.WriteLine(\"ControlReachabilityFailed; $Destination ($State); scroll restore failed: $restoreError\")",
            reach, StringComparison.Ordinal);

        foreach (var input in new[] { "SetFocus", ".Focus(", "Invoke(", "SendKeys", "SendInput", "mouse_event" })
        {
            Assert.DoesNotContain(input, inputs, StringComparison.Ordinal);
        }

        Assert.Contains("if ($failures.Count) {", reach, StringComparison.Ordinal);
        Assert.Contains("[Console]::Error.WriteLine(\"ControlReachabilityFailed; $Destination ($State); $failure\")", reach, StringComparison.Ordinal);
        Assert.Contains("throw \"$Destination ($State) has $($failures.Count) interactive control(s) clipped, zero-size, unreadable, or unreachable at the minimum window size.\"",
            reach, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MinimumSizeReachabilityRequiresTwoStablePostScrollSamples()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-RectInside", "Wait-ReachabilityToSettle"],
            """
            Add-Type -AssemblyName WindowsBase
            $viewport = [System.Windows.Rect]::new(0, 0, 100, 100)

            $moving = @(
                [pscustomobject]@{ IsOffscreen = $true; Bounds = [System.Windows.Rect]::new(120, 20, 20, 20); Viewport = $viewport },
                [pscustomobject]@{ IsOffscreen = $false; Bounds = [System.Windows.Rect]::new(10, 20, 20, 20); Viewport = $viewport },
                [pscustomobject]@{ IsOffscreen = $false; Bounds = [System.Windows.Rect]::new(12, 20, 20, 20); Viewport = $viewport },
                [pscustomobject]@{ IsOffscreen = $false; Bounds = [System.Windows.Rect]::new(12, 20, 20, 20); Viewport = $viewport }
            )
            $script:movingIndex = 0
            $movingResult = Wait-ReachabilityToSettle {
                $sample = $moving[$script:movingIndex]
                $script:movingIndex++
                $sample
            }

            $settled = [pscustomobject]@{
                IsOffscreen = $false
                Bounds = [System.Windows.Rect]::new(20, 20, 20, 20)
                Viewport = $viewport
            }
            $settledResult = Wait-ReachabilityToSettle { $settled }

            $reachable = [pscustomobject]@{
                IsOffscreen = $false
                Bounds = [System.Windows.Rect]::new(30, 20, 20, 20)
                Viewport = $viewport
            }
            $offscreen = [pscustomobject]@{
                IsOffscreen = $true
                Bounds = [System.Windows.Rect]::new(120, 20, 20, 20)
                Viewport = $viewport
            }
            $interrupted = @($reachable, $offscreen, $reachable, $offscreen)
            $script:interruptedIndex = 0
            $interruptedResult = Wait-ReachabilityToSettle {
                $index = [Math]::Min($script:interruptedIndex, $interrupted.Count - 1)
                $script:interruptedIndex++
                $interrupted[$index]
            }

            $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            $script:neverIndex = 0
            $neverResult = Wait-ReachabilityToSettle {
                $script:neverIndex++
                [pscustomobject]@{
                    IsOffscreen = $false
                    Bounds = [System.Windows.Rect]::new($script:neverIndex, 20, 20, 20)
                    Viewport = $viewport
                }
            }
            $stopwatch.Stop()

            [pscustomobject]@{
                Moving = $movingResult.Reachable
                Settled = $settledResult.Reachable
                Interrupted = $interruptedResult.Reachable
                Never = $neverResult.Reachable
                NeverElapsedMilliseconds = $stopwatch.ElapsedMilliseconds
            } | ConvertTo-Json -Compress
            """,
            completionBound: TimeSpan.FromSeconds(10));

        Assert.True(run.ExitCode == 0, $"Minimum-size reachability probe failed:\n{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Moving").GetBoolean());
        Assert.True(document.RootElement.GetProperty("Settled").GetBoolean());
        Assert.False(document.RootElement.GetProperty("Interrupted").GetBoolean());
        Assert.False(document.RootElement.GetProperty("Never").GetBoolean());
        var elapsed = document.RootElement.GetProperty("NeverElapsedMilliseconds").GetInt32();
        Assert.InRange(elapsed, 1400, 2500);
    }

    [Fact]
    public async Task MinimumSizeReachabilityWalksNestedScrollItemAncestorsWhileUnreachable()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-RectInside", "Wait-ReachabilityToSettle", "Measure-Reachability"],
            """
            Add-Type -AssemblyName WindowsBase
            $source = (Get-Command Measure-Reachability -CommandType Function).ScriptBlock.Ast.Extent.Text
            $source = $source.Replace(
                '[System.Windows.Automation.Automation]::Compare($target, $window)',
                '(Test-AutomationSame $target $window)')
            $source = $source.Replace(
                '[System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($target)',
                'Get-ControlParent $target')
            $source = $source.Replace(
                '[System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)',
                'Get-ControlParent $Element')

            function Test-AutomationSame($Left, $Right) {
                [object]::ReferenceEquals($Left, $Right)
            }
            function Get-ControlParent($Element) {
                $Element.Parent
            }
            function Wait-ReachabilityToSettle([scriptblock] $ReadSnapshot) {
                $snapshot = & $ReadSnapshot
                [pscustomobject]@{
                    Reachable = (-not $snapshot.IsOffscreen) -and
                        (Test-RectInside $snapshot.Bounds $snapshot.Viewport)
                    Snapshot = $snapshot
                }
            }

            . ([scriptblock]::Create($source))

            $viewport = [System.Windows.Rect]::new(0, 0, 100, 100)
            $offscreenBounds = [System.Windows.Rect]::new(120, 20, 20, 20)
            $reachableBounds = [System.Windows.Rect]::new(10, 20, 20, 20)
            $script:chainReads = 0
            $script:scrollTargets = [System.Collections.Generic.List[string]]::new()
            $viewer = [pscustomobject]@{}
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                param($Pattern, [ref] $PatternValue)
                $false
            }
            function Get-ViewportChain($Element) {
                $script:chainReads++
                [pscustomobject]@{ Rect = $viewport; Viewers = @($viewer) }
            }

            $current = [pscustomobject]@{
                IsEnabled = $true
                IsOffscreen = $true
                BoundingRectangle = $offscreenBounds
                ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.ListItem' }
                AutomationId = 'Nested'
                Name = 'Nested item'
                ClassName = 'ListItem'
            }
            $window = [pscustomobject]@{
                Parent = $null
                Current = [pscustomobject]@{ BoundingRectangle = $viewport }
            }
            $outer = [pscustomobject]@{ Name = 'outer'; Parent = $window }
            $inner = [pscustomobject]@{ Name = 'inner'; Parent = $outer }
            $element = [pscustomobject]@{ Current = $current; Parent = $inner }

            $element | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                param($Pattern, [ref] $PatternValue)
                $false
            }
            foreach ($item in @($inner, $outer)) {
                $item | Add-Member -MemberType NoteProperty -Name MakesReachable -Value ($item -eq $outer)
                $item | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                    param($Pattern, [ref] $PatternValue)
                    $PatternValue.Value = $this
                    $true
                }
                $item | Add-Member -MemberType ScriptMethod -Name ScrollIntoView -Value {
                    $script:scrollTargets.Add($this.Name)
                    if ($this.MakesReachable) {
                        $current.IsOffscreen = $false
                        $current.BoundingRectangle = $reachableBounds
                    }
                }
            }

            $scrolled = [System.Collections.Generic.List[object]]::new()
            $scrolledCount = [ref] 0
            $result = Measure-Reachability $element 'Settings' 'minimum-size' $scrolled $scrolledCount
            [pscustomobject]@{
                Outcome = $result.Outcome
                ScrollTargets = @($script:scrollTargets)
                ScrolledCount = $scrolledCount.Value
                ChainReads = $script:chainReads
            } | ConvertTo-Json -Compress
            """,
            completionBound: TimeSpan.FromSeconds(10));

        Assert.True(run.ExitCode == 0, $"Nested reachability probe failed:\n{run.Output}\n{run.Error}");
        var json = run.Output.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries).Last();
        using var document = JsonDocument.Parse(json);
        Assert.Equal("checked", document.RootElement.GetProperty("Outcome").GetString());
        Assert.Equal(["inner", "outer"], document.RootElement.GetProperty("ScrollTargets")
            .EnumerateArray().Select(target => target.GetString()));
        Assert.Equal(2, document.RootElement.GetProperty("ScrolledCount").GetInt32());
        Assert.Equal(3, document.RootElement.GetProperty("ChainReads").GetInt32());
    }

    [Fact]
    public async Task MinimumSizeReachabilityDoesNotSettleWithoutScrolling()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-RectInside", "Wait-ReachabilityToSettle", "Measure-Reachability"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:settleCalls = 0
            $script:chainReads = 0
            $viewport = [System.Windows.Rect]::new(0, 0, 100, 100)
            $window = [pscustomobject]@{
                Current = [pscustomobject]@{ BoundingRectangle = $viewport }
            }

            function Get-ViewportChain($Element) {
                $script:chainReads++
                [pscustomobject]@{ Rect = $viewport; Viewers = @() }
            }
            function Wait-ReachabilityToSettle([scriptblock] $ReadSnapshot) {
                $script:settleCalls++
                $snapshot = & $ReadSnapshot
                [pscustomobject]@{
                    Reachable = (-not $snapshot.IsOffscreen) -and
                        (Test-RectInside $snapshot.Bounds $snapshot.Viewport)
                    Snapshot = $snapshot
                }
            }

            $element = [pscustomobject]@{
                Parent = $null
                Current = [pscustomobject]@{
                    IsEnabled = $true
                    IsOffscreen = $false
                    BoundingRectangle = [System.Windows.Rect]::new(10, 20, 20, 20)
                    ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Button' }
                    AutomationId = 'Reachable'
                    Name = 'Reachable'
                    ClassName = 'Button'
                }
            }
            $element | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                param($Pattern, [ref] $PatternValue)
                $false
            }
            $scrolled = [System.Collections.Generic.List[object]]::new()
            $scrolledCount = [ref] 0
            $reachableResult = Measure-Reachability $element 'Settings' 'minimum-size' $scrolled $scrolledCount

            $reachableChainReads = $script:chainReads
            $script:chainReads = 0
            $element.Current.IsOffscreen = $true
            $element.Current.BoundingRectangle = [System.Windows.Rect]::new(120, 20, 20, 20)
            $unreachableResult = Measure-Reachability $element 'Settings' 'minimum-size' $scrolled $scrolledCount

            [pscustomobject]@{
                ReachableOutcome = $reachableResult.Outcome
                ReachableChainReads = $reachableChainReads
                UnreachableOutcome = $unreachableResult.Outcome
                UnreachableChainReads = $script:chainReads
                SettleCalls = $script:settleCalls
                ScrolledCount = $scrolledCount.Value
            } | ConvertTo-Json -Compress
            """,
            completionBound: TimeSpan.FromSeconds(10));

        Assert.True(run.ExitCode == 0, $"No-scroll reachability probe failed:\n{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal("checked", document.RootElement.GetProperty("ReachableOutcome").GetString());
        Assert.Equal(1, document.RootElement.GetProperty("ReachableChainReads").GetInt32());
        Assert.Equal("failed", document.RootElement.GetProperty("UnreachableOutcome").GetString());
        Assert.Equal(1, document.RootElement.GetProperty("UnreachableChainReads").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("SettleCalls").GetInt32());
        Assert.Equal(0, document.RootElement.GetProperty("ScrolledCount").GetInt32());
    }

    [Fact]
    public void PageDescriptionMatchesItsResourceTextAndIsContainedInTheWindowViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var measure = FunctionBody(source, "function Measure-PageLayout(");
        Assert.Contains("Assert-PageDescriptionFit $Destination -Pseudo:$Pseudo", measure, StringComparison.Ordinal);

        var fit = FunctionBody(source, "function Assert-PageDescriptionFit(");
        Assert.Contains(
            "$description = Wait-ForUi { By-Id 'PageDescription' } \"$Destination PageDescription\"",
            fit, StringComparison.Ordinal);
        Assert.DoesNotContain("ShellContext", fit, StringComparison.Ordinal);
        Assert.Contains("$expected = Get-ExpectedPageDescription $Destination -Pseudo:$Pseudo", fit, StringComparison.Ordinal);
        Assert.Contains("[string]::Equals($description.Current.Name, $expected, [StringComparison]::Ordinal)", fit, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $description $viewportBounds \"$Destination PageDescription\"", fit, StringComparison.Ordinal);
        Assert.Contains("if ($descriptionBounds.Height -le 0) {", fit, StringComparison.Ordinal);
        Assert.Contains("if ($lastLine.Bottom -gt $descriptionBounds.Bottom + 2) {", fit, StringComparison.Ordinal);
        Assert.Contains("MEASURED: $Destination PageDescription bounds=", fit, StringComparison.Ordinal);
        Assert.Contains("$range = $description.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange", fit, StringComparison.Ordinal);
        Assert.Contains("[string]::Equals($text, $expected, [StringComparison]::Ordinal)", fit, StringComparison.Ordinal);
        Assert.Contains("$lineRects = @($range.GetBoundingRectangles())", fit, StringComparison.Ordinal);
        Assert.Contains("$null = Assert-RectInside $rect $viewportBounds 2", fit, StringComparison.Ordinal);
        Assert.Contains("MEASURED: $Destination PageDescription lines=", fit, StringComparison.Ordinal);
    }
}
