using System.Xml.Linq;

namespace PodWin.Core.Tests;

// What the live resource usage dialog must keep, as source contracts (#342). They do not prove native behavior: the
// -OwnedSession journey and a person do that.
public sealed class ContainerResourceUsageLiveUiContractTests
{
    private const string automationId = "AutomationProperties.AutomationId";
    private static readonly XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument Dialog() => XDocument.Load(Path.Combine(
        SourceTree.Root(), "src", "PodWin.App", "ContainerResourceUsageDialog.xaml"));

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([SourceTree.Root(), "src", .. parts]));

    private static XElement ById(XDocument document, string id) =>
        Assert.Single(document.Descendants(), element => (string?)element.Attribute(automationId) == id);

    [Fact]
    public void TheLiveSwitchIsOffByDefaultAndFollowsTheRunNotTheOtherWayAround()
    {
        var toggle = ById(Dialog(), "ContainerResourceUsageLiveToggle");

        Assert.Equal("ToggleSwitch", toggle.Name.LocalName);
        Assert.Equal("ContainerResourceUsageLive", (string?)toggle.Attribute(x + "Uid"));
        Assert.Equal("{x:Bind ViewModel.IsLive, Mode=OneWay}", (string?)toggle.Attribute("IsOn"));
        Assert.Equal("{x:Bind ViewModel.CanToggleLive, Mode=OneWay}", (string?)toggle.Attribute("IsEnabled"));
        Assert.Equal("LiveToggle_Toggled", (string?)toggle.Attribute("Toggled"));
        var code = Source("PodWin.App", "ContainerResourceUsageDialog.xaml.cs");
        // The decisions are the view model's and are tested there: the dialog only passes the switch on and steps aside.
        Assert.Contains("ViewModel.SwitchMoved(((ToggleSwitch)sender).IsOn)", code);
        Assert.Contains("LiveRequested = true;", code);
        Assert.DoesNotContain("StartLive(", code);
        Assert.DoesNotContain("StopLive(", code);
    }

    [Fact]
    public void TheIntervalIsLockedWhileLiveUsageIsOnAndThePauseButtonNamesItsAction()
    {
        var dialog = Dialog();
        var interval = ById(dialog, "ContainerResourceUsageInterval");
        var pause = ById(dialog, "ContainerResourceUsageLivePause");

        Assert.Equal("{x:Bind local:ContainerResourceUsageDialog.Not(ViewModel.IsLive), Mode=OneWay}",
            (string?)interval.Attribute("IsEnabled"));
        Assert.Equal("ContainerResourceUsageInterval", (string?)interval.Attribute(x + "Uid"));
        // The label changes between Pause and Resume, so it comes from the view model and not from a fixed x:Uid name.
        Assert.Null(pause.Attribute(x + "Uid"));
        Assert.Equal("{x:Bind ViewModel.LivePauseButtonText, Mode=OneWay}", (string?)pause.Attribute("Content"));
        Assert.Equal("{x:Bind ViewModel.LivePauseButtonText, Mode=OneWay}",
            (string?)pause.Attribute("AutomationProperties.Name"));
        Assert.Contains("ViewModel.IsLive", (string?)pause.Attribute("Visibility"));
    }

    [Fact]
    public void OnlyTheStatusLineAndTheSnapshotWarningAreLiveRegionsSoNoValueIsAnnouncedPerReading()
    {
        var dialog = Dialog();

        var live = dialog.Descendants()
            .Where(element => element.Attribute("AutomationProperties.LiveSetting") is not null)
            .Select(element => (string?)element.Attribute(automationId) ?? "(no AutomationId)")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["ContainerResourceUsageStale", "ContainerResourceUsageStatus"], live);
        // The failure of a live reading is said once by the status line, so its warning has no live region of its own.
        Assert.Null(ById(dialog, "ContainerResourceUsageLiveOld").Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("{x:Bind ViewModel.IsLiveValuesOld, Mode=OneWay}",
            (string?)ById(dialog, "ContainerResourceUsageLiveOld").Attribute("IsOpen"));
        Assert.Equal("{x:Bind ViewModel.IsSnapshotStale, Mode=OneWay}",
            (string?)ById(dialog, "ContainerResourceUsageStale").Attribute("IsOpen"));
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}",
            (string?)ById(dialog, "ContainerResourceUsageStatus").Attribute("Text"));
    }

    [Fact]
    public void ALiveRowHasAStableNameAndItsValuesAndChartTextsAreOrdinaryText()
    {
        var dialog = Dialog();
        var list = ById(dialog, "ContainerResourceUsageLiveTable");
        var row = list.Descendants().First(element =>
            (string?)element.Attribute("AutomationProperties.Name") == "{x:Bind AccessibleName}");

        Assert.Equal("{x:Bind ViewModel.LiveRows}", (string?)list.Attribute("ItemsSource"));
        Assert.Equal("ContainerResourceUsageLiveTable", (string?)list.Attribute(x + "Uid"));
        Assert.Equal("Content", (string?)row.Attribute("AutomationProperties.AccessibilityView"));
        var texts = row.Descendants().Where(element => element.Name.LocalName == "TextBlock")
            .Select(element => (string?)element.Attribute("Text")).ToArray();
        Assert.Contains("{x:Bind Cpu, Mode=OneWay}", texts);
        Assert.Contains("{x:Bind Memory, Mode=OneWay}", texts);
        Assert.Contains("{x:Bind CpuChartText, Mode=OneWay}", texts);
        Assert.Contains("{x:Bind MemoryChartText, Mode=OneWay}", texts);
        Assert.DoesNotContain(row.DescendantsAndSelf(), element =>
            element.Attribute("AutomationProperties.LiveSetting") is not null);
        var charts = row.Descendants().Where(element => element.Name.LocalName == "UsageChart").ToArray();
        Assert.Equal(["Percent", "Bytes"], charts.Select(chart => (string?)chart.Attribute("Kind")));
        Assert.Equal(["{x:Bind CpuSeries, Mode=OneWay}", "{x:Bind MemorySeries, Mode=OneWay}"],
            charts.Select(chart => (string?)chart.Attribute("Series")));
    }

    [Fact]
    public void TheLiveTableReplacesTheSnapshotTableOnlyWhileThereAreLiveRows()
    {
        var dialog = Dialog();
        var snapshot = ById(dialog, "ContainerResourceUsageTable");
        var live = ById(dialog, "ContainerResourceUsageLiveTable");

        Assert.Contains("Hidden(ViewModel.HasLiveRows)", (string?)snapshot.Attribute("Visibility"));
        Assert.Contains("Visible(ViewModel.HasLiveRows)", (string?)live.Attribute("Visibility"));
        Assert.Equal("2", (string?)snapshot.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)live.Attribute("Grid.Row"));
    }

    [Fact]
    public void TheChartIsHiddenFromUiAutomationFollowsTheThemeAndNeverAnimates()
    {
        var xaml = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Controls", "UsageChart.xaml"));
        var code = Source("PodWin.App", "Controls", "UsageChart.xaml.cs");
        var root = XDocument.Parse(xaml).Root!;

        Assert.Equal("Raw", (string?)root.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("False", (string?)root.Attribute("IsHitTestVisible"));
        Assert.Contains("{ThemeResource AccentFillColorDefaultBrush}", xaml);
        Assert.Contains("Polyline", code);
        // No animation at all, so nothing depends on the Windows animation setting. No literal color either.
        foreach (var forbidden in new[] { "Storyboard", "Animation", "Transition", "DispatcherTimer", "Colors.", "SolidColorBrush(", "#" })
        {
            Assert.DoesNotContain(forbidden, xaml);
            Assert.DoesNotContain(forbidden, code);
        }
    }

    [Fact]
    public void OnlyTheLiveSessionHasATimer()
    {
        foreach (var file in new[]
                 {
                     new[] { "PodWin.Presentation", "ContainerResourceUsageViewModel.cs" },
                     ["PodWin.Presentation", "ContainerResourceUsageViewModel.Live.cs"],
                     ["PodWin.Presentation", "UsageSeries.cs"],
                     ["PodWin.Presentation", "LiveUsageRow.cs"],
                     ["PodWin.App", "ContainerResourceUsageDialog.xaml.cs"],
                     ["PodWin.App", "Controls", "UsageChart.xaml.cs"]
                 })
        {
            var text = Source(file);
            foreach (var timer in new[] { "Task.Delay", "DispatcherTimer", "PeriodicTimer", "System.Threading.Timer", "new Timer(", "CreateTimer" })
                Assert.DoesNotContain(timer, text);
        }
        Assert.Contains("Task.Delay(", Source("PodWin.Presentation", "LiveStatsSession.cs"));
    }

    [Fact]
    public void ReadingsStayInMemoryBecauseNoFileOnTheirWayCanLogOrSaveThem()
    {
        // The readings flow from the runtime to the dialog through these files and no others.
        foreach (var file in new[]
                 {
                     new[] { "PodWin.Core", "OwnedRuntimeTelemetry.cs" },
                     ["PodWin.Presentation", "LiveStatsSession.cs"],
                     ["PodWin.Presentation", "ContainerResourceUsageViewModel.cs"],
                     ["PodWin.Presentation", "ContainerResourceUsageViewModel.Live.cs"],
                     ["PodWin.Presentation", "UsageSeries.cs"],
                     ["PodWin.Presentation", "LiveUsageRow.cs"],
                     ["PodWin.App", "ContainerResourceUsageDialog.xaml.cs"],
                     ["PodWin.App", "Controls", "UsageChart.xaml.cs"]
                 })
        {
            var text = Source(file);
            foreach (var sink in new[]
                     {
                         "ILogger", "LocalDiagnostics", "Console.", "Debug.", "Trace.", "Debugger.", "File.", "FileStream",
                         "StreamWriter", "ApplicationData", "SettingsStore", "[EventSource("
                     })
                Assert.False(text.Contains(sink, StringComparison.Ordinal), $"{string.Join('/', file)} uses {sink}.");
        }
    }

    [Fact]
    public void TheWindowPutsTheConfirmationOnScreenAndNeverStartsLiveUsageItself()
    {
        var window = Source("PodWin.App", "MainWindow.xaml.cs");

        // Cancel starts nothing, and what starts is what was confirmed: the view model decides, and its tests prove it.
        var start = window[window.IndexOf("private async Task StartLiveUsageAsync()", StringComparison.Ordinal)..];
        start = start[..start.IndexOf("private void AppWindow_Changed", StringComparison.Ordinal)];
        Assert.Contains("resourceUsage.StartLiveWithConsentAsync(ConfirmLiveUsageAsync, lifetime.Token)", start);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync", start);
        Assert.DoesNotContain("resourceUsage.StartLive(", window);
        Assert.Contains("AppWindow.Changed += AppWindow_Changed;", window);
        Assert.Contains("resourceUsage.StopLive(LiveStopReason.WindowMinimized)", window);
        Assert.Contains("resourceUsage.StopLive(LiveStopReason.DialogClosed)", window);
        // PodWin closing cancels a reading that may hang, when the person confirmed the close and when the window is gone.
        Assert.Equal(2, window.Split("resourceUsage.StopLive(LiveStopReason.DialogClosed, cancelReading: true)").Length - 1);
        Assert.Contains("IsWindowMinimized", window);
        // A failed reading leaves the owner unconfirmed in Core. The window looks again, and the run stops for that.
        Assert.Contains("RefreshContext = UpdateResourceUsageContext", window);

        // A run whose dialog could not reopen, or is gone, has nobody to see it or stop it, so it ends with the method.
        var reading = window[window.IndexOf("private async Task ReadResourceUsageAsync()", StringComparison.Ordinal)..];
        reading = reading[..reading.IndexOf("private async Task StartLiveUsageAsync()", StringComparison.Ordinal)];
        Assert.Matches(@"finally\s*\{[^}]*resourceUsage\.StopLive\(LiveStopReason\.DialogClosed\);", reading);
        var dialog = Source("PodWin.App", "ContainerResourceUsageDialog.xaml.cs");
        Assert.Contains("ViewModel.DialogClosed(steppedAside: RefreshRequested || LiveRequested)", dialog);
        Assert.Contains("ViewModel.TogglePauseLive()", dialog);
        Assert.Equal(4, dialog.Split("ViewModel.NoteLiveInput()").Length - 1);
    }
}
