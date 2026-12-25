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
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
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
            HarnessSource.ExpandedOutputPath()))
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
            HarnessSource.ExpandedOutputPath()))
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
        // A tick that WinUI had queued before Stop arrives after it. Only a tick of a timer that runs may count.
        Assert.Matches(
            @"void NativeSmokeRefreshTimer_Tick\([^)]*\)\s*\{\s*(?://[^\n]*\s*)*if \(refreshTimer\.IsEnabled\)\s*\{\s*" +
            @"nativeSmokeTimerRunning = true;\s*nativeSmokeTimerTicks\+\+;\s*\}", logs);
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
        Assert.Contains("By-Id 'ContainerLogsState'", stopped, StringComparison.Ordinal);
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
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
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
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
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
    public void ContainerDetailsHarnessChecksPublishedPortAccessibleNamesInOrder()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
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
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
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
            "        Logs = @('ContainerLogsOptions', 'ContainerLogsSearch', 'ContainerLogsStdoutToggle', 'ContainerLogsStderrToggle', 'ContainerLogsFollowPrompt')",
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
        foreach (var fake in new[]
        {
            "NativeSmokeRuntime.cs", "NativeSmokeSandboxServices.cs", "NativeSmokePseudoLocale.cs",
            "NativeSmokeShellLauncher.cs",
            @"DirectStartup\NativeSmokeStartup.cs", @"DirectUpdates\NativeSmokeUpdateBackend.cs",
            @"StoreStartup\NativeSmokeStartupTask.cs"
        })
        {
            var exclusion = Assert.Single(project.Descendants("Compile"),
                element => (string?)element.Attribute("Remove") == fake);
            Assert.Equal("'$(Configuration)' != 'NativeSmoke'", (string?)exclusion.Parent!.Attribute("Condition"));
        }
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
            HarnessSource.ExpandedOutputPath()))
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
            HarnessSource.ExpandedSourcePath())).ReplaceLineEndings("\n");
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
        // What the pseudo guide has to show is read from the section in the shipped guide, not named in the harness.
        Assert.Contains("$shipped = Get-UserGuideSectionSamples 'Getting started'", guidePseudo, StringComparison.Ordinal);
        Assert.Contains(
            "$samples = [ordered]@{ Paragraph = $shipped.Start; List = $shipped.Bullet; Monospace = $shipped.Literal }",
            guidePseudo, StringComparison.Ordinal);
        Assert.Contains("$samples['Paragraph']", guidePseudo, StringComparison.Ordinal);
        Assert.DoesNotContain("Platform:", guidePseudo, StringComparison.Ordinal);
        Assert.DoesNotContain("LOCALAPPDATA", guidePseudo, StringComparison.Ordinal);
        Assert.DoesNotContain("separately installed", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("pseudo-user-guide", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("pseudo-user-guide-code", guidePseudo, StringComparison.Ordinal);
        Assert.Contains("Assert-PseudoLocaleUserGuide", journey, StringComparison.Ordinal);

        var resize = FunctionBody(script, "function Assert-ContainersToolbarHeightResize");
        Assert.Contains("Wait-ContainersToolbarScrollState $false", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-ContainersToolbarScrollState $true", resize, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $setupCard", resize, StringComparison.Ordinal);
        var accentAction = FunctionBody(script, "function Get-FirstRunAccentAction");
        Assert.Contains("expected exactly one accent action", accentAction, StringComparison.Ordinal);
        Assert.Contains("$action = Get-FirstRunAccentAction", resize, StringComparison.Ordinal);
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
        Assert.Contains("$accentActions = @(@(", accentAction, StringComparison.Ordinal);
        Assert.Contains("Where-Object { $_ -and $_.Current.IsEnabled }", accentAction, StringComparison.Ordinal);
        Assert.DoesNotContain("-not $_.Current.IsOffscreen", accentAction, StringComparison.Ordinal);
        Assert.Contains("ScrollIntoView()", resize, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $action $window.Current.BoundingRectangle 'first-run setup accent action'",
            resize, StringComparison.Ordinal);
        Assert.DoesNotContain("$baselineViewport", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("$expandedViewport", resize, StringComparison.Ordinal);
        Assert.DoesNotContain("$restoredViewport", resize, StringComparison.Ordinal);
    }

    // At 200% text the pseudo-locale's first-run card takes all but a 48 DIP strip of the page at 900 x 640, so the
    // Containers controls scroll there. No acceptance criterion asks for that combination. What has to hold is that the
    // card's one action can be reached. At 100% text, and in English, the viewport still has to be uncapped.
    [Fact]
    public async Task AtLargePseudoTextTheContainersSetupActionIsReachedAndTheViewportNeedNotBeUncapped()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainersToolbarHeightResize", "Test-PseudoLocaleAtLargeText", "Get-FirstRunAccentAction"],
            """
            function Write-Host { $script:log += ($args -join ' ') }
            $script:log = @()
            $script:text = 2.0
            function Get-NativeScale { [pscustomobject]@{ Text = $script:text } }
            $script:calls = @()
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $script:calls += "wait:$Description"
                $result = & $Condition
                if (-not $result) { throw "Timed out waiting for $Description." }
                $result
            }
            function Wait-ContainersToolbarScrollState([bool] $Expected) {
                $script:calls += "scrollstate:$Expected"
                throw "Timed out waiting for the Containers controls viewport scroll state $Expected."
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:calls += "inviewport:$Description"
                & $Find
            }
            $script:elements = @{
                FirstRunSetupCard = [pscustomobject]@{}
                FirstRunSessionAction = [pscustomobject]@{ Current = [pscustomobject]@{ IsEnabled = $true } }
                FirstRunStorageAction = [pscustomobject]@{ Current = [pscustomobject]@{ IsEnabled = $false } }
            }
            function By-Id([string] $Id) { $script:elements[$Id] }
            $script:phase = ''
            Add-Type -AssemblyName WindowsBase
            $window = [pscustomobject]@{ Current = [pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1800, 1280) } }

            function Invoke-Case([bool] $Pseudo, [double] $Text) {
                $script:PseudoLocale = $Pseudo
                $script:text = $Text
                $script:calls = @()
                $script:log = @()
                try { Assert-ContainersToolbarHeightResize; $outcome = 'returned' } catch { $outcome = $_.Exception.Message }
                [pscustomobject]@{ Outcome = $outcome; Calls = @($script:calls); Log = @($script:log) }
            }

            $PseudoLocale = $false
            [pscustomobject]@{
                PseudoLarge = Invoke-Case $true 2.0
                PseudoDefaultText = Invoke-Case $true 1.0
                EnglishLarge = Invoke-Case $false 2.0
            } | ConvertTo-Json -Compress -Depth 5
            """);

        Assert.True(run.ExitCode == 0, $"Containers resize check failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;

        var large = result.GetProperty("PseudoLarge");
        Assert.Equal("returned", large.GetProperty("Outcome").GetString());
        var largeCalls = large.GetProperty("Calls").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.DoesNotContain(largeCalls, call => call!.StartsWith("scrollstate:", StringComparison.Ordinal));
        Assert.Contains("inviewport:the first-run setup accent action, reached by scrolling", largeCalls);
        Assert.Contains(large.GetProperty("Log").EnumerateArray(),
            line => line.GetString()!.StartsWith("PASS: pseudo-locale at 200% text:", StringComparison.Ordinal));

        foreach (var name in new[] { "PseudoDefaultText", "EnglishLarge" })
        {
            var strict = result.GetProperty(name);
            Assert.Equal(
                "Timed out waiting for the Containers controls viewport scroll state False.",
                strict.GetProperty("Outcome").GetString());
            Assert.Equal("scrollstate:False",
                strict.GetProperty("Calls").EnumerateArray().Select(e => e.GetString()).First());
        }
    }

    [Fact]
    public void UnknownArchitectureJourneySkipsHiddenComposeDestination()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-UnknownArchitectureJourney {");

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
}
