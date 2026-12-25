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
        Assert.Equal("{StaticResource PodWinPropertyRowSpacing}",
            (string?)repeater.Descendants(presentation + "StackLayout").Single()
                .Attribute("Spacing"));

        var label = control.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "PropertyLabel");
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)label.Attribute("Style"));
        Assert.Equal("Wrap", (string?)label.Attribute("TextWrapping"));
        Assert.Equal("{StaticResource PodWinPropertyGridLabelColumnWidth}",
            (string?)control.Descendants(presentation + "ColumnDefinition")
            .First().Attribute("Width"));
        Assert.DoesNotContain("Width=\"164\"", control.ToString(), StringComparison.Ordinal);
        var resources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
        var labelWidth = Assert.Single(resources.Descendants(), element =>
            element.Name.LocalName == "GridLength" &&
            (string?)element.Attribute(xaml + "Key") == "PodWinPropertyGridLabelColumnWidth");
        Assert.Equal("164", labelWidth.Value.Trim());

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
        Assert.Contains(
            "AutomationProperties.SetAutomationId(label, AutomationIdPrefix + \"Label_\" + row.Key)",
            code);
        Assert.Contains("ToolTipService.SetToolTip(value, row.ValueTooltip)", code);
        Assert.Contains("CopyAutomationIdPrefix + row.Key", code);
        Assert.Contains("CopyRequested?.Invoke(this, row)", code);
        Assert.Contains("root.FindName(\"LongPropertyValueExpander\")", code);
        Assert.Contains("AutomationIdPrefix + \"Expander_\" + row.Key", code);
        Assert.Contains("AutomationIdPrefix + \"LongValue_\" + row.Key", code);
        Assert.Contains("AutomationIdPrefix + \"LongCopy_\" + row.Key", code);
        Assert.Contains("CopyAutomationIdPrefix + \"LongCopy\" + row.Key", code);
        Assert.DoesNotContain("TemplateName", code);
        Assert.DoesNotContain("Clipboard", code, StringComparison.Ordinal);
        Assert.Contains("new PropertyMetadata(false)", code);
        Assert.Contains("CollapseLongValues && row.Value.Length > PropertyRow.LongValueThreshold", code);
        Assert.DoesNotContain("public const int LongValueThreshold = 120", code);
        var rowCode = SourceTree.Read(@"src\PodWin.Presentation\PropertyRow.cs");
        Assert.Contains("public const int LongValueThreshold = 120", rowCode);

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

        foreach (var file in new[]
                 {
                     @"src\PodWin.App\ContainerDetailsDialog.xaml",
                     @"src\PodWin.App\VolumeDetailsDialog.xaml"
                 })
        {
            var consumer = XDocument.Load(Path.Combine(SourceTree.Root(), file));
            var grids = consumer.Descendants(
                XName.Get("{using:PodWin.App.Controls}PropertyGridControl")).ToArray();
            Assert.NotEmpty(grids);
            Assert.All(grids, grid => Assert.Null(grid.Attribute("CollapseLongValues")));
        }
    }

    [Fact]
    public void TheStateIconHasAColumnOfItsOwnSoItCanNeverCoverTheWord()
    {
        var control = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Controls", "PropertyGridControl.xaml"));
        var value = control.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "PropertyValue");
        var cell = value.Parent!;

        Assert.Equal("Grid", cell.Name.LocalName);
        Assert.Equal(
            ["Auto", "*"],
            cell.Element(presentation + "Grid.ColumnDefinitions")!.Elements(presentation + "ColumnDefinition")
                .Select(column => (string?)column.Attribute("Width")));
        Assert.Equal("1", (string?)value.Attribute("Grid.Column"));
        foreach (var name in new[] { "PropertyGlyphSuccess", "PropertyGlyphCaution", "PropertyGlyphCritical" })
        {
            var icon = control.Descendants(presentation + "TextBlock").Single(element =>
                (string?)element.Attribute(xaml + "Name") == name);
            Assert.Same(cell, icon.Parent);
            // No column is set: the icon is in the first one, and only a visible icon gives that column a width.
            Assert.Null(icon.Attribute("Grid.Column"));
            Assert.Equal("{StaticResource PodWinPropertyGlyphMargin}", (string?)icon.Attribute("Margin"));
            Assert.Equal("Collapsed", (string?)icon.Attribute("Visibility"));
            Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));
        }

        var resources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
        var margin = Assert.Single(resources.Descendants(), element =>
            element.Name.LocalName == "Thickness" && (string?)element.Attribute(xaml + "Key") == "PodWinPropertyGlyphMargin");
        Assert.Equal("0,0,8,0", margin.Value.Trim());
        var code = SourceTree.Read(@"src\PodWin.App\Controls\PropertyGridControl.xaml.cs");
        // The word is never moved by a fixed number, which the icon outgrows at 200% text.
        Assert.DoesNotContain("glyphInset", code, StringComparison.Ordinal);
        Assert.DoesNotContain("value.Margin", code, StringComparison.Ordinal);
        Assert.Contains("valueCell.Visibility = isLongValue", code, StringComparison.Ordinal);
    }

    // The hosted run of ec41c01e at 200% text: the icon of a FontIcon stayed 16 DIP wide, high beside a word that was twice as
    // large, and the harness had worked out a width of 32 DIP for it. An icon that is text in the icon font, with the style of
    // the line of the word, grows as the word does and starts on the first line of the word.
    [Fact]
    public void TheStateIconIsTextSoItGrowsWithTheWordAndStandsOnItsFirstLine()
    {
        var control = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Controls", "PropertyGridControl.xaml"));
        Assert.DoesNotContain(control.Descendants(presentation + "FontIcon"), icon =>
            ((string?)icon.Attribute(xaml + "Name"))?.StartsWith("PropertyGlyph", StringComparison.Ordinal) == true);

        var glyphStyle = control.Descendants(presentation + "Style").Single(element =>
            (string?)element.Attribute(xaml + "Key") == "PropertyGridGlyphStyle");
        var valueStyle = control.Descendants(presentation + "Style").Single(element =>
            (string?)element.Attribute(xaml + "Key") == "PropertyGridValueStyle");
        string? Setter(XElement style, string property) => style.Elements(presentation + "Setter")
            .SingleOrDefault(setter => (string?)setter.Attribute("Property") == property)?.Attribute("Value")?.Value;
        Assert.Equal("TextBlock", (string?)glyphStyle.Attribute("TargetType"));
        // The word and its icon have one line height, because both start from the body style.
        Assert.Equal("{StaticResource BodyTextBlockStyle}", (string?)glyphStyle.Attribute("BasedOn"));
        Assert.Equal("{StaticResource BodyTextBlockStyle}", (string?)valueStyle.Attribute("BasedOn"));
        Assert.Equal("Segoe Fluent Icons", Setter(glyphStyle, "FontFamily"));
        Assert.Equal("NoWrap", Setter(glyphStyle, "TextWrapping"));
        // Both are at the top of the cell, so the icon starts on the first line of a word that wraps.
        Assert.Equal("Top", Setter(glyphStyle, "VerticalAlignment"));
        var value = control.Descendants(presentation + "TextBlock").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "PropertyValue");
        Assert.Equal("Top", (string?)value.Attribute("VerticalAlignment"));
        foreach (var name in new[] { "PropertyGlyphSuccess", "PropertyGlyphCaution", "PropertyGlyphCritical" })
        {
            var icon = control.Descendants(presentation + "TextBlock").Single(element =>
                (string?)element.Attribute(xaml + "Name") == name);
            Assert.Equal("{StaticResource PropertyGridGlyphStyle}", (string?)icon.Attribute("Style"));
            Assert.Null(icon.Attribute("FontSize"));
            Assert.Null(icon.Attribute("VerticalAlignment"));
        }

        // The text size is never turned off for the icon or the word.
        Assert.DoesNotContain(control.Root!.DescendantsAndSelf().Attributes(), attribute =>
            attribute.Name.LocalName == "IsTextScaleFactorEnabled");
        Assert.DoesNotContain(control.Root!.DescendantsAndSelf().Elements(presentation + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "IsTextScaleFactorEnabled");

        var code = SourceTree.Read(@"src\PodWin.App\Controls\PropertyGridControl.xaml.cs");
        Assert.DoesNotContain("FontIcon", code, StringComparison.Ordinal);
        Assert.Contains("shown.Text = row.Glyph", code, StringComparison.Ordinal);
    }

    // The rows were 8 DIP apart. A thin line now goes between them: a row stands 4 DIP above its line, the line is 1 DIP and the layout
    // spacing is 3, so the rows are as far apart as before and the list is no taller. The last row has no line and no room for it.
    [Fact]
    public void RowsHaveAThinLineBetweenThemAndStayAsFarApartAsBefore()
    {
        var control = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Controls", "PropertyGridControl.xaml"));
        var resources = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
        string Token(string key) => Assert.Single(resources.Root!.Elements(), element =>
            (string?)element.Attribute(xaml + "Key") == key).Value.Trim();
        double Bottom(string key) => double.Parse(Token(key).Split(',')[^1], System.Globalization.CultureInfo.InvariantCulture);
        string? Setter(string style, string property) => control.Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(xaml + "Key") == style)
            .Elements(presentation + "Setter")
            .SingleOrDefault(setter => (string?)setter.Attribute("Property") == property)?.Attribute("Value")?.Value;

        var row = Assert.Single(control.Descendants(presentation + "DataTemplate")).Elements().Single();
        Assert.Equal("{StaticResource PropertyGridRowStyle}", (string?)row.Attribute("Style"));
        foreach (var own in new[] { "Padding", "BorderThickness", "BorderBrush", "ColumnSpacing" })
            Assert.Null(row.Attribute(own));
        Assert.Equal("{StaticResource PodWinPropertyRowPadding}", Setter("PropertyGridRowStyle", "Padding"));
        Assert.Equal("{StaticResource PodWinTableLineThickness}", Setter("PropertyGridRowStyle", "BorderThickness"));
        Assert.Equal("{ThemeResource PodWinTableRowLineBrush}", Setter("PropertyGridRowStyle", "BorderBrush"));

        // 4 + 1 + 3 is the 8 that PodWinSpaceSmall was.
        Assert.Equal(
            double.Parse(Token("PodWinSpaceSmall"), System.Globalization.CultureInfo.InvariantCulture),
            Bottom("PodWinPropertyRowPadding") + Bottom("PodWinTableLineThickness") +
            double.Parse(Token("PodWinPropertyRowSpacing"), System.Globalization.CultureInfo.InvariantCulture));

        Assert.Null(Setter("PropertyGridLastRowStyle", "Padding"));
        Assert.Null(Setter("PropertyGridLastRowStyle", "BorderThickness"));
        Assert.Null(Setter("PropertyGridLastRowStyle", "BorderBrush"));
        Assert.Equal(Setter("PropertyGridRowStyle", "ColumnSpacing"), Setter("PropertyGridLastRowStyle", "ColumnSpacing"));

        // A recycled row is prepared again with its new index, so the style is set in both directions.
        var code = SourceTree.Read(@"src\PodWin.App\Controls\PropertyGridControl.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains("root.Style = (Style)Resources[args.Index == ItemsSource.Count - 1\n" +
            "            ? \"PropertyGridLastRowStyle\"\n" +
            "            : \"PropertyGridRowStyle\"];", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsKeepsItsExistingPropertyGridAutomationIds()
    {
        var container = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var controls = container.Descendants(
            XName.Get("{using:PodWin.App.Controls}PropertyGridControl")).ToArray();

        Assert.Equal(
            ["ContainerDetailsRuntimeImage", "ContainerDetailsNetworkingMounts"],
            controls.Select(control => (string?)control.Attribute("AutomationIdPrefix")));
        Assert.Equal(
            ["ContainerDetailsRuntimeImage", "ContainerDetailsNetworkingMounts"],
            controls.Select(control => (string?)control.Attribute("AutomationProperties.AutomationId")));
    }

    [Fact]
    public void ContainerDetailsInspectHeadingsWrapWholeWords()
    {
        var container = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        foreach (var uid in new[]
                 {
                     "ContainerDetailsEnvironmentVariablesHeading",
                     "ContainerDetailsRawInspectJsonHeading"
                 })
        {
            var heading = Assert.Single(container.Descendants(presentation + "TextBlock"),
                element => (string?)element.Attribute(xaml + "Uid") == uid);
            Assert.Equal("WrapWholeWords", (string?)heading.Attribute("TextWrapping"));
        }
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
