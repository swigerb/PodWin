using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ResourcePageToolbarContractTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XDocument resources = XDocument.Load(
        Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"));

    [Theory]
    [InlineData("Containers", "ContainerFilter", "ContainerOnlyRunning", "ContainerSort", "ContainerRefresh")]
    public void ResourceToolbarFollowsTheSharedFilterSortRefreshAndAvailabilityContract(
        string page, string filterUid, string toggleUid, string sortUid, string refreshUid)
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", page + "Page.xaml"));
        var filter = ElementWithUid(document, filterUid);
        Assert.Equal("AutoSuggestBox", filter.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.SearchText, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)filter.Attribute("Text"));
        Assert.Null(filter.Attribute("ItemsSource"));
        Assert.Equal("{x:Bind ViewModel.IsCountVisible, Mode=OneWay}", (string?)filter.Attribute("IsEnabled"));
        Assert.Equal("Find", (string?)filter.Descendants(presentation + "SymbolIcon")
            .Single().Attribute("Symbol"));
        Assert.True(Resource(filterUid + ".PlaceholderText").Length <= 24);
        Assert.Equal(Resource(filterUid + ".AutomationProperties.HelpText"),
            Resource(filterUid + ".ToolTipService.ToolTip"));

        var toggle = ElementWithUid(document, toggleUid);
        Assert.Equal("CheckBox", toggle.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.IsCountVisible, Mode=OneWay}", (string?)toggle.Attribute("IsEnabled"));

        var sort = ElementWithUid(document, sortUid);
        Assert.Equal("ComboBox", sort.Name.LocalName);
        Assert.Null(sort.Attribute("MinWidth"));
        Assert.Equal("{x:Bind ViewModel.IsCountVisible, Mode=OneWay}", (string?)sort.Attribute("IsEnabled"));
        foreach (var item in sort.Descendants(presentation + "ComboBoxItem"))
            Assert.StartsWith("Sort: ", Resource((string)item.Attribute(xaml + "Uid")! + ".Content"));

        var refresh = ElementWithUid(document, refreshUid);
        Assert.Equal("Button", refresh.Name.LocalName);
        Assert.Equal("R", Resource(refreshUid + ".AccessKey"));
        Assert.Equal("Refresh", Resource(refreshUid + ".Content"));
        Assert.StartsWith(Resource(refreshUid + ".Content"), Resource(refreshUid + ".AutomationProperties.Name"));
        Assert.Equal("{x:Bind ViewModel.CanRefresh, Mode=OneWay}", (string?)refresh.Attribute("IsEnabled"));
        Assert.Equal("Refresh_Click", (string?)refresh.Attribute("Click"));
        Assert.DoesNotContain(document.Descendants(), element => (string?)element.Attribute(xaml + "Name") == "LogsButton");

        var caption = document.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainersInventoryCount");
        Assert.Equal("TextBlock", caption.Name.LocalName);
        // The page raises the event for this count itself when filtering changes it, and a screen reader treats only an
        // element that sets a live setting as a live region. A TextBlock raises nothing by itself, so this is no live line.
        Assert.Equal("Polite", (string?)caption.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void VolumesFollowTheResourceToolbarContract()
    {
        var page = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "VolumesPage.xaml"));
        var strings = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!);

        var filter = Assert.Single(page.Descendants(presentation + "AutoSuggestBox"));
        Assert.Equal("{StaticResource PodWinCommandLayoutStyle}",
            (string?)filter.Parent?.Attribute("Style"));
        Assert.Equal("VolumesSearch", (string?)filter.Attribute(xaml + "Name"));
        Assert.Equal("{x:Bind ViewModel.HasInventory, Mode=OneWay}",
            (string?)filter.Attribute("IsEnabled"));
        Assert.Equal("Find", (string?)filter.Descendants(presentation + "SymbolIcon").Single()
            .Attribute("Symbol"));
        Assert.Equal("{x:Bind ViewModel.SearchText, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)filter.Attribute("Text"));
        Assert.Equal("Filter volumes…", strings["VolumesSearch.PlaceholderText"]);
        Assert.Equal("Matches name, driver, scope, mountpoint, or size",
            strings["VolumesSearch.ToolTipService.ToolTip"]);
        Assert.Equal(strings["VolumesSearch.ToolTipService.ToolTip"],
            strings["VolumesSearch.AutomationProperties.HelpText"]);
        Assert.Equal("Filter volumes", strings["VolumesSearch.AutomationProperties.Name"]);

        var sort = Assert.Single(page.Descendants(presentation + "ComboBox"));
        Assert.Null(sort.Attribute("MinWidth"));
        Assert.Equal("{x:Bind ViewModel.HasInventory, Mode=OneWay}",
            (string?)sort.Attribute("IsEnabled"));
        Assert.Equal("Sort: Name (A-Z)", strings["VolumesSort.PlaceholderText"]);
        Assert.Equal(strings["VolumesSortNameAscending.Content"],
            strings["VolumesSort.PlaceholderText"]);
        Assert.Equal("Sort volumes", strings["VolumesSort.AutomationProperties.Name"]);
        var sortUids = sort.Descendants(presentation + "ComboBoxItem")
            .Select(element => (string?)element.Attribute(xaml + "Uid"))
            .ToArray();
        Assert.All(sortUids, uid => Assert.StartsWith(
            "Sort: ", strings[uid + ".Content"], StringComparison.Ordinal));

        var refresh = page.Descendants(presentation + "Button").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "RefreshButton");
        Assert.Equal("VolumesRefresh", (string?)refresh.Attribute(xaml + "Uid"));
        Assert.Equal("Refresh", strings["VolumesRefresh.Content"]);
        Assert.Equal("Refresh volumes", strings["VolumesRefresh.AutomationProperties.Name"]);
        Assert.Equal("R", strings["VolumesRefresh.AccessKey"]);
        Assert.Equal("Refresh_Click", (string?)refresh.Attribute("Click"));
        Assert.Equal("{x:Bind ViewModel.CanRefresh, Mode=OneWay}",
            (string?)refresh.Attribute("IsEnabled"));
        Assert.Equal("VolumesRefreshButton",
            (string?)refresh.Attribute("AutomationProperties.AutomationId"));
    }

    private static XElement ElementWithUid(XDocument document, string uid) =>
        document.Descendants().Single(element => (string?)element.Attribute(xaml + "Uid") == uid);

    private static string Resource(string key) =>
        Assert.IsType<string>((string?)Assert.Single(
            resources.Root!.Elements("data"), data => (string?)data.Attribute("name") == key).Element("value"));

    [Theory]
    [InlineData("Networks", "NetworksSearch", "NetworksSort", "NetworksRead", true)]
    public void ResourceToolbarKeepsTheSharedFilterSortAndAvailabilityContract(
        string pageName, string searchName, string sortName, string commandName, bool refreshExempt)
    {
        var page = Load(pageName);
        var toolbar = Named(page, "NetworksToolbar");
        Assert.Equal("{StaticResource PodWinCommandLayoutStyle}", (string?)toolbar.Attribute("Style"));
        Assert.Equal("*", (string?)toolbar.Element(ui + "Grid.ColumnDefinitions")!
            .Elements().First().Attribute("Width"));

        var search = Named(page, searchName);
        Assert.Equal(ui + "AutoSuggestBox", search.Name);
        Assert.Equal("{x:Bind ViewModel.HasInventory, Mode=OneWay}",
            (string?)search.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.SearchText, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)search.Attribute("Text"));
        Assert.Equal("Find", (string?)search.Element(ui + "AutoSuggestBox.QueryIcon")!
            .Element(ui + "SymbolIcon")!.Attribute("Symbol"));
        Assert.Null(search.Attribute("ItemsSource"));

        var resources = Resources();
        var searchUid = (string?)search.Attribute(xaml + "Uid")!;
        Assert.EndsWith("…", resources[searchUid + ".PlaceholderText"], StringComparison.Ordinal);
        Assert.True(resources[searchUid + ".PlaceholderText"].Length <= 24);
        Assert.Equal(resources[searchUid + ".AutomationProperties.HelpText"],
            resources[searchUid + ".ToolTipService.ToolTip"]);

        var sort = Named(page, sortName);
        Assert.Equal(ui + "ComboBox", sort.Name);
        Assert.Equal("{x:Bind ViewModel.HasInventory, Mode=OneWay}",
            (string?)sort.Attribute("IsEnabled"));
        Assert.Null(sort.Attribute("MinWidth"));
        var sortItems = sort.Elements(ui + "ComboBoxItem").ToArray();
        Assert.NotEmpty(sortItems);
        var sortValues = sortItems.Select(item =>
            resources[(string)item.Attribute(xaml + "Uid")! + ".Content"]).ToArray();
        Assert.All(sortValues, value => Assert.StartsWith("Sort: ", value, StringComparison.Ordinal));
        Assert.Equal(sortValues[0], resources[(string)sort.Attribute(xaml + "Uid")! + ".PlaceholderText"]);

        var command = Named(page, commandName);
        Assert.Equal("{x:Bind ViewModel.CanRead, Mode=OneWay}", (string?)command.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.IsReadVisible, Mode=OneWay}", (string?)command.Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.ReadActionText, Mode=OneWay}",
            (string?)command.Attribute("Content"));
        Assert.Equal("{x:Bind ViewModel.ReadActionName, Mode=OneWay}",
            (string?)command.Attribute("AutomationProperties.Name"));
        Assert.Null(command.Attribute(xaml + "Uid"));
        Assert.Equal("{x:Bind ViewModel.ReadActionAccessKey}",
            (string?)command.Attribute("AccessKey"));
        Assert.Equal("R", resources["NetworksReadActionAccessKey"]);
        Assert.Equal("Refresh", resources["NetworksRefreshActionText"]);
        Assert.Equal("Refresh networks of the PodWin session",
            resources["NetworksRefreshActionName"]);
        Assert.True(refreshExempt);
        Assert.DoesNotContain(toolbar.Descendants(ui + "Button"), element =>
            (string?)element.Attribute(xaml + "Name") == "RefreshButton");

        var narrow = page.Descendants(ui + "VisualState").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "NarrowNetworks");
        var setters = narrow.Descendants(ui + "Setter")
            .ToDictionary(element => (string)element.Attribute("Target")!,
                element => (string)element.Attribute("Value")!);
        Assert.Equal("3", setters["NetworksSearch.(Grid.ColumnSpan)"]);
        Assert.Equal("1", setters["NetworksSort.(Grid.Row)"]);
        Assert.Equal("1", setters["NetworksRead.(Grid.Row)"]);
    }

    private static Dictionary<string, string> Resources() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!,
                element => element.Element("value")!.Value);

    private static XDocument Load(string pageName)
    {
        using var stream = typeof(ResourcePageToolbarContractTests).Assembly
            .GetManifestResourceStream($"PodWin.UiSource.{pageName}Page.xaml")
            ?? throw new InvalidOperationException($"Missing embedded source: {pageName}Page.xaml");
        return XDocument.Load(stream);
    }

    private static XElement Named(XDocument page, string name) =>
        page.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == name);
    [Fact]
    public void ImagesPageFollowsTheSharedResourceToolbarContract()
    {
        var page = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml"));
        var resources = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element =>
                (string)element.Element("value")!);

        var filter = page.Descendants(presentation + "AutoSuggestBox").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "ImagesSearch");
        Assert.Equal("Find", (string?)filter.Element(presentation + "AutoSuggestBox.QueryIcon")!
            .Element(presentation + "SymbolIcon")!.Attribute("Symbol"));
        Assert.Equal("Filter images…", resources["ImagesSearch.PlaceholderText"]);
        Assert.Equal("Filter images", resources["ImagesSearch.AutomationProperties.Name"]);
        Assert.Equal("Matches repository, tag, or ID",
            resources["ImagesSearch.AutomationProperties.HelpText"]);
        Assert.Equal(resources["ImagesSearch.AutomationProperties.HelpText"],
            resources["ImagesSearch.ToolTipService.ToolTip"]);
        Assert.Contains("UpdateSourceTrigger=PropertyChanged", (string?)filter.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.IsCountVisible, Mode=OneWay}",
            (string?)filter.Attribute("IsEnabled"));

        var sort = page.Descendants(presentation + "ComboBox").Single(element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagesSort");
        Assert.Null(sort.Attribute("MinWidth"));
        Assert.Equal("{x:Bind ViewModel.IsCountVisible, Mode=OneWay}",
            (string?)sort.Attribute("IsEnabled"));
        var itemUids = sort.Elements(presentation + "ComboBoxItem")
            .Select(element => (string?)element.Attribute(xaml + "Uid")!)
            .ToArray();
        Assert.All(itemUids, uid => Assert.StartsWith("Sort: ", resources[uid + ".Content"]));
        Assert.Equal(resources[itemUids[0] + ".Content"], resources["ImagesSort.PlaceholderText"]);

        var dangling = page.Descendants(presentation + "CheckBox").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesDangling");
        Assert.Equal("{x:Bind ViewModel.IsCountVisible, Mode=OneWay}",
            (string?)dangling.Attribute("IsEnabled"));

        var refresh = page.Descendants(presentation + "Button").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "RefreshButton");
        Assert.Equal("ImagesRefreshButton", (string?)refresh.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Refresh_Click", (string?)refresh.Attribute("Click"));
        Assert.Equal("R", (string?)refresh.Attribute("AccessKey"));
        Assert.Equal("Refresh", resources["ImagesRefresh.Content"]);
        Assert.StartsWith(resources["ImagesRefresh.Content"],
            resources["ImagesRefresh.AutomationProperties.Name"]);
        Assert.Contains("RefreshFocusReturn.Attach(RefreshButton);",
            SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs"), StringComparison.Ordinal);
    }
}
