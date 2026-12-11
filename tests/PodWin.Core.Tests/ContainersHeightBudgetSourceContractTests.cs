using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ContainersHeightBudgetSourceContractTests
{
    [Fact]
    public void ContainersLayoutHasFiniteInitialHeight()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml"));
        var ns = page.Root!.Name.Namespace;
        var xaml = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var layout = page.Descendants(ns + "Grid")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "ContainersLayout");

        Assert.Equal("0", (string?)layout.Attribute("Height"));
    }

    [Fact]
    public void CodeBehindUsesControlsHeightAndSubscribesToItsSizeChanged()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs");

        Assert.Contains("ContainersControlsViewport.ActualHeight", code, StringComparison.Ordinal);
        Assert.Contains("ContainersControlsViewport.SizeChanged +=", code, StringComparison.Ordinal);
    }

    [Fact]
    public void PageViewportHasAutomationName()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml"));
        var ns = page.Root!.Name.Namespace;
        var xaml = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var viewport = page.Descendants(ns + "ScrollViewer")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "ContainersPageViewport");

        Assert.Equal("ContainersPageViewport", (string?)viewport.Attribute(xaml + "Uid"));
        Assert.Equal("ContainersPageViewport",
            (string?)viewport.Attribute("AutomationProperties.AutomationId"));
    }
}
