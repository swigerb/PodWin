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

public sealed class NativeSmokeRuntimeTests
{
    [Fact]
    public void AssertFocusedIdRetriesTornDownElementsAndPreservesTimeoutFailure()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        var testSource = File.ReadAllText(RepoFile(
            "tests", "PodWin.Core.Tests", "NativeSmokeRuntimeTests.cs")).ReplaceLineEndings("\n");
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains(
            "Resolve-OverviewElement { By-Id $rows[$row][0] } $card",
            source,
            StringComparison.Ordinal);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Scroll-ElementIntoView", "Resolve-OverviewElement"],
            """
            $script:scrolled = $false
            function Scroll-ElementIntoView($Element, [string] $Description) {
                $script:scrolled = $true
            }
            function By-Id([string] $Id) {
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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

    [Fact]
    public async Task EventsScenarioPinsTypedBurstAndHarnessJourney()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.EventsArgument]);
        List<RuntimeEvent> events = [];
        await foreach (var runtimeEvent in fake.CreateEventSource().SubscribeAsync(default))
            events.Add(runtimeEvent);

        Assert.True(fake.IsEventsScenario);
        Assert.Equal(SessionEventsViewModel.EventCapacity + 1, events.Count);
        Assert.All(events, runtimeEvent =>
        {
            Assert.Equal("container", runtimeEvent.Type);
            Assert.StartsWith("native-smoke-event-", runtimeEvent.Actor.ID);
            Assert.Empty(runtimeEvent.Actor.Attributes);
        });
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        Assert.Contains("--native-smoke-events", source, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-EventsJourney {");
        Assert.Contains("Assert-FocusedId 'SessionEventsList'", journey, StringComparison.Ordinal);
        Assert.Contains("IsKeyboardFocusable", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'session-events-owner-loss'", journey,
            StringComparison.Ordinal);
        Assert.Contains("The 100 most recent events are shown", journey, StringComparison.Ordinal);
        Assert.Contains("the stream ended", journey, StringComparison.Ordinal);
        Assert.Contains("the session or owner changed.", journey, StringComparison.Ordinal);
        Assert.Contains("Watch stopped.", journey, StringComparison.Ordinal);
        Assert.Contains("fresh idle event dialog", journey, StringComparison.Ordinal);
        Assert.Contains("PASS: event watch", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void EventsDialogPinsTheCrashSafePresentationContract()
    {
        var document = XDocument.Load(Path.Combine(
            AppContext.BaseDirectory, "AppSource", "SessionEventsDialog.xaml"));
        var xaml = document.ToString(SaveOptions.DisableFormatting);

        Assert.Contains("{x:Bind ViewModel.Events}", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"EventList\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Uid=\"SessionEventsList\"", xaml, StringComparison.Ordinal);
        Assert.Contains("IsTabStop=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Opened=\"Dialog_Opened\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Delay", File.ReadAllText(
            RepoFile("src", "PodWin.App", "SessionEventsDialog.xaml.cs")),
            StringComparison.Ordinal);

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.Null(document.Root!.Attribute("MaxWidth"));
        Assert.Equal("Close", (string?)document.Root.Attribute("DefaultButton"));
        Assert.Equal(["SessionEventsTimeHeader", "SessionEventsTypeHeader", "SessionEventsTargetHeader"],
            document.Descendants().Where(element => element.Name.LocalName == "TextBlock")
                .Select(element => (string?)element.Attribute(x + "Uid"))
                .Where(uid => uid?.EndsWith("Header", StringComparison.Ordinal) == true));
        var list = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "SessionEventsList");
        Assert.Null(list.Attribute("MaxHeight"));
        var timelineRow = document.Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "DialogSectionsRow");
        Assert.Equal("*", (string?)timelineRow.Attribute("Height"));
        var time = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute("Text") == "{x:Bind LocalTime}");
        Assert.Equal("{StaticResource PodWinMonospaceFont}", (string?)time.Attribute("FontFamily"));
        Assert.Equal("NoWrap", (string?)time.Attribute("TextWrapping"));
        var timeColumn = Assert.IsType<XElement>(time.Parent)
            .Descendants().First(element => element.Name.LocalName == "ColumnDefinition");
        Assert.Equal("{StaticResource PodWinSessionEventsTimeColumnWidth}",
            (string?)timeColumn.Attribute("Width"));
        Assert.Equal("{x:Bind UtcTimestamp}", (string?)time.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind UtcTimestamp}", (string?)time.Attribute("AutomationProperties.Name"));
        var warning = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "SessionEventsStreamWarning");
        Assert.Equal("Warning", (string?)warning.Attribute("Severity"));
        Assert.Equal("False", (string?)warning.Attribute("IsClosable"));
        Assert.Equal("{x:Bind ViewModel.IsStreamWarningVisible, Mode=OneWay}",
            (string?)warning.Attribute("IsOpen"));
        Assert.Equal("Polite", (string?)warning.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void EnvironmentNativeJourneyPinsCapabilityRowsAndZeroCallCopy()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-EnvironmentActions {");
        var expectations = FunctionBody(script,
            "function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {");
        var journeyWithExpectations = journey + expectations;

        foreach (var id in new[]
                 {
                     "EnvironmentCapability_DiscoveryInventory",
                     "EnvironmentCapability_Logs",
                     "EnvironmentCapability_OwnedImagePull",
                     "EnvironmentCapability_OrdinaryContainerActions",
                     "EnvironmentCapability_AgentSandboxCreation"
                 })
            Assert.Contains(id, journeyWithExpectations, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'EnvironmentCopyDiagnosticsButton'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", journey, StringComparison.Ordinal);
        Assert.Contains("opening/copying dispatches nothing", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeHarnessPinsOwnedElementFallbackAndCapabilityBuildList()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var helper = FunctionBody(script, "function Test-PodWinOwnedElement(");
        var helperTail = helper.IndexOf("\n}\n", helper.IndexOf("return $false", StringComparison.Ordinal),
            StringComparison.Ordinal);
        var prefix = helperTail >= 0 ? helper[..helperTail] : helper;

        Assert.Contains("$processId -ne 0", helper, StringComparison.Ordinal);
        Assert.Contains("$processId -eq $process.Id", helper, StringComparison.Ordinal);
        Assert.Contains("Get-UiParentElement $ancestor", helper, StringComparison.Ordinal);
        Assert.Contains("$walk -lt 32", helper, StringComparison.Ordinal);
        Assert.Contains("Get-UiWindowProcessId $windowHandle", helper, StringComparison.Ordinal);
        Assert.Contains("Get-UiWindowProcessId $ancestorHandle", helper, StringComparison.Ordinal);
        Assert.Contains("Test-UiElementUnavailable $_.Exception", helper, StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)",
            FunctionBody(script, "function Get-UiParentElement("),
            StringComparison.Ordinal);

        var helperStart = script.IndexOf("function Test-PodWinOwnedElement(", StringComparison.Ordinal);
        var helperEnd = script.IndexOf("\nfunction Set-UiValue(", helperStart, StringComparison.Ordinal);
        Assert.True(helperStart >= 0 && helperEnd > helperStart);
        var outsideHelper = script[..helperStart] + script[helperEnd..];
        Assert.Empty(Regex.Matches(
            outsideHelper,
            @"\.Current\.ProcessId\s+-eq\s+\$process\.Id",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        Assert.Empty(Regex.Matches(
            outsideHelper,
            @"\.Current\.ProcessId\s+-ne\s+\$process\.Id",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        var listMatch = Regex.Match(
            script,
            @"\$wslc305OnlySdkHostBuilds\s+=\s+@\(([^)]*)\)",
            RegexOptions.CultureInvariant);
        Assert.True(listMatch.Success, "Harness SdkOwner build list was not found.");
        var harnessBuilds = listMatch.Groups[1].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse)
            .ToHashSet();
        Assert.Equal(new HashSet<int> { 26100, 26200 }, harnessBuilds);

        var actions = FunctionBody(script, "function Assert-EnvironmentActions {");
        var expectations = FunctionBody(script,
            "function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {");
        var actionsWithExpectations = actions + expectations;
        Assert.Contains("$hostBuild = [Environment]::OSVersion.Version.Build", actions,
            StringComparison.Ordinal);
        Assert.Contains("$hostArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture", actions,
            StringComparison.Ordinal);
        Assert.Contains("Get-EnvironmentCapabilityExpectations $hostBuild $hostArchitecture", actions,
            StringComparison.Ordinal);
        Assert.Contains("Owned-session image pull. Not qualified.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Ordinary container actions. Not qualified.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Agent sandbox creation. Not qualified.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Needs a confirmed running owner.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Supported on this PC.", actionsWithExpectations,
            StringComparison.Ordinal);

        var operations = new[]
        {
            RuntimeOperation.PullImage,
            RuntimeOperation.ContainerCreateStartStopDelete,
            RuntimeOperation.CreateStartEnvironment
        };
        var expectedBuilds = harnessBuilds;
        var actualBuilds = new HashSet<int>();
        foreach (var build in new[] { 26100, 26200, 26300 })
        {
            var context = new RuntimeCapabilityContext(
                "3.0.4", "3.0.4", "3.0.3", build,
                RuntimeArchitecture.X64, RuntimeChannel.Direct);
            if (operations.Any(operation => !RuntimeCapabilities.Evaluate(context, operation).IsAvailable))
                actualBuilds.Add(build);
        }
        Assert.Equal(expectedBuilds, actualBuilds);
    }

    [Fact]
    public async Task NativeSmokeOwnedElementHelperExecutesPidHandleAndAncestorCases()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiWindowProcessId", "Get-UiRootElement", "Get-UiParentElement",
                "Write-UiOwnershipLookupFailure",
                "Test-UiElementUnavailable", "Test-PodWinOwnedElement"],
            """
            $process = [pscustomobject]@{ Id = 42 }
            $script:parentCalls = 0
            $script:windowCalls = 0
            $root = [pscustomobject]@{}
            $root | Add-Member -Force -MemberType ScriptMethod -Name Equals -Value {
                param($Other)
                [object]::ReferenceEquals($this, $Other)
            }
            function Get-UiRootElement { $root }
            function Get-UiParentElement($Element) {
                $script:parentCalls++
                if ($Element.ThrowParent) { throw [System.InvalidOperationException]::new('parent failed') }
                $Element.Parent
            }
            function Get-UiWindowProcessId([long] $WindowHandle) {
                $script:windowCalls++
                if ($WindowHandle -eq 300) { throw [System.ComponentModel.Win32Exception]::new('handle failed') }
                if ($WindowHandle -eq 100) { return 42 }
                if ($WindowHandle -eq 200) { return 7 }
                0
            }
            function New-FakeElement([int] $ProcessId, [long] $WindowHandle = 0, $Parent = $null) {
                $element = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = $ProcessId
                        NativeWindowHandle = $WindowHandle
                    }
                    Parent = $Parent
                    ThrowParent = $false
                }
                $element | Add-Member -Force -MemberType ScriptMethod -Name Equals -Value {
                    param($Other)
                    [object]::ReferenceEquals($this, $Other)
                }
                $element
            }

            $ownPid = Test-PodWinOwnedElement (New-FakeElement 42)
            $ownPidWalks = $script:parentCalls
            $foreignPid = Test-PodWinOwnedElement (New-FakeElement 7)
            $foreignPidWalks = $script:parentCalls
            $ownHandle = Test-PodWinOwnedElement (New-FakeElement 0 100)
            $foreignHandle = Test-PodWinOwnedElement (New-FakeElement 0 200)
            $ownAncestorHandle = New-FakeElement 0 100
            $foreignAncestorHandle = New-FakeElement 0 200
            $ownAncestorWindow = Test-PodWinOwnedElement (New-FakeElement 0 0 $ownAncestorHandle)
            $foreignAncestorWindow = Test-PodWinOwnedElement (New-FakeElement 0 0 $foreignAncestorHandle)
            $ancestor = New-FakeElement 42
            $ownAncestor = Test-PodWinOwnedElement (New-FakeElement 0 0 $ancestor)
            $rootOnly = Test-PodWinOwnedElement (New-FakeElement 0 0 $root)
            $throwingHandle = Test-PodWinOwnedElement (New-FakeElement 0 300)
            $throwingChild = New-FakeElement 0 0
            $throwingChild.ThrowParent = $true
            $throwingAncestor = Test-PodWinOwnedElement $throwingChild
            $noCurrent = [pscustomobject]@{ Current = $null }
            [pscustomobject]@{
                OwnPid = $ownPid
                OwnPidWalks = $ownPidWalks
                ForeignPid = $foreignPid
                ForeignPidWalks = $foreignPidWalks
                OwnHandle = $ownHandle
                ForeignHandle = $foreignHandle
                OwnAncestorWindow = $ownAncestorWindow
                ForeignAncestorWindow = $foreignAncestorWindow
                OwnAncestor = $ownAncestor
                RootOnly = $rootOnly
                ThrowingHandle = $throwingHandle
                ThrowingAncestor = $throwingAncestor
                NullElement = Test-PodWinOwnedElement $null
                NullCurrent = Test-PodWinOwnedElement $noCurrent
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0,
            $"Owned-element behavior probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("OwnPid").GetBoolean());
        Assert.Equal(0, document.RootElement.GetProperty("OwnPidWalks").GetInt32());
        Assert.False(document.RootElement.GetProperty("ForeignPid").GetBoolean());
        Assert.Equal(0, document.RootElement.GetProperty("ForeignPidWalks").GetInt32());
        Assert.True(document.RootElement.GetProperty("OwnHandle").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ForeignHandle").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OwnAncestorWindow").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ForeignAncestorWindow").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OwnAncestor").GetBoolean());
        Assert.False(document.RootElement.GetProperty("RootOnly").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ThrowingHandle").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ThrowingAncestor").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullElement").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullCurrent").GetBoolean());
    }

    [Fact]
    public async Task NativeSmokeOwnedElementHelperPropagatesPipelineStoppedAndReportsFailures()
    {
        var helper = FunctionBody(
            File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n"),
            "function Test-PodWinOwnedElement(");
        Assert.Equal(2, Regex.Count(
            helper,
            @"catch \[System\.Management\.Automation\.PipelineStoppedException\] \{ throw \}",
            RegexOptions.CultureInvariant));

        var stopRun = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiWindowProcessId", "Get-UiRootElement", "Get-UiParentElement",
                "Write-UiOwnershipLookupFailure",
                "Test-UiElementUnavailable", "Test-PodWinOwnedElement"],
            """
            $process = [pscustomobject]@{ Id = 42 }
            $root = [pscustomobject]@{}
            function Get-UiRootElement { $root }
            function Get-UiParentElement($Element) { $null }
            function Get-UiWindowProcessId([long] $WindowHandle) {
                throw [System.Management.Automation.PipelineStoppedException]::new()
            }
            $element = [pscustomobject]@{
                Current = [pscustomobject]@{ ProcessId = 0; NativeWindowHandle = 300 }
            }
            $propagated = $false
            try {
                $null = Test-PodWinOwnedElement $element
            }
            catch [System.Management.Automation.PipelineStoppedException] {
                $propagated = $true
            }
            @{ Propagated = $propagated } | ConvertTo-Json -Compress
            """);

        Assert.NotEqual(0, stopRun.ExitCode);
        Assert.Empty(stopRun.Output);

        var failureRun = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiWindowProcessId", "Get-UiRootElement", "Get-UiParentElement",
                "Write-UiOwnershipLookupFailure",
                "Test-UiElementUnavailable", "Test-PodWinOwnedElement"],
            """
            $process = [pscustomobject]@{ Id = 42 }
            $root = [pscustomobject]@{}
            function Get-UiRootElement { $root }
            function Get-UiParentElement($Element) { $null }
            function Get-UiWindowProcessId([long] $WindowHandle) {
                throw [System.InvalidOperationException]::new(
                    'private lookup detail',
                    [System.ArgumentException]::new('inner private detail'))
            }
            $element = [pscustomobject]@{
                Current = [pscustomobject]@{ ProcessId = 0; NativeWindowHandle = 300 }
            }
            @{ Owned = Test-PodWinOwnedElement $element } | ConvertTo-Json -Compress
            """);

        Assert.True(failureRun.ExitCode == 0,
            $"Failure-reporting probe failed: {failureRun.Output}\n{failureRun.Error}");
        using var failureDocument = JsonDocument.Parse(failureRun.Output.Trim());
        Assert.False(failureDocument.RootElement.GetProperty("Owned").GetBoolean());
        var diagnostic = failureRun.Error.ReplaceLineEndings("\n").TrimEnd('\n');
        Assert.Equal(
            "OwnershipLookupFailed; Stage=ancestor; Type=System.InvalidOperationException; " +
            "InnerType=System.ArgumentException; HResult=0x80131509",
            diagnostic);
        Assert.DoesNotContain("private lookup detail", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("inner private detail", diagnostic, StringComparison.Ordinal);
        Assert.Single(diagnostic.Split('\n'));
    }

    [Fact]
    public async Task NativeSmokeCapabilityRowsExecuteQualifiedSelectionByHostBuild()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var expectationFunction = FunctionBody(script,
            "function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {");
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable"],
            $$"""
            $wslc305OnlySdkHostBuilds = @(26100, 26200)
            {{expectationFunction}}
            $rowsByBuild = [ordered]@{}
            foreach ($Build in @(26100, 26200, 26300)) {
                foreach ($Architecture in @(
                    [System.Runtime.InteropServices.Architecture]::X64,
                    [System.Runtime.InteropServices.Architecture]::Arm64)) {
                    $capabilityExpectations = Get-EnvironmentCapabilityExpectations $Build $Architecture
                    $rowsByBuild["$Build/$Architecture"] = @($capabilityExpectations |
                        ForEach-Object { "$($_[0])=$($_[1])" })
                }
            }
            $rowsByBuild | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0,
            $"Capability-row behavior probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var notQualified = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EnvironmentCapability_OwnedImagePull"] = "Owned-session image pull. Not qualified.",
            ["EnvironmentCapability_OrdinaryContainerActions"] = "Ordinary container actions. Not qualified.",
            ["EnvironmentCapability_AgentSandboxCreation"] = "Agent sandbox creation. Not qualified."
        };
        var qualified = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EnvironmentCapability_OwnedImagePull"] =
                "Owned-session image pull. Needs a confirmed running owner.",
            ["EnvironmentCapability_OrdinaryContainerActions"] =
                "Ordinary container actions. Supported on this PC.",
            ["EnvironmentCapability_AgentSandboxCreation"] =
                "Agent sandbox creation. Supported on this PC."
        };
        var arm64NotQualified = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EnvironmentCapability_DiscoveryInventory"] = "Discovery and inventory. Not qualified.",
            ["EnvironmentCapability_Logs"] = "Container logs. Not qualified.",
            ["EnvironmentCapability_OwnedImagePull"] = "Owned-session image pull. Not qualified.",
            ["EnvironmentCapability_OrdinaryContainerActions"] = "Ordinary container actions. Not qualified.",
            ["EnvironmentCapability_AgentSandboxCreation"] = "Agent sandbox creation. Not qualified."
        };
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26100/X64"), notQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26200/X64"), notQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26300/X64"), qualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26100/Arm64"), arm64NotQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26200/Arm64"), arm64NotQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26300/Arm64"), arm64NotQualified);
    }

    private static void AssertExpectedCapabilityRows(
        JsonElement rows, Dictionary<string, string> expected)
    {
        var actual = rows.EnumerateArray()
            .Select(row => row.GetString()!)
            .Select(row => row.Split('=', 2))
            .Where(parts => expected.ContainsKey(parts[0]))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
        Assert.Equal(expected.OrderBy(item => item.Key), actual.OrderBy(item => item.Key));
    }

    [Fact]
    public void NativeSmokeFailureDiagnosticPinsInnermostExceptionTypeWithoutMessage()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var innermostStart = script.IndexOf("$innermostException = $failure.Exception",
            StringComparison.Ordinal);
        Assert.True(innermostStart >= 0, "Innermost smoke exception traversal was not found.");
        var diagnosticEnd = script.IndexOf("    exit 1", innermostStart, StringComparison.Ordinal);
        Assert.True(diagnosticEnd > innermostStart);
        var smokeDiagnostic = script[innermostStart..diagnosticEnd];
        Assert.Contains("while ($innermostException.InnerException)", smokeDiagnostic,
            StringComparison.Ordinal);
        Assert.Contains("InnerType=$($innermostException.GetType().FullName)", smokeDiagnostic,
            StringComparison.Ordinal);
        Assert.DoesNotContain(".Message", smokeDiagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeSmokeImageTagUsesTheOwnedSessionAndVerifiesTheAlias()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ImageTagArgument]);
        using var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        using var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        var session = new RuntimeSession(70, "PodWin");
        var port = new NativeSmokeImageMutationPort(fake, session, NativeSmokeRuntime.TagAliasReference);
        var inventory = await port.ReadInventoryAsync(default);
        var plan = ImageMutationPlanner.CreateTagPlan(
            inventory, NativeSmokeRuntime.SmokeImageId, NativeSmokeRuntime.TagAliasReference);

        var service = new ImageMutationService(port);
        var result = await service.ExecuteAsync(plan, service.Confirm(plan), default);

        Assert.True(result.IsSuccess);
        Assert.Contains("owned:image-tag", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeImageTagRunsAlone()
    {
        var error = Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ImageTagArgument, NativeSmokeRuntime.EventsArgument]));
        Assert.StartsWith(
            "The image-tag native smoke scenario runs alone.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeImageTagJourneyIsPinned()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains("[switch] $ImageTag", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-image-tag", script, StringComparison.Ordinal);
        foreach (var scenario in new[]
                 {
                     "collision", "already-tagged", "alias success", "stale-plan",
                     "uncertain outcome"
                 })
            Assert.Contains(scenario, script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PASS: local tag cancel", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerActionScenarioUsesAFullIdAndCountsOnlyDispatchedMutations()
    {
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument]);
        var inventory = await fake.RunAsync(
            ["--session", "UI smoke", "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);

        Assert.Contains(NativeSmokeRuntime.ContainerActionsId, inventory.StandardOutput,
            StringComparison.Ordinal);
        Assert.Equal(64, NativeSmokeRuntime.ContainerActionsId.Length);
        Assert.Equal(0, fake.ContainerMutations);

        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        foreach (var arguments in new[]
        {
            ContainerLifecycleCommandBuilder.BuildStop(
                new(69, "UI smoke"), NativeSmokeRuntime.ContainerActionsId, context),
            ContainerLifecycleCommandBuilder.BuildRestart(
                new(69, "UI smoke"), NativeSmokeRuntime.ContainerActionsId, context),
            ContainerLifecycleCommandBuilder.BuildRemove(
                new(69, "UI smoke"), NativeSmokeRuntime.ContainerActionsId, context, true, true)
        })
            await fake.RunAsync(arguments, default);

        Assert.Equal(3, fake.ContainerMutations);
    }

    [Fact]
    public void ContainerActionNativeJourneyCancelsStopAndDeleteWithDefaultOffOptions()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains("[switch] $ContainerActions", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-container-actions", script, StringComparison.Ordinal);
        Assert.Contains("foreach ($action in 'Stop', 'Delete')", script, StringComparison.Ordinal);
        Assert.Contains("ContainerDeleteForce", script, StringComparison.Ordinal);
        Assert.Contains("ContainerDeleteVolumes", script, StringComparison.Ordinal);
        Assert.Contains("Save-HoverTooltipScreenshot 'container-delete-confirm-dark'", script,
            StringComparison.Ordinal);
        Assert.Contains("zero container mutations", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerStartScenarioCountsOneStartAndRefreshObservesRunning()
    {
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerStartArgument]);
        var session = new RuntimeSession(69, "UI smoke");
        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var stopped = await fake.RunAsync(
            ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);
        var stoppedInspect = await fake.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json",
                NativeSmokeRuntime.ContainerActionsId],
            default);

        Assert.Contains("\"State\":\"exited\"", stopped.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(0, stoppedInspect.ExitCode);
        Assert.Contains(NativeSmokeRuntime.ContainerActionsId, stoppedInspect.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains("\"Status\":\"exited\"", stoppedInspect.StandardOutput,
            StringComparison.Ordinal);
        await fake.RunAsync(
            ContainerLifecycleCommandBuilder.BuildStart(
                session, NativeSmokeRuntime.ContainerActionsId, context),
            default);
        var runningInspect = await fake.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json",
                NativeSmokeRuntime.ContainerActionsId],
            default);
        var running = await fake.RunAsync(
            ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);

        Assert.Equal(1, fake.ContainerMutations);
        Assert.Contains("container-start", fake.Trace, StringComparison.Ordinal);
        Assert.DoesNotContain("container-restart", fake.Trace, StringComparison.Ordinal);
        Assert.Contains("\"Status\":\"running\"", runningInspect.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains("\"State\":\"running\"", running.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerStartNativeJourneyIsPinnedToRowAndDetailsStart()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains("[switch] $ContainerStart", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-container-start", script, StringComparison.Ordinal);
        Assert.Contains("ContainerDetailsStart", script, StringComparison.Ordinal);
        Assert.Contains("ContainerStartAction_", script, StringComparison.Ordinal);
        Assert.Contains("one exact Start produced an observed Running refresh with no Restart",
            script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResourceUsageNativeScenarioCountsOnlyConfirmedFiniteReads()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        await using var service = new OwnedSessionService(fake, fake, new WslcClient(fake));
        await service.CreateAsync(
            NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedRequest, default);
        var target = new RuntimeSession(70, "PodWin");

        Assert.Equal(0, fake.ResourceUsageReads);
        var rows = await fake.ReadResourceUsageAsync(target, default);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1, fake.ResourceUsageReads);
        Assert.EndsWith(",owned:stats", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void ResourceUsageNativeJourneyPinsOpenCancelReadAndRefreshDispatches()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-OwnedSessionJourney {");

        Assert.Contains("Invoke-Button 'ContainerReadResourceUsage'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $networkTrace", journey, StringComparison.Ordinal);
        Assert.Contains("'Not reported'", journey, StringComparison.Ordinal);
        Assert.Contains("'0.00%'", journey, StringComparison.Ordinal);
        Assert.Contains("'0 B / 1 GiB'", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ContainerResourceUsageRefresh'", journey, StringComparison.Ordinal);
        Assert.Contains("$statsTrace = \"$statsTrace,owned:stats\"", journey, StringComparison.Ordinal);
        Assert.Contains("Cancel dispatched zero; each confirmed read dispatched exactly once",
            journey, StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeFirstRunCardPinsPostResizeAndKeyboardReachabilityEvidence()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var lines = script.Split('\n');
        var screenshot = Array.FindIndex(lines,
            line => line.Trim() == "Save-DetailsScreenshot 'containers-first-run-minimum-size'");
        Assert.True(screenshot >= 0, "Missing minimum-size first-run screenshot.");
        var gate = Array.FindIndex(lines, screenshot + 1,
            line => line.Trim() == "if ($MinimumSize) {");
        Assert.True(gate > screenshot,
            "The minimum-size gate must follow the first-run screenshot.");

        var firstFocusable = Array.FindIndex(lines, gate + 1,
            line => line.Trim() == "$firstFocusable = $null");
        Assert.True(firstFocusable == gate + 1,
            "The minimum-size gate must immediately precede $firstFocusable = $null.");

        var pass = Array.FindIndex(lines, firstFocusable + 1,
            line => line.Trim() ==
                "Write-Host \"PASS: Tab from the first-run card's first control focused Create session and made it fully visible inside the card viewport at 900x640.\"");
        Assert.True(pass >= 0, "Missing minimum-size Tab PASS line.");

        var tabSlice = string.Join("\n",
            lines.Skip(gate).Take(pass - gate + 1).Select(line => line.Trim()));
        var postPassStart = pass;
        var finalSetFocus = Array.FindIndex(lines, pass + 1,
            line => line.Trim() == "$firstFocusable.SetFocus()");
        Assert.True(finalSetFocus > pass,
            "Missing final $firstFocusable.SetFocus() anchor after the minimum-size Tab PASS line.");
        var postPassSlice = string.Join("\n",
            lines.Skip(postPassStart).Take(finalSetFocus - postPassStart + 1).Select(line => line.Trim()));

        var automationId = tabSlice.IndexOf(
            "$focusedAutomationId -eq 'FirstRunSessionAction' -and",
            StringComparison.Ordinal);
        var createName = tabSlice.IndexOf(
            "$focusedName -eq 'Create session'",
            StringComparison.Ordinal);
        Assert.True(automationId >= 0 && createName > automationId,
            "The Create session AutomationId and Name checks must both exist in order.");

        var loopHeader = "for ($tabIndex = 1; $tabIndex -le 8; $tabIndex++) {";
        var loopHeaderIndex = tabSlice.IndexOf(loopHeader, StringComparison.Ordinal);
        Assert.True(loopHeaderIndex >= 0, "Missing minimum-size Tab loop header.");
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == loopHeader));

        var startingCompare = "[System.Windows.Automation.Automation]::Compare($focused, $firstFocusable)";
        var startingCompareIndex = tabSlice.IndexOf(startingCompare, StringComparison.Ordinal);
        Assert.True(startingCompareIndex >= 0 && startingCompareIndex < loopHeaderIndex,
            "The starting-focus proof must exist before the Tab loop.");

        var focusedDetails = "$focusedDetails = Format-FocusedElementFailureDetails $focused";
        var tabPathAdd = "$tabPath.Add(\"Tab${tabIndex}:$focusedDetails\")";
        var loopDetailsIndex = tabSlice.IndexOf(focusedDetails, StringComparison.Ordinal);
        var loopPathIndex = tabSlice.IndexOf(tabPathAdd, StringComparison.Ordinal);
        Assert.True(loopDetailsIndex > loopHeaderIndex &&
            loopPathIndex > loopDetailsIndex,
            "The Tab loop must record focused-element details and append the Tab path in order.");

        var createViewport = "$createSessionViewport = Get-ViewportChain $createSession";
        Assert.Contains(createViewport, tabSlice, StringComparison.Ordinal);

        var reachedFalse = "$createSessionReached = $false";
        var reachedTrue = "$createSessionReached = $true";
        var reachedFalseIndex = tabSlice.IndexOf(reachedFalse, StringComparison.Ordinal);
        var reachedTrueIndex = tabSlice.IndexOf(reachedTrue, StringComparison.Ordinal);
        Assert.True(reachedFalseIndex >= 0 && reachedFalseIndex < loopHeaderIndex,
            "The $createSessionReached initializer must exist before the Tab loop.");
        Assert.True(reachedTrueIndex > createName &&
            reachedTrueIndex > automationId,
            "The $createSessionReached success assignment must follow the Create session identity checks.");
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == reachedFalse));
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == reachedTrue));

        var visibleFalse = "$createSessionVisible = $false";
        var visibleTrue = "$createSessionVisible = $true";
        var visibilityWhile = "while ([DateTime]::UtcNow -lt $visibilityDeadline) {";
        var visibleFalseIndex = tabSlice.IndexOf(visibleFalse, StringComparison.Ordinal);
        var visibleTrueIndex = tabSlice.IndexOf(visibleTrue, StringComparison.Ordinal);
        var visibilityWhileIndex = tabSlice.IndexOf(visibilityWhile, StringComparison.Ordinal);
        Assert.True(visibleFalseIndex >= 0 && visibleFalseIndex < visibilityWhileIndex,
            "The $createSessionVisible initializer must exist before the visibility loop.");
        Assert.True(visibleTrueIndex >= 0 &&
            tabSlice.IndexOf("Test-RectInside $createSessionBounds $createSessionViewportRect",
                StringComparison.Ordinal) < visibleTrueIndex,
            "The $createSessionVisible success assignment must follow the viewport rect check.");
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == visibleFalse));
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == visibleTrue));

        Assert.Contains("-not $createSessionState.IsOffscreen -and", tabSlice,
            StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $createSessionBounds $createSessionViewportRect",
            tabSlice, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert-VisibleBounds $createSession $window.Current.BoundingRectangle",
            tabSlice, StringComparison.Ordinal);
        Assert.Contains("$createSessionViewportRect = $createSessionViewport.Rect",
            tabSlice, StringComparison.Ordinal);

        var reachedThrow = tabSlice.IndexOf(
            "throw \"Tab reachability failed: FirstRunSessionAction",
            StringComparison.Ordinal);
        var reachedGate = tabSlice.IndexOf(
            "if (-not $createSessionReached) {",
            StringComparison.Ordinal);
        Assert.True(reachedGate >= 0 && reachedThrow > reachedGate,
            "Missing Create session reachability gate.");
        Assert.True(
            tabSlice.Substring(reachedGate).StartsWith(
                "if (-not $createSessionReached) {\nthrow \"Tab reachability failed: FirstRunSessionAction",
                StringComparison.Ordinal),
            "The reachability throw must immediately follow the reachability gate.");

        var visibleThrow = tabSlice.IndexOf(
            "throw \"Create session after Tab reachability must have positive, on-screen bounds",
            StringComparison.Ordinal);
        var visibleGate = tabSlice.IndexOf(
            "if (-not $createSessionVisible) {",
            StringComparison.Ordinal);
        Assert.True(visibleGate >= 0 && visibleThrow > visibleGate,
            "Missing Create session visibility gate.");
        Assert.True(
            tabSlice.Substring(visibleGate).StartsWith(
                "if (-not $createSessionVisible) {\nthrow \"Create session after Tab reachability must have positive, on-screen bounds",
                StringComparison.Ordinal),
            "The visibility throw must immediately follow the visibility gate.");
        Assert.True(reachedThrow < visibleGate && visibleThrow < tabSlice.Length &&
            tabSlice.LastIndexOf(
                "Write-Host \"PASS: Tab from the first-run card's first control focused Create session and made it fully visible inside the card viewport at 900x640.\"",
                StringComparison.Ordinal) > visibleThrow,
            "The PASS line must follow both Tab reachability throws.");

        Assert.Contains(
            "Write-Host \"MEASURED: first-run Tab path=",
            postPassSlice,
            StringComparison.Ordinal);
        Assert.Contains(
            "MEASURED: first-run card VerticallyScrollable=",
            postPassSlice,
            StringComparison.Ordinal);
        Assert.Contains(
            "Save-DetailsScreenshot 'containers-first-run-create-session-focused'",
            postPassSlice,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeAgentSandboxesPinsStrictEmptyStateFoldCheck()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var screenshot = script.IndexOf(
            "Save-DetailsScreenshot \"agentsandboxes-mcp-unavailable-$mcpTheme\"",
            StringComparison.Ordinal);
        Assert.True(screenshot >= 0, "Missing minimum-size Agent Sandboxes screenshot.");
        var titleCheck = script.IndexOf("$emptyTitle = By-Id 'AgentSandboxesEmptyStateTitle'",
            screenshot, StringComparison.Ordinal);
        Assert.True(titleCheck > screenshot, "Missing strict Agent Sandboxes title lookup.");
        var boundsCheck = script.IndexOf(
            "Assert-VisibleBounds $emptyTitle $window.Current.BoundingRectangle",
            titleCheck, StringComparison.Ordinal);

        Assert.True(boundsCheck > titleCheck, "Missing Agent Sandboxes title bounds assertion.");
        var foldGate = script[screenshot..boundsCheck];
        Assert.Contains("throw \"The $mcpTheme Agent Sandboxes empty-state title is below the fold at 900x640.\"",
            foldGate, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-InViewport", foldGate, StringComparison.Ordinal);

        var lines = foldGate.Split('\n').Select(line => line.Trim()).ToArray();
        var strictGate = Array.FindIndex(lines,
            line => line == "if (-not $emptyTitle -or $emptyTitle.Current.IsOffscreen) {");
        var foldThrow = Array.FindIndex(lines,
            line => line.Contains("throw \"The $mcpTheme Agent Sandboxes empty-state title is below the fold",
                StringComparison.Ordinal));
        Assert.True(strictGate >= 0 && foldThrow == strictGate + 1,
            "The strict empty-title offscreen gate must immediately precede the fold throw.");
    }

    [Theory]
    [InlineData("ContainersClearFilters", "ContainerFilter", "no-container-matches-this")]
    [InlineData("ImagesClearFilters", "ImagesSearch", "no-image-matches-this")]
    [InlineData("VolumesClearFilters", "VolumesSearch", "no-volume-matches-this")]
    [InlineData("NetworksClearFilters", "NetworksSearch", "no-network-matches-this")]
    public void NativeSmokeExercisesClearFiltersAndRestoresFilterFocus(
        string actionId, string filterId, string query)
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains($"Invoke-Button '{actionId}'", script, StringComparison.Ordinal);
        Assert.Contains($"Assert-FocusWithin '{filterId}'", script, StringComparison.Ordinal);
        Assert.Contains(query, script, StringComparison.Ordinal);
        if (actionId == "NetworksClearFilters")
        {
            var clearFilters = script.IndexOf("Invoke-Button 'NetworksClearFilters'",
                StringComparison.Ordinal);
            var focus = script.IndexOf(
                "Assert-FocusWithin 'NetworksSearch' 'focus returned to the Networks filter after Clear filters'",
                clearFilters, StringComparison.Ordinal);
            var detachedTrace = script.IndexOf(
                "Assert-Calls 0 $detachedNetworkTrace", focus, StringComparison.Ordinal);
            Assert.True(focus > clearFilters && detachedTrace > focus,
                "the detached Networks clear-filters check must restore focus before using the detached trace");
        }
    }

    [Fact]
    public void NativeSmokeFilterLookupsResolveLocalizedAccessibleNames()
    {
        var script = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var hardCodedNames = Regex.Matches(
                script,
                @"Get-FilterEdit\s+'[^'\r\n]+'\s+(['""])(?<Name>[^\r\n]+?)\1",
                RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToArray();

        Assert.True(hardCodedNames.Length == 0,
            $"Get-FilterEdit calls must resolve product UI names: " +
            string.Join(", ", hardCodedNames.Select(match => match.Groups["Name"].Value)));
    }

    [Theory]
    [InlineData("saved")]
    [InlineData("unavailable")]
    [InlineData(null)]
    [InlineData("invalid")]
    public void TryGetCrashPreviewSelectsTheRequestedFixture(string? scenario)
    {
        var args = scenario is null
            ? Array.Empty<string>()
            : new[] { NativeSmokeRuntime.CrashPreviewArgument + scenario };
        var baseDirectory = Path.Combine(Path.GetTempPath(), "PodWinSmoke");

        if (scenario == "invalid")
        {
            Assert.Throws<ArgumentException>(
                () => NativeSmokeRuntime.TryGetCrashPreview(args, baseDirectory, out _));
            return;
        }

        var found = NativeSmokeRuntime.TryGetCrashPreview(args, baseDirectory, out var directory);
        Assert.Equal(scenario is not null, found);
        Assert.Equal(scenario == "saved"
            ? Path.Combine(baseDirectory, "NativeSmokeCrashPreview")
            : null, directory);
    }

    [Fact]
    public async Task MissingEvidenceDirectoryFailsBeforeLaunchingPodWin()
    {
        var harness = Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var executable = Path.Combine(AppContext.BaseDirectory, $"does-not-exist-{Guid.NewGuid():N}.exe");
        var evidenceDirectory = Path.Combine(
            AppContext.BaseDirectory, $"missing-evidence-{Guid.NewGuid():N}");
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", harness,
                     "-Executable", executable, "-EvidenceDirectory", evidenceDirectory
                 })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var standardOutput = await output;
        var standardError = await error;
        var combinedOutput = standardOutput + standardError;

        Assert.NotEqual(0, process.ExitCode);
        Assert.Contains(
            $"-EvidenceDirectory '{evidenceDirectory}' does not exist; create it before running the harness.",
            combinedOutput,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Started PodWin PID", combinedOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("SmokeScriptLine=", combinedOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void CrashPreviewHarnessUsesTaskDialogNamesAndSafeDismissal()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length >= 3, "Test-Startup.ps1 is empty.");
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var body = FunctionBody(File.ReadAllText(path).ReplaceLineEndings("\n"),
            "function Assert-CrashPreview {");
        Assert.Contains("[System.Windows.Automation.AutomationElement]::NameProperty",
            body, StringComparison.Ordinal);
        Assert.Contains("& $buttonByName 'Open diagnostics folder'", body, StringComparison.Ordinal);
        Assert.Contains("& $buttonByName 'Close'", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AutomationIdProperty", body, StringComparison.Ordinal);
        Assert.Contains("$close.TryGetCurrentPattern", body, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", body,
            StringComparison.Ordinal);
        Assert.Contains("0x0466, [IntPtr] 8", body, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x1B)", body, StringComparison.Ordinal);
        Assert.Contains("Send-Chord @([uint16] 0x11) ([uint16] 0x43)", body, StringComparison.Ordinal);
        Assert.Contains("DwmGetWindowAttribute", body, StringComparison.Ordinal);
        Assert.Contains("$close.Current.AutomationId -ceq '8'", body, StringComparison.Ordinal);
        Assert.Contains("$close.Current.AutomationId -clike 'CommandButton_*'", body, StringComparison.Ordinal);
        Assert.Contains("MeanLuminance", body, StringComparison.Ordinal);
        Assert.Contains("$mean -gt 0.25", body, StringComparison.Ordinal);
        Assert.Contains("TextContrast", body, StringComparison.Ordinal);
        Assert.Contains("$contrastRatio -lt 4.5", body, StringComparison.Ordinal);
        Assert.Contains("($highContrast.Flags -band 1) -ne 0", body, StringComparison.Ordinal);
        Assert.Contains("HKCU:\\Control Panel\\Accessibility\\HighContrast", body,
            StringComparison.Ordinal);
        Assert.Contains("TaskDialog High Contrast fallback", body, StringComparison.Ordinal);
        Assert.Contains("0x534B0008", body, StringComparison.Ordinal);
        Assert.Contains("GetFocusedWindow($process.MainWindowHandle)", body,
            StringComparison.Ordinal);
        Assert.Contains("MeasureText", body, StringComparison.Ordinal);
        Assert.Contains("$buttonWidthPixels -lt $measuredTextWidth + 8", body,
            StringComparison.Ordinal);
        Assert.Contains("The Dark crash preview did not use the owner-drawn dark path.",
            body, StringComparison.Ordinal);
        Assert.Contains("$CrashPreviewAppearance -eq 'Dark'", body, StringComparison.Ordinal);
        Assert.Contains("$_.Current.AutomationId -in @('100', '8')", body, StringComparison.Ordinal);
        Assert.Contains("DWMWA", body.Replace("20, [ref] $immersiveDark", "DWMWA"),
            StringComparison.Ordinal);
        Assert.DoesNotContain("GetDlgItem", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Choose OK to open", body, StringComparison.Ordinal);
        Assert.Contains("StartupCrash", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiscoveryThenInventoryThenFailureUsesProductionParserWithoutProcesses()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var environment = await client.DiscoverAsync(CancellationToken.None);
        Assert.True(environment.MeetsBaseline);
        var session = Assert.Single(environment.Sessions);
        Assert.Equal(new RuntimeSession(69, "UI smoke"), session);
        Assert.Equal(0, fake.InventoryReads);
        var inventory = await client.ReadInventoryAsync(session, CancellationToken.None);
        Assert.Equal("smoke-web", Assert.Single(inventory.Containers).Name);
        Assert.Equal(NativeSmokeRuntime.SmokeImageId, Assert.Single(inventory.Images).Id);
        Assert.Equal(2, fake.InventoryReads);
        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => client.ReadInventoryAsync(session, CancellationToken.None));
        Assert.Equal(5, failure.ExitCode);
        Assert.Equal(3, fake.InventoryReads);
        (string Title, string Message)? notice = null;
        await OperationErrorBoundary.RunAsync(() => Task.FromException(failure),
            error => notice = OperationErrorBoundary.OperationFailureNotice(error, LocalizationTests.English));
        Assert.NotNull(notice);
        Assert.Equal("Operation failed", notice.Value.Title);
        Assert.Equal("WSLc reported a failure. Its outcome is unknown. Refresh the exact session before deciding whether to retry.",
            notice.Value.Message);
        var harness = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        Assert.Contains("Wait-ForUi { Visible-Name 'Operation failed' } 'visible failure notice'", harness);
        Assert.Contains("Assert-VisibleBounds (By-Name 'Operation failed')", harness);
    }

    [Fact]
    public async Task FixedVolumeListAndInspectUseTheProductionParsersWithoutInventoryReads()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var environment = await client.DiscoverAsync(default);
        var session = Assert.Single(environment.Sessions);

        var summary = Assert.Single(await client.ReadVolumesAsync(session, default));
        var inspect = await client.InspectVolumeAsync(session, summary.Name, default);

        Assert.Equal(NativeSmokeRuntime.SmokeVolumeName, summary.Name);
        Assert.Equal("4 GB", summary.Size);
        Assert.Equal(summary.Name, inspect.Name);
        Assert.Equal("synthetic-volume-option-secret", inspect.Options!["device"]);
        Assert.Equal("synthetic-volume-label-secret", inspect.Labels!["token"]);
        Assert.Equal("synthetic-volume-status-secret", inspect.Status!["owner"]);
        Assert.Equal(0, fake.InventoryReads);
        Assert.Equal("info,volumes,volume-inspect", fake.Trace);
    }

    [Fact]
    public async Task VolumesScenarioAllowsTheReconnectInventoryAfterTheDefaultThirdReadStillFails()
    {
        var defaultFake = NativeSmokeRuntime.FromArguments([]);
        var defaultClient = new WslcClient(defaultFake);
        var defaultSession = Assert.Single((await defaultClient.DiscoverAsync(default)).Sessions);
        await defaultClient.ReadInventoryAsync(defaultSession, default);
        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => defaultClient.ReadInventoryAsync(defaultSession, default));
        Assert.Equal(5, failure.ExitCode);
        Assert.Equal(3, defaultFake.InventoryReads);
        Assert.EndsWith("containers-fail", defaultFake.Trace, StringComparison.Ordinal);

        var volumesFake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var volumesClient = new WslcClient(volumesFake);
        var model = new MainViewModel(
            volumesClient, NullLogger<MainViewModel>.Instance, LocalizationTests.English, volumesFake);
        await model.DiscoverCommand.ExecuteAsync(null);
        var volumesSession = Assert.Single(model.Environment!.Sessions);
        var connection = new ConnectionService(volumesClient, new ScriptedDialogs(true, true), volumesFake);
        Assert.NotNull(await connection.ConnectAsync(volumesSession, default));
        connection.Disconnect();
        Assert.NotNull(await connection.ConnectAsync(volumesSession, default));

        Assert.Equal(4, volumesFake.InventoryReads);
        Assert.Equal(
            "gate:Discover,info,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images",
            volumesFake.Trace);
    }

    [Fact]
    public void VolumeDetailsCloseUsesADedicatedCompletedDialogToken()
    {
        var fake = new NativeSmokeRuntime();

        fake.RecordVolumeDetailsClosed();

        Assert.Equal("volume-details:closed", fake.Trace);
    }

    [Fact]
    public void VolumeMountpointCopyUsesOnlyTheFixtureSink()
    {
        var fake = new NativeSmokeRuntime();

        fake.CopyInspectText("/synthetic/volumes/smoke-volume");

        Assert.Equal("copy:volume-mountpoint", fake.Trace);
        var before = fake.Trace;
        Assert.Throws<InvalidOperationException>(() => fake.CopyInspectText("/sensitive/other"));
        Assert.Equal(before, fake.Trace);
    }

    [Fact]
    public void VolumeHarnessPinsClearAndReconnectStateBeforeAnotherRefresh()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        source = source.ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");
        var reveal = journey.IndexOf("Invoke-Button 'VolumeDetailsReveal'", StringComparison.Ordinal);
        var firstClose = journey.IndexOf(
            "Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'",
            reveal, StringComparison.Ordinal);
        var firstClosed = journey.IndexOf(
            "$inspectTrace += ',volume-details:closed'", firstClose, StringComparison.Ordinal);
        var firstCalls = journey.IndexOf("Assert-Calls 3 $inspectTrace", firstClosed, StringComparison.Ordinal);
        var reopen = journey.IndexOf("reopened volume details", StringComparison.Ordinal);
        var secondClose = journey.IndexOf(
            "Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'",
            reopen, StringComparison.Ordinal);
        var secondClosed = journey.IndexOf(
            "$reopenedInspectTrace += ',volume-details:closed'", secondClose, StringComparison.Ordinal);
        var secondCalls = journey.IndexOf(
            "Assert-Calls 3 $reopenedInspectTrace", secondClosed, StringComparison.Ordinal);
        var rowOpen = journey.IndexOf(
            "Invoke-Button 'VolumesRowDetails_' -Prefix", secondCalls, StringComparison.Ordinal);
        var rowClose = journey.IndexOf(
            "Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix",
            rowOpen, StringComparison.Ordinal);
        var rowClosed = journey.IndexOf(
            "$rowInspectTrace += ',volume-details:closed'", rowClose, StringComparison.Ordinal);
        var rowCalls = journey.IndexOf(
            "Assert-Calls 3 $rowInspectTrace", rowClosed, StringComparison.Ordinal);
        var disconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", StringComparison.Ordinal);
        var reconnect = journey.IndexOf("$reconnectedTrace", StringComparison.Ordinal);

        Assert.True(reveal >= 0 && firstClose > reveal && firstClosed > firstClose &&
            firstCalls > firstClosed && reopen > firstCalls && secondClose > reopen &&
            secondClosed > secondClose && secondCalls > secondClosed &&
            rowOpen > secondCalls && rowClose > rowOpen && rowClosed > rowClose &&
            rowCalls > rowClosed && disconnect > rowCalls && reconnect > disconnect,
            "each volume close token must be awaited before the journey continues");
        Assert.Equal(5, Regex.Count(journey, @"\bvolume-details:closed\b"));
        Assert.DoesNotContain("\n    $phase =", journey, StringComparison.Ordinal);
        Assert.Contains("$script:phase = 'reopened volume details remain redacted'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesEmptyTitleNotRead'", journey,
            StringComparison.Ordinal);
        Assert.Contains("VolumeDetailsOverviewValue_Mountpoint", journey, StringComparison.Ordinal);
        Assert.Contains("VolumeDetailsOverviewCopy_Mountpoint", journey, StringComparison.Ordinal);
        Assert.Contains("copy:volume-mountpoint", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumeDetailsValuesRevealedAccessibleName'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumeDetailsRevealed'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'VolumeDetailsOptions'", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'VolumesReadInventory'", journey, StringComparison.Ordinal);
        Assert.Contains("$inventory = Wait-ForUi {", journey, StringComparison.Ordinal);
        Assert.Contains("$currentList = By-Id 'VolumeInventory'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$currentRows = @(Get-ListItems $currentList)", journey,
            StringComparison.Ordinal);
        Assert.Contains(
            "$_.Exception -isnot [System.Management.Automation.RuntimeException]",
            journey, StringComparison.Ordinal);
        Assert.Contains("$focusedId -eq 'VolumeInventory'", journey, StringComparison.Ordinal);
        Assert.Contains("$focusedId -like 'VolumesRow_*'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesCount'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesSortSizeLargest.Content'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesSortSizeSmallest.Content'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$largestFirst", journey, StringComparison.Ordinal);
        Assert.Contains("$smallestFirst", journey, StringComparison.Ordinal);
        Assert.Contains("'smoke-volume-002'", journey, StringComparison.Ordinal);
        Assert.Contains("$captionEdgeDelta", journey, StringComparison.Ordinal);
        Assert.Contains("$captionHeightDip", journey, StringComparison.Ordinal);
        Assert.Contains("$singleLineMaxDip = 24 * $captionScale.Text", journey,
            StringComparison.Ordinal);
        Assert.Contains("volume caption window=", journey, StringComparison.Ordinal);
        Assert.Contains("$captionWindow.Width, $captionWindow.Height", journey,
            StringComparison.Ordinal);
        Assert.Contains("name sort restored after volume size checks", journey,
            StringComparison.Ordinal);
        Assert.Contains("the smoke volume row after restoring name sort",
            journey, StringComparison.Ordinal);
        Assert.Contains("foreach ($elementId in @($optionsId, $labelsId, $statusId))",
            journey, StringComparison.Ordinal);
        Assert.Contains("'VolumesInventoryStatus'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'VolumesDetails'", journey, StringComparison.Ordinal);
        Assert.Contains("in-use volume deletion guard", journey, StringComparison.Ordinal);
        Assert.Contains("dark volume delete confirmation", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesDeleteTitle'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'CloseButton'", journey, StringComparison.Ordinal);
        Assert.Contains("volume-delete-confirm-dark", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 3 $volumeTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-PinnedInventory 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory'",
            journey, StringComparison.Ordinal);
        var pinned = FunctionBody(source, "function Assert-PinnedInventory(");
        Assert.Contains("$midpoint = Wait-ForUi {", pinned, StringComparison.Ordinal);
        Assert.Contains("$currentList = By-Id $ListId", pinned, StringComparison.Ordinal);
        Assert.Contains("$currentRow = Get-ListItems $currentList", pinned,
            StringComparison.Ordinal);
        Assert.Contains(
            "$_.Exception -isnot [System.Management.Automation.RuntimeException]",
            pinned, StringComparison.Ordinal);
        Assert.Contains("VolumesRowDetails_' -Prefix", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'VolumesEmptyTitleNotConnected'", journey,
            StringComparison.Ordinal);
        Assert.Contains("-not (By-Id 'VolumesDetails')", journey, StringComparison.Ordinal);
        var reconnectBlock = journey[reconnect..];
        var noRows = reconnectBlock.IndexOf(
            "not (By-Id 'VolumeInventory')", StringComparison.Ordinal);
        var calls = reconnectBlock.IndexOf(
            "Assert-Calls 5 $reconnectedTrace", StringComparison.Ordinal);
        Assert.True(noRows >= 0 && calls > noRows);
        Assert.Contains(
            "if ($Volumes) { $startInfo.Arguments = '--native-smoke-volumes' }",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void HarnessH2cPinsDarkAlignmentAndPseudoLocaleLogsEvidence()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var volumes = FunctionBody(source, "function Assert-VolumesJourney {");
        Assert.Contains("H2cVolumesDarkLayoutFailed", volumes, StringComparison.Ordinal);
        Assert.Contains("volumes-inventory-dark", volumes, StringComparison.Ordinal);
        Assert.Contains(
            "try {\n        Set-DialogAppearance 'Dark'\n        (Wait-ForUi { By-Id 'NavigateVolumes' }",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Set-DialogAppearance $volumeOriginalAppearance\n    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring appearance').`",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Set-DialogAppearance $volumeOriginalAppearance\n    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring detail appearance').",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-PinnedInventory 'Volumes Dark' 'VolumeInventoryHeader' 'VolumeInventory'",
            volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-H2cVolumeDetailsLayout 'Dark'", volumes, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-H2cVolumeDetailsLayout $volumeOriginalAppearance",
            volumes, StringComparison.Ordinal);

        var volumeDetails = FunctionBody(
            source, "function Assert-H2cVolumeDetailsLayout(");
        Assert.Contains(
            "H2cVolumeDetails$($Theme)LayoutFailed", volumeDetails,
            StringComparison.Ordinal);
        Assert.Contains("VolumeDetailsInspectStatusValue_0", volumeDetails,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($title -and $title.Current.ItemStatus.Contains(\";Theme=$Theme;\")) { $title }",
            volumeDetails, StringComparison.Ordinal);
        Assert.Contains("\"$Theme theme for Volume details\"", volumeDetails,
            StringComparison.Ordinal);

        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains("H2cNetworksDarkMinimumLayoutFailed", owned,
            StringComparison.Ordinal);
        Assert.Contains("networks-inventory-minimum-dark", owned,
            StringComparison.Ordinal);
        Assert.Contains(
            "$ownedNetworkOriginalBounds = $window.Current.BoundingRectangle\n        Set-MinimumWindow\n        $networkList",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "$ownedNetworkAppearance = Get-Variable dialogAppearance -Scope Script -ErrorAction SilentlyContinue\n" +
            "    $ownedNetworkOriginalAppearance = if ($ownedNetworkAppearance -and $ownedNetworkAppearance.Value)",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "Set-DialogAppearance $ownedNetworkOriginalAppearance\n" +
            "    (Wait-ForUi { By-Id 'NavigateNetworks' } 'Networks navigation after Dark evidence').`",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "[Math]::Abs($bounds.Width - $ownedNetworkOriginalBounds.Width) -le 2 -and\n" +
            "                [Math]::Abs($bounds.Height - $ownedNetworkOriginalBounds.Height) -le 2",
            owned, StringComparison.Ordinal);
        Assert.True(
            Regex.Count(owned, @"Assert-NetworkColumnAlignment \$networkList") >= 3,
            "Networks alignment must run for Dark, 900x640, and restored Light.");

        var selectedHeader = FunctionBody(
            source, "function Assert-H2cSelectedContainerHeaderAlignment(");
        Assert.Contains("H2cMaximizeContainerHeaderFailed", selectedHeader,
            StringComparison.Ordinal);
        Assert.Contains(
            "H2cMinimumSizeContainerHeaderFailed", selectedHeader,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-InventoryHeaderColumnsAligned 'ContainerInventoryHeader' $list $row",
            selectedHeader, StringComparison.Ordinal);
        Assert.Contains(
            "$row = Wait-ForUi { Find-RowByText $list 'smoke-web' }",
            selectedHeader, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Name 'smoke-web'", selectedHeader,
            StringComparison.Ordinal);
        Assert.Contains(
            "$row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()",
            selectedHeader, StringComparison.Ordinal);
        var selection = selectedHeader.IndexOf(
            "$row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()",
            StringComparison.Ordinal);
        var reacquire = selectedHeader.IndexOf(
            "$row = Wait-ForUi {\n            Find-RowByText $list 'smoke-web'\n        } \"$Context selected container row after selection\"",
            StringComparison.Ordinal);
        Assert.True(selection >= 0 && reacquire > selection,
            "The selected row must be reacquired after selection and before header alignment.");
        Assert.Contains(
            "if ($Maximize) {\n        Assert-H2cSelectedContainerHeaderAlignment 'Maximize'\n    }",
            source, StringComparison.Ordinal);
        var minimum = FunctionBody(
            source, "function Assert-MinimumSizeContainerToolbar {");
        Assert.Contains(
            "Assert-H2cSelectedContainerHeaderAlignment 'MinimumSize'",
            minimum, StringComparison.Ordinal);

        var logs = FunctionBody(
            source, "function Assert-PseudoLocaleContainerDetails {");
        Assert.Contains("H2cPseudoLocaleLogsFailed", logs, StringComparison.Ordinal);
        Assert.Contains("container-logs-ploc", logs, StringComparison.Ordinal);
        Assert.Contains(
            "Select-DialogTab 'ContainerDetailsLogsTab'\n        $tabResources",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "ContainerDetailsLogsTab.AutomationProperties.Name",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "Get-ExpectedUiText (Get-ResourceValue $controlResources[$controlId])",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "if ($control.Current.Name -cne $expected) {\n" +
            "                throw \"$controlId name '$($control.Current.Name)' did not equal '$expected'.\"\n" +
            "            }",
            logs, StringComparison.Ordinal);
        Assert.Contains(
            "$options.GetCurrentPattern(\n" +
            "            [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()",
            logs, StringComparison.Ordinal);
        Assert.Contains("Assert-TextElementFits $textElement", logs,
            StringComparison.Ordinal);
        var logsScreenshot = logs.IndexOf(
            "Save-DetailsScreenshot 'container-logs-ploc'", StringComparison.Ordinal);
        var finalDispatch = logs.IndexOf("Assert-Calls 2 $trace", logsScreenshot,
            StringComparison.Ordinal);
        var close = logs.IndexOf("Invoke-Button 'CloseButton'", finalDispatch,
            StringComparison.Ordinal);
        Assert.True(logsScreenshot >= 0 && finalDispatch > logsScreenshot &&
            close > finalDispatch,
            "Logs must prove zero extra dispatch before closing Container details.");
    }

    [Fact]
    public async Task VolumesScenarioProvidesAMultirowScrollableFixtureThroughProductionParsing()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);

        var rows = await client.ReadVolumesAsync(session, default);

        Assert.Equal(40, rows.Count);
        Assert.Equal(NativeSmokeRuntime.SmokeVolumeName, rows[0].Name);
        Assert.Equal("8 GB", rows[0].Size);
        Assert.Equal("512 MB", rows[1].Size);
        Assert.Equal("N/A", rows[2].Size);
        Assert.All(rows.Skip(1), row => Assert.StartsWith(NativeSmokeRuntime.SmokeVolumeName + "-", row.Name));
        Assert.Equal("info,volumes", fake.Trace);
    }

    [Fact]
    public async Task VolumesScenarioProvidesUsageEvidenceAndRefusesNoSyntheticMutation()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.VolumesArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var context = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        var inventory = await client.ReadVolumeInventoryAsync(session, context, default);

        Assert.Equal(0, inventory.Items.Single(item =>
            item.Volume.Name == NativeSmokeRuntime.SmokeVolumeName).ReferencingContainerCount);
        Assert.Equal(1, inventory.Items.Single(item =>
            item.Volume.Name == NativeSmokeRuntime.SmokeInUseVolumeName).ReferencingContainerCount);
        Assert.Equal(0, fake.VolumeMutations);
        Assert.Equal("info,volumes,containers,inspect", fake.Trace);
    }

    [Theory]
    [InlineData(1920, 1080, 1.0)]
    [InlineData(3840, 2160, 2.0)]
    [InlineData(2560, 1440, 1.0)]
    public async Task MinimumDisplayPreflightAcceptsTheRequiredEffectiveArea(
        int width, int height, double scale)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-MinimumDisplay"],
            $$"""
            function Get-WindowMonitorRectangle($WindowHandle) {
                [pscustomobject]@{ Left = 0; Top = 0; Right = {{width}}; Bottom = {{height}} }
            }
            Assert-MinimumDisplay 'Default' {{scale.ToString(
                System.Globalization.CultureInfo.InvariantCulture)}} ([IntPtr]1)
            """);

        Assert.True(run.ExitCode == 0, $"Display preflight failed: {run.Output}\n{run.Error}");
        Assert.Contains(
            $"PASS: Default display preflight found {width / scale:F0}x{height / scale:F0} effective pixels",
            run.Output,
            StringComparison.Ordinal);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task MinimumDisplayPreflightFailsClearlyBelowTheEffectiveArea()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-MinimumDisplay"],
            """
            function Get-WindowMonitorRectangle($WindowHandle) {
                [pscustomobject]@{ Left = 0; Top = 0; Right = 2399; Bottom = 1350 }
            }
            $failed = $false
            try {
                Assert-MinimumDisplay 'LargeInventory' 1.25 ([IntPtr]1)
            }
            catch {
                $failed = $true
            }
            [pscustomobject]@{ Failed = $failed } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Display failure probe failed: {run.Output}\n{run.Error}");
        Assert.Contains("DisplayTooSmall; Scenario=LargeInventory; Required=1920x1080; Found=1919x1080",
            run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("PASS: LargeInventory display preflight", run.Output, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Failed").GetBoolean());
    }

    [Fact]
    public void ScaleAwarePageAndDialogScrollContractsUseViewportWaits()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        var waitVisible = FunctionBody(source, "function Wait-VisiblePageContent(");
        Assert.Contains("Scroll-ElementIntoView", waitVisible, StringComparison.Ordinal);
        Assert.Contains("Get-ViewportChain", waitVisible, StringComparison.Ordinal);
        Assert.Contains("$discoveryDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)",
            waitVisible, StringComparison.Ordinal);
        Assert.Contains("$sentinelDeadline = $discoveryDeadline", waitVisible, StringComparison.Ordinal);
        Assert.Contains("$cardDeadline = $discoveryDeadline", waitVisible, StringComparison.Ordinal);
        Assert.DoesNotContain("[Math]::Min($TimeoutSeconds", waitVisible, StringComparison.Ordinal);
        Assert.DoesNotContain("$window.Current.BoundingRectangle\n        if (Test-VisibleBounds", waitVisible,
            StringComparison.Ordinal);

        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x27)",
            source, StringComparison.Ordinal);
        Assert.DoesNotContain("Step=Down", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Down did not select the Getting started", source, StringComparison.Ordinal);

        var environmentTab = source.IndexOf(
            "if ($listId -eq 'ImageDetailsEnvironmentList')", StringComparison.Ordinal);
        var environmentTabEnd = source.IndexOf("} elseif ($listId -eq 'ImageDetailsLayerList')",
            environmentTab, StringComparison.Ordinal);
        Assert.True(environmentTab >= 0 && environmentTabEnd > environmentTab);
        var imageEnvironment = source[environmentTab..environmentTabEnd];
        Assert.Contains("Wait-InViewport", imageEnvironment, StringComparison.Ordinal);
        Assert.True(Regex.Count(imageEnvironment, @"-PreserveFocus") >= 2);

        var missingLayout = FunctionBody(source, "function Measure-PageLayout(");
        Assert.Contains("LayoutControlsMissing", missingLayout, StringComparison.Ordinal);
        Assert.Contains("Missing=$($missingLayoutIds -join ',')", missingLayout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PageReadinessRuntimeUsesScrollFallbackAndFullDiscoveryTimeout()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Wait-VisiblePageContent",
                "Measure-PageLayout",
                "Test-RectInside",
                "Assert-VisibleBounds",
                "Test-VisibleBounds"
            ],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 1
            $script:phase = 'runtime page readiness'
            function Assert-Running { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                return $Inner.IsEmpty -eq $false -and $Outer.IsEmpty -eq $false -and
                    $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                while ([DateTime]::UtcNow -lt $deadline) {
                    $result = & $Condition
                    if ($result) { return $result }
                    Start-Sleep -Milliseconds 10
                }
                throw "Timed out: $Description"
            }
            function Scroll-ElementIntoView($Element, [string] $Description) {
                $script:scrollCalls++
                if ($Element.Current.AutomationId -eq 'ContainersPageReady') {
                    return
                }
                $Element.Current.IsOffscreen = $false
                $Element.Current.BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            function Close-SessionFlyout { $script:closed = $true }
            function Open-SessionFlyout { $script:opened = $true }
            function Wait-ForStableHeight([scriptblock] $Frame, [string] $Description) {
                return 80
            }
            function Assert-VisibleBounds($Element, [System.Windows.Rect] $Viewport,
                [string] $Description) {
                if ($null -eq $Element -or $Element.Current.IsOffscreen) {
                    throw "$Description failed synthetic visible-bounds assertion."
                }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                while ([DateTime]::UtcNow -lt $deadline) {
                    $result = & $Condition
                    if ($result) { return $result }
                    Start-Sleep -Milliseconds 10
                }
                throw "Timed out: $Description"
            }
            function Assert-ControlReachability([string] $Destination, [string] $State) { }
            function Assert-SessionFlyoutFit([string] $Description) { }
            function Assert-PageDescriptionFit([string] $Destination, [switch] $Pseudo) { }
            function Find-VisibleSessionFlyoutElement([string] $Id) {
                Element 'SessionFlyout' $true 10 10 80 80
            }
            $window = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            $script:elements = @{}
            $script:scrollCalls = 0
            function By-Id([string] $Id) {
                if ($script:elements.ContainsKey($Id)) { return $script:elements[$Id] }
                $null
            }
            function Element([string] $Id, [bool] $Visible, [double] $Left, [double] $Top,
                [double] $Width, [double] $Height) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        AutomationId = $Id
                        IsOffscreen = (-not $Visible)
                        BoundingRectangle = [System.Windows.Rect]::new($Left, $Top, $Width, $Height)
                    }
                }
            }
            $script:elements['EnvironmentPageReady'] =
                Element 'EnvironmentPageReady' $false 110 10 80 20
            $script:elements['SnapshotText'] =
                Element 'SnapshotText' $true 10 80 80 10
            $script:elements['PageDescription'] =
                Element 'PageDescription' $true 0 0 100 10
            $script:elements['SessionStatusButton'] =
                Element 'SessionStatusButton' $true 10 90 80 10
            $script:elements['ShellActionNotices'] = $null
            $null = Measure-PageLayout 'Environment' 'EnvironmentPageReady'

            $script:elements.Remove('EnvironmentPageReady')
            $script:elements['SnapshotText'] =
                Element 'SnapshotText' $true 10 80 80 10
            $script:elements['PageDescription'] =
                Element 'PageDescription' $true 0 0 100 10
            $script:elements['SessionStatusButton'] =
                Element 'SessionStatusButton' $true 10 90 80 10
            $script:elements['FirstRunSetupCard'] =
                Element 'FirstRunSetupCard' $true 10 20 80 20
            $script:elements['ContainersPageReady'] =
                Element 'ContainersPageReady' $false 110 10 80 20
            $script:scrollCalls = 0
            $cardResult = Wait-VisiblePageContent 'Containers' 'ContainersPageReady' 'Containers card runtime probe'

            $script:elements['ContainersConnectSession'] =
                Element 'ContainersConnectSession' $true 10 20 80 20
            $connectRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Containers' 'ContainersPageReady' 'Containers connect guard probe'
            }
            catch {
                $connectRejected = $true
            }

            $script:elements.Remove('ContainersConnectSession')
            $script:elements['ContainerFilter'] =
                Element 'ContainerFilter' $true 10 20 80 20
            $toolbarRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Containers' 'ContainersPageReady' 'Containers toolbar guard probe'
            }
            catch {
                $toolbarRejected = $true
            }

            $script:elements.Remove('ContainerFilter')
            $script:elements.Remove('FirstRunSetupCard')
            $sentinelRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Environment' 'SentinelNeverVisible' 'Sentinel timeout probe'
            }
            catch {
                $sentinelRejected = $true
            }

            [pscustomobject]@{
                CardSource = $cardResult.Current.AutomationId
                CardScrollCalls = $script:scrollCalls
                ConnectRejected = $connectRejected
                ToolbarRejected = $toolbarRejected
                SentinelRejected = $sentinelRejected
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Page readiness runtime probe failed: {run.Output}\n{run.Error}");
        Assert.Contains("MEASURED:", run.Output, StringComparison.Ordinal);
        var jsonLine = run.Output.ReplaceLineEndings("\n").Split(
            '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
        using var document = JsonDocument.Parse(jsonLine);
        Assert.Equal("FirstRunSetupCard", document.RootElement.GetProperty("CardSource").GetString());
        Assert.True(document.RootElement.GetProperty("CardScrollCalls").GetInt32() > 0);
        Assert.True(document.RootElement.GetProperty("ConnectRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("ToolbarRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("SentinelRejected").GetBoolean());
        Assert.Contains("VisiblePageContentFailed", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FocusBorderSyntheticPixelsAreScaleAwareAndMutationSensitive()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains(
            "int ring = (int)System.Math.Ceiling((2.0 + 2.0) * rasterizationScale) + 1;",
            source,
            StringComparison.Ordinal);
        var environmentXaml = File.ReadAllText(RepoFile("src", "PodWin.App", "EnvironmentPage.xaml"));
        Assert.Contains("FocusVisualMargin=\"2\"", environmentXaml, StringComparison.Ordinal);
        Assert.Contains("FocusVisualPrimaryThickness=\"2\"", environmentXaml, StringComparison.Ordinal);
        Assert.Contains("FocusVisualSecondaryThickness=\"1\"", environmentXaml, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Initialize-DialogCapture"],
            """
            Initialize-DialogCapture
            $results = @{}
            foreach ($scale in @(1.5, 2.0)) {
                $baseline = [System.Drawing.Bitmap]::new(300, 80)
                $missing = [System.Drawing.Bitmap]::new(300, 80)
                $interiorBaseline = [System.Drawing.Bitmap]::new(300, 80)
                $interiorAfter = [System.Drawing.Bitmap]::new(300, 80)
                $g1 = [System.Drawing.Graphics]::FromImage($baseline)
                $g2 = [System.Drawing.Graphics]::FromImage($missing)
                $g3 = [System.Drawing.Graphics]::FromImage($interiorBaseline)
                $g4 = [System.Drawing.Graphics]::FromImage($interiorAfter)
                $g1.Clear([System.Drawing.Color]::White)
                $g2.Clear([System.Drawing.Color]::White)
                $g3.Clear([System.Drawing.Color]::White)
                $g4.Clear([System.Drawing.Color]::White)
                $g1.Dispose(); $g2.Dispose(); $g3.Dispose(); $g4.Dispose()
                $missingChanged = [PodWinSmoke.Capture]::CompareBorderPixelDifference(
                    $baseline, $missing, 10, 10, 290, 70, $scale)
                $g4 = [System.Drawing.Graphics]::FromImage($interiorAfter)
                $g4.FillRectangle([System.Drawing.Brushes]::Red, 140, 35, 3, 3)
                $g4.Dispose()
                $interiorChanged = [PodWinSmoke.Capture]::CompareBorderPixelDifference(
                    $interiorBaseline, $interiorAfter, 10, 10, 290, 70, $scale)

                $focused = [System.Drawing.Bitmap]::new(300, 80)
                $gf = [System.Drawing.Graphics]::FromImage($focused)
                $gf.Clear([System.Drawing.Color]::White)
                $inset = [int][Math]::Ceiling(2.0 * $scale)
                $thickness = [int][Math]::Ceiling(2.0 * $scale)
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 10 + $inset, 10 + $inset, 280 - (2 * $inset), $thickness)
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 10 + $inset, 70 - $inset - $thickness, 280 - (2 * $inset), $thickness)
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 10 + $inset, 10 + $inset, $thickness, 60 - (2 * $inset))
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 290 - $inset - $thickness, 10 + $inset, $thickness, 60 - (2 * $inset))
                $gf.Dispose()
                $relevantChanged = [PodWinSmoke.Capture]::CompareBorderPixelDifference(
                    $baseline, $focused, 10, 10, 290, 70, $scale)

                $oldFixedRing = [int]4
                $oldChanged = 0
                for ($y = 10; $y -lt 70; $y++) {
                    for ($x = 10; $x -lt 290; $x++) {
                        $border = $y - 10 -lt $oldFixedRing -or 70 - $y -le $oldFixedRing -or $x - 10 -lt $oldFixedRing -or 290 - $x -le $oldFixedRing
                        if ($border -and $baseline.GetPixel($x, $y).ToArgb() -ne $focused.GetPixel($x, $y).ToArgb()) { $oldChanged++ }
                    }
                }
                $results["$scale"] = [pscustomobject]@{
                    MissingFocus = $missingChanged
                    InteriorOnly = $interiorChanged
                    RelevantBorder = $relevantChanged
                    OldFixedRingChanged = $oldChanged
                    OldFixedRingSize = $oldFixedRing
                }
                $baseline.Dispose()
                $missing.Dispose()
                $interiorBaseline.Dispose()
                $interiorAfter.Dispose()
                $focused.Dispose()
            }
            $results | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Focus border synthetic probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        foreach (var scale in new[] { "1.5", "2" })
        {
            Assert.True(document.RootElement.TryGetProperty(scale, out var result),
                $"Missing synthetic result for scale {scale}");
            Assert.True(result.GetProperty("RelevantBorder").GetInt32() > 0);
            Assert.Equal(0, result.GetProperty("MissingFocus").GetInt32());
            Assert.Equal(0, result.GetProperty("InteriorOnly").GetInt32());
            Assert.True(result.GetProperty("RelevantBorder").GetInt32() >= 20,
                $"Scale {scale} should detect at least 20 changed focus-ring pixels.");
            Assert.Equal(4, result.GetProperty("OldFixedRingSize").GetInt32());
            if (scale == "2")
            {
                Assert.NotEqual(
                    result.GetProperty("OldFixedRingSize").GetInt32(),
                    (int)Math.Ceiling((2.0 + 2.0) * 2.0) + 1);
                Assert.True(result.GetProperty("OldFixedRingChanged").GetInt32() < 20,
                    "The old fixed 4-pixel ring must miss the scale-2 actual focus stroke.");
            }
        }
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task EnvironmentContentWaitsInsideThePageScrollViewport()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
        ["Assert-EnvironmentContent"],
        """
        $script:seen = [System.Collections.Generic.List[string]]::new()
        function By-Name([string] $Name) { $Name }
        function Wait-InViewport([scriptblock] $Find, [string] $Description) {
            $script:seen.Add((& $Find))
        }
        function Wait-ForUi { throw 'Environment content must use Wait-InViewport.' }

        Assert-EnvironmentContent
        $script:seen.ToArray() | ConvertTo-Json -Compress
        """);

        Assert.True(run.ExitCode == 0, $"Environment viewport probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
        [
            "Inventory connection",
            "External WSLc sessions",
            "Session manager version",
            "WSL version",
            "Not reported",
            "WSLc version",
            "3.0.4"
        ],
        document.RootElement.EnumerateArray().Select(element => element.GetString()));
        Assert.Equal("", run.Error);
    }

    [Fact]
    public void EnvironmentHarnessCoversDiscoverAndPerSessionConsentCancellation()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var actions = FunctionBody(source, "function Assert-EnvironmentActions {");

        Assert.Contains("EnvironmentCapability_DiscoveryInventory", actions);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x09)", actions);
        Assert.Contains("BorderPixelDifference", actions);
        Assert.Contains("30 Tab press", actions);
        Assert.Contains("visible focus border", actions);
        Assert.Contains("By-Id 'EnvironmentDiscoverButton'", actions);
        Assert.Contains("By-Id 'EnvironmentSessionConnect_69'", actions);
        Assert.Contains("Visible-Name 'Connect to UI smoke?'", actions);
        Assert.Contains("Assert-Calls 0 $startupTrace", actions);
        Assert.Contains("Invoke-Button 'CloseButton'", actions);
        Assert.Contains(
            "if (-not (Visible-Name 'Connect to UI smoke?') -and -not (By-Id 'CloseButton')) { $true }",
            actions);
        Assert.Contains(
            "if ($destination -eq 'Environment' -and -not $MinimumSize) {\n                Assert-EnvironmentActions\n            }",
            source);
    }

    [Fact]
    public void OwnedSessionHarnessPinsConnectedEnvironmentDiscoveryState()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");

        Assert.Contains("$connectedDiscover.Current.Name -cne 'Retry discovery'", owned);
        Assert.Contains("$connectedDiscover.Current.IsEnabled", owned);
        Assert.Contains("$connectedDiscover.Current.HelpText", owned);
        Assert.Contains("Find-PodWinToolTip 'Disconnect before re-running discovery'", owned);
        Assert.Contains("$disconnectedDiscover.Current.IsEnabled", owned);
        Assert.Contains("$connectedDiscoverBounds.X - $disconnectedDiscoverBounds.X", owned);
        Assert.Contains("Assert-Calls 0 $ownedConnectTrace", owned);
    }

    [Fact]
    public void ContainerCountWaitsOutsideTheBoundedControlsViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        Assert.Contains(
            "Wait-ContainerCaption '1 of 1 container' 'successful one-container count'",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "Wait-ContainerCaption '1 of 1 container' 'stale retained count' -LastKnown",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-InViewport { Wait-ContainerCaption",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-ForUi { Visible-Name '1 of 1 container' }",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolbarHeaderBandGuardScalesTextWithoutAllowingThe100PercentRegression()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
        ["Assert-ToolbarControlHeight"],
        """
        function Element([double] $Height) {
            [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Height = $Height }
                }
            }
        }

        $text200Height = Assert-ToolbarControlHeight 'ContainerSort' (Element 80) 1 2
        $headerReturned = $false
        $failure = ''
        try {
            Assert-ToolbarControlHeight 'ContainerSort' (Element 49) 1 1 | Out-Null
        }
        catch {
            $headerReturned = $true
            $failure = $_.Exception.Message
        }
        [pscustomobject]@{
            Text200Height = $text200Height
            HeaderReturned = $headerReturned
            Failure = $failure
        } | ConvertTo-Json -Compress
        """);

        Assert.True(run.ExitCode == 0, $"Toolbar height guard probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(80, document.RootElement.GetProperty("Text200Height").GetDouble());
        Assert.True(document.RootElement.GetProperty("HeaderReturned").GetBoolean());
        Assert.Contains(
        "the header band must not return (limit 48)",
        document.RootElement.GetProperty("Failure").GetString(),
        StringComparison.Ordinal);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public void DefaultToolbarKeepsTheSingleRowGateAt100PercentOnly()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        Assert.Contains("$toolbarScale.Text -le 1 -and $toolbarSpread -gt 4", source,
            StringComparison.Ordinal);
        Assert.Contains(
            "$expectedSelectionArrangement = if ($toolbarScale.Text -le 1) { 'Wide' } else { $null }\n" +
            "    $null = & $assertSelectionBesideList $expectedSelectionArrangement",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$assertSelectionBesideList $null", source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerSelectionSmokeUsesInspectorMarkersInsteadOfSingleSelectionCount()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.DoesNotContain("'1 selected'", source, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("(By-Id 'ContainerInspectorName') -and", journey,
            StringComparison.Ordinal);
        Assert.Contains("-not (By-Id 'ContainerInspectorName')", journey,
            StringComparison.Ordinal);
        var selectionLayout = Regex.Match(source,
            @"(?ms)^\$assertSelectionBesideList = \{.*?^\}");
        Assert.True(selectionLayout.Success);
        Assert.Contains("$candidatePane = By-Id 'ContainerInspectorName'",
            selectionLayout.Value, StringComparison.Ordinal);
        Assert.Contains("ContainerSelectionCount must stay absent for a single selection",
            selectionLayout.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("'ContainerSelectionCount', 'ContainerClearSelection'",
            selectionLayout.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerRowHeightGuardScalesTextWithoutAllowing100PercentRegression()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerRowHeight"],
            """
            function Row([double] $Height) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        BoundingRectangle = [pscustomobject]@{ Height = $Height }
                    }
                }
            }

            $text200Height = Assert-ContainerRowHeight (Row 112) 1 2 'Selected' 'Dark'
            $regression = $false
            try {
                Assert-ContainerRowHeight (Row 81) 1 1 'Selected' 'Dark' | Out-Null
            }
            catch {
                $regression = $true
            }
            [pscustomobject]@{
                Text200Height = $text200Height
                RejectedAt100 = $regression
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row height probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(112, document.RootElement.GetProperty("Text200Height").GetDouble());
        Assert.True(document.RootElement.GetProperty("RejectedAt100").GetBoolean());
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task TextFitDecisionFailsClosedForInvalidAndOverflowingRanges()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains("TextFitFailed; ElementLeft={0:0.000000}", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RawRange={2}", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByUnit", source, StringComparison.Ordinal);
        Assert.Contains("TrimmedLineText", source, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-TextFitDecision", "Test-TextLineFitDecision"],
            """
            [pscustomobject]@{
                GenuineOverflow = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1514 1098 0 0 1
                TrimmedRangeHypothesis = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 1 1 1
                OnePixelRoundingPass = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1506 1098 1148 1032 1506 1098 0 0 1
                BeyondOnePixelRoundingFail = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1506.1 1098 1148 1032 1506.1 1098 0 0 1
                AllZero = Test-TextFitDecision 0 0 0 0 0 0 0 0 0 0 0 0 0
                MissingRange = Test-TextFitDecision
                EmptyElement = Test-TextFitDecision 100 100 100 100 101 101 150 130 101 101 150 130 0
                ZeroWidthRaw = Test-TextFitDecision 100 100 200 200 150 100 150 130 150 100 150 130 0
                ZeroWidthTrimmed = Test-TextFitDecision 100 100 200 200 101 101 150 130 150 101 150 130 0
                TrimmedOutsideOwnRawLine = Test-TextFitDecision 0 0 100 30 0 10 200 20 0 0 50 10 0 0 8
                TrimmedPairedWithinOwnRawLine = Test-TextFitDecision 0 0 100 30 0 10 90 20 0 10 70 20 0 0 8
                TrimmedOnePixelPairingPass = Test-TextFitDecision 0 0 100 30 0 10 90 20 -1 9 91 21 0 0 8
                ElementNaN = Test-TextFitDecision ([double]::NaN) 100 200 200 101 101 150 130 101 101 150 130 0
                ElementInfinity = Test-TextFitDecision 100 100 ([double]::PositiveInfinity) 200 101 101 150 130 101 101 150 130 0
                RawNaN = Test-TextFitDecision 100 100 200 200 ([double]::NaN) 101 150 130 101 101 150 130 0
                RawInfinity = Test-TextFitDecision 100 100 200 200 101 101 ([double]::PositiveInfinity) 130 101 101 150 130 0
                TrimmedNaN = Test-TextFitDecision 100 100 200 200 101 101 150 130 ([double]::NaN) 101 150 130 0
                TrimmedInfinity = Test-TextFitDecision 100 100 200 200 101 101 150 130 101 101 ([double]::PositiveInfinity) 130 0
                ToleranceNaN = Test-TextFitDecision 100 100 200 200 101 101 150 130 101 101 150 130 0 0 ([double]::NaN)
                ToleranceInfinity = Test-TextFitDecision 100 100 200 200 101 101 150 130 101 101 150 130 0 0 ([double]::PositiveInfinity)
                TrimmedWhitespaceStillOverflows = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1514 1098 9 9
                MismatchedMoveUsesRawAndFails = Test-TextFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 9 1
                LineWhitespaceAccepted = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 'warning  ' 'warning' 2 1
                LineWhitespaceRawOverflow = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 'warning  ' 'warning' 1 1
                LineWhitespaceMismatchRawFits = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1504 1098 1148 1032 1505 1098 'warning  ' 'warning' 1 1
                LineGenuineGlyphRemoved = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1514 1098 1148 1032 1505 1098 'warningX' 'warning' 1 1
                LineNoWhitespaceAccepted = Test-TextLineFitDecision 1148 702 1505 1229 1148 1032 1504 1098 1148 1032 1504 1098 'warning' 'warning' 0 1
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Text fit decision failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("GenuineOverflow").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedRangeHypothesis").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OnePixelRoundingPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("BeyondOnePixelRoundingFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("AllZero").GetBoolean());
        Assert.False(document.RootElement.GetProperty("MissingRange").GetBoolean());
        Assert.False(document.RootElement.GetProperty("EmptyElement").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ZeroWidthRaw").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ZeroWidthTrimmed").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedOutsideOwnRawLine").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedPairedWithinOwnRawLine").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedOnePixelPairingPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ElementNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ElementInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("RawNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("RawInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ToleranceNaN").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ToleranceInfinity").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TrimmedWhitespaceStillOverflows").GetBoolean());
        Assert.False(document.RootElement.GetProperty("MismatchedMoveUsesRawAndFails").GetBoolean());
        Assert.True(document.RootElement.GetProperty("LineWhitespaceAccepted").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineWhitespaceRawOverflow").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineWhitespaceMismatchRawFits").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineGenuineGlyphRemoved").GetBoolean());
        Assert.True(document.RootElement.GetProperty("LineNoWhitespaceAccepted").GetBoolean());
    }

    [Fact]
    public async Task TextElementCallerReproducesShortMoveCounterexampleAndFailsClosed()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains("ExpandToEnclosingUnit", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByUnit", source, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.Text.TextUnit]::Line", source, StringComparison.Ordinal);
        Assert.DoesNotContain("$lineRange.Collapse(", source, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-TextFitDecision", "Test-TextLineFitDecision", "Assert-TextElementFits"],
            """
            function New-FakeRect([double]$L,[double]$T,[double]$R,[double]$B) {
                [pscustomobject]@{Left=$L;Top=$T;Right=$R;Bottom=$B;Width=$R-$L;Height=$B-$T;IsEmpty=$false}
            }
            function New-FakeRange([string[]]$Texts,[object[]]$Raw,[object[]]$Trimmed,[int[]]$Moves,[int[]]$Endpoints,[string]$Full,[int]$LineIndex=-1,[bool]$TrimmedState=$false,[bool]$Degenerate=$false,[object[]]$LineRaw=$null) {
                $text=if($LineIndex -ge 0 -and $LineIndex -lt $Texts.Count){$Texts[$LineIndex]}elseif($Degenerate){''}else{$Full}
                $range=[pscustomobject]@{Texts=$Texts;RawRects=$Raw;TrimmedRects=$Trimmed;MoveResults=$Moves;EndpointResults=$Endpoints;LineIndex=$LineIndex;Trimmed=$TrimmedState;FullText=$Full;Text=$text;LineRawRects=$LineRaw}
                $range|Add-Member ScriptMethod Clone {
                    New-FakeRange -Texts $this.Texts -Raw $this.RawRects -Trimmed $this.TrimmedRects -Moves $this.MoveResults -Endpoints $this.EndpointResults -Full $this.FullText -LineIndex $this.LineIndex -TrimmedState $this.Trimmed -Degenerate ($this.Text -eq '' -and $this.LineIndex -lt 0) -LineRaw $this.LineRawRects
                }
                $range|Add-Member ScriptMethod MoveEndpointByRange { param($Endpoint,$Range,$TargetEndpoint) }
                $range|Add-Member ScriptMethod ExpandToEnclosingUnit {
                    param($Unit)
                    if($this.LineIndex -lt 0){$this.LineIndex=0}
                    if($this.LineIndex -lt $this.Texts.Count){$this.Text=$this.Texts[$this.LineIndex]}
                }
                $range|Add-Member ScriptMethod Move {
                    param($Unit,[int]$Count)
                    $index=$this.LineIndex
                    $result=if($index -ge 0 -and $index -lt $this.MoveResults.Count){[int]$this.MoveResults[$index]}else{0}
                    if($Count -eq 1 -and $result -eq 1){
                        $this.LineIndex=$index+1
                        if($this.LineIndex -lt $this.Texts.Count){$this.Text=$this.Texts[$this.LineIndex]}
                    }
                    [int]$result
                }
                $range|Add-Member ScriptMethod MoveEndpointByUnit {
                    param($Endpoint,$Unit,[int]$Count)
                    $index=[Math]::Max(0,[int]$this.LineIndex)
                    $requested=[Math]::Abs([int]$Count)
                    $result=if($index -lt $this.EndpointResults.Count){[int]$this.EndpointResults[$index]}else{$requested}
                    if($result -eq $requested){
                        $this.Text=$this.Text.TrimEnd()
                        $this.Trimmed=$true
                    }elseif($result -eq 1 -and $requested -eq 2){
                        $this.Text='A'
                        $this.Trimmed=$true
                    }
                    [int]$result
                }
                $range|Add-Member ScriptMethod GetText { param([int]$MaxLength) $this.Text }
                $range|Add-Member ScriptMethod GetBoundingRectangles {
                    if($this.Trimmed){
                        $index=[Math]::Max(0,[int]$this.LineIndex)
                        if($index -lt $this.TrimmedRects.Count){return @($this.TrimmedRects[$index])};return @()
                    }
                    if($null -ne $this.LineRawRects -and $this.LineIndex -ge 0){return @($this.LineRawRects)}
                    if($this.LineIndex -ge 0){
                        if($this.LineIndex -lt $this.RawRects.Count){return @($this.RawRects[$this.LineIndex])};return @()
                    }
                    return @($this.RawRects)
                }
                $range
            }
            function New-FakeElement([object]$Bounds,[object]$Range,$nullPattern=$false) {
                $pattern=if($nullPattern){$null}else{[pscustomobject]@{DocumentRange=$Range}}
                $element=[pscustomobject]@{Current=[pscustomobject]@{BoundingRectangle=$Bounds;IsOffscreen=$false};Pattern=$pattern}
                $element|Add-Member ScriptMethod TryGetCurrentPattern {param($AutomationPattern,[ref]$Value);if($null -ne $this.Pattern){$Value.Value=$this.Pattern;return $true};return $false}
                $element
            }
            function Invoke-Fit([object]$Bounds,[string[]]$Texts,[object[]]$Raw,[object[]]$Trimmed,[int[]]$Moves,[int[]]$Endpoints,[object[]]$LineRaw=$null,[bool]$NullRange=$false) {
                $full=$Texts -join ''
                $range=if($NullRange){$null}else{New-FakeRange $Texts $Raw $Trimmed $Moves $Endpoints $full -1 $false $false $LineRaw}
                $element=New-FakeElement $Bounds $range
                try{Assert-TextElementFits $element 'fixed';$true}catch{$script:lastFitError=$_.Exception.Message;$false}
            }
            function Invoke-NullElementFit {
                try{Assert-TextElementFits $null 'fixed';$true}catch{$false}
            }
            function Invoke-NullPatternFit([object]$Bounds) {
                try{Assert-TextElementFits (New-FakeElement $Bounds $null $true) 'fixed';$true}catch{$false}
            }
            $bounds=New-FakeRect 0 0 100 30
            $rawOverflow=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 110 10))
            $trimOverflow=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 110 10))
            $softRaw=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 90 20))
            $crossLineRaw=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 200 20))
            $crossLineTrimmed=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 0 50 10))
            $pairedTrimmed=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 70 20))
            $softWrapRaw=@((New-FakeRect 0 0 80 10),(New-FakeRect 0 10 90 20))
            $left7=New-FakeRect 1094 720 2146 800
            $raw7=@(New-FakeRect 1087 720 1944 799)
            $left9=New-FakeRect 1094 720 2146 800
            $raw9=@(New-FakeRect 1085 720 1944 799)
            $script:lastFitError=$null
            $softWrap=(Invoke-Fit $bounds @('first','second') $softRaw $softRaw @(1,0) @(0,0))
            $softWrapError=$script:lastFitError
            [pscustomobject]@{
                SecondLineOverflowRejected=(Invoke-Fit $bounds @('first','LONGX') $rawOverflow $trimOverflow @(1,0) @(0,0))
                ShortMoveRejected=(Invoke-Fit $bounds @('first','LONGX') $rawOverflow $trimOverflow @(0,0) @(0,0))
                SoftWrapAccepted=$softWrap
                SoftWrapError=$softWrapError
                SevenLeftAccepted=(Invoke-Fit $left7 @('text') $raw7 $raw7 @(0) @(0))
                NineLeftRejected=(Invoke-Fit $left9 @('text') $raw9 $raw9 @(0) @(0))
                NegativeFiveLeftAccepted=(Invoke-Fit (New-FakeRect 5 0 105 30) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                NegativeNineLeftRejected=(Invoke-Fit (New-FakeRect 5 0 105 30) @('text') @(New-FakeRect -4 0 80 10) @(New-FakeRect -4 0 80 10) @(0) @(0))
                TrailingWhitespaceAccepted=(Invoke-Fit $bounds @('AB  ') @(New-FakeRect 0 0 110 10) @(New-FakeRect 0 0 80 10) @(0) @(2))
                WhitespaceOnlyOverflowTrimmedAccepted=(Invoke-Fit $bounds @('  ') @(New-FakeRect 0 0 110 10) @(New-FakeRect 0 0 80 10) @(0) @(2))
                OverTrimRejected=(Invoke-Fit $bounds @('AB  ') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(1))
                ElementNaNRejected=(Invoke-Fit ([pscustomobject]@{Left=[double]::NaN;Top=0;Right=100;Bottom=30;Width=100;Height=30;IsEmpty=$false}) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                ElementInfinityRejected=(Invoke-Fit ([pscustomobject]@{Left=0;Top=0;Right=[double]::PositiveInfinity;Bottom=30;Width=[double]::PositiveInfinity;Height=30;IsEmpty=$false}) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                ZeroWidthRejected=(Invoke-Fit (New-FakeRect 0 0 0 30) @('text') @(New-FakeRect 0 0 80 10) @(New-FakeRect 0 0 80 10) @(0) @(0))
                MissingRectsRejected=(Invoke-Fit $bounds @('text') @() @() @(0) @(0))
                NullRangeRejected=(Invoke-Fit $bounds @('text') $softRaw $softRaw @(1,0) @(0,0) $null $true)
                NullElementRejected=(Invoke-NullElementFit)
                NullPatternRejected=(Invoke-NullPatternFit $bounds)
                CrossLineTrimmedRejected=(Invoke-Fit $bounds @('first','second') $crossLineRaw $crossLineTrimmed @(1,0) @(0,0))
                PairedTrimmedAccepted=(Invoke-Fit $bounds @('first','second') $softWrapRaw $pairedTrimmed @(1,0) @(0,0))
                LineRectMismatchRejected=(Invoke-Fit $bounds @('first','second') $rawOverflow $rawOverflow @(1,0) @(0,0) @(New-FakeRect 0 10 110 10))
            }|ConvertTo-Json -Compress
            """);
        Assert.True(run.ExitCode == 0, $"Visual-line caller probe failed: {run.Output}\n{run.Error}");
        var jsonOutput = run.Output[(run.Output.LastIndexOf('{'))..];
        using var document = JsonDocument.Parse(jsonOutput);
        Assert.False(document.RootElement.GetProperty("SecondLineOverflowRejected").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("ShortMoveRejected").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("SoftWrapAccepted").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("SevenLeftAccepted").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("NineLeftRejected").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("NegativeFiveLeftAccepted").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("NegativeNineLeftRejected").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("TrailingWhitespaceAccepted").GetBoolean(), jsonOutput);
        Assert.True(document.RootElement.GetProperty("WhitespaceOnlyOverflowTrimmedAccepted").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("OverTrimRejected").GetBoolean(), jsonOutput);
        Assert.False(document.RootElement.GetProperty("ElementNaNRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ElementInfinityRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ZeroWidthRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("MissingRectsRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullRangeRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullElementRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullPatternRejected").GetBoolean());
        Assert.False(document.RootElement.GetProperty("CrossLineTrimmedRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("PairedTrimmedAccepted").GetBoolean());
        Assert.False(document.RootElement.GetProperty("LineRectMismatchRejected").GetBoolean());
    }

    [Fact]
    public async Task TextElementInvalidBoundsDiagnosticsUseInvariantNumbersAndExcludeDocumentText()
    {
        var pwsh = FindExecutableOnPath("pwsh.exe");
        var hosts = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")
        };
        if (pwsh is not null)
        {
            hosts.Add(pwsh);
        }

        foreach (var host in hosts)
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Assert-TextElementFits"],
                """
                [System.Threading.Thread]::CurrentThread.CurrentCulture =
                    [System.Globalization.CultureInfo]::GetCultureInfo('de-DE')
                [System.Threading.Thread]::CurrentThread.CurrentUICulture =
                    [System.Globalization.CultureInfo]::GetCultureInfo('de-DE')

                function New-FakeRect([double]$L,[double]$T,[double]$R,[double]$B) {
                    [pscustomobject]@{Left=$L;Top=$T;Right=$R;Bottom=$B;Width=$R-$L;Height=$B-$T;IsEmpty=$false}
                }

                $valid = New-FakeRect 10 20 90 30
                $degenerate = New-FakeRect 10 20 10 30
                $nan = New-FakeRect 10 20 ([double]::NaN) 30
                $range = [pscustomobject]@{
                    Text='DISTINCT_DOCUMENT_TEXT_SENTINEL_162'
                    Rects=@($valid,$degenerate,$nan)
                }
                $range | Add-Member ScriptMethod GetText { param([int]$MaxLength) $this.Text }
                $range | Add-Member ScriptMethod GetBoundingRectangles {
                    @($this.Rects)
                }
                $pattern = [pscustomobject]@{DocumentRange=$range}
                $element = [pscustomobject]@{
                    Current=[pscustomobject]@{
                        BoundingRectangle=(New-FakeRect 10 20 110 50)
                        IsOffscreen=$false
                    }
                    Pattern=$pattern
                }
                $element | Add-Member ScriptMethod TryGetCurrentPattern {
                    param($AutomationPattern,[ref]$Value)
                    $Value.Value=$this.Pattern
                    return $true
                }
                $threw = $false
                try {
                    Assert-TextElementFits $element 'ContainerLogsSecretsWarning.Text'
                } catch {
                    $threw = ($_.Exception.Message -eq 'Text layout range rendered invalid bounds.')
                }
                [pscustomobject]@{Threw=$threw} | ConvertTo-Json -Compress
                """,
                hostExecutable: host);

            Assert.True(run.ExitCode == 0, $"Invalid-bounds diagnostic probe failed on {host}: {run.Output}\n{run.Error}");
            Assert.Contains("\"Threw\":true", run.Output, StringComparison.Ordinal);
            Assert.Contains(
                "TextFitInvalidBounds; Label=<ContainerLogsSecretsWarning.Text>; " +
                "ElementL=10.000; ElementT=20.000; ElementR=110.000; ElementB=50.000; " +
                "RectIndex=1; RectCount=3; " +
                "Rects=[0:10.000,20.000,90.000,30.000|1:10.000,20.000,10.000,30.000|2:10.000,20.000,NaN,30.000]",
                run.Error,
                StringComparison.Ordinal);
            Assert.DoesNotContain("DISTINCT_DOCUMENT_TEXT_SENTINEL_162", run.Error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TextPatternRangeFakeMethodSetMatchesRealApiShape()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.DoesNotContain("$lineRange.Collapse(", source, StringComparison.Ordinal);
        Assert.Contains("ExpandToEnclosingUnit", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByUnit", source, StringComparison.Ordinal);
        Assert.Contains("MoveEndpointByRange", source, StringComparison.Ordinal);
        Assert.Contains("GetBoundingRectangles", source, StringComparison.Ordinal);

        var testSource = File.ReadAllText(RepoFile("tests", "PodWin.Core.Tests", "NativeSmokeRuntimeTests.cs")).ReplaceLineEndings("\n");
        Assert.Contains("Add-Member ScriptMethod Clone", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod ExpandToEnclosingUnit", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod Move", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod MoveEndpointByUnit", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod MoveEndpointByRange", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod GetText", testSource, StringComparison.Ordinal);
        Assert.Contains("Add-Member ScriptMethod GetBoundingRectangles", testSource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerRowFitDecisionAllowsOnePixelDpiRoundingButRejectsClipping()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-ContainerRowFitDecision"],
            """
            [pscustomobject]@{
                RoundingPass = Test-ContainerRowFitDecision 184 183 92 92 0 $true $false 92
                OnePixelViewportFail = Test-ContainerRowFitDecision 184 182 91.5 91.5 0 $true $false 92
                ShortViewportFail = Test-ContainerRowFitDecision 184 132 66 66 0 $true $false 92
                OuterAncestorFail = Test-ContainerRowFitDecision 184 182 92 92 0 $true $false 92
                InnerScrollableFail = Test-ContainerRowFitDecision 184 183 92 184 92 $true $true 92
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row fit decision failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("RoundingPass").GetBoolean());
        Assert.False(document.RootElement.GetProperty("OnePixelViewportFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ShortViewportFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("OuterAncestorFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("InnerScrollableFail").GetBoolean());
    }

    [Fact]
    public async Task ContainerRowFitCallerUsesUniqueLogicalViewportEvidence()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ContainerInventoryScrollEvidence", "Test-ContainerRowFitDecision"],
            """
            $one = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x0|ContainersPageViewport:Viewport=790x374,Extent=790x374,Offset=0x0,Scrollable=0x0'
            $duplicate = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x0|ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x0'
            $malformed = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=oops,Offset=0x0,Scrollable=0x0'
            $nan = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790xNaN,Extent=790x92,Offset=0x0,Scrollable=0x0'
            $missing = 'NativeSmoke;Scrolls=ContainersPageViewport:Viewport=790x374,Extent=790x374,Offset=0x0,Scrollable=0x0'
            $e915 = Get-ContainerInventoryScrollEvidence 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x91.5,Extent=790x91.5,Offset=0x0,Scrollable=0x0'
            $e92 = Get-ContainerInventoryScrollEvidence $one
            $eExtent = Get-ContainerInventoryScrollEvidence 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x93,Offset=0x0,Scrollable=0x0'
            $eScrollable = Get-ContainerInventoryScrollEvidence 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x1'
            [pscustomobject]@{
                Logical915Fail = Test-ContainerRowFitDecision 184 183 $e915.ViewportHeight $e915.ExtentHeight $e915.ScrollableHeight $true $false 92
                Logical92Pass = Test-ContainerRowFitDecision 184 183 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $true $false 92
                Combined182Fail = Test-ContainerRowFitDecision 184 182 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $true $false 92
                MissingEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $missing)
                DuplicateEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $duplicate)
                MalformedEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $malformed)
                NaNEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $nan)
                MissingScrollEvidenceFail = Test-ContainerRowFitDecision 184 183 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $false $false 92
                ExtentGreaterThanViewportFail = Test-ContainerRowFitDecision 184 183 $eExtent.ViewportHeight $eExtent.ExtentHeight $eExtent.ScrollableHeight $true $false 92
                ScrollableGreaterThanZeroFail = Test-ContainerRowFitDecision 184 183 $eScrollable.ViewportHeight $eScrollable.ExtentHeight $eScrollable.ScrollableHeight $true $false 92
                PassingControl = Test-ContainerRowFitDecision 184 184 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $true $false 92
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row caller probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var root = document.RootElement;
        Assert.False(root.GetProperty("Logical915Fail").GetBoolean());
        Assert.True(root.GetProperty("Logical92Pass").GetBoolean());
        Assert.False(root.GetProperty("Combined182Fail").GetBoolean());
        Assert.True(root.GetProperty("MissingEntryFail").GetBoolean());
        Assert.True(root.GetProperty("DuplicateEntryFail").GetBoolean());
        Assert.True(root.GetProperty("MalformedEntryFail").GetBoolean());
        Assert.True(root.GetProperty("NaNEntryFail").GetBoolean());
        Assert.False(root.GetProperty("MissingScrollEvidenceFail").GetBoolean());
        Assert.False(root.GetProperty("ExtentGreaterThanViewportFail").GetBoolean());
        Assert.False(root.GetProperty("ScrollableGreaterThanZeroFail").GetBoolean());
        Assert.True(root.GetProperty("PassingControl").GetBoolean());
    }

    [Fact]
    public void MinimumDisplayPreflightCoversOnlyTheDocumentedLargeJourneys()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var preflight = FunctionBody(source, "function Assert-MinimumDisplay(");
        Assert.Contains("$monitor = Get-WindowMonitorRectangle $WindowHandle", preflight,
            StringComparison.Ordinal);
        Assert.Contains("[Math]::Floor($physicalWidth / $RasterizationScale)", preflight,
            StringComparison.Ordinal);
        Assert.Contains("[Math]::Floor($physicalHeight / $RasterizationScale)", preflight,
            StringComparison.Ordinal);
        Assert.Contains(
            "DisplayTooSmall; Scenario=$diagnosticScenario; Required=1920x1080; Found=${effectiveWidth}x${effectiveHeight}",
            preflight, StringComparison.Ordinal);
        Assert.Contains("$diagnosticScenario = ([string] $Scenario) -replace '[\\r\\n;]', ' '",
            preflight, StringComparison.Ordinal);

        var crashReturn = source.IndexOf(
            "$phase = 'crash preview'\n        Assert-CrashPreview\n        return",
            StringComparison.Ordinal);
        var scenario = source.IndexOf(
            "$displayScenario = if ($LargeInventory)", StringComparison.Ordinal);
        var details = source.IndexOf(
            "elseif ($ContainerDetails)", scenario, StringComparison.Ordinal);
        var startup = source.IndexOf(
            "elseif ($resolvedScenario -eq 'Startup')", details, StringComparison.Ordinal);
        var maximize = source.IndexOf(
            "if ($Maximize) { 'Maximize' } else { 'Default' }", startup, StringComparison.Ordinal);
        var call = source.IndexOf(
            "Assert-MinimumDisplay $displayScenario $scale.Rasterization $process.MainWindowHandle",
            maximize, StringComparison.Ordinal);
        var gated = source.IndexOf(
            "$phase = 'gated startup discovery'", call, StringComparison.Ordinal);
        Assert.True(crashReturn >= 0 && scenario > crashReturn && details > scenario &&
            startup > details && maximize > startup && call > maximize && gated > call,
            "display preflight must cover Default, Maximize, LargeInventory, and ContainerDetails before scenario checks");

        var docs = File.ReadAllText(RepoFile("docs", "development.rst"));
        Assert.Contains(
            "Default, ``-Maximize``, ``-LargeInventory``, and ``-ContainerDetails``",
            docs, StringComparison.Ordinal);
        Assert.Contains(
            "effective display work area of at least 1920 x 1080", docs,
            StringComparison.Ordinal);
        Assert.Contains("clean 1920 x 1080 display at 100%", docs, StringComparison.Ordinal);
        Assert.Contains("2560 x 1440 effective-pixel runner", docs, StringComparison.Ordinal);
    }

    [Fact]
    public void LargeInventoryUsesStrictChecksOnlyForFullyVisibleRealizedRows()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        var journey = FunctionBody(source, "function Assert-LargeInventory {");

        Assert.Contains("$realizedRows = Wait-ForUi {", journey, StringComparison.Ordinal);
        Assert.Contains("$rows = @(Get-RealizedListItems $list)", journey,
            StringComparison.Ordinal);
        Assert.Contains("if ($unexpected) { return }", journey, StringComparison.Ordinal);
        Assert.Contains("$itemId = [string]$row.Current.AutomationId", journey,
            StringComparison.Ordinal);
        var fullyVisibleChecks = Regex.Matches(journey,
            @"\$rowFullyVisible = Test-VisibleBounds \$row \$list\.Current\.BoundingRectangle",
            RegexOptions.CultureInvariant);
        Assert.Equal(2, fullyVisibleChecks.Count);
        Assert.DoesNotContain("$rowFullyVisible = -not $row.Current.IsOffscreen", journey,
            StringComparison.Ordinal);
        Assert.Contains("$itemId.StartsWith('ContainerRow_', [System.StringComparison]::Ordinal)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$rowDetailIds = @($realizedRows | ForEach-Object", journey,
            StringComparison.Ordinal);
        Assert.Contains("if ($distinctRowIds -ne $rowDetailIds.Count)", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-RealizedListItems", source, StringComparison.Ordinal);

        var visibleLookups = Regex.Matches(journey,
            @"if \(\$rowFullyVisible\) \{\s*Find-DescendantByIdPrefix \$row 'ContainerDetails_'\s*\}",
            RegexOptions.CultureInvariant);
        Assert.Equal(2, visibleLookups.Count);
        var offscreenLookups = Regex.Matches(journey,
            @"else \{\s*Find-DescendantByIdPrefix \$row 'ContainerDetails_' -IncludeOffscreen\s*\}",
            RegexOptions.CultureInvariant);
        Assert.Equal(2, offscreenLookups.Count);

        var failure = FunctionBody(source, "function Write-RowAuditFailure(");
        Assert.Contains(
            "Find-DescendantByIdPrefix $Row 'ContainerDetails_' -IncludeOffscreen",
            failure, StringComparison.Ordinal);
        Assert.Contains(
            "[Console]::Error.WriteLine(",
            failure, StringComparison.Ordinal);
        Assert.Contains(
            "RowAuditFailed; Row=$rowSafe; Visible=$visibleSafe; RowBounds=$rowBoundsSafe; " +
            "DetailsBounds=$detailsBoundsSafe; DetailsOffscreen=$detailsOffscreenSafe; " +
            "ListViewport=$viewportSafe; Reason=$reasonSafe",
            failure, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue { if ($Row) { $Row.Current.BoundingRectangle } }",
            failure, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue { if ($details) { [bool]$details.Current.IsOffscreen } }",
            failure, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue { if ($List) { $List.Current.BoundingRectangle } }",
            failure, StringComparison.Ordinal);
    }

    [Fact]
    public void FooterSnapshotHarnessPinsNativeSmokeCountsSeparatorsAndSanitizedFailure()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var assertion = FunctionBody(source, "function Assert-FooterSnapshotText(");

        Assert.Contains("By-Id 'SnapshotText'", assertion, StringComparison.Ordinal);
        Assert.Contains("^1,000 containers · 1,000 images · Read (?<Time>.+)$", assertion,
            StringComparison.Ordinal);
        Assert.Contains("^1 container · 1 image · Read (?<Time>.+)$", assertion,
            StringComparison.Ordinal);
        Assert.Contains("^1 container · 0 images · Read (?<Time>.+)$", assertion,
            StringComparison.Ordinal);
        Assert.Contains("[System.DateTimeOffset]::TryParse", assertion, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue", assertion, StringComparison.Ordinal);
        Assert.Contains(
            "[Console]::Error.WriteLine(\"FooterSnapshotFailed; Scenario=$scenarioSafe; Expected=$expectedSafe; Actual=$actualSafe\")",
            assertion, StringComparison.Ordinal);
        Assert.Contains("throw \"FooterSnapshotFailed; Scenario=$scenarioSafe\"", assertion,
            StringComparison.Ordinal);

        var large = FunctionBody(source, "function Assert-LargeInventory {");
        var largeCount = large.IndexOf("1,000 of 1,000 containers", StringComparison.Ordinal);
        var largeFooter = large.IndexOf("Assert-FooterSnapshotText 'LargeInventory'", StringComparison.Ordinal);
        Assert.True(largeCount >= 0 && largeFooter > largeCount,
            "the LargeInventory run must assert the 1,000-count footer after its inventory is ready");

        var defaultCount = source.IndexOf("successful one-container count", StringComparison.Ordinal);
        var defaultFooter = defaultCount >= 0
            ? source.IndexOf("Assert-FooterSnapshotText 'Default'", defaultCount, StringComparison.Ordinal)
            : -1;
        Assert.True(defaultCount >= 0 && defaultFooter > defaultCount,
            "the Default run must assert the 1-container footer after its inventory is ready");

        var mainWindow = File.ReadAllText(
            RepoFile("src", "PodWin.App", "MainWindow.xaml")).ReplaceLineEndings("\n");
        Assert.Contains("<TextBlock x:Name=\"SnapshotText\"", mainWindow, StringComparison.Ordinal);

        var resources = XDocument.Load(
            RepoFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!);
        Assert.Equal("1 container", resources["ShellSnapshotContainersOne"]);
        Assert.Equal("{0:N0} containers", resources["ShellSnapshotContainersMany"]);
        Assert.Equal("1 image", resources["ShellSnapshotImagesOne"]);
        Assert.Equal("{0:N0} images", resources["ShellSnapshotImagesMany"]);
        Assert.Equal("Read {0:g}", resources["ShellSnapshotRead"]);
        Assert.Equal(" · ", resources["ShellStatusSeparator"]);
    }

    [Fact]
    public async Task RowIdSearchCanInspectOffscreenVirtualizedChildrenWhenRequested()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Find-DescendantByIdPrefix"],
            """
            class FakeAutomationRoot {
                [object[]] $Elements
                FakeAutomationRoot([object[]] $elements) { $this.Elements = $elements }
                [object[]] FindAll([object] $scope, [object] $condition) { return $this.Elements }
            }
            $action = [pscustomobject]@{
                Current = [pscustomobject]@{
                    AutomationId = 'ContainerDetails_abc123'
                    IsOffscreen = $true
                }
            }
            $root = [FakeAutomationRoot]::new([object[]]@($action))
            $visible = Find-DescendantByIdPrefix $root 'ContainerDetails_'
            $structural = Find-DescendantByIdPrefix $root 'ContainerDetails_' -IncludeOffscreen
            [pscustomobject]@{
                VisibleFound = [bool] $visible
                OffscreenFound = [bool] $structural
                Id = $structural.Current.AutomationId
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Offscreen row probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("VisibleFound").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OffscreenFound").GetBoolean());
        Assert.Equal("ContainerDetails_abc123", document.RootElement.GetProperty("Id").GetString());
    }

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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
    public void InvokeButtonPopupWaitPinsVisibilityAndOwnedSessionDeleteCallSite()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        Assert.Contains(
            "Invoke-Button 'NetworkDelete_cccccccccccc' -Popup",
            ownedSession, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Invoke-Button 'NetworkDelete_cccccccccccc'\n",
            source,
            StringComparison.Ordinal);
        Assert.Equal(
            1,
            Regex.Count(
                ownedSession,
                @"Invoke-Button\s+'NetworkDelete_cccccccccccc'",
                RegexOptions.CultureInvariant));
    }

    [Fact]
    public void NavigationSelectionsWaitAfterThemeSwitchAndDialogReRealization()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var source = File.ReadAllText(harnessPath);
        var setAppearance = FunctionBody(source, "function Set-DialogAppearance([string] $Theme) {");
        Assert.Contains("Wait-ForSettingsLayoutToSettle", setAppearance, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ForSettingsLayoutToSettle", "Get-SettingsScrollPercent"],
            """
            Add-Type -AssemblyName WindowsBase
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            $script:round = 0
            $script:resetObserved = $false
            function By-Id([string] $Id) {
                if ($Id -ceq 'SettingsAboutDetails') {
                    $script:round++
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

            Wait-ForSettingsLayoutToSettle 'appearance layout'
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
                AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        Assert.Contains("$text = if ($guideBody) { (Read-ElementText $guideBody) -join '' } else { '' }",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$text.StartsWith('• Platform: Direct installs require Windows 11 22H2'",
            geometry, StringComparison.Ordinal);
        Assert.Contains("[StringComparison]::Ordinal)", geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$guideSecondText = Wait-ForUi {",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$text = Read-ElementText $guideBody", geometry, StringComparison.Ordinal);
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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

    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsRemovedOwnedElementCheck()
    {
        const string guardedFixture = """
            function Test-PodWinOwnedElement($Element) { return $true }
            function Probe-RemovedOwnedElementCheck {
                $focusedOwnerMutation = [System.Windows.Automation.AutomationElement]::FocusedElement
                if (Test-PodWinOwnedElement $focusedOwnerMutation) {
                    Write-Host "OwnerMutation=$($focusedOwnerMutation.Current.Name)"
                }
            }
            """;
        var guardedRun = await RunFocusedElementDiagnosticAuditAsync(guardedFixture);
        Assert.True(guardedRun.ExitCode == 0,
            $"Guarded owner fixture failed: {guardedRun.Output}\n{guardedRun.Error}");
        using var guardedDocument = JsonDocument.Parse(guardedRun.Output.Trim());
        Assert.Empty(guardedDocument.RootElement.EnumerateArray());

        var mutatedFixture = guardedFixture.Replace(
            "if (Test-PodWinOwnedElement $focusedOwnerMutation)",
            "if ($focusedOwnerMutation)",
            StringComparison.Ordinal);
        Assert.NotEqual(guardedFixture, mutatedFixture);
        var mutatedRun = await RunFocusedElementDiagnosticAuditAsync(mutatedFixture);
        Assert.True(mutatedRun.ExitCode == 0,
            $"Removed owner-check fixture failed: {mutatedRun.Output}\n{mutatedRun.Error}");
        using var mutatedDocument = JsonDocument.Parse(mutatedRun.Output.Trim());
        Assert.Contains(
            mutatedDocument.RootElement.EnumerateArray().Select(finding => finding.GetString()!),
            finding => finding.Contains("Probe-RemovedOwnedElementCheck", StringComparison.Ordinal) &&
                finding.Contains("OwnerMutation=", StringComparison.Ordinal));
    }

    public static TheoryData<string, string, string, string> FocusedElementDiagnosticAuditMutations => new()
    {
        {
            "file Set-Content",
            """
            function Probe-FileSetContent {
                $focusedSetContent = [System.Windows.Automation.AutomationElement]::FocusedElement
                Set-Content -Path 'probe.txt' -Value "SetContent=$($focusedSetContent.Current.Name)"
            }
            """,
            "Probe-FileSetContent",
            "Set-Content"
        },
        {
            "file Out-File",
            """
            function Probe-FileOutFile {
                $focusedOutFile = [System.Windows.Automation.AutomationElement]::FocusedElement
                "OutFile=$($focusedOutFile.Current.Name)" | Out-File 'probe.txt'
            }
            """,
            "Probe-FileOutFile",
            "Out-File"
        },
        {
            "file Add-Content",
            """
            function Probe-FileAddContent {
                $focusedAddContent = [System.Windows.Automation.AutomationElement]::FocusedElement
                Add-Content -Path 'probe.txt' -Value "AddContent=$($focusedAddContent.Current.Name)"
            }
            """,
            "Probe-FileAddContent",
            "Add-Content"
        },
        {
            "script-scope output",
            """
            function Probe-ScriptOutput {
                $focusedScript = [System.Windows.Automation.AutomationElement]::FocusedElement
                $script:phase = "Script=$($focusedScript.Current.Name)"
            }
            """,
            "Probe-ScriptOutput",
            "$script:phase"
        },
        {
            "member flow",
            """
            function Probe-MemberFlow {
                $focusedMember = [System.Windows.Automation.AutomationElement]::FocusedElement
                $memberState = [pscustomobject]@{}
                $memberState.Focus = $focusedMember
                Write-Host "Member=$($memberState.Focus.Current.Name)"
            }
            """,
            "Probe-MemberFlow",
            "Member="
        },
        {
            "hashtable flow",
            """
            function Probe-HashtableFlow {
                $focusedHashtable = [System.Windows.Automation.AutomationElement]::FocusedElement
                $hashtableState = @{}
                $hashtableState['Focus'] = $focusedHashtable.Current.Name
                Write-Host "Hashtable=$($hashtableState['Focus'])"
            }
            """,
            "Probe-HashtableFlow",
            "Hashtable="
        },
        {
            "loop-variable flow",
            """
            function Probe-LoopFlow {
                $focusedLoop = [System.Windows.Automation.AutomationElement]::FocusedElement
                foreach ($loopItem in @($focusedLoop)) {
                    Write-Host "Loop=$($loopItem.Current.Name)"
                }
            }
            """,
            "Probe-LoopFlow",
            "Loop="
        },
        {
            "helper parameter",
            """
            function Write-ProbedFocus($FocusedParameter) {
                Write-Host "Helper=$($FocusedParameter.Current.Name)"
            }
            function Probe-HelperParameter {
                $focusedHelper = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-ProbedFocus $focusedHelper
            }
            """,
            "Write-ProbedFocus",
            "Helper="
        },
        {
            "helper return value",
            """
            function Get-ProbedFocusName {
                $focusedHelperReturn = [System.Windows.Automation.AutomationElement]::FocusedElement
                return $focusedHelperReturn.Current.Name
            }
            function Probe-HelperReturn {
                $returnedName = Get-ProbedFocusName
                Write-Host "HelperReturn=$returnedName"
            }
            """,
            "Probe-HelperReturn",
            "HelperReturn="
        },
        {
            "pipeline-bound parameter",
            """
            function Write-PipelineFocus {
                param([Parameter(ValueFromPipeline = $true)] $FocusedParameter)
                Write-Host "PipelineBound=$($FocusedParameter.Current.Name)"
            }
            function Probe-PipelineBoundParameter {
                $focusedPipeline = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedPipeline | Write-PipelineFocus
            }
            """,
            "Write-PipelineFocus",
            "PipelineBound="
        },
        {
            "ForEach-Object script block",
            """
            function Probe-ForEachObject {
                $focusedForEach = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedForEach | ForEach-Object {
                    Write-Host "ForEachObject=$($_.Current.Name)"
                }
            }
            """,
            "Probe-ForEachObject",
            "ForEachObject="
        },
        {
            "branch merge",
            """
            function Probe-BranchMerge {
                $focusedBranch = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($leftBranch) {
                    $branchValue = $focusedBranch.Current.Name
                }
                else {
                    $branchValue = 'safe'
                }
                Write-Host "BranchMerge=$branchValue"
            }
            """,
            "Probe-BranchMerge",
            "BranchMerge="
        },
        {
            "assigned process-ID comparison",
            """
            function Probe-AssignedProcessComparison {
                $comparisonDetails =
                    "Owned=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ProcessId -eq $process.Id); " +
                    "Name=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"
                Write-Host "ProcessComparison=$comparisonDetails"
            }
            """,
            "Probe-AssignedProcessComparison",
            "ProcessComparison="
        },
        {
            "Write-Progress",
            """
            function Probe-WriteProgress {
                $focusedProgress = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-Progress -Activity 'Probe' -Status "Progress=$($focusedProgress.Current.Name)"
            }
            """,
            "Probe-WriteProgress",
            "Progress="
        },
        {
            "Write-Information",
            """
            function Probe-WriteInformation {
                $focusedInformation = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-Information "Information=$($focusedInformation.Current.Name)"
            }
            """,
            "Probe-WriteInformation",
            "Information="
        },
        {
            "implicit pipeline output",
            """
            function Probe-ImplicitPipeline {
                $focusedImplicit = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedImplicit.Current.Name
            }
            """,
            "Probe-ImplicitPipeline",
            "$focusedImplicit.Current.Name"
        },
        {
            "top-level output",
            """
            $focusedTopLevel = [System.Windows.Automation.AutomationElement]::FocusedElement
            Write-Warning "TopLevel=$($focusedTopLevel.Current.Name)"
            """,
            "<script>",
            "TopLevel="
        },
        {
            "formatter beside raw detail",
            """
            function Probe-FormatterMixed {
                $focusedMixed = [System.Windows.Automation.AutomationElement]::FocusedElement
                throw "Mixed=$(Format-FocusedElementFailureDetails $focusedMixed) name=$($focusedMixed.Current.Name)"
            }
            """,
            "Probe-FormatterMixed",
            "Mixed="
        },
        {
            "guard on a different element",
            """
            function Probe-WrongGuard {
                $focusedWrongGuard = [System.Windows.Automation.AutomationElement]::FocusedElement
                $other = $null
                if ($other.Current.ProcessId -eq $process.Id) {
                    Write-Host "WrongGuard=$($focusedWrongGuard.Current.Name)"
                }
            }
            """,
            "Probe-WrongGuard",
            "WrongGuard="
        },
        {
            "inline equality comparison",
            """
            function Probe-InlineEqual {
                Write-Host "Ours=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ProcessId -eq $process.Id); Name=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"
            }
            """,
            "Probe-InlineEqual",
            "Name="
        },
        {
            "inline inequality comparison",
            """
            function Probe-InlineNotEqual {
                Write-Host "Other=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ProcessId -ne $process.Id); Name=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"
            }
            """,
            "Probe-InlineNotEqual",
            "Name="
        },
        {
            "two helper calls",
            """
            function Write-DeepFocus($Value) {
                Write-Host "Deep=$($Value.Current.Name)"
            }
            function Write-MidFocus($Value) {
                Write-DeepFocus $Value
            }
            function Probe-DeepChain {
                $focusedDeep = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-MidFocus $focusedDeep
            }
            """,
            "Write-DeepFocus",
            "Deep="
        },
        {
            "member write after member taint",
            """
            function Probe-MemberOverwrite {
                $focusedOverwrite = [System.Windows.Automation.AutomationElement]::FocusedElement
                $overwriteState = [pscustomobject]@{ Focus = $null; Count = 0 }
                $overwriteState.Focus = $focusedOverwrite
                $overwriteState.Count = 1
                Write-Host "MemberOverwrite=$($overwriteState.Focus.Current.Name)"
            }
            """,
            "Probe-MemberOverwrite",
            "MemberOverwrite="
        },
        {
            "hashtable write after index taint",
            """
            function Probe-HashtableOverwrite {
                $focusedHashOverwrite = [System.Windows.Automation.AutomationElement]::FocusedElement
                $hashOverwrite = @{}
                $hashOverwrite['Focus'] = $focusedHashOverwrite.Current.Name
                $hashOverwrite['Count'] = 1
                Write-Host "HashtableOverwrite=$($hashOverwrite['Focus'])"
            }
            """,
            "Probe-HashtableOverwrite",
            "HashtableOverwrite="
        },
        {
            "piped Write-Host",
            """
            function Probe-PipeHost {
                $focusedPipeHost = [System.Windows.Automation.AutomationElement]::FocusedElement
                "PipeHost=$($focusedPipeHost.Current.Name)" | Write-Host
            }
            """,
            "Probe-PipeHost",
            "PipeHost="
        },
        {
            "piped Out-Host",
            """
            function Probe-PipeOutHost {
                $focusedPipeOutHost = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedPipeOutHost.Current.Name | Out-Host
            }
            """,
            "Probe-PipeOutHost",
            "Out-Host"
        },
        {
            "negated process guard",
            """
            function Probe-NegatedGuard {
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if (-not ($f -and $f.Current.ProcessId -eq $process.Id)) {
                    throw "NegatedGuard=$($f.Current.Name)"
                }
            }
            """,
            "Probe-NegatedGuard",
            "NegatedGuard="
        },
        {
            "process guard with alternate condition",
            """
            function Probe-GuardWithAlternate {
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($f -and $f.Current.ProcessId -eq $process.Id -or $flag) {
                    throw "GuardAlternate=$($f.Current.Name)"
                }
            }
            """,
            "Probe-GuardWithAlternate",
            "GuardAlternate="
        },
        {
            "guarded element beside unguarded element",
            """
            function Probe-MixedGuard {
                $window = [System.Windows.Automation.AutomationElement]::FocusedElement
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($window.Current.ProcessId -eq $process.Id) {
                    Write-Host "MixedGuard=$($window.Current.Name):$($f.Current.Name)"
                }
            }
            """,
            "Probe-MixedGuard",
            "MixedGuard="
        },
        {
            "focused element reacquired inside guarded block",
            """
            function Probe-GuardReacquire {
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($f.Current.ProcessId -eq $process.Id) {
                    $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                    Write-Host "GuardReacquire=$($f.Current.Name)"
                }
            }
            """,
            "Probe-GuardReacquire",
            "GuardReacquire="
        },
        {
            "splatted variable argument",
            """
            function Show-Value { param($Value) Write-Host $Value }
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $values = @($focused.Current.Name)
            Show-Value @values
            """,
            "Show-Value",
            "Write-Host $Value"
        },
        {
            "empty foreach preserves intrinsic value",
            """
            function Get-FocusValue {
                $element = [System.Windows.Automation.AutomationElement]::FocusedElement
                foreach ($element in @()) { }
                $copy = $element
                return $copy
            }
            Write-Host (Get-FocusValue)
            """,
            "<script>",
            "Write-Host (Get-FocusValue)"
        },
        {
            "recursive call parameter discovery",
            """
            function Get-Echo {
                param($Value)
                if ($env:PODWIN_NEVER) { return 'ok' }
                Write-Host (Get-Echo $Value)
                return $Value
            }
            Get-Echo ([System.Windows.Automation.AutomationElement]::FocusedElement)
            """,
            "Get-Echo",
            "Write-Host (Get-Echo $Value)"
        },
        {
            "nested function reads foreach-object input",
            """
            Get-FocusNestedForEach | ForEach-Object {
                function Show-NestedForEach { Write-Host $_ }
                Show-NestedForEach
            }
            function Get-FocusNestedForEach {
                return [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            """,
            "Show-NestedForEach",
            "Write-Host $_"
        },
        {
            "uncalled nested function reads late return summary",
            """
            Write-Host (& {
                function Hide-UncalledNestedSummary { Get-FocusUncalledNestedSummary }
            })
            function Get-FocusUncalledNestedSummary {
                return [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            """,
            "<script>",
            "Write-Host (& {"
        },
        {
            "called nested function reads late return summary",
            """
            Write-Host (& {
                function Hide-CalledNestedSummary { Get-FocusCalledNestedSummary }
                Hide-CalledNestedSummary
            })
            function Get-FocusCalledNestedSummary {
                return [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            """,
            "<script>",
            "Write-Host (& {"
        }
    };

    public static TheoryData<string, string> FocusedElementDiagnosticAuditSafeForms => new()
    {
        {
            "sanitized helper return",
            """
            function Get-SanitizedFocus($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SanitizedHelperReturn {
                $focusedSafeReturn = [System.Windows.Automation.AutomationElement]::FocusedElement
                $returnedSafeDetails = Get-SanitizedFocus $focusedSafeReturn
                Write-Host "SafeReturn=$returnedSafeDetails"
            }
            """
        },
        {
            "safe pipeline-bound parameter",
            """
            function Write-SafePipeline {
                param([Parameter(ValueFromPipeline = $true)] $Value)
                Write-Host "SafePipeline=$Value"
            }
            function Get-SafePipelineValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafePipelineBoundParameter {
                $focusedSafePipeline = [System.Windows.Automation.AutomationElement]::FocusedElement
                $safeDetails = Get-SafePipelineValue $focusedSafePipeline
                $safeDetails | Write-SafePipeline
            }
            """
        },
        {
            "sanitized ForEach-Object script block",
            """
            function Get-SafeForEachValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafeForEachObject {
                $focusedSafeForEach = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedSafeForEach | ForEach-Object {
                    $safeForEachDetails = Get-SafeForEachValue $_
                    Write-Host "SafeForEach=$safeForEachDetails"
                }
            }
            """
        },
        {
            "safe branch assignments",
            """
            function Get-SafeBranchValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafeBranchMerge {
                $focusedSafeBranch = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($leftBranch) {
                    $safeBranchValue = Get-SafeBranchValue $focusedSafeBranch
                }
                else {
                    $safeBranchValue = 'Process=missing'
                }
                Write-Host "SafeBranch=$safeBranchValue"
            }
            """
        },
        {
            "safe assigned process comparison",
            """
            function Get-SafeComparisonValue($FocusedParameter) {
                return 'Process=other'
            }
            function Probe-SafeAssignedProcessComparison {
                $focusedSafeComparison = [System.Windows.Automation.AutomationElement]::FocusedElement
                $safeOwned = $focusedSafeComparison.Current.ProcessId -eq $process.Id
                if (-not $safeOwned) {
                    $safeComparisonDetails = Get-SafeComparisonValue $focusedSafeComparison
                    throw "SafeComparison=$safeComparisonDetails"
                }
            }
            """
        },
        {
            "safe Write-Progress",
            """
            function Get-SafeProgressValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafeWriteProgress {
                $focusedSafeProgress = [System.Windows.Automation.AutomationElement]::FocusedElement
                $safeProgress = Get-SafeProgressValue $focusedSafeProgress
                Write-Progress -Activity 'Probe' -Status "SafeProgress=$safeProgress"
            }
            """
        }
    };

    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsMutation()
    {
        var mutations = FocusedElementDiagnosticAuditMutations
            .Select(row => (
                Name: (string)row[0]!,
                Source: (string)row[1]!,
                Scope: (string)row[2]!,
                Sink: (string)row[3]!))
            .ToArray();
        var run = await RunFocusedElementDiagnosticAuditAsync(
            string.Join(Environment.NewLine, mutations.Select(mutation => mutation.Source)));

        Assert.True(run.ExitCode == 0, $"Focused-element mutation audit failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var findings = document.RootElement.EnumerateArray()
            .Select(finding => finding.GetString()!).ToArray();
        foreach (var mutation in mutations)
        {
            Assert.True(
                findings.Any(finding =>
                    finding.Contains(mutation.Scope, StringComparison.Ordinal) &&
                    finding.Contains(mutation.Sink, StringComparison.Ordinal)),
                $"{mutation.Name}: the audit did not report {mutation.Scope} through {mutation.Sink}. " +
                $"Findings: {string.Join(Environment.NewLine, findings)}");
        }

        var crossScopeMutations = mutations.Where(mutation =>
            mutation.Name is
                "nested function reads foreach-object input" or
                "uncalled nested function reads late return summary" or
                "called nested function reads late return summary");
        foreach (var mutation in crossScopeMutations)
        {
            run = await RunFocusedElementDiagnosticAuditAsync(mutation.Source);
            Assert.True(run.ExitCode == 0,
                $"{mutation.Name}: isolated audit failed: {run.Output}\n{run.Error}");
            using var isolatedDocument = JsonDocument.Parse(run.Output.Trim());
            var isolatedFindings = isolatedDocument.RootElement.EnumerateArray()
                .Select(finding => finding.GetString()!)
                .ToArray();
            Assert.Contains(isolatedFindings, finding =>
                finding.StartsWith(
                    mutation.Scope == "Show-NestedForEach"
                        ? "Show-NestedForEach:2: "
                        : "<script>:1: ",
                    StringComparison.Ordinal) &&
                finding.Contains(mutation.Sink, StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(FocusedElementDiagnosticAuditSafeForms))]
    public async Task FocusedElementDiagnosticAuditAllowsSafeForm(string name, string source)
    {
        var harnessPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-safe-focus-harness-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(harnessPath, "$null");

        try
        {
            var run = await RunFocusedElementDiagnosticAuditAsync(source, harnessPath: harnessPath);

            Assert.True(run.ExitCode == 0,
                $"{name}: focused-element audit failed: {run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(run.Output.Trim());
            Assert.Empty(document.RootElement.EnumerateArray());
        }
        finally
        {
            File.Delete(harnessPath);
        }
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
    public async Task LargeInventoryServesTheSameThousandRowsOnEveryReadWithoutFailure()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.LargeInventoryArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(CancellationToken.None)).Sessions);

        var first = await client.ReadInventoryAsync(session, CancellationToken.None);
        var second = await client.ReadInventoryAsync(session, CancellationToken.None);

        foreach (var inventory in new[] { first, second })
        {
            Assert.Equal(1000, inventory.Containers.Count);
            Assert.Equal(1000, inventory.Images.Count);
            Assert.Equal("smoke-web-0000", inventory.Containers[0].Name);
            Assert.Equal("smoke-web-0999", inventory.Containers[^1].Name);
            Assert.Equal("smoke-0000", inventory.Images[0].Repository);
            Assert.Equal("smoke-0999", inventory.Images[^1].Repository);
            Assert.Equal(1000, inventory.Containers.Select(container => container.Id).Distinct(StringComparer.Ordinal).Count());
        }

        Assert.Equal(first.Containers, second.Containers);
        Assert.Equal(first.Images, second.Images);
        Assert.Equal(4, fake.InventoryReads);
        Assert.DoesNotContain("-fail", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void RetainedReusableProbeIsOptInAndMatchesOnlyTheShippedRequest()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.RetainedReusableArgument]);
        var trace = fake.Trace;

        Assert.Equal(
            RetainedSessionProbeResult.Reusable,
            fake.ProbeRetainedSession(NativeSmokeRuntime.OwnedRequest));
        Assert.Equal(
            RetainedSessionProbeResult.Unusable,
            fake.ProbeRetainedSession(new("Other", 2, 2048)));
        Assert.Equal(
            RetainedSessionProbeResult.Unusable,
            fake.ProbeRetainedSession(new("PodWin", 4, 2048)));
        Assert.Equal(
            RetainedSessionProbeResult.Unusable,
            fake.ProbeRetainedSession(new("PodWin", 2, 4096)));
        Assert.Equal(trace, fake.Trace);
        Assert.Throws<NotSupportedException>(
            () => fake.OpenExisting(NativeSmokeRuntime.OwnedRequest));
        Assert.Equal(
            RetainedSessionProbeResult.None,
            NativeSmokeRuntime.FromArguments([]).ProbeRetainedSession(
                NativeSmokeRuntime.OwnedRequest));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartFailureArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void RetainedReusableRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.RetainedReusableArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.RetainedReusableArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartFailureArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void UpdateRestartRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UpdateRestartArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.UpdateRestartArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void UpdateRestartFailureRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UpdateRestartFailureArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.UpdateRestartFailureArgument]));
    }

    [Fact]
    public void RetainedReusableHarnessRequiresExitWithinTenSecondsAndNeverConfirms()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains(".PARAMETER RetainedReusableCancelRaceClose", source,
            StringComparison.Ordinal);
        Assert.Contains("The close must be remembered, resume after the", source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("expected to fail before the production close-path fix lands",
            source, StringComparison.Ordinal);
        foreach (var scenario in new[]
                 {
                     "RetainedReusablePlainClose", "RetainedReusableClose",
                     "RetainedReusableSettingsClose", "RetainedReusableCancelRaceClose"
                 })
        {
            Assert.Contains($"if (${scenario} -and $Maximize)", source,
                StringComparison.Ordinal);
        }

        const string launch = "if ($RetainedReusablePlainClose -or $RetainedReusableClose -or " +
            "$RetainedReusableSettingsClose -or $RetainedReusableCancelRaceClose) " +
            "{ $startInfo.Arguments = '--native-smoke-retained-reusable' }";
        Assert.Equal(1, source.Split(launch).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(launch, StringComparison.Ordinal);
        var process = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection,
            StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && process > selection);

        var body = FunctionBody(source, "function Assert-RetainedReusableClose(");
        Assert.Contains("$script:phase =", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    $phase =", body, StringComparison.Ordinal);
        Assert.Contains("$window.Current.NativeWindowHandle", body, StringComparison.Ordinal);
        Assert.Contains("$process.Refresh()", body, StringComparison.Ordinal);
        Assert.Contains("$process.MainWindowHandle -ne $launchHandle", body,
            StringComparison.Ordinal);
        Assert.Contains("$process.CloseMainWindow()", body, StringComparison.Ordinal);
        Assert.Contains("while (-not $process.WaitForExit(100))", body, StringComparison.Ordinal);
        Assert.Contains("10000", body, StringComparison.Ordinal);
        Assert.Contains(
            "Visible-Name 'Close PodWin and release its session?'", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "Visible-Name 'Close PodWin and release its session after an unknown outcome?'",
            body, StringComparison.Ordinal);
        Assert.Contains("RetainedReusableCloseFailed;", body, StringComparison.Ordinal);
        Assert.Contains(
            "\"PodWin did not exit within 10 s after CloseMainWindow ($Variant).\"",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'PrimaryButton'", body, StringComparison.Ordinal);

        Assert.DoesNotContain("Assert-Calls", body, StringComparison.Ordinal);

        var race = body.IndexOf("if ($Variant -eq 'CancelRace')", StringComparison.Ordinal);
        var canceled = body.IndexOf(
            "Invoke-Button 'CloseButton'", race, StringComparison.Ordinal);
        var close = body.IndexOf(
            "if (-not $process.CloseMainWindow())", canceled, StringComparison.Ordinal);
        var elseBranch = body.IndexOf("\n            else {", race, StringComparison.Ordinal);
        Assert.True(race >= 0 && canceled > race && close > canceled && elseBranch > close);
        var immediate = body[canceled..close];
        Assert.DoesNotContain("Wait-ForUi", immediate, StringComparison.Ordinal);
        Assert.Contains(
            "Invoke-Button 'CloseButton'\n                if (-not $process.CloseMainWindow())",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageMutationHarnessScenariosUseResolverAndRunAlone()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains("\n    [switch] $ImageRemove,", source, StringComparison.Ordinal);
        Assert.Contains("\n    [switch] $ImagePrune,", source, StringComparison.Ordinal);
        Assert.DoesNotContain("[Parameter(ParameterSetName", source, StringComparison.Ordinal);
        Assert.Contains("return $boundScenarios[0]", source, StringComparison.Ordinal);
        Assert.Contains("elseif ($resolvedScenario -eq 'Startup')", source,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($resolvedScenario -eq 'ImageTag') {\n" +
            "        $phase = 'owned image tag journey'\n" +
            "        Assert-ImageTagJourney\n" +
            "        return\n    }",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($ImageRemove) {\n        $phase = 'specific image remove consent'",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($ImagePrune) {\n        $phase = 'exact image prune consent'",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void AltF4CloseHarnessPinsForegroundKeyboardConsentAndCleanExits()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains(".PARAMETER AltF4Close", source, StringComparison.Ordinal);
        Assert.Contains("if ($AltF4Close -and $Maximize)", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"if \(\$AltF4Close\) \{ \$startInfo\.Arguments", source);
        Assert.Contains(
            "if ($AltF4Close) {\n        $phase = 'Alt+F4 close journeys'\n" +
            "        Assert-AltF4CloseJourney\n        return\n    }",
            source, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-AltF4CloseJourney {");
        var initialAnchor = journey.IndexOf(
            "$initialAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'initial Alt+F4 focus anchor'",
            StringComparison.Ordinal);
        var initialSetFocus = journey.IndexOf(
            "Show-Element $initialAnchor", initialAnchor, StringComparison.Ordinal);
        var initialForeground = journey.IndexOf(
            "Assert-ForegroundWindow", initialSetFocus, StringComparison.Ordinal);
        var open = journey.IndexOf("Open-SessionFlyout", initialForeground, StringComparison.Ordinal);
        var dismiss = journey.IndexOf(
            "Send-Chord ([uint16[]] @()) ([uint16] 0x1B)", open, StringComparison.Ordinal);
        var dismissed = journey.IndexOf(
            "'Alt+F4 session flyout dismissed by Escape'", dismiss, StringComparison.Ordinal);
        var focus = journey.IndexOf(
            "Assert-FocusedId 'SessionStatusButton' 'focus restored inside PodWin after closing the session flyout'",
            dismissed, StringComparison.Ordinal);
        var firstForeground = journey.IndexOf("Assert-ForegroundWindow", focus, StringComparison.Ordinal);
        var firstAltF4 = journey.IndexOf("Send-Chord @($vkMenu) $vkF4", firstForeground,
            StringComparison.Ordinal);
        var firstExit = journey.IndexOf("Assert-NativeSmokeExit", firstAltF4, StringComparison.Ordinal);
        var relaunch = journey.IndexOf(
            "$ownedStart.Arguments = '--native-smoke-owned-session'", firstExit, StringComparison.Ordinal);
        var ownedWindow = journey.IndexOf(
            "'the owned-session Alt+F4 native window'", relaunch, StringComparison.Ordinal);
        var ownedAnchor = journey.IndexOf(
            "$ownedAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'owned-session Alt+F4 focus anchor'",
            ownedWindow, StringComparison.Ordinal);
        var ownedSetFocus = journey.IndexOf(
            "Show-Element $ownedAnchor", ownedAnchor, StringComparison.Ordinal);
        var ownedForeground = journey.IndexOf(
            "Assert-ForegroundWindow", ownedSetFocus, StringComparison.Ordinal);
        var ownedStartup = journey.IndexOf(
            "Assert-Calls 0 $startupTrace", ownedForeground, StringComparison.Ordinal);
        var stopped = journey.IndexOf(
            "Assert-StoppedOwnedSessionFlyout 'Alt+F4 stopped owned session'",
            ownedStartup,
            StringComparison.Ordinal);
        var canceledAltF4 = journey.IndexOf("Send-Chord @($vkMenu) $vkF4", stopped,
            StringComparison.Ordinal);
        var cancel = journey.IndexOf("Invoke-NamedButton 'Cancel'", canceledAltF4, StringComparison.Ordinal);
        var stillRunning = journey.IndexOf("Assert-Running", cancel, StringComparison.Ordinal);
        var acceptedAltF4 = journey.IndexOf("Send-Chord @($vkMenu) $vkF4", stillRunning,
            StringComparison.Ordinal);
        var accept = journey.IndexOf("Invoke-NamedButton 'Release and close'", acceptedAltF4,
            StringComparison.Ordinal);
        var secondExit = journey.IndexOf("Assert-NativeSmokeExit", accept, StringComparison.Ordinal);
        Assert.True(initialAnchor >= 0 && initialSetFocus > initialAnchor &&
            initialForeground > initialSetFocus && open > initialForeground &&
            dismiss > open && dismissed > dismiss && focus > dismissed &&
            firstForeground > focus &&
            firstAltF4 > firstForeground && firstExit > firstAltF4 && relaunch > firstExit &&
            ownedWindow > relaunch && ownedAnchor > ownedWindow && ownedSetFocus > ownedAnchor &&
            ownedForeground > ownedSetFocus && ownedStartup > ownedForeground &&
            stopped > ownedStartup && canceledAltF4 > stopped && cancel > canceledAltF4 &&
            stillRunning > cancel && acceptedAltF4 > stillRunning && accept > acceptedAltF4 &&
            secondExit > accept);
        Assert.Equal(3,
            journey.Split("Send-Chord @($vkMenu) $vkF4").Length - 1);
        Assert.Equal(2, journey.Split("Assert-NativeSmokeExit").Length - 1);
        Assert.Contains("$vkMenu = [uint16] 0x12", journey, StringComparison.Ordinal);
        Assert.Contains("$vkF4 = [uint16] 0x73", journey, StringComparison.Ordinal);
        Assert.Equal(4,
            journey.Split("$exitConsent").Length - 1);
        Assert.Contains("Close PodWin and release its session?", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName 'Session stopped (connection stale)'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $terminateTrace", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseMainWindow()", journey, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    public void LargeInventoryRejectsEveryOtherFixtureArgument(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.LargeInventoryArgument, other }));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void VolumesRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.VolumesArgument, other }));
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { other, NativeSmokeRuntime.VolumesArgument }));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    public void LongSessionNameRejectsEveryOtherFixtureArgument(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.LongSessionNameArgument, other }));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    public void ConsentPreviewRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.ConsentPreviewArgument, other }));
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { other, NativeSmokeRuntime.ConsentPreviewArgument }));
    }

    [Fact]
    public void AgentSandboxDefaultSnapshotStaysUnavailableWithoutConfiguration()
    {
        var snapshot = new NativeSmokeRuntime().AgentSandbox;

        Assert.Equal(AgentMcpState.Unavailable, snapshot.State);
        Assert.False(snapshot.IsEnabled);
        Assert.Equal("NativeSmoke: listener unavailable (fake only).", snapshot.Status);
        Assert.Equal("", snapshot.ClientConfiguration);
    }

    [Fact]
    public void AgentSandboxDisabledSnapshotSuppliesNoConfiguration()
    {
        var snapshot = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesDisabledArgument]).AgentSandbox;

        Assert.Equal(AgentMcpState.Disabled, snapshot.State);
        Assert.False(snapshot.IsEnabled);
        Assert.Equal("", snapshot.ClientConfiguration);
    }

    [Fact]
    public void AgentSandboxServingSnapshotUsesSyntheticControllerConfigShape()
    {
        var snapshot = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesServingArgument]).AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.True(snapshot.IsEnabled);
        using var document = JsonDocument.Parse(snapshot.ClientConfiguration);
        Assert.Equal("PodWin.McpServer.exe", document.RootElement.GetProperty("command").GetString());
        Assert.Equal(
            new[] { "--pipe", NativeSmokeRuntime.SyntheticAgentPipeName, "--app-executable", NativeSmokeRuntime.SyntheticAgentAppExecutable },
            document.RootElement.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()).ToArray());
    }

    [Fact]
    public void AgentSandboxDisabledAndServingSnapshotsAreMutuallyExclusiveInEitherOrder()
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { NativeSmokeRuntime.AgentSandboxesDisabledArgument, NativeSmokeRuntime.AgentSandboxesServingArgument }));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { NativeSmokeRuntime.AgentSandboxesServingArgument, NativeSmokeRuntime.AgentSandboxesDisabledArgument }));
    }

    [Fact]
    public void AgentSandboxServingSnapshotHasNoSandboxes()
    {
        var snapshot = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesServingArgument]).AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.Empty(snapshot.SandboxList);
    }

    [Fact]
    public async Task AgentSandboxPopulatedSnapshotIsServingWithThreeFixedSandboxesInOrder()
    {
        var serving = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesServingArgument]).AgentSandbox;
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesPopulatedArgument]);
        var snapshot = runtime.AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.True(snapshot.IsEnabled);
        Assert.Equal(serving.ClientConfiguration, snapshot.ClientConfiguration);
        Assert.Equal(
            new[]
            {
                (Guid.Parse("12345678-0000-0000-0000-000000000001"), new string('a', 64), SandboxState.Running),
                (Guid.Parse("12345678-0000-0000-0000-000000000002"), new string('b', 64), SandboxState.Stopping),
                (Guid.Parse("9abcdef0-0000-0000-0000-000000000003"), new string('c', 64), SandboxState.Running)
            },
            snapshot.SandboxList.Select(sandbox => (sandbox.Id, sandbox.ContainerId, sandbox.State)).ToArray());
        Assert.Equal(1234, snapshot.SandboxList[0].TokensUsed);
        Assert.Null(snapshot.SandboxList[1].TokensUsed);

        Assert.NotNull(snapshot.Configurations);
        var configuration = Assert.Single(snapshot.Configurations);
        Assert.Equal(Guid.Parse("12345678-0000-0000-0000-000000000001"), configuration.Key);
        Assert.Equal("ubuntu:24.04", configuration.Value.Image);
        Assert.Equal("api.github.com", Assert.Single(configuration.Value.NetworkPolicy.AllowedHosts));
        Assert.NotNull(snapshot.OutputBytesUsed);
        Assert.Equal(
            [786432L, 0L, 33554432L],
            snapshot.SandboxList.Select(sandbox => snapshot.OutputBytesUsed![sandbox.Id]).ToArray());
        var client = new WslcClient(runtime);
        var environment = await client.DiscoverAsync(default);
        var inventory = await client.ReadInventoryAsync(Assert.Single(environment.Sessions), default);
        Assert.Equal(snapshot.SandboxList.Select(sandbox => sandbox.ContainerId),
            inventory.Containers.Select(container => container.Id));
    }

    [Fact]
    public async Task AgentSandboxKillFixtureDispatchesOneStopAndKeepsFailedCardWithoutDestroy()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesKillArgument]);
        var before = fake.AgentSandbox;
        var changes = 0;
        fake.AgentSandboxChanged += () => changes++;

        Assert.Equal(AgentMcpState.Serving, before.State);
        Assert.Equal(
            [NativeSmokeRuntime.AgentSandboxKillSuccessId, NativeSmokeRuntime.AgentSandboxKillFailureId],
            before.SandboxList.Select(sandbox => sandbox.Id).ToArray());
        Assert.All(before.SandboxList, sandbox => Assert.Equal(SandboxState.Running, sandbox.State));
        Assert.Equal("", fake.Trace);
        Assert.Equal(0, changes);

        await fake.StopAgentSandboxAsync(NativeSmokeRuntime.AgentSandboxKillSuccessId, CancellationToken.None);

        Assert.Equal(
            $"agent:sandbox:stop:{NativeSmokeRuntime.AgentSandboxKillSuccessId:D}",
            fake.Trace);
        Assert.Equal([NativeSmokeRuntime.AgentSandboxKillFailureId],
            fake.AgentSandbox.SandboxList.Select(sandbox => sandbox.Id).ToArray());
        Assert.Equal(1, changes);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fake.StopAgentSandboxAsync(NativeSmokeRuntime.AgentSandboxKillFailureId, CancellationToken.None));

        Assert.Equal(
            $"agent:sandbox:stop:{NativeSmokeRuntime.AgentSandboxKillSuccessId:D}," +
            $"agent:sandbox:stop-fail:{NativeSmokeRuntime.AgentSandboxKillFailureId:D}",
            fake.Trace);
        Assert.Equal([NativeSmokeRuntime.AgentSandboxKillFailureId],
            fake.AgentSandbox.SandboxList.Select(sandbox => sandbox.Id).ToArray());
        Assert.Equal(1, changes);
        Assert.DoesNotContain("destroy", fake.Trace, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentSandboxKillFixtureRefusesCancellationAndAnUnseededScenarioWithoutDispatch()
    {
        var kill = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesKillArgument]);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            kill.StopAgentSandboxAsync(
                NativeSmokeRuntime.AgentSandboxKillSuccessId, new CancellationToken(true)));
        Assert.Equal("", kill.Trace);
        Assert.Equal(2, kill.AgentSandbox.SandboxList.Length);

        var refused = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            refused.StopAgentSandboxAsync(
                NativeSmokeRuntime.AgentSandboxKillSuccessId, CancellationToken.None));
        Assert.Equal("", refused.Trace);
        Assert.Empty(refused.AgentSandbox.SandboxList);
    }

    [Fact]
    public async Task AgentSandboxMcpEnableFixtureIsPerLaunchAndRecordsOnlyEnableAndDisable()
    {
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]);
        var changes = 0;
        fake.AgentSandboxChanged += () => changes++;

        Assert.Equal(AgentMcpState.Disabled, fake.AgentSandbox.State);
        Assert.False(fake.AgentSandbox.IsEnabled);
        Assert.Equal("", fake.AgentSandbox.ClientConfiguration);
        Assert.Equal("", fake.Trace);

        await fake.EnableAgentMcpAsync(CancellationToken.None);
        await fake.SaveAsync(new(
            AgentSandboxes: new(true, AgentSandboxSettings.DisabledDefaults.NetworkPolicy,
                AgentSandboxSettings.DisabledDefaults.Limits,
                AgentSandboxSettings.DisabledDefaults.CpuCount,
                AgentSandboxSettings.DisabledDefaults.MemorySizeInMB)), CancellationToken.None);

        Assert.Equal(AgentMcpState.Serving, fake.AgentSandbox.State);
        Assert.True(fake.AgentSandbox.IsEnabled);
        Assert.NotEmpty(fake.AgentSandbox.ClientConfiguration);
        Assert.Equal("agent:mcp:enable", fake.Trace);
        Assert.Equal(1, changes);

        await fake.DisableAgentMcpAsync(CancellationToken.None);

        Assert.Equal(AgentMcpState.Disabled, fake.AgentSandbox.State);
        Assert.False(fake.AgentSandbox.IsEnabled);
        Assert.Equal("", fake.AgentSandbox.ClientConfiguration);
        Assert.Equal("agent:mcp:enable,agent:mcp:disable", fake.Trace);
        Assert.Equal(2, changes);

        var freshLaunch = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]);
        Assert.Equal(AgentMcpState.Disabled, freshLaunch.AgentSandbox.State);
        Assert.False(freshLaunch.AgentSandbox.IsEnabled);
        Assert.Equal("", freshLaunch.AgentSandbox.ClientConfiguration);
        Assert.Null((await freshLaunch.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes);
        Assert.Equal("", freshLaunch.Trace);
    }

    [Fact]
    public async Task AgentSandboxMcpEnableFixtureRefusesUnseededAndCanceledDispatch()
    {
        var unseeded = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            unseeded.EnableAgentMcpAsync(CancellationToken.None));
        Assert.Equal("", unseeded.Trace);

        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            fake.EnableAgentMcpAsync(new CancellationToken(true)));
        Assert.Equal("", fake.Trace);
        await fake.EnableAgentMcpAsync(CancellationToken.None);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            fake.DisableAgentMcpAsync(new CancellationToken(true)));
        Assert.Equal("agent:mcp:enable", fake.Trace);
        Assert.True(fake.AgentSandbox.IsEnabled);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void AgentSandboxKillScenarioRunsAloneInEitherArgumentOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesKillArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.AgentSandboxesKillArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    public void AgentSandboxMcpEnableScenarioRunsAloneInEitherArgumentOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    public void AgentSandboxPopulatedIsMutuallyExclusiveWithServingOrDisabledInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { NativeSmokeRuntime.AgentSandboxesPopulatedArgument, other }));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { other, NativeSmokeRuntime.AgentSandboxesPopulatedArgument }));
    }

    [Fact]
    public void KeyboardInfoFlyoutsKeepFocusReachabilityAndDispatchContractsInTheHarness()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var helper = FunctionBody(source, "function Assert-InfoFlyoutKeyboard(");
        Assert.Contains("Current.IsKeyboardFocusable", helper, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", helper, StringComparison.Ordinal);
        Assert.Contains("Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout'", helper, StringComparison.Ordinal);
        Assert.Contains("(Test-ElementWithin $focused $presenter)", helper, StringComparison.Ordinal);
        Assert.Contains("foreach ($expectedText in $ExpectedTexts)", helper, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.ScrollPattern]::Pattern, [ref] $horizontalScroll",
            helper, StringComparison.Ordinal);
        Assert.Contains("$horizontalScroll.Current.HorizontallyScrollable", helper, StringComparison.Ordinal);
        Assert.Contains("$horizontalScroll.Current.HorizontalViewSize", helper, StringComparison.Ordinal);
        Assert.Contains("AutomationIdProperty, 'HorizontalScrollBar'", helper, StringComparison.Ordinal);
        Assert.Contains("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontallyScrollable=",
            helper, StringComparison.Ordinal);
        Assert.Contains("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontalScrollBar=True",
            helper, StringComparison.Ordinal);
        Assert.DoesNotContain("HorizontallyScrollable=True; HorizontalViewSize=0", helper, StringComparison.Ordinal);
        Assert.Contains("$flyoutTextElements = @($presenter.FindAll(", helper, StringComparison.Ordinal);
        Assert.Contains("(Test-RectInside $textBounds $flyoutBounds)", helper, StringComparison.Ordinal);
        Assert.Contains("if ([string]::IsNullOrWhiteSpace($textIdentity)) { $textIdentity = $textIndex.ToString() }",
            helper, StringComparison.Ordinal);
        Assert.Contains("InfoFlyoutTextClippedFailed; Flyout=$OpenerId; Text=$textIdentity; TextBounds=$textBounds; " +
            "FlyoutBounds=$flyoutBounds", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("$flyoutText.Current.Name", helper, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x1B)", helper, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId $OpenerId", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", helper, StringComparison.Ordinal);

        var network = FunctionBody(source, "function Assert-OwnedNetworkEndpoints(");
        Assert.Contains("$endpointId = 'NetworkEndpoints_0123456789ab'", network, StringComparison.Ordinal);
        Assert.Contains("$copyId = 'NetworkCopyId_0123456789ab'", network, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $endpoint $NetworkList.Current.BoundingRectangle", network,
            StringComparison.Ordinal);
        var rowFocus = network.IndexOf("$row.SetFocus()", StringComparison.Ordinal);
        var endpointTab = network.IndexOf("Assert-FocusedId $endpointId", rowFocus, StringComparison.Ordinal);
        var copyTab = network.IndexOf("Assert-FocusedId $copyId", endpointTab, StringComparison.Ordinal);
        var flyout = network.IndexOf("Assert-InfoFlyoutKeyboard $endpointId", copyTab, StringComparison.Ordinal);
        var trace = network.IndexOf("Assert-Calls 0 $Trace", flyout, StringComparison.Ordinal);
        Assert.True(rowFocus >= 0 && endpointTab > rowFocus && copyTab > endpointTab && flyout > copyTab && trace > flyout,
            "network endpoint keyboard order must be row, endpoints, Copy ID, flyout, unchanged trace");
        Assert.Contains("NetworkEndpointsTabFailed; Theme=$Theme; Step=RowToEndpoints", network,
            StringComparison.Ordinal);
        Assert.Contains("NetworkEndpointsTabFailed; Theme=$Theme; Step=EndpointsToCopy", network,
            StringComparison.Ordinal);
        Assert.Contains("'2 endpoints on network podwin-smoke'", network, StringComparison.Ordinal);
        Assert.Contains(".Length -ne 12", network, StringComparison.Ordinal);
        Assert.Contains("Current.Name.Contains($resolvableId)", network, StringComparison.Ordinal);
        Assert.Contains("EndpointClipboard=(?<Id>[0-9a-f]{64})", network, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId $resolvableViewId", network, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @(0x10)) ([uint16] 0x09)", network,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId $resolvableCopyId \"$Theme endpoint Copy ID after Shift+Tab from View in Containers\"",
            network, StringComparison.Ordinal);
        Assert.Contains("Shift+Tab reverses from View in Containers to Copy ID", network,
            StringComparison.Ordinal);
        Assert.Contains("Tab from the last endpoint control left the endpoint repeater", network,
            StringComparison.Ordinal);
        Assert.Contains("$focused.Current.AutomationId -eq 'PodWinInfoFlyout'", network,
            StringComparison.Ordinal);
        Assert.Contains("$missingView.Current.IsEnabled", network, StringComparison.Ordinal);
        Assert.Contains("$missingView.SetFocus()", network, StringComparison.Ordinal);
        Assert.Contains("$missingInvoke.Invoke()", network, StringComparison.Ordinal);
        Assert.Contains("$filterValue -cne $resolvableId", network, StringComparison.Ordinal);
        Assert.Contains("-not $selection.Current.IsSelected", network, StringComparison.Ordinal);
        Assert.Contains("PASS: $Theme endpoint View in Containers filtered", network,
            StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $Trace", network, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", network, StringComparison.Ordinal);

        var ownedJourney = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains("$button.Current.Name -ceq 'Refresh networks of the owned session'",
            ownedJourney, StringComparison.Ordinal);
        Assert.Contains("^Snapshot · 2 of 2 networks · ", ownedJourney, StringComparison.Ordinal);
        Assert.Contains("^Snapshot · 0 of 2 networks · ", ownedJourney, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $detachedNetworkTrace", ownedJourney,
            StringComparison.Ordinal);
        var confirmedNetwork = ownedJourney.IndexOf("$networkList = & $networkViewport $networkResults[0]",
            StringComparison.Ordinal);
        var themeLoop = ownedJourney.IndexOf("foreach ($endpointTheme in 'Light', 'Dark')", confirmedNetwork,
            StringComparison.Ordinal);
        var containerInventoryBinding = ownedJourney.IndexOf("Containers navigation before $endpointTheme endpoint inventory binding",
            themeLoop, StringComparison.Ordinal);
        var endpointAssertion = ownedJourney.IndexOf("Assert-OwnedNetworkEndpoints $revisitedList $endpointTheme $networkTrace",
            containerInventoryBinding, StringComparison.Ordinal);
        var endpointGuard = ownedJourney.IndexOf("endpoint-bearing network delete disabled", endpointAssertion,
            StringComparison.Ordinal);
        var deleteDialog = ownedJourney.IndexOf("Visible-Name 'Delete network podwin-empty?'", endpointGuard,
            StringComparison.Ordinal);
        var cancel = ownedJourney.IndexOf("Invoke-Button 'CloseButton'", deleteDialog, StringComparison.Ordinal);
        var noMutation = ownedJourney.IndexOf("Assert-Calls 0 $networkTrace", cancel, StringComparison.Ordinal);
        var terminate = ownedJourney.IndexOf("Invoke-Button 'TerminateOwnedSessionButton'", noMutation,
            StringComparison.Ordinal);
        Assert.True(confirmedNetwork >= 0 && themeLoop > confirmedNetwork && containerInventoryBinding > themeLoop
            && endpointAssertion > containerInventoryBinding && endpointGuard > endpointAssertion
            && deleteDialog > endpointGuard && cancel > deleteDialog && noMutation > cancel && terminate > noMutation,
            "the connected inventory must bind before endpoint assertions and the Delete-confirmation proof");
        Assert.Contains("Save-DetailsScreenshot 'network-delete-confirm-dark'", ownedJourney,
            StringComparison.Ordinal);
        Assert.Contains("ConsentFieldValue1')) -cne 'cccccccccccc'", ownedJourney,
            StringComparison.Ordinal);

        var usage = FunctionBody(source, "function Assert-ImagesUsageInfo(");
        Assert.Contains("Assert-InfoFlyoutKeyboard 'ImagesUsageInfo' 'About image usage counts'", usage,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ImagesUsageNote'", usage, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls $Calls $Trace", usage, StringComparison.Ordinal);
        var usageCall = source.IndexOf("Assert-ImagesUsageInfo $hoverTheme 2 $connectedTrace", StringComparison.Ordinal);
        var hoverMove = source.IndexOf("Set-PointerPosition $centerX $centerY", usageCall, StringComparison.Ordinal);
        Assert.True(usageCall >= 0 && hoverMove > usageCall,
            "Images usage info must pass in each theme before the pointer tooltip check");
    }

    [Fact]
    public async Task EndpointActionOrderUsesPhysicalDirectionEdges()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-EndpointActionOrder"],
            """
            function Bounds($Left, $Right) {
                [pscustomobject]@{ Left = $Left; Right = $Right }
            }

            $ltrValid = Test-EndpointActionOrder (Bounds 100 150) (Bounds 200 250) (Bounds 300 350) $false
            $ltrInvalid = Test-EndpointActionOrder (Bounds 300 350) (Bounds 200 250) (Bounds 100 150) $false
            $rtlDescendingLeft = Test-EndpointActionOrder (Bounds 300 900) (Bounds 200 700) (Bounds 100 500) $true
            $rtlAscendingLeft = Test-EndpointActionOrder (Bounds 100 900) (Bounds 200 700) (Bounds 300 500) $true
            $rtlInvalid = Test-EndpointActionOrder (Bounds 100 500) (Bounds 200 700) (Bounds 300 900) $true
            [pscustomobject]@{
                LtrValid = $ltrValid
                LtrInvalid = $ltrInvalid
                RtlDescendingLeft = $rtlDescendingLeft
                RtlAscendingLeft = $rtlAscendingLeft
                RtlInvalid = $rtlInvalid
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Endpoint order probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(
            run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last());
        var result = document.RootElement;
        Assert.True(result.GetProperty("LtrValid").GetBoolean());
        Assert.False(result.GetProperty("LtrInvalid").GetBoolean());
        Assert.True(result.GetProperty("RtlDescendingLeft").GetBoolean());
        Assert.True(result.GetProperty("RtlAscendingLeft").GetBoolean());
        Assert.False(result.GetProperty("RtlInvalid").GetBoolean());
    }

    [Fact]
    public async Task OwnedNetworkFixturePinsOneResolvableAndOneMissingEndpoint()
    {
        var fake = new NativeSmokeRuntime(ownedScenario: NativeSmokeOwnedScenario.Succeed);
        await using var service = new OwnedSessionService(fake, fake, new WslcClient(fake));
        var flow = new SessionLaunchFlowViewModel(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
            LocalizationTests.English, PodWinChannelCapabilities.Direct);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation,
            await flow.CreateAsync(NativeSmokeRuntime.OwnedRequest,
                (_, _) => Task.FromResult(true), default));
        Assert.Equal(SessionLaunchFlowState.Running,
            await flow.ObserveAsync((_, _) => Task.FromResult(true), default));

        var containersResult = await fake.RunAsync(
            ["--session", "PodWin", "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);
        var containers = WslcJson.ParseContainers(containersResult.StandardOutput);
        var networkResult = await fake.RunAsync(
            ["--session", "PodWin", "network", "inspect", "--format", "json",
                NativeSmokeRuntime.OwnedNetworkId], default);
        var network = WslcJson.ParseNetworkInspect(networkResult.StandardOutput);
        var deletableNetworkResult = await fake.RunAsync(
            ["--session", "PodWin", "network", "inspect", "--format", "json",
                NativeSmokeRuntime.OwnedDeletableNetworkId], default);
        var deletableNetwork = WslcJson.ParseNetworkInspect(deletableNetworkResult.StandardOutput);

        Assert.Contains(network.Containers,
            endpoint => endpoint.Key == NativeSmokeRuntime.OwnedNetworkEndpointContainerId &&
                        endpoint.Value.Name == "smoke-endpoint");
        Assert.Contains(network.Containers,
            endpoint => endpoint.Key == NativeSmokeRuntime.OwnedNetworkMissingContainerId &&
                        endpoint.Value.Name == "missing-endpoint");
        Assert.Equal(2, network.Containers.Count);
        Assert.Contains(containers,
            container => container.Id == NativeSmokeRuntime.OwnedNetworkEndpointContainerId);
        Assert.DoesNotContain(containers,
            container => container.Id == NativeSmokeRuntime.OwnedNetworkMissingContainerId);
        Assert.All(network.Containers.Keys, id => Assert.Equal(64, id.Length));
        Assert.Equal(NativeSmokeRuntime.OwnedDeletableNetworkId, deletableNetwork.Id);
        Assert.Equal("podwin-empty", deletableNetwork.Name);
        Assert.Empty(deletableNetwork.Containers);
    }

    [Fact]
    public void AgentSandboxesHarnessCoversKeyboardFocusAndTheLogsShortcut()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.AgentSandboxesPopulatedArgument}'";
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-AgentSandboxesJourney", launch, StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch,
            "the populated Agent Sandboxes fixture must be selected only after the compiled payload gate");

        var journey = FunctionBody(source, "function Assert-AgentSandboxesJourney {");
        Assert.Equal(3, Regex.Count(journey, @"MachineId = '"));
        Assert.Contains("MachineId = '9abcdef0000000000000000000000003'", journey, StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxCaptionDeadline'", journey, StringComparison.Ordinal);
        Assert.Contains("$captionFormat = Get-ExpectedUiText (Get-ResourceValue 'AgentSandboxCaptionDeadline')",
            journey, StringComparison.Ordinal);
        Assert.Contains("$captionFormat.IndexOf('{0}', [StringComparison]::Ordinal)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$_.Current.Name.StartsWith($captionPrefix, [StringComparison]::Ordinal)",
            journey, StringComparison.Ordinal);
        Assert.Contains("[string]::new([char] $sandbox.ContainerCharacter, 64)", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxCopyContainerIdName'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$expectedName = $copyContainerNameFormat -f $containerId", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxContainerIdName'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$containerIdTextName = $containerIdTextNameFormat -f $containerId",
            journey, StringComparison.Ordinal);
        Assert.Contains("Current.IsKeyboardFocusable", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxCopyAdjacencyFailed; Theme=$theme; Id=$($sandbox.MachineId)",
            journey, StringComparison.Ordinal);
        Assert.Contains("$containerIdTextPattern.DocumentRange.GetBoundingRectangles()", journey,
            StringComparison.Ordinal);
        Assert.Contains("$buttonGap -le $adjacencyLimit", journey, StringComparison.Ordinal);
        Assert.Contains("$adjacencyLimit = 14 * $rasterizationScale", journey, StringComparison.Ordinal);
        Assert.Contains("$centerTolerance = 4 * $rasterizationScale", journey, StringComparison.Ordinal);
        Assert.Contains("[Math]::Abs($buttonCenterY - $idCenterY) -le $centerTolerance", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxTtlMinutes'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxTtlHoursMinutes'", journey, StringComparison.Ordinal);
        Assert.Contains("if ($_.Current.IsOffscreen) { return $false }", journey, StringComparison.Ordinal);
        Assert.Contains("$name -match $pattern", journey, StringComparison.Ordinal);
        Assert.Contains("'AgentSandboxKillStoppingLabel.Text'", journey, StringComparison.Ordinal);
        Assert.Contains("'AgentSandboxKillLabel.Text'", journey, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport { By-Id $killId }", journey, StringComparison.Ordinal);
        Assert.Contains("did not expose its expected Kill Switch state label", journey,
            StringComparison.Ordinal);
        Assert.Contains("AgentSandboxKillEnabledFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-AgentSandboxLogsShortcut", journey, StringComparison.Ordinal);
        Assert.Contains("$expectedContainerName = \"sandbox-$($Sandbox.ContainerCharacter)\"",
            source, StringComparison.Ordinal);
        Assert.Contains("PASS: $Theme Agent Sandboxes Logs shortcut opened", source, StringComparison.Ordinal);
        Assert.Contains("$touchesTtl = $buttonBounds.IntersectsWith($ttlBounds)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$touchesKill = $buttonBounds.IntersectsWith($killBounds)", journey,
            StringComparison.Ordinal);
        var sandboxFocus = journey.IndexOf("Assert-FocusedId $copySandboxId", StringComparison.Ordinal);
        var containerFocus = journey.IndexOf("Assert-FocusedId $copyContainerId", sandboxFocus, StringComparison.Ordinal);
        var killFocus = journey.IndexOf("Assert-FocusedId $killId", containerFocus, StringComparison.Ordinal);
        var stoppingBranch = journey.IndexOf("if ($sandbox.Stopping)", containerFocus, StringComparison.Ordinal);
        Assert.True(sandboxFocus >= 0 && containerFocus > sandboxFocus && killFocus > containerFocus,
            "Tab focus must move sandbox copy to container copy to Kill Switch");
        Assert.True(stoppingBranch > containerFocus,
            "the first Copy sandbox and Copy container Tab hops must cover the Stopping card");
        Assert.DoesNotContain("if (-not $sandbox.Stopping)", journey, StringComparison.Ordinal);
        Assert.Contains("if ($sandbox.Stopping)", journey, StringComparison.Ordinal);
        Assert.Contains("$focused.Current.AutomationId -ceq $killId", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", journey, StringComparison.Ordinal);
        Assert.DoesNotContain(".Invoke()", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxLogsNavigation", SourceTree.Read(
            @"src\PodWin.App\AgentSandboxesPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("0x0D", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("0x20", journey, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)\b0x0d\b", journey);
        Assert.DoesNotMatch(@"(?i)\b0x20\b", journey);
        Assert.Contains("Select-Object -First 3", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultAgentSandboxesJourneyOpensTheBoundedMcpSetupGuideWithoutDispatch()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-AgentSandboxesSetupGuideJourney {");

        Assert.Contains("By-Id 'AgentSandboxesMcpSetupGuideLink'", journey, StringComparison.Ordinal);
        Assert.Contains("$link.Current.IsOffscreen", journey, StringComparison.Ordinal);
        Assert.Contains("$link.SetFocus()", journey, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", journey, StringComparison.Ordinal);
        Assert.Contains("$sectionName = 'Agent Sandboxes and opt-in MCP'", journey, StringComparison.Ordinal);
        Assert.Contains("$focused.Current.Name -ceq $sectionName", journey, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'Agent Sandboxes MCP setup guide' 'AgentSandboxesMcpSetupGuideLink'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-AgentSandboxesSetupGuideJourney", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessKeyTipHarnessChecksWin32PopupBoundsAndRightToLeft()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");

        Assert.Contains("EnumWindowsProc", source, StringComparison.Ordinal);
        Assert.Contains("VisibleTopLevelWindows", source, StringComparison.Ordinal);
        Assert.Contains(
            "Toggle-AccessKeyTips",
            FunctionBody(source, "function Assert-AccessKeyTipBounds([string] $Label) {"),
            StringComparison.Ordinal);
        var bounds = FunctionBody(source, "function Assert-AccessKeyTipBounds([string] $Label) {");
        Assert.Contains("Test-RectInside $bounds $main", bounds, StringComparison.Ordinal);
        Assert.Equal(2, bounds.Split("Toggle-AccessKeyTips").Length - 1);
        Assert.Contains("Assert-Calls 0 $startupTrace", bounds, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-AccessKeyTipsJourney {");
        Assert.Contains("foreach ($layout in 'Default', 'Minimum', 'Maximized')", journey,
            StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-AccessKeyNavigation", journey, StringComparison.Ordinal);
        var titleBar = FunctionBody(source, "function Assert-TitleBarJourney {");
        Assert.Contains(
            "Assert-AccessKeyTipsOnEveryDestination 'RightToLeft'",
            titleBar,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AccessKeyTipHarnessMatchesShellAndSettingsAccessKeys()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var shell = XDocument.Load(RepoFile("src", "PodWin.App", "MainWindow.xaml"));
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NavigateContainers"] = "C",
            ["NavigateImages"] = "I",
            ["NavigateVolumes"] = "V",
            ["NavigateNetworks"] = "N",
            ["NavigateEnvironment"] = "E",
            ["NavigateAgentSandboxes"] = "A",
            ["NavigateHelp"] = "G",
        };
        foreach (var (automationId, key) in expected)
        {
            var item = Assert.Single(shell.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
            Assert.Equal(key, (string?)item.Attribute("AccessKey"));
        }

        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains("settingsItem.AccessKey = \"S\";", window, StringComparison.Ordinal);

        var resources = XDocument.Load(RepoFile(
            "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        Assert.Equal("3", ResourceValue(resources, "SettingsAppearancePicker.AccessKey"));
        Assert.Equal("4", ResourceValue(resources, "SettingsOpenLogsFolder.AccessKey"));

        var declaration = Regex.Match(source, @"\$requiredKeys = @\((?<keys>[^)]*)\)");
        Assert.True(declaration.Success, "The access-key harness list is missing.");
        var harnessKeys = Regex.Matches(declaration.Groups["keys"].Value, @"'(?<key>[^']+)'")
            .Select(match => match.Groups["key"].Value)
            .ToArray();
        Assert.Equal(
            expected.Values.Append("S").Order(StringComparer.Ordinal),
            harnessKeys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AgentSandboxKillHarnessPinsItsArgumentCancelAndExactStopOnlyTrace()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.AgentSandboxesKillArgument}'";
        Assert.Contains("if ($AgentSandboxKill -and $Maximize)", source, StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection,
            StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-AgentSandboxKillJourney", launch,
            StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch,
            "the Agent Sandbox Kill fixture must be selected after the compiled payload gate and launched alone");

        var journey = FunctionBody(source, "function Assert-AgentSandboxKillJourney {");
        var decline = journey.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x1B)",
            StringComparison.Ordinal);
        var declineTrace = journey.IndexOf("Assert-Calls 0 $startupTrace", decline,
            StringComparison.Ordinal);
        var confirm = journey.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)",
            declineTrace, StringComparison.Ordinal);
        var successTrace = journey.IndexOf("Assert-Calls 0 $successTrace", confirm,
            StringComparison.Ordinal);
        var failureTrace = journey.IndexOf("Assert-Calls 0 $failureTrace", successTrace,
            StringComparison.Ordinal);
        Assert.True(
            decline >= 0 && declineTrace > decline && confirm > declineTrace &&
            successTrace > confirm && failureTrace > successTrace,
            "the journey must cancel, confirm one stop, then prove the exact failure trace");
        Assert.Contains("$phase = 'Agent Sandbox Kill Switch action journey'",
            source, StringComparison.Ordinal);
        Assert.DoesNotContain("$phase = 'Agent Sandbox Kill Switch consent journey'",
            source, StringComparison.Ordinal);
        Assert.Contains("& $selectPage 'Light'", journey, StringComparison.Ordinal);
        Assert.Contains("& $selectPage 'Dark'", journey, StringComparison.Ordinal);
        Assert.Contains("-not $failure.Current.IsEnabled -or -not $failure.Current.IsKeyboardFocusable",
            journey, StringComparison.Ordinal);
        Assert.Contains("'AgentSandboxKillStoppingLabel.Text'", source, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxesActionErrorDetail", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxesStopFailedDetail", journey, StringComparison.Ordinal);
        Assert.Contains("$detail.Current.Name", journey, StringComparison.Ordinal);
        Assert.Contains("$failedAction.Current.ItemStatus -cne 'Error'",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-ElementText $detail", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxKillStateFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxKillStatusFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("dispatched no Destroy", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("CopyId_Click", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Clipboard", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("DestroyAsync(", journey, StringComparison.Ordinal);

        var fixture = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("public event EventHandler? Changed;", fixture, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"event EventHandler\?\s+Changed\s*\{\s*add\s*\{\s*\}\s*remove", fixture);
        Assert.Contains(
            "public Task KillAsync(Guid id, CancellationToken token) => " +
            "runtime.StopAgentSandboxAsync(id, token);",
            fixture, StringComparison.Ordinal);
        Assert.Contains("if (!runtime.IsAgentOperationConsent || id !=", fixture, StringComparison.Ordinal);
        Assert.Contains("operations.RunAsync(", fixture, StringComparison.Ordinal);
        Assert.Contains("SandboxOperation.Destroy", fixture, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentSandboxMcpEnableHarnessPinsConsentPerLaunchAndExactTrace()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.AgentSandboxesMcpEnableArgument}'";
        Assert.Contains("if ($AgentSandboxMcpEnable -and $Maximize)", source,
            StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection,
            StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-AgentSandboxMcpEnableJourney", launch,
            StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch,
            "the MCP listener fixture must be selected after the compiled payload gate and launched alone");

        var journey = FunctionBody(source, "function Assert-AgentSandboxMcpEnableJourney {");
        var declineOpen = journey.IndexOf("Agent MCP enable consent", StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", declineOpen,
            StringComparison.Ordinal);
        var declineTrace = journey.IndexOf("Assert-Calls 0 $startupTrace", decline,
            StringComparison.Ordinal);
        var confirm = journey.IndexOf("Invoke-Button 'PrimaryButton'", declineTrace,
            StringComparison.Ordinal);
        var enableTrace = journey.IndexOf("Assert-Calls 0 $enableTrace", confirm,
            StringComparison.Ordinal);
        var disable = journey.IndexOf("Invoke-Button 'AgentMcpDisable'", enableTrace,
            StringComparison.Ordinal);
        var disabledTrace = journey.IndexOf("Assert-Calls 0 $disabledTrace", disable,
            StringComparison.Ordinal);
        Assert.True(
            declineOpen >= 0 && decline > declineOpen && declineTrace > decline &&
            confirm > declineTrace && enableTrace > confirm && disable > enableTrace &&
            disabledTrace > disable,
            "the MCP journey must decline, confirm, prove enable, then disable in exact order");
        Assert.Contains("& $selectDisabledPage 'Light'", journey, StringComparison.Ordinal);
        Assert.Contains("& $selectDisabledPage 'Dark'", journey, StringComparison.Ordinal);
        Assert.Contains(
            "if ($currentTitle.Current.ItemStatus -notlike \"*;Theme=$Theme;*\")",
            journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxesEnableDialogTitle'", journey,
            StringComparison.Ordinal);
        Assert.Contains(
            "'AgentSandboxesClientConfiguration.AutomationProperties.Name'",
            journey, StringComparison.Ordinal);
        Assert.Equal(
            "MCP endpoint",
            LocalizationTests.English.GetString(
                "AgentSandboxesClientConfiguration.AutomationProperties.Name"));
        Assert.Contains(
            "$endpoint = Wait-InViewport { By-Id 'AgentMcpEndpoint' }",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "\"command\": \"PodWin.McpServer.exe\"",
            journey, StringComparison.Ordinal);
        Assert.Contains("$pendingEnable.Current.IsEnabled", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingLabel.Current.Name", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingBadge.Current.Name -cne $expectedOff", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-ElementText $pendingEnable", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingDisable -or", journey, StringComparison.Ordinal);
        Assert.Contains(
            "$endpoint.Current.Name -ceq $expectedEndpointName",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$endpointText -ceq $expectedEndpointText",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$endpointText = if ($endpoint) { ConvertTo-LfText (Read-ElementText $endpoint) } else { $null }",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $endpoint $window.Current.BoundingRectangle",
            journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxMcpConsentFailed;", journey, StringComparison.Ordinal);
        Assert.Contains(
            "AgentSandboxMcpStateFailed; Step=Confirmed; EndpointPresent=",
            journey, StringComparison.Ordinal);
        Assert.Contains("EndpointInViewport=$endpointInViewport;",
            journey, StringComparison.Ordinal);
        Assert.Contains("NameShape=$nameShape; TextShape=$textShape;",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "IsOffscreen=$(if ($endpoint) { $endpoint.Current.IsOffscreen } else { $true })",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Name=$($endpoint.Current.Name", journey,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ActualName=$($endpoint.Current.Name", journey,
            StringComparison.Ordinal);
        Assert.Contains("no persisted live authority", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Clipboard", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Copy", journey, StringComparison.Ordinal);

        var fixture = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("runtime.EnableAgentMcpAsync(token)", fixture,
            StringComparison.Ordinal);
        Assert.Contains("runtime.DisableAgentMcpAsync(token)", fixture,
            StringComparison.Ordinal);
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Contains("new AgentSandboxes.WinUiSandboxConsent(", services, StringComparison.Ordinal);
        var mainWindow = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            ", AgentSandboxes.WinUiSandboxConsent sandboxDialogs",
            mainWindow, StringComparison.Ordinal);
        Assert.Contains(
            "sandboxDialogs.Attach(() => closing ? null : Root.XamlRoot);",
            mainWindow, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetainedSandboxStorageFixtureRunsAloneAndRecordsOnlyExactFakeMutations()
    {
        var scenario = NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.RetainedSandboxStorageArgument]);
        var result = await scenario.RunAsync(["info", "--format", "json"], default);
        Assert.Contains(@"""Name"":""9a2b3c4d111142228333944455556666""", result.StandardOutput,
            StringComparison.Ordinal);
        scenario.RecordRetainedSandboxMutation("acquire", NativeSmokeRuntime.RetainedSandboxStorageA);
        scenario.RecordRetainedSandboxMutation("delete", NativeSmokeRuntime.RetainedSandboxStorageA);
        Assert.Equal("info,retained:acquire:0f8fad5bd9cb469fa16570867728950e," +
            "retained:delete:0f8fad5bd9cb469fa16570867728950e", scenario.Trace);
        Assert.Throws<InvalidOperationException>(() =>
            scenario.RecordRetainedSandboxMutation("delete", Guid.NewGuid()));

        var plain = NativeSmokeRuntime.FromArguments(["PodWin.exe"]);
        var plainResult = await plain.RunAsync(["info", "--format", "json"], default);
        Assert.DoesNotContain("9a2b3c4d111142228333944455556666", plainResult.StandardOutput,
            StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.RetainedSandboxStorageArgument, "--native-smoke-pseudo-locale"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.AgentSandboxesPopulatedArgument,
                NativeSmokeRuntime.RetainedSandboxStorageArgument]));
    }

    [Fact]
    public void RetainedSandboxStorageFixtureAndHarnessPinExactCardsConsentAndDispatch()
    {
        var fixture = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("IRetainedSandboxStore", fixture, StringComparison.Ordinal);
        Assert.Contains("9a2b3c4d-1111-4222-8333-944455556666", fixture, StringComparison.Ordinal);
        Assert.Contains("b3d4e5f6-2222-4333-9444-a55566667777", fixture, StringComparison.Ordinal);
        Assert.Contains("c4d5e6f7-3333-4444-a555-b66677778888", fixture, StringComparison.Ordinal);
        var runtime = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs");
        Assert.Contains("0f8fad5b-d9cb-469f-a165-70867728950e", runtime, StringComparison.Ordinal);
        Assert.Contains("7c9e6679-7425-40de-944b-e07fc1f90ae7", runtime, StringComparison.Ordinal);
        Assert.Contains("3221225472, 0, null", fixture, StringComparison.Ordinal);
        Assert.Contains("524288, 4096, unchecked((int)0x80070091)", fixture, StringComparison.Ordinal);
        Assert.Contains("runtime.RecordRetainedSandboxMutation(\"acquire\"", fixture, StringComparison.Ordinal);
        Assert.Contains("runtime.RecordRetainedSandboxMutation(\"delete\"", fixture, StringComparison.Ordinal);

        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        Assert.Contains("if ($RetainedStorage -and $Maximize)", source, StringComparison.Ordinal);
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.RetainedSandboxStorageArgument}'";
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection, StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-RetainedStorageJourney", launch, StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch);
        var journey = FunctionBody(source, "function Assert-RetainedStorageJourney {");
        Assert.Contains("& $verifyPage 'Light'", journey, StringComparison.Ordinal);
        Assert.Contains("& $verifyPage 'Dark'", journey, StringComparison.Ordinal);
        var listWait = journey.IndexOf(
            "$list = Wait-ForUi", StringComparison.Ordinal);
        var listScroll = journey.IndexOf(
            "Wait-InViewport {\n            By-Id 'AgentSandboxesRetainedRefresh'", listWait,
            StringComparison.Ordinal);
        Assert.True(listWait >= 0 && listScroll > listWait);
        Assert.DoesNotContain("-and -not $candidate.Current.IsOffscreen",
            journey[listWait..listScroll], StringComparison.Ordinal);
        Assert.Contains("RetainedStorageListWaitFailed; ListFound=$listFound;",
            journey, StringComparison.Ordinal);
        Assert.Contains("IsOffscreen=$listOffscreen; Bounds=$listBounds; ItemCount=$itemCount",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$status = Wait-InViewport { By-Id \"RetainedSandboxStatus_$machineId\" }",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$statusElements = @($list.FindAll(",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "The retained ItemsControl uses a StackPanel, so all five cards stay realized",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain(".Current.BoundingRectangle.Top", journey, StringComparison.Ordinal);
        Assert.Contains("RetainedStorageOrderFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("$Theme retained Copy path $entry", journey, StringComparison.Ordinal);
        Assert.Contains(
            "ObservedOrder=$observedOrder; CardCount=$observedCount",
            journey, StringComparison.Ordinal);
        Assert.Contains("retained-storage-consent-Light", journey, StringComparison.Ordinal);
        Assert.Contains("retained-storage-consent-Dark", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $cancelTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $removedTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $registeredTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $partialTrace", journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-FocusedId 'AgentSandboxesRetainedRefresh' 'retained Refresh focus after successful A removal'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-FocusedId \"RetainedSandboxRemove_$($ids.C)\" 'C Remove focus after registered refusal'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-FocusedId \"RetainedSandboxRemove_$($ids.B)\" 'B Remove focus after partial removal'",
            journey, StringComparison.Ordinal);
        Assert.Contains("RetainedStorageConsentFieldFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("RetainedStorageRegisteredDialogFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("no other runtime trace", journey, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", journey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartupHarnessDoesNotAssignReadOnlyAutomaticVariables()
    {
        var run = await RunAutomaticVariableAstScanAsync();

        Assert.True(run.ExitCode == 0, $"Automatic-variable scan failed: {run.Output}\n{run.Error}");
        var assignments = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Empty(assignments);
    }

    [Fact]
    public async Task StartupHarnessDoesNotShadowTypedParametersWithDifferentCasing()
    {
        var run = await RunTypedParameterCaseShadowScanAsync();

        Assert.True(run.ExitCode == 0, $"Typed-parameter case-shadow scan failed: {run.Output}\n{run.Error}");
        var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Empty(findings);
    }

    [Fact]
    public async Task TypedParameterCaseShadowContractRejectsTheSentinelRegression()
    {
        var sourcePath = Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var source = await File.ReadAllTextAsync(sourcePath);
        const string fixedTarget =
            "$sentinelElement = Wait-VisiblePageContent $Destination $Sentinel";
        const string regressedTarget =
            "$sentinel = Wait-VisiblePageContent $Destination $Sentinel";
        var targetOffset = source.IndexOf(fixedTarget, StringComparison.Ordinal);
        Assert.True(targetOffset >= 0, "The fixed page-layout sentinel assignment was not found.");
        Assert.Equal(targetOffset, source.LastIndexOf(fixedTarget, StringComparison.Ordinal));
        var line = source[..targetOffset].Count(character => character == '\n') + 1;
        var mutationPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-mutation-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(
                mutationPath, source.Replace(fixedTarget, regressedTarget, StringComparison.Ordinal));

            var run = await RunTypedParameterCaseShadowScanAsync(mutationPath);

            Assert.True(run.ExitCode == 0, $"Typed-parameter mutation scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal(
                [$"Measure-PageLayout:{line}: assignment '$sentinel' differs from typed parameter '$Sentinel'."],
                findings);
        }
        finally
        {
            File.Delete(mutationPath);
        }
    }

    [Fact]
    public async Task TypedParameterCaseShadowContractIncludesNestedScriptBlocks()
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-nested-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(fixturePath, """
                function Probe-NestedParameter([string] $Name) {
                    & {
                        $name = 'nested'
                    }
                }
                """);

            var run = await RunTypedParameterCaseShadowScanAsync(fixturePath);

            Assert.True(run.ExitCode == 0, $"Nested typed-parameter scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal(
                ["Probe-NestedParameter:3: assignment '$name' differs from typed parameter '$Name'."],
                findings);
        }
        finally
        {
            File.Delete(fixturePath);
        }
    }

    public static TheoryData<string, string, string> TypedParameterCaseShadowMutations => new()
    {
        {
            "foreach loop variable",
            """
            function Probe-Foreach([string] $Sentinel) {
                foreach ($sentinel in @('value')) { }
            }
            """,
            "Probe-Foreach:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "multiple assignment",
            """
            function Probe-Multiple([string] $Sentinel) {
                $other, $sentinel = 'other', 'value'
            }
            """,
            "Probe-Multiple:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "type-constrained assignment",
            """
            function Probe-Typed([string] $Sentinel) {
                [object] $sentinel = 'value'
            }
            """,
            "Probe-Typed:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "local-scoped assignment",
            """
            function Probe-Scoped([string] $Sentinel) {
                $local:sentinel = 'value'
            }
            """,
            "Probe-Scoped:2: assignment '$local:sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "OutVariable assignment",
            """
            function Probe-OutVariable([string] $Sentinel) {
                Get-Item . -OutVariable sentinel
            }
            """,
            "Probe-OutVariable:2: assignment '$sentinel' differs from typed parameter '$Sentinel'."
        },
        {
            "script parameter assignment",
            """
            param([switch] $Volumes)
            $volumes = $true
            """,
            "<script>:2: assignment '$volumes' differs from typed parameter '$Volumes'."
        },
        {
            "script-block typed parameter",
            """
            & {
                param([int] $Count)
                $count = 1
            }
            """,
            "<scriptblock@1>:3: assignment '$count' differs from typed parameter '$Count'."
        }
    };

    [Theory]
    [MemberData(nameof(TypedParameterCaseShadowMutations))]
    public async Task TypedParameterCaseShadowContractRejectsEveryBindingForm(
        string mutation, string source, string expected)
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(fixturePath, source);

            var run = await RunTypedParameterCaseShadowScanAsync(fixturePath);

            Assert.True(run.ExitCode == 0, $"{mutation} scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal([expected], findings);
        }
        finally
        {
            File.Delete(fixturePath);
        }
    }

    [Fact]
    public async Task TypedParameterCaseShadowContractAllowsSameCaseReassignment()
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-same-case-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(fixturePath, """
                param([switch] $Volumes)
                $Volumes = $true
                function Probe-SameCase([string] $Sentinel) {
                    foreach ($Sentinel in @('value')) { }
                    $other, $Sentinel = 'other', 'value'
                    [object] $Sentinel = 'value'
                    $local:Sentinel = 'value'
                    Get-Item . -OutVariable Sentinel
                }
                & {
                    param([int] $Count)
                    $Count = 1
                }
                """);

            var run = await RunTypedParameterCaseShadowScanAsync(fixturePath);

            Assert.True(run.ExitCode == 0, $"Same-case scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Empty(findings);
        }
        finally
        {
            File.Delete(fixturePath);
        }
    }

    [Fact]
    public async Task StartupJourneyFunctionsDoNotUseFunctionLocalPhase()
    {
        var run = await RunTypedParameterCaseShadowScanAsync(scanFunctionPhase: true);

        Assert.True(run.ExitCode == 0, $"Journey phase scan failed: {run.Output}\n{run.Error}");
        var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Empty(findings);
    }

    [Fact]
    public async Task JourneyPhaseContractRejectsFunctionLocalPhaseMutation()
    {
        var sourcePath = Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var source = await File.ReadAllTextAsync(sourcePath);
        const string fixedTarget =
            "$script:phase = 'large inventory filter timing'";
        var targetOffset = source.IndexOf(fixedTarget, StringComparison.Ordinal);
        Assert.True(targetOffset >= 0, "The fixed LargeInventory phase assignment was not found.");
        var line = source[..targetOffset].Count(character => character == '\n') + 1;
        var mutationPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-journey-phase-mutation-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(
                mutationPath,
                source.Replace(
                    fixedTarget,
                    "$phase = 'large inventory filter timing'",
                    StringComparison.Ordinal));
            var run = await RunTypedParameterCaseShadowScanAsync(
                mutationPath, scanFunctionPhase: true);

            Assert.True(run.ExitCode == 0, $"Journey phase mutation scan failed: {run.Output}\n{run.Error}");
            var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
            Assert.Equal(
                [$"Assert-LargeInventory:{line}: function-local '$phase' assignment."],
                findings);
        }
        finally
        {
            File.Delete(mutationPath);
        }
    }

    [Fact]
    public async Task AutomaticVariableContractScansBindingsReferencesAndCommonParameters()
    {
        var run = await RunAutomaticVariableAstScanAsync("""
            param($Host, $ExecutionContext)
            foreach ($PSVersionTable in @()) { }
            $_ = 'pipeline'
            $PSBoundParameters = @{}
            & fixture ([ref] $MyInvocation)
            Get-Item . -OutVariable PSHOME -ErrorVariable ShellId
            """);

        Assert.True(run.ExitCode == 0, $"Automatic-variable fixture scan failed: {run.Output}\n{run.Error}");
        var findings = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        foreach (var name in new[]
                 {
                     "Host", "ExecutionContext", "PSVersionTable", "_", "PSBoundParameters",
                     "MyInvocation", "PSHOME", "ShellId"
                 })
        {
            Assert.Contains(findings, finding => finding.StartsWith(name + "@", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AutomaticVariableScanRejectsAnInjectedHangAfterStartup()
    {
        var bound = TimeSpan.FromSeconds(15);
        var message =
            $"Automatic-variable scan did not finish within {bound.TotalSeconds:0} seconds after it started.";

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => RunAutomaticVariableAstScanAsync("$null", completionBound: bound, injectHang: true));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task ExtractedHarnessFunctionsRejectAnInjectedHangAfterStartup()
    {
        var bound = TimeSpan.FromSeconds(15);
        var message =
            $"Extracted harness functions did not finish within {bound.TotalSeconds:0} seconds after it started.";

        var error = await Assert.ThrowsAsync<TimeoutException>(
            () => RunExtractedHarnessFunctionsAsync(
                ["Format-FocusedElementFailureDetails"], "$null",
                injectHang: true, completionBound: bound));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task ExtractedHarnessFunctionsRunUnderStrictMode()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Format-FocusedElementFailureDetails"],
            """
            $errors = @(
                try { $undefinedStrictModeProbe } catch { $_.FullyQualifiedErrorId }
                try { ([pscustomobject]@{}).MissingStrictModeProbe } catch { $_.FullyQualifiedErrorId }
                try { @(1)[5] } catch { $_.FullyQualifiedErrorId }
            )
            ConvertTo-Json -InputObject $errors -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Strict-mode probe failed: {run.Output}\n{run.Error}");
        var errors = JsonSerializer.Deserialize<string[]>(run.Output.Trim()) ?? [];
        Assert.Equal(
            ["VariableIsUndefined", "PropertyNotFoundStrict", "System.IndexOutOfRangeException"],
            errors);
    }

    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsAnInjectedHangAfterStartup()
    {
        var bound = TimeSpan.FromSeconds(15);
        var message =
            $"Focused-element diagnostic audit did not finish within {bound.TotalSeconds:0} seconds after it started.";
        var harnessPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-focused-audit-harness-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(harnessPath, "function Probe-Safe { $safe = 1; Write-Host $safe }");

        try
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(
                () => RunFocusedElementDiagnosticAuditAsync(
                    injectHang: true, completionBound: bound, harnessPath: harnessPath));

            Assert.Equal(message, error.Message);
        }
        finally
        {
            File.Delete(harnessPath);
        }
    }

    [Fact]
    public async Task LongSessionNameAddsOnlyTheUnbrokenSessionToDiscovery()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.LongSessionNameArgument]);
        var client = new WslcClient(fake);

        var sessions = (await client.DiscoverAsync(CancellationToken.None)).Sessions;

        Assert.Contains(new RuntimeSession(71, NativeSmokeRuntime.LongSessionName), sessions);
        Assert.Equal(new long[] { 69, 71 }, sessions.Select(session => session.Id).Order().ToArray());
    }

    [Theory]
    [InlineData("--session", "wrong", "container", "list")]
    [InlineData("container", "list")]
    [InlineData("--session", "UI smoke", "container", "run")]
    [InlineData("--session", "UI smoke", "container", "logs")]
    [InlineData("--session", "UI smoke", "container", "inspect", "--format", "json", "other-container")]
    [InlineData("--session", "other-session", "container", "inspect", "--format", "json", "smoke-container")]
    [InlineData("--session", "PodWin", "container", "list", "--all", "--no-trunc", "--format", "json")]
    [InlineData("--session", NativeSmokeRuntime.LongSessionName, "container", "list", "--all", "--no-trunc", "--format", "json")]
    public async Task UnexpectedCommandsFailClosed(params string[] arguments)
    {
        var fake = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(arguments, CancellationToken.None));
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task DefaultInventoryImageIsFullDigestAcceptedByImageUsage()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var inventory = await client.ReadInventoryAsync(session, default);
        var image = Assert.Single(inventory.Images);
        Assert.Equal(NativeSmokeRuntime.SmokeImageId, image.Id);
        Assert.True(ImageUsage.IsFullDigest(image.Id));
    }

    [Fact]
    public async Task InspectSmokeImageReturnsExactFixtureAndRecordsTrace()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var image = await client.InspectImageAsync(session, NativeSmokeRuntime.SmokeImageId, default);
        Assert.Equal(NativeSmokeRuntime.SmokeImageId, image.Id);
        Assert.Equal(2, image.RootFS?.Layers?.Length);
        Assert.Equal(NativeSmokeRuntime.SmokeImageEnvironment, Assert.Single(image.Config?.Env ?? []));
        Assert.True(NativeSmokeRuntime.SmokeImageEnvironment.Length > 80);
        Assert.Equal(1, fake.Trace.Split(',').Count(entry => entry == "image-inspect"));
    }

    [Theory]
    [InlineData("UI smoke", "sha256:0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("other-session", NativeSmokeRuntime.SmokeImageId)]
    public async Task InspectImageRejectsOtherDigestsAndSessions(string sessionName, string imageId)
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = new RuntimeSession(69, sessionName);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.InspectImageAsync(session, imageId, default));
        Assert.DoesNotContain("image-inspect", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SmokeWebContainerResolvesToSmokeImageUsage()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var inventory = await client.ReadInventoryAsync(session, default);
        var image = Assert.Single(inventory.Images);
        var users = ImageUsage.FindContainersUsing(image, inventory.Images, inventory.Containers);
        Assert.NotNull(users);
        Assert.Equal("smoke-web", Assert.Single(users).Name);
        Assert.Equal(1, ImageUsage.CountContainers(image, inventory.Containers));
    }

    [Fact]
    public void ContainerOverviewCopySinkRecognizesExactIdAndImageFixtureValues()
    {
        var fake = new NativeSmokeRuntime();

        fake.CopyInspectText("smoke-container");
        fake.CopyInspectText("example.invalid/podwin/smoke:fixture");

        Assert.Equal("copy:container-id,copy:container-image", fake.Trace);
        Assert.Throws<InvalidOperationException>(() => fake.CopyInspectText("unexpected-copy-value"));
    }

    [Fact]
    public async Task SyntheticLogSourceEmitsDistinctStreamsOnlyWhenCreated()
    {
        var fake = new NativeSmokeRuntime();
        using var cancellation = new CancellationTokenSource();

        var source = fake.CreateLogSource(new());
        await using var chunks = source.ReadAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);

        Assert.Equal("logs:follow", fake.Trace);
        Assert.True(await chunks.MoveNextAsync());
        Assert.Equal(LogOutput.StandardOutput, chunks.Current.Stream);
        Assert.Equal(NativeSmokeRuntime.SmokeLogStdout,
            System.Text.Encoding.UTF8.GetString(chunks.Current.Bytes.Span).TrimEnd());
        Assert.True(await chunks.MoveNextAsync());
        Assert.Equal(LogOutput.StandardError, chunks.Current.Stream);
        Assert.Equal(NativeSmokeRuntime.SmokeLogStderr,
            System.Text.Encoding.UTF8.GetString(chunks.Current.Bytes.Span).TrimEnd());
    }

    [Fact]
    public async Task SyntheticNaturalEndLogSourceCompletesAfterItsFixtureLines()
    {
        var fake = new NativeSmokeRuntime();
        var source = fake.CreateLogSource(
            new ContainerLogOptions(Since: NativeSmokeRuntime.NaturalLogEndSince));
        await using var chunks = source.ReadAsync(CancellationToken.None)
            .GetAsyncEnumerator(CancellationToken.None);

        Assert.True(await chunks.MoveNextAsync());
        Assert.True(await chunks.MoveNextAsync());
        Assert.False(await chunks.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void ContainerDetailsHarnessExercisesTheIdlePromptAndSyntheticStreams()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var details = FunctionBody(source, "function Assert-ContainerDetails {");
        var geometry = FunctionBody(source, "function Assert-DialogGeometryJourney {");

        Assert.Contains("By-Id 'ContainerLogsFollowPrompt'", details, StringComparison.Ordinal);
        Assert.Contains("Idle logs must not expose the redundant top-bar Follow action.", details);
        Assert.Contains("Container logs search must be disabled with zero lines.", details);
        Assert.Contains("Container logs Copy must be disabled with zero lines.", details);
        Assert.Contains("Container logs Save must be disabled with zero lines.", details);
        Assert.DoesNotContain("Invoke-Button 'ContainerLogsFollowPrompt'", details, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x20)", details);
        Assert.Contains("Assert-FocusedId 'ContainerLogsStop'", details);
        Assert.Contains("enabled top-bar Follow after starting logs", details);
        Assert.Contains("enabled Stop after starting logs", details);
        Assert.Contains("cleared secrets acknowledgment export warning", details);
        Assert.Contains(
            "'cleared secrets acknowledgment export warning'\n" +
            "        Assert-Calls 2 $trace",
            details, StringComparison.Ordinal);
        int idleFollowPrompt = details.IndexOf(
            "By-Id 'ContainerLogsFollowPrompt' } 'idle Follow prompt'", StringComparison.Ordinal);
        int idleFollowAbsence = details.IndexOf(
            "Idle logs must not expose the redundant top-bar Follow action.", StringComparison.Ordinal);
        Assert.True(idleFollowPrompt >= 0 && idleFollowAbsence > idleFollowPrompt);
        Assert.Contains(",gate:Logs,info,logs:follow", details, StringComparison.Ordinal);
        Assert.Contains("2 matches", details, StringComparison.Ordinal);
        Assert.Contains("[stdout] smoke-web ready: needle", details, StringComparison.Ordinal);
        Assert.Contains("[stderr] smoke-web diagnostic: needle", details, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ContainerLogsFollowPrompt'", geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$element = By-Id 'ContainerLogsSearch'\n" +
            "                    if ($element -and $element.Current.IsEnabled) { $element }",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "$element = By-Id 'ContainerLogsSearch'\n" +
            "            if ($element -and $element.Current.IsEnabled) { $element }",
            details, StringComparison.Ordinal);
        Assert.Contains("container-details-logs-stream-$($theme.ToLowerInvariant())",
            geometry, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsHarnessPinsNaturalStreamEndCompletionAndFocus()
    {
        string harness = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        string details = FunctionBody(harness, "function Assert-ContainerDetails {");
        string runtime = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "internal static readonly DateTimeOffset NaturalLogEndSince = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);",
            runtime, StringComparison.Ordinal);
        Assert.Contains("new SmokeLogSource(options.Since == NaturalLogEndSince)", runtime,
            StringComparison.Ordinal);
        Assert.Contains("if (!naturalEnd)\n                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);",
            runtime, StringComparison.Ordinal);
        Assert.Contains("else\n                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);",
            runtime, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'ContainerLogsStop' 'Stop focus before natural stream end'", details,
            StringComparison.Ordinal);
        Assert.Contains("(Read-ElementText $status).Trim() -ceq 'Log stream ended'", details,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after natural stream end'", details,
            StringComparison.Ordinal);
        Assert.Contains(
            "PASS: focused Stop reached Completed and handed focus to Follow when the stream ended naturally",
            details, StringComparison.Ordinal);

        int keyboardStop = details.IndexOf("Follow focus after stopping logs by keyboard", StringComparison.Ordinal);
        int naturalEnd = details.IndexOf("Stop focus before natural stream end", StringComparison.Ordinal);
        Assert.True(keyboardStop >= 0 && naturalEnd > keyboardStop);
    }

    [Fact]
    public void ContainerDetailsHarnessPinsTheSmokeOnlyLogTimerProof()
    {
        string harness = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        string details = FunctionBody(harness, "function Assert-ContainerDetails {");
        string timerStatus = FunctionBody(harness, "function Get-ContainerLogTimerStatus(");
        string failure = FunctionBody(harness, "function Throw-LogTimerFailure(");
        string stopped = FunctionBody(harness, "function Wait-ContainerLogStoppedStatus(");
        string logs = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerLogsView.xaml.cs"))
            .ReplaceLineEndings("\n");
        string dialog = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"))
            .ReplaceLineEndings("\n");

        Assert.Contains("refreshTimer.Tick += NativeSmokeRefreshTimer_Tick;", logs,
            StringComparison.Ordinal);
        Assert.Contains("nativeSmokeTimerTicks++;", logs, StringComparison.Ordinal);
        Assert.Contains(
            "LogTimerTicks={nativeSmokeTimerTicks};LogTimerRunning={nativeSmokeTimerRunning}",
            logs, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetItemStatus(OutputScroll, status);", logs,
            StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetItemStatus(nativeSmokeTimerStatusTarget, status);", logs,
            StringComparison.Ordinal);
        Assert.Matches(
            @"#if PODWIN_UI_SMOKE\s+refreshTimer\.Tick \+= NativeSmokeRefreshTimer_Tick;\s+" +
            @"PublishNativeSmokeTimerStatus\(\);\s+#else\s+" +
            @"refreshTimer\.Tick \+= \(_, _\) => RefreshOutput\(\);", logs);
        Assert.Matches(
            @"#if PODWIN_UI_SMOKE\s+LogsView\.AttachNativeSmokeTimerProbe\(HeaderCloseButton\);\s+#endif",
            dialog);
        Assert.DoesNotContain("refreshTimer.Start();",
            logs[..logs.IndexOf("public ContainerLogsViewModel ViewModel", StringComparison.Ordinal)],
            StringComparison.Ordinal);

        Assert.Contains(
            "^LogTimerTicks=(?<Ticks>[0-9]+);LogTimerRunning=(?<Running>True|False)$",
            timerStatus, StringComparison.Ordinal);
        Assert.Contains("LogTimerFailed; Step=$Step; Reason=$Reason;", failure,
            StringComparison.Ordinal);
        Assert.Contains("By-Name 'Log stream status'", stopped, StringComparison.Ordinal);
        Assert.Contains("Read-ElementText $status", stopped, StringComparison.Ordinal);
        Assert.Contains("Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose'",
            details, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Seconds 10", details, StringComparison.Ordinal);
        Assert.Contains("SetValue('2026-01-01T00:00:00Z')", details, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x20)", details, StringComparison.Ordinal);
        Assert.Contains(",gate:Logs,info,logs:follow", details, StringComparison.Ordinal);
        Assert.Contains("[stdout] smoke-web ready: needle", details, StringComparison.Ordinal);
        Assert.Contains("[stderr] smoke-web diagnostic: needle", details, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'ContainerLogsStop'", details, StringComparison.Ordinal);
        Assert.Contains(
            "$stop.SetFocus()\n" +
            "        Assert-FocusedId 'ContainerLogsStop' 'Stop focus before stopping logs'\n" +
            "        Send-Chord ([uint16[]] @()) ([uint16] 0x20)\n" +
            "        Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after stopping logs by keyboard'",
            details, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Seconds 3", details, StringComparison.Ordinal);

        int overview = details.IndexOf("phase=Overview", StringComparison.Ordinal);
        int follow = details.IndexOf(
            "Send-Chord ([uint16[]] @()) ([uint16] 0x20)", StringComparison.Ordinal);
        int stop = details.IndexOf("Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after stopping logs by keyboard'",
            StringComparison.Ordinal);
        int stoppedStable = details.IndexOf("phase=Stopped", StringComparison.Ordinal);
        Assert.True(overview >= 0 && follow > overview && stop > follow && stoppedStable > stop);
    }

    [Fact]
    public async Task SmokeInspectPortRowsHaveStableAccessibleNamesInDisplayOrder()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var json = await client.InspectContainerJsonAsync(session, "smoke-container", default);
        var inspect = WslcJson.ParseContainerInspect(json);

        var names = PublishedPortLinkBuilder.Build(inspect, null)
            .Select(candidate => PublishedPortLinksViewModel.RowAccessibleName(
                candidate, LocalizationTests.English))
            .ToArray();

        Assert.Equal(
            ["5432, This container port has no reported host binding.", "80, 127.0.0.1:8080"],
            names);
    }

    [Fact]
    public async Task InspectFixtureAndCopiesRemainSyntheticAndPreserveTheInventoryOracle()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        await client.ReadInventoryAsync(session, default);
        var model = new ContainerDetailsViewModel(LocalizationTests.English,
            token => client.InspectContainerJsonAsync(session, "smoke-container", token));
        await model.LoadAsync(default);

        Assert.True(model.HasInspect);
        Assert.Contains("Name: smoke-web", model.Overview, StringComparison.Ordinal);
        Assert.Contains("State: Running", model.Overview, StringComparison.Ordinal);
        Assert.DoesNotContain("Created: 2026-01-01T00:00:00Z", model.Overview, StringComparison.Ordinal);
        Assert.Contains("User: synthetic-user", model.Overview, StringComparison.Ordinal);
        Assert.Contains("Ports: 5432/tcp, 80/tcp", model.Overview, StringComparison.Ordinal);
        Assert.Equal("SMOKE_TOKEN=<redacted>", model.CopyEnvironmentVariable());
        Assert.Equal(
            $"SMOKE_TOKEN=<redacted>{Environment.NewLine}SMOKE_MODE=<redacted>{Environment.NewLine}" +
            $"SMOKE_ALPHA=<redacted>{Environment.NewLine}SMOKE_BETA=<redacted>{Environment.NewLine}" +
            $"SMOKE_GAMMA=<redacted>{Environment.NewLine}SMOKE_DELTA=<redacted>",
            model.CopyAllEnvironmentVariables());
        Assert.DoesNotContain("synthetic-inspect-secret", model.Json, StringComparison.Ordinal);
        Assert.Contains("<redacted>", model.CopyJson(), StringComparison.Ordinal);
        Assert.DoesNotContain("\\u003C", model.CopyJson(), StringComparison.Ordinal);
        fake.CopyInspectText(model.CopyJson());
        fake.CopyInspectText(model.CopyEnvironmentVariable());
        fake.CopyInspectText(model.CopyAllEnvironmentVariables());
        model.RevealEnvironmentValues();
        Assert.Equal("SMOKE_TOKEN=synthetic-inspect-secret", model.CopyEnvironmentVariable());
        Assert.Contains("synthetic-inspect-secret", model.Json, StringComparison.Ordinal);
        fake.CopyInspectText(model.CopyJson());
        fake.CopyInspectText(model.CopyEnvironmentVariable());
        fake.CopyInspectText(model.CopyAllEnvironmentVariables());
        Assert.Equal("info,containers,images,inspect,copy:json:hidden,copy:variable:hidden,copy:all:hidden," +
            "copy:json:revealed,copy:variable:revealed,copy:all:revealed", fake.Trace);
        Assert.Equal(2, fake.InventoryReads);
        var before = fake.Trace;
        Assert.Throws<InvalidOperationException>(() => fake.CopyInspectText("not-fixture-data"));
        Assert.Equal(before, fake.Trace);

        model.Discard();
        await model.LoadAsync(default);
        Assert.False(model.EnvironmentValuesRevealed);
        Assert.Equal("SMOKE_TOKEN=<redacted>", model.CopyEnvironmentVariable());
        await Assert.ThrowsAsync<WslcCommandException>(() => client.ReadInventoryAsync(session, default));
        Assert.Equal(3, fake.InventoryReads);
    }

    [Fact]
    public void ContainerDetailsHarnessPinsCriticalInspectAssertions()
    {
        var harness = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var details = FunctionBody(harness, "function Assert-ContainerDetails {");
        var dialog = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"))
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "if ($schemeText -cne 'HTTP') {\n" +
            "            throw 'Published ports did not default the browser URL scheme to http.'\n" +
            "        }",
            details, StringComparison.Ordinal);
        Assert.Contains(
            "$hidden.Contains('synthetic-inspect-secret') -or\n" +
            "            $hidden.Contains('\\u003C') -or $hidden.Contains('\\u003E')",
            details, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.SetToolTip(ContainerDetailsReveal, null);",
            dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsRevealLabelWrapAndCopyVariableAccessKeyArePinned()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var reveal = Assert.Single(dialog.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsReveal");
        Assert.Equal("{x:Bind ViewModel.RevealAccessibleName, Mode=OneWay}",
            (string?)reveal.Attribute("AutomationProperties.Name"));
        var label = Assert.Single(reveal.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsRevealLabel");
        Assert.Equal("Wrap", (string?)label.Attribute("TextWrapping"));
        Assert.Equal("Grid", label.Parent?.Name.LocalName);
        Assert.Equal("*", (string?)Assert.Single(label.Parent!.Descendants(presentation + "ColumnDefinition"),
            column => (string?)column.Attribute("Width") == "*").Attribute("Width"));
        var actionRow = Assert.IsAssignableFrom<XElement>(reveal.Parent);
        Assert.Equal("Grid", actionRow.Name.LocalName);
        Assert.Equal(
            ["*", "Auto"],
            actionRow.Element(presentation + "Grid.ColumnDefinitions")!
                .Elements(presentation + "ColumnDefinition")
                .Select(column => (string?)column.Attribute("Width")));
        Assert.Equal("Stretch", (string?)reveal.Attribute("HorizontalAlignment"));

        var copyVariable = Assert.Single(dialog.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsCopyVariable");
        Assert.Equal("V", (string?)copyVariable.Attribute("AccessKey"));
    }

    [Fact]
    public async Task NativeSmokeRevealLabelProbeRejectsSingleLineClipping()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-NativeSmokeTextLayoutProbe"],
            """
            $status = 'NativeSmokeTextLayout;NaturalWidth=240;RenderedWidth=240;IsTextTrimmed=False;RasterizationScale=1'
            try {
                Assert-NativeSmokeTextLayoutProbe $status 190 1 'Reveal label'
                $singleRejected = $false
            } catch {
                $singleRejected = $true
            }

            $naturalStatus = 'NativeSmokeTextLayout;NaturalWidth=240;RenderedWidth=190;IsTextTrimmed=False;RasterizationScale=1'
            try {
                Assert-NativeSmokeTextLayoutProbe $naturalStatus 190 1 'Reveal label'
                $naturalRejected = $false
            } catch {
                $naturalRejected = $true
            }
            Assert-NativeSmokeTextLayoutProbe $naturalStatus 190 2 'Reveal label'
            $wrappedAccepted = $true

            $scaledStatus = 'NativeSmokeTextLayout;NaturalWidth=240;RenderedWidth=240;IsTextTrimmed=False;RasterizationScale=1.5'
            try {
                Assert-NativeSmokeTextLayoutProbe $scaledStatus 285 1 'Reveal label at 150%'
                $scaledRejected = $false
            } catch {
                $scaledRejected = $true
            }

            Assert-NativeSmokeTextLayoutProbe $scaledStatus 360 2 'Reveal label'
            $scaledAccepted = $true

            $trimmedStatus = $scaledStatus.Replace('False', 'True')
            try {
                Assert-NativeSmokeTextLayoutProbe $trimmedStatus 360 1 'Trimmed label'
                $trimmedRejected = $false
            } catch {
                $trimmedRejected = $true
            }

            [pscustomobject]@{
                SingleRejected = $singleRejected
                NaturalRejected = $naturalRejected
                WrappedAccepted = $wrappedAccepted
                ScaledRejected = $scaledRejected
                ScaledAccepted = $scaledAccepted
                TrimmedRejected = $trimmedRejected
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Reveal label probe failed: {run.Output}\n{run.Error}");
        var json = run.Output.ReplaceLineEndings("\n").Split('\n').Last(line => line.StartsWith('{'));
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.GetProperty("SingleRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("NaturalRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("WrappedAccepted").GetBoolean());
        Assert.True(document.RootElement.GetProperty("ScaledRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("ScaledAccepted").GetBoolean());
        Assert.True(document.RootElement.GetProperty("TrimmedRejected").GetBoolean());
    }

    [Fact]
    public async Task TextLayoutWidthMismatchDiagnosticUsesInvariantNumericOutputInBothHosts()
    {
        var pwsh = FindExecutableOnPath("pwsh.exe");
        Assert.False(string.IsNullOrWhiteSpace(pwsh), "pwsh.exe is required for the both-host harness diagnostic test.");

        var hosts = new[]
        {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            pwsh!
        };

        foreach (var host in hosts)
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Assert-NativeSmokeTextLayoutProbe"],
                """
                $status = 'NativeSmokeTextLayout;NaturalWidth=175;RenderedWidth=150;IsTextTrimmed=False;RasterizationScale=1.25'
                try {
                    Assert-NativeSmokeTextLayoutProbe $status 200 1 'UI text label' 'TextAutomationId' 'UI text name'
                    'THROW=FALSE'
                } catch {
                    'THROW=TRUE'
                }
                """,
                hostExecutable: host);

            Assert.True(run.ExitCode == 0, $"{Path.GetFileName(host)} width probe failed: {run.Output}\n{run.Error}");
            Assert.Contains("THROW=TRUE", run.Output, StringComparison.Ordinal);
            Assert.Contains(
                "TextLayoutWidthFailed; UIAWidthPixels=200.000; UIAScale=1.250; UIAWidthDip=160.000; NaturalWidthDip=175.000; RenderedWidthDip=150.000; DeltaDip=10.000; ToleranceDip=2.000; UIASource=BoundingRectangle.Width; RenderedSource=NativeSmoke.ItemStatus",
                run.Error,
                StringComparison.Ordinal);
            Assert.DoesNotContain("Name=", run.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("Label=", run.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("AutomationId=", run.Error, StringComparison.Ordinal);
        }

        var source = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"),
            new System.Text.UTF8Encoding(false)).ReplaceLineEndings("\n");
        var probe = FunctionBody(source, "function Assert-NativeSmokeTextLayoutProbe(");
        Assert.Contains("[string]::Format(", probe, StringComparison.Ordinal);
        Assert.Contains("ToleranceDip={6:F3}", probe, StringComparison.Ordinal);
        Assert.DoesNotContain("\"TextLayoutWidthFailed; Label=", probe, StringComparison.Ordinal);

        var wait = source.IndexOf(
            "$null = Wait-ForUi { $element = By-Id 'ConnectButton'; $element -and $element.Current.IsEnabled } 'canceled connection'",
            StringComparison.Ordinal);
        Assert.True(wait >= 0, "The canceled Connection wait should keep the same timeout assertion.");
        Assert.Contains(
            "Write-ConnectButtonMissDiagnostic",
            source.Substring(wait, 240),
            StringComparison.Ordinal);
        var diagnostic = FunctionBody(source, "function Write-ConnectButtonMissDiagnostic");
        Assert.Contains("PodWinForeground=$podWinForeground", diagnostic, StringComparison.Ordinal);
        Assert.Contains("TopLevelPopupCount=$topLevelPopupCount", diagnostic, StringComparison.Ordinal);
        Assert.Contains("ConnectButtonFound=$connectFound", diagnostic, StringComparison.Ordinal);
        Assert.Contains("WindowState=$windowState", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("Current.Name", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("Current.AutomationId", diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsHarnessChecksPublishedPortAccessibleNamesInOrder()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var details = FunctionBody(source, "function Assert-ContainerDetails {");
        var overview = details.IndexOf("'synthetic structured overview'", StringComparison.Ordinal);
        var assertion = details.IndexOf("$unboundExplanation = 'This container port has no reported host binding.'",
            StringComparison.Ordinal);
        var logs = details.IndexOf("Select-DialogTab 'ContainerDetailsLogsTab'", StringComparison.Ordinal);

        Assert.True(overview >= 0 && assertion > overview && logs > assertion,
            "The published-port names must be checked while the Overview section is loaded, before the Logs tab.");
        Assert.Contains(
            "$value = Wait-InViewport { By-Id $valueId } \"$valueId structured overview value\"",
            details, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-VisibleBounds $overview", details, StringComparison.Ordinal);
        Assert.Contains("$publishedPortList = Wait-ForUi { By-Id 'PublishedPortCandidates' }",
            details, StringComparison.Ordinal);
        // The rows are ListView items; their template has no RadioButton, so a RadioButton query never matches.
        Assert.Contains(
            "[System.Windows.Automation.ControlType]::ListItem)", details, StringComparison.Ordinal);
        Assert.Contains(
            "$publishedPortList.FindAll(\n                        [System.Windows.Automation.TreeScope]::Children,",
            details, StringComparison.Ordinal);
        Assert.DoesNotContain("ControlType]::RadioButton", details, StringComparison.Ordinal);
        Assert.Contains("Get-RowTexts $_", details, StringComparison.Ordinal);
        Assert.Contains("$actualPublishedPortNames = @($publishedPortRows", details, StringComparison.Ordinal);
        Assert.Contains("$script:publishedPortStable", details, StringComparison.Ordinal);
        Assert.Contains("'two published-port rows with stable bounds'", details, StringComparison.Ordinal);
        Assert.Contains("if ($rowIndex -eq 0) { $expectedTexts = @('5432', $unboundExplanation) }",
            details, StringComparison.Ordinal);
        Assert.Contains("else { $expectedTexts = @('80', '127.0.0.1:8080') }",
            details, StringComparison.Ordinal);
        Assert.Contains("$joinedText = $visibleTexts -join ', '", details, StringComparison.Ordinal);
        Assert.Contains("$joinedMatchesName = [string]::Equals", details, StringComparison.Ordinal);
        Assert.Contains("$visibleTexts -contains ':'", details, StringComparison.Ordinal);
        Assert.Contains("PublishedPortTextsFailed; Row=$rowIndex; Actual=", details, StringComparison.Ordinal);
        Assert.Contains("PublishedPortTextsFailed", details, StringComparison.Ordinal);
        Assert.Contains(
            "[Console]::Error.WriteLine(\"PublishedPortNamesFailed; Actual=$($actualPublishedPortNames -join ' / '); " +
            "Expected=$($expectedPublishedPortNames -join ' / '); Visible=$($publishedPortRowTexts -join '; ')\")",
            details, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"Published-port row UIA names were '$($actualPublishedPortNames",
            details, StringComparison.Ordinal);
        Assert.Contains(
            "PASS: published-port rows expose the unbound explanation once and a host binding, with matching UIA names '$($actualPublishedPortNames -join ' / ')'.",
            details, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.SelectionPattern]::Pattern, [ref]$selectionPattern",
            details, StringComparison.Ordinal);
        Assert.Contains("$selectionPattern.Current.GetSelection()", details, StringComparison.Ordinal);
        Assert.Contains("$schemePicker.GetCurrentPattern(\n                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)",
            details, StringComparison.Ordinal);
        Assert.Contains("$expandPattern.Collapse()", details, StringComparison.Ordinal);
        Assert.DoesNotContain("$detailsTabs = Wait-ForUi", details, StringComparison.Ordinal);

        var strip = FunctionBody(source, "function Assert-DetailTabStrip(");
        Assert.Contains("$tabs.Current.ControlType -eq [System.Windows.Automation.ControlType]::Group",
            strip, StringComparison.Ordinal);
        Assert.Contains("$items.Count -eq $TabIds.Count", strip, StringComparison.Ordinal);
        Assert.Contains("DetailTabStripFailed; Label=$Label; TabsId=$TabsId", strip, StringComparison.Ordinal);
        Assert.Contains("$missingIds.Count -eq 0", strip, StringComparison.Ordinal);
        Assert.Contains("$dialogParts = Get-DialogParts", strip, StringComparison.Ordinal);
        Assert.Contains("Test-ElementWithin $tabs $dialogParts.Root", strip, StringComparison.Ordinal);
        Assert.Contains("$dialogParts.Root.FindAll(", strip, StringComparison.Ordinal);
        Assert.DoesNotContain("$window.FindAll(", strip, StringComparison.Ordinal);
        Assert.Contains("if (-not (Test-UiElementUnavailable $_.Exception)) { throw }",
            strip, StringComparison.Ordinal);

        var geometry = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("Overview = @('PublishedPortSchemePicker')",
            geometry, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsHarnessRequiresTheExactShippedTabSetInBothJourneys()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var details = FunctionBody(source, "function Assert-ContainerDetails {");
        var geometry = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        const string expectedCall =
            "Assert-DetailTabStrip 'Container details' 'ContainerDetailsTabs' " +
            "@('Overview', 'Inspect', 'Logs' | ForEach-Object { \"ContainerDetails${_}Tab\" })";

        Assert.Contains(expectedCall, details, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-DetailTabStrip 'Container details' 'ContainerDetailsTabs' $containerTabIds",
            geometry, StringComparison.Ordinal);
        Assert.Contains(
            "Overview = @('PublishedPortSchemePicker')\n" +
            "        Inspect = @('ContainerDetailsReveal', 'ContainerDetailsCopyJson', 'ContainerDetailsCopyVariable', 'ContainerDetailsCopyAll')\n" +
            "        Logs = @('ContainerLogsOptions', 'ContainerLogsSearch', 'ContainerLogsFollowPrompt')",
            geometry, StringComparison.Ordinal);
        var strip = FunctionBody(source, "function Assert-DetailTabStrip(");
        Assert.Contains("$items.Count -eq $TabIds.Count", strip, StringComparison.Ordinal);
        Assert.Contains("$orderedIdsMatch = $itemIds.Count -eq $TabIds.Count",
            strip, StringComparison.Ordinal);
        Assert.Contains(
            "for ($index = 0; $orderedIdsMatch -and $index -lt $TabIds.Count; $index++)",
            strip, StringComparison.Ordinal);
        Assert.Matches(
            @"\$orderedIdsMatch = \[string\]::Equals\(\s*" +
            @"\$itemIds\[\$index\], \$TabIds\[\$index\], \[StringComparison\]::Ordinal\)",
            strip);
        Assert.Contains(
            "$missingIds.Count -eq 0 -and $orderedIdsMatch -and\n" +
            "                    -not $hasSectionClose",
            strip, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerDetailsExecTab", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerDetailsStatsTab", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerDetailsFilesTab", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetailTabStripReacquiresDialogAndRetriesOnlyAnimationUnavailableReads()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-DetailTabStrip", "Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:tabsReads = 0
            $script:partsReads = 0
            $script:tabFinds = 0
            $script:root = [pscustomobject]@{}
            $script:root | Add-Member ScriptMethod FindAll { @( [pscustomobject]@{} ) }
            $script:items = @(
                [pscustomobject]@{ Current = [pscustomobject]@{ AutomationId = 'One' } },
                [pscustomobject]@{ Current = [pscustomobject]@{ AutomationId = 'Two' } })
            $script:tabs = [pscustomobject]@{}
            $script:tabs | Add-Member NoteProperty Current -Value $null
            $script:tabs | Add-Member ScriptMethod FindAll {
                $script:tabFinds++
                @($script:items)
            }
            $script:tabs | Add-Member ScriptMethod FindFirst { $null }

            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 8; $attempt++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                throw 'Fake UI poll exhausted.'
            }
            function By-Id([string] $Id) {
                $script:tabsReads++
                $script:tabs.Current = [pscustomobject]@{
                    IsOffscreen = $script:tabsReads -eq 1
                    ControlType = [System.Windows.Automation.ControlType]::Group
                }
                $script:tabs
            }
            function Get-DialogParts {
                $script:partsReads++
                if ($script:partsReads -eq 1) {
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                [pscustomobject]@{ Root = $script:root }
            }
            function Test-ElementWithin($Child, $Root) { $true }
            function Assert-VisibleBounds($Element, $Span, [string] $Description) { }
            $script:phase = 'fake'
            $script:window = [pscustomobject]@{ Current = [pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1000, 1000)
            } }

            $state = Assert-DetailTabStrip 'Fake details' 'Tabs' @('One', 'Two')

            function Get-DialogParts {
                throw [InvalidOperationException]::new('not animation')
            }
            $unexpectedThrown = $false
            try {
                Assert-DetailTabStrip 'Broken details' 'Tabs' @('One', 'Two')
            } catch [InvalidOperationException] {
                $unexpectedThrown = $true
            }
            [pscustomobject]@{
                TabsReads = $script:tabsReads
                PartsReads = $script:partsReads
                UnexpectedThrown = $unexpectedThrown
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Detail tab-strip probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("TabsReads").GetInt32() >= 4);
        Assert.True(document.RootElement.GetProperty("PartsReads").GetInt32() >= 2);
        Assert.True(document.RootElement.GetProperty("UnexpectedThrown").GetBoolean());
    }

    [Fact]
    public void SmokeFixtureIsExcludedFromReleaseAndStore()
    {
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(
            AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        foreach (var fake in new[] { "NativeSmokeRuntime.cs", "NativeSmokeSandboxServices.cs", "NativeSmokePseudoLocale.cs", @"DirectStartup\NativeSmokeStartup.cs" })
        {
            var exclusion = Assert.Single(project.Descendants("Compile"),
                element => (string?)element.Attribute("Remove") == fake);
            Assert.Equal("'$(Configuration)' != 'NativeSmoke'", (string?)exclusion.Parent!.Attribute("Condition"));
        }
        Assert.Contains(project.Descendants("Error"), element => (string?)element.Attribute("Condition") ==
            "'$(Configuration)' == 'NativeSmoke' and '$(PodWinChannel)' != 'Direct'");
    }

    [Fact]
    public void DetailsClipboardSubstitutionIsCompileTimeOnly()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"));
        Assert.Matches(@"#if PODWIN_UI_SMOKE\s+NativeSmokeRuntime.Instance.CopyInspectText\(getText\(\)\);\s+" +
            @"return true;\s+#else\s+return ClipboardCopy.TryCopy\(WindowsClipboardWriter.Instance, getText,\s+" +
            @"ClipboardCopy.ForInspect\(\)\);\s+#endif", source);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"NativeSmokeRuntime\."));
    }

    [Fact]
    public async Task SettingsAreIsolatedAndCanceledCallsDoNotDispatch()
    {
        var fake = new NativeSmokeRuntime();
        await fake.SaveAsync(new(Appearance.Dark), CancellationToken.None);
        Assert.Equal(Appearance.Dark, (await fake.LoadAsync(CancellationToken.None)).Settings.Appearance);
        Assert.Equal(Appearance.System, (await new NativeSmokeRuntime().LoadAsync(CancellationToken.None)).Settings.Appearance);
        await Assert.ThrowsAsync<OperationCanceledException>(() => fake.RunAsync(["info", "--format", "json"], new(true)));
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task PrerequisiteGateIsReadyWithoutProbingAndCancellationRecordsNothing()
    {
        var fake = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => fake.CheckAsync(RuntimeOperation.Discover, new(true)));
        Assert.Equal("", fake.Trace);
        var report = await fake.CheckAsync(RuntimeOperation.Logs, CancellationToken.None);
        Assert.True(report.IsReady);
        Assert.Empty(report.Issues);
        Assert.Equal("gate:Logs", fake.Trace);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task GatedCompositionMatchesTheNativeOracleTrace()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var model = new MainViewModel(client, NullLogger<MainViewModel>.Instance, LocalizationTests.English, fake);
        await model.DiscoverCommand.ExecuteAsync(null);
        const string startup = "gate:Discover,info";
        Assert.Equal(startup, fake.Trace);
        var session = Assert.Single(model.Environment!.Sessions);

        var dialogs = new ScriptedDialogs(false, true);
        var connection = new ConnectionService(client, dialogs, fake);
        Assert.Null(await connection.ConnectAsync(session, CancellationToken.None));
        Assert.Equal(startup, fake.Trace);
        Assert.Equal(0, fake.InventoryReads);

        Assert.NotNull(await connection.ConnectAsync(session, CancellationToken.None));
        const string connected = startup + ",gate:Inventory,info,containers,images";
        Assert.Equal(connected, fake.Trace);
        Assert.Equal(2, fake.InventoryReads);

        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => connection.RefreshAsync(session, CancellationToken.None));
        Assert.Equal(5, failure.ExitCode);
        Assert.Equal(connected + ",gate:Inventory,info,containers-fail", fake.Trace);
        Assert.Equal(3, fake.InventoryReads);
        Assert.Equal(2, dialogs.Prompts);
    }

    [Fact]
    public async Task PrerequisiteRetryBlocksDiscoveryThenRecoversThroughTheProductionCommand()
    {
        var fake = new NativeSmokeRuntime(prerequisiteRetry: true);
        var model = new MainViewModel(new WslcClient(fake), NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, fake);
        await model.DiscoverCommand.ExecuteAsync(null);
        var startupEnvironment = model.Environment;
        Assert.NotNull(startupEnvironment);
        Assert.Equal(new RuntimeSession(69, "UI smoke"), Assert.Single(startupEnvironment.Sessions));
        const string startup = "gate:Discover,info";
        Assert.Equal(startup, fake.Trace);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.False(model.Discovery.HasHelpLink);

        var failure = await Assert.ThrowsAsync<RuntimePrerequisiteException>(
            () => model.DiscoverCommand.ExecuteAsync(null));
        Assert.Equal(PrerequisiteFailure.PlatformMissing, Assert.Single(failure.Report.Issues).Failure);
        Assert.Null(model.Environment);
        Assert.True(model.Discovery.IsError);
        Assert.Equal("Prerequisites need attention", model.Discovery.Title);
        var row = Assert.Single(model.Discovery.Checklist);
        Assert.Equal(PrerequisiteFailure.PlatformMissing, row.Failure);
        Assert.Equal("Virtual Machine Platform is missing", row.Title);
        Assert.Equal("Needs attention", row.Status);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.Equal("Microsoft WSL setup", model.Discovery.HelpLabel);
        Assert.Equal(DiscoveryNotice.WslInstallUri, model.Discovery.HelpUri);
        const string blocked = startup + ",gate:Discover,prerequisite:PlatformMissing";
        Assert.Equal(blocked, fake.Trace);
        Assert.Equal(0, fake.InventoryReads);

        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.NotNull(model.Environment);
        Assert.NotSame(startupEnvironment, model.Environment);
        Assert.Equal(new RuntimeSession(69, "UI smoke"), Assert.Single(model.Environment.Sessions));
        Assert.False(model.Discovery.IsError);
        Assert.Equal("Choose an existing session", model.Discovery.Title);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.False(model.Discovery.HasHelpLink);
        Assert.Equal(blocked + ",gate:Discover,info", fake.Trace);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task PrerequisiteRetryIsOptInAndEachInstanceHasItsOwnOneShotSequence()
    {
        var first = new NativeSmokeRuntime(prerequisiteRetry: true);
        var second = new NativeSmokeRuntime(prerequisiteRetry: true);
        var normal = new NativeSmokeRuntime();
        foreach (var fake in new[] { first, second })
        {
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => fake.CheckAsync(RuntimeOperation.Discover, new(true)));
            Assert.Empty(fake.Trace);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => fake.CheckAsync(RuntimeOperation.Discover, new(true)));
            Assert.Equal("gate:Discover", fake.Trace);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
            var blocked = await fake.CheckAsync(RuntimeOperation.Discover, default);
            Assert.Equal(PrerequisiteFailure.PlatformMissing, Assert.Single(blocked.Issues).Failure);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
            Assert.Equal("gate:Discover,gate:Inventory,gate:Discover,prerequisite:PlatformMissing," +
                "gate:Discover,gate:Discover", fake.Trace);
            Assert.Equal(0, fake.InventoryReads);
        }
        for (var attempt = 0; attempt < 4; attempt++)
            Assert.True((await normal.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
        Assert.Equal("gate:Discover,gate:Discover,gate:Discover,gate:Discover", normal.Trace);
    }

    [Fact]
    public async Task Arm64ScenarioUsesThePrerequisiteReasonWithoutDispatchingRuntimeReads()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.Arm64Argument]);

        var report = await fake.CheckAsync(RuntimeOperation.Discover, CancellationToken.None);

        Assert.Equal(PrerequisiteFailure.UnsupportedArchitecture, Assert.Single(report.Issues).Failure);
        Assert.Equal("gate:Discover,prerequisite:UnsupportedArchitecture", fake.Trace);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public void Arm64HarnessUsesAnIsolatedNativeSmokeArgumentAndChecksEveryPage()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.Arm64Argument}'";
        Assert.Contains(argument, source, StringComparison.Ordinal);
        Assert.Contains("Assert-Arm64Journey", source, StringComparison.Ordinal);
        Assert.Contains(
            "Wait-VisiblePageContent $pageName $page[1]",
            source,
            StringComparison.Ordinal);
        var journey = FunctionBody(source.ReplaceLineEndings("\n"), "function Assert-Arm64Journey {");
        Assert.Contains("Wait-VisiblePageContent $pageName $page[1]", journey,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$element = Wait-InViewport {", journey,
            StringComparison.Ordinal);
        foreach (var action in new[]
        {
            "ContainersConnectSession", "ImagesConnectSession", "VolumesConnectSession",
            "NetworksConnectSession", "AgentMcpEnable"
        })
            Assert.Contains(action, source, StringComparison.Ordinal);
        Assert.Contains("@('NavigateAgentSandboxes', 'AgentSandboxesPageReady', 'AgentMcpEnable',",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("AgentMcpConnectSession", journey, StringComparison.Ordinal);
        Assert.Contains("Limits", source, StringComparison.Ordinal);
        Assert.Contains("prerequisite:UnsupportedArchitecture", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PrerequisiteRetryHarnessUsesTheFixtureArgumentOnlyAfterCompiledPreflight()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        source = source.ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.PrerequisiteRetryArgument}'";
        Assert.Contains("if ($PrerequisiteRetry) { " + argument + " }", source, StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
        Assert.Contains("if ($PrerequisiteRetry) {\n        $phase = 'prerequisite failure and retry'\n" +
            "        Assert-PrerequisiteRetry\n        return\n    }",
            source.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        var normalized = source.ReplaceLineEndings("\n");
        Assert.Contains("without the legacy single-cause NoticeHelpLink", normalized, StringComparison.Ordinal);
        Assert.Contains("keyboard\nactivation of Check again for prerequisites", normalized, StringComparison.Ordinal);
        Assert.Contains("clears the checklist, and restores Discover without opening a help link",
            normalized, StringComparison.Ordinal);
        Assert.Contains("blocked prerequisites still exposed ContainersConnectSession",
            normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ImagesConnectSession", normalized, StringComparison.Ordinal);
        Assert.Contains("VolumesConnectSession", normalized, StringComparison.Ordinal);
        Assert.Contains("expected at least 12 DIP", normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("the recovered first-run setup card", normalized, StringComparison.Ordinal);
        Assert.Contains("the recovered setup card replacing the Containers Connect action",
            normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-ForUi { By-Id 'ContainersConnectSession' } 'recovered Containers Connect action'",
            normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert-DisabledButton 'RefreshButton' 'Discovery recovery connected a session.'",
            normalized, StringComparison.Ordinal);
        Assert.DoesNotContain("Retry discovery stays available", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainersHarnessAcceptsOnlyVisiblePageOrSingleShellCta()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var helper = FunctionBody(source, "function Wait-VisiblePageContent(");
        Assert.Contains("Scroll-ElementIntoView $pageReady", helper,
            StringComparison.Ordinal);
        Assert.Contains("Get-ViewportChain $pageReady", helper, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $candidateBounds $chain.Rect", helper,
            StringComparison.Ordinal);
        Assert.Contains("sentinelDeadline", helper, StringComparison.Ordinal);
        Assert.Contains("cardDeadline", helper, StringComparison.Ordinal);
        Assert.Contains("'FirstRunSetupCard', 'RuntimeUnavailableActions'", helper,
            StringComparison.Ordinal);
        Assert.Contains("did not become visible after its bounded scroll attempt", helper,
            StringComparison.Ordinal);
        Assert.Contains("if (By-Id 'ContainersConnectSession')", helper,
            StringComparison.Ordinal);
        Assert.Contains("'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton'",
            helper, StringComparison.Ordinal);
        Assert.Contains("MEASURED:", helper, StringComparison.Ordinal);

        var pseudo = FunctionBody(source, "function Assert-PseudoLocaleJourney(");
        var accessKeys = FunctionBody(source,
            "function Assert-AccessKeyTipsOnEveryDestination(");
        var arm64 = FunctionBody(source, "function Assert-Arm64Journey {");
        Assert.Contains("Wait-VisiblePageContent $destination $readyId", pseudo,
            StringComparison.Ordinal);
        Assert.Contains("Wait-VisiblePageContent $expected[0] $expected[1]", accessKeys,
            StringComparison.Ordinal);
        Assert.Contains("Wait-VisiblePageContent $pageName $page[1]", arm64,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task MaximizedPaneGapUsesTheTextScaledOpenPaneWidth()
    {
        var script = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "$paneEdgeDip = $paneRect.Left / $scale.Rasterization +",
            script, StringComparison.Ordinal);
        Assert.Contains(
            "(Get-NavigationPaneOpenWidth $scale.Text)",
            script, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$paneEdgeDip = $paneRect.Left / $scale.Rasterization + 220",
            script, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-NavigationPaneOpenWidth"],
            """
            [pscustomobject]@{
                Text100 = Get-NavigationPaneOpenWidth 1
                Text150 = Get-NavigationPaneOpenWidth 1.5
                Text200 = Get-NavigationPaneOpenWidth 2
            } | ConvertTo-Json -Compress
            """);
        Assert.True(run.ExitCode == 0,
            $"Navigation pane width probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(220, document.RootElement.GetProperty("Text100").GetDouble());
        Assert.Equal(270, document.RootElement.GetProperty("Text150").GetDouble());
        Assert.Equal(320, document.RootElement.GetProperty("Text200").GetDouble());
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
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
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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

    [Fact]
    public void ResolvesRequestedNativeSmokeLanguage()
    {
        Assert.Null(NativeSmokeRuntime.ResolveLanguageOverride([]));
        Assert.Equal("es-ES", NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-language=es-ES"]));
        Assert.Equal("fr-FR", NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-language", "fr-FR"]));
        Assert.Equal("qps-ploc", NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-pseudo-locale"]));
        Assert.Equal("qps-ploc", NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-pseudo-locale", "--native-smoke-language=qps-ploc"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-pseudo-locale", "--native-smoke-language=en-US"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-language"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.ResolveLanguageOverride(
            ["--native-smoke-language="]));
    }

    [Fact]
    public void StartupHarnessPreservesLanguageForEveryMode()
    {
        var script = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var language = script.IndexOf(
            "\" --native-smoke-language=$Language\"", StringComparison.Ordinal);
        var launch = script.IndexOf("$process = Invoke-StartupProcess $startInfo",
            StringComparison.Ordinal);
        Assert.True(language >= 0 && language < launch);

        var launchArguments = script[language..launch];
        foreach (var argument in new[]
        {
            "--native-smoke-offscreen-placement",
            "--native-smoke-consent-preview",
            "--native-smoke-update-restart",
            "--native-smoke-update-restart-failure"
        })
        {
            Assert.Contains($"($startInfo.Arguments + ' {argument}').Trim()",
                launchArguments, StringComparison.Ordinal);
        }
        Assert.Contains(
            "\" --native-smoke-crash-preview=$($CrashPreview.ToLowerInvariant())\").Trim()",
            launchArguments, StringComparison.Ordinal);
    }

    [Fact]
    public void PseudoLocaleIsNativeSmokeOnlyAndAppliedBeforeAnyUi()
    {
        var project = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        Assert.Contains(@"<Target Name=""GeneratePodWinPseudoLocale"" BeforeTargets=""PrepareForBuild"" Condition=""'$(Configuration)' == 'NativeSmoke'""",
            project, StringComparison.Ordinal);
        Assert.Contains(@"Strings\qps-ploc\**", project, StringComparison.Ordinal);
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "Program.cs")).ReplaceLineEndings("\n");
        Assert.Matches(@"InitializeComWrappers\(\);\s+#if PODWIN_UI_SMOKE\s+NativeSmokePseudoLocale\.ApplyFromArguments\(Environment\.GetCommandLineArgs\(\)\);\s+#endif", program);
        Assert.Equal("--native-smoke-pseudo-locale", NativeSmokeRuntime.PseudoLocaleArgument);
        Assert.Equal("--native-smoke-language", NativeSmokeRuntime.LanguageArgument);
        Assert.Equal("qps-ploc", NativeSmokeRuntime.PseudoLocaleTag);

        var script = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var argument =
            $"$startInfo.Arguments = ($startInfo.Arguments + ' {NativeSmokeRuntime.PseudoLocaleArgument}').Trim()";
        var preflight = script.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = script.IndexOf(argument, StringComparison.Ordinal);
        var launch = script.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
        Assert.Contains(
            "[ValidatePattern('^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$')]\n    [string] $Language,",
            script, StringComparison.Ordinal);
        Assert.Contains(
            "\" --native-smoke-language=$Language\"",
            script, StringComparison.Ordinal);
        Assert.Contains("Assert-LanguageResources $Language", script, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue -Name 'ShellPageTitle.Text' -Language $Language",
            script, StringComparison.Ordinal);
        Assert.Contains("$marker = '^\\[.+~\\]$'", script, StringComparison.Ordinal);
        Assert.Contains("if ($item.Current.Name -notmatch $marker -or $item.Current.Name -ne $pseudoLabel)", script, StringComparison.Ordinal);
        Assert.Contains("$settledTitle.Current.Name -notmatch $marker", script, StringComparison.Ordinal);
        var journey = FunctionBody(script, "function Assert-PseudoLocaleJourney(");
        Assert.Contains(
            "Containers = 'FirstRunSetupCard'; Images = 'ImagesEmptyStateTitle'",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("AgentMcpStatus", journey, StringComparison.Ordinal);
        Assert.Contains("Settings = 'SettingsAppearancePicker'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Containers = 'ContainerInventory'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Images = 'ImageInventory'", journey, StringComparison.Ordinal);
        Assert.Contains("$control.Current.Name -notmatch $marker", journey, StringComparison.Ordinal);
        Assert.Contains("$destination -ne 'AgentSandboxes'", journey, StringComparison.Ordinal);
        Assert.Contains("InfoBar-Message 'AgentMcpState' 'NativeSmoke: listener unavailable (fake only).'",
            journey, StringComparison.Ordinal);
        Assert.Contains("PseudoKeyControlFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-PseudoLocaleImageEnvironmentFit", journey, StringComparison.Ordinal);

        var imageEnvironment = FunctionBody(script, "function Assert-PseudoLocaleImageEnvironmentFit {");
        Assert.Contains("By-Id 'ImageDetailsEnvironmentList'", imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImageDetailsEnvironmentValue'", imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $masked $list.Current.BoundingRectangle",
            imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("$masked = Wait-InViewport", imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("the Image details Reveal control in qps-ploc", imageEnvironment,
            StringComparison.Ordinal);
        Assert.Contains("$reveal = Wait-InViewport", imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("MEASURED: qps-ploc image environment masked bounds", imageEnvironment,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"/root/data[@name='SensitiveValueRedacted']/value\"",
            imageEnvironment, StringComparison.Ordinal);
        Assert.Contains(
            "'PATH=' + (& (Join-Path $PSScriptRoot 'New-PseudoLocale.ps1') -Text $redactedResource)",
            imageEnvironment, StringComparison.Ordinal);
        Assert.Contains(
            "$value.Current.Name -ceq $expectedMaskedName",
            imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $revealed $list.Current.BoundingRectangle",
            imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("$revealedHeight -le $maskedHeight",
            imageEnvironment, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Name 'PATH=", imageEnvironment, StringComparison.Ordinal);
        Assert.DoesNotContain("<redacted>", imageEnvironment, StringComparison.Ordinal);

        var agentSandboxes = FunctionBody(script, "function Assert-AgentSandboxesJourney {");
        Assert.Contains("Get-ResourceValue 'AgentSandboxCaptionDeadline'", agentSandboxes,
            StringComparison.Ordinal);
        Assert.Contains("$captionFormat = Get-ExpectedUiText (Get-ResourceValue 'AgentSandboxCaptionDeadline')",
            agentSandboxes, StringComparison.Ordinal);
        Assert.Contains("$captionFormat.IndexOf('{0}', [StringComparison]::Ordinal)",
            agentSandboxes, StringComparison.Ordinal);
        Assert.Contains("$_.Current.Name.StartsWith($captionPrefix, [StringComparison]::Ordinal)",
            agentSandboxes, StringComparison.Ordinal);
        Assert.DoesNotContain("StartsWith('TTL ends '", agentSandboxes, StringComparison.Ordinal);
        var alignment = FunctionBody(script, "function Assert-ContainerOverviewAlignment {");
        Assert.Contains("ContainerDetailsRuntimeImageLabel_Name", alignment,
            StringComparison.Ordinal);
        Assert.Contains("ContainerDetailsNetworkingMountsLabel_Ports", alignment,
            StringComparison.Ordinal);
        Assert.Contains(
            "$labelLefts.Add($label.Current.BoundingRectangle.Right)",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$valueLefts.Add($value.Current.BoundingRectangle.Right)",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$labelLefts.Add($label.Current.BoundingRectangle.Left)",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$valueLefts.Add($value.Current.BoundingRectangle.Left)",
            alignment, StringComparison.Ordinal);
        Assert.Contains("PropertyGridAlignmentFailed", alignment, StringComparison.Ordinal);
        var containerPseudo = FunctionBody(
            script, "function Assert-PseudoLocaleContainerDetails {");
        Assert.Contains("Get-PseudoText", containerPseudo, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerOverviewAlignment", containerPseudo,
            StringComparison.Ordinal);
        Assert.Contains("pseudo-details-overview", containerPseudo, StringComparison.Ordinal);
        Assert.Contains("pseudo-details-inspect", containerPseudo, StringComparison.Ordinal);
        Assert.Contains(
            "if ($PseudoLocale) { Assert-PseudoLocaleContainerDetails }",
            script, StringComparison.Ordinal);
        var guidePseudo = FunctionBody(script, "function Assert-PseudoLocaleUserGuide {");
        Assert.Contains("Getting started", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("Monospace = '%LOCALAPPDATA%'", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("pseudo-user-guide", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("pseudo-user-guide-code", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("Assert-PseudoLocaleUserGuide", journey, StringComparison.Ordinal);

        var resize = FunctionBody(script, "function Assert-ContainersToolbarHeightResize");
        Assert.Contains("Wait-ContainersToolbarScrollState $false", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-ContainersToolbarScrollState $true", resize, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $setupCard", resize, StringComparison.Ordinal);
        Assert.Contains("expected exactly one accent action", resize, StringComparison.Ordinal);
        Assert.Contains("Get-WindowMonitorWorkRectangle $process.MainWindowHandle", resize, StringComparison.Ordinal);
        Assert.Contains(
            "Get-HeightOnlyResizePlan $work.Top $work.Bottom $original.Top $original.Height 200",
            resize, StringComparison.Ordinal);
        Assert.Contains("if (-not $resizePlan.CanResize)", resize, StringComparison.Ordinal);
        Assert.Contains("Write-Host $resizePlan.SkipMessage", resize, StringComparison.Ordinal);
        var skipMessage = resize.IndexOf("Write-Host $resizePlan.SkipMessage", StringComparison.Ordinal);
        Assert.True(skipMessage >= 0 &&
            resize.IndexOf("\n        return", skipMessage, StringComparison.Ordinal) == skipMessage +
                "Write-Host $resizePlan.SkipMessage".Length,
            "the height-only resize skip branch must return immediately after reporting the skip");
        var expandedResize = resize.IndexOf(
            "$transform.Resize($original.Width, $expandedHeight)", StringComparison.Ordinal);
        Assert.True(
            resize.IndexOf("Get-WindowMonitorWorkRectangle $process.MainWindowHandle",
            StringComparison.Ordinal) < expandedResize,
            "the monitor work-area guard must run before the height-only resize");
        Assert.True(
            resize.IndexOf(
                "Get-HeightOnlyResizePlan $work.Top $work.Bottom $original.Top $original.Height 200",
                StringComparison.Ordinal) < expandedResize &&
            skipMessage < expandedResize,
            "the height-only resize plan and skip guard must run before the resize");
        var plan = FunctionBody(script, "function Get-HeightOnlyResizePlan(");
        Assert.Contains("SKIP: Containers height-only resize does not fit in the monitor work area;",
            plan, StringComparison.Ordinal);
        Assert.Contains("$expandedHeight = $resizePlan.TargetHeight", resize, StringComparison.Ordinal);
        Assert.Contains("Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the setup card'",
            resize, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-VisibleBounds $emptyState", resize, StringComparison.Ordinal);
        Assert.True(expandedResize >= 0, "the height-only resize must use the planned target height");
        Assert.Contains("$transform.Resize($original.Width, $original.Height)", resize, StringComparison.Ordinal);
        Assert.Contains(
            "PASS: Containers controls viewport is not capped at the minimum height; the setup card is the single CTA surface.",
            resize, StringComparison.Ordinal);
        Assert.Contains(
            "Containers controls viewport uncapped after height-only growth to {0:F0}px; width stayed {1:F0}px; VerticallyScrollable=False.",
            resize, StringComparison.Ordinal);
        Assert.Contains(
            "PASS: Containers controls viewport stays uncapped after height restoration to {0:F0}px; the setup card remains the single CTA surface; VerticallyScrollable=False.",
            resize, StringComparison.Ordinal);
        var restoration = resize.IndexOf(
            "$transform.Resize($original.Width, $original.Height)", StringComparison.Ordinal);
        Assert.True(
            resize.IndexOf("By-Id 'FirstRunSetupCard'", restoration,
            StringComparison.Ordinal) > restoration &&
            resize.IndexOf("Assert-VisibleBounds $restoredCard", restoration,
            StringComparison.Ordinal) > restoration,
            "the restored window must re-check that the first-run card is the single surface");
        Assert.Contains("Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the restored setup card'",
            resize, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-VisibleBounds $restoredEmptyState", resize, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainersToolbarHeightResize", journey, StringComparison.Ordinal);
        Assert.Contains("$accentActions = @(@(", resize, StringComparison.Ordinal);
        Assert.Contains("Where-Object { $_ -and $_.Current.IsEnabled }", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("-not $_.Current.IsOffscreen", resize, StringComparison.Ordinal);
        Assert.Contains("ScrollIntoView()", resize, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $action $window.Current.BoundingRectangle 'first-run setup accent action'",
            resize, StringComparison.Ordinal);
        Assert.DoesNotContain("$baselineViewport", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("$expandedViewport", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("$restoredViewport", resize, StringComparison.Ordinal);
    }

    [Fact]
    public void Arm64JourneySkipsHiddenComposeDestination()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-Arm64Journey {");

        Assert.DoesNotContain("'NavigateCompose'", journey, StringComparison.Ordinal);
        Assert.Contains("'NavigateAgentSandboxes'", journey, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 1032, 36, 960, 200, false)]
    [InlineData(0, 2160, 36, 960, 200, true)]
    [InlineData(0, 1196, 36, 960, 200, true)]
    [InlineData(0, 2160, -10, 960, 200, false)]
    [InlineData(0, 2160, 36, 960, 50, true)]
    [InlineData(-1080, -48, -1044, 960, 200, false)]
    public async Task ContainersHeightOnlyResizePlanFitsTheCurrentMonitorWorkArea(
        int workTop, int workBottom, int windowTop, int originalHeight, int growth, bool canResize)
    {
        var body = $"""
            Get-HeightOnlyResizePlan {workTop} {workBottom} {windowTop} {originalHeight} {growth} |
                ConvertTo-Json -Compress
            """;
        var run = await RunExtractedHarnessFunctionsAsync(["Get-HeightOnlyResizePlan"], body);

        Assert.True(run.ExitCode == 0, $"Height-only resize plan failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(canResize, document.RootElement.GetProperty("CanResize").GetBoolean());
        Assert.Equal(originalHeight + growth,
            document.RootElement.GetProperty("RequiredHeight").GetDouble());
        Assert.Equal(originalHeight + growth,
            document.RootElement.GetProperty("TargetHeight").GetDouble());
        Assert.Equal(workBottom - workTop,
            document.RootElement.GetProperty("WorkAreaHeight").GetDouble());
        if (canResize)
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("SkipMessage").ValueKind);
        else
        {
            var skipMessage = document.RootElement.GetProperty("SkipMessage").GetString();
            var workAreaHeight = workBottom - workTop;
            var requiredHeight = originalHeight + growth;
            var expected = $"SKIP: Containers height-only resize does not fit in the monitor work area; " +
                $"work-area top={workTop:F0}px; bottom={workBottom:F0}px; height={workAreaHeight:F0}px; " +
                $"window top={windowTop:F0}px; original height={originalHeight:F0}px; " +
                $"required height={requiredHeight:F0}px.";
            Assert.Equal(expected, skipMessage);
            Assert.DoesNotContain("{", skipMessage);
        }
    }

    [Fact]
    public void PseudoLocaleGeneratorPreservesPlaceholdersAndAccessKeys()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PseudoLocale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "Resources.resw");
            var output = Path.Combine(directory, "out", "Resources.resw");
            File.WriteAllText(source, "<?xml version=\"1.0\" encoding=\"utf-8\"?><root>" +
                "<data name=\"A.Text\" xml:space=\"preserve\"><value>Open {0} as {1:X8} now</value></data>" +
                "<data name=\"A.AccessKey\" xml:space=\"preserve\"><value>O</value></data></root>");
            var script = Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "New-PseudoLocale.ps1");
            for (var run = 0; run < 2; run++)
            {
                var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
                    @"WindowsPowerShell\v1.0\powershell.exe")) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
                    "-Source", source, "-Output", output })
                {
                    start.ArgumentList.Add(argument);
                }
                using var process = System.Diagnostics.Process.Start(start)!;
                var error = process.StandardError.ReadToEnd();
                Assert.True(process.WaitForExit(60_000), "The generator did not finish.");
                Assert.True(process.ExitCode == 0, error);
                if (run == 0) { Assert.Equal(["A.Text", "A.AccessKey"], XDocument.Load(output).Root!.Elements("data").Select(d => (string)d.Attribute("name")!)); }
            }

            var data = XDocument.Load(output).Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
            var text = data["A.Text"];
            Assert.StartsWith("[", text, StringComparison.Ordinal);
            Assert.EndsWith("~]", text, StringComparison.Ordinal);
            Assert.Contains("{0}", text, StringComparison.Ordinal);
            Assert.Contains("{1:X8}", text, StringComparison.Ordinal);
            Assert.True(text.Length >= "Open {0} as {1:X8} now".Length * 1.2);
            Assert.Equal("O", data["A.AccessKey"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SecondInstanceHarnessUsesTheFixedKeyOnlyAfterCompiledPreflight()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.SingleInstanceArgument}'";
        Assert.Contains("if ($SecondInstance) { " + argument + " }", source, StringComparison.Ordinal);
        Assert.Equal(1, source.Split(argument).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
        Assert.Contains("if ($SecondInstance) {\n        $phase = 'second launch redirection'\n" +
            "        Assert-SecondInstance\n        return\n    }", source, StringComparison.Ordinal);

        var functionStart = source.IndexOf("function Assert-SecondInstance {", StringComparison.Ordinal);
        Assert.True(functionStart >= 0);
        var functionEnd = source.IndexOf("\nfunction ", functionStart + 1, StringComparison.Ordinal);
        Assert.True(functionEnd > functionStart);
        var body = source[functionStart..functionEnd];

        // The secondary PID is polled for visible top-level windows until it exits cleanly.
        Assert.Contains("Initialize-WindowOwnershipProbe", body, StringComparison.Ordinal);
        var visibility = FunctionBody(source, "function Initialize-WindowOwnershipProbe {");
        Assert.Contains("EnumWindows", visibility, StringComparison.Ordinal);
        Assert.Contains("GetWindowThreadProcessId", visibility, StringComparison.Ordinal);
        Assert.Contains("IsWindowVisible", visibility, StringComparison.Ordinal);
        Assert.Contains("GetWindowRect", visibility, StringComparison.Ordinal);
        Assert.Contains("bounds.Right > bounds.Left && bounds.Bottom > bounds.Top", visibility,
            StringComparison.Ordinal);
        var firstVisibleCheck = body.IndexOf(
            "Assert-NoVisibleTopLevelWindow $secondPid", StringComparison.Ordinal);
        var waitForExit = body.IndexOf(
            "if ($script:secondProcess.WaitForExit(50)) {", StringComparison.Ordinal);
        var exitCodeGate = body.IndexOf(
            "if ($secondExitCode -ne 0) { throw 'The second PodWin launch did not exit with code zero.' }", StringComparison.Ordinal);
        var restored = body.IndexOf(
            "$null = Wait-ForUi { $pattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Minimized } " +
            "'the existing window restored by the second launch'", StringComparison.Ordinal);
        var readiness = body.IndexOf("$null = Wait-ForInitialShellReadiness", restored, StringComparison.Ordinal);
        var foreground = body.IndexOf(
            "if (-not $foregroundIsPrimary) {", readiness, StringComparison.Ordinal);
        var capture = body.IndexOf(
            "Save-DetailsScreenshot 'second-launch-exit'", foreground, StringComparison.Ordinal);
        Assert.True(firstVisibleCheck >= 0 && waitForExit > firstVisibleCheck &&
            exitCodeGate > waitForExit && restored > exitCodeGate && readiness > restored &&
            foreground > readiness && capture > foreground);
        Assert.Contains("throw 'The second PodWin launch did not exit with code zero.'\n    }", body, StringComparison.Ordinal);
        Assert.Contains("$pattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)", body,
            StringComparison.Ordinal);
        Assert.Contains("$instances.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundDeclinedSecondInstance;", body,
            StringComparison.Ordinal);
        Assert.Matches(
            @"\(\s*""ForegroundDeclinedSecondInstance;\s*Expected=\$\(\$process\.MainWindowHandle\);\s*" +
            @"Foreground=\$foreground;\s*""\s*\+\s*\r?\n\s*\$foregroundDiagnostics\)",
            body);
        Assert.Contains("DescribeForeground($foreground)", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundPid=", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundProcess=", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundClass=", body, StringComparison.Ordinal);
        Assert.Contains(
            "'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'",
            body, StringComparison.Ordinal);
        Assert.Contains("throw 'The second launch did not make the existing PodWin window foreground.'", body,
            StringComparison.Ordinal);
        Assert.DoesNotContain("SecondInstanceForegroundUnavailable;", body, StringComparison.Ordinal);
        Assert.Contains("$script:secondProcess.Kill()", source, StringComparison.Ordinal);

        var initialReadiness = source.IndexOf("$phase = 'initial shell readiness'", StringComparison.Ordinal);
        var initialWait = source.IndexOf(
            "$null = Wait-ForInitialShellReadiness", initialReadiness, StringComparison.Ordinal);
        var initialCapture = source.IndexOf(
            "Save-DetailsScreenshot '001-environment'", initialWait, StringComparison.Ordinal);
        var environment = source.IndexOf("$phase = 'environment'", initialCapture, StringComparison.Ordinal);
        Assert.True(initialReadiness >= 0 && initialWait > initialReadiness &&
            initialCapture > initialWait && environment > initialCapture);
        var readinessBody = FunctionBody(source, "function Wait-ForInitialShellReadiness {");
        Assert.Contains("Get-InitialShellSnapshot", readinessBody, StringComparison.Ordinal);
        Assert.Contains("TotalMilliseconds -ge 500", readinessBody, StringComparison.Ordinal);
        Assert.Contains("PageTitle bounds, window bounds, and Frame status", readinessBody,
            StringComparison.Ordinal);
        Assert.Contains("Frame=$($ready.FrameWidth)x$($ready.FrameHeight)", readinessBody,
            StringComparison.Ordinal);
        var snapshot = FunctionBody(source, "function Get-InitialShellSnapshot {");
        Assert.Contains("By-Id 'PageTitle'", snapshot, StringComparison.Ordinal);
        Assert.Contains("$window.Current.BoundingRectangle", snapshot, StringComparison.Ordinal);
        Assert.Contains("Frame=(?<Width>", snapshot, StringComparison.Ordinal);
        Assert.Contains("$frameWidth -le 0 -or $frameHeight -le 0", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Id 'PageContent'", snapshot, StringComparison.Ordinal);

        var activation = SourceTree.Read(@"src\PodWin.App\WindowActivation.cs").ReplaceLineEndings("\n");
        var readyStart = activation.IndexOf("internal bool MarkReady()", StringComparison.Ordinal);
        var readyEnd = activation.IndexOf("internal void Close()", readyStart, StringComparison.Ordinal);
        Assert.True(readyStart >= 0 && readyEnd > readyStart, "WindowActivation.MarkReady() was not found.");
        var markReady = activation[readyStart..readyEnd];
        Assert.Contains("activate!();", markReady, StringComparison.Ordinal);
        Assert.DoesNotContain("Queue();", markReady, StringComparison.Ordinal);

        var app = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupSources", "App.xaml.cs")).ReplaceLineEndings("\n");
        var restore = app.IndexOf("await primaryWindow.RestorePlacementAsync();", StringComparison.Ordinal);
        var ready = app.IndexOf("activation.MarkReady();", restore, StringComparison.Ordinal);
        Assert.True(restore >= 0 && ready > restore);
    }

    [Theory]
    [InlineData("OwnedSession")]
    [InlineData("OwnedStartFailure")]
    [InlineData("LateTermination")]
    [InlineData("ConsentPreview")]
    [InlineData("UpdateRestart")]
    [InlineData("UpdateRestartFailure")]
    public void OwnedSessionHarnessUsesTheFixtureArgumentOnlyAfterCompiledPreflight(string switchName)
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        var constant = switchName switch
        {
            "OwnedSession" => NativeSmokeRuntime.OwnedSessionArgument,
            "OwnedStartFailure" => NativeSmokeRuntime.OwnedStartFailureArgument,
            "LateTermination" => NativeSmokeRuntime.LateTerminationArgument,
            "ConsentPreview" => NativeSmokeRuntime.ConsentPreviewArgument,
            "UpdateRestart" => NativeSmokeRuntime.UpdateRestartArgument,
            "UpdateRestartFailure" => NativeSmokeRuntime.UpdateRestartFailureArgument,
            _ => throw new ArgumentOutOfRangeException(nameof(switchName)),
        };
        var preservesEarlierArguments = switchName is
            "ConsentPreview" or "UpdateRestart" or "UpdateRestartFailure";
        var argument = preservesEarlierArguments
            ? $"$startInfo.Arguments = ($startInfo.Arguments + ' {constant}').Trim()"
            : $"$startInfo.Arguments = '{constant}'";
        Assert.Contains($"if (${switchName})", source, StringComparison.Ordinal);
        Assert.Contains(argument, source, StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
    }

    [Fact]
    public void LateTerminationHarnessRequiresTheClosedWarningAndStoppedProjection()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-LateTermination {");
        const string noticeClosed = "$noticeClosed -and";
        const string unknownWarningClosed =
            "-not (Test-ShellNotice $noticeTitle $unknownText)";
        const string stoppedNoticeClosed =
            "-not (Test-ShellNotice $noticeTitle $stoppedText)";

        Assert.Equal(2, body.Split(noticeClosed).Length - 1);
        Assert.Equal(2, body.Split(unknownWarningClosed).Length - 1);
        Assert.Equal(2, body.Split(stoppedNoticeClosed).Length - 1);
        Assert.Contains(
            "$unknownPhaseDeadline = [DateTime]::UtcNow.AddSeconds(20)",
            body, StringComparison.Ordinal);
        Assert.Equal(7,
            body.Split("Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline").Length - 1);
        Assert.Contains(
            "$status -and $status.Current.Name -ceq $stoppedGuidance -and",
            body, StringComparison.Ordinal);
        Assert.Contains("-not (Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')",
            body, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName $stoppedStatus", body, StringComparison.Ordinal);
        Assert.Contains(
            "$unknownStatus = (Get-ResourceValue 'SessionStatusConnectedUnknown') -f 'PodWin session'",
            body, StringComparison.Ordinal);
        Assert.Contains("$stoppedBadge = Get-ResourceValue 'SessionStatusStoppedStale'",
            body, StringComparison.Ordinal);
        Assert.Contains("$stoppedBadgeName = (Get-ResourceValue 'SessionCapabilityBadgeName') -f $stoppedBadge, (Get-ResourceValue 'SessionCapabilityOwned')",
            body, StringComparison.Ordinal);
        Assert.Contains("$element -and $element.Current.Name -ceq $stoppedBadgeName", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "LateTerminationStoppedFailed; NoticeOpen=$noticeOpen; NoticeSeverity=$noticeSeverity; " +
            "Status=$statusStopped; TerminateVisible=$terminateVisible; Recovery=$recoveryPresent",
            body, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $terminateTrace", body, StringComparison.Ordinal);
        Assert.Contains("Close-SessionFlyout", body, StringComparison.Ordinal);
        Assert.Contains("Find-RowByText $staleList $longStaleName", body, StringComparison.Ordinal);
        Assert.Equal(2, body.Split("*last-known snapshot; stale*").Length - 1);
        Assert.Contains("$inspectorName.Current.Name -cne $longStaleName", body, StringComparison.Ordinal);
        Assert.Contains(
            "Select-Navigation 'NavigateContainers' 'Containers after late owned-session termination'",
            body, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ContainersStaleSnapshotWarning'", body, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'containers-stale-banner'", body,
            StringComparison.Ordinal);
        Assert.Contains("SetScrollPercent", body, StringComparison.Ordinal);
        Assert.Contains(
            "Select-Navigation 'NavigateContainers' \"stale Containers in $theme\"",
            body, StringComparison.Ordinal);
        Assert.Contains("containers-stale-selected-$($theme.ToLowerInvariant())", body,
            StringComparison.Ordinal);
        Assert.Contains("containers-stale-recycled-$($theme.ToLowerInvariant())", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "'Container states may no longer be active.'",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultHarnessPinsTheOnPageRefreshFailureInfoBarName()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var failedRefresh = source.IndexOf(
            "$phase = 'failed refresh retains stale inventory'", StringComparison.Ordinal);
        var retainedRows = source.IndexOf(
            "Write-Host 'PASS: failed refresh is visible, retains stale rows, and disables logs.'",
            failedRefresh, StringComparison.Ordinal);

        Assert.True(failedRefresh >= 0);
        Assert.True(retainedRows > failedRefresh);
        var body = source[failedRefresh..retainedRows];
        Assert.Contains(
            "$title -and $title.Current.Name -eq 'Containers'",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "-not [string]::IsNullOrWhiteSpace($warning.Current.Name)",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$warning.Current.Name.StartsWith(\n                'Last refresh failed'",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void StoppedConnectedOwnerMarksTheContainerSnapshotStaleWithoutReading()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var method = Regex.Match(source,
            @"(?ms)^    private void ReportSessionFlow\(SessionLaunchFlowState state\).*?^    \}");

        Assert.True(method.Success);
        Assert.Contains("state == SessionLaunchFlowState.Stopped", method.Value,
            StringComparison.Ordinal);
        Assert.Contains("connectedSession is { } session", method.Value,
            StringComparison.Ordinal);
        Assert.Contains("session == sessionFlow.Target", method.Value,
            StringComparison.Ordinal);
        Assert.Contains(
            "viewModel.Containers.MarkSessionStopped(DateTimeOffset.Now);",
            method.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Read", method.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Refresh", method.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearConnection", method.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void LateTerminationFixturePinsPopulatedScrollableStaleRows()
    {
        var source = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            """ownedScenarioMode == NativeSmokeOwnedScenario.LateTermination""",
            source, StringComparison.Ordinal);
        Assert.Contains(
            """-with-a-deliberately-long-name-for-stale-inspector-wrapping""",
            source, StringComparison.Ordinal);
        Assert.Contains("? lateTerminationContainers", source, StringComparison.Ordinal);
    }

    [Fact]
    public void LargeInventoryHarnessPinsReachableMultiSelection()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains(".AddToSelection()", body, StringComparison.Ordinal);
        Assert.Contains(
            "if ($selectionCount.Current.Name -cne '2 selected') {",
            body, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ContainerSelectionCount'", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagesHarnessPinsPseudoLocaleMenuFocusAndSingleLineHeaders()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var pseudo = FunctionBody(source, "function Assert-PseudoLocaleImageEnvironmentFit {");
        Assert.Contains("$smokeRow = Get-SelectionItemFromAncestor", pseudo, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'pseudo image details' 'ImagesRowActions_' -OpenerPrefix -GoneId 'ImageDetailsTabs'",
            pseudo, StringComparison.Ordinal);
        Assert.Contains("PASS: qps-ploc Image details opened from the row menu, closed, and restored focus to its row menu button.",
            pseudo, StringComparison.Ordinal);

        var headers = FunctionBody(source, "function Assert-ImageHeaderSingleLine(");
        Assert.Contains("$singleLineMaxDip = 24 * $HeaderScale.Text", headers,
            StringComparison.Ordinal);
        Assert.Contains("Where-Object { $_.Value -gt $singleLineMaxDip }", headers,
            StringComparison.Ordinal);
        Assert.Contains("if ($wrapped.Count -gt 0)", headers, StringComparison.Ordinal);
        Assert.Contains("throw \"Images headers exceeded one caption line:", headers,
            StringComparison.Ordinal);
        Assert.Contains("MEASURED: Images headers single-line limit=", headers,
            StringComparison.Ordinal);
        Assert.Contains("PASS: every ImagesColumn header rendered on one line within the caption-line height limit.",
            headers, StringComparison.Ordinal);
        var alignment = FunctionBody(source, "function Assert-InventoryHeaderColumnsAligned(");
        Assert.Equal(1, alignment.Split("Get-NativeScale").Length - 1);
        Assert.Contains("Assert-ImageHeaderSingleLine $imageHeaderLineHeights $headerScale",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$imageHeaderLineHeights[$column.Header] =\n" +
            "                $headerBounds.Height / $headerScale.Rasterization",
            alignment, StringComparison.Ordinal);

        var large = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains("Assert-PinnedInventory 'Images' 'ImageInventoryHeader' 'ImageInventory'",
            large, StringComparison.Ordinal);
        Assert.Contains("Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader'", source,
            StringComparison.Ordinal);
    }
    [Fact]
    public void ImagePullHarnessPinsSignpostBoundsAndCapture()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains("Wait-ForUi { By-Id 'ImagePullSignpost' }", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body,
            @"Wait-ForUi \{ By-Id 'ImagePullSignpost' \}", RegexOptions.CultureInvariant));
        Assert.Contains("$dialogCardBounds = $dialogParts.Host.Current.BoundingRectangle",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("$dialogParts.Root.Current.BoundingRectangle", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-VisibleBounds $signpost $dialogCardBounds 'the image pull signpost in the dialog card' -UseRoundingTolerance",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$overlaps = Assert-ImagePullSignpostNoOverlap `\n" +
            "        $signpostBounds $referenceBounds $reviewBounds $closeBounds",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "overlaps=$($overlaps.Reference),$($overlaps.Review),$($overlaps.Close).",
            body, StringComparison.Ordinal);
        Assert.Contains("MEASURED: image pull signpost card=$dialogCardBounds;", body,
            StringComparison.Ordinal);
        Assert.Contains("PASS: image pull signpost is fully inside the dialog card and does not overlap the reference box or dialog buttons.",
            body, StringComparison.Ordinal);
        Assert.Contains("uniqueTops.Count -lt 2", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body,
            @"Save-DetailsScreenshot 'image-pull-signpost'", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("Save-DetailsScreenshot 'image-pull-signpost-light'", body,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$overlapsReference =",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("$overlapsButtons =",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImagePullHarnessPinsRealOverlapCallByAst()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePullSignpostNoOverlap"],
            """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $journey = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Assert-ImagePullJourney'
            }, $true)
            if (-not $journey) { throw 'Assert-ImagePullJourney was not found.' }
            $assignments = @($journey.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $node.Left.Extent.Text -ceq '$overlaps'
            }, $true))
            if ($assignments.Count -ne 1) {
                throw "Expected one overlap result assignment, found $($assignments.Count)."
            }
            $commands = @($assignments[0].Right.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Assert-ImagePullSignpostNoOverlap'
            }, $true))
            if ($commands.Count -ne 1) {
                throw "Expected the real overlap call, found $($commands.Count)."
            }
            $members = @($journey.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.MemberExpressionAst] -and
                    $node.Expression.Extent.Text -ceq '$overlaps'
            }, $true) | ForEach-Object { $_.Member.Value } | Sort-Object)
            [pscustomobject]@{
                Arguments = @($commands[0].CommandElements | Select-Object -Skip 1 |
                    ForEach-Object { $_.Extent.Text })
                Members = $members
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull overlap AST pin failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
            ["$signpostBounds", "$referenceBounds", "$reviewBounds", "$closeBounds"],
            document.RootElement.GetProperty("Arguments").EnumerateArray()
                .Select(value => value.GetString()));
        Assert.Equal(
            ["Close", "Reference", "Review"],
            document.RootElement.GetProperty("Members").EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Fact]
    public async Task ImagePullHarnessPinsVisibleBoundsToleranceDelegationByAst()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-VisibleBounds", "Test-BoundsInViewport", "Test-RectInside"],
            """
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $visible = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Test-VisibleBounds'
            }, $true)
            if (-not $visible) { throw 'Test-VisibleBounds was not found.' }
            $commands = @($visible.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Test-BoundsInViewport'
            }, $true))
            if ($commands.Count -ne 1) {
                throw "Expected one bounds helper call, found $($commands.Count)."
            }
            $returns = @($visible.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.ReturnStatementAst]
            }, $true) | ForEach-Object { $_.Extent.Text } | Sort-Object)
            [pscustomobject]@{
                Arguments = @($commands[0].CommandElements | Select-Object -Skip 1 |
                    ForEach-Object { $_.Extent.Text })
                Returns = $returns
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Visible bounds delegation AST pin failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
            ["$bounds", "$ViewportRect", "-UseRoundingTolerance:$UseRoundingTolerance"],
            document.RootElement.GetProperty("Arguments").EnumerateArray()
                .Select(value => value.GetString()));
        Assert.Equal(
            ["return $false", "return Test-BoundsInViewport $bounds $ViewportRect -UseRoundingTolerance:$UseRoundingTolerance"],
            document.RootElement.GetProperty("Returns").EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Fact]
    public async Task ImagePullSignpostRoundingToleranceRejectsOutsideBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-BoundsInViewport", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $card = [System.Windows.Rect]::new(685, 411, 549, 150)
            [pscustomobject]@{
                OnePixelStrict = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(686, 534, 549, 16)) $card
                OnePixelTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(686, 534, 549, 16)) $card -UseRoundingTolerance
                TwoPixelsRightTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(687, 534, 549, 16)) $card -UseRoundingTolerance
                TwoPixelsBottomTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(685, 545, 549, 18)) $card -UseRoundingTolerance
                EmptyStrict = Test-BoundsInViewport ([System.Windows.Rect]::Empty) $card
                EmptyTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::Empty) $card -UseRoundingTolerance
                InsideStrict = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(685, 534, 549, 16)) $card
                InsideTolerant = Test-BoundsInViewport `
                    ([System.Windows.Rect]::new(685, 534, 549, 16)) $card -UseRoundingTolerance
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull tolerance behavior failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("OnePixelStrict").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OnePixelTolerant").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TwoPixelsRightTolerant").GetBoolean());
        Assert.False(document.RootElement.GetProperty("TwoPixelsBottomTolerant").GetBoolean());
        Assert.False(document.RootElement.GetProperty("EmptyStrict").GetBoolean());
        Assert.False(document.RootElement.GetProperty("EmptyTolerant").GetBoolean());
        Assert.True(document.RootElement.GetProperty("InsideStrict").GetBoolean());
        Assert.True(document.RootElement.GetProperty("InsideTolerant").GetBoolean());
    }

    [Fact]
    public async Task ImagePullSignpostOverlapGuardRejectsSyntheticIntersection()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePullSignpostNoOverlap"],
            """
            Add-Type -AssemblyName WindowsBase
            $cases = @(
                @(
                    [System.Windows.Rect]::new(0, 0, 10, 10),
                    [System.Windows.Rect]::new(5, 5, 10, 10),
                    [System.Windows.Rect]::new(20, 20, 10, 10),
                    [System.Windows.Rect]::new(30, 30, 10, 10)),
                @(
                    [System.Windows.Rect]::new(0, 0, 10, 10),
                    [System.Windows.Rect]::new(20, 20, 10, 10),
                    [System.Windows.Rect]::new(5, 5, 10, 10),
                    [System.Windows.Rect]::new(30, 30, 10, 10)),
                @(
                    [System.Windows.Rect]::new(0, 0, 10, 10),
                    [System.Windows.Rect]::new(20, 20, 10, 10),
                    [System.Windows.Rect]::new(30, 30, 10, 10),
                    [System.Windows.Rect]::new(5, 5, 10, 10)))
            $caught = @()
            foreach ($case in $cases) {
                try {
                    Assert-ImagePullSignpostNoOverlap $case[0] $case[1] $case[2] $case[3] |
                        Out-Null
                    $caught += '<none>'
                }
                catch {
                    $caught += $_.Exception.Message
                }
            }
            [pscustomobject]@{ Caught = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull overlap guard failed: {run.Output}\n{run.Error}");
        Assert.Contains(
            "Image pull signpost overlaps dialog content: reference=True; review=False; close=False.",
            run.Output, StringComparison.Ordinal);
        Assert.Contains(
            "Image pull signpost overlaps dialog content: reference=False; review=True; close=False.",
            run.Output, StringComparison.Ordinal);
        Assert.Contains(
            "Image pull signpost overlaps dialog content: reference=False; review=False; close=True.",
            run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImagePullSignpostOverlapGuardRejectsEmptyBounds()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePullSignpostNoOverlap"],
            """
            Add-Type -AssemblyName WindowsBase
            $empty = [System.Windows.Rect]::Empty
            $valid = [System.Windows.Rect]::new(0, 0, 10, 10)
            $cases = @(
                @($empty, $valid, $valid, $valid),
                @($valid, $empty, $valid, $valid),
                @($valid, $valid, $empty, $valid),
                @($valid, $valid, $valid, $empty))
            $caught = @()
            foreach ($case in $cases) {
                try {
                    Assert-ImagePullSignpostNoOverlap $case[0] $case[1] $case[2] $case[3] |
                        Out-Null
                    $caught += '<none>'
                }
                catch {
                    $caught += $_.Exception.Message
                }
            }
            [pscustomobject]@{ Caught = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image pull empty bounds guard failed: {run.Output}\n{run.Error}");
        foreach (var name in new[] { "signpost", "reference", "review", "close" })
            Assert.Contains(
                $"Image pull signpost overlap check requires positive {name} bounds.",
                run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImageHeaderGuardRejectsSyntheticWrappedHeader()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImageHeaderSingleLine"],
            """
            try {
                Assert-ImageHeaderSingleLine `
                    ([ordered]@{ Repository = 19.0; Actions = 24.1 }) `
                    ([pscustomobject]@{ Text = 1.0 })
                $caught = '<none>'
            }
            catch {
                $caught = $_.Exception.Message
            }
            [pscustomobject]@{ Caught = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Image header guard failed: {run.Output}\n{run.Error}");
        Assert.Contains("MEASURED: Images headers single-line limit=24 DIP;", run.Output,
            StringComparison.Ordinal);
        Assert.Contains(
            "Images headers exceeded one caption line: Actions=24.1DIP; limit=24 DIP.",
            run.Output, StringComparison.Ordinal);
    }
    [Fact]
    public void ImagePullHarnessPinsTruthfulContainersStaleWarning()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains(
            "Select-Navigation 'NavigateContainers' 'Containers after owned image pull'",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$containersStale = Get-ExpectedUiText (Get-ResourceValue 'ContainersStaleSnapshotAfterPull')",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$pullStaleWarning.Current.Name.StartsWith($containersStalePrefix,",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "if ([string]::IsNullOrWhiteSpace($pullStaleWarning.Current.Name))",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Select-Navigation 'NavigateContainers' 'Containers after owned image pull'\n" +
            "    Select-Navigation",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessPinsTheSelectedContainerName()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("$inspectorName.Current.Name -ne 'smoke-web'", body, StringComparison.Ordinal);
        Assert.Contains("foreach ($actionId in 'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerClearSelection')",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("Visible-Name 'Selected: smoke-web'", body, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessMeasuresTheListAndInspectorViewportsPrecisely()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-DialogGeometryJourney {");

        Assert.Contains(
            "Get-ContainerInventoryScrollEvidence $status",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Rect]::Intersect($rowRect, $chain.Rect)",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "Test-ContainerRowFitDecision",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$innerScrollPattern.Current.VerticallyScrollable",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$viewportHeightDip -lt $requiredHeight",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$requiredHeight = [Math]::Max($headerHeight + $rowHeightDip, 92)",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "[Math]::Ceiling($innerViewportRect.Height / $rowScale.Rasterization)",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$inspectorTopElement = Wait-ForUi { By-Id 'ContainerInspectorId' }",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$inspector = Wait-ForUi { By-Id 'ContainerInspector' }",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$inspectorHeight = [Math]::Max(0, $visibleBottom - $visibleTop)",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("$($viewportHeightDip:F1)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("$($inspectorHeight:F1)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectedOwnerJourneysUseHealthyFooterAndStaleStoppedProjection()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        var altF4 = FunctionBody(source, "function Assert-AltF4CloseJourney {");

        Assert.Contains("Assert-FooterSnapshotText 'Owned'", owned, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-FooterSnapshotText 'Default'", owned, StringComparison.Ordinal);
        Assert.DoesNotContain("footer snapshot reads connected", owned, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session'",
            owned, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session' $true",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'Alt+F4 stopped owned session' $true",
            altF4, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName 'Session stopped (connection stale)'",
            altF4, StringComparison.Ordinal);
        var stoppedFlyout = FunctionBody(source, "function Assert-StoppedOwnedSessionFlyout(");
        Assert.Contains("-Present 'ObserveOwnedSessionButton', 'DisconnectButton'",
            stoppedFlyout, StringComparison.Ordinal);
        Assert.Contains("-Absent 'TerminateOwnedSessionButton', 'DiscoverButton'",
            stoppedFlyout, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagePullJourneyDisconnectsBeforeDiscoveringTheExternalSession()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");

        var disconnect = journey.IndexOf(
            "Invoke-Button 'DisconnectButton'", StringComparison.Ordinal);
        var discover = journey.IndexOf("Invoke-Button 'DiscoverButton'", StringComparison.Ordinal);
        Assert.True(disconnect >= 0 && discover > disconnect,
            "the connected owner must be explicitly detached before Discover becomes available");
        Assert.Contains(
            "Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning')",
            journey, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultJourneyOpensTheExternalNetworksSessionFlyoutFromTheEmptyState()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var phase = source.IndexOf("$script:phase = 'external network session action'", StringComparison.Ordinal);
        var navigation = source.IndexOf("Select-Navigation 'NavigateNetworks'", phase, StringComparison.Ordinal);
        var action = source.IndexOf("Wait-ForUi { By-Id 'NetworksOpenSessionControls' }", navigation, StringComparison.Ordinal);
        var invoke = source.IndexOf("Invoke-Button 'NetworksOpenSessionControls'", action, StringComparison.Ordinal);
        var flyout = source.IndexOf("Find-VisibleSessionFlyoutElement 'SessionFlyout'", invoke, StringComparison.Ordinal);
        var trace = source.IndexOf("Assert-Calls 2 $connectedTrace", flyout, StringComparison.Ordinal);
        var close = source.IndexOf("Close-SessionFlyout", trace, StringComparison.Ordinal);

        Assert.True(phase >= 0 && navigation > phase && action > navigation && invoke > action &&
            flyout > invoke && trace > flyout && close > trace,
            "the external Networks CTA must open and close only the session flyout without dispatch");
        Assert.Contains("foreach ($readId in 'NetworksRead', 'NetworksEmptyStateRead')", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionJourneyDeclinesThenConfirmsTheNetworkReadBeforeTerminate()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains("$startupTrace = if ($Arm64)", source, StringComparison.Ordinal);
        Assert.Contains("'gate:Discover,info'", source, StringComparison.Ordinal);
        Assert.Contains("'gate:Discover,prerequisite:UnsupportedArchitecture'", source,
            StringComparison.Ordinal);
        Assert.Contains("$createTrace = \"$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70\"", source, StringComparison.Ordinal);
        Assert.Contains("$observeTrace = \"$createTrace,info,owned:containers,owned:images,info\"", source, StringComparison.Ordinal);
        Assert.Contains(
            "$ownedConnectTrace = \"$observeTrace,gate:Inventory,info,owned:containers,owned:images\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$rediscoveredTrace = \"$ownedConnectTrace,gate:Discover,info\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$detachedNetworkTrace = \"$rediscoveredTrace,owned:networks,owned:network-inspect\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$ownedReconnectTrace = \"$detachedNetworkTrace,gate:Inventory,info,owned:containers,owned:images\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$networkTrace = \"$ownedReconnectTrace,gate:NetworkInspect,info,owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect\"",
            source, StringComparison.Ordinal);
        Assert.Contains("$terminateTrace = \"$networkTrace,owner:terminate\"", source, StringComparison.Ordinal);
        Assert.Contains(
            "Invoke-Button 'EnvironmentDiscoverButton'", source, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-Calls 0 $rediscoveredTrace", source, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains(
            "[System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("PROCESSOR_ARCHITECTURE", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("PROCESSOR_ARCHITEW6432", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("ARM64 network Delete unavailable reason", journey, StringComparison.Ordinal);

        var initialConnection = journey.IndexOf("'owned connection from OwnedSession'", StringComparison.Ordinal);
        var initialDisconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", initialConnection, StringComparison.Ordinal);
        var networkPhase = journey.IndexOf("$script:phase = 'owned network read'", initialDisconnect, StringComparison.Ordinal);
        var emptyStateRead = journey.IndexOf("Invoke-Button 'NetworksEmptyStateRead'", networkPhase, StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", emptyStateRead, StringComparison.Ordinal);
        var canceled = journey.IndexOf("By-Name 'Network read canceled. No current network inventory is available.'", decline, StringComparison.Ordinal);
        var toolbarRead = journey.IndexOf("Invoke-NamedButton 'Read networks of the owned session'", canceled, StringComparison.Ordinal);
        var confirmButton = journey.IndexOf("Invoke-Button 'PrimaryButton'", toolbarRead, StringComparison.Ordinal);
        var detachedTrace = journey.IndexOf("Assert-Calls 0 $detachedNetworkTrace", confirmButton, StringComparison.Ordinal);
        var reconnect = journey.IndexOf("'owned reconnect consent title'", detachedTrace, StringComparison.Ordinal);
        var connectedRead = journey.IndexOf("'connected network re-read consent title'", reconnect, StringComparison.Ordinal);
        var actions = journey.IndexOf("By-Id 'NetworkActions_0123456789ab'", connectedRead, StringComparison.Ordinal);
        var disabled = journey.IndexOf("$deleteAction.Current.IsEnabled", actions, StringComparison.Ordinal);
        var guardPass = journey.IndexOf("endpoint-bearing owned network read used the mutation inventory path",
            disabled, StringComparison.Ordinal);
        var deleteDialog = journey.IndexOf("Visible-Name 'Delete network podwin-empty?'", guardPass,
            StringComparison.Ordinal);
        var cancel = journey.IndexOf("Invoke-Button 'CloseButton'", deleteDialog, StringComparison.Ordinal);
        var noMutation = journey.IndexOf("Assert-Calls 0 $networkTrace", cancel, StringComparison.Ordinal);
        var finalDisconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", noMutation, StringComparison.Ordinal);
        var terminate = journey.IndexOf("Invoke-Button 'TerminateOwnedSessionButton'", finalDisconnect, StringComparison.Ordinal);
        Assert.True(initialConnection >= 0 && initialDisconnect > initialConnection && networkPhase > initialDisconnect
            && emptyStateRead > networkPhase && decline > emptyStateRead && canceled > decline && toolbarRead > canceled
            && confirmButton > toolbarRead && detachedTrace > confirmButton && reconnect > detachedTrace
            && connectedRead > reconnect && actions > connectedRead && disabled > actions
            && guardPass > disabled && deleteDialog > guardPass && cancel > deleteDialog && noMutation > cancel
            && finalDisconnect > noMutation && terminate > finalDisconnect,
            "the owned journey must prove detached reads, reconnect and re-read, the endpoint guard, and canceled Delete");
        Assert.Contains("endpoint-bearing network action menu closed", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'network-delete-confirm-dark'", journey, StringComparison.Ordinal);
        Assert.Contains("Cancel was default and recorded zero mutations", journey, StringComparison.Ordinal);
        Assert.Contains("SKIP: owned network read and Delete dialog are x64-only on this host.", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("owned:network-remove", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void StoppedSessionJourneysUseBadgesGuidanceAndStateSpecificCloseCopy()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        foreach (var function in new[] {
                 "function Assert-AltF4CloseJourney {",
                 "function Assert-OwnedSessionJourney {",
                 "function Assert-LateTermination {",
                 "function Assert-ImagePullJourney {"
             })
        {
            var journey = FunctionBody(source, function);
            Assert.DoesNotContain("Read-OwnedStatus 'Running'", journey, StringComparison.Ordinal);
            Assert.DoesNotContain("Read-OwnedStatus 'Stopped'", journey, StringComparison.Ordinal);
            Assert.DoesNotContain("Read-OwnedStatus $stoppedText", journey, StringComparison.Ordinal);
        }

        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session'",
            FunctionBody(source, "function Assert-OwnedSessionJourney {"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionExitConsent 'Alt+F4 owned-session exit consent (cancel)'",
            FunctionBody(source, "function Assert-AltF4CloseJourney {"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionExitConsent 'Owned exit consent'",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CloseWithConsentDialogPinsVisibleNonPrimaryOwnerTraceContract()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        var journey = FunctionBody(source, "function Assert-CloseWithDialogJourney {");
        Assert.Contains("Prepare-CloseWithDialogOwnedSession", journey, StringComparison.Ordinal);
        Assert.Contains("Prepare-CloseWithDialogConsentOwner", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-CloseConsentWhileVisible $closePath", journey, StringComparison.Ordinal);
        Assert.Contains("else {\n                    Request-CloseWithDialog $closePath", journey,
            StringComparison.Ordinal);

        var consentOwner = FunctionBody(source, "function Prepare-CloseWithDialogConsentOwner");
        Assert.Contains("Invoke-Button 'PrimaryButton'", consentOwner, StringComparison.Ordinal);
        Assert.Contains("Connected · PodWin session", consentOwner, StringComparison.Ordinal);

        var openDialog = FunctionBody(source, "function Open-CloseWithDialog");
        var consentOpen = openDialog.IndexOf("        'ConsentDialog' {", StringComparison.Ordinal);
        Assert.True(consentOpen >= 0, "The close-with-dialog harness must open a ConsentDialog case.");
        var consentBranchEnd = openDialog.IndexOf("        default {", consentOpen, StringComparison.Ordinal);
        var consentBranch = openDialog[consentOpen..consentBranchEnd];
        Assert.Contains("Invoke-Button 'TerminateOwnedSessionButton'", consentBranch,
            StringComparison.Ordinal);
        Assert.Contains("Visible-Name 'Terminate PodWin (ID 70)?'", consentBranch,
            StringComparison.Ordinal);
        Assert.Contains("Wait-ConsentPrimaryWithoutSessionFlyout", consentBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain("CloseButton", consentBranch, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", consentBranch, StringComparison.Ordinal);

        var journeyConsentLines = string.Join("\n", journey.Split("\n")
            .Where(line => line.Contains("ConsentDialog", StringComparison.Ordinal)));
        Assert.DoesNotContain("CloseButton", journeyConsentLines, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", journeyConsentLines, StringComparison.Ordinal);

        var closeConsent = FunctionBody(source, "function Assert-CloseConsentWhileVisible");
        Assert.DoesNotContain("CloseButton", closeConsent, StringComparison.Ordinal);
        Assert.Contains("ConsentDialog still visible at close time", closeConsent,
            StringComparison.Ordinal);
        Assert.Contains("Get-CloseConsentOwnerTrace", closeConsent, StringComparison.Ordinal);
        Assert.Contains("Assert-CloseConsentOwnerExists $ownerSnapshot.Trace", closeConsent,
            StringComparison.Ordinal);
        Assert.Contains("Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace", closeConsent, StringComparison.Ordinal);
        Assert.Contains("owner trace unchanged", closeConsent, StringComparison.Ordinal);
        Assert.Contains("Invoke-NamedButton 'Release and close'", closeConsent,
            StringComparison.Ordinal);
        var visible = closeConsent.IndexOf("$consent.Current.IsOffscreen", StringComparison.Ordinal);
        var request = closeConsent.IndexOf("Request-CloseWithDialog $ClosePath", StringComparison.Ordinal);
        var unchanged = closeConsent.IndexOf("Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace", StringComparison.Ordinal);
        var release = closeConsent.IndexOf("Invoke-NamedButton 'Release and close'", StringComparison.Ordinal);
        Assert.True(visible >= 0 && visible < request && request < unchanged && unchanged < release,
            "The consent must remain visible at close, be proven unchanged before exit, then close explicitly.");
        var visibleToRequest = closeConsent[visible..request];
        Assert.DoesNotContain("Invoke-", visibleToRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-", visibleToRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("SetFocus", visibleToRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", visibleToRequest, StringComparison.Ordinal);
        var afterRequest = closeConsent[request..];
        Assert.DoesNotContain("$ownerSnapshot =", afterRequest, StringComparison.Ordinal);
        Assert.Contains("\n    Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace", afterRequest,
            StringComparison.Ordinal);

        var watchdog = FunctionBody(source, "function Start-CloseWithDialogWatchdog");
        Assert.Contains("Native smoke failed: watchdog", watchdog, StringComparison.Ordinal);
        Assert.Contains("new Timer(OnElapsed", watchdog, StringComparison.Ordinal);
        Assert.Contains("[PodWinNativeSmoke.CloseWithDialogWatchdog]::new($script:process, $watchdogSeconds)",
            watchdog, StringComparison.Ordinal);
        Assert.Contains("process.StartTime == target.StartTime", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Start-Process", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-Process -Id $PID", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain(" -Name", watchdog, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)Name\s*=", watchdog);
        Assert.DoesNotContain("Get-Process PodWin", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Process.GetProcessesByName", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Process.GetProcesses(", watchdog, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(watchdog, @"\.Kill\s*\("));
        Assert.Contains("killTree.Invoke(target.Process, new object[] { true })", watchdog,
            StringComparison.Ordinal);
        var descendantWalk = CSharpMemberBody(watchdog, "FindDescendants(Target root)");
        var outsideDescendantWalk = watchdog.Replace(descendantWalk, string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Process.GetProcessById", outsideDescendantWalk,
            StringComparison.Ordinal);
        Assert.Single(Regex.Matches(descendantWalk, @"Process\.GetProcessById"));
        Assert.Contains("new Target(Process.GetProcessById(relation.Key), parent)",
            descendantWalk, StringComparison.Ordinal);
        Assert.Contains("child.StartTime <= parent.StartTime", descendantWalk,
            StringComparison.Ordinal);
        Assert.Contains("targetsById.Add(relation.Key, child)", descendantWalk,
            StringComparison.Ordinal);
        var currentKill = CSharpMemberBody(watchdog, "KillIfCurrent(Target target)");
        Assert.Contains("process.StartTime == target.StartTime", currentKill,
            StringComparison.Ordinal);
        Assert.Contains("process.StartTime > target.Parent.StartTime", currentKill,
            StringComparison.Ordinal);
        Assert.Contains("if (-not $isFileEntryPoint)", watchdog, StringComparison.Ordinal);
        Assert.Contains("Write-Warning 'Close-with-dialog watchdog not armed", watchdog,
            StringComparison.Ordinal);
        Assert.Contains("return\n    }", watchdog, StringComparison.Ordinal);
        var dispose = CSharpMemberBody(watchdog, "Dispose()");
        Assert.Contains("lock (sync)\n            {\n                disposed = true;",
            dispose, StringComparison.Ordinal);
        Assert.Contains("timer.Dispose();", dispose, StringComparison.Ordinal);

        var astCheck = """
            param([string] $Path)
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }

            $mainTry = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.TryStatementAst] -and
                    $node.Finally -and
                    $node.Extent.Text.Contains('Start-CloseWithDialogWatchdog')
            }, $true)) | Select-Object -Last 1
            if (-not $mainTry) { throw 'The main try must contain the watchdog trigger.' }
            $starts = @($mainTry.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -eq 'Start-CloseWithDialogWatchdog'
            }, $true))
            $stops = @($mainTry.Finally.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -eq 'Stop-CloseWithDialogWatchdog'
            }, $true))
            if ($starts.Count -ne 1) { throw 'The watchdog trigger must be one executable statement in the main try.' }
            if ($stops.Count -ne 1) { throw 'The watchdog stop must be one executable statement in finally.' }

            $startFunction = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq 'Start-CloseWithDialogWatchdog'
            }, $true)
            $limits = @($startFunction.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $node.Left.Extent.Text -eq '$watchdogSeconds'
            }, $true))
            if ($limits.Count -ne 1 -or
                $limits[0].Right.Extent.Text -ne '[Math]::Max($TimeoutSeconds * 2, $TimeoutSeconds * ($runCount + 2))') {
                throw 'The close-with-dialog watchdog limit expression changed.'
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
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-EncodedCommand");
        start.ArgumentList.Add(Convert.ToBase64String(
            System.Text.Encoding.Unicode.GetBytes($"& {{ {astCheck} }} '{Path.Combine(
                AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1").Replace("'", "''")}'")));
        using var astProcess = System.Diagnostics.Process.Start(start)!;
        var astOutput = astProcess.StandardOutput.ReadToEndAsync();
        var astError = astProcess.StandardError.ReadToEndAsync();
        await astProcess.WaitForExitAsync();
        var astMessage = string.Concat(await astOutput, await astError);
        Assert.True(astProcess.ExitCode == 0, astMessage);

        var trace = FunctionBody(source, "function Get-CloseConsentOwnerTrace");
        Assert.Contains("NativeSmoke;Reads=(?<Reads>\\d+);Trace=(?<Trace>.*);Theme=", trace,
            StringComparison.Ordinal);
        Assert.Contains("Native smoke did not expose the owned-session trace", trace,
            StringComparison.Ordinal);
        Assert.Contains("Reads = [int] $match.Groups['Reads'].Value", trace,
            StringComparison.Ordinal);
        Assert.Contains("Trace = $match.Groups['Trace'].Value", trace, StringComparison.Ordinal);

        var ownerExists = FunctionBody(source, "function Assert-CloseConsentOwnerExists");
        Assert.Contains("@('storage:create', 'owner:create', 'owner:start')", ownerExists,
            StringComparison.Ordinal);
        Assert.Contains("@('owner:terminate', 'owner:release', 'storage:release')", ownerExists,
            StringComparison.Ordinal);
        Assert.Contains("if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -lt 0", ownerExists, StringComparison.Ordinal);
        Assert.Contains("if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -ge 0", ownerExists, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CloseWithDialogWatchdogBehaviorIsSafeOnPowerShellHosts()
    {
        var harnessPath = Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var workerPath = Path.Combine(
            AppContext.BaseDirectory, $"close-watchdog-worker-{Guid.NewGuid():N}.ps1");
        var worker = """
            param(
                [Parameter(Mandatory)] [string] $Harness,
                [Parameter(Mandatory)] [string] $ImplementationPath
            )

            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $Harness, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }

            $definitions = @()
            foreach ($name in @('Start-CloseWithDialogWatchdog', 'Stop-CloseWithDialogWatchdog')) {
                $function = $ast.Find({
                    param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -eq $name
                }, $true)
                if (-not $function) { throw "Could not AST-extract $name." }
                $definitions += $function.Extent.Text
            }

            $parameters = @'
                param(
                    [Parameter(Mandatory)] [ValidateSet('Hang', 'Normal', 'NoFile')] [string] $Mode,
                    [Parameter(Mandatory)] [int] $TargetProcessId,
                    [int] $WatchdogTimeoutSeconds = 1
                )
            '@

            $body = @'
                $script:process = [Diagnostics.Process]::GetProcessById($TargetProcessId)
                $CloseDialog = 'SessionMenu'
                $Arm64 = $false
                $CloseDialogOwnedSession = $false
                $CloseDialogPath = 'WmClose'
                $CloseDialogRepeatCount = 1
                $TimeoutSeconds = $WatchdogTimeoutSeconds

                [Console]::Error.WriteLine("STEP before-start " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                [Console]::Error.Flush()
                Start-CloseWithDialogWatchdog
                [Console]::Error.WriteLine("STEP after-start " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                [Console]::Error.Flush()
                if ($Mode -eq 'NoFile') {
                    if ($script:closeWithDialogWatchdog) {
                        Stop-CloseWithDialogWatchdog
                        throw 'The non-File invocation armed the watchdog.'
                    }
                    [Console]::Out.WriteLine('WATCHDOG_NOT_ARMED')
                    [Console]::Error.WriteLine("STEP before-return-nofile " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                    [Console]::Error.Flush()
                    return
                }

                if (-not $script:closeWithDialogWatchdog) {
                    throw 'The File invocation did not arm the watchdog.'
                }
                [Console]::Out.WriteLine('WATCHDOG_ARMED')
                [Console]::Out.Flush()

                if ($Mode -eq 'Normal') {
                    $script:process.Kill()
                    $script:process.WaitForExit()
                    Stop-CloseWithDialogWatchdog
                    Start-Sleep -Seconds 4
                    [Console]::Out.WriteLine('NORMAL_CLOSE_WAITED')
                    [Console]::Error.WriteLine("STEP before-return-normal " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                    [Console]::Error.Flush()
                    return
                }

                [Console]::Error.WriteLine("STEP before-start-sleep-hang " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                [Console]::Error.Flush()
                Start-Sleep -Seconds 12
                throw 'The armed watchdog did not expire.'
            '@
            [IO.File]::WriteAllText(
                $ImplementationPath,
                ((@($parameters) + $definitions + $body) -join [Environment]::NewLine),
                [Text.UTF8Encoding]::new($true))
            """;
        File.WriteAllText(workerPath, worker, new System.Text.UTF8Encoding(true));

        var hosts = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")
        };
        var pwsh = FindExecutableOnPath("pwsh.exe");
        if (pwsh is not null)
        {
            hosts.Add(pwsh);
        }

        var implementationPaths = new List<string>();
        var timeline = new List<string>();
        var testStart = Stopwatch.StartNew();
        try
        {
            foreach (var host in hosts)
            {
                var hostFileName = Path.GetFileName(host);
                var implementationPath = Path.Combine(
                    AppContext.BaseDirectory,
                    $"close-watchdog-implementation-{Guid.NewGuid():N}.ps1");
                implementationPaths.Add(implementationPath);
                var extract = new System.Diagnostics.ProcessStartInfo(host)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                extract.ArgumentList.Add("-NoProfile");
                extract.ArgumentList.Add("-NonInteractive");
                extract.ArgumentList.Add("-ExecutionPolicy");
                extract.ArgumentList.Add("Bypass");
                extract.ArgumentList.Add("-File");
                extract.ArgumentList.Add(workerPath);
                extract.ArgumentList.Add("-Harness");
                extract.ArgumentList.Add(harnessPath);
                extract.ArgumentList.Add("-ImplementationPath");
                extract.ArgumentList.Add(implementationPath);
                using var extraction = System.Diagnostics.Process.Start(extract)!;
                var extractionOutput = extraction.StandardOutput.ReadToEndAsync();
                var extractionError = extraction.StandardError.ReadToEndAsync();
                var extractionStarted = testStart.ElapsedMilliseconds;
                try
                {
                    await extraction.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                }
                catch (TimeoutException)
                {
                    var elapsed = testStart.ElapsedMilliseconds - extractionStarted;
                    timeline.Add($"{hostFileName} extract start={extractionStarted} elapsed={elapsed}ms timeout");
                    var message = await BuildTimeoutMessageAsync(
                        hostFileName, "extract", elapsed, extraction, extractionOutput,
                        extractionError, timeline);
                    throw new TimeoutException(message);
                }
                timeline.Add($"{hostFileName} extract start={extractionStarted} elapsed={testStart.ElapsedMilliseconds - extractionStarted}ms exit={extraction.ExitCode}");
                var extractedText = (await extractionOutput) + (await extractionError);
                Assert.True(extraction.ExitCode == 0,
                    $"Host: {hostFileName}; mode: extract; timeline:\n{FormatTimeline(timeline)}\n{extractedText}");

                foreach (var mode in new[] { "Hang", "Normal", "NoFile" })
                {
                    using var child = StartHiddenPing();
                    using var sibling = StartHiddenPing();
                    try
                    {
                        var start = new System.Diagnostics.ProcessStartInfo(host)
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        };
                        start.ArgumentList.Add("-NoProfile");
                        start.ArgumentList.Add("-NonInteractive");
                        start.ArgumentList.Add("-ExecutionPolicy");
                        start.ArgumentList.Add("Bypass");
                        if (mode == "NoFile")
                        {
                            start.ArgumentList.Add("-Command");
                            start.ArgumentList.Add(
                                $"& '{implementationPath.Replace("'", "''")}' -Mode {mode} " +
                                $"-TargetProcessId {child.Id} -WatchdogTimeoutSeconds 1");
                        }
                        else
                        {
                            start.ArgumentList.Add("-File");
                            start.ArgumentList.Add(implementationPath);
                            start.ArgumentList.Add("-Mode");
                            start.ArgumentList.Add(mode);
                            start.ArgumentList.Add("-TargetProcessId");
                            start.ArgumentList.Add(child.Id.ToString(
                                System.Globalization.CultureInfo.InvariantCulture));
                            start.ArgumentList.Add("-WatchdogTimeoutSeconds");
                            start.ArgumentList.Add("1");
                        }

                        using var process = System.Diagnostics.Process.Start(start)!;
                        var outputTask = process.StandardOutput.ReadToEndAsync();
                        var errorTask = process.StandardError.ReadToEndAsync();
                        var modeStarted = testStart.ElapsedMilliseconds;
                        try
                        {
                            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
                        }
                        catch (TimeoutException)
                        {
                            var elapsed = testStart.ElapsedMilliseconds - modeStarted;
                            timeline.Add($"{hostFileName} {mode} start={modeStarted} elapsed={elapsed}ms timeout");
                            var message = await BuildTimeoutMessageAsync(
                                hostFileName, mode, elapsed, process, outputTask,
                                errorTask, timeline);
                            throw new TimeoutException(message);
                        }
                        timeline.Add($"{hostFileName} {mode} start={modeStarted} elapsed={testStart.ElapsedMilliseconds - modeStarted}ms exit={process.ExitCode}");

                        var combined = (await outputTask) + (await errorTask);
                        if (mode == "Hang")
                        {
                            Assert.True(process.ExitCode == 1,
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                            Assert.True(
                                combined.Contains(
                                    "Native smoke failed: watchdog expired after 3 seconds.",
                                    StringComparison.Ordinal),
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                            AssertWatchdogExpiredWithinBound(
                                hostFileName,
                                combined,
                                DateTime.UtcNow,
                                TimeSpan.FromSeconds(10));
                            try
                            {
                                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                            }
                            catch (TimeoutException)
                            {
                                throw new TimeoutException(
                                    $"Host: {hostFileName}; mode: {mode}; elapsed: 5000ms; target process remained alive.\n" +
                                    $"Timeline:\n{FormatTimeline(timeline)}");
                            }
                            Assert.True(child.HasExited,
                                $"{hostFileName} watchdog left its target alive.\nHost: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}");
                        }
                        else
                        {
                            Assert.True(process.ExitCode == 0,
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                            Assert.DoesNotContain("Native smoke failed: watchdog expired",
                                combined, StringComparison.Ordinal);
                            Assert.True(
                                combined.Contains(
                                    mode == "Normal" ? "NORMAL_CLOSE_WAITED" : "WATCHDOG_NOT_ARMED",
                                    StringComparison.Ordinal),
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                        }

                        sibling.Refresh();
                        Assert.False(sibling.HasExited,
                            $"{hostFileName} watchdog killed the unrelated sibling.\nHost: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}");
                        var simulationLogPrefix = Environment.GetEnvironmentVariable(
                            "PODWIN_WATCHDOG_SIMULATION_LOG_PREFIX");
                        if (!string.IsNullOrWhiteSpace(simulationLogPrefix))
                        {
                            var hostName = Path.GetFileName(host)
                                .Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase)
                                ? "ps7"
                                : "ps51";
                            File.WriteAllText(
                                $"{simulationLogPrefix}-{hostName}-{mode.ToLowerInvariant()}.log",
                                combined + Environment.NewLine +
                                $"SIMULATION PASS host={hostName} mode={mode} " +
                                $"targetExited={child.HasExited} siblingAlive={!sibling.HasExited}" +
                                Environment.NewLine);
                        }
                    }
                    finally
                    {
                        await StopExactProcessAsync(child);
                        await StopExactProcessAsync(sibling);
                    }
                }
            }
        }
        finally
        {
            File.Delete(workerPath);
            foreach (var path in implementationPaths)
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void CloseWithDialogHarnessPinsAllDialogsPathsAndRepeatCount()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "@('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog', 'ConsentDialog')",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "@('WmClose', 'AltF4', 'TitleBar')",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "'ConsentDialog'",
            source, StringComparison.Ordinal);
        Assert.Contains("[ValidateRange(1, 100)]", source, StringComparison.Ordinal);
        Assert.Contains("[int] $CloseDialogRepeatCount = 1", source, StringComparison.Ordinal);
        Assert.Contains("[switch] $CloseDialogOwnedSession", source, StringComparison.Ordinal);
        Assert.Contains("[switch] $CloseDialogFast", source, StringComparison.Ordinal);
        Assert.Contains(
            "for ($run = 1; $run -le $CloseDialogRepeatCount; $run++)",
            source, StringComparison.Ordinal);
        Assert.Contains("Assert-CloseWithDialogJourney\n        return", source,
            StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-CloseWithDialogJourney {");
        Assert.Contains(
            "if ($Arm64 -and $CloseDialog -ne 'All' -and $CloseDialog -in $connectDependentDialogs)",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "if ($CloseDialog -eq 'All' -and $Arm64) {\n        @('UserGuideDialog', 'CommandPaletteDialog')",
            journey, StringComparison.Ordinal);
        Assert.Contains("Open-CloseWithDialog $dialogKind", journey, StringComparison.Ordinal);
        Assert.Contains("Prepare-CloseWithDialogOwnedSession", journey, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 10", journey, StringComparison.Ordinal);
        Assert.Contains("Request-CloseWithDialog $closePath", journey, StringComparison.Ordinal);
        Assert.Contains("owned-session close-with-dialog after Cancel", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-NamedButton 'Release and close'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-NativeSmokeExit", journey, StringComparison.Ordinal);

        var restart = FunctionBody(source, "function Restart-CloseWithDialogProcess {");
        Assert.Contains("$startInfo.Arguments = $script:closeWithDialogArguments", restart,
            StringComparison.Ordinal);

        var ownedSetup = FunctionBody(source, "function Prepare-CloseWithDialogOwnedSession {");
        Assert.Contains("Get-ResourceValue 'SessionLaunchCreateConnectTitle'", ownedSetup,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ObserveOwnedSessionButton", ownedSetup, StringComparison.Ordinal);
        Assert.True(
            ownedSetup.IndexOf("Invoke-Button 'DisconnectButton'", StringComparison.Ordinal) is var disconnect &&
            disconnect >= 0 &&
            disconnect < ownedSetup.IndexOf("Invoke-Button 'DiscoverButton'", StringComparison.Ordinal),
            "The owned fixture must detach the consolidated owned connection before Discover.");
        Assert.Contains("Connect to UI smoke?", ownedSetup, StringComparison.Ordinal);
        Assert.Contains("Connected · UI smoke", ownedSetup, StringComparison.Ordinal);

        var openDialog = FunctionBody(source, "function Open-CloseWithDialog");
        Assert.Contains("Get-SelectionItemFromAncestor $smokeImage 'The smoke image row'", openDialog,
            StringComparison.Ordinal);
        Assert.Contains("CommandPaletteSearch", openDialog, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionJourneyChecksTheNetworkReadConsentDialogInLightAndDarkBeforeEachDecision()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-OwnedSessionJourney {");

        const string lightCheck = "Assert-DialogGeometry 'Network read consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation')";
        const string darkCheck = "Assert-DialogGeometry 'Network read consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation')";
        Assert.Contains("Assert-ConsentLayout 'Network read consent' 'PodWin'", journey, StringComparison.Ordinal);
        Assert.Contains(lightCheck, journey, StringComparison.Ordinal);
        Assert.Contains(darkCheck, journey, StringComparison.Ordinal);

        var lightSwitch = journey.IndexOf("& $showNetworks 'Light'", StringComparison.Ordinal);
        var titleWait = journey.IndexOf("'network read consent title'", StringComparison.Ordinal);
        var lightCheckAt = journey.IndexOf(lightCheck, StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", titleWait, StringComparison.Ordinal);
        var darkSwitch = journey.IndexOf("& $showNetworks 'Dark'", decline, StringComparison.Ordinal);
        var confirmTitle = journey.IndexOf("'network read consent title (confirm)'", StringComparison.Ordinal);
        var darkCheckAt = journey.IndexOf(darkCheck, StringComparison.Ordinal);
        var confirm = journey.IndexOf("Invoke-Button 'PrimaryButton'", confirmTitle, StringComparison.Ordinal);

        Assert.True(lightSwitch >= 0 && lightSwitch < titleWait, "Light appearance must be set before the consent dialog opens");
        Assert.True(titleWait < lightCheckAt && lightCheckAt < decline,
            "Light dialog check must run after its title wait and before the decline");
        Assert.True(darkSwitch > decline && darkSwitch < confirmTitle,
            "Dark appearance must be set after the decline and before the confirm dialog opens");
        Assert.True(confirmTitle < darkCheckAt && darkCheckAt < confirm,
            "Dark dialog check must run after its title wait and before the confirm");
    }

    [Fact]
    public void ConsentUxHarnessPinsSafeDefaultsTonesAndNeutralButtonPixels()
    {
        var scriptPath = RepoFile("tools", "Test-Startup.ps1");
        var bytes = File.ReadAllBytes(scriptPath);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            "Test-Startup.ps1 must retain its UTF-8 BOM.");
        var source = File.ReadAllText(scriptPath).ReplaceLineEndings("\n");
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        var preview = FunctionBody(source, "function Assert-ConsentPreviewJourney {");
        var pull = FunctionBody(source, "function Assert-ImagePullJourney {");
        var retained = FunctionBody(source, "function Assert-RetainedStorageJourney {");

        Assert.Contains(
            "Assert-FocusedId 'CloseButton' 'initial keyboard focus on the Reconnect consent Close button'",
            owned, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentTone 'Terminate consent' -Caution", owned,
            StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in @('Light', 'Dark'))", preview, StringComparison.Ordinal);
        Assert.Contains("Assert-ConfirmationCloseIsNeutral 'Download update' $theme $accentButtonFills[$theme]",
            preview, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'CloseButton' \"$theme download consent initial focus on Close\"",
            preview, StringComparison.Ordinal);
        Assert.Contains("Send-Chord @() ([uint16] 0x0D)", preview, StringComparison.Ordinal);
        Assert.Contains("Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Light' $lightAccentFill",
            pull, StringComparison.Ordinal);
        Assert.Contains("Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Dark' $darkAccentFill",
            pull, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentTone 'Image pull consent'", pull, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentTone 'Retained storage consent' -Caution", retained,
            StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionJourneyNetworkResultsAreBoundedToTheResultsListBeforeShown()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.DoesNotContain("Wait-ForUi { By-Name 'podwin-smoke' }", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-ForUi { By-Name 'bridge / local' }", journey, StringComparison.Ordinal);

        var loop = journey.IndexOf("foreach ($resultName in 'podwin-smoke', 'bridge / local') {", StringComparison.Ordinal);
        Assert.True(loop >= 0, "network results must be checked in one foreach over both result names");
        var lookup = journey.IndexOf("[System.Windows.Automation.TreeWalker]::ControlViewWalker", StringComparison.Ordinal);
        Assert.True(lookup >= 0 && lookup < loop, "the results List ancestor must be located before the loop");
        Assert.Contains("[System.Windows.Automation.ControlType]::List", journey, StringComparison.Ordinal);
        Assert.True(journey.IndexOf("$list = & $networkViewport $element", loop, StringComparison.Ordinal) > loop);

        var listWindow = journey.IndexOf("Test-VisibleBounds $list $window.Current.BoundingRectangle", loop, StringComparison.Ordinal);
        var elementWindow = journey.IndexOf("Test-VisibleBounds $element $window.Current.BoundingRectangle", loop, StringComparison.Ordinal);
        var elementList = journey.IndexOf("Test-VisibleBounds $element $list.Current.BoundingRectangle", loop, StringComparison.Ordinal);
        var assertWindow = journey.IndexOf("Assert-VisibleBounds $result $window.Current.BoundingRectangle \"network result '$text'\"", loop, StringComparison.Ordinal);
        var assertList = journey.IndexOf("Assert-VisibleBounds $result $list.Current.BoundingRectangle \"network result '$text' in results list\"", loop, StringComparison.Ordinal);
        var shown = journey.IndexOf(
            "Write-Host \"PASS: endpoint-bearing owned network read used the mutation inventory path and kept Delete disabled with zero mutations; $networkTrace\"",
            loop, StringComparison.Ordinal);
        var filter = journey.IndexOf(
            "Set-UiValue 'NetworksSearch' 'podwin-smoke' 'owned network search filter'",
            assertList, StringComparison.Ordinal);
        var filterTrace = journey.IndexOf("Assert-Calls 0 $detachedNetworkTrace", filter, StringComparison.Ordinal);
        var columns = journey.IndexOf("Assert-NetworkColumnAlignment $networkList", filterTrace, StringComparison.Ordinal);
        Assert.True(listWindow > loop && elementWindow > listWindow && elementList > elementWindow, "waits must bound results to the list and window");
        Assert.True(assertWindow > elementList && assertList > assertWindow, "asserts must bound results to the window and list");
        Assert.True(filter > assertList && filterTrace > filter && columns > filterTrace,
            "filtering must preserve the runtime trace before the pinned column geometry check");
        Assert.True(shown > assertList, "the shown PASS line must follow the bounds asserts");
        Assert.Contains("$alignmentTolerance = 2 * (Get-NativeScale).Rasterization",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($delta -gt $alignmentTolerance)",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($header.Current.BoundingRectangle.Bottom -gt $NetworkList.Current.BoundingRectangle.Top + 2)",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void LargeInventoryHarnessSelectsTheFixtureOnlyAfterCompiledPreflightAndChecksRefreshRetention()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.LargeInventoryArgument}'";
        Assert.Contains("if ($LargeInventory) { " + argument + " }", source, StringComparison.Ordinal);
        Assert.Equal(1, source.Split(argument).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);

        var functionStart = source.IndexOf("function Assert-RefreshRetention(", StringComparison.Ordinal);
        Assert.True(functionStart >= 0);
        var functionEnd = source.IndexOf("\nfunction ", functionStart + 1, StringComparison.Ordinal);
        Assert.True(functionEnd > functionStart);
        var body = source[functionStart..functionEnd];
        Assert.Contains("$actual = Wait-ForStableOffset $ListId", body, StringComparison.Ordinal);
        Assert.Contains("$rowAutomationId = [string]$row.Current.AutomationId", body, StringComparison.Ordinal);
        Assert.Contains("$clippedRefreshAnchor = $MinimumSize -and $ListId -eq 'ContainerInventory'",
            body, StringComparison.Ordinal);
        Assert.Contains("Set-RefreshAnchorClippedAtBottom $ListId $rowAutomationId $rowText 0.50",
            body, StringComparison.Ordinal);
        Assert.Contains("$rowHeightDip = $state.Extent / 1000", source, StringComparison.Ordinal);
        Assert.Contains("-not $clippedRefreshAnchor", body, StringComparison.Ordinal);
        Assert.Contains("[switch] $FocusRefreshButton", body, StringComparison.Ordinal);
        Assert.Contains("if ($FocusRefreshButton)", body, StringComparison.Ordinal);
        Assert.Contains("$refresh.SetFocus()", body, StringComparison.Ordinal);
        Assert.Contains("$retainedRow = if ($currentList -and $rowAutomationId) { By-Id $rowAutomationId }",
            body, StringComparison.Ordinal);
        Assert.Contains("if (-not $retainedRow) { return }", body, StringComparison.Ordinal);
        Assert.Contains("$focusOk = Test-FocusOnRow $rowText", body, StringComparison.Ordinal);
        Assert.Contains("$selected = $retainedState.Selected", body, StringComparison.Ordinal);
        Assert.Contains("$null = Wait-ForUi { By-Id $SelectionAutomationId }",
            body, StringComparison.Ordinal);
        Assert.Contains("ContainerSelectionCount must stay absent for a single selection",
            body, StringComparison.Ordinal);
        Assert.Contains("$sameOffset = $null -ne $offsetDelta -and $offsetDelta -le 1.0",
            body, StringComparison.Ordinal);
        Assert.Contains("if (-not $sameOffset -or -not $focusOk -or -not $selected -or -not $selectionVisible) {",
            body, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains("Assert-PinnedInventory 'Containers' 'ContainerInventoryHeader' 'ContainerInventory'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-PinnedInventory 'Images' 'ImageInventoryHeader' 'ImageInventory'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-CompactUnknownImageUsage", journey, StringComparison.Ordinal);
        Assert.Contains(
            "'ContainerInspectorName' '1,000 of 1,000 containers'",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("'1 selected'", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeHarnessProvesEveryConnectedToolbarControlFitsItsViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var alignment = FunctionBody(source, "function Assert-ContainerToolbarAlignment([string] $Theme) {");
        Assert.Contains("$viewport = Wait-ForUi { By-Id 'ContainersPageViewport' }",
            alignment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $toolbar $viewport.Current.BoundingRectangle",
            alignment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $control.Element $viewport.Current.BoundingRectangle",
            alignment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $control.Element $window.Current.BoundingRectangle",
            alignment, StringComparison.Ordinal);
        var minimum = FunctionBody(source, "function Assert-MinimumSizeContainerToolbar {");
        Assert.Contains("Assert-Calls 2 $connectedTrace", minimum, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerToolbarAlignment 'Light'", minimum, StringComparison.Ordinal);
        Assert.Contains("Assert-MinimumSizeContainerToolbar", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PrerequisiteRetryRevealsChecklistAndCheckAgainBeforeItsVisibilityCheck()
    {
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        var body = script[script.IndexOf("function Assert-PrerequisiteRetry {", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("\n}", StringComparison.Ordinal)];
        Assert.DoesNotContain("(By-Name 'Choose an existing session')", body, StringComparison.Ordinal);
        Assert.Contains("$badge.Current.Name -eq 'Disconnected'", body, StringComparison.Ordinal);
        Assert.Contains("$picker.Current.Name -eq 'Existing WSLc session'", body, StringComparison.Ordinal);
        Assert.Contains("$discover.Current.Name -eq 'Retry discovery'", body, StringComparison.Ordinal);
        Assert.Contains("PrerequisiteReadyFailed;", body, StringComparison.Ordinal);
        Assert.Contains("$badge.Current.Name -eq 'WSLc unavailable'", body, StringComparison.Ordinal);
        Assert.Contains("$button.Current.Name -eq 'Retry discovery'", body, StringComparison.Ordinal);
        Assert.Contains("Assert-ButtonAbsentOrDisabled 'CreateOwnedSessionButton'", body, StringComparison.Ordinal);
        Assert.Contains("Assert-ButtonAbsentOrDisabled 'ReconnectOwnedSessionButton'", body, StringComparison.Ordinal);
        Assert.Contains("By-Id 'PrerequisiteCheckAgain'", body, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport", body, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-ButtonAbsentOrDisabled 'FirstRunCheckAgain'",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "'PrerequisiteCheckAgain', 'FirstRunCheckAgain'",
            body, StringComparison.Ordinal);
        Assert.Contains("$accentRetryActions.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains(
            "PrerequisiteRetry exposed $($accentRetryActions.Count) Check again accent actions; expected exactly one.",
            body, StringComparison.Ordinal);
        Assert.Contains("if (By-Id 'ContainersEmptyStateTitle')", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "throw 'The prerequisite panel left the redundant Containers blocked empty-state block visible.'",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-VisibleBounds $checkAgain $window.Current.BoundingRectangle", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'PrerequisiteCheckAgain'", body, StringComparison.Ordinal);
        var focus = body.IndexOf("$keyboardTarget.SetFocus()", StringComparison.Ordinal);
        var focused = body.IndexOf("HasKeyboardFocus", StringComparison.Ordinal);
        var press = body.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x20)", StringComparison.Ordinal);
        Assert.True(focus >= 0 && focus < focused && focused < press);
        Assert.DoesNotContain("Invoke-Button 'DiscoverButton'", body.Split("$recoveredTrace = ")[0].Split("$blockedTrace = ")[1], StringComparison.Ordinal);
        var recovered = body[body.IndexOf("$recoveredTrace = ", StringComparison.Ordinal)..];
        Assert.Contains("$button.Current.Name -eq 'Retry discovery'", recovered, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OwnerStorageAndUpdaterCannotTouchTheHost()
    {
        var fake = new NativeSmokeRuntime();
        Assert.Throws<NotSupportedException>(() => fake.CreateNew(new("test", 1, 1024)));
        Assert.Throws<NotSupportedException>(() => fake.OpenExisting(new("test", 1, 1024)));
        Assert.Throws<NotSupportedException>(() => fake.Create(new("test", 1, 1024), "unused"));
        Assert.False(fake.IsInstalled);
        await Assert.ThrowsAsync<NotSupportedException>(() => fake.CheckAsync(CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => fake.DownloadAsync(new Progress<int>(), CancellationToken.None));
        Assert.Throws<NotSupportedException>(fake.VerifyBeforeRestart);
        Assert.Throws<NotSupportedException>(fake.ApplyOnExit);
    }

    [Fact]
    public async Task ConsentPreviewFakesUpdateFeedAndDownloadButNeverApplies()
    {
        var fake = NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.ConsentPreviewArgument });
        Assert.True(fake.IsInstalled);
        Assert.Equal("1.2.3", await fake.CheckAsync(CancellationToken.None));
        await fake.DownloadAsync(new Progress<int>(), CancellationToken.None);
        fake.VerifyBeforeRestart();
        var updates = fake.Trace.Split(',').Where(entry => entry.StartsWith("update:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, updates.Length);
        Assert.Equal("update:check", updates[0]);
        Assert.Equal("update:download", updates[1]);
        Assert.Equal("update:verify", updates[2]);
        Assert.Throws<NotSupportedException>(fake.ApplyOnExit);
    }

    [Fact]
    public async Task UpdateRestartFakesUpdateFlowAndRecordsApplyExactlyOnce()
    {
        var diagnostic = new List<string>();
        var fake = NativeSmokeRuntime.FromArguments(["--native-smoke-update-restart"], diagnostic.Add);

        Assert.True(fake.ConsentPreview);
        Assert.True(fake.IsInstalled);
        Assert.Equal("1.2.3", await fake.CheckAsync(CancellationToken.None));
        await fake.DownloadAsync(new Progress<int>(), CancellationToken.None);
        fake.VerifyBeforeRestart();
        fake.ApplyOnExit();

        var updates = fake.Trace.Split(',').Where(entry =>
            entry.StartsWith("update:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["update:check", "update:download", "update:verify", "update:apply"], updates);
        Assert.Equal([NativeSmokeRuntime.UpdateApplyMarker], diagnostic);
    }

    [Fact]
    public async Task UpdateRestartFailureFakesUpdateFlowAndRefusesApplyExactlyOnce()
    {
        var diagnostic = new List<string>();
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UpdateRestartFailureArgument], diagnostic.Add);

        Assert.True(fake.ConsentPreview);
        Assert.True(fake.IsInstalled);
        Assert.Equal("1.2.3", await fake.CheckAsync(CancellationToken.None));
        await fake.DownloadAsync(new Progress<int>(), CancellationToken.None);
        fake.VerifyBeforeRestart();
        Assert.Throws<IOException>(fake.ApplyOnExit);

        var updates = fake.Trace.Split(',').Where(entry =>
            entry.StartsWith("update:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["update:check", "update:download", "update:verify", "update:apply-refused"], updates);
        Assert.Equal([NativeSmokeRuntime.UpdateApplyRefusedMarker], diagnostic);
        Assert.DoesNotContain(NativeSmokeRuntime.UpdateApplyMarker, diagnostic);
    }

    [Fact]
    public void ConsentPreviewStartupReportsDisabledAndCannotWrite()
    {
        var startup = new NativeSmokeStartup(true);
        Assert.Equal("\"C:\\Example\\PodWin.exe\"", startup.GetCommand());
        Assert.Null(startup.ReadCommand());
        Assert.Throws<NotSupportedException>(() => startup.WriteCommand("\"C:\\Example\\PodWin.exe\""));
        Assert.Throws<NotSupportedException>(startup.DeleteCommand);
        Assert.Throws<NotSupportedException>(() => startup.ReadState());
        Assert.Throws<NotSupportedException>(() => new NativeSmokeStartup(false).ReadCommand());
    }

    [Fact]
    public void ConsentPreviewHarnessConfirmsOnlyTheDownload()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
        var body = FunctionBody(source, "function Assert-ConsentPreviewJourney {");
        Assert.Equal(1, body.Split("Invoke-Button 'PrimaryButton'").Length - 1);
        var confirm = body.IndexOf("Invoke-Button 'PrimaryButton'", StringComparison.Ordinal);
        var download = body.LastIndexOf("Invoke-Button 'DownloadUpdate'", confirm, StringComparison.Ordinal);
        var apply = body.IndexOf("Invoke-Button 'ApplyUpdate'", StringComparison.Ordinal);
        Assert.True(download >= 0 && download < confirm && confirm < apply);
        Assert.Contains("Close-Dialog 'Restart and apply update' 'ApplyUpdate'", body, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'Start at sign-in Direct' 'DirectStartupToggle'", body, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateRestartHarnessConfirmsRestartAndProvesTheCleanFakeApplyExit()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains("if ($UpdateRestart -and $Maximize)", source, StringComparison.Ordinal);
        Assert.Contains(
            "$startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart').Trim()",
            source, StringComparison.Ordinal);

        var body = FunctionBody(source, "function Assert-UpdateRestartJourney {");
        var check = body.IndexOf("Invoke-Button 'CheckUpdates'", StringComparison.Ordinal);
        var download = body.IndexOf("Invoke-Button 'DownloadUpdate'", StringComparison.Ordinal);
        var firstConfirm = body.IndexOf("Invoke-Button 'PrimaryButton'", download, StringComparison.Ordinal);
        var restart = body.IndexOf("Invoke-Button 'ApplyUpdate'", firstConfirm, StringComparison.Ordinal);
        var secondConfirm = body.IndexOf("Invoke-Button 'PrimaryButton'", restart, StringComparison.Ordinal);
        Assert.True(check >= 0 && download > check && firstConfirm > download &&
            restart > firstConfirm && secondConfirm > restart);
        Assert.Equal(2, body.Split("Invoke-Button 'PrimaryButton'").Length - 1);
        Assert.Equal(1, body.Split("Invoke-Button 'ApplyUpdate'").Length - 1);
        Assert.Contains("$process.WaitForExit($TimeoutSeconds * 1000)", body, StringComparison.Ordinal);
        Assert.Contains("Assert-NativeSmokeExit", body, StringComparison.Ordinal);
        Assert.Contains("-HasExited $process.HasExited -ExitCode $process.ExitCode", body,
            StringComparison.Ordinal);
        Assert.Contains("-RemainingWindows $remainingWindows", body, StringComparison.Ordinal);
        Assert.Contains("$_.Current.ClassName -eq '#32770'", body, StringComparison.Ordinal);
        Assert.Contains("$crashDialogs.Count -ne 0", body, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.UpdateApplyMarker}'", body, StringComparison.Ordinal);
        Assert.Contains("$applyMarkers.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains("PASS: accepted Restart and apply requested fake apply-on-exit exactly once with zero real Velopack or network activity.", body,
            StringComparison.Ordinal);
        Assert.Contains("PASS: accepted Restart and apply exited with code 0, no crash dialog, and no remaining top-level windows.", body,
            StringComparison.Ordinal);
        Assert.Contains("UpdateRestartFailed;", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseMainWindow()", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-Chord", body, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateRestartFailureHarnessProvesDarkDialogAndRefusedApplyExit()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains("if ($UpdateRestartFailure -and $Maximize)", source, StringComparison.Ordinal);
        Assert.Contains(
            "$startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart-failure').Trim()",
            source, StringComparison.Ordinal);

        var body = FunctionBody(source, "function Assert-UpdateRestartFailureJourney {");
        Assert.Contains("Set-DialogAppearance 'Dark'", body, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellUpdateRestartFailedTitle'", body, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellUpdateRestartFailedMessage'", body, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellUpdateRestartFailedClose'", body, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'CloseButton'", body, StringComparison.Ordinal);
        Assert.Contains("if ($process.HasExited)", body, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'update-restart-failed-dark'", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-Calls 0 $refusedTrace", body, StringComparison.Ordinal);
        Assert.Contains("$refusalMarkers.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains("$applyMarkers.Count -ne 0", body, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.UpdateApplyRefusedMarker}'", body, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.UpdateApplyMarker}'", body, StringComparison.Ordinal);
        Assert.Contains("UpdateRestartFailureFailed;", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SmokeScriptVisitsEveryNavigationDestination()
    {
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"));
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        Assert.Contains("$presenterChromeSymmetryToleranceDip = 1.0", widthBody, StringComparison.Ordinal);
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
    public async Task SessionFlyoutWidthGuardsRunAsExecutedControlFlow(
        string leftChromeDip, string contentDip, string rightChromeDip, string pickerDip,
        string expectedResult, string expectedDiagnostic)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-SessionFlyoutContentWidth"],
            $$"""
            Add-Type -Namespace PodWinSmoke -Name FlyoutDpi -MemberDefinition 'public static uint GetDpiForWindow(System.IntPtr window) { return 144; }'
            $process = [pscustomobject]@{ MainWindowHandle = [IntPtr]::Zero }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            $scale = 1.5
            $presenterLeft = 100 * $scale
            $contentLeft = $presenterLeft + {{leftChromeDip}} * $scale
            $contentRight = $contentLeft + {{contentDip}} * $scale
            $presenterRight = $contentRight + {{rightChromeDip}} * $scale
            $pickerRight = $contentLeft + {{pickerDip}} * $scale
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
    public void MinimumSizeHarnessRunsTheDefaultFixtureAloneAndRejectsMaximize()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");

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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var alignment = FunctionBody(source, "function Assert-ContainerToolbarAlignment(");

        Assert.Contains("$rightDeltaDip -gt 1", alignment, StringComparison.Ordinal);
        Assert.Contains("$leftDeltaDip -gt 1", alignment, StringComparison.Ordinal);
        Assert.Contains("$sortRect.Right - $refreshRect.Right", alignment, StringComparison.Ordinal);
        Assert.Contains("$runningRect.Left - $filterRect.Left", alignment, StringComparison.Ordinal);
        var largeInventory = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains("if ($MinimumSize) {\n        foreach ($toolbarTheme in 'Light', 'Dark') {",
            largeInventory, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerToolbarAlignment $toolbarTheme", largeInventory,
            StringComparison.Ordinal);
        Assert.Contains("Set-DialogAppearance 'Light'", largeInventory, StringComparison.Ordinal);
        Assert.Equal(1, source.Split("Assert-ContainerToolbarAlignment $toolbarTheme").Length - 1);
    }

    [Fact]
    public void InventoryHeaderAlignmentMeasuresTheWholeVolumeActionsCellAndMirroredOrder()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");

        Assert.DoesNotContain("By-Name 'smoke'", source, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Count(
            source, @"Find-RowByText \$\w+ 'smoke'", RegexOptions.CultureInvariant));
        var openTagDialog = FunctionBody(source, "function Open-ImageTagDialog(");
        Assert.Contains("foreach ($item in Get-RealizedListItems $imageList)", openTagDialog,
            StringComparison.Ordinal);
        Assert.Contains("if ((Get-RowTexts $item) -contains 'smoke')", openTagDialog,
            StringComparison.Ordinal);
        Assert.Contains(
            "Scroll-ElementIntoView $item 'the source image row'\n                return $item",
            openTagDialog, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader' $imageList $imageRow",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void StartupHarnessUsesDisconnectedPageStateForHiddenToolbars()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");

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
        Assert.Equal(2, element.Split("$viewportRect = $chain.Rect").Length - 1);
        Assert.Equal(2, element.Split("(Test-RectInside $bounds $viewportRect)").Length - 1);
        Assert.Contains("$reachable = (-not $current.IsOffscreen) -and (Test-RectInside $bounds $viewportRect)", element, StringComparison.Ordinal);
        Assert.Contains("$reachable = (-not $now.IsOffscreen) -and (Test-RectInside $bounds $viewportRect)", element, StringComparison.Ordinal);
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
    public void PageDescriptionMatchesItsResourceTextAndIsContainedInTheWindowViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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

    [Fact]
    public async Task CommandPaletteHarnessScrollsTheLastDefaultResultIntoViewAtTwoHundredPercentText()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $script:visible = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30; IsEmpty = $false }
                    }
                }
            })
            $row = [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $true
                    BoundingRectangle = [pscustomobject]@{ IsEmpty = $true }
                }
            }
            $script:row = $row
            $script:scrolled = $false
            $script:postScrollReads = 0
            $scroll = [pscustomobject]@{}
            $scroll | Add-Member ScriptMethod ScrollIntoView {
                $script:row.Current.IsOffscreen = $false
                $script:row.Current.BoundingRectangle =
                    [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                $script:visible = $true
                $script:scrolled = $true
            }
            $row | Add-Member ScriptMethod TryGetCurrentPattern {
                param($Pattern, [ref] $Value)
                $Value.Value = $script:scroll
                $true
            }
            $rows += $row
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults {
                if ($script:scrolled) {
                    $script:postScrollReads++
                    if ($script:postScrollReads -eq 1) { return @() }
                }
                @($rows)
            }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                for ($attempt = 0; $attempt -lt 5; $attempt++) {
                    $result = & $Probe
                    if ($result) { return $result }
                    Start-Sleep -Milliseconds 1
                }
                throw "$Description did not become available."
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $script:visible }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 2.0; TextText = '2.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """);

        Assert.True(run.ExitCode == 0, $"200% text fit/reachability failed: {run.Output}\n{run.Error}");
        Assert.Contains(
            "became reachable by scrolling at text scale 2.00",
            run.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsAClippedLastResultAtOneHundredPercentText()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $script:visible = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30; IsEmpty = $false }
                    }
                }
            })
            $row = [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $true
                    BoundingRectangle = [pscustomobject]@{ IsEmpty = $true }
                }
            }
            $script:row = $row
            $scroll = [pscustomobject]@{}
            $scroll | Add-Member ScriptMethod ScrollIntoView {
                $script:row.Current.IsOffscreen = $false
                $script:row.Current.BoundingRectangle =
                    [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                $script:visible = $true
            }
            $row | Add-Member ScriptMethod TryGetCurrentPattern {
                param($Pattern, [ref] $Value)
                $Value.Value = $script:scroll
                $true
            }
            $rows += $row
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { -not $Inner.IsEmpty }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "CommandPaletteResultClipped; Label=Default",
            run.Error,
            StringComparison.Ordinal);
        Assert.Contains(
            "is clipped by the results list viewport",
            run.Error,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "became reachable by scrolling",
            run.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsAnyDefaultRowCountOtherThanNine()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..6 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "should contain 9 default result rows; found 8",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessAcceptsTenConnectedRowsEndingWithRefreshInventory()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Refresh inventory'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 280; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default' -Connected
            """
        );

        Assert.Equal(0, run.ExitCode);
        Assert.Contains(
            "has all 10 default result rows fully inside the results list viewport; last='Refresh inventory'",
            run.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsNineRowsWhenConnected()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default' -Connected
            """
        );

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "should contain 10 default result rows; found 9",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsRefreshInventoryRowWhenDisconnected()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Refresh inventory'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 280; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """
        );

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "should contain 9 default result rows; found 10",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public void CommandPaletteHarnessExpectsRefreshInventoryOnlyOnConnectedFirstOpen()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var connectedFit = FunctionBody(source, "function Assert-CommandPaletteConnectedFirstOpenFit(");
        Assert.Contains(
            "Assert-CommandPaletteDefaultResultsFit \"$Theme connected 1200 x 800 first open\" -Connected",
            connectedFit, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(source, @"Assert-CommandPaletteDefaultResultsFit [^\n]*-Connected"));
    }

    [Fact]
    public void CommandPaletteHarnessRunsTheDefaultFixtureByKeyboardWithZeroDispatch()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.DoesNotMatch(@"if \(\$CommandPalette\) \{ \$startInfo\.Arguments", source);
        Assert.Contains("if ($CommandPalette) {\n        $phase = 'command palette keyboard journey'\n" +
            "        if ($PseudoLocale) {\n            Assert-CommandPalettePseudoLocale\n" +
            "            return\n        }\n        Assert-CommandPalette\n        return\n    }", source,
            StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-CommandPalette\n        return", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < launch && launch < dispatch);

        var body = FunctionBody(source, "function Assert-CommandPalette {");
        var fit = FunctionBody(source, "function Assert-CommandPaletteDefaultResultsFit(");
        Assert.Contains("foreach ($row in $rows)", fit, StringComparison.Ordinal);
        Assert.Contains("$lastRow = $rows[-1]", fit, StringComparison.Ordinal);
        Assert.Contains(
            "$lastName = Get-UiDiagnosticValue { $lastRow.Current.Name }",
            fit, StringComparison.Ordinal);
        Assert.Contains(
            "$expectedLastText = if ($Connected) { 'Refresh inventory' } else { 'Open user guide' }",
            fit, StringComparison.Ordinal);
        Assert.Contains(
            "$expectedLastName = if ($PseudoLocale) { Get-PseudoText $expectedLastText } else { $expectedLastText }",
            fit, StringComparison.Ordinal);
        Assert.Contains("if ($lastName -cne $expectedLastName)", fit, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"$Label command palette's last default result is '$lastName'; expected '$expectedLastName'.\"",
            fit, StringComparison.Ordinal);
        Assert.Contains("$candidate.Current.Name -ceq $expectedLastName", fit, StringComparison.Ordinal);
        Assert.Contains("if ($scale.Text -le 1.01)", fit,
            StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Automation.ScrollItemPattern]::Pattern, [ref] $scrollIntoView",
            fit, StringComparison.Ordinal);
        Assert.Contains("$scrollIntoView.ScrollIntoView()", fit, StringComparison.Ordinal);
        Assert.Contains(
            "last '$lastName' became reachable by scrolling at text scale $($scale.TextText).",
            fit, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $lastRow.Current.BoundingRectangle $list.Current.BoundingRectangle",
            fit, StringComparison.Ordinal);
        Assert.Contains(
            "$initiallyVisible = -not $lastRow.Current.IsOffscreen -and",
            fit, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $row.Current.BoundingRectangle $list.Current.BoundingRectangle",
            fit, StringComparison.Ordinal);
        Assert.Contains("$row.Current.IsOffscreen -or", fit, StringComparison.Ordinal);
        Assert.Contains("if (-not $initiallyVisible)", fit, StringComparison.Ordinal);
        var notice = FunctionBody(source, "function Assert-CommandPaletteInventoryNotice(");
        Assert.Contains("Get-ResourceValue 'CommandPaletteInventoryReady'", notice, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'CommandPaletteInventoryUnknown'", notice, StringComparison.Ordinal);
        Assert.Contains("Get-PseudoText $expected", notice, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteTextFit", notice, StringComparison.Ordinal);
        Assert.Contains("$expectedCount = if ($Connected) { 10 } else { 9 }", fit, StringComparison.Ordinal);
        Assert.Contains("-not ($rows.Count -eq $expectedCount)", fit, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteInventoryNotice \"$theme disconnected first open\"",
            body, StringComparison.Ordinal);
        Assert.Contains("$openButton.Current.IsEnabled", body, StringComparison.Ordinal);
        Assert.Contains("no-such-command-palette-result", body, StringComparison.Ordinal);
        Assert.Contains("'0 results'", body, StringComparison.Ordinal);
        Assert.Contains(
            "throw 'Enter must keep the command palette open when there are zero results.'",
            body, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteDefaultResultsFit 'Default'", body, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Count(body, @"Start-Sleep -Milliseconds 1500"));
        Assert.Equal(5, Regex.Count(body, @"Find-PodWinToolTip 'Ctrl\+1'"));
        Assert.Equal(5, Regex.Count(body, @"\$diagnosticPhase = \(\[string\] \$script:phase\) -replace '\[\\r\\n;\]', ' '"));
        Assert.Equal(5, Regex.Count(body, @"UnexpectedKeyboardAcceleratorTooltip; Phase=\$diagnosticPhase"));
        var zeroResults = body.IndexOf(
            "$null = Wait-ForUi {\n        try {\n            $rows = @(Get-PaletteResults)",
            StringComparison.Ordinal);
        var zeroOpenDisabled = body.IndexOf("if ($openButton.Current.IsEnabled)", zeroResults, StringComparison.Ordinal);
        var zeroEnter = body.IndexOf("Send-Chord @() $enter", zeroOpenDisabled, StringComparison.Ordinal);
        var zeroEnterWait = body.IndexOf(
            "if (-not (Wait-ForUiOptional { By-Id 'CommandPaletteSearch' } 3000))",
            zeroEnter,
            StringComparison.Ordinal);
        var zeroEnterThrow = body.IndexOf(
            "throw 'Enter must keep the command palette open when there are zero results.'",
            zeroEnterWait,
            StringComparison.Ordinal);
        var zeroCallsSettled = body.IndexOf("Assert-Calls 0 $startupTrace", zeroEnterThrow, StringComparison.Ordinal);
        Assert.True(zeroResults >= 0 &&
            zeroOpenDisabled > zeroResults &&
            zeroEnter > zeroOpenDisabled &&
            zeroEnterWait > zeroEnter &&
            zeroEnterThrow > zeroEnterWait &&
            zeroCallsSettled > zeroEnterThrow,
            "Assert-CommandPalette must pin zero-results -> open-disabled -> Enter -> still-open -> no runtime calls.");
        var programmaticFocusChecks = Regex.Matches(body, Regex.Escape("$anchor.SetFocus()"))
            .Cast<Match>()
            .ToArray();
        Assert.Equal(5, programmaticFocusChecks.Length);
        Assert.Contains(
            "$anchor.SetFocus()\n    Assert-FocusedId 'SessionStatusButton' " +
            "'focus on PodWin before checking the Ctrl+5 Environment shortcut'",
            body, StringComparison.Ordinal);
        foreach (var focus in programmaticFocusChecks.Skip(1))
        {
            var wait = body.IndexOf("Start-Sleep -Milliseconds 1500", focus.Index, StringComparison.Ordinal);
            var tooltip = body.IndexOf("Find-PodWinToolTip 'Ctrl+1'", wait, StringComparison.Ordinal);
            Assert.True(wait > focus.Index && tooltip > wait,
                "each programmatic focus must be followed by a 1.5-second stray-tooltip check");
        }
        var environmentShortcut = body.IndexOf(
            "Send-Chord @($control) ([uint16] 0x35)", StringComparison.Ordinal);
        var environmentTitle = body.IndexOf("'Environment after Ctrl+5'", StringComparison.Ordinal);
        var open = body.IndexOf("Send-Chord @($control) $keyK", StringComparison.Ordinal);
        var filter = body.IndexOf("Send-Text 'Volumes'", StringComparison.Ordinal);
        var enter = body.IndexOf("Send-Chord @() $enter", filter, StringComparison.Ordinal);
        var navigated = body.IndexOf("$title.Current.Name -eq 'Volumes'", StringComparison.Ordinal);
        var actionsHeader = body.IndexOf("Get-PaletteGroupHeader 'Actions'", StringComparison.Ordinal);
        var actionFilter = body.IndexOf("Send-Text 'user guide'", StringComparison.Ordinal);
        var guide = body.IndexOf("By-Id 'UserGuideText'", StringComparison.Ordinal);
        var guideClosed = body.IndexOf("-not (By-Id 'UserGuideText')", StringComparison.Ordinal);
        var titleBarButton = body.IndexOf("Assert-FocusedId 'CommandPaletteButton'", StringComparison.Ordinal);
        var space = body.IndexOf("Send-Chord @() $space", StringComparison.Ordinal);
        var escape = body.IndexOf("Send-Chord @() $escape", space, StringComparison.Ordinal);
        var restored = body.IndexOf(
            "Assert-FocusedId 'CommandPaletteButton' 'focus restored to the title-bar command palette button'",
            StringComparison.Ordinal);
        var restoredWait = body.IndexOf("Start-Sleep -Milliseconds 1500", restored, StringComparison.Ordinal);
        var restoredTooltip = body.IndexOf("Find-PodWinToolTip 'Ctrl+1'", restoredWait, StringComparison.Ordinal);
        Assert.True(environmentShortcut >= 0 && environmentTitle > environmentShortcut && open > environmentTitle &&
            actionsHeader > open && filter > actionsHeader && enter > filter &&
            navigated > enter && actionFilter > navigated && guide > actionFilter && guideClosed > guide &&
            titleBarButton > guideClosed && space > titleBarButton && escape > space &&
            restored > escape && restoredWait > restored && restoredTooltip > restoredWait);
        Assert.Contains("$rows.Count -eq 1", body, StringComparison.Ordinal);
        Assert.Contains("$rows.Count -eq 9", body, StringComparison.Ordinal);
        Assert.Contains("$pageRows.Count -ne 7", body, StringComparison.Ordinal);
        Assert.Contains("$actionRows.Count -ne 2", body, StringComparison.Ordinal);
        Assert.Contains("The command palette must not contain a Compose destination.", body, StringComparison.Ordinal);
        Assert.Equal(6, body.Split("Assert-Calls 0 $startupTrace").Length - 1);
        Assert.DoesNotContain("InvokePattern", body, StringComparison.Ordinal);

        var dialogGeometry = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        var darkConnectedFit = dialogGeometry.IndexOf(
            "Assert-CommandPaletteConnectedFirstOpenFit 'Dark'", StringComparison.Ordinal);
        var lightConnectedFit = dialogGeometry.IndexOf(
            "Assert-CommandPaletteConnectedFirstOpenFit 'Light'", StringComparison.Ordinal);
        var paletteGeometry = dialogGeometry.IndexOf(
            "Assert-DialogGeometry 'Command palette'", StringComparison.Ordinal);
        var smokeWebFilter = dialogGeometry.IndexOf("Send-Text 'smoke-web'", StringComparison.Ordinal);
        Assert.True(darkConnectedFit >= 0 && lightConnectedFit > darkConnectedFit &&
            paletteGeometry > darkConnectedFit && smokeWebFilter > paletteGeometry,
            "the connected command palette must prove the 1200 x 800 first-open fit in Dark and Light");
        var connectedFit = FunctionBody(source, "function Assert-CommandPaletteConnectedFirstOpenFit(");
        var proofSize = FunctionBody(source, "function Resize-CommandPaletteProofWindow(");
        Assert.Contains("[Math]::Ceiling(1200 * $scale)", proofSize, StringComparison.Ordinal);
        Assert.Contains("[Math]::Ceiling(800 * $scale)", proofSize, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteDefaultResultsFit", connectedFit, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteInventoryNotice \"$Theme connected", connectedFit,
            StringComparison.Ordinal);
        Assert.Contains("finally", connectedFit, StringComparison.Ordinal);
        var pseudoPalette = FunctionBody(source, "function Assert-CommandPalettePseudoLocale {");
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", pseudoPalette, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteInventoryNotice", pseudoPalette, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteDefaultResultsFit", pseudoPalette, StringComparison.Ordinal);
        Assert.Contains("command-palette-pseudo-", pseudoPalette, StringComparison.Ordinal);

        var missingGuide = FunctionBody(source, "function Assert-MissingGuideJourney {");
        Assert.Contains("$errorIcon = By-Id 'UserGuideErrorIcon'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("The user guide read-failure icon is not visible inside the dialog",
            missingGuide, StringComparison.Ordinal);
        Assert.Contains("By-Id 'UserGuideStatus'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("Get-PaletteGroupHeader 'Actions'", body, StringComparison.Ordinal);
        Assert.Contains("Send-Text 'user guide'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("'the missing user guide opened from the palette action'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("'SessionStatusButton' -Escape -GoneId 'UserGuideText'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("Assert-UserGuideHighContrastForeground $errorIcon 'critical error icon'",
            missingGuide, StringComparison.Ordinal);
        Assert.Contains("'critical error icon' 0 1 'WindowText'", missingGuide,
            StringComparison.Ordinal);

        var foreground = FunctionBody(source, "function Assert-ForegroundWindow {");
        Assert.Contains("$process.MainWindowHandle", foreground, StringComparison.Ordinal);
        Assert.Contains("[PodWinSmoke.ForegroundDiagnostics]::DescribeForeground($foreground)", foreground,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"ForegroundDeclined; Expected=$handle; Foreground=$foreground; $foregroundDiagnostics\"",
            foreground, StringComparison.Ordinal);
        Assert.Contains("ForegroundPid=", foreground, StringComparison.Ordinal);
        Assert.Contains("ForegroundProcess=", foreground, StringComparison.Ordinal);
        Assert.Contains("ForegroundClass=", foreground, StringComparison.Ordinal);
        Assert.Contains(
            "'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'",
            foreground, StringComparison.Ordinal);
        Assert.Contains("throw 'Windows declined the foreground request", foreground, StringComparison.Ordinal);
        var diagnostics = FunctionBody(source, "function Initialize-ForegroundDiagnostics {");
        Assert.Contains("if (handle == System.IntPtr.Zero)", diagnostics, StringComparison.Ordinal);
        Assert.Contains(
            "\"ForegroundPid=0; ForegroundProcess=<none>; ForegroundClass=<none>\"",
            diagnostics, StringComparison.Ordinal);
        Assert.Contains(
            "var processIdText = processId == 0\n        ? \"<unavailable>\"\n        : processId.ToString(",
            diagnostics, StringComparison.Ordinal);
        Assert.Equal(3, diagnostics.Split("Sanitize(", StringSplitOptions.None).Length - 1);
        Assert.Contains("processName = Sanitize(", diagnostics, StringComparison.Ordinal);
        Assert.Contains("className = Sanitize(buffer.ToString(), \"<unavailable>\")", diagnostics,
            StringComparison.Ordinal);
        var sendChord = FunctionBody(source, "function Send-Chord(");
        var sendText = FunctionBody(source, "function Send-Text(");
        Assert.Contains("Assert-ForegroundWindow", sendChord, StringComparison.Ordinal);
        Assert.Contains("Assert-ForegroundWindow", sendText, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowFallback", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PostChord", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PostText", source, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", sendChord, StringComparison.Ordinal);
        Assert.DoesNotContain("ValuePattern", sendText, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionFlyoutCapabilityIsRepeatedAndCapturedInLightForBothSessionOwners()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
        Assert.Equal(2, Regex.Count(source, @"Assert-SessionFlyoutCapabilityInLight `"));
        Assert.Contains("session-flyout-capability-light", source, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessAssertsContainmentAndThemeForFakeOnlyDialogs()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains("if ($DialogGeometry -and $Maximize) { throw", source,
            StringComparison.Ordinal);
        Assert.DoesNotMatch(@"if \(\$DialogGeometry\) \{ \$startInfo\.Arguments", source);
        Assert.Contains(
            "if ($MinimumSize -or $DialogGeometry -or $PseudoLocale -or $LongSessionName -or $Arm64) { Set-MinimumWindow }",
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
            "$value.Current.Name -ceq 'PATH=<redacted>'",
            journey, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ImageDetailsEnvironmentValue'", journey, StringComparison.Ordinal);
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
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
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
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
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
    public void DialogGeometryHarnessPinsGuideFocusAndCancelsTheUnavailablePullWarning()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("for ($guideAttempt = 1; $guideAttempt -le 3; $guideAttempt++)", journey,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId 'UserGuideExternalLink' \"$theme user guide hyperlink reached with Tab\"",
            journey, StringComparison.Ordinal);
        Assert.Contains("$stillPresent.Current.Name -cne 'official WSLc setup guide, opens in your browser'",
            journey, StringComparison.Ordinal);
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
        var right = journey.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x27)", shiftTab, StringComparison.Ordinal);
        Assert.True(tab >= 0 && shiftTab > tab && right > shiftTab,
            "user guide keyboard assertions must run Tab, Shift+Tab, then Right");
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
        Assert.Contains("Get-ResourceValue 'ImagePullDialogUnavailable.Message'", unavailable, StringComparison.Ordinal);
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
        var openFlyout = unavailable.IndexOf("Find-VisibleSessionFlyoutElement 'SessionFlyout'", openAction,
            StringComparison.Ordinal);
        var noConsent = unavailable.IndexOf("if (Visible-Name 'Pull this image?')", openFlyout,
            StringComparison.Ordinal);
        var noDispatch = unavailable.IndexOf("Assert-Calls $Calls $Trace", noConsent, StringComparison.Ordinal);
        Assert.True(openAction > trace && openFlyout > openAction && noConsent > openFlyout && noDispatch > noConsent,
            "Open session controls must dismiss the warning and open the flyout without consent or dispatch");
        var pullCall = journey.IndexOf("Assert-ImagePullUnavailable $theme 2 $trace", StringComparison.Ordinal);
        Assert.True(pullCall >= 0 && journey.IndexOf(
            "Select-Navigation 'NavigateContainers'", pullCall, StringComparison.Ordinal) > pullCall,
            "the unavailable pull warning must run on Images in each theme");
    }

    [Fact]
    public void TitleBarJourneyProvesInactiveDimmingAndRightToLeftMirroring()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        Assert.Contains(".PARAMETER TitleBar", source, StringComparison.Ordinal);
        Assert.Contains("if ($TitleBar) {\n        $phase = 'title bar dimming and right-to-left'\n" +
            "        Assert-TitleBarJourney\n        return", source, StringComparison.Ordinal);

        var dimming = FunctionBody(source, "function Assert-TitleBarDimming {");
        Assert.Contains("Restore-PodWinForeground", dimming, StringComparison.Ordinal);
        Assert.DoesNotContain("ForegroundUnavailable", dimming, StringComparison.Ordinal);
        Assert.DoesNotContain("if (-not (Restore-PodWinForeground", dimming, StringComparison.Ordinal);
        Assert.Contains("-not ($inactive -le $active * 0.85 -and $inactive -le $active - 0.08)", dimming,
            StringComparison.Ordinal);
        Assert.Contains("if ([Math]::Abs($restored - $active) -gt 0.08) {", dimming, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-TitleBarJourney {");
        var dimmingCall = journey.IndexOf("Assert-TitleBarDimming", StringComparison.Ordinal);
        var ltrClose = journey.IndexOf("Close-CleanlyAndAssert 'the left-to-right run'", StringComparison.Ordinal);
        var rtlLaunch = journey.IndexOf("$info.Arguments = '--native-smoke-rtl'", StringComparison.Ordinal);
        Assert.True(dimmingCall >= 0 && ltrClose > dimmingCall && rtlLaunch > ltrClose,
            "The LTR clean close must run after dimming and before the right-to-left launch.");

        var rtl = FunctionBody(source, "function Assert-TitleBarRightToLeft($Ltr) {");
        Assert.Contains("$overlap = @($parts | Where-Object { $r[$_].Right -gt $caption })", rtl, StringComparison.Ordinal);
        Assert.Contains("if ($overlap) {", rtl, StringComparison.Ordinal);
        Assert.Contains("$Ltr.Session.Left -gt $Ltr.Search.Left -and $r.Session.Left -lt $r.Search.Left",
            rtl, StringComparison.Ordinal);
        Assert.Contains("$r.Session.IntersectsWith($r.Search)", rtl, StringComparison.Ordinal);
        Assert.Contains("$ltrOrdered = $Ltr.Back.Left -lt $Ltr.Toggle.Left -and $Ltr.Toggle.Left -lt $Ltr.Icon.Left -and " +
            "$Ltr.Icon.Left -lt $Ltr.Title.Left", rtl, StringComparison.Ordinal);
        Assert.Contains("$mirrored = $r.Back.Left -gt $r.Toggle.Left -and $r.Toggle.Left -gt $r.Icon.Left -and " +
            "$r.Icon.Left -gt $r.Title.Left", rtl, StringComparison.Ordinal);
        Assert.Contains("if (-not $ltrOrdered -or -not $mirrored) {", rtl, StringComparison.Ordinal);
        Assert.Contains("Search = By-Id 'CommandPaletteButton'; Session = By-Id 'SessionStatusButton'",
            source, StringComparison.Ordinal);
        Assert.Contains("session trailing edge is $captionGapDip DIP from caption buttons", source,
            StringComparison.Ordinal);
        var alignment = FunctionBody(source,
            "function Assert-TitleBarCaptionAlignment([string] $Label) {");
        Assert.Contains(
            "$nativeMatches[0].Width - $rect.Width",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$nativeWidthDelta -gt $nativeRegionTolerancePixels", alignment,
            StringComparison.Ordinal);
        Assert.Contains("$nativeHeightDelta -gt $nativeRegionTolerancePixels", alignment,
            StringComparison.Ordinal);
        Assert.Contains(
            "$nativePartRegions.Search.IntersectsWith($nativePartRegions.Session)",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$sessionDip = $r.Session.Height / $scale.Rasterization", alignment,
            StringComparison.Ordinal);
        Assert.Contains("$oneLineMax = (16 * $scale.Text) + 22", alignment, StringComparison.Ordinal);
        Assert.Contains("if ($sessionDip -gt $oneLineMax) {", alignment, StringComparison.Ordinal);
        Assert.Contains("session status pill is", alignment, StringComparison.Ordinal);
        Assert.Contains("session status pill is $sessionDip DIP tall; one-line maximum is $oneLineMax DIP",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("$r.Session.Height -gt $r.Search.Height + 2", alignment,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$r.Session.Height -gt $r.Bar.Height", alignment, StringComparison.Ordinal);

        Assert.Equal("--native-smoke-rtl", NativeSmokeRuntime.RightToLeftArgument);
        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs")).ReplaceLineEndings("\n");
        Assert.Contains("InputNonClientPointerSource.GetForWindowId(AppWindow.Id)", window);
        Assert.Contains("NonClientRegionKind.Passthrough", window);
        Assert.Contains("NonClientRegionKind.Caption", window);
        var flow = window.IndexOf("Root.FlowDirection = FlowDirection.RightToLeft;", StringComparison.Ordinal);
        Assert.True(flow >= 0, "MainWindow must set FlowDirection.RightToLeft for the smoke argument.");
        var smokeOpen = window.LastIndexOf("#if PODWIN_UI_SMOKE", flow, StringComparison.Ordinal);
        var smokeClose = window.IndexOf("#endif", flow, StringComparison.Ordinal);
        Assert.True(smokeOpen >= 0 && smokeOpen < flow && flow < smokeClose,
            "FlowDirection.RightToLeft must be set only inside the PODWIN_UI_SMOKE block.");

        var text = File.ReadAllText(RepoFile("docs", "development.rst")).ReplaceLineEndings("\n");
        Assert.Contains("``-TitleBar``", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleBarCompactHarnessAllowsOnlyTheExpectedCollapsedTitle()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var parts = FunctionBody(source, "function Get-TitleBarParts([switch] $AllowHiddenBack) {");
        Assert.Contains(
            "$allowedHidden = ($AllowHiddenBack -and $name -eq 'Back') -or $name -eq 'Title'",
            parts, StringComparison.Ordinal);

        var alignment = FunctionBody(source, "function Assert-TitleBarCaptionAlignment([string] $Label) {");
        var width = alignment.IndexOf("$titleBarDipWidth = $r.Bar.Width / $scale.Rasterization",
            StringComparison.Ordinal);
        var hidden = alignment.IndexOf(
            "$hiddenByCompactState = $part -eq 'Title' -and $titleBarDipWidth -lt 1000",
            StringComparison.Ordinal);
        var missing = alignment.IndexOf(
            "if ($part -ne 'Back' -and -not $hiddenByCompactState)",
            StringComparison.Ordinal);
        var search = alignment.IndexOf("foreach ($part in 'Search', 'Session')",
            StringComparison.Ordinal);
        var gap = alignment.IndexOf("[Math]::Abs($captionGapDip - 16) -gt 2",
            StringComparison.Ordinal);
        Assert.True(width >= 0 && hidden > width && missing > hidden &&
            search > missing && gap > 0 && gap < search, alignment);
        Assert.Contains("Search = By-Id 'CommandPaletteButton'; Session = By-Id 'SessionStatusButton'",
            parts, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleBarActivationRestoresItsVisibleTemplateStates()
    {
        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        Assert.Contains("Activated += Window_Activated;", window, StringComparison.Ordinal);
        Assert.Contains(
            "titleBarInsets.ApplyActivationState(\n" +
            "            args.WindowActivationState != WindowActivationState.Deactivated);",
            window, StringComparison.Ordinal);
        Assert.Contains("titleBarInsets.Apply();\n" +
            "                ScheduleTitleBarPassthroughRefresh();", window,
            StringComparison.Ordinal);
        Assert.Contains("titleBarActivationRefresh.Interval = TimeSpan.FromMilliseconds(100);",
            window, StringComparison.Ordinal);
        Assert.Contains("titleBarActivationRefresh.IsRepeating = true;",
            window, StringComparison.Ordinal);
        Assert.Contains("Tick += (_, _) => titleBarInsets.RefreshActivationState();",
            window, StringComparison.Ordinal);
        Assert.Contains("ScheduleTitleBarPassthroughRefresh();", window,
            StringComparison.Ordinal);
        Assert.Contains("ShellTitleBar.InvalidateMeasure();", window, StringComparison.Ordinal);

        Assert.Contains(
            "titleBarInsets = new(\n" +
            "            ShellTitleBar,\n" +
            "            AppWindow.TitleBar,\n" +
            "            AppWindow.Id,\n" +
            "            WinRT.Interop.WindowNative.GetWindowHandle(this));",
            window, StringComparison.Ordinal);

        var host = File.ReadAllText(RepoFile(
            "src", "PodWin.App", "Shell", "TitleBarInsetCorrection.cs")).ReplaceLineEndings("\n");
        foreach (var state in new[]
        {
            "BackButtonVisible", "PaneToggleButtonVisible", "LeftHeaderVisible", "IconVisible",
            "TitleTextVisible", "SubtitleTextVisible", "ContentVisible", "RightHeaderVisible",
            "BackButtonDeactivated", "PaneToggleButtonDeactivated", "LeftHeaderDeactivated",
            "IconDeactivated", "TitleTextDeactivated", "SubtitleTextDeactivated",
            "ContentDeactivated", "RightHeaderDeactivated"
        })
        {
            Assert.Contains($"\"{state}\"", host, StringComparison.Ordinal);
        }
        Assert.Contains("VisualStateManager.GoToState(titleBar, state, useTransitions: false)",
            host, StringComparison.Ordinal);
        Assert.Contains("RefreshActivationState() =>", host, StringComparison.Ordinal);
        Assert.Contains("GetForegroundWindow() == windowHandle", host, StringComparison.Ordinal);
        Assert.Contains("ApplyActivationState(bool active)", host, StringComparison.Ordinal);
        Assert.DoesNotContain("bool? isActive", host, StringComparison.Ordinal);
        Assert.Contains(
            "SetRegionRects(NonClientRegionKind.Passthrough, regions)",
            host, StringComparison.Ordinal);
        Assert.Contains("XamlRoot is not { Content: UIElement coordinateRoot } root",
            host, StringComparison.Ordinal);
        Assert.Contains("element.TransformToVisual(coordinateRoot)",
            host, StringComparison.Ordinal);
        Assert.Contains("TitleBarLayout.PassthroughRegion(", host, StringComparison.Ordinal);
        Assert.Contains("titleBarPassthroughRefresh.Interval = TimeSpan.FromMilliseconds(100);",
            window, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeTitleBarRegionsAreReadAfterASettledLoadedLayout()
    {
        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        var timerStart = window.IndexOf("var titleBarRegionRefresh = DispatcherQueue.CreateTimer();",
            StringComparison.Ordinal);
        var reportStart = window.IndexOf("void ReportSmokeState()", timerStart, StringComparison.Ordinal);
        var reportEnd = window.IndexOf("NativeSmokeRuntime.Instance.Changed", reportStart,
            StringComparison.Ordinal);
        Assert.True(timerStart >= 0 && reportStart > timerStart && reportEnd > reportStart);
        var timer = window[timerStart..reportStart];
        var report = window[reportStart..reportEnd];

        Assert.Contains("titleBarRegionRefresh.Interval = TimeSpan.FromMilliseconds(250);",
            timer, StringComparison.Ordinal);
        Assert.Contains(
            "if (closing || !ShellTitleBar.IsLoaded || ShellTitleBar.XamlRoot is null)",
            timer, StringComparison.Ordinal);
        Assert.Contains("InputNonClientPointerSource.GetForWindowId(AppWindow.Id)",
            timer, StringComparison.Ordinal);
        Assert.Contains("GetRegionRects(NonClientRegionKind.Passthrough)",
            timer, StringComparison.Ordinal);
        Assert.Contains("GetRegionRects(NonClientRegionKind.Caption)",
            timer, StringComparison.Ordinal);
        Assert.DoesNotContain("InputNonClientPointerSource", report, StringComparison.Ordinal);
        Assert.Contains(
            "ShellTitleBar.LayoutUpdated += (_, _) => ScheduleTitleBarRegionRefresh();",
            window, StringComparison.Ordinal);

        var harness = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "PassthroughRegions=(?<Passthrough>[^;]+);CaptionRegions=(?<Caption>[^;]+)",
            FunctionBody(harness, "function Get-NativeTitleBarRegions {"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeAssertsCompactTitleBarSearchMinimumTargetInBothNarrowScenarios()
    {
        var harness = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var alignment = FunctionBody(harness, "function Assert-TitleBarCaptionAlignment(");

        Assert.Contains("$searchDipWidth = $r.Search.Width / $scale.Rasterization",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$searchDipHeight = $r.Search.Height / $scale.Rasterization",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$searchDipWidth -lt 32 -or $searchDipHeight -lt 32",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "native Passthrough size differs by $nativeWidthDelta by $nativeHeightDelta px",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$Label native passthrough regions to contain the interactive title-bar controls",
            alignment, StringComparison.Ordinal);
        Assert.Contains("$barHeightExcess = $close.Height - $r.Bar.Height", alignment,
            StringComparison.Ordinal);
        Assert.Contains("if ($barHeightExcess -gt 2)", alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("if ([Math]::Abs($barHeightExcess) -gt 2", alignment,
            StringComparison.Ordinal);

        var titleBarJourney = FunctionBody(harness, "function Assert-TitleBarJourney {");
        Assert.Contains("Assert-TitleBarCaptionAlignment 'left-to-right'",
            titleBarJourney,
            StringComparison.Ordinal);
        Assert.Contains("Set-MinimumWindow",
            titleBarJourney,
            StringComparison.Ordinal);
        Assert.Contains("Assert-TitleBarCaptionAlignment 'minimum size'",
            FunctionBody(harness, "function Set-MinimumWindow {"),
            StringComparison.Ordinal);
        Assert.Contains("if ($RightToLeft -and -not $TitleBar) {", harness,
            StringComparison.Ordinal);
        Assert.Contains(
            "NOTE: -RightToLeft is combined with -TitleBar; TitleBar runs its own right-to-left phase.",
            harness,
            StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedImagePullJourneyDisconnectsBeforeConnectingTheOwnedSession()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");
        var externalConnect = journey.IndexOf("Assert-Calls 2 $externalConnectTrace", StringComparison.Ordinal);
        var disconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", externalConnect, StringComparison.Ordinal);
        var cleared = journey.IndexOf("PASS: ImagePull Disconnect cleared the external picker selection.",
            disconnect, StringComparison.Ordinal);
        var connect = journey.IndexOf("Invoke-Button 'ConnectButton'", cleared, StringComparison.Ordinal);
        var switched = journey.IndexOf("Assert-Calls 2 $switchTrace", connect, StringComparison.Ordinal);

        Assert.DoesNotContain(-1, new[] { externalConnect, disconnect, cleared, connect, switched });
        Assert.True(new[] { externalConnect, disconnect, cleared, connect, switched }
            .Zip(new[] { externalConnect, disconnect, cleared, connect, switched }.Skip(1))
            .All(pair => pair.First < pair.Second));
        var accent = FunctionBody(source, "function Measure-CommandPaletteAccentFill([string] $Theme) {");
        Assert.Contains(
            "Close-Dialog 'Command palette accent reference' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'",
            accent, StringComparison.Ordinal);
        var accentUse = journey.IndexOf(
            "$lightAccentFill = Measure-CommandPaletteAccentFill 'Light'", StringComparison.Ordinal);
        var pullReferenceOpen = journey.IndexOf(
            "$pullReference = Open-ImagePullDialog $reference", accentUse, StringComparison.Ordinal);
        Assert.True(accentUse >= 0 && pullReferenceOpen > accentUse);
    }

    [Fact]
    public void OwnedImagePullJourneyDeclinesThenConfirmsAndListsOnlyTheFixtureThroughTheFake()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains("$reference = 'example.invalid/podwin/pulled:fixture'", journey, StringComparison.Ordinal);
        Assert.Contains("$pullTrace = \"$connectTrace,owned:image-pull\"", journey, StringComparison.Ordinal);
        Assert.Contains("$refreshTrace = \"$pullTrace,gate:Inventory,info,owned:containers,owned:images\"", journey,
            StringComparison.Ordinal);
        Assert.Contains(
            "$expectedReviewName = Get-ExpectedUiText (Get-ResourceValue 'ImagePullDialog.PrimaryButtonText')",
            journey, StringComparison.Ordinal);
        Assert.Contains("Get-ExpectedUiText (", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ImagePullReference.AutomationProperties.HelpText'", journey,
            StringComparison.Ordinal);

        var consent = journey.IndexOf(
            "Visible-Name $pullConsentTitle } 'pull consent title'", StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", consent, StringComparison.Ordinal);
        var declineTrace = journey.IndexOf("Assert-Calls 2 $connectTrace", decline, StringComparison.Ordinal);
        var declinedStatus = journey.IndexOf(
            "if (By-Name $pullCompleted) { throw 'Declined pull reported completion.' }",
            declineTrace, StringComparison.Ordinal);
        var declinedRead = journey.IndexOf("$null = Read-OwnedStatus $declinedMessage 'declined check state (before the confirmed pull)'",
            declinedStatus, StringComparison.Ordinal);
        var confirm = journey.IndexOf("'pull consent title (confirm)'", declinedRead, StringComparison.Ordinal);
        var confirmButton = journey.IndexOf("Invoke-Button 'PrimaryButton'", confirm, StringComparison.Ordinal);
        var completion = journey.IndexOf("'pull completion status'", confirmButton, StringComparison.Ordinal);
        var pullTrace = journey.IndexOf("Assert-Calls 2 $pullTrace", completion, StringComparison.Ordinal);
        var absentBeforeRefresh = journey.IndexOf("if (By-Name 'example.invalid/podwin/pulled') { throw 'The pulled image appeared before inventory was refreshed.' }",
            pullTrace, StringComparison.Ordinal);
        var refresh = journey.IndexOf("Invoke-Button 'ImagePullRefresh'", absentBeforeRefresh, StringComparison.Ordinal);
        var refreshTrace = journey.IndexOf("Assert-Calls 2 $refreshTrace", refresh, StringComparison.Ordinal);
        var imageList = journey.IndexOf("Assert-InventoryViewport 'ImageInventory'", refreshTrace, StringComparison.Ordinal);
        var withinList = journey.IndexOf("Test-VisibleBounds $element $imageList.Current.BoundingRectangle", imageList, StringComparison.Ordinal);
        var rowVisible = journey.IndexOf("Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'pulled image row'",
            withinList, StringComparison.Ordinal);
        var shown = journey.IndexOf("Write-Host \"PASS: image pull declined without dispatch, then confirmed, completed, and listed after refresh; $refreshTrace\"",
            rowVisible, StringComparison.Ordinal);
        int[] steps = [consent, decline, declineTrace, declinedStatus, declinedRead, confirm, confirmButton, completion,
            pullTrace, absentBeforeRefresh, refresh, refreshTrace, imageList, withinList, rowVisible, shown];
        Assert.DoesNotContain(-1, steps);
        Assert.True(steps.Zip(steps.Skip(1)).All(pair => pair.First < pair.Second),
            "image pull steps must run in the harness order: decline, dispatch-free check, declined status, confirm, completion, absent, refresh, on-screen");
        Assert.DoesNotContain("Invoke-Button 'RefreshButton'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellSnapshotStaleAfterPull'", journey,
            StringComparison.Ordinal);
        Assert.Contains("-not $status -or $status.Current.IsOffscreen", journey, StringComparison.Ordinal);

        var fake = File.ReadAllText(RepoFile("src", "PodWin.App", "NativeSmokeRuntime.cs")).ReplaceLineEndings("\n");
        Assert.Contains("internal const string OwnedPullReference = \"example.invalid/podwin/pulled:fixture\";", fake,
            StringComparison.Ordinal);
        Assert.Contains("private sealed class OwnedOwner(NativeSmokeRuntime fixture) : ISessionOwner, IImagePullOwner", fake,
            StringComparison.Ordinal);
        var pullStart = fake.IndexOf("private void PullOwnedImage(", StringComparison.Ordinal);
        var pullEnd = fake.IndexOf("private sealed class OwnedOwner", pullStart, StringComparison.Ordinal);
        Assert.True(pullStart >= 0 && pullEnd > pullStart, "the fake pull must stay in PullOwnedImage");
        var pullBody = fake[pullStart..pullEnd];
        var reject = pullBody.IndexOf("if (request != new ImagePullRequest(OwnedPullReference))", StringComparison.Ordinal);
        var record = pullBody.IndexOf("trace.Add(\"owned:image-pull\");", StringComparison.Ordinal);
        Assert.True(reject >= 0 && record > reject, "the fake must reject any other reference before it records the pull");
        Assert.Contains("throw new InvalidOperationException(\"Native smoke accepts one synthetic pull reference.\");", pullBody,
            StringComparison.Ordinal);
        Assert.Contains("ownedImagePulled ? pulledImageList : \"\"", fake, StringComparison.Ordinal);

        var appSources = Directory.EnumerateFiles(RepoFile("src", "PodWin.App"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith($"{Path.DirectorySeparatorChar}NativeSmokeRuntime.cs", StringComparison.OrdinalIgnoreCase));
        foreach (var path in appSources)
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("example.invalid/podwin/pulled", text, StringComparison.Ordinal);
            Assert.DoesNotContain("owned:image-pull", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OwnedImagePullFailureAndCancelContractIsPinnedThroughTheHarnessAndFake()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains("$failTrace = \"$refreshTrace,owned:image-pull-fail\"", journey, StringComparison.Ordinal);
        Assert.Contains("$cancelTrace = \"$failTrace,owned:image-pull-cancel\"", journey, StringComparison.Ordinal);
        Assert.Contains("$finalTrace = \"$cancelTrace,gate:Inventory,info,owned:containers,owned:images\"", journey,
            StringComparison.Ordinal);

        Assert.Contains(
            "$completed = $pullCompleted", journey, StringComparison.Ordinal);
        Assert.Contains(
            "$failedNotice = Get-ExpectedUiText (Get-ResourceValue 'OperationFailedImagePull')",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$canceledStatus = Get-ExpectedUiText (Get-ResourceValue 'ImagePullCanceled')",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("$failedStatus", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("the image pull failure status", journey, StringComparison.Ordinal);

        int Step(string needle, int from)
        {
            var index = from < 0 ? -1 : journey.IndexOf(needle, from, StringComparison.Ordinal);
            Assert.True(index >= 0, $"the harness must still contain, in order: {needle}");
            return index;
        }

        var completedOutcome = Step("$completedOutcome = Wait-InViewport { By-Id 'ImagePullOutcome' } 'the pull completed result notice'", 0);
        var framingFocus = Step("$null = Wait-InViewport { By-Id 'ImagesPullOpenButton' } 'the Pull image button in the completed framing'", completedOutcome);
        var framingJoint = Step("'the Pull image button and result notice share one viewport'", framingFocus);
        var completedShot = Step("Save-DetailsScreenshot 'image-pull-completed'", framingJoint);
        var completedCalls = Step("Assert-Calls 2 $pullTrace", completedShot);
        var failBox = Step("Open-ImagePullDialog 'example.invalid/podwin/failing:fixture'", completedCalls);
        var failConsent = Step("'pull consent title (failure)'", failBox);
        var failNotice = Step(
            "Wait-ForUi { Visible-Name $operationFailedTitle } 'visible failure outcome title'",
            failConsent);
        var failMessage = Step("Wait-ForUi { By-Name $failedNotice } 'the honest image pull failure message'", failNotice);
        var failAbsent = Step("Wait-InViewport { By-Id 'ImagePullRefresh' } 'the failed pull refresh action'", failMessage);
        var failStatus = Step("'the duplicate stale inventory sentence hidden behind the failed pull outcome'", failAbsent);
        var failCalls = Step("Assert-Calls 2 $failTrace", failStatus);
        var failNoCompletion = Step("if (By-Name $completed) { throw 'A failed pull reported completion.' }", failCalls);
        var cancelBox = Step("Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'", failNoCompletion);
        var declineConsent = Step("'pull consent title (decline before cancel)'", cancelBox);
        var declineNotice = Step("-not (By-Id 'ImagePullOutcome') -and -not (By-Name $failedNotice)", declineConsent);
        var declineMessage = Step("'the declined new pull draft leaves no stale outcome'", declineNotice);
        var declineCalls = Step("Assert-Calls 2 $failTrace", declineMessage);
        var cancelConfirm = Step("'pull consent title (cancel)'", declineCalls);
        var cancelProgress = Step(
            "Wait-ForUi { By-NamePrefix $progressPrefix } 'the in-flight pull progress'",
            cancelConfirm);
        var clearedNotice = Step("'the previous pull failure notice cleared on the confirmed retry'", cancelProgress);
        var inProgressShot = Step("Save-DetailsScreenshot 'image-pull-in-progress'", clearedNotice);
        var cancelInvoke = Step("Invoke-Button 'ImagePullCancel'", inProgressShot);
        var cancelStatus = Step("Wait-ForUi { By-Name $canceledStatus } 'the shipped cancellation status'", cancelInvoke);
        var cancelAbsent = Step("throw 'The previous pull failure notice reappeared after the cancellation settled.'", cancelStatus);
        var canceledShot = Step("Save-DetailsScreenshot 'image-pull-canceled'", cancelAbsent);
        var cancelCalls = Step("Assert-Calls 2 $cancelTrace", canceledShot);
        var cancelNoCompletion = Step("if (By-Name $completed) { throw 'A canceled pull reported completion.' }", cancelCalls);
        var finalRefresh = Step("Invoke-Button 'ImagesRefreshButton'", cancelNoCompletion);
        var finalCalls = Step("Assert-Calls 2 $finalTrace", finalRefresh);
        var notListed = Step("if ((By-Name 'example.invalid/podwin/failing') -or (By-Name 'example.invalid/podwin/cancelable')) {", finalCalls);
        var shown = Step("Write-Host \"PASS: failed pull showed the honest error", notListed);
        int[] steps = [completedOutcome, framingFocus, framingJoint, completedShot, completedCalls, failBox, failConsent,
            failNotice, failMessage, failAbsent, failStatus, failCalls, failNoCompletion, cancelBox, declineConsent, declineNotice,
            declineMessage, declineCalls, cancelConfirm, cancelProgress, clearedNotice, inProgressShot, cancelInvoke,
            cancelStatus, cancelAbsent, canceledShot, cancelCalls, cancelNoCompletion, finalRefresh, finalCalls, notListed, shown];
        Assert.True(steps.Zip(steps.Skip(1)).All(pair => pair.First < pair.Second),
            "completed framing, failure, decline, cancel, cleared-notice, absence, final refresh, and not-listed steps must run in harness order");
        var outcomeNotice = Step("ImagePullOutcome", 0);
        Step("ImagePullProgress", outcomeNotice);

        var fake = File.ReadAllText(RepoFile("src", "PodWin.App", "NativeSmokeRuntime.cs")).ReplaceLineEndings("\n");
        Assert.Contains("internal const string FailingPullReference = \"example.invalid/podwin/failing:fixture\";", fake,
            StringComparison.Ordinal);
        Assert.Contains("internal const string CancelablePullReference = \"example.invalid/podwin/cancelable:fixture\";", fake,
            StringComparison.Ordinal);
        var pullStart = fake.IndexOf("public async Task PullImageAsync(ImagePullRequest request", StringComparison.Ordinal);
        var pullEnd = fake.IndexOf("public void Terminate()", pullStart, StringComparison.Ordinal);
        Assert.True(pullStart >= 0 && pullEnd > pullStart, "the fake owner's PullImageAsync must be present");
        var owner = fake[pullStart..pullEnd];
        var failing = owner.IndexOf("if (request == new ImagePullRequest(FailingPullReference))", StringComparison.Ordinal);
        var cancelable = owner.IndexOf("if (request == new ImagePullRequest(CancelablePullReference))", failing + 1,
            StringComparison.Ordinal);
        var delegation = owner.IndexOf("fixture.PullOwnedImage(request, progress);", cancelable + 1, StringComparison.Ordinal);
        Assert.True(failing >= 0 && cancelable > failing && delegation > cancelable,
            "the failing and cancelable references must be handled before the success path");
        var failBlock = owner[failing..cancelable];
        var cancelBlock = owner[cancelable..delegation];
        var failRecord = failBlock.IndexOf("fixture.Record(\"owned:image-pull-fail\");", StringComparison.Ordinal);
        var failThrow = failBlock.IndexOf("throw new ImagePullException(", failRecord + 1, StringComparison.Ordinal);
        Assert.True(failRecord >= 0 && failThrow > failRecord,
            "the failing reference must record owned:image-pull-fail and then throw ImagePullException");
        Assert.Contains("try { await Task.Delay(Timeout.Infinite, cancellationToken); }", cancelBlock, StringComparison.Ordinal);
        var cancelRecord = cancelBlock.IndexOf("fixture.Record(\"owned:image-pull-cancel\");", StringComparison.Ordinal);
        var rethrow = cancelBlock.IndexOf("throw;", cancelRecord + 1, StringComparison.Ordinal);
        Assert.True(cancelRecord > 0 && rethrow > cancelRecord && cancelBlock.Contains("catch (OperationCanceledException)"),
            "the cancelable reference must record owned:image-pull-cancel from its token cancellation and rethrow");

        var boundary = File.ReadAllText(RepoFile("src", "PodWin.App", "OperationErrorBoundary.cs"));
        Assert.Contains("ImagePullException => \"OperationFailedImagePull\"", boundary, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentOperationConsentArgumentSelectsOneNativeSmokeOnlyScenario()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.AgentOperationConsentArgument]);
        Assert.True(runtime.IsAgentOperationConsent);
        Assert.Equal(AgentMcpState.Serving, runtime.AgentSandbox.State);
        Assert.Equal(0, runtime.AgentSandboxOperations);
        Assert.Contains(runtime.AgentSandbox.SandboxList,
            sandbox => sandbox.Id == NativeSmokeRuntime.AgentOperationExistingId);
        Assert.True(runtime.AgentSandbox.Configurations!.ContainsKey(
            NativeSmokeRuntime.AgentOperationExistingId));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument, NativeSmokeRuntime.VolumesArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument, NativeSmokeRuntime.AgentSandboxesKillArgument]));
    }

    [Fact]
    public async Task AgentOperationConsentRecordsOnlyTheOperationWhoseConsentWasAccepted()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        var session = new AgentSandboxSession();
        var dialogs = new AgentOperationDialogs([false, false, false, true]);
        var consent = new AgentSandboxConsent(session, dialogs, new InlineAgentDispatcher());
        var manager = new AgentOperationManager(() => consent, runtime);
        var scenario = new NativeSmokeAgentOperationConsentScenario(session, manager, runtime);

        await scenario.RunAsync(default);

        Assert.Equal(
            [SandboxOperation.Create, SandboxOperation.Execute,
                SandboxOperation.Destroy, SandboxOperation.Create],
            dialogs.RequestedOperations.ToArray());
        Assert.Equal(1, runtime.AgentSandboxOperations);
        Assert.True(NativeSmokeRuntime.AgentOperationArgv.SequenceEqual(dialogs.Requests[1].Argv));
        Assert.True(session.IsEnabled);
    }

    [Theory]
    [InlineData(SandboxOperation.Create)]
    [InlineData(SandboxOperation.Execute)]
    [InlineData(SandboxOperation.Destroy)]
    public async Task NativeSmokeSandboxManagerRequiresAnAuthorizationLease(SandboxOperation operation)
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        var session = new AgentSandboxSession();
        var authorizer = new AgentOperationAuthorizer();
        var manager = new AgentOperationManager(() => authorizer, runtime);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            InvokeNativeSmokeOperationAsync(manager, operation));
        Assert.Equal(0, runtime.AgentSandboxOperations);

        authorizer.Granted = true;
        await InvokeNativeSmokeOperationAsync(manager, operation);
        Assert.Equal(1, runtime.AgentSandboxOperations);
        Assert.Equal(1, authorizer.Releases);
    }

    [Fact]
    public void AgentOperationConsentUsesTheRealWinUiPathAndStaysOutOfRelease()
    {
        var project = XDocument.Load(RepoFile("src", "PodWin.App", "PodWin.App.csproj"));
        var releaseGroup = Assert.Single(project.Descendants("ItemGroup"),
            group => (string?)group.Attribute("Condition") == "'$(Configuration)' != 'NativeSmoke'");
        Assert.Contains(releaseGroup.Elements("Compile"),
            element => (string?)element.Attribute("Remove") == "NativeSmokeRuntime.cs");
        Assert.Contains(releaseGroup.Elements("Compile"),
            element => (string?)element.Attribute("Remove") == "NativeSmokeSandboxServices.cs");
        var nativeGroup = Assert.Single(project.Descendants("ItemGroup"),
            group => (string?)group.Attribute("Condition") == "'$(Configuration)' == 'NativeSmoke'" &&
                group.Elements("Compile").Any(element =>
                    (string?)element.Attribute("Include") == @"AgentSandboxes\WinUiSandboxConsent.cs"));
        Assert.Contains(nativeGroup.Elements("Compile"), element =>
            (string?)element.Attribute("Remove") == @"AgentSandboxes\*.cs");
        var payloadGate = File.ReadAllText(RepoFile("tools", "Test-UiSmokePayload.ps1"));
        Assert.DoesNotMatch(@"'AgentMcpHost', 'AgentMcpController', 'WinUiSandboxConsent'", payloadGate);
        Assert.DoesNotContain("'WinUiSandboxDispatcher'", payloadGate, StringComparison.Ordinal);
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Contains("new AgentSandboxes.WinUiSandboxConsent(", services, StringComparison.Ordinal);
        Assert.DoesNotContain("IAgentSandboxDialogs>(p => p.GetRequiredService<NativeSmokeSandboxServices>())",
            services, StringComparison.Ordinal);
        var runtime = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs");
        Assert.Contains("AgentOperationConsentArgument", runtime, StringComparison.Ordinal);
        Assert.Contains("NativeSmokeAgentOperationConsentScenario", runtime, StringComparison.Ordinal);

        var harness = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1")).ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-AgentOperationConsentJourney {");
        Assert.Contains("Assert-AgentOperationDialog", journey, StringComparison.Ordinal);
        Assert.Contains("HasKeyboardFocus", FunctionBody(harness, "function Assert-AgentOperationDialog("),
            StringComparison.Ordinal);
        Assert.Contains("$argv = '[\"/usr/bin/printf\",\"%s\",\"native-smoke-execute\"]'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-AgentOperationCount) -ne 0", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'agent-operation-consent'", journey, StringComparison.Ordinal);
        Assert.Contains("agent:sandbox:create", journey, StringComparison.Ordinal);
        Assert.Contains(NativeSmokeRuntime.AgentOperationConsentArgument, harness, StringComparison.Ordinal);
    }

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
        NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.EmptyPickerArgument, NativeSmokeRuntime.OwnedSessionArgument]);
    }

    [Fact]
    public void EmptyPickerHarnessAssertsDiscoveryThenVisibleAccessiblePlaceholder()
    {
        var harness = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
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
        var harness = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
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
    public void SessionPickerHarnessNeverDiscoversWhileOpeningTheFlyout()
    {
        var harness = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        var openReady = FunctionBody(harness, "function Open-SessionPickerReady {");

        Assert.DoesNotContain("DiscoverButton", openReady, StringComparison.Ordinal);
        Assert.Contains("Open-SessionFlyout", openReady, StringComparison.Ordinal);
        Assert.Contains("The session picker is disabled", openReady, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagePullHarnessSwitchesExternalToOwnedThroughDisconnectThenConnect()
    {
        var harness = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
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
        var harness = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1"))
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

    private static string ResourceValue(XDocument document, string name) =>
        Assert.Single(
            document.Descendants(),
            element =>
                element.Name.LocalName == "data" &&
                (string?)element.Attribute("name") == name)
            .Element("value")!
            .Value.Trim();

    private sealed class InlineAgentDispatcher : IAgentSandboxDispatcher
    {
        public bool TryEnqueue(Action action)
        {
            action();
            return true;
        }
    }

    private sealed class AgentOperationDialogs(IEnumerable<bool> decisions) : IAgentSandboxDialogs
    {
        private readonly Queue<bool> decisions = new(decisions);
        internal List<(SandboxOperation Operation, SandboxConfig Config, Guid Id,
            ImmutableArray<string> Argv)> Requests { get; } = [];
        internal ImmutableArray<SandboxOperation> RequestedOperations =>
            Requests.Select(request => request.Operation).ToImmutableArray();
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token)
        {
            Requests.Add((operation, config, id, argv));
            return Task.FromResult(decisions.Dequeue());
        }
    }

    private sealed class AgentOperationManager : ISandboxManager
    {
        private readonly NativeSmokeSandboxOperationGate operations;
        public AgentOperationManager(Func<ISandboxAuthorizer> authorizer, NativeSmokeRuntime runtime) =>
            operations = new NativeSmokeSandboxOperationGate(authorizer, runtime);
#pragma warning disable CS0067
        public event EventHandler? Changed;
#pragma warning restore CS0067
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            operations.RunAsync(SandboxOperation.Create, config, NativeSmokeRuntime.AgentOperationCreateId, [],
                () => new SandboxInstance(NativeSmokeRuntime.AgentOperationCreateId, "", SandboxState.Running,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1), null), token);
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            operations.RunAsync(SandboxOperation.Execute, NativeSmokeRuntime.AgentOperationConfig, id, command,
                () => new ExecResult(0, "", "", false), token);
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromResult<ImmutableArray<SandboxInstance>>([]);
        public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => operations.RunAsync(
            SandboxOperation.Destroy, NativeSmokeRuntime.AgentOperationConfig, id, [], () => { }, token);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static Task InvokeNativeSmokeOperationAsync(ISandboxManager manager, SandboxOperation operation) =>
        operation switch
        {
            SandboxOperation.Create => manager.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, default),
            SandboxOperation.Execute => manager.ExecuteAsync(NativeSmokeRuntime.AgentOperationExistingId,
                NativeSmokeRuntime.AgentOperationArgv, default),
            SandboxOperation.Destroy => manager.DestroyAsync(
                NativeSmokeRuntime.AgentOperationExistingId, default),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };

    private sealed class AgentOperationAuthorizer : ISandboxAuthorizer
    {
        public bool Granted { get; set; }
        public int Releases { get; private set; }
        public Task<ISandboxAuthorizationLease?> AuthorizeAsync(SandboxOperation operation, SandboxConfig config,
            Guid id, ImmutableArray<string> argv, CancellationToken token) =>
            Task.FromResult<ISandboxAuthorizationLease?>(Granted ? new Lease(() => Releases++) : null);

        private sealed class Lease(Action release) : ISandboxAuthorizationLease
        {
            public ValueTask DisposeAsync()
            {
                release();
                return ValueTask.CompletedTask;
            }
        }
    }

    private static string RepoFile(params string[] relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return Path.Combine([directory.FullName, .. relative]);
        }

        throw new InvalidOperationException("PodWin.slnx was not found above the test output.");
    }

    private static Task<(int ExitCode, string Output, string Error)> RunExtractedPointerResetPointAsync(string body) =>
        RunExtractedHarnessFunctionsAsync(["Get-PointerResetPoint", "Get-WindowPointerResetPoint"], body);

    private static async Task<(int ExitCode, string Output, string Error)> RunExtractedHarnessFunctionsAsync(
        string[] functionNames, string body, bool injectHang = false, TimeSpan? completionBound = null,
        string? hostExecutable = null)
    {
        var names = string.Join(", ", functionNames.Select(name => $"'{name.Replace("'", "''")}'"));
        var script = $$"""
            [IO.File]::WriteAllText($env:PODWIN_EXTRACTED_HARNESS_STARTED, 'started')
            if ($env:PODWIN_EXTRACTED_HARNESS_HANG -eq 'true') { Start-Sleep -Seconds 60 }
            $ErrorActionPreference = 'Stop'
            Set-StrictMode -Version Latest
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $functionAsts = @()
            foreach ($name in {{names}}) {
                $functionAst = $ast.Find(
                    { param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $name }, $true)
                if (-not $functionAst) {
                    throw "$name was not found in the harness."
                }
                $functionAsts += $functionAst
            }
            foreach ($functionAst in $functionAsts) {
                . ([scriptblock]::Create($functionAst.Extent.Text))
            }
            {{body}}
            """;
        var start = new System.Diagnostics.ProcessStartInfo(hostExecutable ?? Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_HARNESS"] = Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-extracted-harness-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_EXTRACTED_HARNESS_STARTED"] = startedPath;
        if (injectHang)
            start.Environment["PODWIN_EXTRACTED_HARNESS_HANG"] = "true";
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        return await AwaitStartedPowerShellAsync(
            start, startedPath, completionBound ?? harnessHelperCompletionBound,
            "Extracted harness functions");
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunFocusedElementDiagnosticAuditAsync(
        string? input = null, bool injectHang = false, TimeSpan? completionBound = null,
        string? harnessPath = null)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_HARNESS"] = harnessPath ?? Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-focused-audit-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_FOCUSED_AUDIT_STARTED"] = startedPath;
        if (injectHang)
            start.Environment["PODWIN_FOCUSED_AUDIT_HANG"] = "true";
        if (input is not null)
            start.Environment["PODWIN_FOCUSED_INPUT"] = input;
        foreach (var argument in new[] {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(AppContext.BaseDirectory, "NativeSmoke", "FocusedElementAudit.ps1") })
            start.ArgumentList.Add(argument);

        return await AwaitStartedPowerShellAsync(
            start, startedPath, completionBound ?? focusedElementAuditCompletionBound,
            "Focused-element diagnostic audit");
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAutomaticVariableAstScanAsync(
        string? input = null, bool injectHang = false, TimeSpan? completionBound = null)
    {
        const string script = """
            [IO.File]::WriteAllText($env:PODWIN_AUTOVARIABLE_STARTED, 'started')
            if ($env:PODWIN_AUTOVARIABLE_HANG -eq 'true') { Start-Sleep -Seconds 60 }
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            if ($null -ne $env:PODWIN_AUTOVARIABLE_INPUT) {
                $ast = [System.Management.Automation.Language.Parser]::ParseInput(
                    $env:PODWIN_AUTOVARIABLE_INPUT, [ref]$tokens, [ref]$errors)
            }
            else {
                $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                    $env:PODWIN_AUTOVARIABLE_HARNESS, [ref]$tokens, [ref]$errors)
            }
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $automatic = @(
                'Host', 'Input', 'Args', 'Error', 'Matches', 'Event', 'EventArgs', 'Sender',
                'PID', 'Home', 'PWD', 'Profile', 'PSItem', 'This', 'ForEach', 'Switch', '_',
                'ExecutionContext', 'PSHOME', 'ShellId', 'PSVersionTable', 'MyInvocation',
                'PSBoundParameters')
            $found = @()
            function Add-AutomaticFinding([string] $Name, [int] $Line) {
                if (-not $Name) { return }
                $nameText = $Name
                if ($nameText.StartsWith('$')) { $nameText = $nameText.Substring(1) }
                if ($nameText.StartsWith('+')) { $nameText = $nameText.Substring(1) }
                $parts = $nameText.Split(':')
                $nameText = $parts[$parts.Length - 1]
                if ($automatic -contains $nameText) {
                    $script:found += "$nameText@$Line"
                }
            }
            foreach ($assignment in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] }, $true))) {
                $variables = @($assignment.Left.FindAll(
                    { param($node) $node -is [System.Management.Automation.Language.VariableExpressionAst] }, $true))
                if ($assignment.Left -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    $variables += $assignment.Left
                }
                foreach ($variable in $variables) {
                    Add-AutomaticFinding $variable.VariablePath.UserPath $assignment.Extent.StartLineNumber
                }
            }
            foreach ($loop in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ForEachStatementAst] }, $true))) {
                Add-AutomaticFinding $loop.Variable.VariablePath.UserPath $loop.Extent.StartLineNumber
            }
            foreach ($parameter in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ParameterAst] }, $true))) {
                Add-AutomaticFinding $parameter.Name.VariablePath.UserPath $parameter.Extent.StartLineNumber
            }
            foreach ($reference in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ConvertExpressionAst] -and
                    $node.Type.Extent.Text -ieq '[ref]' }, $true))) {
                $variables = @($reference.Child.FindAll(
                    { param($node) $node -is [System.Management.Automation.Language.VariableExpressionAst] }, $true))
                if ($reference.Child -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    $variables += $reference.Child
                }
                foreach ($variable in $variables) {
                    Add-AutomaticFinding $variable.VariablePath.UserPath $reference.Extent.StartLineNumber
                }
            }
            foreach ($command in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.CommandAst] }, $true))) {
                $elements = @($command.CommandElements)
                for ($index = 0; $index -lt $elements.Count; $index++) {
                    $element = $elements[$index]
                    if ($element -isnot [System.Management.Automation.Language.CommandParameterAst] -or
                        $element.ParameterName -notin 'OutVariable', 'ErrorVariable') {
                        continue
                    }
                    $target = $element.Argument
                    if (-not $target -and $index + 1 -lt $elements.Count) {
                        $target = $elements[$index + 1]
                    }
                    if ($target -is [System.Management.Automation.Language.VariableExpressionAst]) {
                        Add-AutomaticFinding $target.VariablePath.UserPath $element.Extent.StartLineNumber
                    }
                    elseif ($target -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
                        Add-AutomaticFinding $target.Value $element.Extent.StartLineNumber
                    }
                }
            }
            ConvertTo-Json -InputObject @($found | Sort-Object -Unique) -Compress
            """;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_AUTOVARIABLE_HARNESS"] = Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-autovariable-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_AUTOVARIABLE_STARTED"] = startedPath;
        if (input is not null)
            start.Environment["PODWIN_AUTOVARIABLE_INPUT"] = input;
        if (injectHang)
            start.Environment["PODWIN_AUTOVARIABLE_HANG"] = "true";
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var exit = process.WaitForExitAsync();
        using var markerCancellation = new CancellationTokenSource();
        var marker = WaitForFileAsync(
            startedPath, automaticVariableStartupBound,
            $"Automatic-variable scan did not start within {automaticVariableStartupBound.TotalSeconds:0} seconds.",
            markerCancellation.Token);
        try
        {
            var startupWinner = await Task.WhenAny(marker, exit);
            if (ReferenceEquals(marker, startupWinner))
            {
                await marker;
                var bound = completionBound ?? automaticVariableCompletionBound;
                try
                {
                    await exit.WaitAsync(bound);
                }
                catch (TimeoutException)
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                    await exit;
                    throw new TimeoutException(
                        $"Automatic-variable scan did not finish within {bound.TotalSeconds:0} seconds after it started.");
                }
            }
            else
            {
                await exit;
            }

            return (process.ExitCode, await output, await error);
        }
        finally
        {
            markerCancellation.Cancel();
            try
            {
                await marker;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
            }
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await exit;
            }
            File.Delete(startedPath);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)>
        RunTypedParameterCaseShadowScanAsync(string? harnessPath = null, bool scanFunctionPhase = false)
    {
        const string script = """
            [IO.File]::WriteAllText($env:PODWIN_TYPED_PARAMETER_STARTED, 'started')
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_TYPED_PARAMETER_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }

            function Get-TypeConstrainedParameters($Scope) {
                $parameters = @()
                if ($Scope -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                    if ($Scope.Parameters) {
                        $parameters += @($Scope.Parameters)
                    }
                    if ($Scope.Body.ParamBlock -and $Scope.Body.ParamBlock.Parameters) {
                        $parameters += @($Scope.Body.ParamBlock.Parameters)
                    }
                }
                elseif ($Scope -is [System.Management.Automation.Language.ScriptBlockAst] -and
                    $Scope.ParamBlock -and $Scope.ParamBlock.Parameters) {
                    $parameters += @($Scope.ParamBlock.Parameters)
                }
                @($parameters | Where-Object {
                    $_ -and $_.Name -and @($_.Attributes | Where-Object {
                        $_ -is [System.Management.Automation.Language.TypeConstraintAst]
                    }).Count -gt 0
                })
            }

            function New-VariableTarget($Name, $Line) {
                $nameText = $Name
                if ($nameText.StartsWith('$')) {
                    $nameText = $nameText.Substring(1)
                }
                $comparisonName = $nameText
                $separator = $comparisonName.LastIndexOf(':')
                if ($separator -ge 0) {
                    $comparisonName = $comparisonName.Substring($separator + 1)
                }
                [pscustomobject]@{
                    Name = $nameText
                    ComparisonName = $comparisonName
                    Display = '$' + $nameText
                    Line = $Line
                }
            }

            function Get-AssignmentTargets($Node) {
                if ($Node -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    return New-VariableTarget $Node.VariablePath.UserPath $Node.Extent.StartLineNumber
                }
                if ($Node -is [System.Management.Automation.Language.ArrayLiteralAst]) {
                    foreach ($element in @($Node.Elements)) {
                        Get-AssignmentTargets $element
                    }
                    return
                }
                if ($Node -is [System.Management.Automation.Language.ConvertExpressionAst]) {
                    Get-AssignmentTargets $Node.Child
                    return
                }
                if ($Node -is [System.Management.Automation.Language.MemberExpressionAst]) {
                    Get-AssignmentTargets $Node.Expression
                    return
                }
                if ($Node -is [System.Management.Automation.Language.IndexExpressionAst]) {
                    Get-AssignmentTargets $Node.Target
                    return
                }
            }

            function Get-ParameterScopes($Node) {
                $scopes = @()
                $current = $Node.Parent
                while ($current) {
                    if ($current -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                        $parameters = @(Get-TypeConstrainedParameters $current)
                        if ($parameters.Count -gt 0) {
                            $scopes += [pscustomobject]@{
                                Name = $current.Name
                                Parameters = $parameters
                            }
                        }
                        break
                    }
                    if ($current -is [System.Management.Automation.Language.ScriptBlockAst] -and
                        $current.Parent -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
                        $parameters = @(Get-TypeConstrainedParameters $current)
                        if ($parameters.Count -gt 0) {
                            $scopes += [pscustomobject]@{
                                Name = if ($current.Parent) {
                                    "<scriptblock@$($current.Extent.StartLineNumber)>"
                                }
                                else {
                                    '<script>'
                                }
                                Parameters = $parameters
                            }
                        }
                        if (-not $current.Parent) {
                            break
                        }
                    }
                    $current = $current.Parent
                }
                $scopes
            }

            function Get-OwningFunction($Node) {
                $current = $Node
                while ($current) {
                    if ($current -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
                        return $current
                    }
                    $current = $current.Parent
                }
            }

            function Add-TypedParameterFindings($Findings, $Target, $Scopes) {
                foreach ($scope in @($Scopes)) {
                    foreach ($parameter in @($scope.Parameters)) {
                        $parameterName = $parameter.Name.VariablePath.UserPath
                        if (-not $parameterName) {
                            continue
                        }
                        $parameterComparisonName = $parameterName
                        $separator = $parameterComparisonName.LastIndexOf(':')
                        if ($separator -ge 0) {
                            $parameterComparisonName = $parameterComparisonName.Substring($separator + 1)
                        }
                        if ([string]::Equals(
                                $Target.ComparisonName, $parameterComparisonName,
                                [StringComparison]::OrdinalIgnoreCase) -and
                            -not [string]::Equals(
                                $Target.ComparisonName, $parameterComparisonName,
                                [StringComparison]::Ordinal)) {
                            $null = $Findings.Add(
                                "$($scope.Name):$($Target.Line): assignment '$($Target.Display)' " +
                                "differs from typed parameter '`$$parameterName'.")
                        }
                    }
                }
            }

            $typedFindings = [System.Collections.ArrayList]::new()
            $localPhaseFindings = [System.Collections.ArrayList]::new()
            foreach ($assignment in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] },
                $true))) {
                $targets = @(Get-AssignmentTargets $assignment.Left)
                foreach ($target in $targets) {
                    Add-TypedParameterFindings $typedFindings $target (Get-ParameterScopes $assignment)
                    $owner = Get-OwningFunction $assignment
                    if ($owner -and
                        $target.ComparisonName -ieq 'phase' -and
                        -not $target.Name.StartsWith('script:', [StringComparison]::OrdinalIgnoreCase) -and
                        -not $target.Name.StartsWith('global:', [StringComparison]::OrdinalIgnoreCase)) {
                        $null = $localPhaseFindings.Add(
                            "$($owner.Name):$($target.Line): " +
                            "function-local '$($target.Display)' assignment.")
                    }
                }
            }
            foreach ($loop in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.ForEachStatementAst] },
                $true))) {
                $target = New-VariableTarget `
                    $loop.Variable.VariablePath.UserPath $loop.Variable.Extent.StartLineNumber
                Add-TypedParameterFindings $typedFindings $target (Get-ParameterScopes $loop)
            }
            foreach ($command in @($ast.FindAll(
                { param($node) $node -is [System.Management.Automation.Language.CommandAst] },
                $true))) {
                $elements = @($command.CommandElements)
                for ($index = 1; $index -lt $elements.Count; $index++) {
                    $parameter = $elements[$index]
                    if ($parameter -isnot
                            [System.Management.Automation.Language.CommandParameterAst] -or
                        $parameter.ParameterName -ine 'OutVariable') {
                        continue
                    }
                    $argument = $parameter.Argument
                    if (-not $argument -and $index + 1 -lt $elements.Count) {
                        $candidate = $elements[$index + 1]
                        if ($candidate -is
                            [System.Management.Automation.Language.StringConstantExpressionAst]) {
                            $argument = $candidate
                        }
                    }
                    if ($argument -isnot
                        [System.Management.Automation.Language.StringConstantExpressionAst]) {
                        continue
                    }
                    $target = New-VariableTarget $argument.Value $parameter.Extent.StartLineNumber
                    Add-TypedParameterFindings $typedFindings $target (Get-ParameterScopes $parameter)
                }
            }

            $findings = if ($env:PODWIN_TYPED_PARAMETER_SCAN_KIND -eq 'phase') {
                $localPhaseFindings
            }
            else {
                $typedFindings
            }
            ConvertTo-Json -InputObject @($findings | Sort-Object -Unique) -Compress
            """;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_TYPED_PARAMETER_HARNESS"] = harnessPath ?? Path.Combine(
            AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-typed-parameter-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_TYPED_PARAMETER_STARTED"] = startedPath;
        start.Environment["PODWIN_TYPED_PARAMETER_SCAN_KIND"] =
            scanFunctionPhase ? "phase" : "parameter";
        foreach (var argument in new[]
                 { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        return await AwaitStartedPowerShellAsync(
            start, startedPath, harnessHelperCompletionBound, "Typed-parameter case-shadow scan");
    }

    private static async Task<(int ExitCode, string Output, string Error)> AwaitStartedPowerShellAsync(
        System.Diagnostics.ProcessStartInfo start, string startedPath, TimeSpan completionBound,
        string operationName)
    {
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var exit = process.WaitForExitAsync();
        using var markerCancellation = new CancellationTokenSource();
        var marker = WaitForFileAsync(
            startedPath, harnessHelperStartupBound,
            $"{operationName} did not start within {harnessHelperStartupBound.TotalSeconds:0} seconds.",
            markerCancellation.Token);
        try
        {
            var startupWinner = await Task.WhenAny(marker, exit);
            if (ReferenceEquals(marker, startupWinner))
            {
                await marker;
                try
                {
                    await exit.WaitAsync(completionBound);
                }
                catch (TimeoutException)
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                    await exit;
                    throw new TimeoutException(
                        $"{operationName} did not finish within {completionBound.TotalSeconds:0} seconds after it started.");
                }
            }
            else
            {
                await exit;
            }

            return (process.ExitCode, await output, await error);
        }
        finally
        {
            markerCancellation.Cancel();
            try
            {
                await marker;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
            }
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await exit;
            }
            File.Delete(startedPath);
        }
    }

    private static string CSharpMemberBody(string source, string signature)
    {
        var signatureStart = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(signatureStart >= 0, signature);
        var bodyStart = source.IndexOf('{', signatureStart);
        Assert.True(bodyStart >= 0, signature);
        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}' && --depth == 0)
            {
                return source[signatureStart..(index + 1)];
            }
        }

        throw new InvalidOperationException($"Unterminated C# member: {signature}");
    }

    private static System.Diagnostics.Process StartHiddenPing()
    {
        var start = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"ping.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("-n");
        start.ArgumentList.Add("60");
        start.ArgumentList.Add("127.0.0.1");
        return System.Diagnostics.Process.Start(start)!;
    }

    private static async Task StopExactProcessAsync(System.Diagnostics.Process process)
    {
        if (!process.HasExited)
        {
            process.Kill();
            await process.WaitForExitAsync();
        }
    }

    private static string FormatTimeline(List<string> timeline)
    {
        return timeline.Count == 0
            ? "(none)"
            : string.Join(Environment.NewLine, timeline);
    }

    private static void AssertWatchdogExpiredWithinBound(
        string host,
        string combined,
        DateTime exitObservedUtc,
        TimeSpan bound)
    {
        var marker = Regex.Match(
            combined,
            @"(?m)^STEP after-start (?<time>\d{2}:\d{2}:\d{2}\.\d{3})\r?$",
            RegexOptions.CultureInvariant);
        Assert.True(marker.Success,
            $"Host: {host}; mode: Hang; the STEP after-start marker was missing.\n{combined}");

        Assert.True(
            TimeSpan.TryParseExact(
                marker.Groups["time"].Value,
                @"hh\:mm\:ss\.fff",
                System.Globalization.CultureInfo.InvariantCulture,
                out var markerTime),
            $"Host: {host}; mode: Hang; the STEP after-start marker was invalid: {marker.Groups["time"].Value}\n{combined}");

        var exitTime = exitObservedUtc.TimeOfDay;
        var elapsed = exitTime - markerTime;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed += TimeSpan.FromDays(1);
        }

        Assert.True(
            elapsed < bound,
            $"Host: {host}; mode: Hang; watchdog expiry exceeded {bound.TotalSeconds:0.###} seconds from the STEP after-start marker: {elapsed.TotalMilliseconds:0}ms.\n{combined}");
    }

    private static async Task<string> BuildTimeoutMessageAsync(
        string host,
        string mode,
        long elapsed,
        System.Diagnostics.Process process,
        Task<string> outputTask,
        Task<string> errorTask,
        List<string> timeline)
    {
        var hasExited = process.HasExited;
        var children = hasExited
            ? "(process already exited)"
            : ListDescendantProcesses(process.Id);
        if (!hasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        var stdout = await CaptureBoundedAsync(outputTask);
        var stderr = await CaptureBoundedAsync(errorTask);
        return
            $"Host: {host}; mode: {mode}; elapsed: {elapsed}ms; HasExited: {process.HasExited} " +
            $"(observed before kill: {hasExited}).\n" +
            $"Descendant processes: {children}\n" +
            $"Timeline:\n{FormatTimeline(timeline)}\n" +
            $"stdout (first 4000 chars):\n{Truncate(stdout, 4000)}\n" +
            $"stderr (first 4000 chars):\n{Truncate(stderr, 4000)}";
    }

    private static async Task<string> CaptureBoundedAsync(Task<string> task)
    {
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            return "(read timed out after 5 seconds)";
        }
        catch (Exception)
        {
            return "(read failed)";
        }
    }

    private static string Truncate(string value, int limit)
    {
        return value.Length <= limit ? value : value[..limit];
    }

    private static string ListDescendantProcesses(int rootProcessId)
    {
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
        {
            return "(Toolhelp32 snapshot unavailable)";
        }

        try
        {
            var entries = new List<(uint Id, uint ParentId, string Name)>();
            var entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32First(snapshot, ref entry))
            {
                return "(no process entries)";
            }

            do
            {
                entries.Add((entry.th32ProcessID, entry.th32ParentProcessID,
                    entry.szExeFile));
                entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            }
            while (Process32Next(snapshot, ref entry));

            var found = new List<string>();
            var pending = new Queue<uint>();
            var seen = new HashSet<uint>();
            pending.Enqueue((uint)rootProcessId);
            while (pending.Count != 0)
            {
                var parent = pending.Dequeue();
                foreach (var child in entries.Where(entry =>
                             entry.ParentId == parent && seen.Add(entry.Id)))
                {
                    found.Add($"{child.Name} (id={child.Id}, parent={child.ParentId})");
                    pending.Enqueue(child.Id);
                }
            }

            return found.Count == 0 ? "(none)" : string.Join(", ", found);
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    private static string? FindExecutableOnPath(string fileName)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static async Task WaitForFileAsync(
        string path, TimeSpan bound, string timeoutMessage, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(bound);
        try
        {
            while (!File.Exists(path) || new FileInfo(path).Length == 0)
                await Task.Delay(10, deadline.Token);
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    [Fact]
    public void SessionCapabilityPillIsReassertedAfterLightSwitch()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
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

    [Fact]
    public void OwnedCheckStateConsentWaitsWithoutTheSessionFlyout()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        Assert.Equal(2, source.Split(
            "Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'",
            StringSplitOptions.None).Length - 1);
        Assert.Contains("Invoke-Button 'ObserveOwnedSessionButton'", source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MaximizedVerticalPageTitleToDescriptionGapUsesTheEightDipSmallSpacingToken()
    {
        var source = File.ReadAllText(RepoFile("tools", "Test-Startup.ps1"))
            .ReplaceLineEndings("\n");
        Assert.Contains("$expectedSmallSpacingDip = 8.0", source, StringComparison.Ordinal);
        Assert.Contains("$gapToleranceDip = 2.0", source, StringComparison.Ordinal);
        Assert.Contains("maximize vertical PageTitle-to-PageDescription gap=", source,
            StringComparison.Ordinal);
        Assert.Contains("tolerance=±2 DIP; PASS", source, StringComparison.Ordinal);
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

    private static string FunctionBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = source.IndexOf("\nfunction ", start + 1, StringComparison.Ordinal);
        if (end < 0)
        {
            end = source.Length;
        }

        return source[start..end];
    }

    private sealed class ScriptedDialogs(params bool[] answers) : IConnectionDialogs
    {
        public int Prompts { get; private set; }

        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) =>
            Task.FromResult(answers[Prompts++]);
    }
}
