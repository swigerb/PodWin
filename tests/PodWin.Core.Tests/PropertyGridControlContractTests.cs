using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class PropertyGridControlContractTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void ControlUsesAccessibleTokenizedRowsAndKeepsCopyInTheHost()
    {
        var control = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Controls", "PropertyGridControl.xaml"));
        var repeater = Assert.Single(control.Descendants(presentation + "ItemsRepeater"));
        Assert.NotNull(repeater.Element(presentation + "ItemsRepeater.Layout"));
        Assert.Equal("{StaticResource PodWinSpaceSmall}",
            (string?)repeater.Descendants(presentation + "StackLayout").Single()
                .Attribute("Spacing"));

        var label = control.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "PropertyLabel");
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)label.Attribute("Style"));
        Assert.Equal("Wrap", (string?)label.Attribute("TextWrapping"));
        Assert.Equal("164", (string?)control.Descendants(presentation + "ColumnDefinition")
            .First().Attribute("Width"));

        var value = control.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "PropertyValue");
        Assert.Equal("True", (string?)value.Attribute("IsTextSelectionEnabled"));
        Assert.Equal("Wrap", (string?)value.Attribute("TextWrapping"));
        var copy = control.Descendants(presentation + "Button").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "PropertyCopy");
        Assert.Equal("{x:Bind CopyName}", (string?)copy.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind CopyName}", (string?)copy.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{ThemeResource SubtleButtonStyle}", (string?)copy.Attribute("Style"));

        var code = SourceTree.Read(@"src\PodWin.App\Controls\PropertyGridControl.xaml.cs");
        Assert.Contains("IReadOnlyList<PropertyRow>", code);
        Assert.Contains("AutomationProperties.SetLabeledBy(value, label)", code);
        Assert.Contains("ToolTipService.SetToolTip(value, row.ValueTooltip)", code);
        Assert.Contains("CopyAutomationIdPrefix + row.Key", code);
        Assert.Contains("CopyRequested?.Invoke(this, row)", code);
        Assert.DoesNotContain("Clipboard", code, StringComparison.Ordinal);
        Assert.Contains("public const int LongValueThreshold = 120", code);

        var expander = control.Descendants(presentation + "Expander").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "LongPropertyValueExpander");
        Assert.Equal("False", (string?)expander.Attribute("IsExpanded"));
        Assert.Equal("Collapsed", (string?)expander.Attribute("Visibility"));
        var longValue = control.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "LongPropertyValue");
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)control.Descendants(presentation + "Style").Single(element =>
                (string?)element.Attribute(xaml + "Key") == "PropertyGridMonospaceValueStyle")
                .Element(presentation + "Setter")!.Attribute("Value"));
        Assert.Equal("{StaticResource PropertyGridMonospaceValueStyle}", (string?)longValue.Attribute("Style"));
    }

    [Fact]
    public void MonospaceStyleUsesTheSharedFontToken()
    {
        var control = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Controls", "PropertyGridControl.xaml"));
        var mono = control.Descendants(presentation + "Style").Single(element =>
            (string?)element.Attribute(xaml + "Key") == "PropertyGridMonospaceValueStyle");
        var font = Assert.Single(mono.Elements(presentation + "Setter"));
        Assert.Equal("FontFamily", (string?)font.Attribute("Property"));
        Assert.Equal("{StaticResource PodWinMonospaceFont}", (string?)font.Attribute("Value"));
    }
}
