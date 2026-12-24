using System.Text.Json;

namespace PodWin.Core.Tests;

// The hosted run of ec41c01e: -ContainerCopy -Language fr-FR waited 30 seconds for "Set up your PodWin session", the English
// title, while the dialog was open in French. Get-ResourceValue has a parameter named Language, as the script has, and its default
// was en-US, so every step that names no language read the English text in every run. The two journeys that passed in another
// language name the language at every call. The name of the icon of an InfoBar is WinUI's own text, in the language of the run.
public sealed partial class NativeSmokeRuntimeTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("qps-ploc", false)]
    [InlineData("fr-FR", true)]
    [InlineData("de-DE", true)]
    public async Task AStepThatNamesNoLanguageReadsTheTextsOfTheLanguageOfTheRun(string language, bool otherThanEnglish)
    {
        var root = RepoFile().Replace("'", "''");
        var tools = RepoFile("tools").Replace("'", "''");
        var folder = language is "" or "qps-ploc" ? "en-US" : language;
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ResourceValue", "Get-SmokeResourceLanguage"],
            $$"""
            . ([scriptblock]::Create($ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -ceq 'Get-ResourceValue' }, $true).Extent.Text.Replace('$PSScriptRoot', "'{{tools}}'")))
            function Read-Direct([string] $Folder) {
                $xml = [xml](Get-Content -LiteralPath ('{{root}}\src\PodWin.App\Strings\' + $Folder + '\Resources.resw') -Raw -Encoding UTF8)
                [string] @($xml.root.data | Where-Object { $_.name -eq 'SessionSetupDialog.Title' })[0].value
            }
            $Language = '{{language}}'
            $bare = Get-ResourceValue 'SessionSetupDialog.Title'
            $named = Get-ResourceValue 'SessionSetupDialog.Title' 'ja-JP'
            [pscustomobject]@{
                BareIsTheLanguageOfTheRun = [bool] ($bare -ceq (Read-Direct '{{folder}}'))
                BareIsEnglish = [bool] ($bare -ceq (Read-Direct 'en-US'))
                NamedWins = [bool] ($named -ceq (Read-Direct 'ja-JP'))
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("BareIsTheLanguageOfTheRun").GetBoolean());
        Assert.Equal(!otherThanEnglish, document.RootElement.GetProperty("BareIsEnglish").GetBoolean());
        Assert.True(document.RootElement.GetProperty("NamedWins").GetBoolean());
    }

    [Fact]
    public async Task TheIconOfAResultIsNamedByWinUiSoOnlyTheEnglishRunsAskForItsName()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-OutcomeSeverity", "Get-SmokeResourceLanguage", "Test-ElementText"],
            """
            function New-Bar([bool] $WithIcon) {
                $bar = [pscustomobject]@{ WithIcon = $WithIcon }
                $bar | Add-Member -MemberType ScriptMethod -Name FindFirst -Value {
                    param($Scope, $Condition)
                    if ($this.WithIcon) { $this } else { $null }
                }
                $bar
            }
            $result = [ordered]@{}
            foreach ($language in '', 'qps-ploc', 'fr-FR') {
                $Language = $language
                $result["$language|icon"] = [bool] (Test-OutcomeSeverity (New-Bar $true) 'Warning')
                $result["$language|noicon"] = [bool] (Test-OutcomeSeverity (New-Bar $false) 'Warning')
                $result["$language|nobar"] = [bool] (Test-OutcomeSeverity $null 'Warning')
            }
            $result | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        // English, also the pseudo-locale, which changes only the text of PodWin: the bar has to have the icon of its severity.
        foreach (var english in new[] { "", "qps-ploc" })
        {
            Assert.True(document.RootElement.GetProperty($"{english}|icon").GetBoolean());
            Assert.False(document.RootElement.GetProperty($"{english}|noicon").GetBoolean());
            Assert.False(document.RootElement.GetProperty($"{english}|nobar").GetBoolean());
        }

        // Another language: WinUI's name is in that language, so the bar has to be there and no more is asked of its icon.
        Assert.True(document.RootElement.GetProperty("fr-FR|icon").GetBoolean());
        Assert.True(document.RootElement.GetProperty("fr-FR|noicon").GetBoolean());
        Assert.False(document.RootElement.GetProperty("fr-FR|nobar").GetBoolean());
    }
}
