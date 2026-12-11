using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ImagesPullButtonContractTests
{
    private static readonly XNamespace ui =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml =
        "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void PullOpenBindingKeepsExternalSessionEnabledAndPinsUnavailableTooltip()
    {
        var page = XDocument.Load(
            System.IO.Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml"));
        var button = Assert.Single(page.Descendants(ui + "Button"),
            element => (string?)element.Attribute(xaml + "Name") == "ImagesPullOpenButton");

        Assert.Equal(
            "{StaticResource ImagesPullOpenDefaultStyle}",
            (string?)button.Attribute("Style"));
        Assert.Equal(
            "{x:Bind local:ImageRowText.PullOpenTooltip(ViewModel.Pull.IsOwnerRunning), Mode=OneWay}",
            (string?)button.Attribute("ToolTipService.ToolTip"));

        var isEnabled = (string?)button.Attribute("IsEnabled");
        Assert.Equal(
            "{x:Bind local:ImagesPage.Both(ViewModel.CanRefresh, ViewModel.Pull.IsIdle), Mode=OneWay}",
            isEnabled);
        Assert.DoesNotContain("IsOwnerRunning", isEnabled ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public void PullOpenTooltipMapsDisabledOwnerToUnavailableTooltip()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImageRowText.cs");
        var start = source.IndexOf(
            "public static string PullOpenTooltip(bool ownerRunning) =>",
            StringComparison.Ordinal);
        Assert.True(start >= 0, "PullOpenTooltip(bool ownerRunning) was not found.");
        var end = source.IndexOf(';', start);
        Assert.True(end >= 0, "PullOpenTooltip(bool ownerRunning) was unterminated.");
        var method = source.Substring(start, end - start + 1);

        Assert.Contains(
            "ownerRunning ? \"ImagesPullOpenAvailableTooltip\" : \"ImagesPullOpenUnavailableTooltip\"",
            method,
            StringComparison.Ordinal);
    }
}
