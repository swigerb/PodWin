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

        AssertLf199CSharpConstructorCalls(containerSource, "ContainerDetailsDialog",
            "#if PODWIN_UI_SMOKE\n        NativeSmokeTextLayoutProbe.Attach(\n            DialogBody,\n            NativeSmokeTextLayoutProbe.ContainerDetailsRevealLabelAutomationId);\n        NativeSmokeTextLayoutProbe.Attach(\n            DialogBody,\n            NativeSmokeTextLayoutProbe.ContainerDetailsCopyJsonLabelAutomationId);\n#endif");
        AssertLf199CSharpConstructorCalls(networkSource, "NetworksPage",
            "#if PODWIN_UI_SMOKE\n        NativeSmokeTextLayoutProbe.AttachAll(NetworksList,\n            NativeSmokeTextLayoutProbe.NetworksEndpointsLabelAutomationId);\n        NativeSmokeTextLayoutProbe.AttachAll(NetworksList,\n            NativeSmokeTextLayoutProbe.NetworksCopyIdLabelAutomationId);\n#endif");

        AssertProbeConstantMatchesXaml(probeSource, "ContainerDetailsCopyJsonLabelAutomationId",
            @"src\PodWin.App\ContainerDetailsDialog.xaml", "ContainerDetailsCopyJsonLabel");
        AssertProbeConstantMatchesXaml(probeSource, "NetworksEndpointsLabelAutomationId",
            @"src\PodWin.App\NetworksPage.xaml", "NetworksEndpointsLabel");
        AssertProbeConstantMatchesXaml(probeSource, "NetworksCopyIdLabelAutomationId",
            @"src\PodWin.App\NetworksPage.xaml", "NetworksCopyIdLabel");

        AssertLf199NormalizedHash(probeSource, "public static void Attach",
            "    public static void AttachAll", "CFF80EE258580B6CBEB4D0A391F330F5D4EA7FB7BE5C059BA8B282863AA1163F");
        AssertLf199NormalizedHash(SourceTree.Read(@"tools\Test-Startup.ps1"),
            "function Find-DescendantByIdPrefix", "function By-IdPrefix",
            "349BA2C6B2C3A08C28AC5298DAD65CB90CF13B915669A7FD36D51C25482BD7B9");
        AssertLf199NormalizedHash(SourceTree.Read(@"tools\Test-Startup.ps1"),
            "function Assert-NativeSmokeTextLayoutProbe(", "function Assert-NativeSmokeTextElementFits(",
            "39F3A83B89E165F978DB9045536F17CF9E8D73DEFCD6EB38AC7308CB878CA206");
        AssertLf199NormalizedHash(SourceTree.Read(@"tools\Test-Startup.ps1"),
            "function Assert-NativeSmokeTextElementFits(", "function Assert-ContainerOverviewAlignment",
            "F01384B6DA57ED19F4C4B58AABCD0193C1CD64E1D9C7F0EDA462208FC93E3648");
        AssertLf199NormalizedHash(probeSource, "public static void AttachAll",
            "    private static void Publish", "30E77F076046F4F257320F611B183DF48C2ECA754F8E676ABFA39548038FB6DE");
        AssertLf199NormalizedHash(probeSource, "private static IEnumerable<TextBlock> FindAllByAutomationId",
            "    private static TextBlock? FindByAutomationId", "75A23E167C16E016B62789407EE507B0C8D3A52EAF7A190CC808FD4E37C972E1");
    }

    [Fact]
    public async Task HarnessChecksEveryNewLabelInTheOwningScenarioThroughLiveAst()
    {
        var analysis = await ReadHarnessAnalysisAsync();
        foreach (var function in new[]
                 {
                     "Assert-ContainerDetails",
                     "Assert-PseudoLocaleContainerDetails",
                     "Assert-OwnedNetworkEndpoints",
                     "Assert-NativeSmokeTextLayoutProbe",
                     "Assert-NativeSmokeTextElementFits",
                     "Find-DescendantByIdPrefix"
                 })
        {
            Assert.Equal(1, Assert.Single(analysis.FunctionCounts,
                item => item.Name.Equals(function, StringComparison.OrdinalIgnoreCase)).Count);
        }

        AssertHarnessCall(analysis.Calls, "Assert-ContainerDetails",
            "Assert-NativeSmokeTextElementFits $copyJsonLabel 'Container details Copy JSON label'",
            "copyJsonLabel", "By-Id 'ContainerDetailsCopyJsonLabel'");
        AssertHarnessCall(analysis.Calls, "Assert-PseudoLocaleContainerDetails",
            "Assert-NativeSmokeTextElementFits $copyJsonLabel 'pseudo Copy JSON label'",
            "copyJsonLabel", "By-Id 'ContainerDetailsCopyJsonLabel'");
        AssertHarnessCall(analysis.Calls, "Assert-OwnedNetworkEndpoints",
            "Assert-NativeSmokeTextElementFits $endpointsLabel \"$Theme network endpoints label\"",
            "endpointsLabel", "Find-DescendantByIdPrefix $endpoint 'NetworksEndpointsLabel'");
        AssertHarnessCall(analysis.Calls, "Assert-OwnedNetworkEndpoints",
            "Assert-NativeSmokeTextElementFits $copyIdLabel \"$Theme network Copy ID label\"",
            "copyIdLabel", "Find-DescendantByIdPrefix $copyButton 'NetworksCopyIdLabel'");

        AssertHarnessBinding(analysis.Bindings, "Assert-ContainerDetails", "copyJsonLabel",
            "Wait-InViewport", "By-Id 'ContainerDetailsCopyJsonLabel'");
        AssertHarnessBinding(analysis.Bindings, "Assert-ContainerDetails", "revealLabel",
            "Wait-ForUi", "By-Id 'ContainerDetailsRevealLabel'");
        AssertHarnessBinding(analysis.Bindings, "Assert-PseudoLocaleContainerDetails", "copyJsonLabel",
            "Wait-InViewport", "By-Id 'ContainerDetailsCopyJsonLabel'");
        AssertHarnessBinding(analysis.Bindings, "Assert-PseudoLocaleContainerDetails", "revealLabel",
            "Wait-InViewport", "By-Id 'ContainerDetailsRevealLabel'");
        AssertHarnessBinding(analysis.Bindings, "Assert-OwnedNetworkEndpoints", "endpoint",
            "Wait-ForUiOptional", "By-Id $endpointId");
        AssertHarnessBinding(analysis.Bindings, "Assert-OwnedNetworkEndpoints", "copyButton",
            "Wait-ForUiOptional", "By-Id $copyId");
        AssertHarnessBinding(analysis.Bindings, "Assert-OwnedNetworkEndpoints", "endpointsLabel",
            "Wait-InViewport", "Find-DescendantByIdPrefix $endpoint 'NetworksEndpointsLabel'");
        AssertHarnessBinding(analysis.Bindings, "Assert-OwnedNetworkEndpoints", "copyIdLabel",
            "Wait-InViewport", "Find-DescendantByIdPrefix $copyButton 'NetworksCopyIdLabel'");
    }

    private static void AssertLf199CSharpConstructorCalls(
        string source, string className, string expectedRegion)
    {
        var normalized = Lf199NormalizeLines(source);
        var region = Lf199NormalizeLines(expectedRegion);
        Assert.True(normalized.Contains($"public sealed partial class {className}", StringComparison.Ordinal),
            $"{className} class was not found.");
        var constructorMatch = Regex.Match(normalized,
            $@"(?m)^    public {Regex.Escape(className)}\(", RegexOptions.CultureInvariant);
        Assert.True(constructorMatch.Success, $"{className} constructor was not found.");
        var constructorStart = constructorMatch.Index;
        var constructorEnd = Lf199MatchingBraceEnd(normalized, normalized.IndexOf('{', constructorStart));
        var constructor = normalized.Substring(constructorStart, constructorEnd - constructorStart + 1);
        Assert.Contains(region, constructor, StringComparison.Ordinal);
        var directives = region.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => Regex.IsMatch(line, @"^\s*#(if|elif|else|define|undef)\b", RegexOptions.CultureInvariant))
            .ToArray();
        Assert.Single(directives);
        Assert.Equal("#if PODWIN_UI_SMOKE", directives[0].Trim());
        Assert.EndsWith("\n#endif", region.TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(constructor, @"NativeSmokeTextLayoutProbe\.Attach(?:All)?\s*\(",
            RegexOptions.CultureInvariant));
    }

    private static int Lf199MatchingBraceEnd(string source, int openBrace)
    {
        Assert.True(openBrace >= 0 && source[openBrace] == '{', "Missing opening brace.");
        var depth = 0;
        for (var index = openBrace; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            if (source[index] == '}' && --depth == 0) return index;
        }
        throw new InvalidOperationException("Missing closing brace.");
    }

    private static void AssertLf199NormalizedHash(
        string source, string startMarker, string endMarker, string expected)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"Missing {startMarker}.");
        var body = Lf199NormalizeLines(source.Substring(start, end - start).TrimEnd());
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))));
    }

    private static string Lf199NormalizeLines(string value) =>
        value.Replace("\r\n", "\n").Replace('\r', '\n');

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
        string expectedLookup)
    {
        var call = Assert.Single(calls, item => item.Function.Equals(function, StringComparison.OrdinalIgnoreCase) &&
            Normalize(item.Text) == Normalize(expected));
        Assert.False(call.Dead, $"The {function} call is dead: {call.Text}");
        Assert.True(call.Lookups.TryGetValue(variable, out var lookup),
            $"No live AST assignment feeds ${variable} into {call.Text}.");
        Assert.Equal(Normalize(expectedLookup), Normalize(lookup!));
    }


    private static void AssertHarnessBinding(
        IReadOnlyList<HarnessBinding> bindings, string function, string variable,
        string expectedInvoker, string expectedLookup)
    {
        var binding = Assert.Single(bindings, item =>
            item.Function.Equals(function, StringComparison.OrdinalIgnoreCase) &&
            item.Variable.Equals(variable, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, binding.AssignmentCount);
        Assert.True(binding.RhsExactlyCommand,
            $"The RHS for ${variable} in {function} must be exactly one {expectedInvoker} command.");
        Assert.Equal(expectedInvoker, binding.Invoker);
        Assert.Equal(1, binding.ScriptBlockStatementCount);
        Assert.Equal(Normalize(expectedLookup), Normalize(binding.Lookup));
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

            function Test-Fit199Normalize([string] $Text) {
                return (($Text.Trim() -replace '\s+', ' '))
            }
            function Test-Fit199Contains([System.Management.Automation.Language.Ast] $Outer,
                [System.Management.Automation.Language.Ast] $Inner) {
                return $Inner.Extent.StartOffset -ge $Outer.Extent.StartOffset -and
                    $Inner.Extent.EndOffset -le $Outer.Extent.EndOffset
            }
            function Test-Fit199Terminating([System.Management.Automation.Language.Ast] $Node) {
                return $Node -is [System.Management.Automation.Language.ReturnStatementAst] -or
                    $Node -is [System.Management.Automation.Language.ThrowStatementAst] -or
                    $Node -is [System.Management.Automation.Language.ExitStatementAst] -or
                    $Node -is [System.Management.Automation.Language.BreakStatementAst] -or
                    $Node -is [System.Management.Automation.Language.ContinueStatementAst]
            }
            function Test-Fit199AllowedTerminator(
                [System.Management.Automation.Language.Ast] $Terminator,
                [System.Management.Automation.Language.Ast] $Statement) {
                $p = $Terminator.Parent
                if ($Terminator -is [System.Management.Automation.Language.ReturnStatementAst]) {
                    while ($p -and $p -ne $Statement) {
                        if ($p -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) { return $true }
                        $p = $p.Parent
                    }
                    return $false
                }
                if (-not ($Terminator -is [System.Management.Automation.Language.ThrowStatementAst])) { return $false }
                $p = $Terminator.Parent
                $block = $null
                while ($p -and $p -ne $Statement) {
                    if ($p -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) { return $false }
                    if ($p -is [System.Management.Automation.Language.StatementBlockAst] -and -not $block) {
                        $block = $p
                    }
                    $p = $p.Parent
                }
                if (-not $block -or -not ($block.Parent -is [System.Management.Automation.Language.IfStatementAst])) {
                    return $false
                }
                $if = $block.Parent
                foreach ($clause in $if.Clauses) {
                    if ($clause.Item2 -eq $block) { return $true }
                }
                return $false
            }
            function Test-Fit199EarlierStatementTerminates([System.Management.Automation.Language.Ast] $Block,
                [System.Management.Automation.Language.Ast] $Node) {
                if (-not ($Block.PSObject.Properties.Name -contains 'Statements')) { return $false }
                $index = -1
                for ($i = 0; $i -lt $Block.Statements.Count; $i++) {
                    if (Test-Fit199Contains $Block.Statements[$i] $Node) { $index = $i; break }
                }
                if ($index -le 0) { return $false }
                for ($i = 0; $i -lt $index; $i++) {
                    $statement = $Block.Statements[$i]
                    $terminators = @($statement.FindAll({
                        param($child) Test-Fit199Terminating $child
                    }, $true))
                    foreach ($terminator in $terminators) {
                        if (-not (Test-Fit199AllowedTerminator $terminator $statement)) { return $true }
                    }
                }
                return $false
            }
            function Test-Fit199AllowedInvoker([System.Management.Automation.Language.CommandAst] $Command) {
                return $Command.GetCommandName() -iin @('Wait-ForUi', 'Wait-ForUiOptional', 'Wait-InViewport')
            }
            function Test-Fit199Live([System.Management.Automation.Language.Ast] $Node,
                [System.Management.Automation.Language.FunctionDefinitionAst] $Owner) {
                if (@($Owner.Body.FindAll({
                    param($child)
                    $child -is [System.Management.Automation.Language.TrapStatementAst]
                }, $true)).Count -gt 0) { return $false }
                $parent = $Node.Parent
                while ($parent -and $parent -ne $Owner) {
                    if (Test-Fit199EarlierStatementTerminates $parent $Node) { return $false }
                    $allowed = $false
                    if ($parent -is [System.Management.Automation.Language.PipelineAst] -or
                        $parent -is [System.Management.Automation.Language.NamedBlockAst] -or
                        $parent -is [System.Management.Automation.Language.StatementBlockAst] -or
                        $parent -is [System.Management.Automation.Language.AssignmentStatementAst]) {
                        $allowed = $true
                    }
                    elseif ($parent -is [System.Management.Automation.Language.ScriptBlockAst]) {
                        $allowed = $parent.Parent -eq $Owner -or
                            $parent.Parent -is [System.Management.Automation.Language.ScriptBlockExpressionAst]
                    }
                    elseif ($parent -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) {
                        $allowed = $parent.Parent -is [System.Management.Automation.Language.CommandAst] -and
                            (Test-Fit199AllowedInvoker $parent.Parent)
                    }
                    elseif ($parent -is [System.Management.Automation.Language.CommandAst]) {
                        $allowed = Test-Fit199AllowedInvoker $parent
                    }
                    elseif ($parent -is [System.Management.Automation.Language.IfStatementAst]) {
                        $allowed = $false
                    }
                    if (-not $allowed) { return $false }
                    $parent = $parent.Parent
                }
                return $parent -eq $Owner
            }
            function Test-Fit199VariableUnsafe([System.Management.Automation.Language.FunctionDefinitionAst] $Owner,
                [string] $Variable) {
                $commands = @($Owner.Body.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -iin @('Set-Variable', 'New-Variable', 'Remove-Variable') -and
                    $node.Extent.Text -match ('(?i)(^|[^A-Za-z0-9_])' + [regex]::Escape($Variable) + '([^A-Za-z0-9_]|$)')
                }, $true))
                $refs = @($Owner.Body.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.VariableExpressionAst] -and
                    $node.VariablePath.UserPath -ieq $Variable -and
                    $Owner.Extent.Text.Substring(0, $node.Extent.StartOffset - $Owner.Extent.StartOffset) -match '\[ref\]\s*$'
                }, $true))
                return $commands.Count -gt 0 -or $refs.Count -gt 0
            }

            $pinnedFunctions = @(
                'Assert-ContainerDetails',
                'Assert-PseudoLocaleContainerDetails',
                'Assert-OwnedNetworkEndpoints',
                'Assert-NativeSmokeTextLayoutProbe',
                'Assert-NativeSmokeTextElementFits',
                'Find-DescendantByIdPrefix'
            )
            $definitions = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -iin $pinnedFunctions
            }, $true))
            $counts = @($pinnedFunctions | ForEach-Object {
                $name = $_
                [pscustomobject]@{ Name = $name; Count = @($definitions | Where-Object { $_.Name -ieq $name }).Count }
            })
            $calls = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -eq 'Assert-NativeSmokeTextElementFits'
            }, $true) | ForEach-Object {
                $call = $_
                $owner = $call.Parent
                while ($owner -and $owner -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) { $owner = $owner.Parent }
                $dead = -not (Test-Fit199Live $call $owner)
                $lookups = @()
                foreach ($argument in @($call.CommandElements | Where-Object {
                    $_ -is [System.Management.Automation.Language.VariableExpressionAst] -and
                    $_.VariablePath.UserPath -iin @('copyJsonLabel', 'endpointsLabel', 'copyIdLabel')
                })) {
                    $variable = $argument.VariablePath.UserPath
                    $assignments = @($owner.Body.FindAll({
                        param($node)
                        $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                        $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                        $node.Left.VariablePath.UserPath -ieq $variable
                    }, $true))
                    if ($assignments.Count -ne 1 -or
                        (Test-Fit199VariableUnsafe $owner $variable)) {
                        $dead = $true
                        continue
                    }
                    $lookupCommands = @($assignments[0].Right.FindAll({
                        param($node)
                        $node -is [System.Management.Automation.Language.CommandAst] -and
                        $node.GetCommandName() -iin @('By-Id', 'Find-DescendantByIdPrefix')
                    }, $true))
                    if ($lookupCommands.Count -ne 1) {
                        $dead = $true
                        continue
                    }
                    $lookups += [pscustomobject]@{ Name = $variable; Text = $lookupCommands[0].Extent.Text }
                }
                [pscustomobject]@{
                    Function = $owner.Name
                    Text = $call.Extent.Text
                    Dead = $dead
                    Lookups = $lookups
                }
            })
            $bindingVariables = @{
                'Assert-ContainerDetails' = @('copyJsonLabel', 'revealLabel')
                'Assert-PseudoLocaleContainerDetails' = @('copyJsonLabel', 'revealLabel')
                'Assert-OwnedNetworkEndpoints' = @('endpoint', 'copyButton', 'endpointsLabel', 'copyIdLabel')
            }
            $bindings = @($definitions | Where-Object { $bindingVariables.ContainsKey($_.Name) } | ForEach-Object {
                $owner = $_
                foreach ($variable in $bindingVariables[$owner.Name]) {
                    $assignments = @($owner.Body.FindAll({
                        param($node)
                        $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                        $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                        $node.Left.VariablePath.UserPath -ieq $variable
                    }, $true))
                    $lookup = ''
                    $invoker = ''
                    $rhsExactlyCommand = $false
                    $scriptBlockStatementCount = 0
                    if ($assignments.Count -eq 1) {
                        $rhs = $assignments[0].Right
                        $command = $null
                        if ($rhs -is [System.Management.Automation.Language.CommandAst]) {
                            $command = $rhs
                        }
                        elseif ($rhs -is [System.Management.Automation.Language.PipelineAst] -and
                            $rhs.PipelineElements.Count -eq 1 -and
                            $rhs.PipelineElements[0] -is [System.Management.Automation.Language.CommandAst]) {
                            $command = $rhs.PipelineElements[0]
                        }
                        if ($command) {
                            $rhsExactlyCommand = $true
                            $invoker = $command.GetCommandName()
                            $scriptBlocks = @($command.CommandElements | Where-Object {
                                $_ -is [System.Management.Automation.Language.ScriptBlockExpressionAst]
                            })
                            if ($scriptBlocks.Count -eq 1) {
                                $scriptBlock = $scriptBlocks[0].ScriptBlock
                                $blocks = @($scriptBlock.BeginBlock, $scriptBlock.ProcessBlock, $scriptBlock.EndBlock)
                                foreach ($block in $blocks) {
                                    if ($block) { $scriptBlockStatementCount += $block.Statements.Count }
                                }
                                $lookupCommands = @($scriptBlocks[0].ScriptBlock.FindAll({
                                    param($node)
                                    $node -is [System.Management.Automation.Language.CommandAst] -and
                                    $node.GetCommandName() -iin @('By-Id', 'Find-DescendantByIdPrefix')
                                }, $true))
                                if ($lookupCommands.Count -eq 1) { $lookup = $lookupCommands[0].Extent.Text }
                            }
                        }
                    }
                    [pscustomobject]@{
                        Function = $owner.Name
                        Variable = $variable
                        AssignmentCount = $assignments.Count
                        RhsExactlyCommand = $rhsExactlyCommand
                        Invoker = $invoker
                        ScriptBlockStatementCount = $scriptBlockStatementCount
                        Lookup = $lookup
                    }
                }
            })
            [pscustomobject]@{ FunctionCounts = $counts; Calls = $calls; Bindings = $bindings } | ConvertTo-Json -Depth 8 -Compress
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
        var bindings = root.GetProperty("Bindings").EnumerateArray().Select(value =>
            new HarnessBinding(
                value.GetProperty("Function").GetString() ?? "",
                value.GetProperty("Variable").GetString() ?? "",
                value.GetProperty("AssignmentCount").GetInt32(),
                value.GetProperty("RhsExactlyCommand").GetBoolean(),
                value.GetProperty("Invoker").GetString() ?? "",
                value.GetProperty("ScriptBlockStatementCount").GetInt32(),
                value.GetProperty("Lookup").GetString() ?? "")).ToArray();
        return new HarnessAnalysis(counts, calls, bindings);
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

    private sealed record HarnessAnalysis(
        IReadOnlyList<FunctionCount> FunctionCounts,
        IReadOnlyList<HarnessCall> Calls,
        IReadOnlyList<HarnessBinding> Bindings);
    private sealed record FunctionCount(string Name, int Count);
    private sealed record HarnessCall(
        string Function,
        string Text,
        bool Dead,
        IReadOnlyDictionary<string, string> Lookups);
    private sealed record HarnessBinding(
        string Function, string Variable, int AssignmentCount, bool RhsExactlyCommand,
        string Invoker, int ScriptBlockStatementCount, string Lookup);
}
