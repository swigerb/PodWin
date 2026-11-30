using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class MinimumWindowContractTests
{
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void MinimumSizeIs900By640AndScaledWithCeiling()
    {
        var text = Shell("MainWindow.xaml.cs");
        Assert.Contains("private const int minimumWidth = 900;", text);
        Assert.Contains("private const int minimumHeight = 640;", text);
        Assert.Contains("presenter.PreferredMinimumWidth = (int)Math.Ceiling(minimumWidth * scale);", text);
        Assert.Contains("presenter.PreferredMinimumHeight = (int)Math.Ceiling(minimumHeight * scale);", text);
        Assert.Contains("Root.XamlRoot.RasterizationScale", text);
        Assert.Contains("AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800))", text);
    }

    [Fact]
    public void SessionFlyoutIsABoundedVerticallyScrollingPanel()
    {
        var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml"));
        var flyoutRoot = shell.Descendants(ui + "Grid")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "SessionFlyout");
        var scroller = flyoutRoot.Ancestors(ui + "ScrollViewer").Single();
        Assert.Equal("560", (string?)scroller.Attribute("MaxHeight"));
        Assert.Equal("Auto", (string?)scroller.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)scroller.Attribute("HorizontalScrollBarVisibility"));
    }

    [Fact]
    public void InventoryViewportIdsAreExact()
    {
        Assert.Equal(["ContainerInventory"], InventoryIds(Ui("ContainersPage.xaml")));
        Assert.Equal(["ImageInventory"], InventoryIds(Ui("ImagesPage.xaml")));
    }

    [Fact]
    public void ComposeIdsAreExact() =>
        Assert.Equal(["ComposeEmptyState"], AutomationIds(Ui("ComposePage.xaml")));

    [Fact]
    public void MinimumSizeSubscriptionIsDetachedOnClose()
    {
        var text = Shell("MainWindow.xaml.cs");
        Assert.DoesNotContain("XamlRoot.Changed += (_, _)", text);
        Assert.Contains("minimumSizeRoot.Changed += XamlRoot_Changed;", text);
        var closed = text[text.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal)..];
        closed = closed[..closed.IndexOf("\n        };", StringComparison.Ordinal)];
        Assert.Contains("minimumSizeRoot.Changed -= XamlRoot_Changed;", closed);
    }
    private static string[] InventoryIds(XDocument page) =>
        AutomationIds(page).Where(id => id.EndsWith("Inventory", StringComparison.Ordinal)).ToArray();

    private static string[] AutomationIds(XDocument page) => page.Descendants()
        .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
        .OfType<string>()
        .ToArray();

    private static string Shell(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", file));

    private static XDocument Ui(string file) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", file));
}