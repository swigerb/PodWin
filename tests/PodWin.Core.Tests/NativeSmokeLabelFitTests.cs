using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeLabelFitTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void NewSmokeLabelsUseFiniteWrappingGridColumnsAndPreserveContracts()
    {
        var details = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var copyJsonButton = Assert.Single(details.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsCopyJson");
        AssertLabelInStarColumn(copyJsonButton, "ContainerDetailsCopyJsonLabel");
        Assert.Equal("J", (string?)copyJsonButton.Attribute("AccessKey"));
        Assert.Equal("CopyJson_Click", (string?)copyJsonButton.Attribute("Click"));
        Assert.Equal("ContainerDetailsCopyJson", (string?)copyJsonButton.Attribute(xaml + "Uid"));

        var networks = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "NetworksPage.xaml"));
        var endpointsButton = Assert.Single(networks.Descendants(presentation + "DropDownButton"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "{x:Bind EndpointsAutomationId}");
        AssertLabelInStarColumn(endpointsButton, "NetworksEndpointsLabel");
        Assert.Equal("{x:Bind EndpointsAccessibleName}",
            (string?)endpointsButton.Attribute("AutomationProperties.Name"));

        var copyIdLabel = Assert.Single(networks.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "NetworksCopyIdLabel");
        var copyIdButton = Assert.Single(copyIdLabel.Ancestors(presentation + "Button"));
        Assert.Equal("Button", copyIdButton.Name.LocalName);
        Assert.Equal("NetworksCopyId", (string?)copyIdButton.Attribute(xaml + "Uid"));
        AssertLabelInStarColumn(copyIdButton, "NetworksCopyIdLabel");
        Assert.Equal("CopyId_Click", (string?)copyIdButton.Attribute("Click"));
        Assert.Equal("{x:Bind}", (string?)copyIdButton.Attribute("Tag"));
        Assert.Equal("{x:Bind CopyAccessibleName}",
            (string?)copyIdButton.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind CopyAutomationId}",
            (string?)copyIdButton.Attribute("AutomationProperties.AutomationId"));

        foreach (var locale in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var resources = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
            Assert.Contains(resources.Descendants("data"), element =>
                (string?)element.Attribute("name") == "NetworksCopyId.Content");
        }
    }

    [Fact]
    public void NativeSmokeBuildAttachesTheProbeToEveryNewLabel()
    {
        var containerSource = StripCSharpComments(SourceTree.Read(
            @"src\PodWin.App\ContainerDetailsDialog.xaml.cs"));
        var networkSource = StripCSharpComments(SourceTree.Read(
            @"src\PodWin.App\NetworksPage.xaml.cs"));

        Assert.Matches(
            @"NativeSmokeTextLayoutProbe\.Attach\s*\(\s*DialogBody\s*,\s*NativeSmokeTextLayoutProbe\.ContainerDetailsCopyJsonLabelAutomationId\s*\)",
            containerSource);
        Assert.Matches(
            @"NativeSmokeTextLayoutProbe\.Attach\s*\(\s*this\s*,\s*NativeSmokeTextLayoutProbe\.NetworksEndpointsLabelAutomationId\s*\)",
            networkSource);
        Assert.Matches(
            @"NativeSmokeTextLayoutProbe\.Attach\s*\(\s*this\s*,\s*NativeSmokeTextLayoutProbe\.NetworksCopyIdLabelAutomationId\s*\)",
            networkSource);
    }

    [Fact]
    public async Task HarnessChecksEveryNewLabelInTheOwningScenarioThroughLiveAst()
    {
        var calls = await ReadLiveHarnessCallsAsync();

        AssertHarnessCall(calls, "Assert-ContainerDetails",
            "Assert-NativeSmokeTextElementFits $copyJsonLabel 'Container details Copy JSON label'");
        AssertHarnessCall(calls, "Assert-PseudoLocaleContainerDetails",
            "Assert-NativeSmokeTextElementFits $copyJsonLabel 'pseudo Copy JSON label'");
        AssertHarnessCall(calls, "Assert-OwnedNetworkEndpoints",
            "Assert-NativeSmokeTextElementFits $endpointsLabel \"$Theme network endpoints label\"");
        AssertHarnessCall(calls, "Assert-OwnedNetworkEndpoints",
            "Assert-NativeSmokeTextElementFits $copyIdLabel \"$Theme network Copy ID label\"");
    }

    private static void AssertLabelInStarColumn(XElement control, string automationId)
    {
        var label = Assert.Single(control.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
        Assert.Equal("Wrap", (string?)label.Attribute("TextWrapping"));
        var grid = Assert.IsAssignableFrom<XElement>(label.Parent);
        Assert.Equal("Grid", grid.Name.LocalName);
        var columns = grid.Element(presentation + "Grid.ColumnDefinitions")?
            .Elements(presentation + "ColumnDefinition").ToArray();
        Assert.NotNull(columns);
        Assert.Contains(columns!, column => (string?)column.Attribute("Width") == "*");
        var gridColumn = (string?)label.Attribute("Grid.Column");
        var starIndex = Array.FindIndex(columns!, column => (string?)column.Attribute("Width") == "*");
        Assert.Equal(starIndex == 0 ? null : starIndex.ToString(CultureInfo.InvariantCulture), gridColumn);
    }

    private static string StripCSharpComments(string source) => Regex.Replace(
        source,
        @"/\*.*?\*/|//[^\r\n]*",
        "",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static void AssertHarnessCall(
        IReadOnlyList<HarnessCall> calls,
        string function,
        string expected)
    {
        Assert.Contains(calls, call => !call.Dead && call.Function == function &&
            Normalize(call.Text) == Normalize(expected));
    }

    private static string Normalize(string value) => Regex.Replace(value.Trim(), @"\s+", " ");

    private static async Task<IReadOnlyList<HarnessCall>> ReadLiveHarnessCallsAsync()
    {
        var scriptPath = Path.Combine(SourceTree.Root(), "tools", "Test-Startup.ps1");
        var script = $$"""
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile('{{scriptPath.Replace("'", "''")}}', [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $calls = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -eq 'Assert-NativeSmokeTextElementFits'
            }, $true))
            $live = foreach ($call in $calls) {
                $dead = $false
                $parent = $call.Parent
                while ($parent) {
                    if ($parent -is [System.Management.Automation.Language.IfStatementAst]) {
                        foreach ($clause in $parent.Clauses) {
                            $condition = $clause.Item1.Extent.Text.Trim()
                            if ($condition -eq '$false' -or $condition -eq '($false)') { $dead = $true }
                        }
                    }
                    $parent = $parent.Parent
                }
                $owner = $call.Parent
                while ($owner -and $owner -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
                    $owner = $owner.Parent
                }
                [pscustomobject]@{ Function = $owner.Name; Text = $call.Extent.Text; Dead = $dead }
            }
            @($live) | ConvertTo-Json -Compress
            """;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32", "WindowsPowerShell", "v1.0", "powershell.exe"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(encoded);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("PowerShell did not start.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = await outputTask;
        var error = await errorTask;
        Assert.True(process.ExitCode == 0, $"PowerShell AST scan failed: {error}\n{output}");
        Assert.False(string.IsNullOrWhiteSpace(output), $"PowerShell AST scan produced no JSON. Error: {error}; script: {script}");
        var json = output.ReplaceLineEndings("\n").Split('\n')
            .LastOrDefault(line => line.StartsWith('{') || line.StartsWith('['));
        Assert.False(string.IsNullOrWhiteSpace(json), $"PowerShell AST scan returned non-JSON output: {output}; script: {script}");
        using var document = JsonDocument.Parse(json!);
        if (document.RootElement.ValueKind == JsonValueKind.Array)
            return document.RootElement.EnumerateArray().Select(ParseHarnessCall).ToArray();
        return [ParseHarnessCall(document.RootElement)];
    }

    private static HarnessCall ParseHarnessCall(JsonElement value) => new(
        value.GetProperty("Function").GetString() ?? "",
        value.GetProperty("Text").GetString() ?? "",
        value.GetProperty("Dead").GetBoolean());

    private sealed record HarnessCall(string Function, string Text, bool Dead);
}
