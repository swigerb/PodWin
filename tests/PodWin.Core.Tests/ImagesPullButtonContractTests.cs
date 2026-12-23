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
    public void OnlyTheAvailableStateHasAPullTooltipBecauseTheBarExplainsTheRest()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImageRowText.cs");
        var start = source.IndexOf(
            "public static string? PullOpenTooltip(bool ownerRunning) =>",
            StringComparison.Ordinal);
        Assert.True(start >= 0, "PullOpenTooltip(bool ownerRunning) was not found.");
        var end = source.IndexOf(';', start);
        Assert.True(end >= 0, "PullOpenTooltip(bool ownerRunning) was unterminated.");
        var method = source.Substring(start, end - start + 1);

        Assert.Contains(
            "ownerRunning ? Strings.GetString(\"ImagesPullOpenAvailableTooltip\") : null",
            method,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Unavailable", method, StringComparison.Ordinal);

        // The one explanation is the bar above the inventory. It carries the same button as every other entry point.
        var page = XDocument.Load(
            System.IO.Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml"));
        var bar = Assert.Single(page.Descendants(ui + "InfoBar"),
            element => (string?)element.Attribute(xaml + "Name") == "ImagesSessionSwitchBar");
        Assert.Equal("{x:Bind SessionSwitch.BarMessage, Mode=OneWay}", (string?)bar.Attribute("Message"));
        var button = Assert.Single(bar.Descendants(ui + "Button"));
        Assert.Equal("{x:Bind SessionSwitch.ActionText, Mode=OneWay}", (string?)button.Attribute("Content"));
        Assert.Equal("{x:Bind SessionSwitch.ActionName, Mode=OneWay}",
            (string?)button.Attribute("AutomationProperties.Name"));
        Assert.Equal("ImagesSwitchToPodWinSession",
            (string?)button.Attribute("AutomationProperties.AutomationId"));
    }
}
