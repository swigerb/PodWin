using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App.DirectStartup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DirectStartupUiContractTests
{
    private static readonly string[] visibleAttributes = ["Text", "Content", "Header", "Title", "Message", "AutomationProperties.Name", "AccessKey"];

    [Fact]
    public void ChannelCompositionIncludesExactlyItsOwnStartupSectionAndAdapters()
    {
        var settings = Source("SettingsPage.xaml.cs");
        var services = Source("AppServices.cs");
        var direct = StoreStartupContractTests.ChannelView(settings, "PODWIN_DIRECT");
        Assert.Contains("StartupContent.Content ??= new DirectStartup.Views.StartupSection(pages.CreateStartupViewModel, pages.Strings)", direct);
        Assert.DoesNotContain("StoreStartup", direct);
        Assert.DoesNotContain("DirectStartup", StoreStartupContractTests.ChannelView(settings, "PODWIN_STORE"));
        Assert.DoesNotContain("DirectStartup", StoreStartupContractTests.ChannelView(services, "PODWIN_STORE"));
        var production = StoreStartupContractTests.ChannelView(services, "PODWIN_DIRECT");
        foreach (var type in new[] { "DirectStartupRegistration", "DirectStartupRegistrationFacade",
            "DirectStartupCommandLocator", "WindowsDirectStartupStore", "WindowsStartupApprovalReader" })
            Assert.Contains($"DirectStartup.{type}>()", production);
        var smoke = StoreStartupContractTests.ChannelView(services, "PODWIN_DIRECT", "PODWIN_UI_SMOKE");
        Assert.DoesNotContain("WindowsDirectStartupStore", smoke);
        Assert.DoesNotContain("DirectStartup.WindowsStartupApprovalReader", smoke);
        Assert.DoesNotContain("DirectStartupCommandLocator", smoke);
        Assert.Equal(3, Regex.Count(smoke, @"DirectStartup.NativeSmokeStartup>\(\)"));

        var project = XDocument.Parse(Source("PodWin.App.csproj"));
        var store = Assert.Single(project.Root!.Elements("ItemGroup"), group =>
            group.Elements("Compile").Any(item => (string?)item.Attribute("Remove") == @"DirectStartup\**\*.cs"));
        Assert.Equal("'$(PodWinChannel)' == 'Store'", (string?)store.Attribute("Condition"));
        Assert.Contains(store.Elements("Page"), item => (string?)item.Attribute("Remove") == @"DirectStartup\**\*.xaml");
    }

    [Fact]
    public void DirectSettingsReusesTheUpdaterSectionAcrossVisits()
    {
        var direct = StoreStartupContractTests.ChannelView(Source("SettingsPage.xaml.cs"), "PODWIN_DIRECT");

        Assert.Contains(
            "DistributionContent.Content ??= new DirectUpdates.UpdatesSection(pages.Updates)",
            direct);
    }

    [Fact]
    public void SectionUsesLocalizedKeyboardActionsAndLiveStatusWithoutLiteralColors()
    {
        var root = XDocument.Parse(Source(@"DirectStartup\Views\StartupSection.xaml")).Root!;
        foreach (var attribute in root.DescendantsAndSelf().Attributes())
        {
            if (visibleAttributes.Contains(attribute.Name.LocalName))
                Assert.StartsWith("{x:Bind ViewModel.", attribute.Value);
            Assert.False(attribute.Value.StartsWith('#'), attribute.ToString());
        }
        Assert.DoesNotContain(root.Descendants(), element => element.Name.LocalName == "Button");
        var toggle = Assert.Single(root.Descendants(), element => element.Name.LocalName == "ToggleSwitch");
        Assert.Equal("StartupToggle", (string?)toggle.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")));
        Assert.Equal("DirectStartupToggle", (string?)toggle.Attribute("AutomationProperties.AutomationId"));
        // The card header labels the switch, so its accessible name repeats that header instead of a second label.
        Assert.Null(toggle.Attribute("Header"));
        Assert.Equal("{x:Bind ViewModel.Heading}", (string?)toggle.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind ViewModel.ToggleAccessKey}", (string?)toggle.Attribute("AccessKey"));
        // x:Bind defaults to OneTime, so without OneWay the switch would never follow Windows or a declined consent.
        Assert.Equal("{x:Bind ViewModel.IsOn, Mode=OneWay}", (string?)toggle.Attribute("IsOn"));
        Assert.Equal("{x:Bind ViewModel.CanToggle, Mode=OneWay}", (string?)toggle.Attribute("IsEnabled"));
        Assert.Equal("OnToggled", (string?)toggle.Attribute("Toggled"));
        var status = Assert.Single(root.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "DirectStartupStatus");
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.HasStatus, Mode=OneWay}", (string?)status.Attribute("Visibility"));
        Assert.Equal("Polite", (string?)status.Attribute("AutomationProperties.LiveSetting"));
        var notice = Assert.Single(root.Descendants(), element => element.Name.LocalName == "InfoBar");
        Assert.Equal("{x:Bind ViewModel.HasNotice, Mode=OneWay}", (string?)notice.Attribute("IsOpen"));
        Assert.Equal("{x:Bind ViewModel.Notice, Mode=OneWay}", (string?)notice.Attribute("Message"));
        Assert.Equal("Warning", (string?)notice.Attribute("Severity"));
        Assert.Equal("Polite", (string?)notice.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal(3, root.Descendants().Attributes("AutomationProperties.AutomationId").Select(a => a.Value).Distinct().Count());
    }

    [Fact]
    public void SettingsVisitOnlyReadsStartupAndDialogDefaultsToNoConsent()
    {
        var view = Source(@"DirectStartup\Views\StartupSection.xaml.cs");
        Assert.Contains("ViewModel = createViewModel(new StartupConfirmation(this, strings));", view);
        Assert.DoesNotContain("Application.Current", view);
        Assert.DoesNotContain("GetRequiredService", view);
        var window = StoreStartupContractTests.ChannelView(Source("MainWindow.xaml.cs"), "PODWIN_DIRECT");
        Assert.Contains("DirectStartup.DirectStartupRegistrationFacade startupRegistration", window);
        Assert.Contains("CreateStartupViewModel = confirmation => new(strings, startupRegistration, startupCommands, confirmation)", window);
        Assert.Contains("Loaded += OnLoaded;", view);
        Assert.Contains("Unloaded += OnUnloaded;", view);
        Assert.Contains("await ViewModel.RefreshAsync(CancellationToken.None)", view);
        Assert.Contains("=> ViewModel.Cancel()", view);
        StoreStartupContractTests.AssertToggleRequestsOnlyUnreportedPositions(view);
        Assert.Contains("DistributionConsentText.DirectStartup(strings, command)", view);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(", view);
        Assert.DoesNotContain("ContentDialogPresenter.ShowAsync(", view);
        Assert.DoesNotContain("dialog.ShowAsync()", view);
        Assert.DoesNotContain("DefaultButton", view);
        Assert.DoesNotContain("Wslc", view);
        Assert.DoesNotContain("registration.Enable", view);
        Assert.DoesNotContain("registration.Disable", view);
        var storeWindow = StoreStartupContractTests.ChannelView(Source("MainWindow.xaml.cs"), "PODWIN_STORE");
        Assert.DoesNotContain("DistributionConsentText.Direct", storeWindow);
    }

    [Fact]
    public void EveryStatusAndFailureHasLocalizedTextAndNoUnusedDirectResources()
    {
        var code = Source(@"DirectStartup\StartupViewModel.cs") + Source(@"DirectStartup\Views\StartupSection.xaml.cs");
        var dialogKeys = new List<string>();
        _ = DistributionConsentText.DirectStartup(new ResourceStrings(key =>
        {
            dialogKeys.Add(key);
            return key;
        }), "command");
        var used = Regex.Matches(code, """GetString\("(?<key>\w+)"\)""")
            .Select(match => match.Groups["key"].Value)
            .Concat(dialogKeys)
            .Concat(Enum.GetNames<DirectStartupStatus>().Select(name => $"DirectStartupStatus{name}"))
            .Concat(Enum.GetValues<DirectStartupFailure>().Where(failure => failure != DirectStartupFailure.None)
                .Select(failure => $"DirectStartupFailure{failure}"))
            .Concat(["DirectStartupLoading", "DirectStartupUnknown"]).Distinct().ToArray();
        foreach (var key in used)
            Assert.False(string.IsNullOrWhiteSpace(LocalizationTests.English.GetString(key)), key);
        var defined = XDocument.Parse(Source(@"Strings\en-US\Resources.resw")).Root!.Elements("data")
            .Select(element => (string)element.Attribute("name")!)
            .Where(name => name.StartsWith("DirectStartup", StringComparison.Ordinal));
        Assert.Equal(defined.Order(), used.Where(key => key.StartsWith("DirectStartup", StringComparison.Ordinal)).Distinct().Order());
        Assert.DoesNotContain("{0}", LocalizationTests.English.GetString("DirectStartupConsentMessage"));
    }

    private static string Source(string relative)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var app = Path.Combine(directory.FullName, "src", "PodWin.App");
            if (File.Exists(Path.Combine(app, "PodWin.App.csproj")))
                return File.ReadAllText(Path.Combine(app, relative));
        }
        throw new DirectoryNotFoundException("Could not locate PodWin.App for the Direct startup source contract.");
    }
}
