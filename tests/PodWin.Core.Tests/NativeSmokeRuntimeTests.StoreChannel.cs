using System.Text.Json;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private const string legacyUpdaterRefusal = "legacy checks of the Direct updater, which is not distributed";

    [Theory]
    [InlineData("$UpdateRestart = $true", "Store", true)]
    [InlineData("$UpdateRestartFailure = $true", "Store", true)]
    [InlineData("$UpdateRestart = $true", "Direct", false)]
    [InlineData("$UpdateRestartFailure = $true", "Direct", false)]
    [InlineData("", "Store", false)]
    [InlineData("", "Direct", false)]
    public async Task LegacyUpdateChecksRefuseAStoreBuildBeforeLaunch(string setup, string channel, bool refused)
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Assert-ScenarioSupportsChannel"], $$"""
            $ExpectChannel = $null
            $UpdateRestart = $false
            $UpdateRestartFailure = $false
            {{setup}}
            try { Assert-ScenarioSupportsChannel '{{channel}}'; 'allowed' }
            catch { 'refused: ' + $_.Exception.Message }
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var output = run.Output.Trim();
        if (!refused)
        {
            Assert.Equal("allowed", output);
            return;
        }

        Assert.StartsWith("refused: ", output, StringComparison.Ordinal);
        Assert.Contains(legacyUpdaterRefusal, output, StringComparison.Ordinal);
        Assert.Contains("Store channel", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Store", "Direct")]
    [InlineData("Direct", "Store")]
    public async Task ExpectChannelFailsBeforeLaunchWhenTheBuildIsTheOtherChannel(string expected, string compiled)
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Assert-ScenarioSupportsChannel"], $$"""
            $ExpectChannel = '{{expected}}'
            $UpdateRestart = $false
            $UpdateRestartFailure = $false
            try { Assert-ScenarioSupportsChannel '{{compiled}}'; 'allowed' }
            catch { 'refused: ' + $_.Exception.Message }
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var output = run.Output.Trim();
        Assert.StartsWith("refused: ", output, StringComparison.Ordinal);
        Assert.Contains($"-ExpectChannel {expected}", output, StringComparison.Ordinal);
        Assert.Contains($"compiles the {compiled} channel", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PayloadPreflightMustNameExactlyOneChannel()
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Get-PayloadChannel"], """
            function Case([string] $name, [object[]] $lines) {
                try { Write-Output "$name=$(Get-PayloadChannel $lines)" } catch { Write-Output "$name=THREW" }
            }
            Case 'store' @('PASS: NativeSmoke compiled runtime boundary.', 'NativeSmokeChannel=Store')
            Case 'direct' @('NativeSmokeChannel=Direct')
            Case 'missing' @('PASS: NativeSmoke compiled runtime boundary.')
            Case 'twice' @('NativeSmokeChannel=Store', 'NativeSmokeChannel=Store')
            Case 'unknown' @('NativeSmokeChannel=Other')
            Case 'empty' @()
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.Equal(
            ["store=Store", "direct=Direct", "missing=THREW", "twice=THREW", "unknown=THREW", "empty=THREW"],
            run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Theory]
    [InlineData("Store", "Store", "", "ok")]
    [InlineData("Direct", "Direct", "", "ok")]
    [InlineData("Store", "Store", "Store", "ok")]
    [InlineData("Direct", "Store", "", "The compiled payload is the Direct build, but the running app reports the Store channel.")]
    [InlineData("Store", "Direct", "", "The compiled payload is the Store build, but the running app reports the Direct channel.")]
    [InlineData("Direct", "Direct", "Store", "-ExpectChannel Store does not match the running app, which reports the Direct channel.")]
    public async Task TheRunningAppDecidesTheChannel(
        string payload, string reported, string expectChannel, string expected)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-NativeSmokeStatusToken", "Confirm-NativeSmokeChannel"], $$"""
            $ExpectChannel = '{{expectChannel}}'
            $script:NativeSmokeChannel = $null
            function By-Id([string] $Id) {
                [pscustomobject] @{ Current = [pscustomobject] @{
                    ItemStatus = 'NativeSmoke;Reads=0;Close=None;EndpointClipboardWrites=0;Channel={{reported}}' } }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            try {
                Confirm-NativeSmokeChannel '{{payload}}'
                "ok:$($script:NativeSmokeChannel)"
            }
            catch { $_.Exception.Message }
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(expected == "ok" ? $"ok:{reported}" : expected, lines[^1]);
    }

    [Fact]
    public async Task TheStatusLineWithoutAChannelIsNotTrusted()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-NativeSmokeStatusToken", "Confirm-NativeSmokeChannel"], """
            $ExpectChannel = ''
            function By-Id([string] $Id) {
                [pscustomobject] @{ Current = [pscustomobject] @{ ItemStatus = 'NativeSmoke;Reads=0;Close=None' } }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            try { Confirm-NativeSmokeChannel 'Store'; 'trusted' } catch { 'refused' }
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.Equal("refused", run.Output.Trim());
    }

    [Theory]
    [InlineData("Store", "WSLc 3.0.4 · Microsoft Store", true)]
    [InlineData("Store", "Microsoft Store", true)]
    [InlineData("Store", "WSLc 3.0.4 · Direct", false)]
    [InlineData("Store", "Direct", false)]
    [InlineData("Direct", "WSLc 3.0.4 · Direct", true)]
    [InlineData("Direct", "Direct", true)]
    [InlineData("Direct", "Microsoft Store", false)]
    public async Task PaneFooterMustShowTheLabelOfTheChannelTheAppReports(string channel, string footer, bool accepted)
    {
        var storeLabel = LocalizationTests.English.GetString("ShellPaneFooterChannelStore");
        var directLabel = LocalizationTests.English.GetString("ShellPaneFooterChannelDirect");
        var run = await RunExtractedHarnessFunctionsAsync(["Assert-PaneFooterChannel"], $$"""
            $Language = ''
            $PseudoLocale = $false
            $script:NativeSmokeChannel = '{{channel}}'
            function Get-ResourceValue([string] $Name, [string] $Language = 'en-US') {
                @{ ShellPaneFooterChannelStore = '{{storeLabel}}'; ShellPaneFooterChannelDirect = '{{directLabel}}' }[$Name]
            }
            function Get-ExpectedUiText([string] $Text) { $Text }
            function By-Id([string] $Id) {
                [pscustomobject] @{ Current = [pscustomobject] @{ IsOffscreen = $false; Name = '{{footer}}' } }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            try { Assert-PaneFooterChannel; 'accepted' } catch { 'rejected' }
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.Equal(accepted ? "accepted" : "rejected", run.Output.Trim().Split('\n')[^1].Trim());
    }

    [Fact]
    public async Task HarnessChannelTextMatchesWhatTheShippedScreensShow()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-RetainedStorageFolderText", "Get-DistributionControlIds"], $$"""
            $script:NativeSmokeChannel = 'Store'
            'store-folder=' + (Get-RetainedStorageFolderText '{{id:N}}')
            'store-controls=' + ((Get-DistributionControlIds 'Store') -join ',')
            $script:NativeSmokeChannel = 'Direct'
            'direct-folder=' + (Get-RetainedStorageFolderText '{{id:N}}')
            'direct-controls=' + ((Get-DistributionControlIds 'Direct') -join ',')
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var values = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
        Assert.Equal(RetainedSandboxStorageText.Folder(RuntimeChannel.Store, id), values["store-folder"]);
        Assert.Equal(RetainedSandboxStorageText.Folder(RuntimeChannel.Direct, id), values["direct-folder"]);

        var storeIds = AutomationIds(@"src\PodWin.App\StoreUpdates\StoreUpdatesCard.xaml")
            .Concat(AutomationIds(@"src\PodWin.App\StoreStartup\LaunchAtSignInSection.xaml")).ToHashSet();
        var directIds = AutomationIds(@"src\PodWin.App\DirectStartup\Views\StartupSection.xaml").ToHashSet();
        Assert.All(values["store-controls"].Split(','), controlId => Assert.Contains(controlId, storeIds));
        Assert.All(values["direct-controls"].Split(','), controlId => Assert.Contains(controlId, directIds));
    }

    [Fact]
    public void SettingsChecksEveryControlThatOneChannelMustNotShowOfTheOther()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-DistributionChannelControls {");
        var storeList = Regex.Match(body, @"@\((?<list>'CheckUpdates'[^)]*)\)").Groups["list"].Value;
        var directControls = AutomationIds(@"src\PodWin.App\DirectUpdates\UpdatesSection.xaml")
            .Concat(AutomationIds(@"src\PodWin.App\DirectStartup\Views\StartupSection.xaml")).ToHashSet();

        var absentInStore = Regex.Matches(storeList, "'(?<id>[A-Za-z]+)'").Select(match => match.Groups["id"].Value).ToArray();
        Assert.NotEmpty(absentInStore);
        // A misspelled id would make the absence check pass for the wrong reason.
        Assert.All(absentInStore, controlId => Assert.Contains(controlId, directControls));
        Assert.Contains("CheckUpdates", absentInStore);
        Assert.Contains("DirectStartupToggle", absentInStore);
    }

    [Fact]
    public void StoreConsentPreviewChecksTheShippedStoreConfirmationInBothThemesAndAlwaysDeclines()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-StoreConsentPreviewJourney {");
        var shipped = DistributionConsentText.StoreStartup(LocalizationTests.English);

        Assert.Contains("foreach ($theme in @('Light', 'Dark'))", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'PrimaryButton'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-Chord", journey, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'Start at sign-in Store' 'LaunchAtSignInToggle'", journey, StringComparison.Ordinal);
        foreach (var check in new[]
                 {
                     "Assert-ConsentFieldText", "Assert-ConsentBoundsSettled", "Assert-DialogGeometry",
                     "Assert-ConsentFocusedId 'CloseButton'", "Assert-ConsentTone", "Assert-ConfirmationCloseIsNeutral",
                     "Assert-ConsentFocusRestored 'LaunchAtSignInToggle'"
                 })
            Assert.Contains(check, journey, StringComparison.Ordinal);
        Assert.Contains($"'{shipped.Title}'", journey, StringComparison.Ordinal);
        Assert.Contains($"'{shipped.Fields[0].Value}'", journey, StringComparison.Ordinal);
        Assert.Contains($"'{shipped.Fields[1].Value}'", journey, StringComparison.Ordinal);
        Assert.Contains($"'{shipped.Fields[2].Value}'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'LaunchAtSignInConsentMessage'", journey, StringComparison.Ordinal);
        Assert.Equal(ConsentTone.Informational, shipped.Tone);
        Assert.Equal(3, shipped.Fields.Length);

        var preview = source[source.IndexOf("if ($ConsentPreview) {\n        $phase = 'channel consent preview'", StringComparison.Ordinal)..];
        Assert.StartsWith(
            "if ($ConsentPreview) {\n        $phase = 'channel consent preview'\n" +
            "        if ($script:NativeSmokeChannel -eq 'Store') { Assert-StoreConsentPreviewJourney }\n" +
            "        else { Assert-ConsentPreviewJourney }\n        return\n    }",
            preview, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Store", RuntimeChannel.Store)]
    [InlineData("Direct", RuntimeChannel.Direct)]
    public async Task HarnessExpectsTheSidecarCommandThatTheChannelsFixtureShows(string name, RuntimeChannel channel)
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Get-ExpectedAgentCommandJson"], $$"""
            $script:NativeSmokeChannel = '{{name}}'
            Get-ExpectedAgentCommandJson
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var snapshot = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesServingArgument], channel: channel).AgentSandbox;
        using var document = JsonDocument.Parse(snapshot.ClientConfiguration);
        var command = document.RootElement.GetProperty("command").GetString()!;
        // The harness holds the JSON text of the command, so the backslashes are doubled.
        Assert.Equal(JsonSerializer.Serialize(command)[1..^1], run.Output.Trim());
    }

    [Fact]
    public void HarnessLearnsTheChannelFromTheCompiledPayloadThenConfirmsItFromTheRunningApp()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var report = source.IndexOf("$payloadChannel = Get-PayloadChannel $payloadReport", StringComparison.Ordinal);
        var refusal = source.IndexOf("Assert-ScenarioSupportsChannel $payloadChannel", StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        var readiness = source.IndexOf("$null = Wait-ForInitialShellReadiness", launch, StringComparison.Ordinal);
        var confirmation = source.IndexOf("Confirm-NativeSmokeChannel $payloadChannel", StringComparison.Ordinal);
        var footer = source.IndexOf("Assert-PaneFooterChannel", confirmation, StringComparison.Ordinal);

        Assert.True(report > 0 && report < refusal && refusal < launch && launch < readiness && readiness < confirmation && confirmation < footer,
            "The payload names the channel and refuses legacy checks before launch; the running app confirms it before any channel check.");
        Assert.Contains("if ($resolvedScenario -eq 'Startup' -and -not $UnknownArchitecture) {\n        $phase = 'channel footer'\n        Assert-PaneFooterChannel", source,
            StringComparison.Ordinal);
        Assert.Matches(@"\[ValidateSet\('Direct', 'Store'\)\]\s+\[string\] \$ExpectChannel,", source);
    }

    private static string[] AutomationIds(string xamlPath) =>
        Regex.Matches(SourceTree.Read(xamlPath), @"AutomationProperties\.AutomationId=""(?<id>[A-Za-z]+)""")
            .Select(match => match.Groups["id"].Value).ToArray();
}
