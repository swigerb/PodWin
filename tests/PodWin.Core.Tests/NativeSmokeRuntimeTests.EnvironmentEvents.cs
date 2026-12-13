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
            HarnessSource.ExpandedOutputPath()));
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
        var script = HarnessSource.ReadSource()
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
}
