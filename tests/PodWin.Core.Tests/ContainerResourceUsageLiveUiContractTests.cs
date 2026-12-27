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
        // A move of the switch asks the window for a confirmation. It never starts a run itself.
        Assert.Contains("ViewModel.SwitchMoved(((ToggleSwitch)sender).IsOn)", code);
        Assert.Contains("LiveRequested = true;", code);
        var toggled = code[code.IndexOf("private void LiveToggle_Toggled(", StringComparison.Ordinal)..];
        toggled = toggled[..toggled.IndexOf("private void IntervalBox_SelectionChanged(", StringComparison.Ordinal)];
        Assert.DoesNotContain("StartLive(", toggled);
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

    // The status line says what changes about the run, through the helper that reads a change once. A LiveSetting alone is
    // silent on a TextBlock, and WinUI makes an InfoBar say that it opened when its automation peer exists, so what
    // marks old values is a plain text without a LiveSetting: one voice for one event.
    [Fact]
    public void OnlyTheStatusLineAndTheSnapshotWarningSpeakSoNoValueIsAnnouncedPerReading()
    {
        var dialog = Dialog();

        var status = ById(dialog, "ContainerResourceUsageStatus");
        Assert.Equal("Polite", LiveRegionSource.Announces(status));
        Assert.Null(status.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal(
            ["ContainerResourceUsageStatus"],
            dialog.Descendants().Where(element => LiveRegionSource.Announces(element) is not null)
                .Select(element => (string?)element.Attribute(automationId) ?? "(no AutomationId)"));
        var live = dialog.Descendants()
            .Where(element => element.Attribute("AutomationProperties.LiveSetting") is not null)
            .Select(element => (string?)element.Attribute(automationId) ?? "(no AutomationId)")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["ContainerResourceUsageStale"], live);

        var old = ById(dialog, "ContainerResourceUsageLiveOld");
        Assert.Equal("TextBlock", old.Name.LocalName);
        Assert.Null(old.Attribute("AutomationProperties.LiveSetting"));
        Assert.Null(LiveRegionSource.Announces(old));
        Assert.Contains("Visible(ViewModel.IsLiveValuesOld)", (string?)old.Parent!.Attribute("Visibility"));
        // The mark on old values stays outside Details, because a warning is never hidden completely.
        Assert.DoesNotContain(old.Ancestors(), element => element.Name.LocalName == "Expander");
        var code = SourceTree.ReadCode(@"src\PodWin.App\ContainerResourceUsageDialog.xaml.cs");
        Assert.DoesNotContain("InfoBarVoice", code);
        Assert.DoesNotContain("CreatePeerForElement", code);
        Assert.DoesNotContain("RaiseNotificationEvent", code);
        Assert.DoesNotContain("RaiseAutomationEvent", code);

        Assert.Equal("{x:Bind ViewModel.IsSnapshotStale, Mode=OneWay}",
            (string?)ById(dialog, "ContainerResourceUsageStale").Attribute("IsOpen"));
    }

    // The status line takes the text that it finds when its dialog opens for old news (see LiveText), so the run that the
    // person confirmed starts after the content of the reopened dialog has loaded. "Live usage is on" is then a change that
    // is said, and it is not set while the dialog is hidden behind the confirmation.
    [Fact]
    public void TheDialogStartsTheConfirmedRunOnlyAfterItsContentHasLoadedAndWhileItIsStillOpen()
    {
        Assert.Equal("Dialog_Opened", (string?)Dialog().Root!.Attribute("Opened"));
        var code = SourceTree.ReadCode(@"src\PodWin.App\ContainerResourceUsageDialog.xaml.cs");
        Assert.Contains("DialogBody.Loaded += (_, _) => contentLoaded.Loaded();", Source("PodWin.App", "ContainerResourceUsageDialog.xaml.cs"));

        var opened = code[code.IndexOf("async void Dialog_Opened(", StringComparison.Ordinal)..];
        opened = opened[..opened.IndexOf("private void CopySnapshot_Click(", StringComparison.Ordinal)];
        // The dialog of a snapshot, of a refresh and of a declined confirmation has no confirmed session and starts nothing.
        Assert.Matches(@"if \(startLive is not \{ \} target\)\s*return;", opened);
        var wait = opened.IndexOf("await contentLoaded.WaitAsync(cancellationToken);", StringComparison.Ordinal);
        var closed = opened.IndexOf("cancellationToken.ThrowIfCancellationRequested();", StringComparison.Ordinal);
        var closing = opened.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal);
        var begin = opened.IndexOf("ViewModel.StartLive(target)", StringComparison.Ordinal);
        var smoke = opened.IndexOf("NativeSmokeRuntime.Instance.NoteLiveUsageStarting();", StringComparison.Ordinal);
        Assert.True(wait >= 0 && wait < closed && closed < closing && closing < begin,
            "Dialog_Opened starts the run before its content has loaded, or without asking whether it is still open.");
        Assert.True(smoke > closing && smoke < begin, "The fake of the smoke build is told before the first reading.");
        // Nothing else in the dialog starts a run.
        Assert.DoesNotContain("StartLive(", code.Replace(opened, "", StringComparison.Ordinal));
        // Closing the dialog ends the wait for its content.
        Assert.Matches(@"Closed \+= \(_, _\) =>\s*\{\s*EndLifetime\(\);", code);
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

        // Cancel confirms nothing, and what is confirmed is the exact session that was read out: the view model decides,
        // and its tests prove it. The window starts nothing. The dialog that opens next starts the run once it is on screen.
        var confirm = window[window.IndexOf("private async Task<RuntimeSession?> ConfirmLiveUsageStartAsync()", StringComparison.Ordinal)..];
        confirm = confirm[..confirm.IndexOf("private void AppWindow_Changed", StringComparison.Ordinal)];
        Assert.Contains("resourceUsage.ConfirmLiveAsync(ConfirmLiveUsageAsync, lifetime.Token)", confirm);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync", confirm);
        Assert.DoesNotContain("StartLive(", window);
        Assert.Contains("confirmedLive = await ConfirmLiveUsageStartAsync();", window);
        Assert.Contains("completed = new(resourceUsage, startLive)", window);
        Assert.Contains("AppWindow.Changed += AppWindow_Changed;", window);
        Assert.Contains("resourceUsage.StopLive(LiveStopReason.WindowMinimized)", window);
        // PodWin closing cancels a reading that may hang. At once when the person confirmed the close and when the window is
        // gone, and after the grace in between, because a no to the close keeps the session and its proof that it runs.
        Assert.Equal(2, window.Split("resourceUsage.StopLive(LiveStopReason.DialogClosed, ReadingCancellation.Now)").Length - 1);
        Assert.DoesNotContain("cancelReading: true", window);
        Assert.Contains("IsWindowMinimized", window);
        // A failed reading leaves the owner unconfirmed in Core. The window looks again, and the run stops for that. The
        // reading can end after the window is gone, so the look is late work and does nothing in a closing window.
        Assert.Contains("RefreshContext = () => AppShutdown.Run(Root, UpdateResourceUsageContext)", window);

        // A run whose dialog could not reopen, or is gone, has nobody to see it or stop it, so it ends with the method.
        // When the close is what ended the dialog, the reading that may hang gets its grace there, before the close waits.
        var reading = window[window.IndexOf("private async Task ReadResourceUsageAsync()", StringComparison.Ordinal)..];
        reading = reading[..reading.IndexOf("private async Task<RuntimeSession?> ConfirmLiveUsageStartAsync()", StringComparison.Ordinal)];
        Assert.Matches(
            @"finally\s*\{[^}]*resourceUsage\.StopLive\(LiveStopReason\.DialogClosed,\s*" +
            @"closePending \? ReadingCancellation\.AfterGrace : ReadingCancellation\.Never\);",
            reading);
        // A reading can outlive its dialog. A close that is asked for after the dialog went gives it the same grace, and
        // a run that still goes is left to its dialog, so that "dialog closed" is not said while the dialog is open.
        var lifecycle = Source("PodWin.App", "MainWindow.Lifecycle.cs");
        Assert.Matches(
            @"void IWindowCloseHost\.SealDialogPresentation\(\)\s*\{\s*ContentDialogPresenter\.Seal\(Root\.XamlRoot\);" +
            @"[^}]*if \(!resourceUsage\.IsLive\)\s*" +
            @"resourceUsage\.StopLive\(LiveStopReason\.DialogClosed, ReadingCancellation\.AfterGrace\);",
            lifecycle);
        // A close that does not go on takes the grace back: the person stayed, and a reading that is slow but healthy must
        // not be canceled after that, because it would leave the session unconfirmed.
        Assert.Matches(
            @"void IWindowCloseHost\.ResumeDialogPresentation\(\)\s*\{\s*ContentDialogPresenter\.Resume\(Root\.XamlRoot\);" +
            @"[^}]*resourceUsage\.KeepLiveReading\(\);",
            lifecycle);
        var dialog = Source("PodWin.App", "ContainerResourceUsageDialog.xaml.cs");
        Assert.Contains("ViewModel.DialogClosed(steppedAside: RefreshRequested || LiveRequested)", dialog);
        Assert.Contains("ViewModel.TogglePauseLive()", dialog);
        Assert.Equal(4, dialog.Split("ViewModel.NoteLiveInput()").Length - 1);
    }
}
