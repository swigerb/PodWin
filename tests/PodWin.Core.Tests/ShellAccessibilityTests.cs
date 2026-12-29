using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Source contracts only: these checks do not instantiate WinUI or inspect the UIA tree.
public sealed class ShellAccessibilityTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly Dictionary<string, string> resources =
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
    private static XDocument Shell() => XDocument.Load(SourcePath("MainWindow.xaml"));
    private static string SourcePath(string name) => Path.Combine(AppContext.BaseDirectory, "ShellSource", name);
    private static XElement Named(XDocument shell, string name) =>
        Assert.Single(shell.Descendants(), element => (string?)element.Attribute(xaml + "Name") == name);

    [Fact]
    public void ShellControlsHaveStableNamesUniqueIdsAndDistinctAccessKeys()
    {
        var shell = Shell();
        var navigation = Named(shell, "Navigation");
        Assert.Equal("ShellNavigation", (string?)navigation.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("ShellNavigation", (string?)navigation.Attribute(xaml + "Uid"));
        Assert.Null(navigation.Attribute("AutomationProperties.Name"));
        Assert.Null(navigation.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("Main navigation", resources["ShellNavigation.AutomationProperties.Name"]);
        var menu = navigation.Elements().Single(element => element.Name.LocalName == "NavigationView.MenuItems");
        var destinations = new[] { "Containers", "Images", "Volumes", "Networks", "Compose", "Environment", "AgentSandboxes" };
        var keys = new[] { "C", "I", "V", "N", null, "E", "A" };
        var glyphs = new[] { "\uE7B8", "\uE81E", "\uEDA2", "\uE968", "\uE8A5", "\uE770", "\uEA18" };
        var items = menu.Elements().ToArray();
        Assert.Equal(destinations.Length, items.Length);
        var uids = new[] { "ShellNavContainers", "ShellNavImages", "ShellNavVolumes", "ShellNavNetworks", "ShellNavCompose", "ShellNavEnvironment", "AgentSandboxesNavigation" };
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var title = destinations[index] == "AgentSandboxes" ? "Agent Sandboxes" : destinations[index];
            Assert.Equal(title, resources[$"{uids[index]}.Content"]);
            Assert.Null(item.Attribute("Content"));
            Assert.Equal(destinations[index].ToLowerInvariant(), (string?)item.Attribute("Tag"));
            Assert.Equal($"Navigate{destinations[index]}", (string?)item.Attribute("AutomationProperties.AutomationId"));
            Assert.Equal(title, resources[$"{uids[index]}.AutomationProperties.Name"]);
            Assert.Null(item.Attribute("AutomationProperties.Name"));
            Assert.Equal(keys[index], (string?)item.Attribute("AccessKey"));
            Assert.Equal("Right", (string?)item.Attribute("KeyTipPlacementMode"));
            var helpText = index switch
            {
                4 => "Not available in this version of PodWin",
                5 => "Ctrl+5",
                6 => "Ctrl+6",
                _ => $"Ctrl+{index + 1}"
            };
            Assert.Equal(helpText, resources[$"{uids[index]}.AutomationProperties.HelpText"]);
            Assert.Null(item.Attribute("AutomationProperties.HelpText"));
            Assert.Null(item.Attribute("Icon"));
            var icon = Assert.Single(Assert.Single(item.Elements(), element => element.Name.LocalName == "NavigationViewItem.Icon").Elements());
            Assert.Equal("FontIcon", icon.Name.LocalName);
            Assert.Equal(glyphs[index], (string?)icon.Attribute("Glyph"));
            Assert.Equal("Segoe Fluent Icons", (string?)icon.Attribute("FontFamily"));
        }
        var paletteButton = Named(shell, "CommandPaletteButton");
        Assert.Equal("ShellCommandPaletteButton", (string?)paletteButton.Attribute(xaml + "Uid"));
        Assert.Equal("O", (string?)paletteButton.Attribute("AccessKey"));
        Assert.Equal("Bottom", (string?)paletteButton.Attribute("KeyTipPlacementMode"));
        Assert.Equal("False", (string?)paletteButton.Attribute("TitleBar.IsDragRegion"));
        Assert.Equal("Stretch", (string?)paletteButton.Attribute("HorizontalAlignment"));
        Assert.Null(paletteButton.Attribute("MinWidth"));
        Assert.Null(paletteButton.Attribute("MaxWidth"));
        Assert.Equal("CommandPaletteButton", (string?)paletteButton.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Control+K", (string?)paletteButton.Attribute("AutomationProperties.AcceleratorKey"));
        Assert.Null(paletteButton.Attribute("AutomationProperties.Name"));
        var compact = Assert.Single(shell.Descendants(),
            element => (string?)element.Attribute(xaml + "Name") == "CommandPaletteCompact");
        Assert.DoesNotContain(compact.Descendants(), setter =>
            (string?)setter.Attribute("Target") == "CommandPaletteButton.Width");
        Assert.Contains(compact.Descendants(), setter =>
            (string?)setter.Attribute("Target") == "CommandPaletteButton.MaxWidth" &&
            (string?)setter.Attribute("Value") == "{StaticResource PodWinTitleBarSearchMaxWidth}");
        Assert.Contains(compact.Descendants(), setter =>
            (string?)setter.Attribute("Target") == "CommandPaletteButton.Padding" &&
            (string?)setter.Attribute("Value") == "{StaticResource PodWinSpaceNone}");
        Assert.Equal("Search or jump to",
            resources["ShellCommandPaletteButton.AutomationProperties.Name"]);
        Assert.Equal("Search or jump to (Ctrl+K)",
            resources["ShellCommandPaletteButton.ToolTipService.ToolTip"]);
        Assert.Equal("O", resources["ShellCommandPaletteButton.AccessKey"]);
        Assert.Equal("Raw", (string?)Named(shell, "CommandPaletteButtonLabel")
            .Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("Raw", (string?)Named(shell, "CommandPaletteButtonShortcut")
            .Attribute("AutomationProperties.AccessibilityView"));
        foreach (var (name, accessibleName, key) in new[]
        {
            ("SessionPicker", "Existing WSLc session", "W"),
            ("DiscoverButton", "Discover sessions", "D"),
            ("ConnectButton", "Connect to selected session", "T"),
            ("SwitchSessionButton", "Switch session: connect to the selected session", "J"),
            ("CreateOwnedSessionButton", "Create session for PodWin", "M"),
            ("ReconnectOwnedSessionButton", "Reconnect to the retained PodWin session", "F"),
            ("CheckAgainButton", "Check again for a retained PodWin session", "1"),
            ("ObserveOwnedSessionButton", "Check state of the PodWin session", "H"),
            ("TerminateOwnedSessionButton", "Terminate the PodWin session", "Y")
        })
        {
            var control = Named(shell, name);
            Assert.Equal(name, (string?)control.Attribute("AutomationProperties.AutomationId"));
            if (name == "SessionPicker")
            {
                Assert.Null(control.Attribute(xaml + "Uid"));
                Assert.Equal(
                    "{x:Bind sessionFlow.SessionPickerName, Mode=OneWay}",
                    (string?)control.Attribute("AutomationProperties.Name"));
                Assert.Equal(
                    "{x:Bind sessionFlow.SessionPickerHelpText, Mode=OneWay}",
                    (string?)control.Attribute("AutomationProperties.HelpText"));
            }
            else if (name.EndsWith("OwnedSessionButton", StringComparison.Ordinal))
            {
                var uid = (string)control.Attribute(xaml + "Uid")!;
                Assert.Equal(accessibleName, resources[$"{uid}.AutomationProperties.Name"]);
                Assert.Equal(key, resources[$"{uid}.AccessKey"]);
                Assert.Null(control.Attribute("AutomationProperties.Name"));
            }
            else if (name != "DiscoverButton")
            {
                var uid = (string)control.Attribute(xaml + "Uid")!;
                Assert.Equal(accessibleName, resources[$"{uid}.AutomationProperties.Name"]);
                Assert.Null(control.Attribute("AutomationProperties.Name"));
            }
            Assert.Equal(key, (string?)control.Attribute("AccessKey"));
        }
        var ids = shell.Descendants().Attributes("AutomationProperties.AutomationId").Select(attribute => attribute.Value)
            .Append("NavigateSettings").ToArray();
        Assert.All(ids, id => Assert.False(string.IsNullOrWhiteSpace(id)));
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        var accessKeys = shell.Descendants().Attributes("AccessKey").Select(attribute => attribute.Value).Append("S").ToArray();
        Assert.Equal(21, accessKeys.Length);
        Assert.Equal(accessKeys.Length, accessKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [InlineData("CreateOwnedSession_Click", "sessionFlow.CreateAsync(request,ConfirmOwnedSession,")]
    [InlineData(
        "ReconnectOwnedSession_Click",
        "sessionFlow.ReconnectAsync(RetainedSessionRequestResolver.Resolve(sessionStorage,settings,requestDefaults.LegacyRequest),ConfirmOwnedSession,")]
    [InlineData("ObserveOwnedSession_Click", "sessionFlow.ObserveAsync(ConfirmOwnedSession,")]
    [InlineData("TerminateOwnedSession_Click", "sessionFlow.TerminateAsync(ConfirmOwnedSession,")]
    public void OwnedSessionActionsRequireConfirmationForTheExactTarget(string handlerName, string flowCall)
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var compact = Regex.Replace(presenter, @"\s+", "");
        Assert.Contains($"privateasyncvoid{handlerName}", compact);
        Assert.Contains("callbacks.RunOperationAsync", compact);
        Assert.Contains(flowCall, compact);
        var dialogPresenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var tracker = SourceTree.Read(@"src\PodWin.Presentation\DialogPresentationTracker.cs");
        Assert.Contains("dialog.DispatcherQueue.TryEnqueue(() => action())", dialogPresenter);
        Assert.Contains("if (isAttached())", tracker);
        Assert.Contains("hide();", tracker);
        Assert.DoesNotMatch(@"ownedSession\w*\.(Create|Reconnect|Shutdown|Terminate)Async", source);
    }

    [Fact]
    public void ConfirmOwnedSessionDelegatesTheExactConsentContentWithoutAutoAccepting()
    {
        var compact = Regex.Replace(
            SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"), @"\s+", "");
        Assert.Contains(
            "privateasyncTask<bool>ConfirmOwnedSession(" +
            "SessionLaunchConfirmationconfirmation,CancellationTokencancellationToken){" +
            "Dismiss();varaccepted=awaitContentDialogPresenter.ConfirmAsync(" +
            "parts.Root.XamlRoot,confirmation.Content,cancellationToken);" +
            "RestoreFocus();returnaccepted;}",
            compact);
        Assert.DoesNotContain("ConfirmOwnedSessionActionAsync", compact);
        // The only answer-yes-at-once confirm is the switch's, and it runs only after the one review was accepted:
        // SessionSwitchFlow calls PrepareAsync after ReviewAsync returns true, and Cancel never reaches it. It lives in
        // SessionSwitchPreparation, and only that port of the presenter calls it.
        Assert.Equal(0, Regex.Count(compact, Regex.Escape("Task.FromResult(true)")));
        Assert.DoesNotContain("PrepareSwitchTargetAsync", compact);
        var preparation = Regex.Replace(SourceTree.Read(@"src\PodWin.App\Shell\SessionSwitchPreparation.cs"), @"\s+", "");
        Assert.Equal(1, Regex.Count(preparation, Regex.Escape("Task.FromResult(true)")));
        Assert.Contains(
            "staticTask<bool>Reviewed(SessionLaunchConfirmationconfirmation,CancellationTokentoken)=>Task.FromResult(true);",
            preparation);
        Assert.Contains("publicasyncTask<RuntimeSession>PrepareAsync(SessionSwitchReviewreview,", preparation);
        var appRoot = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var users = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) &&
                !file.Contains(@"\bin\", StringComparison.Ordinal))
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"\bSessionSwitchPreparation\b"))
            .Select(file => Path.GetRelativePath(appRoot, file))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal([@"Shell\SessionFlyoutPresenter.cs", @"Shell\SessionSwitchPreparation.cs"], users);
    }

    [Fact]
    public void OwnedSessionButtonsStayDisabledUntilTheFlowCanActOnTheExactTarget()
    {
        var shell = Shell();
        foreach (var name in new[] { "CreateOwnedSessionButton", "ReconnectOwnedSessionButton",
            "ObserveOwnedSessionButton", "TerminateOwnedSessionButton" })
            Assert.Equal("False", (string?)Named(shell, name).Attribute("IsEnabled"));

        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "CreateOwnedSessionButton.IsEnabled = launchable &&\n" +
            "            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.None;",
            source);
        Assert.Contains(
            "RemoveEmptySessionRootButton.IsEnabled = launchable &&\n" +
            "            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.EmptyPrivateRoot;",
            source);
        Assert.Contains(
            "ReconnectOwnedSessionButton.IsEnabled = launchable &&\n" +
            "            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.Reusable;",
            source);
        Assert.Contains("ObserveOwnedSessionButton.IsEnabled = hasTarget;", source);
        Assert.Contains(
            "TerminateOwnedSessionButton.IsEnabled = hasTarget && sessionFlow.State != SessionState.Stopped;",
            source);
        Assert.Contains("sessionFlow.Target is null && viewModel.Environment?.MeetsBaseline == true", source);
        Assert.Contains("!sessionFlow.IsBusy", source);
    }

    [Fact]
    public void RetainedProbeTransitionsRefreshEnabledActions()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var apply = Regex.Match(source,
            @"(?ms)^    private void ApplyRetainedProbeStatus\(\).*?^    \}");

        Assert.True(apply.Success);
        Assert.Contains("callbacks.UpdateControls();", apply.Value,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyPrivateRootRemovalPrecedesReconnectInFocusOrder()
    {
        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var focus = Regex.Match(source,
            @"(?ms)^    public void KeepFocus\(\).*?^    \}");

        Assert.True(focus.Success);
        Assert.Contains(
            "parts.CreateOwnedSessionButton, parts.RemoveEmptySessionRootButton, " +
            "parts.ReconnectOwnedSessionButton",
            Regex.Replace(focus.Value, @"\s+", " "),
            StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionStatusRaisesTheAutomationLiveRegionEventAfterUpdatingText()
    {
        var shell = Shell();
        var status = Named(shell, "OwnedSessionStatusText");
        Assert.Equal("{x:Bind sessionFlow.StatusText, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal("Polite", (string?)status.Attribute("AutomationProperties.LiveSetting"));

        var source = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var handler = Regex.Match(source, @"(?ms)^    private void SessionFlow_PropertyChanged\(.*?^    \}");
        Assert.True(handler.Success);
        Assert.Contains("args.PropertyName == nameof(SessionLaunchFlowViewModel.StatusText)", handler.Value);

        var projection = handler.Value.IndexOf(
            "SessionFlyoutState.OwnedStatusLine(", StringComparison.Ordinal);
        var textUpdate = handler.Value.IndexOf(
            "parts.OwnedStatusText.Text = statusLine ?? string.Empty;", StringComparison.Ordinal);
        var peerLookup = handler.Value.IndexOf(
            "FrameworkElementAutomationPeer.FromElement(parts.OwnedStatusText)", StringComparison.Ordinal);
        var peerCreation = handler.Value.IndexOf(
            "FrameworkElementAutomationPeer.CreatePeerForElement(parts.OwnedStatusText)", StringComparison.Ordinal);
        var liveRegionEvent = handler.Value.IndexOf(
            "peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);", StringComparison.Ordinal);
        Assert.True(projection >= 0 && textUpdate > projection && peerLookup > textUpdate &&
            peerCreation > peerLookup &&
            liveRegionEvent > peerCreation, handler.Value);
        Assert.Contains("using Microsoft.UI.Xaml.Automation.Peers;", source);
    }

    [Fact]
    public void LateOwnedSessionStopRefreshesTheStateNoticeFromAUiPropertyChange()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var handler = Regex.Match(presenter,
            @"(?ms)^    private void SessionFlow_PropertyChanged\(.*?^    \}");
        Assert.True(handler.Success);
        Assert.Contains(
            "args.PropertyName == nameof(SessionLaunchFlowViewModel.FlowState)", handler.Value);
        Assert.Contains(
            "sessionFlow is { IsBusy: false, FlowState: SessionLaunchFlowState.Stopped }", handler.Value);
        Assert.Contains("callbacks.ReportSessionFlow(SessionLaunchFlowState.Stopped);", handler.Value);
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("OwnedSessionStateNotice", ShellMethod(
            source, "private void ReportSessionFlow(SessionLaunchFlowState state)"));
    }

    [Fact]
    public void ExplicitObserveCompletionOpensTheStateNoticeForRunningOrStopped()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var observe = Regex.Match(presenter,
            @"(?ms)^    public Task ObserveOwnedSessionAsync\(\) =>.*?" +
            @"callbacks\.ReportObservedSessionFlow\);");
        Assert.True(observe.Success);
        Assert.Contains(
            "callbacks.ReportObservedSessionFlow", observe.Value, StringComparison.Ordinal);

        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var report = ShellMethod(source, "private void ReportObservedSessionFlow(SessionLaunchFlowState state)");
        Assert.Contains("ReportSessionFlow(state);", report, StringComparison.Ordinal);
        Assert.Matches(
            @"if \(state is SessionLaunchFlowState\.Running or SessionLaunchFlowState\.Stopped\)\s+" +
            @"Notice\.IsOpen = true;",
            report);
    }

    [Fact]
    public void ExplicitObserveCompletionKeepsDeclinedAndCanceledSilent()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var observe = Regex.Match(presenter,
            @"(?ms)^    public Task ObserveOwnedSessionAsync\(\) =>.*?" +
            @"callbacks\.ReportObservedSessionFlow\);");
        Assert.True(observe.Success);
        Assert.Contains(
            "callbacks.ReportObservedSessionFlow", observe.Value, StringComparison.Ordinal);

        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var report = ShellMethod(source, "private void ReportObservedSessionFlow(SessionLaunchFlowState state)");
        Assert.Equal(1, Regex.Count(report, @"\bNotice\.IsOpen\s*="));
        Assert.DoesNotContain("ConsentDeclined", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Canceled", report, StringComparison.Ordinal);
    }

    [Fact]
    public void BackgroundStoppedReportDoesNotUseObserveCompletionVisibility()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.NotEmpty(ShellMethod(
            source, "private void ReportObservedSessionFlow(SessionLaunchFlowState state)"));
        var handler = Regex.Match(presenter,
            @"(?ms)^    private void SessionFlow_PropertyChanged\(.*?^    \}");
        Assert.True(handler.Success);
        Assert.Contains(
            "callbacks.ReportSessionFlow(SessionLaunchFlowState.Stopped);",
            handler.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ReportObservedSessionFlow", handler.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void AwaitingConsentPropertyChangeDispatchesTheSessionStatusReaction()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs")
            .ReplaceLineEndings("\n");
        var handler = Regex.Match(presenter,
            @"(?ms)^    private void SessionFlow_PropertyChanged\(.*?^    \}");
        Assert.True(handler.Success);
        Assert.Contains(
            "switch (SessionFlyoutPresenterPolicy.ReactionFor(args.PropertyName))",
            handler.Value);
        Assert.Contains(
            "case SessionFlowPropertyReaction.ApplySessionStatus:\n" +
            "                callbacks.ApplySessionStatus();",
            handler.Value);
        Assert.Contains(
            "case SessionFlowPropertyReaction.UpdateControls:\n" +
            "                callbacks.UpdateControls();",
            handler.Value);
    }

    [Fact]
    public void DiscoveryNameTracksEveryVisibleLabelAndInitialNoticeIsDiscoveryOnly()
    {
        var shell = Shell();
        var discover = Named(shell, "DiscoverButton");
        const string actionBinding = "{x:Bind viewModel.Discovery.ActionLabel, Mode=OneWay}";
        Assert.Equal(actionBinding, (string?)discover.Attribute("Content"));
        var accessibleName = (string?)discover.Attribute("AutomationProperties.Name");
        Assert.Equal(actionBinding, accessibleName);
        Assert.Contains("sessions", resources["ShellDiscoverButton.AutomationProperties.HelpText"]);
        Assert.Null(discover.Attribute("AutomationProperties.HelpText"));
        var notices = new[]
        {
            DiscoveryNotice.Initial(LocalizationTests.English), DiscoveryNotice.Checking(LocalizationTests.English), DiscoveryNotice.Canceled(LocalizationTests.English),
            DiscoveryNotice.FromEnvironment(LocalizationTests.English, new("3.0.4", "3.0.4", [])),
            DiscoveryNotice.FromEnvironment(LocalizationTests.English, new("3.0.5", "3.0.5", [])),
            DiscoveryNotice.FromEnvironment(LocalizationTests.English, new("3.0.4", "3.0.4", [new(1, "existing")])),
            DiscoveryNotice.FromFailure(LocalizationTests.English, new IOException()),
            DiscoveryNotice.FromPrerequisites(LocalizationTests.English, new([new(PrerequisiteFailure.WslcMissing)]))
        };
        string[] labels = ["Discover", "Retry discovery"];
        Assert.Equal(labels,
            notices.Select(notice => notice.ActionLabel).Distinct().Order().ToArray());
        Assert.All(notices, notice =>
        {
            var resolvedName = accessibleName == actionBinding ? notice.ActionLabel : accessibleName;
            Assert.Contains(notice.ActionLabel, resolvedName);
        });
        var info = Named(shell, "Notice");
        Assert.Equal(DiscoveryNotice.Initial(LocalizationTests.English).Title, resources["ShellDiscoveryNotice.Title"]);
        Assert.Null(info.Attribute("Title"));
        Assert.Null(info.Attribute("Message"));
        Assert.Equal(DiscoveryNotice.Initial(LocalizationTests.English).Message, resources["ShellDiscoveryNotice.Message"]);
        Assert.DoesNotContain("modify containers", info.ToString());
        var helpLink = Named(shell, "NoticeHelpLink");
        Assert.Equal("{x:Bind viewModel.Discovery.HelpLabel, Mode=OneWay}", (string?)helpLink.Attribute("Content"));
        Assert.Equal("{x:Bind viewModel.Discovery.HelpUri, Mode=OneWay}", (string?)helpLink.Attribute("NavigateUri"));
        Assert.Equal("{x:Bind viewModel.Discovery.HelpLabel, Mode=OneWay}",
            (string?)helpLink.Attribute("AutomationProperties.Name"));
        Assert.Equal("Collapsed", (string?)helpLink.Attribute("Visibility"));
        Assert.DoesNotContain(shell.Descendants(), element => (string?)element.Attribute(xaml + "Name") == "SetupLink");
        var about = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "AboutSection.xaml"));
        var setupLink = Named(about, "WslcSetupLink");
        Assert.Equal("{x:Bind presentation:DiscoveryNotice.SetupUri}", (string?)setupLink.Attribute("NavigateUri"));
        Assert.Equal("Official Microsoft WSLc setup instructions, opens in your browser",
            resources["AboutWslcSetupLink.AutomationProperties.Name"]);
        Assert.Null(setupLink.Attribute("AutomationProperties.Name"));
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var discoveryHandler = Regex.Match(source, @"(?ms)^    private void Discovery_PropertyChanged\(.*?^    \}");
        Assert.True(discoveryHandler.Success);
        Assert.DoesNotContain("SetupLink", discoveryHandler.Value);
        Assert.Contains("ApplyNoticeChrome();", discoveryHandler.Value);
        var chromeHandler = Regex.Match(source, @"(?ms)^    private void ApplyNoticeChrome\(\)\s*\{.*?^    \}");
        Assert.True(chromeHandler.Success);
        Assert.Contains("PrerequisiteNoticeVisibility.For(", chromeHandler.Value);
        Assert.Contains("PrerequisiteChecklist.Visibility = chrome.ShowChecklist ? Visibility.Visible : Visibility.Collapsed;",
            chromeHandler.Value);
        Assert.Contains("PrerequisiteActions.Visibility = chrome.ShowActions ? Visibility.Visible : Visibility.Collapsed;",
            chromeHandler.Value);
        Assert.Contains("NoticeHelpLink.Visibility = chrome.ShowHelpLink ? Visibility.Visible : Visibility.Collapsed;",
            chromeHandler.Value);
    }

    [Fact]
    public void PrerequisiteChromeVisibilityIsOwnedByApplyNoticeChromeAndSetNoticeFlagsAreExplicit()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        foreach (var element in new[] { "PrerequisiteChecklist", "PrerequisiteActions", "NoticeHelpLink" })
            Assert.Single(Regex.Matches(source, $@"\b{element}\.Visibility\s*="));
        var chromeHandler = Regex.Match(source, @"(?ms)^    private void ApplyNoticeChrome\(\)\s*\{.*?^    \}").Value;
        Assert.Contains("NoticeHelpLink.Visibility =", chromeHandler);
        Assert.Contains("ApplyNoticeChrome();",
            Regex.Match(source, @"(?ms)^    private void SetNotice\(.*?^    \}").Value);
        Assert.Contains("ApplyNoticeChrome();",
            Regex.Match(source, @"(?ms)^    private void Discovery_PropertyChanged\(.*?^    \}").Value);
        var openLogs = Regex.Match(source, @"(?ms)^    private async Task OpenLogsFolderAsync\(\)\s*\{.*?^    \}").Value;
        var failureNotice = Regex.Match(source, @"(?ms)^    private void ShowOperationFailureNotice\(.*?^    \}").Value;
        Assert.NotEmpty(openLogs);
        Assert.NotEmpty(failureNotice);
        Assert.Contains("SetNotice(", openLogs);
        Assert.DoesNotContain("discoveryNotice: true", openLogs);
        Assert.DoesNotContain("discoveryNotice: true", failureNotice);
        Assert.Contains("SetNotice(InfoBarSeverity.Error, notice.Title, notice.Message);", failureNotice);
    }

    [Fact]
    public void PrerequisiteCheckAgainIsAnApprovedRetryWithBoundChecklist()
    {
        var shell = Shell();
        var checkAgain = Named(shell, "PrerequisiteCheckAgain");
        var uid = (string?)checkAgain.Attribute(xaml + "Uid");
        Assert.Equal("PrerequisiteCheckAgain", uid);
        Assert.Equal("Check again for prerequisites", resources[$"{uid}.AutomationProperties.Name"]);
        Assert.False(resources.ContainsKey($"{uid}.AccessKey"));
        Assert.Null(checkAgain.Attribute("AccessKey"));
        Assert.Equal("PrerequisiteCheckAgain_Click", (string?)checkAgain.Attribute("Click"));
        Assert.Equal("PrerequisiteCheckAgain", (string?)checkAgain.Attribute("AutomationProperties.AutomationId"));
        var checklist = Named(shell, "PrerequisiteChecklist");
        Assert.Equal("{x:Bind viewModel.Discovery.Checklist, Mode=OneWay}", (string?)checklist.Attribute("ItemsSource"));
        Assert.Equal("Collapsed", (string?)checklist.Attribute("Visibility"));
        var checklistPanel = Assert.Single(checklist.Descendants(), element =>
            element.Name.LocalName == "StackPanel" &&
            element.Parent?.Name.LocalName == "ItemsPanelTemplate");
        Assert.Equal("{StaticResource PodWinSpaceSmall}", (string?)checklistPanel.Attribute("Spacing"));
        var checklistRow = checklist.Descendants().First(element => element.Name.LocalName == "Grid");
        Assert.Null(checklistRow.Attribute("Margin"));
        var actions = checkAgain.Parent!;
        var content = actions.Parent!;
        Assert.Equal("{StaticResource PodWinSpaceMedium}", (string?)content.Attribute("Spacing"));
        Assert.DoesNotContain(shell.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "PrerequisiteChecklistSafety");
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Matches(@"private async void PrerequisiteCheckAgain_Click\(object sender, RoutedEventArgs e\)\s*=>\s*await DiscoverAsync\(\);",
            source);
        Assert.DoesNotContain("Process.Start", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)\brunas\b", source);
        Assert.DoesNotMatch(@"\bVerb\s*=", source);
    }

    [Fact]
    public void ExistingAcceleratorsHelpAndPoliteSnapshotRemainDeclared()
    {
        var shell = Shell();
        Assert.Equal("Hidden", (string?)Named(shell, "Root").Attribute("KeyboardAcceleratorPlacementMode"));
        var accelerators = shell.Descendants().Where(element => element.Name.LocalName == "KeyboardAccelerator").ToArray();
        Assert.Equal(9, accelerators.Length);
        for (var number = 1; number <= 6; number++)
        {
            var accelerator = Assert.Single(accelerators, element => (string?)element.Attribute("Key") == $"Number{number}");
            Assert.Equal("Control", (string?)accelerator.Attribute("Modifiers"));
            Assert.Equal("NavigationAccelerator_Invoked", (string?)accelerator.Attribute("Invoked"));
        }
        var back = Assert.Single(accelerators, element => (string?)element.Attribute("Key") == "Left");
        Assert.Equal("Menu", (string?)back.Attribute("Modifiers"));
        Assert.Equal("BackAccelerator_Invoked", (string?)back.Attribute("Invoked"));
        var palette = Assert.Single(accelerators, element => (string?)element.Attribute("Key") == "K");
        Assert.Equal("Control", (string?)palette.Attribute("Modifiers"));
        Assert.Equal("CommandPaletteAccelerator_Invoked", (string?)palette.Attribute("Invoked"));
        var guide = Assert.Single(accelerators, element => (string?)element.Attribute("Key") == "F1");
        Assert.Equal("UserGuideAccelerator_Invoked", (string?)guide.Attribute("Invoked"));
        Assert.Equal("Ctrl+K opens the command palette. Ctrl+1 through Ctrl+6 select Containers, Images, Volumes, Networks, Environment, and Agent Sandboxes. Ctrl+, opens Settings. Ctrl+7 and Ctrl+8 are unassigned. Alt+Left goes back.",
            resources["ShellNavigation.AutomationProperties.HelpText"]);
        Assert.Equal("Polite", (string?)Named(shell, "SnapshotText").Attribute("AutomationProperties.LiveSetting"));
        Assert.DoesNotContain(shell.Descendants().Attributes(), attribute => attribute.Name.LocalName is "TabIndex" or "Template");
        Assert.DoesNotContain(shell.Descendants(), element => element.Name.LocalName == "ControlTemplate");
    }

    [Fact]
    public void ReadyFooterChangesRaiseOneDeferredPoliteAnnouncementAfterLayout()
    {
        Assert.Equal("Polite", (string?)Named(Shell(), "SnapshotText")
            .Attribute("AutomationProperties.LiveSetting"));

        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var apply = ShellMethod(source, "private void ApplyInventory(Inventory snapshot)");
        Assert.Contains("var previousSnapshotText = SnapshotText.Text;", apply);
        Assert.Contains("viewModel.Containers.InventoryState == ContainerInventoryState.Ready", apply);
        Assert.Contains("!string.Equals(previousSnapshotText, snapshotText, StringComparison.Ordinal)", apply);
        Assert.Equal(1, Regex.Count(apply,
            @"ScheduleSnapshotAnnouncement\(snapshotText\)", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("ScheduleSnapshotAnnouncement", ShellMethod(
            source, "private void ApplySessionStatus()"));

        // The footer waits for the end of the operation and for the pause of a status line, then asks the voice order.
        var scheduled = ShellMethod(
            source, "private void ScheduleSnapshotAnnouncement(string expectedText)");
        Assert.Contains("footerAnnouncementText = expectedText;", scheduled);
        Assert.DoesNotContain("RaiseAutomationEvent", scheduled);

        var announcement = ShellMethod(source, "private void AnnounceSnapshot()");
        var layout = announcement.IndexOf("SnapshotText.UpdateLayout();", StringComparison.Ordinal);
        var liveEvent = announcement.IndexOf(
            "RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);", StringComparison.Ordinal);
        Assert.True(layout >= 0 && liveEvent > layout);
        Assert.Contains("inventory is null", announcement);
        Assert.Contains(
            "viewModel.Containers.InventoryState != ContainerInventoryState.Ready", announcement);
        Assert.Contains(
            "!string.Equals(SnapshotText.Text, footerAnnouncementText, StringComparison.Ordinal)", announcement);
        Assert.Equal(1, Regex.Count(announcement,
            @"RaiseAutomationEvent\(AutomationEvents\.LiveRegionChanged\)",
            RegexOptions.CultureInvariant));
    }

    [Fact]
    public void PanelsWithKeyboardAcceleratorsHideTheAutomaticToolTip()
    {
        var sourceRoot = Path.Combine(AppContext.BaseDirectory, "AppSource");
        var hosts = Directory.EnumerateFiles(sourceRoot, "*.xaml", SearchOption.AllDirectories)
            .SelectMany(path =>
            {
                var document = XDocument.Load(path);
                return document.Descendants().Where(element => element.Elements().Any(child =>
                        child.Name.LocalName.EndsWith(".KeyboardAccelerators", StringComparison.Ordinal)))
                    .Select(element => (Path: Path.GetRelativePath(sourceRoot, path), Element: element));
            })
            .ToArray();

        Assert.NotEmpty(hosts);
        foreach (var host in hosts)
        {
            Assert.True(
                (string?)host.Element.Attribute("KeyboardAcceleratorPlacementMode") == "Hidden",
                $"{host.Path}: <{host.Element.Name.LocalName}> with keyboard accelerators must hide automatic tooltips.");
        }
    }

    [Fact]
    public void DiscoveryCallerUsesTestedBoundaryAndDisplaysSafeNotice()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        Assert.Contains("await DiscoverAsync();", source);
        Assert.Contains(
            "Discover_Click(objectsender,RoutedEventArgse){Dismiss();awaitcallbacks.DiscoverAsync();RestoreFocus();}",
            Regex.Replace(presenter, @"\s+", ""));
        Assert.Contains("await viewModel.DiscoverCommand.ExecuteAsync(null);", source);
        Assert.Contains("}, discovery: true);", source);
        Assert.Contains("await OperationErrorBoundary.RunAsync(() => operation(lifetime.Token), ex =>", source);
        Assert.Contains("var notice = ex is RuntimePrerequisiteException prerequisite", source);
        Assert.Contains("? DiscoveryNotice.FromPrerequisites(strings, prerequisite.Report)", source);
        Assert.Contains(": discovery ? OperationErrorBoundary.DiscoveryFailureNotice(viewModel.Discovery, ex, strings) : null;", source);
        Assert.True(HasSafeOperationNotice(source),
            "The failure callback must route only discovery or fixed operation notices to SetNotice.");
        Assert.Contains("catch (OperationCanceledException) when (closing)", source);
    }

    [Fact]
    public void OperationBoundaryCatchesEveryNonCancellationFailure()
    {
        var source = File.ReadAllText(SourcePath("OperationErrorBoundary.cs"));
        Assert.Contains("catch (Exception ex) when (ex is not OperationCanceledException)", source);
        Assert.Contains("reportFailure(ex);", source);
        Assert.DoesNotContain("catch (IOException", source);
    }

    [Fact]
    public void EveryContentDialogUsesTheNonReentrantPresenter()
    {
        var sourceRoot = Path.Combine(AppContext.BaseDirectory, "ShellSource");
        var callSites = Directory.GetFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !string.Equals(Path.GetFileName(path), "ContentDialogPresenter.cs", StringComparison.Ordinal))
            .Where(path => Regex.IsMatch(File.ReadAllText(path),
                @"(?<!ContentDialogPresenter)(?<!paletteHost)\.ShowAsync\("))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(callSites);
        var presenter = File.ReadAllText(SourcePath("ContentDialogPresenter.cs"));
        Assert.Contains("if (!await gate.TryEnterAsync(cancellationToken))", presenter);
        Assert.Contains("return await dialog.ShowAsync();", presenter);
        Assert.Contains("gate.ShowOwnedAsync(create, async dialog =>", presenter);
        Assert.Contains("DialogTheme.Apply(dialog, xamlRoot);", presenter);
        var containers = File.ReadAllText(SourcePath("ContainersPage.xaml.cs"));
        var shell = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("ShowOwnedAsync(XamlRoot, () => new ContainerDetailsDialog(", containers);
        Assert.Contains("ShowOwnedAsync(Root.XamlRoot, () => new ContainerDetailsDialog(", shell);
    }

    [Fact]
    public void ReentrantShellOperationGuardsShowSafeNoticesInsteadOfThrowing()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("if (busy)\n        {\n            ShowOperationFailureNotice(new InvalidOperationException());\n            return;\n        }", source);
        Assert.Contains("if (sessionFlyout.SelectedSession is not { } selected || client is null)\n        {\n            ShowOperationFailureNotice(new InvalidOperationException());\n            return;\n        }", source);
        Assert.Contains("if (connectedSession is not { } session || client is null)\n        {\n            ShowOperationFailureNotice(new InvalidOperationException());\n            return;\n        }", source);
    }

    [Fact]
    public void NoticesOpenInlineForWarningsAndErrorsWithoutAContextPanel()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        static string Squeeze(string text) => Regex.Replace(text, @"\s+", "");
        string Method(string name)
        {
            var match = Regex.Match(source, @"(?ms)^    private void " + name + @"\(.*?^    \}");
            Assert.True(match.Success, name);
            return Squeeze(match.Value);
        }

        Assert.Contains(Squeeze("""
            Notice.IsOpen = alwaysOpen || severity is InfoBarSeverity.Warning or InfoBarSeverity.Error ||
                discoveryNotice && viewModel.Discovery.RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc;
            """), Method("SetNotice"));
        Assert.DoesNotContain("SessionContextToggle", source);
        Assert.DoesNotContain("ApplySessionContext", source);
        Assert.DoesNotContain("ShowSessionContext", source);
    }

    [Theory]
    [InlineData("notice?.Message ?? failureNotice.Message", "notice?.Message ?? ex.Message")]
    [InlineData("notice?.Message ?? failureNotice.Message", "notice?.Message ?? ex.ToString()")]
    [InlineData("notice?.Message ?? failureNotice.Message", "notice?.Message ?? $\"{ex}\"")]
    [InlineData("notice?.Title ?? failureNotice.Title", "notice?.Title ?? ex.Message")]
    [InlineData("var failureNotice = OperationErrorBoundary.OperationFailureNotice(ex, strings, imagePullValidation: validation);",
        "var failureNotice = (Title: \"Operation failed\", Message: ex.Message);")]
    [InlineData("var failureNotice = OperationErrorBoundary.OperationFailureNotice(ex, strings, imagePullValidation: validation);",
        "var alias = ex; var failureNotice = (Title: \"Operation failed\", Message: alias.Message);")]
    [InlineData("notice?.Message ?? failureNotice.Message", "notice?.Message ?? ex.InnerException?.Message")]
    [InlineData("var failureNotice = OperationErrorBoundary.OperationFailureNotice(ex, strings, imagePullValidation: validation);",
        "var failureNotice = OperationErrorBoundary.OperationFailureNotice(ex, strings, imagePullValidation: validation); Log(ex);")]
    public void OperationNoticeContractRejectsRuntimeTextMutations(string before, string after)
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains(before, source);
        Assert.False(HasSafeOperationNotice(source.Replace(before, after, StringComparison.Ordinal)));
    }

    private static bool HasSafeOperationNotice(string source)
    {
        var callback = Regex.Match(source,
            @"(?s)OperationErrorBoundary\.RunAsync\(\(\) => operation\(lifetime\.Token\), ex =>\s*\{(?<body>.*?)if \(discovery\b");
        if (!callback.Success)
            return false;
        const string expected = """
            var notice = ex is RuntimePrerequisiteException prerequisite
                ? DiscoveryNotice.FromPrerequisites(strings, prerequisite.Report)
                : discovery ? OperationErrorBoundary.DiscoveryFailureNotice(viewModel.Discovery, ex, strings) : null;
            if (notice is not null)
                viewModel.SetDiscoveryNotice(notice);
            var failureNotice = OperationErrorBoundary.OperationFailureNotice(ex, strings, imagePullValidation: validation);
            SetNotice(notice is { IsError: false } ? InfoBarSeverity.Informational : InfoBarSeverity.Error,
                notice?.Title ?? failureNotice.Title,
                notice?.Message ?? failureNotice.Message, discoveryNotice: notice is not null);
            noticeIsPullFailure = validation && notice is null;
            """;
        var body = Regex.Replace(callback.Groups["body"].Value, @"\s+", "");
        var pattern = "^" + Regex.Escape(Regex.Replace(expected, @"\s+", "")) + "$";
        return Regex.IsMatch(body, pattern);
    }

    [Fact]
    public void ImagePullUsesTheSharedSafeOperationBoundary()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var pullImage = PullImageSource();

        Assert.Contains("request.Validate();", pullImage);
        Assert.Contains("throw new ImagePullRefusedException(model.UnavailableMessage);", pullImage);
        Assert.Contains("await RunOperationAsync(async token =>", pullImage);
        Assert.Contains("}, validation: true);", pullImage);
        Assert.Contains("bool validation = false)", source);
    }

    [Fact]
    public void ImagePullRechecksConsentedRequestAndOwnerAfterDialog() =>
        Assert.Empty(PullConsentErrors(PullImageSource()));

    [Theory]
    [InlineData("token.ThrowIfCancellationRequested();", "")]
    [InlineData("ownedSession.Lifecycle is not { State: SessionState.Running } confirmed", "ownedSession.Lifecycle is not { } confirmed")]
    [InlineData("ownedSession.Lifecycle is not { State: SessionState.Running } confirmed", "lifecycle is not { State: SessionState.Running } confirmed")]
    [InlineData(" || target != connectedSession", "")]
    [InlineData("viewModel.Containers.Invalidate(InventoryStaleReason.ImagePull);", "")]
    [InlineData("PullImageAsync(current, request, target,", "PullImageAsync(current, current, target,")]
    public void PullConsentContractRejectsMutationsOfProductionSource(string before, string after)
    {
        var source = PullImageSource();
        Assert.Contains(before, source);
        Assert.NotEmpty(PullConsentErrors(source.Replace(before, after, StringComparison.Ordinal)));
    }

    private static string PullImageSource()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var method = Regex.Match(source, @"(?ms)^    private async Task PullImageAsync\(\)\r?\n    \{.*?^    \}");
        Assert.True(method.Success, "PullImageAsync must have its own method body.");
        return method.Value;
    }

    private static List<string> PullConsentErrors(string source)
    {
        var errors = new List<string>();
        var position = -1;
        foreach (var statement in new[]
        {
            "if (await ContentDialogPresenter.ShowAsync(dialog, token) != ContentDialogResult.Primary)",
            "token.ThrowIfCancellationRequested();",
            "var current = new ImagePullRequest(model.Reference, model.AllTags);",
            "if (ownedSession.Lifecycle is not { State: SessionState.Running } confirmed ||",
            "confirmed.Target != target || target != connectedSession)",
            "throw new ImagePullRefusedException(model.UnavailableMessage);",
            "viewModel.Containers.Invalidate(InventoryStaleReason.ImagePull);",
            "ownedSession.PullImageAsync(current, request, target,"
        })
        {
            var next = source.IndexOf(statement, position + 1, StringComparison.Ordinal);
            if (next < 0)
                errors.Add(statement);
            else
                position = next;
        }
        return errors;
    }

    [Fact]
    public void OwnedSessionNoticesAndGatesRequireTheExactRunningTarget() =>
        Assert.Empty(OwnedSessionGateErrors(File.ReadAllText(SourcePath("MainWindow.xaml.cs"))));

    [Fact]
    public void StoreChannelUsesTheSameOwnedSessionAndPullGates()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var store = StoreStartupContractTests.ChannelView(source, "PODWIN_STORE");

        Assert.Contains("channelCapabilities.SupportsOwnedSessions && flowIdle", store);
        Assert.Contains(
            "viewModel.Environment is not null,\n            channelCapabilities.SupportsOwnedSessions,\n            sessionFlyout.RetainedSessionState,\n            HasPendingSessionSwitch,\n            sessionFlyout.IsRetainedSessionProbeInFlight,\n            sessionFlyout.RetainedSessionProbeExhausted,\n            sessionFlow.SetupHold,\n            sessionFlow.SetupHoldHeldByPodWin,\n            sessionFlow.IsStartBlocked,\n            sessionFlow.IsSessionDiskUnknown);",
            store);
        Assert.DoesNotContain("launchable = false;", store);
        Assert.Contains("viewModel.Images.Pull.IsOwnerRunning = channelCapabilities.SupportsImagePull", store);
        Assert.Contains("if (!channelCapabilities.SupportsImagePull)", store);

        var direct = StoreStartupContractTests.ChannelView(source, "PODWIN_DIRECT");
        Assert.Contains(
            "viewModel.Environment is not null,\n            channelCapabilities.SupportsOwnedSessions,\n            sessionFlyout.RetainedSessionState,\n            HasPendingSessionSwitch,\n            sessionFlyout.IsRetainedSessionProbeInFlight,\n            sessionFlyout.RetainedSessionProbeExhausted,\n            sessionFlow.SetupHold,\n            sessionFlow.SetupHoldHeldByPodWin,\n            sessionFlow.IsStartBlocked,\n            sessionFlow.IsSessionDiskUnknown);",
            direct);
        Assert.DoesNotContain("launchable = false;", direct);
    }

    [Theory]
    [InlineData("SessionLaunchFlowState.OutcomeUnknown => InfoBarSeverity.Warning,", "SessionLaunchFlowState.OutcomeUnknown => InfoBarSeverity.Success,")]
    [InlineData("SessionLaunchFlowState.Failed => InfoBarSeverity.Error,", "SessionLaunchFlowState.Failed => InfoBarSeverity.Success,")]
    [InlineData("_ => InfoBarSeverity.Informational", "_ => InfoBarSeverity.Success")]
    [InlineData("var flowIdle = canUseRuntime && !sessionFlow.IsBusy;", "var flowIdle = canUseRuntime;")]
    [InlineData("var hasTarget = flowIdle && sessionFlow.Target is not null;", "var hasTarget = flowIdle;")]
    [InlineData("ownedSession.Lifecycle is { State: SessionState.Running } owner &&", "ownedSession.Lifecycle is { } owner &&")]
    [InlineData("owner.Target == connectedSession;", "owner.Target is not null;")]
    // While PodWin compacts the disk of its session, nothing that would open that disk is on.
    [InlineData("!sessionFlow.IsStartBlocked;", "true;")]
    [InlineData(
        "viewModel.Images.Pull.IsOwnerRunning = channelCapabilities.SupportsImagePull &&",
        "viewModel.Images.Pull.IsOwnerRunning =")]
    [InlineData(
        "viewModel.Images.Pull.HasRunningOwner = canUseRuntime && viewModel.Images.Pull.IsOwnerRunning;",
        "viewModel.Images.Pull.HasRunningOwner = viewModel.Images.Pull.IsOwnerRunning;")]
    public void OwnedSessionGateContractRejectsMutationsOfProductionSource(string before, string after)
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains(before, source);
        Assert.NotEmpty(OwnedSessionGateErrors(source.Replace(before, after, StringComparison.Ordinal)));
    }

    private static string ShellMethod(string source, string signature)
    {
        var method = Regex.Match(source, $@"(?ms)^    {Regex.Escape(signature)}\r?\n    \{{.*?^    \}}");
        Assert.True(method.Success, $"{signature} must have its own method body.");
        return method.Value;
    }

    private static List<string> OwnedSessionGateErrors(string source)
    {
        var report = ShellMethod(source, "private void ReportSessionFlow(SessionLaunchFlowState state)");
        var controls = ShellMethod(source, "private void UpdateControls()");
        var errors = new List<string>();
        foreach (var line in new[]
        {
            "SessionLaunchFlowState.Running => InfoBarSeverity.Success,",
            "SessionLaunchFlowState.OutcomeUnknown => InfoBarSeverity.Warning,",
            "SessionLaunchFlowState.Failed => InfoBarSeverity.Error,",
            "_ => InfoBarSeverity.Informational"
        })
        {
            if (!report.Contains(line, StringComparison.Ordinal))
                errors.Add(line);
        }
        if (Regex.Count(report, @"\bInfoBarSeverity\.Success\b") != 1)
            errors.Add("Only Running may report InfoBarSeverity.Success.");
        foreach (var line in new[]
        {
            "var flowIdle = canUseRuntime && !sessionFlow.IsBusy;",
            "var hasTarget = flowIdle && sessionFlow.Target is not null;",
            "var launchable = channelCapabilities.SupportsOwnedSessions && flowIdle &&",
            "sessionFlow.Target is null && viewModel.Environment?.MeetsBaseline == true &&",
            "!sessionFlow.IsStartBlocked;",
            "SwitchToPodWinSessionButton.IsEnabled = canUseRuntime && !sessionFlow.IsStartBlocked;",
            "ObserveOwnedSessionButton.IsEnabled = hasTarget;",
            "TerminateOwnedSessionButton.IsEnabled = hasTarget && sessionFlow.State != SessionState.Stopped;",
            "viewModel.Images.Pull.IsOwnerRunning = channelCapabilities.SupportsImagePull &&",
            "ownedSession.Lifecycle is { State: SessionState.Running } owner &&",
            "owner.Target == connectedSession;",
            "viewModel.Images.Pull.HasRunningOwner = canUseRuntime && viewModel.Images.Pull.IsOwnerRunning;"
        })
        {
            if (!controls.Contains(line, StringComparison.Ordinal))
                errors.Add(line);
        }
        return errors;
    }

    [Fact]
    public void BuiltInSettingsAndShortcutCallerHaveExplicitSourceWiring()
    {
        var shell = Shell();
        Assert.Equal("Root_Loaded", (string?)Named(shell, "Root").Attribute("Loaded"));
        Assert.Equal("True", (string?)Named(shell, "Navigation").Attribute("IsSettingsVisible"));
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("Navigation.SettingsItem is NavigationViewItem settingsItem", source);
        Assert.Contains("AutomationProperties.SetAutomationId(settingsItem, \"NavigateSettings\");", source);
        Assert.Contains("AutomationProperties.SetName(settingsItem, strings.GetString(\"ShellNavSettingsName\"));", source);
        Assert.Contains("AutomationProperties.SetHelpText(settingsItem, strings.GetString(\"ShellNavSettingsHelpText\"));", source);
        Assert.Equal("Settings", resources["ShellNavSettingsName"]);
        Assert.Equal("Ctrl+,", resources["ShellNavSettingsHelpText"]);
        var rootLoaded = ShellMethod(
            source,
            "private async void Root_Loaded(object sender, RoutedEventArgs e)")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "settingsItem.AccessKey = \"S\";\n" +
            "            settingsItem.KeyTipPlacementMode = SettingsNavigationKeyTipPlacementMode();",
            rootLoaded,
            StringComparison.Ordinal);
        Assert.Contains("AccessKeyManager.EnterDisplayMode(xamlRoot);", source);
        Assert.Contains("AccessKeyManager.ExitDisplayMode();", source);
        Assert.Contains("NativeSmokeAccessKeyToggle", source);
        Assert.Contains("args.Handled = paletteHost.TryNavigateShortcut(", source);
        Assert.Contains("(int)sender.Key - (int)Windows.System.VirtualKey.Number0", source);
        Assert.Contains("args.Key == (VirtualKey)188", source);
        var host = SourceTree.Read(@"src\PodWin.App\Shell\ShellCommandPaletteHost.cs");
        Assert.Contains("NavigationShortcuts.TryNavigate(", host);
        Assert.Contains("navigation, number, channelCapabilities.IsNavigationAvailable", host);
        Assert.Contains("navigation.GoBackCommand.Execute(null);", source);
    }

    [Fact]
    public void NavigationKeyTipPlacementMirrorsFlowDirectionChanges()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "private KeyTipPlacementMode NavigationKeyTipPlacementMode() =>\n" +
            "        Root.FlowDirection == FlowDirection.RightToLeft\n" +
            "            ? KeyTipPlacementMode.Top\n" +
            "            : KeyTipPlacementMode.Right;",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "private static KeyTipPlacementMode SettingsNavigationKeyTipPlacementMode() =>\n" +
            "        KeyTipPlacementMode.Top;",
            source,
            StringComparison.Ordinal);
        var applyPlacement = ShellMethod(source, "private void ApplyNavigationKeyTipPlacement()");
        Assert.Contains(
            "HelpNavigationItem.KeyTipPlacementMode = placement;",
            applyPlacement,
            StringComparison.Ordinal);
        Assert.Contains(
            "settingsItem.KeyTipPlacementMode = SettingsNavigationKeyTipPlacementMode();",
            applyPlacement,
            StringComparison.Ordinal);
        Assert.Contains(
            "Root.RegisterPropertyChangedCallback(\n" +
            "            FrameworkElement.FlowDirectionProperty,\n" +
            "            (_, _) =>\n" +
            "            {\n" +
            "                ApplyNavigationKeyTipPlacement();",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "Root.UnregisterPropertyChangedCallback(\n" +
            "                    FrameworkElement.FlowDirectionProperty, rootFlowDirectionChangedToken);",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "foreach (var item in Navigation.MenuItems.OfType<NavigationViewItem>())\n" +
            "            item.KeyTipPlacementMode = placement;",
            applyPlacement,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TitleBarControlHostsBackAndPaneButtonsWithoutFixedInsets()
    {
        var shell = Shell();
        var root = Named(shell, "Root");
        var rows = root.Elements().Single(element => element.Name.LocalName == "Grid.RowDefinitions")
            .Elements().Select(row => (string)row.Attribute("Height")!).ToArray();
        Assert.Equal(["Auto", "*"], rows);

        var titleBar = Named(shell, "ShellTitleBar");
        Assert.Equal("TitleBar", titleBar.Name.LocalName);
        Assert.Same(root, titleBar.Parent);
        Assert.True((string?)titleBar.Attribute("Grid.Row") is null or "0");
        // The control reserves the caption-button insets and height itself, including right-to-left.
        Assert.DoesNotContain(titleBar.Attributes(), attribute => attribute.Name.LocalName is "Margin" or "Padding" or "Height");
        Assert.Equal("ShellTitleBar", (string?)titleBar.Attribute(xaml + "Uid"));
        Assert.Equal("WSLc container manager", resources["ShellTitleBar.Subtitle"]);
        Assert.Equal("True", (string?)titleBar.Attribute("IsBackButtonVisible"));
        Assert.Equal("ShellTitleBar_BackRequested", (string?)titleBar.Attribute("BackRequested"));
        Assert.Equal("True", (string?)titleBar.Attribute("IsPaneToggleButtonVisible"));
        Assert.Equal("ShellTitleBar_PaneToggleRequested", (string?)titleBar.Attribute("PaneToggleRequested"));

        var navigation = Named(shell, "Navigation");
        Assert.Equal("Collapsed", (string?)navigation.Attribute("IsBackButtonVisible"));
        Assert.Equal("False", (string?)navigation.Attribute("IsPaneToggleButtonVisible"));
        Assert.Null(navigation.Attribute("BackRequested"));

        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("SetTitleBar(ShellTitleBar);", source);
        Assert.Contains("ShellTitleBar.IsBackButtonEnabled = navigation.CanGoBack;", source);
        Assert.DoesNotContain("IsBackEnabled", source);
        Assert.Matches(@"void ShellTitleBar_BackRequested\(TitleBar sender, object args\) =>\s+navigation\.GoBackCommand\.Execute\(null\);", source);
    }

    [Fact]
    public void TitleBarPaneToggleAnnouncesTheNewPaneState()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        var handler = Regex.Match(source,
            @"(?ms)^    private void ShellTitleBar_PaneToggleRequested\(TitleBar sender, object args\)\r?\n    \{.*?^    \}");
        Assert.True(handler.Success, "The pane toggle handler must be a block that can announce the new state.");

        string[] ordered =
        [
            "Navigation.IsPaneOpen = !Navigation.IsPaneOpen;",
            "var announcement = Navigation.IsPaneOpen",
            "? strings.GetString(\"ShellNavigationPaneOpened\")",
            ": strings.GetString(\"ShellNavigationPaneClosed\");",
            "FrameworkElementAutomationPeer.FromElement(sender)",
            "?? FrameworkElementAutomationPeer.CreatePeerForElement(sender);",
            "peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,",
            "AutomationNotificationProcessing.MostRecent, announcement, \"PodWin.NavigationPane\");"
        ];
        var position = -1;
        foreach (var fragment in ordered)
        {
            var next = handler.Value.IndexOf(fragment, StringComparison.Ordinal);
            Assert.True(next > position, $"Expected '{fragment}' after the previous step in:\n{handler.Value}");
            Assert.True(handler.Value.IndexOf(fragment, next + 1, StringComparison.Ordinal) < 0,
                $"Expected '{fragment}' only once in:\n{handler.Value}");
            position = next;
        }

        Assert.Equal("Navigation pane opened", resources["ShellNavigationPaneOpened"]);
        Assert.Equal("Navigation pane closed", resources["ShellNavigationPaneClosed"]);
    }

    [Fact]
    public void ApplyingInventoryUpdatesBothContainerAndImagePages()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("viewModel.Containers.Apply(snapshot.Containers, snapshot.CapturedAt);", source);
        Assert.Contains("viewModel.Images.Apply(snapshot.Images, snapshot.Containers, snapshot.CapturedAt);", source);
        var connect = source.Split("private Task RunConnectAsync", 2)[1]
            .Split("// Only the retained owner", 2)[0];
        Assert.Contains("viewModel.Containers.Invalidate(InventoryStaleReason.ReadFailed, selected);", connect);
    }

    [Fact]
    public void ConnectedCallersUseTestedConsentAndPrerequisiteBoundary()
    {
        var source = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("this.connection = connection;", source);
        Assert.Contains("connectionDialogs.Attach(this);", source);
        Assert.DoesNotContain("new ConnectionService(", source);
        Assert.DoesNotContain("connection = new(", source);
        var services = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "AppServices.cs"));
        Assert.Contains("provider.GetRequiredService<ConnectionDialogsHost>(), provider.GetRequiredService<IRuntimePrerequisites>()", services);
        Assert.Contains("snapshot = await connection.ConnectAsync(selected, token);", source);
        Assert.Contains("readToken => connection.RefreshAsync(session, readToken), token)", source);
        // A run, a copy and a shell rely on a read with the full check of a change (#404).
        Assert.Contains("ReadInventory: connection.RefreshBeforeChangeAsync,", source);
        Assert.Contains("connection.ReadInspectJsonBeforeChangeAsync(session, containerId, token)", source);
        Assert.Contains("connection.RefreshBeforeChangeAsync(session, token)", File.ReadAllText(SourcePath("MainWindow.ContainerCopy.cs")));
        Assert.Contains("WslProgramStamp.Read(Path.Combine(Path.GetDirectoryName(WslcExecutable)!, \"wsl.exe\"))", services);
        Assert.Contains("return connection.CreateLogSourceAsync(session, container,", source);
        Assert.Contains("connection.Disconnect();", source);
        Assert.DoesNotContain("client.ReadInventoryAsync(", source);
        Assert.DoesNotContain("client.ReadLogsAsync(", source);
    }
}
