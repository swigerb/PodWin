using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class InventoryRowLayoutTests
{
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    // The list is 923 wide in the default window, 792 in the smallest one, and 452 when the menu is open at 200% text.
    [InlineData(923, 1, InventoryRowLayout.ImagesColumnsWidth, false)]
    [InlineData(792, 1, InventoryRowLayout.ImagesColumnsWidth, true)]
    // Networks and Volumes need the same width.
    [InlineData(792, 1, InventoryRowLayout.NetworksColumnsWidth, false)]
    [InlineData(1140, 1.5, InventoryRowLayout.NetworksColumnsWidth, false)]
    [InlineData(1139, 1.5, InventoryRowLayout.NetworksColumnsWidth, true)]
    [InlineData(1350, 1.5, InventoryRowLayout.ImagesColumnsWidth, false)]
    [InlineData(1349, 1.5, InventoryRowLayout.ImagesColumnsWidth, true)]
    [InlineData(1520, 2, InventoryRowLayout.VolumesColumnsWidth, false)]
    [InlineData(1519, 2, InventoryRowLayout.VolumesColumnsWidth, true)]
    [InlineData(738, 2, InventoryRowLayout.NetworksColumnsWidth, true)]
    [InlineData(452, 2, InventoryRowLayout.ImagesColumnsWidth, true)]
    [InlineData(792, 0.5, InventoryRowLayout.NetworksColumnsWidth, false)]
    public void RowsStackWhenTheListIsTooNarrowForItsColumnsAtThisTextSize(
        double listWidth, double textScale, double columnsWidth, bool stacked) =>
        Assert.Equal(stacked, InventoryRowLayout.IsStacked(listWidth, textScale, columnsWidth, wasStacked: false));

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void AWidthThatWobblesOnTheEdgeSwitchesOnlyOnce(double textScale)
    {
        var edge = InventoryRowLayout.NetworksColumnsWidth * textScale;
        var stacked = false;
        var switches = 0;
        for (var step = 0; step < 40; step++)
        {
            var next = InventoryRowLayout.IsStacked(edge + (step % 2 == 0 ? -0.5 : 0.5), textScale,
                InventoryRowLayout.NetworksColumnsWidth, stacked);
            switches += next == stacked ? 0 : 1;
            stacked = next;
        }

        Assert.Equal(1, switches);
        Assert.True(InventoryRowLayout.IsStacked(edge + InventoryRowLayout.ReturnMargin - 1, textScale,
            InventoryRowLayout.NetworksColumnsWidth, wasStacked: true));
        Assert.False(InventoryRowLayout.IsStacked(edge + InventoryRowLayout.ReturnMargin, textScale,
            InventoryRowLayout.NetworksColumnsWidth, wasStacked: true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void AListWithoutAWidthKeepsItsLayout(double listWidth)
    {
        Assert.True(InventoryRowLayout.IsStacked(listWidth, 1, 900, wasStacked: true));
        Assert.False(InventoryRowLayout.IsStacked(listWidth, 1, 900, wasStacked: false));
    }

    [Fact]
    public void LabelsShareTheWidestWidthButLeaveHalfTheRowForValues()
    {
        Assert.Equal(90, InventoryRowLayout.LabelWidth([40, 90, 60], 444, 12));
        Assert.Equal(216, InventoryRowLayout.LabelWidth([40, 300], 444, 12));
        Assert.Equal(0, InventoryRowLayout.LabelWidth([], 444, 12));
        Assert.Equal(0, InventoryRowLayout.LabelWidth([40], 5, 12));
    }

    [Theory]
    // A row with focus or a selection keeps the place while it is on screen, and the focused one comes first.
    [InlineData(5, 7, 4, 9, 5)]
    [InlineData(null, 7, 4, 9, 7)]
    // A row that is off screen never does, because the person scrolled away from it. The first row on screen does.
    [InlineData(2, 7, 4, 9, 7)]
    [InlineData(2, 80, 4, 9, 4)]
    [InlineData(null, 80, 4, 9, 4)]
    [InlineData(null, null, 4, 9, 4)]
    // At the start of the list there is nothing to bring back, and an empty list has no rows to find.
    [InlineData(null, 80, 0, 5, null)]
    [InlineData(null, null, 0, 5, null)]
    [InlineData(-1, -1, -1, -1, null)]
    public void ALayoutSwitchBringsBackOnlyARowThatIsOnScreen(
        int? focused, int? selected, int firstVisible, int lastVisible, int? expected) =>
        Assert.Equal(expected, InventoryRowLayout.ScrollAnchor(focused, selected, firstVisible, lastVisible));

    // A row whose columns are not laid out yet, because it shows stacked rows or was switched a moment ago, can report an
    // infinite width. GridLength refuses it, and the exception closed PodWin from a SizeChanged handler when a window
    // grew wide at 200% text.
    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.NegativeInfinity, false)]
    [InlineData(0.5, true)]
    [InlineData(1680, true)]
    public void OnlyAFiniteWidthAboveZeroBecomesTheWidthOfAHeaderColumn(double width, bool usable) =>
        Assert.Equal(usable, InventoryRowLayout.IsUsableColumnWidth(width));

    // A list measures a row that is not on screen without any limit before it scrolls there. A stacked row that answered
    // with the infinite width that it was offered made the list fail with an unspecified error, and PodWin closed when
    // Create scrolled to a new row at 200% text.
    [Theory]
    [InlineData(452, 300, 452)]
    [InlineData(0, 300, 0)]
    [InlineData(double.PositiveInfinity, 300, 300)]
    [InlineData(double.NaN, 300, 300)]
    [InlineData(double.PositiveInfinity, 0, 0)]
    [InlineData(double.PositiveInfinity, double.PositiveInfinity, 0)]
    [InlineData(double.PositiveInfinity, double.NaN, 0)]
    public void AStackedRowTakesTheRoomItIsGivenAndNeverReportsAnInfiniteWidth(
        double availableWidth, double contentWidth, double expected) =>
        Assert.Equal(expected, InventoryRowLayout.StackedDesiredWidth(availableWidth, contentWidth));

    [Fact]
    public void AStackedRowReportsThroughTheRuleThatKeepsItsWidthFinite()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\Controls\InventoryRow.cs").ReplaceLineEndings("\n");
        var measure = code[code.IndexOf("protected override Size MeasureOverride(", StringComparison.Ordinal)..];
        measure = measure[..measure.IndexOf("protected override Size ArrangeOverride(", StringComparison.Ordinal)];

        Assert.Matches(
            @"return new Size\(\s*InventoryRowLayout\.StackedDesiredWidth\(limit, content \+ StackedChrome\),\s*" +
            @"height \+ Padding\.Top \+ Padding\.Bottom\);",
            measure);
        Assert.DoesNotContain("new Size(availableSize.Width", measure, StringComparison.Ordinal);
        // The row measures at the width that the list last gave it when it is measured without a limit, and remembers only a
        // width that is finite and above zero.
        Assert.Matches(
            @"var limit = InventoryRowLayout\.StackedMeasureWidth\(availableSize\.Width, listWidth\);\s*" +
            @"if \(double\.IsFinite\(availableSize\.Width\) && availableSize\.Width > 0\)\s*listWidth = availableSize\.Width;\s*" +
            @"if \(!IsStacked\)\s*return base\.MeasureOverride\(availableSize\);\s*var width = StackedWidth\(limit\);",
            measure);
    }

    // A list measures a row that it has not realized without a limit right after it measured it at its own width. Text
    // that has no limit doesn't wrap, so a row that measured without a limit would be one line per cell, and the list would
    // scroll for a row that is shorter than it turns out to be, with a long new name partly below the list at 200% text.
    [Theory]
    [InlineData(452.0, 760.0, 452.0)]
    [InlineData(double.PositiveInfinity, 760.0, 760.0)]
    [InlineData(double.NaN, 760.0, 760.0)]
    [InlineData(double.PositiveInfinity, null, double.PositiveInfinity)]
    [InlineData(double.PositiveInfinity, 0.0, double.PositiveInfinity)]
    [InlineData(double.PositiveInfinity, -1.0, double.PositiveInfinity)]
    [InlineData(double.PositiveInfinity, double.NaN, double.PositiveInfinity)]
    [InlineData(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity)]
    public void AStackedRowThatIsMeasuredWithoutALimitWrapsAtTheWidthTheListLastGaveIt(
        double availableWidth, double? lastListWidth, double expected) =>
        Assert.Equal(expected, InventoryRowLayout.StackedMeasureWidth(availableWidth, lastListWidth));

    [Fact]
    public void TheColumnHeadersNeverBuildAGridLengthFromAWidthThatTheRuleRefusesAndNeverReadAStackedRow()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\InventoryColumnHeaders.cs").ReplaceLineEndings("\n");

        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(code, @"new GridLength\("));
        Assert.Matches(
            @"if \(InventoryRowLayout\.IsUsableColumnWidth\(width\) &&\s*\(!current\.IsAbsolute \|\| Math\.Abs\(current\.Value - width\) > widthTolerance\)\)\s*" +
            @"header\.ColumnDefinitions\[index\]\.Width = new GridLength\(width\);",
            code);
        Assert.Matches(
            @"FindRow\(DependencyObject root, int columns\)\s*\{\s*if \(root is InventoryRow \{ IsStacked: true \}\)\s*return null;",
            code);
    }

    [Fact]
    public void TheRowsUseThatRuleWhenTheyChangeHeight()
    {
        var code = SourceTree.Read(@"src\PodWin.App\InventoryRows.cs").ReplaceLineEndings("\n");

        Assert.Contains("InventoryRowLayout.ScrollAnchor(", code, StringComparison.Ordinal);
        Assert.Contains("panel.FirstVisibleIndex, panel.LastVisibleIndex", code, StringComparison.Ordinal);
        Assert.DoesNotContain("list.SelectedItem ??", code, StringComparison.Ordinal);
    }

    // The anchor row goes back to the top of the list. The default alignment scrolls the least, which leaves a row that
    // moved down below the view at the bottom edge, and the person's place is lost. A row that is still whole stays.
    [Fact]
    public void TheRowThatHoldsThePlaceGoesBackToTheTopOnlyWhenTheLayoutMovedIt()
    {
        var code = SourceTree.Read(@"src\PodWin.App\InventoryRows.cs").ReplaceLineEndings("\n");
        var bringBack = code[code.IndexOf("    private void BringBack(", StringComparison.Ordinal)..];
        bringBack = bringBack[..bringBack.IndexOf("\n    }\n", StringComparison.Ordinal)];

        Assert.Contains("list.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);", bringBack, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollIntoView(anchor);", code, StringComparison.Ordinal);
        Assert.Contains("list.Items.Contains(anchor) && !IsWhollyVisible(anchor)", bringBack, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueuePriority.Low", bringBack, StringComparison.Ordinal);
        // A layout switch and a change of the page's split use the same place. A call that is commented out does nothing.
        var live = SourceTree.ReadCode(@"src\PodWin.App\InventoryRows.cs");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(live, @"BringBack\(anchor\);"));
        Assert.Contains("public void KeepPlace(Action change)", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("AnchorOf(panel) : null;", StringComparison.Ordinal) <
            code.IndexOf("change();", StringComparison.Ordinal));
    }

    // Resizing the window with a row selected keeps the selection and the keyboard focus, and the Volumes journey proves
    // it in a live window. A layout switch only rearranges the rows that are on screen: it never selects, deselects or
    // focuses anything itself. The one exception is a row that leaves the stacked layout with the focus on its toggle,
    // which the columns don't have, and the focus goes to the actions beside it.
    [Fact]
    public void ALayoutSwitchNeverChangesTheSelectionAndOnlyMovesTheFocusOffAToggleThatTheColumnsDoNotHave()
    {
        var rows = SourceTree.ReadCode(@"src\PodWin.App\InventoryRows.cs").ReplaceLineEndings("\n");
        var row = SourceTree.ReadCode(@"src\PodWin.App\Controls\InventoryRow.cs").ReplaceLineEndings("\n");

        foreach (var change in new[]
                 {
                     ".SelectedItem =", ".SelectedIndex =", ".SelectedItems", ".SelectedRanges", ".SelectRange(",
                     ".DeselectRange(", ".SelectAll(", ".DeselectAll(", ".Focus(", "FocusManager.TryFocus"
                 })
        {
            Assert.DoesNotContain(change, rows, StringComparison.Ordinal);
            Assert.DoesNotContain(change, row.Replace("?.Focus(toggle.FocusState)", "", StringComparison.Ordinal), StringComparison.Ordinal);
        }
        // The rows read the focus to find the row that holds the place, and the row moves it in one place only.
        Assert.Contains("FocusManager.GetFocusedElement(", rows, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(row, @"\.Focus\("));
        var columns = row[row.IndexOf("    internal void ShowColumns()", StringComparison.Ordinal)..];
        columns = columns[..columns.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("if (toggle!.FocusState != FocusState.Unfocused && Cell(StackedPlace.Actions) is { } actions)", columns, StringComparison.Ordinal);
        Assert.Contains("?.Focus(toggle.FocusState);", columns, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOpenRowStaysOpenOnlyWhileTheSameItemIsInTheList()
    {
        var rows = new ExpandedRows();
        rows.Set("one", true);
        rows.Set("two", true);
        rows.Set("two", false);
        rows.Keep(["one", "two"]);
        Assert.True(rows.Contains("one"));
        Assert.False(rows.Contains("two"));

        rows.Keep(["two"]);
        rows.Keep(["one", "two"]);
        Assert.False(rows.Contains("one"));
    }

    [Fact]
    public void RowsAreRecognizedByTheirFullIdentity()
    {
        var digest = "sha256:" + new string('a', 64);
        var sameStart = "sha256:" + new string('a', 63) + "b";
        InventoryRowIdentity Image(string id, string tag) => InventoryRowIdentity.For(
            new ImageListItem(new ImageSummary(id, "example/web", tag, "2 MB"), null, "", ""), LocalizationTests.English);
        InventoryRowIdentity Network(string id) => InventoryRowIdentity.For(
            new NetworkListItem("podwin", id, "bridge / local", []) { MoreAutomationId = "NetworkMore_x" },
            LocalizationTests.English);

        Assert.Equal(Image(digest, "latest"), Image(digest, "latest"));
        Assert.NotEqual(Image(digest, "latest").Key, Image(digest, "dev").Key);
        Assert.NotEqual(Image(digest, "latest").Key, Image(sameStart, "latest").Key);
        Assert.NotEqual(Network(new string('a', 64)).Key, Network(new string('a', 63) + "b").Key);
        Assert.Equal("More about example/web:latest", Image(digest, "latest").MoreName);
        Assert.Equal("ImagesRowMore_" + new string('a', 64), Image(digest, "latest").MoreAutomationId);
        Assert.Equal("More about podwin", Network("id").MoreName);
        var volume = InventoryRowIdentity.For(new VolumeListItem(new()
            {
                Name = "data",
                Driver = "local",
                Scope = "local",
                Mountpoint = "/data",
                Size = "1 MB",
                Availability = "",
                Group = "",
                Labels = "",
                Links = "",
                Status = ""
            }),
            LocalizationTests.English);
        Assert.Equal(("data", "More about data"), (volume.Key, volume.MoreName));
        Assert.StartsWith("VolumesRowMore_", volume.MoreAutomationId, StringComparison.Ordinal);
    }

    [Fact]
    public void TheUiHarnessExpectsStackedRowsAtTheSameWidths()
    {
        var function = System.Text.RegularExpressions.Regex.Match(
            HarnessSource.ReadSource(), @"(?ms)^function Test-StackedRowsExpected\b.*?^}").Value;
        foreach (var (header, width) in new[]
                 {
                     ("ImageInventoryHeader", InventoryRowLayout.ImagesColumnsWidth),
                     ("NetworksColumnName", InventoryRowLayout.NetworksColumnsWidth),
                     ("VolumeInventoryHeader", InventoryRowLayout.VolumesColumnsWidth)
                 })
            Assert.Contains($"{header} = {width}", function, StringComparison.Ordinal);
    }

    // Reading order follows the elements: name, identifier, actions. Everything else becomes a labeled detail.
    [Theory]
    [InlineData("Images", "ImageList", "ImageInventoryHeader", "Repository:Name,Tag:Subtitle,ShortId:SubtitleEnd,ActionsAutomationId:Actions")]
    [InlineData("Networks", "NetworksList", "NetworksColumnHeaders", "Name:Name,ShortId:Subtitle,CopyAutomationId:SubtitleEnd,ActionsAutomationId:Actions")]
    [InlineData("Volumes", "VolumeList", "VolumeInventoryHeader", "Name:Name,Mountpoint:Subtitle,ActionsCellAutomationId:Actions")]
    public void EachPageStacksItsNameIdentifierAndActionsInReadingOrder(
        string page, string list, string header, string expected)
    {
        var document = XDocument.Parse(SourceTree.Read($@"src\PodWin.App\{page}Page.xaml"));
        XElement Named(string name) => document.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == name);
        var row = Assert.Single(Named(list).Descendants(), element => element.Name.LocalName == "InventoryRow");
        var cells = row.Elements().Where(element => element.Name.LocalName != "Grid.ColumnDefinitions").ToArray();
        string? Place(XElement cell) => (string?)cell.Attributes().SingleOrDefault(a => a.Name.LocalName == "InventoryRow.Place");
        string Source(XElement cell) => ((string?)cell.Attribute("Text") ?? (string?)cell.Attribute("AutomationProperties.AutomationId"))!
            .Replace("{x:Bind ", "", StringComparison.Ordinal).TrimEnd('}');

        Assert.Equal(expected, string.Join(',', cells.Where(cell => Place(cell) is not null).Select(cell => $"{Source(cell)}:{Place(cell)}")));
        Assert.Contains(cells, cell => Place(cell) is null);
        Assert.All(cells, cell => Assert.Equal("Center", (string?)cell.Attribute("VerticalAlignment")));

        // The stacked layout hides the header itself, so no binding may show it again.
        Assert.Null(Named(header).Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.IsListVisible, Mode=OneWay}", (string?)Named(header).Parent!.Attribute("Visibility"));
        // Every detail is labeled with its column heading.
        var headings = Named(header).Elements(ui + "TextBlock").Select(Column).ToArray();
        Assert.All(cells.Where(cell => Place(cell) is null), cell => Assert.Contains(Column(cell), headings));

        var code = SourceTree.Read($@"src\PodWin.App\{page}Page.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains($"rows = new({header}, {list}, InventoryRowLayout.{page}ColumnsWidth,\n", code, StringComparison.Ordinal);
        Assert.Contains("uiSettings.TextScaleFactor);", code, StringComparison.Ordinal);

        static string Column(XElement cell) => (string?)cell.Attribute("Grid.Column") ?? "0";
    }
}
