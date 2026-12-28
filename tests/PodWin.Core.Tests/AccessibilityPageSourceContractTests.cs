using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// These contracts inspect production XAML source, not a native UI Automation tree.
public sealed class AccessibilityPageSourceContractTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] pageNames =
        ["EnvironmentPage", "SettingsPage", "AboutSection"];
    private static readonly (string File, string RelativePath)[] settingsHostedChannelSources =
    [
        ("UpdatesSection.xaml", @"src\PodWin.App\DirectUpdates\UpdatesSection.xaml"),
        ("StartupSection.xaml", @"src\PodWin.App\DirectStartup\Views\StartupSection.xaml"),
        ("StoreUpdatesCard.xaml", @"src\PodWin.App\StoreUpdates\StoreUpdatesCard.xaml"),
        ("LaunchAtSignInSection.xaml", @"src\PodWin.App\StoreStartup\LaunchAtSignInSection.xaml"),
    ];
    private static readonly (string File, string AutomationId, string Resource, string Binding)[]
        settingsHostedAccessKeyBindings =
    [
        ("StartupSection.xaml", "DirectStartupToggle", "DirectStartupToggleAccessKey",
            "{x:Bind ViewModel.ToggleAccessKey}"),
    ];
    private static readonly (string Page, string? Name, string Id, string Uid, string NameResource, string? AccessKeyResource,
        string? ViewModelName, string? ViewModelAccessKey)[] expectedControls =
    [
        ("SettingsPage", "ThemePicker", "SettingsAppearancePicker", "SettingsAppearancePicker",
            "SettingsAppearancePicker.AutomationProperties.Name", "SettingsAppearancePicker.AccessKey", null, null),
        ("SettingsPage", null, "SettingsAppearanceWindows", "SettingsAppearanceWindows",
            "SettingsAppearanceWindows.AutomationProperties.Name", null, null, null),
        ("SettingsPage", null, "SettingsAppearanceLight", "SettingsAppearanceLight",
            "SettingsAppearanceLight.AutomationProperties.Name", null, null, null),
        ("SettingsPage", null, "SettingsAppearanceDark", "SettingsAppearanceDark",
            "SettingsAppearanceDark.AutomationProperties.Name", null, null, null),
        ("SettingsPage", "SandboxPresetChoose",
            "{x:Bind presentation:SandboxDestinationPresetRowViewModel.ActionAutomationId(Key)}",
            "", "SandboxPresetActionReviewName", null, "ActionName", null),
        ("SettingsPage", "SandboxPresetUpdateReviewButton", "SettingsSandboxPresetUpdateReview",
            "SandboxPresetUpdateReview", "SandboxPresetUpdateReviewName", null, null, null),
        ("SettingsPage", "SandboxDestinationInput", "SettingsSandboxDestinationInput",
            "SandboxDestinationsInput", "SandboxDestinationsInput.AutomationProperties.Name",
            null, null, null),
        ("SettingsPage", "SandboxDestinationsAdd", "SettingsSandboxDestinationAdd",
            "SandboxDestinationsAdd", "SandboxDestinationsAdd.AutomationProperties.Name",
            null, null, null),
        ("SettingsPage", "SandboxDestinationRemove",
            "{x:Bind presentation:SandboxDestinationItemViewModel.RemoveAutomationId(Entry)}",
            "", "SandboxDestinationRemoveName", null, "RemoveName", null),
        ("SettingsPage", "SandboxCpuBox", "SettingsSandboxCpuBox", "AgentSandboxSettingsCpu",
            "AgentSandboxSettingsCpu.AutomationProperties.Name", null, null, null),
        ("SettingsPage", "SandboxMemoryBox", "SettingsSandboxMemoryBox", "AgentSandboxSettingsMemory",
            "AgentSandboxSettingsMemory.AutomationProperties.Name", null, null, null),
        ("SettingsPage", "SandboxOutputBudgetBox", "SettingsSandboxOutputBudgetBox",
            "AgentSandboxSettingsOutputBudget", "AgentSandboxSettingsOutputBudget.AutomationProperties.Name",
            "AgentSandboxSettingsOutputBudget.AccessKey", null, null),
        ("SettingsPage", "OpenLogsFolderButton", "SettingsOpenLogsFolderButton", "SettingsOpenLogsFolder",
            "SettingsOpenLogsFolder.AutomationProperties.Name", "SettingsOpenLogsFolder.AccessKey", null, null),
        ("EnvironmentPage", "CopyDiagnosticsButton", "EnvironmentCopyDiagnosticsButton",
            "EnvironmentCopyDiagnosticsButton", "EnvironmentCopyDiagnosticsButton.AutomationProperties.Name",
            "EnvironmentCopyDiagnosticsButton.AccessKey", null, null),
        ("EnvironmentPage", null, "EnvironmentCleanUp", "EnvironmentCleanUp",
            "EnvironmentCleanUp.AutomationProperties.Name", null, null, null),
        ("EnvironmentPage", "EnvironmentDiscoverButton", "EnvironmentDiscoverButton", "",
            "DiscoveryNoticeDiscover", null, null, null),
        ("EnvironmentPage", "EnvironmentSessionConnectButton",
            "{x:Bind local:EnvironmentPage.SessionConnectAutomationId(Session.Id)}", "",
            "EnvironmentSessionConnectAccessibleName", null, null, null),
        ("EnvironmentPage", "EnvironmentSessionDisconnectButton",
            "{x:Bind local:EnvironmentPage.SessionDisconnectAutomationId(Session.Id)}", "",
            "EnvironmentSessionDisconnectAccessibleName", null, null, null),
        // The section Managed by your organization is the last card of the page, so its buttons come last.
        ("EnvironmentPage", "ManagedPolicyRefreshButton", "EnvironmentManagedRefresh", "",
            "ManagedPolicyRefreshName", null, null, null),
        ("EnvironmentPage", "ManagedPolicyCopyListButton", "EnvironmentManagedCopyList", "",
            "ManagedPolicyCopyListName", null, null, null),
        ("AboutSection", "CopyVersionButton", "AboutCopyVersion", "AboutCopyVersion",
            "AboutCopyVersion.AutomationProperties.Name", null, null, null),
        ("AboutSection", "UserGuideButton", "AboutUserGuideLink", "AboutUserGuideLink",
            "AboutUserGuideLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "WslcSetupLink", "AboutWslcSetupLink", "AboutWslcSetupLink",
            "AboutWslcSetupLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "WebsiteLink", "AboutWebsiteLink", "AboutWebsiteLink",
            "AboutWebsiteLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "SupportLink", "AboutSupportLink", "AboutSupportLink",
            "AboutSupportLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "FeedbackLink", "AboutFeedbackLink", "AboutFeedbackLink",
            "AboutFeedbackLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "StoreLink", "AboutStoreLink", "AboutStoreLink",
            "AboutStoreLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "StoreWebLink", "AboutStoreWebLink", "AboutStoreWebLink",
            "AboutStoreWebLink.AutomationProperties.Name", null, null, null),
        ("AboutSection", "LicenseButton", "AboutLicenseButton", "",
            "AboutLicenseAction", "AboutLicenseAccessKey", "LicenseActionText", "LicenseAccessKey"),
        ("AboutSection", "NoticeButton", "AboutNoticeButton", "",
            "AboutNoticeAction", "AboutNoticeAccessKey", "NoticeActionText", "NoticeAccessKey"),
        ("AboutSection", "ThirdPartyNoticesButton", "AboutThirdPartyNoticesButton", "",
            "AboutThirdPartyNoticesAction", "AboutThirdPartyNoticesAccessKey",
            "ThirdPartyNoticesActionText", "ThirdPartyNoticesAccessKey")
    ];
    private static readonly Dictionary<string, string> expectedClasses = new(StringComparer.Ordinal)
    {
        ["EnvironmentPage"] = "PodWin.App.EnvironmentPage",
        ["SettingsPage"] = "PodWin.App.SettingsPage",
        ["AboutSection"] = "PodWin.App.AboutSection"
    };
    private static readonly Dictionary<string, string> resources =
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

    [Fact]
    public void InScopePageSourcesMeetAccessibilityContracts()
    {
        Assert.Empty(CheckContracts(LoadSources(), resources));
    }

    [Fact]
    public void EveryItemsControlContainerIsOutsideTheTabOrder()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var failures = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\bin\") && !path.Contains(@"\obj\"))
            .Select(path => (Path: path, Document: XDocument.Load(path)))
            .SelectMany(source => source.Document.Descendants(presentation + "ItemsControl")
                .Where(control => (string?)control.Attribute("IsTabStop") != "False")
                .Select(control =>
                    $"{Path.GetRelativePath(root, source.Path)}:{(string?)control.Attribute(xaml + "Name") ?? "unnamed"}"))
            .ToArray();
        Assert.Empty(failures);
    }

    [Theory]
    [InlineData("Containers")]
    [InlineData("Images")]
    [InlineData("Volumes")]
    public void RefreshButtonIsAttachedToFocusReturnAndBoundToRefresh(string page)
    {
        var code = SourceTree.Read($@"src\PodWin.App\{page}Page.xaml.cs");
        Assert.Contains("RefreshFocusReturn.Attach(RefreshButton);", code, StringComparison.Ordinal);
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", $"{page}Page.xaml"));
        var refresh = Assert.Single(markup.Descendants(presentation + "Button"),
            element => (string?)element.Attribute(xaml + "Name") == "RefreshButton");
        Assert.Equal("Refresh_Click", (string?)refresh.Attribute("Click"));
    }

    [Fact]
    public void RefreshFocusReturnOnlyRedirectsWhileTheButtonIsDisabled()
    {
        var helper = SourceTree.Read(@"src\PodWin.App\RefreshFocusReturn.cs");
        Assert.Contains("if (!refresh.IsEnabled && returnTo is { IsLoaded: true, IsEnabled: true } target)", helper,
            StringComparison.Ordinal);
        Assert.Contains("args.TrySetNewFocusedElement(target);", helper, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsSectionIconsAreDecorativeAndHeadersStayLocalized()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        var icons = page.Descendants(presentation + "FontIcon").ToArray();
        Assert.Equal(["\uE790", "\uE895", "\uEA18", "\uE72E", "\uE946"],
            icons.Select(icon => (string?)icon.Attribute("Glyph")));
        Assert.All(icons, icon =>
        {
            Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));
            Assert.Equal("{StaticResource PodWinSettingsIconStyle}", (string?)icon.Attribute("Style"));
            Assert.Equal(presentation + "Grid", icon.Parent!.Name);
            Assert.Equal("Auto,*", (string?)icon.Parent.Attribute("ColumnDefinitions"));
        });
        var titles = icons.Select(icon => icon.Parent!.Descendants(presentation + "TextBlock").First()).ToArray();
        Assert.Equal(
            ["SettingsAppearanceHeader", "SettingsDistributionDetailsTitle",
                "SettingsSandboxDetailsTitle", "SettingsPrivacyDetailsTitle", "SettingsAboutDetailsTitle"],
            titles.Select(title => (string?)title.Attribute(xaml + "Uid")));
        Assert.All(titles, title =>
            Assert.True(resources.ContainsKey((string)title.Attribute(xaml + "Uid")! + ".Text")));
    }

    [Fact]
    public void EnvironmentStylesValuesByMeasurement()
    {
        var page = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "EnvironmentPage.xaml"));
        XElement Value(string path) => page.Descendants(presentation + "TextBlock")
            .Single(e => ((string?)e.Attribute("Text") ?? "").StartsWith($"{{x:Bind ViewModel.{path},", StringComparison.Ordinal)
                || (string?)e.Attribute("Text") == $"{{x:Bind ViewModel.{path}}}");

        Assert.Equal("{StaticResource PodWinUnknownValueStyle}", (string?)Value("WslVersion").Attribute("Style"));
        foreach (var (path, flag) in new[]
        {
            ("ClientVersion", "IsClientVersionMeasured"), ("ManagerVersion", "IsManagerVersionMeasured"),
            ("SessionState", "IsSessionStateMeasured"), ("ContainerCount", "IsInventoryMeasured"),
            ("ImageCount", "IsInventoryMeasured"), ("SessionsText", "IsSessionListMeasured"),
        })
            Assert.Equal($"{{x:Bind MetricStyle(ViewModel.{flag}), Mode=OneWay}}", (string?)Value(path).Attribute("Style"));
    }

    [Theory]
    [InlineData("localized-name", "SettingsPage.xaml: ThemePicker localized accessible name")]
    [InlineData("label-not-in-name", "SettingsPage.xaml: ThemePicker localized visible label")]
    [InlineData("duplicate-label", "SettingsPage.xaml: ThemePicker localized visible label")]
    [InlineData("label-outside-card", "SettingsPage.xaml: ThemePicker localized visible label")]
    [InlineData("automation-id", "SettingsPage.xaml: ThemePicker stable automation ID")]
    [InlineData("heading-id-prefix", "In-scope pages: stable, unique page-prefixed automation IDs")]
    [InlineData("access-key", "AboutSection.xaml: LicenseButton localized access key")]
    [InlineData("access-key-conflict", "Settings: access keys distinct from shell")]
    [InlineData("direct-hosted-access-key-conflict", "Settings: access keys distinct from shell")]
    [InlineData("store-hosted-access-key-conflict", "Settings: access keys distinct from shell")]
    [InlineData("tab-stop", "SettingsPage.xaml: ThemePicker keyboard reachable")]
    [InlineData("tab-index", "SettingsPage.xaml: ordered tab indices")]
    [InlineData("settings-order", "SettingsPage.xaml: interactive control order")]
    [InlineData("about-order", "AboutSection.xaml: interactive control order")]
    [InlineData("theme-color", "AboutSection.xaml: theme brush Foreground")]
    [InlineData("status-text", "EnvironmentPage.xaml: text status")]
    [InlineData("environment-name", "EnvironmentPage.xaml: session list localized accessible name")]
    public void ContractCheckerRejectsRegressionsInProductionSources(string mutation, string diagnostic)
    {
        var sources = LoadSources();
        var values = new Dictionary<string, string>(resources, StringComparer.Ordinal);
        switch (mutation)
        {
            case "localized-name":
                values.Remove("SettingsAppearancePicker.AutomationProperties.Name");
                break;
            case "label-not-in-name":
                values["SettingsAppearanceHeader.Text"] = "Theme";
                break;
            case "duplicate-label":
                values["SettingsAppearancePicker.Header"] = "Appearance";
                break;
            case "label-outside-card":
                var picker = Named(sources["SettingsPage.xaml"], "ThemePicker")!;
                var card = picker.Ancestors(presentation + "Border").First();
                picker.Remove();
                card.AddBeforeSelf(picker);
                break;
            case "automation-id":
                Named(sources["SettingsPage.xaml"], "ThemePicker")!
                    .Attribute("AutomationProperties.AutomationId")!.Remove();
                break;
            case "heading-id-prefix":
                Named(sources["AboutSection.xaml"], "LicenseButton")!
                    .SetAttributeValue("AutomationProperties.AutomationId", "UnscopedHeading");
                break;
            case "access-key":
                Named(sources["AboutSection.xaml"], "LicenseButton")!.Attribute("AccessKey")!.Remove();
                break;
            case "access-key-conflict":
                values["SettingsAppearancePicker.AccessKey"] = "N";
                break;
            case "direct-hosted-access-key-conflict":
                values["AgentSandboxSettingsOutputBudget.AccessKey"] = "B";
                break;
            case "store-hosted-access-key-conflict":
                Named(sources["LaunchAtSignInSection.xaml"], "StartupToggle")!
                    .SetAttributeValue("AccessKey", "N");
                break;
            case "tab-stop":
                Named(sources["SettingsPage.xaml"], "ThemePicker")!.SetAttributeValue("IsTabStop", "False");
                break;
            case "tab-index":
                Named(sources["SettingsPage.xaml"], "ThemePicker")!.SetAttributeValue("TabIndex", "2");
                Named(sources["SettingsPage.xaml"], "OpenLogsFolderButton")!.SetAttributeValue("TabIndex", "1");
                break;
            case "settings-order":
                MoveBefore(sources["SettingsPage.xaml"], "OpenLogsFolderButton", "ThemePicker");
                break;
            case "about-order":
                MoveBefore(sources["AboutSection.xaml"], "NoticeButton", "LicenseButton");
                break;
            case "theme-color":
                sources["AboutSection.xaml"].Root!.SetAttributeValue("Foreground", "#FFFFFF");
                break;
            case "status-text":
                sources["EnvironmentPage.xaml"].Descendants(presentation + "InfoBar").First()
                    .Attribute("Message")!.Remove();
                break;
            case "environment-name":
                values.Remove("EnvironmentSessionsList.AutomationProperties.Name");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        Assert.Contains(diagnostic, CheckContracts(sources, values));
    }

    private static List<string> CheckContracts(
        Dictionary<string, XDocument> sources,
        Dictionary<string, string> localizedResources)
    {
        var errors = new List<string>();
        void Require(bool condition, string diagnostic)
        {
            if (!condition)
                errors.Add(diagnostic);
        }

        foreach (var pageName in pageNames)
        {
            var file = $"{pageName}.xaml";
            if (!sources.TryGetValue(file, out var page))
            {
                errors.Add($"{file}: missing embedded source");
                continue;
            }
            Require(page.Root?.Name == presentation + (pageName == "AboutSection" ? "UserControl" : "Page") &&
                (string?)page.Root.Attribute(xaml + "Class") == expectedClasses[pageName], $"{file}: page class");

            var controls = page.Descendants().Where(element =>
                element.Name.LocalName is "Button" or "HyperlinkButton" or "AutoSuggestBox" or
                    "ComboBox" or "ComboBoxItem" or "NumberBox")
                .ToArray();
            var expected = expectedControls.Where(control => control.Page == pageName).ToArray();
            Require(controls.Length == expected.Length, $"{file}: interactive control inventory");
            Require(controls.Select(control => (string?)control.Attribute("AutomationProperties.AutomationId"))
                .SequenceEqual(expected.Select(control => control.Id)), $"{file}: interactive control order");

            foreach (var controlContract in expected)
            {
                var control = controlContract.Name is { } controlName
                    ? Named(page, controlName)
                    : page.Descendants().SingleOrDefault(element =>
                        (string?)element.Attribute(xaml + "Uid") == controlContract.Uid);
                var prefix = $"{file}: {controlContract.Name ?? controlContract.Uid}";
                Require(control is not null, $"{prefix}: named control");
                if (control is null)
                    continue;

                Require((string?)control.Attribute("AutomationProperties.AutomationId") == controlContract.Id,
                    $"{prefix} stable automation ID");
                Require((string?)control.Attribute("IsTabStop") != "False", $"{prefix} keyboard reachable");
                var tabIndex = (string?)control.Attribute("TabIndex");
                Require(tabIndex is null || int.TryParse(tabIndex, out var parsedIndex) && parsedIndex >= 0,
                    $"{prefix} nonnegative tab index");

                if (controlContract.Page == "EnvironmentPage" &&
                    controlContract.Name is "EnvironmentDiscoverButton" or
                        "EnvironmentSessionConnectButton" or "EnvironmentSessionDisconnectButton")
                {
                    var (nameBinding, contentBinding) = controlContract.Name switch
                    {
                        "EnvironmentDiscoverButton" =>
                            ("{x:Bind ViewModel.DiscoveryActionLabel, Mode=OneWay}",
                                "{x:Bind ViewModel.DiscoveryActionLabel, Mode=OneWay}"),
                        "EnvironmentSessionConnectButton" =>
                            ("{x:Bind ConnectAccessibleName}", "{x:Bind ConnectText}"),
                        _ => ("{x:Bind DisconnectAccessibleName}", "{x:Bind DisconnectText}")
                    };
                    Require((string?)control.Attribute("AutomationProperties.Name") == nameBinding,
                        $"{prefix} localized accessible name");
                    var visibleLabel = controlContract.Name == "EnvironmentDiscoverButton"
                        ? control.Descendants(presentation + "TextBlock")
                            .SingleOrDefault(text => (string?)text.Attribute("Text") == contentBinding)
                        : control;
                    Require((string?)visibleLabel?.Attribute(
                            controlContract.Name == "EnvironmentDiscoverButton" ? "Text" : "Content") == contentBinding,
                        $"{prefix} localized visible label");
                    Require(HasResource(localizedResources, controlContract.NameResource),
                        $"{prefix} localized action resource");
                    if (controlContract.Name == "EnvironmentDiscoverButton")
                        Require((string?)control.Attribute("AccessKey") ==
                                "{x:Bind ViewModel.DiscoveryAccessKey}",
                            $"{prefix} localized access key");
                }
                else if (controlContract.Name == "SandboxDestinationRemove")
                {
                    Require((string?)control.Attribute("AutomationProperties.Name") == "{x:Bind RemoveName}",
                        $"{prefix} localized accessible name");
                    Require(HasResource(localizedResources, controlContract.NameResource) &&
                        HasResource(localizedResources, "SandboxDestinationRemove.Content"),
                        $"{prefix} localized remove action resources");
                }
                else if (controlContract.Name == "SandboxPresetChoose")
                {
                    Require((string?)control.Attribute("AutomationProperties.Name") == "{x:Bind ActionName}" &&
                        (string?)control.Attribute("Content") == "{x:Bind ActionText}",
                        $"{prefix} localized accessible name");
                    Require(new[]
                        {
                            controlContract.NameResource, "SandboxPresetActionDenyAllName",
                            "SandboxPresetActionReview", "SandboxPresetActionDenyAll"
                        }.All(resource => HasResource(localizedResources, resource)),
                        $"{prefix} localized preset action resources");
                }
                else if (controlContract.Name == "SandboxPresetUpdateReviewButton")
                {
                    Require((string?)control.Attribute(xaml + "Uid") == controlContract.Uid &&
                        (string?)control.Attribute("AutomationProperties.Name") ==
                            "{x:Bind Destinations.PresetUpdateActionName, Mode=OneWay}",
                        $"{prefix} localized accessible name");
                    Require(HasResource(localizedResources, controlContract.NameResource) &&
                        HasResource(localizedResources, "SandboxPresetUpdateReview.Content"),
                        $"{prefix} localized review action resources");
                }
                else if (controlContract.Page == "EnvironmentPage" &&
                    controlContract.Name is "ManagedPolicyRefreshButton" or "ManagedPolicyCopyListButton")
                {
                    // The buttons of "Managed by your organization" take their name and their label from the view model,
                    // in the language of the person. The label is inside the name (Label in Name).
                    var (nameBinding, labelBinding) = controlContract.Name == "ManagedPolicyRefreshButton"
                        ? ("{x:Bind ViewModel.Managed.RefreshAccessibleName}", "{x:Bind ViewModel.Managed.RefreshLabel}")
                        : ("{x:Bind ViewModel.Managed.CopyListAccessibleName}", "{x:Bind ViewModel.Managed.CopyListLabel}");
                    Require((string?)control.Attribute("AutomationProperties.Name") == nameBinding,
                        $"{prefix} localized accessible name");
                    Require(control.Descendants(presentation + "TextBlock")
                            .Any(text => (string?)text.Attribute("Text") == labelBinding),
                        $"{prefix} localized visible label");
                    Require(HasResource(localizedResources, controlContract.NameResource),
                        $"{prefix} localized action resource");
                }
                else if (controlContract.Uid.Length > 0)
                {
                    Require((string?)control.Attribute(xaml + "Uid") == controlContract.Uid,
                        $"{prefix} localized resource ID");
                    Require(control.Attribute("AutomationProperties.Name") is null &&
                        HasResource(localizedResources, controlContract.NameResource),
                        $"{prefix} localized accessible name");
                    if (controlContract.AccessKeyResource is { } accessKeyResource)
                        Require(HasResource(localizedResources, accessKeyResource), $"{prefix} localized access key");
                    if (control.Name.LocalName == "ComboBox")
                        Require(CardLabelIsInName(control, controlContract.Uid, controlContract.NameResource, localizedResources),
                            $"{prefix} localized visible label");
                    else if (control.Name.LocalName == "AutoSuggestBox")
                        Require(HasResource(localizedResources, controlContract.Uid + ".PlaceholderText"),
                            $"{prefix} localized input placeholder");
                    else if (control.Name.LocalName == "NumberBox")
                        Require(CardLabelIsInName(control, controlContract.Uid, controlContract.NameResource,
                            localizedResources), $"{prefix} localized visible label");
                    else if (control.Name.LocalName == "Button" &&
                        controlContract.Uid == "AboutCopyVersion")
                        Require(control.Descendants(presentation + "FontIcon").Any() &&
                            HasResource(localizedResources, "AboutCopyVersion.ToolTipService.ToolTip"),
                            $"{prefix} copy icon and tooltip");
                    else if (control.Name.LocalName == "Button" &&
                        controlContract.Uid == "EnvironmentCopyDiagnosticsButton")
                        Require(control.Descendants().Any(element =>
                                (string?)element.Attribute(xaml + "Uid") == "EnvironmentCopyDiagnosticsButtonLabel") &&
                            HasResource(localizedResources, "EnvironmentCopyDiagnosticsButtonLabel.Text"),
                            $"{prefix} localized visible label");
                    else
                    {
                        var nestedLabel = control.Descendants(presentation + "TextBlock")
                            .Select(text => (string?)text.Attribute(xaml + "Uid"))
                            .SingleOrDefault(uid => !string.IsNullOrWhiteSpace(uid));
                        Require(HasResource(localizedResources, nestedLabel is null
                                ? controlContract.Uid + ".Content"
                                : nestedLabel + ".Text"),
                            $"{prefix} localized visible label");
                    }
                }
                else
                {
                    var nameBinding = $"{{x:Bind ViewModel.{controlContract.ViewModelName}}}";
                    var accessKeyBinding = $"{{x:Bind ViewModel.{controlContract.ViewModelAccessKey}}}";
                    Require((string?)control.Attribute("AutomationProperties.Name") == nameBinding &&
                        (string?)control.Attribute("Content") == nameBinding &&
                        HasResource(localizedResources, controlContract.NameResource),
                        $"{prefix} localized accessible name");
                    Require(controlContract.AccessKeyResource is { } accessKeyResource &&
                        (string?)control.Attribute("AccessKey") == accessKeyBinding &&
                        HasResource(localizedResources, accessKeyResource),
                        $"{prefix} localized access key");
                }
            }

            var tabIndices = controls.Select(control => (string?)control.Attribute("TabIndex")).ToArray();
            if (tabIndices.Any(index => index is not null))
            {
                var parsedIndices = tabIndices.Select(index =>
                    int.TryParse(index, out var value) ? value : -1).ToArray();
                Require(parsedIndices.All(index => index >= 0) &&
                    parsedIndices.Distinct().Count() == parsedIndices.Length &&
                    parsedIndices.SequenceEqual(parsedIndices.Order()),
                    $"{file}: ordered tab indices");
            }

            var accessKeys = expected.Where(control => control.AccessKeyResource is not null)
                .Select(control => localizedResources.GetValueOrDefault(control.AccessKeyResource!) ?? "").ToArray();
            Require(accessKeys.All(key => !string.IsNullOrWhiteSpace(key)) &&
                accessKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == accessKeys.Length,
                $"{file}: distinct access keys");

            var colorAttributes = page.Descendants().Attributes().Where(attribute =>
                attribute.Name.LocalName is "Foreground" or "Background" or "BorderBrush" or "Fill" or "Stroke");
            foreach (var attribute in colorAttributes)
                Require(attribute.Value.StartsWith("{ThemeResource ", StringComparison.Ordinal),
                    $"{file}: theme brush {attribute.Name.LocalName}");
        }

        foreach (var (pageName, file) in new[]
        {
            ("EnvironmentPage", "EnvironmentPage.xaml"),
            ("AboutSection", "AboutSection.xaml")
        })
        {
            if (!sources.TryGetValue(file, out var page))
                continue;
            var status = page.Descendants(presentation + "InfoBar").ToArray();
            Require(status.Length > 0, $"{file}: visible text status");
            foreach (var infoBar in status)
                Require(!string.IsNullOrWhiteSpace((string?)infoBar.Attribute("Title")) &&
                    !string.IsNullOrWhiteSpace((string?)infoBar.Attribute("Message")) &&
                    !string.IsNullOrWhiteSpace((string?)infoBar.Attribute("Severity")),
                    $"{file}: text status");
        }

        var sessionsList = sources.GetValueOrDefault("EnvironmentPage.xaml")?.Descendants()
            .SingleOrDefault(element => (string?)element.Attribute(xaml + "Uid") == "EnvironmentSessionsList");
        Require(sessionsList is not null &&
            HasResource(localizedResources, "EnvironmentSessionsList.AutomationProperties.Name"),
            "EnvironmentPage.xaml: session list localized accessible name");

        var automationIds = pageNames.SelectMany(pageName =>
                sources.GetValueOrDefault($"{pageName}.xaml")?.Descendants()
                    .Attributes("AutomationProperties.AutomationId").Select(attribute => attribute.Value) ?? [])
            .ToArray();
        Require(automationIds.All(id => !string.IsNullOrWhiteSpace(id) &&
                (id.StartsWith("Settings", StringComparison.Ordinal) || id.StartsWith("About", StringComparison.Ordinal) ||
                    id.StartsWith("Compose", StringComparison.Ordinal) || id.StartsWith("Environment", StringComparison.Ordinal) ||
                    id.Contains("SessionConnectAutomationId", StringComparison.Ordinal) ||
                    id.Contains("SessionDisconnectAutomationId", StringComparison.Ordinal) ||
                    id.Contains("SandboxDestinationItemViewModel.", StringComparison.Ordinal) ||
                    id.Contains("SandboxDestinationPresetRowViewModel.", StringComparison.Ordinal) ||
                    id == "{x:Bind AutomationId}" || id == "{x:Bind PolicyAutomationId}")) &&
            automationIds.Distinct(StringComparer.Ordinal).Count() == automationIds.Length,
            "In-scope pages: stable, unique page-prefixed automation IDs");

        var settingsHostedAccessKeys = SettingsHostedAccessKeys(sources, localizedResources, errors);
        var pageAccessKeys = expectedControls.Where(control => control.AccessKeyResource is not null)
            .Select(control => localizedResources.GetValueOrDefault(control.AccessKeyResource!) ?? "")
            .Concat(settingsHostedAccessKeys).ToArray();
        var shellAccessKeys = sources.GetValueOrDefault("MainWindow.xaml")?.Descendants()
            .Attributes("AccessKey").Select(attribute => attribute.Value).Append("S") ?? [];
        Require(pageAccessKeys.All(key => !string.IsNullOrWhiteSpace(key)) &&
            pageAccessKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == pageAccessKeys.Length &&
            !pageAccessKeys.Intersect(shellAccessKeys, StringComparer.OrdinalIgnoreCase).Any(),
            "Settings: access keys distinct from shell");

        return errors;
    }

    [Fact]
    public void ImagesRowActionsButtonLabelsAndTooltipComeFromTheRowText()
    {
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml"));
        var button = Assert.Single(markup.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == "{x:Bind ActionsAutomationId}");
        Assert.Null(button.Attribute(xaml + "Uid"));
        Assert.Contains("ImageRowText.ActionName(", (string?)button.Attribute("AutomationProperties.Name") ?? "", StringComparison.Ordinal);
        Assert.DoesNotContain("ImageRowText.ActionName(", (string?)button.Attribute("ToolTipService.ToolTip") ?? "", StringComparison.Ordinal);
        Assert.Contains("ImageRowText.ActionTooltip(", (string?)button.Attribute("ToolTipService.ToolTip") ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public void ImageRowsAreSingleLineWithFullTooltipsAndAKeyboardEquivalentMenu()
    {
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml"));
        var template = Assert.Single(markup.Descendants(presentation + "DataTemplate"),
            element => (string?)element.Attribute(xaml + "DataType") == "presentation:ImageListItem");
        foreach (var binding in new[] { "Repository", "Tag", "ShortId", "CreatedText" })
        {
            var cell = Assert.Single(template.Descendants(presentation + "TextBlock"),
                element => (string?)element.Attribute("Text") == "{x:Bind " + binding + "}");
            // One line that may wrap ends at the last hyphen that fits, so the tag "4-management-alpine" was shown as "4…".
            Assert.Equal("NoWrap", (string?)cell.Attribute("TextWrapping"));
            Assert.Equal("1", (string?)cell.Attribute("MaxLines"));
            Assert.Equal("CharacterEllipsis", (string?)cell.Attribute("TextTrimming"));
            Assert.Equal("Center", (string?)cell.Attribute("VerticalAlignment"));
        }
        var size = Assert.Single(template.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") ==
                "{x:Bind local:ImagesPage.FormatImageSize(Size)}");
        Assert.Equal("NoWrap", (string?)size.Attribute("TextWrapping"));
        Assert.Equal("1", (string?)size.Attribute("MaxLines"));
        Assert.Equal("CharacterEllipsis", (string?)size.Attribute("TextTrimming"));
        Assert.Equal("Center", (string?)size.Attribute("VerticalAlignment"));
        var shortId = Assert.Single(template.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") == "{x:Bind ShortId}");
        Assert.Equal("{x:Bind Id}", (string?)shortId.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)shortId.Attribute("FontFamily"));
        Assert.All(template.Descendants(presentation + "MenuFlyoutItem"), item =>
            Assert.Single(item.Descendants(presentation + "FontIcon")));
        var list = Assert.Single(markup.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute(xaml + "Name") == "ImageList");
        Assert.Equal("ImageList_DoubleTapped", (string?)list.Attribute("DoubleTapped"));

        var code = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        Assert.Contains("IsInsideButton(source)", code, StringComparison.Ordinal);
        Assert.Contains("source.DataContext is ImageListItem row", code, StringComparison.Ordinal);
        Assert.Contains("await ShowDetailsAsync(row);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageDetailsRestoresFocusToActionsReplacementOrKnownFallback()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        var restore = Regex.Match(code,
            @"(?ms)^    private void RestoreImageDetailsFocus\(.*?^    \}").Value;
        var show = Regex.Match(code,
            @"(?ms)^    private async Task ShowDetailsAsync\(.*?^    \}").Value;

        Assert.Contains("RestoreImageDetailsFocus(row);", show, StringComparison.Ordinal);
        Assert.DoesNotContain("if (shown)", show, StringComparison.Ordinal);
        Assert.DoesNotContain("if (!shown)", show, StringComparison.Ordinal);
        Assert.Contains("ImagesFocusRestoration.SelectTarget(", restore, StringComparison.Ordinal);
        Assert.Contains("ViewModel.Items", restore, StringComparison.Ordinal);
        Assert.Contains("current.ActionsAutomationId", restore, StringComparison.Ordinal);
        Assert.Contains("ImagesSearch);", restore, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerFromItem(row)", restore, StringComparison.Ordinal);
        Assert.Contains("FocusRestorer.RestoreAfterDialog(", restore, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagesControlsViewportUsesTheScaleAwareRowBudget()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");

        // The cap follows the page, and an open result that opens, closes or wraps differently. The bar is told which
        // toolbar holds the buttons that made the result, and says itself when a result opens, closes or changes, because
        // a bar that closes is collapsed and raises no SizeChanged.
        Assert.Contains("ImagesLayout.SizeChanged += (_, _) => UpdateImagesControlsCap();",
            code, StringComparison.Ordinal);
        Assert.Contains("ImagesOutcomeBar.RevealWith = ImagesToolbar;", code, StringComparison.Ordinal);
        // The toolbar wraps with the width and the labels, so the line of the buttons that made the result is not always
        // its last one: the bar is told which buttons start the operations.
        Assert.Contains(
            "ImagesOutcomeBar.RevealButtons = [ImagesPullOpenButton, ImagesLoadOpenButton];", code, StringComparison.Ordinal);
        Assert.Contains("ImagesControlsStack.SizeChanged += (_, _) =>", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ImagesOutcomeBar.SizeChanged", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ImagesToolbar.SizeChanged", code, StringComparison.Ordinal);
        Assert.Contains("ImagesOutcomeBar.ResultChanged += (_, _) =>", code, StringComparison.Ordinal);
        Assert.DoesNotContain("BoundedViewport", code, StringComparison.Ordinal);
        Assert.Contains(
            "uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;",
            code, StringComparison.Ordinal);
        AssertSingleMethodHeader(code, "TextScaleFactor_Changed");
        var scaleChange = Regex.Match(code,
            @"(?ms)^    private void TextScaleFactor_Changed\(.*?^    \}").Value;
        var expectedScaleChange = """
            private void TextScaleFactor_Changed(UISettings sender, object args)
            {
                var newScale = uiSettings.TextScaleFactor;
                if (!imagesControlsCap.ShouldRecompute(newScale))
                    return;
                DispatcherQueue.TryEnqueue(UpdateImagesControlsCap);
            }
            """;
        Assert.Equal(
            NormalizeMethodBody(expectedScaleChange),
            NormalizeMethodBody(scaleChange));
        AssertSingleMethodHeader(code, "UpdateImagesControlsCap");
        var update = Regex.Match(code,
            @"(?ms)^    private void UpdateImagesControlsCap\(.*?^    \}").Value;
        var expectedUpdate = """
            private void UpdateImagesControlsCap()
            {
                UpdateRows();
                var cap = imagesControlsCap.TryApply(
                    ImagesLayout.ActualHeight, uiSettings.TextScaleFactor, rows.IsStacked, ImagesOutcomeBar.MeasureSpace());
                if (cap is { } appliedCap && Math.Abs(ImagesControlsViewport.MaxHeight - appliedCap) >= 0.5)
                {
                    // The list changes height with the controls. The person's place in it stays.
                    rows.KeepPlace(() => ImagesControlsViewport.MaxHeight = appliedCap);
                }
            #if PODWIN_UI_SMOKE
                PublishSplit();
            #endif
            }
            """;
        Assert.Equal(
            NormalizeMethodBody(expectedUpdate),
            NormalizeMethodBody(update));

        var navigation = Regex.Match(code,
            @"(?ms)^    protected override void OnNavigatedTo\(.*?^    \}").Value;
        Assert.Contains("UpdateImagesControlsCap();", navigation, StringComparison.Ordinal);
        Assert.Contains(
            "AutomationProperties.GetAutomationId(control) == automationId",
            code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Images", "presentation:ImageListItem",
        "RepositoryCellAutomationId,TagCellAutomationId,IdCellAutomationId,CreatedCellAutomationId,SizeCellAutomationId,UsageCellAutomationId")]
    [InlineData("Volumes", "presentation:VolumeListItem",
        "NameCellAutomationId,DriverCellAutomationId,ScopeCellAutomationId,MountpointCellAutomationId,SizeCellAutomationId,ActionsCellAutomationId")]
    public void InventoryCellsBindTheirOwnAutomationIds(
        string page, string dataType, string expectedBindings)
    {
        var markup = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", $"{page}Page.xaml"));
        var template = Assert.Single(markup.Descendants(presentation + "DataTemplate"),
            element => (string?)element.Attribute(xaml + "DataType") == dataType);

        foreach (var binding in expectedBindings.Split(','))
        {
            Assert.Single(template.Descendants(),
                element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                    $"{{x:Bind {binding}}}");
        }
    }

    [Theory]
    [InlineData("ImageDetailsEnvironmentList")]
    [InlineData("ImageDetailsLayerList")]
    [InlineData("ImageDetailsUsedByList")]
    public void ImageDetailsListsHaveLocalizedAccessibleNames(string automationId)
    {
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImageDetailsDialog.xaml"));
        var list = Assert.Single(markup.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
        var uid = Assert.IsType<string>((string?)list.Attribute(xaml + "Uid"));
        Assert.True(HasResource(resources, uid + ".AutomationProperties.Name"), $"Missing accessible name for {automationId}.");
    }

    [Theory]
    [InlineData("ImagesPage", "ImageList_ContainerContentChanging", "ImagesViewModel.RowAccessibleName")]
    [InlineData("ContainersPage", "Containers_ContainerContentChanging", "ContainersViewModel.RowAccessibleName")]
    [InlineData("NetworksPage", "Networks_ContainerContentChanging", "NetworksViewModel.RowAccessibleName")]
    [InlineData("ContainerDetailsDialog", "PublishedPortCandidates_ContainerContentChanging",
        "PublishedPortLinksViewModel.RowAccessibleName")]
    [InlineData("UserGuideDialog", "SectionList_ContainerContentChanging", "UserGuideViewModel.RowAccessibleName")]
    [InlineData("SessionEventsDialog", "EventList_ContainerContentChanging", "SessionEventsViewModel.RowAccessibleName")]
    [InlineData("LogViewerDialog", "EntryList_ContainerContentChanging", "LogViewerViewModel.RowAccessibleName")]
    public void RowListViewsNameRowsWhenRealizedAndClearRecycledRows(string page, string handler, string formatter)
    {
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", page + ".xaml"));
        Assert.Single(markup.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute("ContainerContentChanging") == handler);

        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", page + ".xaml.cs"));
        var start = code.IndexOf("private void " + handler + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing {handler} in {page}.");
        var body = code[start..(code.IndexOf(';', start) + 1)];
        Assert.Contains("AutomationProperties.SetName", body, StringComparison.Ordinal);
        Assert.Contains("InRecycleQueue", body, StringComparison.Ordinal);
        Assert.Contains(formatter, body, StringComparison.Ordinal);
    }

    private static bool HasResource(Dictionary<string, string> values, string key) =>

        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);

    // A settings card labels its control with one header; the accessible name must contain that visible label.
    private static bool CardLabelIsInName(XElement control, string uid, string nameResource, Dictionary<string, string> values)
    {
        var card = control.Ancestors(presentation + "Border")
            .FirstOrDefault(border => (string?)border.Attribute("Style") == "{StaticResource PodWinCardStyle}");
        var headers = card?.Descendants(presentation + "TextBlock")
            .Where(text => (string?)text.Attribute("Style") == "{StaticResource PodWinSettingsHeaderStyle}").ToArray() ?? [];
        var headerKey = headers.Length == 1 ? (string?)headers[0].Attribute(xaml + "Uid") + ".Text" : "";
        return !values.ContainsKey(uid + ".Header") && HasResource(values, headerKey) && HasResource(values, nameResource)
            && values[nameResource].Contains(values[headerKey], StringComparison.CurrentCultureIgnoreCase);
    }

    private static Dictionary<string, XDocument> LoadSources()
    {
        const string prefix = "PodWin.UiSource.";
        var assembly = typeof(AccessibilityPageSourceContractTests).Assembly;
        var sources = new Dictionary<string, XDocument>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing embedded UI source: {name}");
            sources.Add(name[prefix.Length..], XDocument.Load(stream));
        }
        foreach (var (file, relativePath) in settingsHostedChannelSources)
            sources.Add(file, XDocument.Parse(SourceTree.Read(relativePath)));
        return sources;
    }

    private static string[] SettingsHostedAccessKeys(
        Dictionary<string, XDocument> sources,
        Dictionary<string, string> localizedResources,
        List<string> errors)
    {
        var accessKeys = new List<string>();
        foreach (var (file, _) in settingsHostedChannelSources)
        {
            if (!sources.TryGetValue(file, out var section))
            {
                errors.Add($"{file}: missing Settings-hosted source");
                continue;
            }

            foreach (var element in section.Descendants())
            {
                var explicitAccessKey = element.Attribute("AccessKey");
                var automationId = (string?)element.Attribute("AutomationProperties.AutomationId");
                var resource = (string?)element.Attribute(xaml + "Uid") is { } uid
                    ? uid + ".AccessKey"
                    : null;

                if (explicitAccessKey is not null)
                {
                    if (explicitAccessKey.Value.StartsWith('{'))
                    {
                        var binding = settingsHostedAccessKeyBindings.SingleOrDefault(candidate =>
                            candidate.File == file && candidate.AutomationId == automationId);
                        if (binding == default || binding.Binding != explicitAccessKey.Value ||
                            !localizedResources.TryGetValue(binding.Resource, out var localizedKey) ||
                            string.IsNullOrWhiteSpace(localizedKey))
                        {
                            errors.Add($"{file}: {automationId ?? element.Name.LocalName}: localized access key binding");
                            continue;
                        }

                        accessKeys.Add(localizedKey);
                    }
                    else
                    {
                        accessKeys.Add(explicitAccessKey.Value);
                    }
                }
                else if (resource is not null && localizedResources.TryGetValue(resource, out var localizedKey))
                {
                    accessKeys.Add(localizedKey);
                }
            }
        }

        return accessKeys.ToArray();
    }

    private static XElement? Named(XDocument document, string name) =>
        document.Descendants().SingleOrDefault(element => (string?)element.Attribute(xaml + "Name") == name);

    private static void AssertSingleMethodHeader(string code, string methodName)
    {
        MatchCollection matches = Regex.Matches(
            code, $@"(?m)^    private void {Regex.Escape(methodName)}\(");
        string locations = matches.Count == 0
            ? "none"
            : string.Join(", ", matches.Cast<Match>().Select(
                match => code[..match.Index].Count(character => character == '\n') + 1));

        Assert.True(
            matches.Count == 1,
            $"Expected exactly one live '{methodName}' header; found {matches.Count} at line(s) {locations}.");
    }

    private static string NormalizeMethodBody(string body) =>
        string.Join('\n',
            body.ReplaceLineEndings("\n").Trim().Split('\n').Select(line => line.Trim()));

    private static void MoveBefore(XDocument document, string name, string beforeName)
    {
        var element = Named(document, name)!;
        var before = Named(document, beforeName)!;
        element.Remove();
        before.AddBeforeSelf(element);
    }
}
