using System.Diagnostics;
using System.Security.Cryptography;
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
        var containerSource = LiveCSharp(SourceTree.Read(
            @"src\PodWin.App\ContainerDetailsDialog.xaml.cs"));
        var networkSource = LiveCSharp(SourceTree.Read(
            @"src\PodWin.App\NetworksPage.xaml.cs"));
        var probeSource = LiveCSharp(SourceTree.Read(
            @"src\PodWin.App\NativeSmokeTextLayoutProbe.cs"));

        AssertInSmokeRegion(containerSource,
            @"NativeSmokeTextLayoutProbe\.Attach\s*\(\s*DialogBody\s*,\s*NativeSmokeTextLayoutProbe\.ContainerDetailsCopyJsonLabelAutomationId\s*\)");
        AssertInSmokeRegion(networkSource,
            @"NativeSmokeTextLayoutProbe\.AttachAll\s*\(\s*NetworksList\s*,\s*NativeSmokeTextLayoutProbe\.NetworksEndpointsLabelAutomationId\s*\)");
        AssertInSmokeRegion(networkSource,
            @"NativeSmokeTextLayoutProbe\.AttachAll\s*\(\s*NetworksList\s*,\s*NativeSmokeTextLayoutProbe\.NetworksCopyIdLabelAutomationId\s*\)");

        var attachAllStart = probeSource.IndexOf("public static void AttachAll", StringComparison.Ordinal);
        var attachAllEnd = probeSource.IndexOf("    private static void Publish", attachAllStart, StringComparison.Ordinal);
        Assert.True(attachAllStart >= 0 && attachAllEnd > attachAllStart, "AttachAll is missing.");
        var attachAll = probeSource.Substring(attachAllStart, attachAllEnd - attachAllStart);
        Assert.Matches(@"ConditionalWeakTable<TextBlock, object>", attachAll);
        Assert.Matches(@"root\.LayoutUpdated \+= TryAttachAll", attachAll);
        Assert.Matches(@"foreach \(var target in FindAllByAutomationId\(root, automationId\)\)", attachAll);
        Assert.Matches(@"if \(!attached\.TryAdd\(target, new object\(\)\)\)", attachAll);

        AssertProbeConstantMatchesXaml(probeSource, "ContainerDetailsCopyJsonLabelAutomationId",
            @"src\PodWin.App\ContainerDetailsDialog.xaml", "ContainerDetailsCopyJsonLabel");
        AssertProbeConstantMatchesXaml(probeSource, "NetworksEndpointsLabelAutomationId",
            @"src\PodWin.App\NetworksPage.xaml", "NetworksEndpointsLabel");
        AssertProbeConstantMatchesXaml(probeSource, "NetworksCopyIdLabelAutomationId",
            @"src\PodWin.App\NetworksPage.xaml", "NetworksCopyIdLabel");

        var attachStart = probeSource.IndexOf("public static void Attach", StringComparison.Ordinal);
        var attachEnd = probeSource.IndexOf("\n    public static void AttachAll", attachStart, StringComparison.Ordinal);
        Assert.True(attachStart >= 0 && attachEnd > attachStart,
            "NativeSmokeTextLayoutProbe.Attach is no longer followed by AttachAll.");
        Assert.Equal("CFF80EE258580B6CBEB4D0A391F330F5D4EA7FB7BE5C059BA8B282863AA1163F",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                probeSource.Substring(attachStart, attachEnd - attachStart).TrimEnd()))));
    }

    [Fact]
    public async Task HarnessChecksEveryNewLabelInTheOwningScenarioThroughLiveAst()
    {
        var analysis = await ReadHarnessAnalysisAsync();
        Assert.Equal(1, Assert.Single(analysis.FunctionCounts,
            item => item.Name.Equals("Assert-ContainerDetails", StringComparison.OrdinalIgnoreCase)).Count);
        Assert.Equal(1, Assert.Single(analysis.FunctionCounts,
            item => item.Name.Equals("Assert-OwnedNetworkEndpoints", StringComparison.OrdinalIgnoreCase)).Count);

        AssertHarnessCall(analysis.Calls, "Assert-ContainerDetails",
            "Assert-NativeSmokeTextElementFits $copyJsonLabel 'Container details Copy JSON label'",
            "copyJsonLabel", "By-Id", "ContainerDetailsCopyJsonLabel");
        AssertHarnessCall(analysis.Calls, "Assert-PseudoLocaleContainerDetails",
            "Assert-NativeSmokeTextElementFits $copyJsonLabel 'pseudo Copy JSON label'",
            "copyJsonLabel", "By-Id", "ContainerDetailsCopyJsonLabel");
        AssertHarnessCall(analysis.Calls, "Assert-OwnedNetworkEndpoints",
            "Assert-NativeSmokeTextElementFits $endpointsLabel \"$Theme network endpoints label\"",
            "endpointsLabel", "Find-DescendantByIdPrefix $endpoint", "NetworksEndpointsLabel");
        AssertHarnessCall(analysis.Calls, "Assert-OwnedNetworkEndpoints",
            "Assert-NativeSmokeTextElementFits $copyIdLabel \"$Theme network Copy ID label\"",
            "copyIdLabel", "Find-DescendantByIdPrefix $copyButton", "NetworksCopyIdLabel");
    }

    private static void AssertLabelInStarColumn(XElement control, string automationId)
    {
        var label = Assert.Single(control.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
        Assert.Equal("Wrap", (string?)label.Attribute("TextWrapping"));
        Assert.Null(label.Attribute("MaxLines"));
        Assert.Null(label.Attribute("TextTrimming"));
        var grid = Assert.IsAssignableFrom<XElement>(label.Parent);
        Assert.Equal("Grid", grid.Name.LocalName);
        var columns = grid.Element(presentation + "Grid.ColumnDefinitions")?
            .Elements(presentation + "ColumnDefinition").ToArray();
        Assert.NotNull(columns);
        Assert.Contains(columns!, column => (string?)column.Attribute("Width") == "*");
        var gridColumn = (string?)label.Attribute("Grid.Column");
        var starIndex = Array.FindIndex(columns!, column => (string?)column.Attribute("Width") == "*");
        Assert.Equal(starIndex == 0 ? null : starIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), gridColumn);
    }

    private static string LiveCSharp(string source) => StripFalseRegions(StripCSharpComments(source));

    private static string StripCSharpComments(string source) => Regex.Replace(
        source, @"/\*.*?\*/|//[^\r\n]*", "", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static string StripFalseRegions(string source) => Regex.Replace(
        source,
        @"(?ms)^\s*#if\s+false\b.*?^\s*#endif\s*$",
        "",
        RegexOptions.CultureInvariant);

    private static void AssertInSmokeRegion(string source, string expression)
    {
        var regionPattern = @"(?s)#if\s+PODWIN_UI_SMOKE\b(?<body>.*?)#endif";
        var bodies = Regex.Matches(source, regionPattern, RegexOptions.CultureInvariant)
            .Select(match => match.Groups["body"].Value).ToArray();
        Assert.Contains(bodies, body => Regex.IsMatch(body, expression, RegexOptions.CultureInvariant));
    }

    private static void AssertProbeConstantMatchesXaml(
        string probeSource, string constantName, string xamlPath, string automationId)
    {
        var constant = Regex.Match(probeSource,
            $@"public const string {Regex.Escape(constantName)}\s*=\s*""(?<id>[^""]+)""\s*;",
            RegexOptions.CultureInvariant);
        Assert.True(constant.Success, $"Missing probe constant {constantName}.");
        var document = XDocument.Load(Path.Combine(SourceTree.Root(), xamlPath));
        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
        Assert.Equal(automationId, constant.Groups["id"].Value);
    }


    private static void AssertHarnessCall(
        IReadOnlyList<HarnessCall> calls,
        string function,
        string expected,
        string variable,
        params string[] lookupParts)
    {
        var call = Assert.Single(calls, item => item.Function.Equals(function, StringComparison.OrdinalIgnoreCase) &&
            Normalize(item.Text) == Normalize(expected));
        Assert.False(call.Dead, $"The {function} call is dead: {call.Text}");
        Assert.True(call.Lookups.TryGetValue(variable, out var lookup),
            $"No live AST assignment feeds ${variable} into {call.Text}.");
        var normalizedLookup = Normalize(lookup!);
        foreach (var part in lookupParts)
            Assert.Contains(Normalize(part), normalizedLookup, StringComparison.Ordinal);
    }

    private static string Normalize(string value) => Regex.Replace(value.Trim(), @"\s+", " ");

    private static async Task<HarnessAnalysis> ReadHarnessAnalysisAsync()
    {
        var scriptPath = Path.Combine(SourceTree.Root(), "tools", "Test-Startup.ps1");
        var script = $$"""
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile('{{scriptPath.Replace("'", "''")}}', [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }

            function Test-ConstantFalse([System.Management.Automation.Language.Ast] $Expression) {
                if ($null -eq $Expression) { return $false }
                $text = $Expression.Extent.Text.Trim()
                while ($text.Length -ge 2 -and $text[0] -eq '(' -and $text[$text.Length - 1] -eq ')') {
                    $text = $text.Substring(1, $text.Length - 2).Trim()
                }
                $compact = ($text -replace '\s+', '')
                return $text -eq '$false' -or $text -eq '0' -or $text -eq '$null' -or $compact -eq '-not$true'
            }
            function Test-Contains([System.Management.Automation.Language.Ast] $Outer, [System.Management.Automation.Language.Ast] $Inner) {
                return $Inner.Extent.StartOffset -ge $Outer.Extent.StartOffset -and
                    $Inner.Extent.EndOffset -le $Outer.Extent.EndOffset
            }
            function Test-TerminatingStatement([System.Management.Automation.Language.Ast] $Statement) {
                return $Statement -is [System.Management.Automation.Language.ReturnStatementAst] -or
                    $Statement -is [System.Management.Automation.Language.ThrowStatementAst] -or
                    $Statement -is [System.Management.Automation.Language.ExitStatementAst] -or
                    $Statement -is [System.Management.Automation.Language.BreakStatementAst] -or
                    $Statement -is [System.Management.Automation.Language.ContinueStatementAst]
            }
            function Test-CallDead([System.Management.Automation.Language.CommandAst] $Call,
                [System.Management.Automation.Language.FunctionDefinitionAst] $Owner) {
                $parent = $Call.Parent
                while ($parent -and $parent -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
                    if ($parent -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) { return $true }
                    if ($parent -is [System.Management.Automation.Language.IfStatementAst]) {
                        foreach ($clause in $parent.Clauses) {
                            if ((Test-Contains $clause.Item2 $Call) -and (Test-ConstantFalse $clause.Item1)) { return $true }
                        }
                    }
                    if ($parent -is [System.Management.Automation.Language.StatementBlockAst]) {
                        $containingIndex = -1
                        for ($i = 0; $i -lt $parent.Statements.Count; $i++) {
                            if (Test-Contains $parent.Statements[$i] $Call) { $containingIndex = $i; break }
                        }
                        if ($containingIndex -gt 0) {
                            for ($i = 0; $i -lt $containingIndex; $i++) {
                                if (Test-TerminatingStatement $parent.Statements[$i]) { return $true }
                            }
                        }
                    }
                    $parent = $parent.Parent
                }
                return $false
            }

            $definitions = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                ($node.Name -ieq 'Assert-ContainerDetails' -or $node.Name -ieq 'Assert-OwnedNetworkEndpoints')
            }, $true))
            $counts = @($definitions | Group-Object { $_.Name.ToLowerInvariant() } | ForEach-Object {
                [pscustomobject]@{ Name = $_.Group[0].Name; Count = $_.Count }
            })
            $calls = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -eq 'Assert-NativeSmokeTextElementFits'
            }, $true) | ForEach-Object {
                $call = $_
                $owner = $call.Parent
                while ($owner -and $owner -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) { $owner = $owner.Parent }
                $lookups = @($owner.Body.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                    $node.Extent.EndOffset -le $call.Extent.StartOffset -and
                    ($node.Left.VariablePath.UserPath -in @('copyJsonLabel', 'endpointsLabel', 'copyIdLabel'))
                }, $true) | Group-Object { $_.Left.VariablePath.UserPath } | ForEach-Object {
                    $latest = $_.Group | Sort-Object { $_.Extent.StartOffset } -Descending | Select-Object -First 1
                    [pscustomobject]@{ Name = $latest.Left.VariablePath.UserPath; Text = $latest.Right.Extent.Text }
                })
                [pscustomobject]@{
                    Function = $owner.Name
                    Text = $call.Extent.Text
                    Dead = Test-CallDead $call $owner
                    Lookups = $lookups
                }
            })
            [pscustomobject]@{ FunctionCounts = $counts; Calls = $calls } | ConvertTo-Json -Depth 8 -Compress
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
        var json = output.ReplaceLineEndings("\n").Split('\n')
            .LastOrDefault(line => line.StartsWith('{'));
        Assert.False(string.IsNullOrWhiteSpace(json), $"PowerShell AST scan returned non-JSON output: {output}; script: {script}");
        using var document = JsonDocument.Parse(json!);
        var root = document.RootElement;
        var counts = root.GetProperty("FunctionCounts").EnumerateArray()
            .Select(value => new FunctionCount(value.GetProperty("Name").GetString() ?? "",
                value.GetProperty("Count").GetInt32())).ToArray();
        var calls = root.GetProperty("Calls").EnumerateArray().Select(ParseHarnessCall).ToArray();
        return new HarnessAnalysis(counts, calls);
    }

    private static HarnessCall ParseHarnessCall(JsonElement value)
    {
        var lookups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lookup in value.GetProperty("Lookups").EnumerateArray())
            lookups[lookup.GetProperty("Name").GetString() ?? ""] = lookup.GetProperty("Text").GetString() ?? "";
        return new HarnessCall(
            value.GetProperty("Function").GetString() ?? "",
            value.GetProperty("Text").GetString() ?? "",
            value.GetProperty("Dead").GetBoolean(),
            lookups);
    }

    private sealed record HarnessAnalysis(IReadOnlyList<FunctionCount> FunctionCounts, IReadOnlyList<HarnessCall> Calls);
    private sealed record FunctionCount(string Name, int Count);
    private sealed record HarnessCall(
        string Function,
        string Text,
        bool Dead,
        IReadOnlyDictionary<string, string> Lookups);
}
