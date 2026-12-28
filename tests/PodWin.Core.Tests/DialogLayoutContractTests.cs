using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DialogLayoutContractTests
{
    private static DirectoryInfo Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine([directory.FullName, "PodWin.slnx"])))
                return directory;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([Root().FullName, .. parts]));

    private static XDocument Dialog(string name) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSource", name + ".xaml"));

    private static XElement Content(XElement element) =>
        element.Elements().First(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal));

    private static double Size(XElement element, string attribute, string context)
    {
        var value = (string?)element.Attribute(attribute)
            ?? throw new Xunit.Sdk.XunitException($"{context} has no {attribute}");
        var resource = Regex.Match(value, @"^\{StaticResource (?<key>[A-Za-z0-9_]+)\}$");
        if (resource.Success)
        {
            var design = XDocument.Load(
                Path.Combine(AppContext.BaseDirectory, "AppSource", "Styles", "DesignResources.xaml"));
            var resourceElement = design.Descendants()
                .Single(e => (string?)e.Attribute(XName.Get("Key", xamlNamespace)) == resource.Groups["key"].Value);
            value = resourceElement.Value;
        }
        return double.Parse(value, CultureInfo.InvariantCulture);
    }

    private const string xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] detailDialogs =
        ["ContainerDetailsDialog", "ImageDetailsDialog", "VolumeDetailsDialog"];

    private static XElement ById(XDocument doc, string automationId) =>
        doc.Descendants().Single(e => (string?)e.Attribute("AutomationProperties.AutomationId") == automationId);

    [Fact]
    public void DialogViewportMathIsOwnedByPresentation()
    {
        var helper = Source("src", "PodWin.Presentation", "DialogBodyLayout.cs");

        Assert.Contains("public static (double Min, double Max) Bounds(", helper);
        Assert.Contains("public static (double Min, double Max) Clamp(", helper);
        Assert.Contains("public static double ChromeAllowance(", helper);
    }

    [Fact]
    public void DialogViewportClampsOnlyTheTemplateSurfaceAndAlwaysPinsSections()
    {
        var viewport = Source("src", "PodWin.App", "DialogViewport.cs");
        var apply = Regex.Match(viewport,
            @"(?ms)^    private void ApplyBounds\(.*?^    \}").Value;

        Assert.Contains("FindBackgroundElement(body)", viewport);
        Assert.Contains("SetIfChanged(backgroundElement.MaxHeight, total", apply);
        Assert.DoesNotContain("SetIfChanged(dialog.MaxHeight", apply);
        Assert.DoesNotMatch(@"dialog\.MaxHeight\s*=", apply);
        Assert.DoesNotContain("dialog.Resources.TryGetValue(\"ContentDialogMaxHeight\"", apply);
        Assert.DoesNotContain("double.PositiveInfinity", apply);
        Assert.DoesNotContain("GridLength.Auto", apply);
    }

    [Fact]
    public void DialogChromeAllowanceGrowsEnoughForDoubleText()
    {
        var bounds = DialogBodyLayout.Bounds(640, 2);

        Assert.Equal((388, 388), bounds);
    }

    [Fact]
    public void DialogViewportRecordsAllowanceAndClampsOnOpenAndAfterResize()
    {
        var viewport = Source("src", "PodWin.App", "DialogViewport.cs");
        var opened = Regex.Match(viewport,
            @"(?ms)^    private void Dialog_Opened\(.*?^    \}").Value;
        var changed = Regex.Match(viewport,
            @"(?ms)^    private void XamlRoot_Changed\(.*?;\s*$").Value;
        var clamp = Regex.Match(viewport,
            @"(?ms)^    private void Clamp\(.*?^    \}").Value;
        var contentChanged = Regex.Match(viewport,
            @"(?ms)^    private void RootContent_SizeChanged\(.*?;\s*$").Value;

        Assert.Contains("allowance = body.MaxHeight;", opened);
        Assert.Matches(
            @"allowance = body\.MaxHeight;\s*uiSettings\.TextScaleFactorChanged \+= TextScaleFactor_Changed;\s*" +
            @"Clamp\(xamlRoot\.Size\.Height\);",
            opened);
        Assert.Contains("observedHost.SizeChanged += RootContent_SizeChanged;", opened);
        Assert.DoesNotContain("contentHost.SizeChanged += ContentHost_SizeChanged;", opened);
        Assert.Contains("Clamp(sender.Size.Height)", changed);
        Assert.Contains("Clamp(args.NewSize.Height)", contentChanged);
        Assert.DoesNotContain("Resources", opened);
        Assert.DoesNotContain("Resources", changed);
        Assert.DoesNotContain("Resources", clamp);
        Assert.DoesNotContain("Fit(sender)", changed);
        Assert.Contains("uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;", viewport);
        Assert.Contains("uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;", viewport);
    }

    [Theory]
    [InlineData("CommandPaletteDialog")]
    [InlineData("UserGuideDialog")]
    [InlineData("ContainerRunDialog")]
    [InlineData("ImagePullDialog")]
    [InlineData("ContainerDetailsDialog")]
    [InlineData("ImageDetailsDialog")]
    [InlineData("VolumeDetailsDialog")]
    [InlineData("VolumeCreateDialog")]
    [InlineData("NetworkCreateDialog")]
    [InlineData("NetworkAttachDialog")]
    public void DialogContentIsBoundedAndScrollable(string name)
    {
        var doc = Dialog(name);
        // Detail dialogs size their body through DialogViewport; DetailDialogBodyIsViewportBoundedWithPinnedHeaderAndSectionBar checks it.
        if (!detailDialogs.Contains(name))
            Assert.True(Size(Content(doc.Root!), "MaxHeight", name) <= 600, name);

        foreach (var element in doc.Descendants().Where(e => (string?)e.Attribute("TextWrapping") == "NoWrap"))
        {
            var scrolls = (string?)element.Attribute("ScrollViewer.HorizontalScrollBarVisibility") == "Auto"
                || (string?)element.Attribute("TextTrimming") == "CharacterEllipsis"
                || element.Ancestors().Any(a => a.Name.LocalName == "ScrollViewer"
                    && (string?)a.Attribute("HorizontalScrollBarVisibility") == "Auto")
                || element.Ancestors().Any(a =>
                    (string?)a.Attribute(XName.Get("Key", xamlNamespace)) ==
                        "PodWinUserGuideCompactItemTemplate"
                    && doc.Descendants().Single(e =>
                        (string?)e.Attribute(XName.Get("Name", xamlNamespace)) == "CompactUserGuide")
                    .Descendants().Any(e =>
                        (string?)e.Attribute("Target") ==
                            "SectionList.(ScrollViewer.HorizontalScrollBarVisibility)"
                        && (string?)e.Attribute("Value") == "Auto"));
            Assert.True(scrolls, $"{name} {element.Name.LocalName} {(string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))}");
        }
    }

    [Theory]
    [InlineData("ContainerDetailsDialog", "ContainerDetailsHeaderName", "ContainerDetailsTabs")]
    [InlineData("ImageDetailsDialog", "ImageDetailsHeaderName", "ImageDetailsTabs")]
    public void DetailDialogBodyIsViewportBoundedWithPinnedHeaderAndSectionBar(string name, string headerId, string tabsId)
    {
        var doc = Dialog(name);
        Assert.Null(doc.Root!.Attribute("DefaultButton"));
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName is "TabView" or "TabViewItem");

        var body = doc.Descendants().Single(e => (string?)e.Attribute(XName.Get("Name", xamlNamespace)) == "DialogBody");
        Assert.Equal(DialogBodyLayout.MinBodyHeight, Size(body, "MinHeight", name));
        Assert.Equal(DialogBodyLayout.MaxBodyHeight, Size(body, "MaxHeight", name));

        var header = ById(doc, headerId);
        var pinnedRow = header.Ancestors().Single(a => a.Parent == body);
        Assert.Equal("DialogHeader", (string?)pinnedRow.Attribute(XName.Get("Name", xamlNamespace)));
        Assert.True((string?)pinnedRow.Attribute("Grid.Row") is null or "0", name);
        Assert.DoesNotContain(header.Ancestors().TakeWhile(a => a != body), a => a.Name.LocalName == "ScrollViewer");
        var close = ById(doc, headerId.Replace("HeaderName", "HeaderClose", StringComparison.Ordinal));
        Assert.Equal("Button", close.Name.LocalName);
        Assert.Same(pinnedRow, close.Parent);

        var selector = doc.Descendants().Single(e => e.Name.LocalName == "SelectorBar");
        Assert.Equal(tabsId, (string?)selector.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("1", (string?)selector.Attribute("Grid.Row"));
        Assert.DoesNotContain(selector.Ancestors().TakeWhile(a => a != body), a => a.Name.LocalName == "ScrollViewer");

        var scrollingRow = body.Elements().Single(e => (string?)e.Attribute("Grid.Row") == "2");
        Assert.Contains(scrollingRow.Descendants(), e => e.Name.LocalName == "ScrollViewer");
        var sectionsRow = body.Descendants().Single(e =>
            (string?)e.Attribute(XName.Get("Name", xamlNamespace)) == "DialogSectionsRow");
        Assert.Equal("*", (string?)sectionsRow.Attribute("Height"));

    }

    [Theory]
    [InlineData("ContainerDetailsDialog", "ContainerDetailsHeaderName")]
    [InlineData("ImageDetailsDialog", "ImageDetailsHeaderName")]
    [InlineData("VolumeDetailsDialog", "VolumeDetailsHeaderName")]
    public void DetailDialogHeadersAreBoundedAndSectionsStayPinned(string name, string headerId)
    {
        var doc = Dialog(name);
        var header = ById(doc, headerId);

        Assert.Equal("1", (string?)header.Attribute("MaxLines"));
        Assert.Equal("CharacterEllipsis", (string?)header.Attribute("TextTrimming"));
        Assert.False(string.IsNullOrWhiteSpace((string?)header.Attribute("ToolTipService.ToolTip")));
        var sections = doc.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == "DialogSectionsRow");
        Assert.Equal("*", (string?)sections.Attribute("Height"));
    }

    [Fact]
    public void DialogViewportSizesBeforeOpenAndKeepsTemplateChromeCentered()
    {
        var viewport = Source("src", "PodWin.App", "DialogViewport.cs");
        Assert.Contains("public void Fit(XamlRoot xamlRoot)", viewport);
        Assert.Contains("textScaleFactor = uiSettings.TextScaleFactor", viewport);
        Assert.Contains("DialogBodyLayout.Bounds(xamlRoot.Size.Height, textScaleFactor, hasDialogButtons: hasDialogButtons)",
            Regex.Replace(viewport, @"\(\s+", "("));
        Assert.Contains("DialogBodyLayout.Clamp(allowance, rootHeight, textScaleFactor, hasDialogButtons)", viewport);
        var apply = Regex.Match(viewport,
            @"(?ms)^    private void ApplyBounds\(.*?^    \}").Value;
        Assert.Contains("SetIfChanged(body.MinHeight, min", apply);
        Assert.Contains("SetIfChanged(body.MaxHeight, max", apply);
        Assert.DoesNotContain("SetIfChanged(contentHost.MaxHeight", apply);
        Assert.Contains("sectionsRow.Height.GridUnitType != GridUnitType.Star", apply);
        Assert.Contains("sectionsRow.Height = new GridLength(1, GridUnitType.Star);", apply);
        Assert.DoesNotContain("double.PositiveInfinity", apply);
        Assert.DoesNotContain("GridLength.Auto", apply);
        Assert.Contains("dialog.ClearValue(FrameworkElement.MaxHeightProperty);", apply);
        Assert.Contains("dialog.Resources.Remove(\"ContentDialogMaxHeight\");", apply);
        Assert.Contains("SetIfChanged(backgroundElement.MaxHeight, total", apply);
        Assert.Contains("DialogBodyLayout.ChromeAllowance(textScaleFactor, hasDialogButtons)", apply);
        Assert.Contains(
            "!string.Equals(viewportStatus, nextStatus, StringComparison.Ordinal)",
            apply);
        Assert.DoesNotContain("body.Height =", apply);
        Assert.DoesNotContain("ClearValue(FrameworkElement.HeightProperty)", apply);
        Assert.DoesNotContain("LayoutUpdated", viewport);
        var publish = Regex.Match(viewport,
            @"(?ms)^    private void PublishViewportStatus\(.*?^    \}").Value;
        Assert.Contains("statusOwner ??= FindStatusOwner(header);", publish);
        Assert.Contains("AutomationProperties.SetItemStatus(statusOwner, viewportStatus);", publish);
        Assert.Contains("AutomationProperties.SetItemStatus(sectionBar, viewportStatus);", publish);
        Assert.Contains("EndsWith(\"HeaderName\", StringComparison.Ordinal)", viewport);
        Assert.Contains("FindContentHost(body)", viewport);
        Assert.Contains("VisualTreeHelper.GetParent(child)", viewport);
        Assert.Contains("AutomationProperties.GetAutomationId(scroll) == \"ContentScrollViewer\"", viewport);
        Assert.Equal(2, Regex.Count(viewport, @"ApplyBounds\(min, max\);"));
    }

    [Theory]
    [InlineData(1080, 1, 640, 820)]
    [InlineData(640, 1, 432, 432)]
    [InlineData(640, 1.5, 410, 410)]
    [InlineData(640, 2, 388, 388)]
    [InlineData(2000, 2, 640, 820)]
    public void DialogViewportBoundsUseScaleAwareChromeAllowance(
        double rootHeight,
        double textScaleFactor,
        double expectedMin,
        double expectedMax)
    {
        var bounds = DialogBodyLayout.Bounds(rootHeight, textScaleFactor);

        Assert.Equal((expectedMin, expectedMax), bounds);
    }

    [Theory]
    [InlineData(432, 1080, 1, 432, 432)]
    [InlineData(820, 640, 1, 432, 432)]
    [InlineData(820, 640, 2, 388, 388)]
    public void DialogViewportClampKeepsTheOpenedAllowance(
        double allowance,
        double rootHeight,
        double textScaleFactor,
        double expectedMin,
        double expectedMax)
    {
        var bounds = DialogBodyLayout.Clamp(allowance, rootHeight, textScaleFactor);

        Assert.Equal((expectedMin, expectedMax), bounds);
    }

    [Theory]
    [InlineData("ContainerDetailsDialog.xaml.cs")]
    [InlineData("ImageDetailsDialog.xaml.cs")]
    [InlineData("VolumeDetailsDialog.xaml.cs")]
    public void DetailDialogsOwnADialogViewport(string file)
    {
        var code = Source("src", "PodWin.App", file);
        Assert.Contains("IDialogViewport", code);
        Assert.Contains("new DialogViewport(this, DialogBody, DialogHeader,", code);
        Assert.Contains("DialogSectionsRow)", code);
    }

    [Fact]
    public void DialogThemeFitsTheViewportOfDetailDialogs()
    {
        var source = Source("src", "PodWin.App", "DialogTheme.cs");

        Assert.Contains("(dialog as IDialogViewport)?.Viewport.Fit(xamlRoot);", source);
        Assert.Contains("DialogNativeSmokeGeometry.Attach(dialog);", source);
        Assert.Contains("closeButton = FindByName(dialog, \"CommandSpace\") is { } footer ? FindByName(footer, \"CloseButton\") : null;", source);
        Assert.DoesNotContain("FindByAutomationId(dialog, \"CloseButton\")", source);
        Assert.Contains("backgroundElement = FindByName(dialog, \"BackgroundElement\");", source);
        Assert.Contains("dialog.LayoutUpdated += Dialog_LayoutUpdated;", source);
        Assert.Contains("TransformToVisual(rootContent)", source);
        Assert.Contains("DialogCardLeft=", source);
        Assert.Contains("AutomationProperties.SetItemStatus(closeButton, status);", source);
    }

    [Fact]
    public void DialogNativeSmokeGeometryPublishesVisualCardBounds()
    {
        var source = Source("src", "PodWin.App", "DialogTheme.cs");

        Assert.Contains("var bounds = transform.TransformBounds(new Rect(0, 0, backgroundElement.ActualWidth, backgroundElement.ActualHeight));", source);
        Assert.Contains("DialogCardLeft={bounds.X};DialogCardTop={bounds.Y}", source);
        Assert.DoesNotContain("TransformPoint(new Point(0, 0))", source);
    }

    [Fact]
    public void DialogMaxWidthOverrideIsPresent()
    {
        var helper = Source("src", "PodWin.App", "DialogTheme.cs");
        Assert.Contains("dialog.Resources[\"ContentDialogMaxWidth\"] = dialog is IDialogMaxWidth wide ? wide.DialogMaxWidth : maxWidth;", helper);
        Assert.DoesNotContain("ContainsKey", helper);
        Assert.Contains("const double maxWidth = 720;", helper);
        var palette = Dialog("CommandPaletteDialog").Descendants().Where(e => e.Attribute("MaxWidth") is not null).ToArray();
        Assert.NotEmpty(palette);
        Assert.All(palette, e => Assert.True(Size(e, "MaxWidth", "CommandPaletteDialog") <= 720));
        Assert.DoesNotContain(Dialog("UserGuideDialog").Descendants(), e =>
            (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ContentDialogMaxWidth");
        Assert.Contains("IDialogMaxWidth", Source("src", "PodWin.App", "UserGuideDialog.xaml.cs"));
        Assert.Contains("public double DialogMaxWidth => 760;", Source("src", "PodWin.App", "UserGuideDialog.xaml.cs"));
    }

    [Fact]
    public void SessionEventsDialogUsesSharedSizingAndPinsHeadersOutsideTheViewport()
    {
        var dialog = Dialog("SessionEventsDialog");
        Assert.Null(dialog.Root!.Attribute("MaxWidth"));
        var body = dialog.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == "DialogBody");
        var row = body.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == "DialogSectionsRow");
        Assert.Equal("*", (string?)row.Attribute("Height"));
        var columns = dialog.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == "EventColumns");
        var list = dialog.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "SessionEventsList");
        Assert.DoesNotContain(columns.Ancestors(), ancestor => ReferenceEquals(ancestor, list));
        Assert.Null(list.Attribute("MaxHeight"));

        var code = Source("src", "PodWin.App", "SessionEventsDialog.xaml.cs");
        Assert.Contains("IDialogViewport", code);
        Assert.Contains(
            "new DialogViewport(this, DialogBody, DialogHeader, EventColumns, DialogSectionsRow)",
            code);
    }

    [Fact]
    public void SessionEventsColumnsAndInsetsUseTheSameResources()
    {
        var dialog = Dialog("SessionEventsDialog");
        var header = dialog.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == "EventColumns");
        var time = dialog.Descendants().Single(element =>
            (string?)element.Attribute("Text") == "{x:Bind LocalTime}");
        var row = Assert.IsType<XElement>(time.Parent);
        var list = dialog.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "SessionEventsList");

        Assert.Equal(
            ["{StaticResource PodWinSessionEventsTimeColumnWidth}",
             "{StaticResource PodWinSessionEventsTypeColumnWidth}",
             "{StaticResource PodWinSessionEventsTargetColumnWidth}"],
            header.Descendants()
                .Where(element => element.Name.LocalName == "ColumnDefinition")
                .Select(element => (string?)element.Attribute("Width")));
        Assert.Equal(
            header.Descendants()
                .Where(element => element.Name.LocalName == "ColumnDefinition")
                .Select(element => (string?)element.Attribute("Width")),
            row.Descendants()
                .Where(element => element.Name.LocalName == "ColumnDefinition")
                .Select(element => (string?)element.Attribute("Width")));
        // The heading and the row take their padding and column spacing from the shared table styles, and the item container adds
        // none, so a column name stands over its column.
        Assert.Equal("{StaticResource PodWinTableHeaderStyle}", (string?)header.Attribute("Style"));
        Assert.Equal("{StaticResource PodWinTableRowStyle}", (string?)row.Attribute("Style"));
        foreach (var own in new[] { "Padding", "ColumnSpacing", "BorderThickness" })
        {
            Assert.Null(header.Attribute(own));
            Assert.Null(row.Attribute(own));
        }
        Assert.Equal("{StaticResource PodWinTableItemStyle}", (string?)list.Attribute("ItemContainerStyle"));
        Assert.DoesNotContain(list.Descendants(), element =>
            element.Name.LocalName == "Setter" && (string?)element.Attribute("Property") == "Padding");
        Assert.Equal("None", (string?)list.Attribute("SelectionMode"));

        var resources = XDocument.Load(Path.Combine(
            AppContext.BaseDirectory, "AppSource", "Styles", "DesignResources.xaml"));
        string? Setter(string style, string property) => resources.Descendants()
            .Single(element => (string?)element.Attribute(XName.Get("Key", xamlNamespace)) == style)
            .Elements().Single(element => (string?)element.Attribute("Property") == property)
            .Attribute("Value")?.Value;
        Assert.Equal("{StaticResource PodWinListRowPadding}", Setter("PodWinTableRowStyle", "Padding"));
        Assert.Equal("{StaticResource PodWinSpaceMedium}", Setter("PodWinTableRowStyle", "ColumnSpacing"));
        Assert.Equal("{StaticResource PodWinNoPadding}", Setter("PodWinTableItemStyle", "Padding"));
        Assert.Equal("Stretch", Setter("PodWinTableItemStyle", "HorizontalContentAlignment"));
        var timeWidth = resources.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Key", xamlNamespace)) ==
                "PodWinSessionEventsTimeColumnWidth");
        Assert.True(double.Parse(timeWidth.Value, CultureInfo.InvariantCulture) >= 200);
    }

    [Fact]
    public void SessionEventsConsentExplanationRemainsVisibleWhenWatchingCanRestart()
    {
        var dialog = Dialog("SessionEventsDialog");
        var explanation = dialog.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Uid", xamlNamespace)) ==
                "SessionEventsConsentExplanation");

        var visibilityGates = new HashSet<XName>
        {
            "Visibility",
            XName.Get("Load", xamlNamespace),
            "Opacity"
        };
        var nodes = explanation.AncestorsAndSelf().ToArray();
        Assert.All(nodes, element =>
            Assert.All(visibilityGates, gate =>
            {
                var value = (string?)element.Attribute(gate);
                Assert.True(value is null || gate.LocalName == "Visibility" && value == "Visible",
                    $"{element.Name.LocalName} gates consent disclosure with {gate}={value}.");
            }));
        var code = Source("src", "PodWin.App", "SessionEventsDialog.xaml.cs");
        Assert.DoesNotContain("SessionEventsConsentExplanation", code);

        // The code may only move it: to under the table after the first start, where the dialog still shows it.
        Assert.Equal(2, Regex.Count(code, @"\bConsentText\b"));
        Assert.Matches(
            @"if \(ViewModel\.HasStarted && DialogHeader\.Children\.Remove\(ConsentText\)\)\s+DialogFooter\.Children\.Insert\(0, ConsentText\);",
            code);
        Assert.Equal("DialogHeader", (string?)explanation.Parent!.Attribute(XName.Get("Name", xamlNamespace)));
        var footer = dialog.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == "DialogFooter");
        Assert.All(footer.AncestorsAndSelf(), element =>
            Assert.All(visibilityGates, gate => Assert.Null(element.Attribute(gate))));
    }

    // What waits behind Details must not take the room of the first row.
    [Theory]
    [InlineData("ContainerResourceUsageDialog", "UsageDetails", "LiveList")]
    [InlineData("SessionEventsDialog", "EventDetails", "EventList")]
    public void DetailsStandsUnderTheTable(string name, string details, string list)
    {
        XElement Named(string value) => Dialog(name).Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", xamlNamespace)) == value);
        Assert.Equal("DialogFooter", (string?)Named(details).Parent!.Attribute(XName.Get("Name", xamlNamespace)));
        Assert.Equal("2", (string?)Named(list).Attribute("Grid.Row"));
        Assert.Equal("3", (string?)Named("DialogFooter").Attribute("Grid.Row"));
        Assert.Equal(["Auto", "Auto", "*", "Auto"], Named("DialogContent").Elements().First().Elements()
            .Select(row => (string?)row.Attribute("Height")));
    }
}
