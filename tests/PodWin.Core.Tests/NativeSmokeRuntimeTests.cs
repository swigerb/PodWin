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
    public void AssertFocusedIdRetriesTornDownElementsAndPreservesTimeoutFailure()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var function = FunctionBody(source, "function Assert-FocusedId(");
        var normalizedFunction = NormalizeWhitespace(function);
        Assert.True(
            normalizedFunction.StartsWith(
                "function Assert-FocusedId([string] $Id, [string] $Description, [switch] $Prefix) { $focused = Wait-ForUiOptional {",
                StringComparison.Ordinal),
            "Assert-FocusedId must start by assigning the Wait-ForUiOptional retry before any early return.");

        var conditionStart = function.IndexOf("$focused = Wait-ForUiOptional {", StringComparison.Ordinal);
        Assert.True(conditionStart >= 0, "Assert-FocusedId retry condition was not found.");
        conditionStart += "$focused = Wait-ForUiOptional {".Length;

        var timeoutArgument = "} ($TimeoutSeconds * 1000)";
        var timeoutStart = function.IndexOf(timeoutArgument, conditionStart, StringComparison.Ordinal);
        Assert.True(timeoutStart >= 0, "Assert-FocusedId caller timeout was not found.");

        var condition = function[conditionStart..timeoutStart];
        Assert.DoesNotContain("trap", condition, StringComparison.OrdinalIgnoreCase);
        Assert.Single(
            Regex.Matches(condition, @"\bcatch\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        Assert.Matches(
            @"catch\s+\[System\.Windows\.Automation\.ElementNotAvailableException\]\s*\{\s*\$null\s*\}",
            condition);

        var waitForUiOptional = NormalizeWhitespace(
            FunctionBody(source, "function Wait-ForUiOptional("));
        Assert.Contains(
            "function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) { $optionalDeadline = [DateTime]::UtcNow.AddMilliseconds($Milliseconds) while ([DateTime]::UtcNow -lt $optionalDeadline) {",
            waitForUiOptional,
            StringComparison.Ordinal);

        var tail = NormalizeWhitespace(function[timeoutStart..]);
        Assert.Single(
            Regex.Matches(tail, @"\(\$TimeoutSeconds \* 1000\)", RegexOptions.CultureInvariant));
        Assert.Contains(
            NormalizeWhitespace(
                "} ($TimeoutSeconds * 1000)\n" +
                "if ($focused) { return }\n" +
                "$actual = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }\n" +
                "$focusedDetails = Format-FocusedElementFailureDetails $actual\n" +
                "[Console]::Error.WriteLine(\"FocusedIdFailed; Expected=$Id; $focusedDetails; Description=$Description\")\n" +
                "throw \"The focused UIA element did not match $Id.\""),
            tail,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeDialogOpenersExistInXamlOrCodeBehindAllowlist()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var xamlIds = Directory.EnumerateFiles(RepoFile("src", "PodWin.App"), "*.xaml",
                SearchOption.AllDirectories)
            .SelectMany(path => Regex.Matches(
                File.ReadAllText(path),
                @"AutomationProperties\.AutomationId=""([^""]+)""",
                RegexOptions.CultureInvariant))
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        // Explicitly allow IDs assembled by code-behind instead of declared literally in XAML.
        var codeBehindAllowlist = new HashSet<string>(StringComparer.Ordinal)
        {
            "ContainerDetails_", "VolumesRowDetails_", ImageRowKeys.ActionsPrefix, "CloseButton",
            // Assembled or dynamically assigned from PodWin.App code-behind.
            "AgentSandboxesMcpSetupGuideLink", "ApplyUpdate", "DownloadUpdate",
            "DirectStartupToggle", "ImagesPullOpenButton"
        };
        var imagesMarkup = XDocument.Load(
            RepoFile("src", "PodWin.App", "ImagesPage.xaml"));
        Assert.Contains(
            imagesMarkup.Descendants(),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "{x:Bind ActionsAutomationId}");
        var boundActionPrefixes = new HashSet<string>(StringComparer.Ordinal)
        {
            ImageRowKeys.ActionsPrefix
        };
        var testSource = HarnessSource.ReadNativeSmokeRuntimeTestsSource().ReplaceLineEndings("\n");
        var allowlistStart = testSource.IndexOf(
            "var codeBehindAllowlist = new HashSet<string>", StringComparison.Ordinal);
        var allowlistEnd = testSource.IndexOf("var openerPattern =", allowlistStart,
            StringComparison.Ordinal);
        Assert.True(allowlistStart >= 0 && allowlistEnd > allowlistStart);
        var allowlistSource = testSource[allowlistStart..allowlistEnd];
        Assert.Contains("ImageRowKeys.ActionsPrefix", allowlistSource, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ImagesRowActions_\"", allowlistSource, StringComparison.Ordinal);
        var openerPattern = new Regex(
            @"Close-Dialog\s+'[^'\r\n]*'\s+'([^'\r\n]+)'(?<rest>[^\r\n]*)",
            RegexOptions.CultureInvariant);
        foreach (Match match in openerPattern.Matches(source))
        {
            var opener = match.Groups[1].Value;
            var rest = match.Groups["rest"].Value;
            var openerPrefix = rest.Contains("-OpenerPrefix", StringComparison.Ordinal);
            var exists = codeBehindAllowlist.Contains(opener) ||
                xamlIds.Contains(opener) ||
                (openerPrefix && (xamlIds.Any(id => id.StartsWith(opener, StringComparison.Ordinal)) ||
                    boundActionPrefixes.Contains(opener)));
            Assert.True(exists, $"Close-Dialog opener '{opener}' is stale or virtualized; add it to XAML or the code-behind allowlist.");
        }
    }

    [Fact]
    public async Task ContainerCreatedUsesRawHelpTextAndIso8601Assertion()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var created = source.IndexOf(
            "$rawCreated = $created.Current.HelpText", StringComparison.Ordinal);
        var assertion = source.IndexOf(
            "Assert-RawIso8601Timestamp $rawCreated '2026-01-01T00:00:00Z'", created, StringComparison.Ordinal);
        Assert.True(created >= 0 && assertion > created,
            "Container details must read the Created HelpText and assert the raw ISO-8601 timestamp.");
        Assert.Contains("Find-PodWinToolTip '2026-01-01T00:00:00Z'", source,
            StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-RawIso8601Timestamp"],
            """
            Assert-RawIso8601Timestamp '2026-01-01T00:00:00Z' '2026-01-01T00:00:00Z'
            $invalidRejected = $false
            try {
                Assert-RawIso8601Timestamp 'January 1, 2026' '2026-01-01T00:00:00Z'
            } catch {
                $invalidRejected = $true
            }
            [pscustomobject]@{ InvalidRejected = $invalidRejected } | ConvertTo-Json -Compress
            """);
        Assert.True(run.ExitCode == 0, $"ISO-8601 behavior probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("InvalidRejected").GetBoolean());
    }

    [Fact]
    public async Task ListItemEnumerationTreatsMissingListAsEmptyAndReturnsPresentItems()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable", "Get-ListItems"],
            """
            $fakeList = [pscustomobject]@{}
            $fakeList | Add-Member -MemberType ScriptMethod -Name FindAll -Value {
                param($Scope, $Condition)
                @('first', 'second')
            }
            $missingItems = @(Get-ListItems $null)
            $presentItems = @(Get-ListItems $fakeList)
            [pscustomobject]@{
                MissingCount = $missingItems.Count
                PresentCount = $presentItems.Count
                PresentItems = $presentItems
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"List enumeration probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(0, document.RootElement.GetProperty("MissingCount").GetInt32());
        Assert.Equal(2, document.RootElement.GetProperty("PresentCount").GetInt32());
        Assert.Equal(
            ["first", "second"],
            document.RootElement.GetProperty("PresentItems").EnumerateArray()
                .Select(item => item.GetString()));
    }

    [Fact]
    public async Task ContainerOverviewScrollRevealExposesRuntimeNameOnlyAfterScroll()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        Assert.Contains(
            "Resolve-OverviewElement { By-Id $rows[$row][0] } $card",
            source,
            StringComparison.Ordinal);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Scroll-ElementIntoView", "Resolve-OverviewElement", "Wait-ForUiOptional"],
            """
            $script:scrolled = $false
            $script:missing = 0
            function Assert-Running { }
            function Scroll-ElementIntoView($Element, [string] $Description) {
                # The scroll to the row itself takes the row out of UI Automation for the next look.
                if ($script:scrolled) { $script:missing = 1 }
                $script:scrolled = $true
            }
            function By-Id([string] $Id) {
                if ($script:missing -gt 0) { $script:missing--; return $null }
                if ($script:scrolled) { return [pscustomobject]@{ Current = [pscustomobject]@{ Name = 'RuntimeName' } } }
                return $null
            }
            class FakeCard {
                [bool] TryGetCurrentPattern([object] $pattern, [ref] $scroll) { $scroll = $null; return $false }
            }
            $element = Resolve-OverviewElement { By-Id 'RuntimeName' } ([FakeCard]::new()) 'RuntimeName Overview label'
            [pscustomobject]@{ Scrolled = $script:scrolled; Name = $element.Current.Name } | ConvertTo-Json -Compress
            """);
        Assert.True(run.ExitCode == 0, $"Fake scroll reveal failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Scrolled").GetBoolean());
    }

    [Fact]
    public void ContainerOverviewScrollRevealStepsVirtualizedRowsAndRequeriesEachPosition()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var resolver = FunctionBody(source, "function Resolve-OverviewElement(");

        Assert.Contains(
            "@(0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100)",
            resolver, StringComparison.Ordinal);
        Assert.Contains("foreach ($position in $positions)", resolver, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 75", resolver, StringComparison.Ordinal);
        var setPosition = resolver.IndexOf(
            "$scroll.SetScrollPercent(", StringComparison.Ordinal);
        var requery = resolver.IndexOf(
            "$element = & $Find", setPosition, StringComparison.Ordinal);
        Assert.True(setPosition >= 0 && requery > setPosition,
            "each scroll step must be followed by a fresh virtualization query");
        Assert.Contains("if ($element) { break }", resolver, StringComparison.Ordinal);
        Assert.Contains(
            "$Description was not realized while stepping through its overview card.",
            resolver, StringComparison.Ordinal);
    }

    private static readonly TimeSpan harnessHelperStartupBound = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan harnessHelperCompletionBound = TimeSpan.FromMinutes(5);
    // The AST audit walks the full 9,000-line native harness; public hosted VMs
    // can legitimately take longer than the private-runner baseline under load.
    private static readonly TimeSpan focusedElementAuditCompletionBound = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan automaticVariableStartupBound = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan automaticVariableCompletionBound = TimeSpan.FromMinutes(5);
}
