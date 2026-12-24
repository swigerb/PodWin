using System.Globalization;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class KeyboardReachableDetailsSourceContractTests
{
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void InfoFlyoutsUseTheSharedKeyboardAccessiblePresenter()
    {
        var resources = Load(@"src\PodWin.App\Styles\DesignResources.xaml");
        var style = resources.Descendants(ui + "Style").Single(element =>
            (string?)element.Attribute(xaml + "Key") == "PodWinInfoFlyoutPresenterStyle");
        var setters = style.Descendants(ui + "Setter").ToDictionary(
            element => (string?)element.Attribute("Property") ?? "",
            element => (string?)element.Attribute("Value") ?? "");

        Assert.Equal("FlyoutPresenter", (string?)style.Attribute("TargetType"));
        Assert.Equal("{StaticResource DefaultFlyoutPresenterStyle}", (string?)style.Attribute("BasedOn"));
        Assert.Equal("True", setters["IsTabStop"]);
        Assert.Equal("Cycle", setters["TabNavigation"]);
        Assert.Equal("400", setters["MaxWidth"]);
        // Horizontal scrolling measures the content at infinite width, so the flyout text would clip instead of wrapping.
        Assert.Equal("Disabled", setters["ScrollViewer.HorizontalScrollMode"]);
        Assert.Equal("Disabled", setters["ScrollViewer.HorizontalScrollBarVisibility"]);
        Assert.Equal("PodWinInfoFlyout", setters["AutomationProperties.AutomationId"]);
    }

    [Fact]
    public void NetworkEndpointsUseAKeyboardDisclosureWithoutTooltipOnlyData()
    {
        var page = Load(@"src\PodWin.App\NetworksPage.xaml");
        var template = page.Descendants(ui + "DataTemplate").Single(element =>
            (string?)element.Attribute(xaml + "DataType") == "presentation:NetworkListItem");
        var opener = Assert.Single(template.Descendants(ui + "DropDownButton"));
        var flyout = opener.Element(ui + "DropDownButton.Flyout")!.Element(ui + "Flyout");

        Assert.Equal("{x:Bind EndpointsBadge}", (string?)opener.Attribute("Content"));
        Assert.Equal("{x:Bind EndpointsAccessibleName}", (string?)opener.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind EndpointsAutomationId}", (string?)opener.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{StaticResource PodWinInfoFlyoutPresenterStyle}",
            (string?)flyout!.Attribute("FlyoutPresenterStyle"));
        Assert.Contains(flyout.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind EndpointsTitle}" &&
            (string?)element.Attribute("Style") == "{ThemeResource BodyStrongTextBlockStyle}");
        var repeater = Assert.Single(flyout.Descendants(ui + "ItemsRepeater"));
        Assert.Equal("{x:Bind Endpoints}", (string?)repeater.Attribute("ItemsSource"));
        Assert.Equal("{x:Bind HasEndpoints}", (string?)repeater.Attribute("Visibility"));
        Assert.Equal("Local", (string?)repeater.Attribute("TabFocusNavigation"));
        var endpointTemplate = Assert.Single(repeater.Descendants(ui + "DataTemplate"));
        Assert.Equal("presentation:NetworkEndpointListItem",
            (string?)endpointTemplate.Attribute(xaml + "DataType"));
        var endpointId = endpointTemplate.Descendants(ui + "TextBlock").Single(element =>
            (string?)element.Attribute("Text") == "{x:Bind ShortId}");
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)endpointId.Attribute("FontFamily"));
        Assert.Equal("{x:Bind Id}", (string?)endpointId.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind FullIdAccessibleName}",
            (string?)endpointId.Attribute("AutomationProperties.Name"));
        var copy = Assert.Single(endpointTemplate.Descendants(ui + "Button"),
            element => (string?)element.Attribute(xaml + "Uid") == "NetworksEndpointCopyId");
        Assert.Equal("NetworksEndpointCopyId", (string?)copy.Attribute(xaml + "Uid"));
        Assert.Equal("{x:Bind CopyAutomationId}",
            (string?)copy.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("CopyEndpointId_Click", (string?)copy.Attribute("Click"));
        var view = Assert.Single(endpointTemplate.Descendants(ui + "HyperlinkButton"));
        Assert.Equal("NetworksEndpointViewContainer", (string?)view.Attribute(xaml + "Uid"));
        Assert.Equal("{x:Bind CanViewContainer}", (string?)view.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewContainerToolTip}",
            (string?)view.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind ViewContainerAutomationId}",
            (string?)view.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("ViewEndpointInContainers_Click", (string?)view.Attribute("Click"));
        Assert.Contains(flyout.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind EndpointsNone}" &&
            (string?)element.Attribute("Visibility") == "{x:Bind HasNoEndpoints}");
        Assert.Contains(flyout.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind EndpointsHelp}" &&
            (string?)element.Attribute("Style") == "{StaticResource PodWinCaptionStyle}");
        Assert.DoesNotContain(template.Descendants().Attributes(), attribute =>
            attribute.Name.LocalName is "ToolTipService.ToolTip" or "HelpText" or
                "AutomationProperties.HelpText" &&
            attribute.Value.Contains("Endpoints", StringComparison.Ordinal));
    }

    [Fact]
    public void ImagesUsageInfoDirectlyFollowsDanglingAndExposesTheNote()
    {
        var page = Load(@"src\PodWin.App\ImagesPage.xaml");
        var dangling = page.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesDangling");
        var toolbar = dangling.Parent!;
        var controls = toolbar.Elements().Where(element => element.Attribute("AutomationProperties.AutomationId") is not null)
            .ToArray();
        var info = controls[Array.IndexOf(controls, dangling) + 1];
        var resources = LocalizationResources();

        Assert.Equal("Button", info.Name.LocalName);
        Assert.Equal("ImagesUsageInfo", (string?)info.Attribute(xaml + "Uid"));
        Assert.Equal("ImagesUsageInfo", (string?)info.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{ThemeResource SubtleButtonStyle}", (string?)info.Attribute("Style"));
        Assert.Equal("32", (string?)info.Attribute("MinWidth"));
        Assert.Equal("32", (string?)info.Attribute("MinHeight"));
        Assert.Equal("About image usage counts",
            resources["ImagesUsageInfo.AutomationProperties.Name"]);
        Assert.Equal(resources["ImagesUsageInfo.AutomationProperties.Name"],
            resources["ImagesUsageInfo.ToolTipService.ToolTip"]);
        var icon = Assert.Single(info.Descendants(ui + "FontIcon"));
        Assert.Equal("\uE946", (string?)icon.Attribute("Glyph"));
        Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));
        var flyout = info.Element(ui + "Button.Flyout")!.Element(ui + "Flyout");
        Assert.Equal("{StaticResource PodWinInfoFlyoutPresenterStyle}",
            (string?)flyout!.Attribute("FlyoutPresenterStyle"));
        Assert.Contains(flyout.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute("Text") == "{x:Bind ViewModel.UsageNote}");
        var usageHeader = page.Descendants(ui + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagesColumnUsage");
        Assert.Null(usageHeader.Attribute("AutomationProperties.HelpText"));
    }

    [Fact]
    public void SandboxDeadlineAndContainerCopyAreVisibleAndKeyboardReachable()
    {
        var page = Load(@"src\PodWin.App\AgentSandboxesPage.xaml");
        var template = page.Descendants(ui + "DataTemplate").Single(element =>
            (string?)element.Attribute(xaml + "DataType") == "presentation:AgentSandboxItemViewModel");
        var containerId = template.Descendants(ui + "TextBlock").Single(element =>
            (string?)element.Attribute("Text") == "{x:Bind ContainerShortId}");
        var copy = Assert.Single(template.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
            "{x:Bind presentation:AgentSandboxItemViewModel.CopyContainerIdAutomationId(Id)}");
        var pair = containerId.Parent!;
        var siblings = pair.Elements().ToArray();

        // Adjacent in the layout, not just in the file: one parent, immediately after the ID, in the next column of a
        // left-aligned grid. A stretched grid with the ID in its star column would push the button to the far end.
        Assert.Same(pair, copy.Parent);
        Assert.Same(copy, siblings[Array.IndexOf(siblings, containerId) + 1]);
        Assert.Equal("Grid", pair.Name.LocalName);
        Assert.Equal("Left", (string?)pair.Attribute("HorizontalAlignment"));
        Assert.Equal(Column(containerId) + 1, Column(copy));
        Assert.Equal("*", Columns(pair)[Column(containerId)]);
        Assert.Equal("Auto", Columns(pair)[Column(copy)]);
        // The pair sits in a star column and the ID trims, so the ID shortens before the button can clip.
        Assert.Equal("*", Columns(pair.Parent!)[Column(pair)]);
        Assert.Equal("CharacterEllipsis", (string?)containerId.Attribute("TextTrimming"));
        Assert.Equal("{x:Bind CopyContainerIdName}", (string?)copy.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind CopyContainerIdName}", (string?)copy.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind HasContainerId}", (string?)copy.Attribute("Visibility"));
        Assert.Equal("{ThemeResource SubtleButtonStyle}", (string?)copy.Attribute("Style"));
        var icon = Assert.Single(copy.Descendants(ui + "FontIcon"));
        Assert.Equal("\uE8C8", (string?)icon.Attribute("Glyph"));
        Assert.Equal("14", (string?)icon.Attribute("FontSize"));
        Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));

        var ttlLabels = template.Descendants(ui + "TextBlock").Where(element =>
            (string?)element.Attribute("Text") == "{x:Bind TtlText, Mode=OneWay}").ToArray();
        Assert.Equal(2, ttlLabels.Length);
        Assert.All(ttlLabels, ttl =>
        {
            Assert.Null(ttl.Attribute("ToolTipService.ToolTip"));
            Assert.Null(ttl.Attribute("AutomationProperties.FullDescription"));
            Assert.DoesNotContain(ttl.Ancestors().TakeWhile(element => element != template)
                .DescendantsAndSelf().Attributes(), attribute =>
                attribute.Name.LocalName is "ToolTipService.ToolTip" or "AutomationProperties.FullDescription" &&
                attribute.Value.Contains("Deadline", StringComparison.Ordinal));
        });
    }

    private static XDocument Load(string relativePath) =>
        XDocument.Parse(SourceTree.Read(relativePath));

    private static int Column(XElement element) =>
        int.Parse((string?)element.Attribute("Grid.Column") ?? "0", CultureInfo.InvariantCulture);

    private static string[] Columns(XElement grid) =>
        ((string?)grid.Attribute("ColumnDefinitions") ?? "").Split(',', StringSplitOptions.TrimEntries);

    private static Dictionary<string, string> LocalizationResources() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!);
}
