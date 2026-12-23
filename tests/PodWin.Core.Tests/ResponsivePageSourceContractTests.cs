using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Embedded source contracts do not prove native layout or UIA visibility.
public sealed class ResponsivePageSourceContractTests
{
    private static readonly XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] sizeAttributes =
        ["Height", "MinHeight", "MaxHeight", "Width", "MinWidth", "MaxWidth"];
    [Fact]
    public void ImagesKeepCompactControlsAboveAFullHeightInventory()
    {
        var page = Load("Images");
        var layout = page.Root!.Elements(ui + "Grid").Single();
        Assert.Equal("ImagesLayout", (string?)layout.Attribute(xaml + "Name"));
        Assert.Equal(["Auto", "*"], RowHeights(layout));

        var viewport = Named(page, "ImagesControlsViewport");
        Assert.Equal(ui + "ScrollViewer", viewport.Name);
        Assert.Equal(layout, viewport.Parent);
        Assert.Equal("0", (string?)viewport.Attribute("Grid.Row"));
        Assert.Equal("Disabled", (string?)viewport.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal("Auto", (string?)viewport.Attribute("VerticalScrollMode"));
        Assert.Equal("Auto", (string?)viewport.Attribute("VerticalScrollBarVisibility"));
        var controls = Assert.Single(viewport.Elements(ui + "StackPanel"));
        Assert.Equal("{StaticResource PodWinSpaceMedium}", (string?)controls.Attribute("Spacing"));
        Assert.Equal(["ImagesToolbar", "ImagesSessionSwitchBar", "ImagesOutcomeBar", "ImagesActionStatus",
                "HumanSandboxTrialProgressHost", "ImagesPullPanel", "ImagesLoadPanel", "ImagesInventoryToolbar"],
            controls.Elements().Select(Key));
        Assert.Equal("Collapsed", (string?)Named(page, "HumanSandboxTrialProgressHost").Attribute("Visibility"));

        var search = Named(page, "ImagesSearch");
        Assert.Equal(controls.Elements().First(), search.Parent);
        var refresh = Named(page, "RefreshButton");
        Assert.Equal(search.Parent, refresh.Parent);
        Assert.Equal("ImagesRefreshButton", (string?)refresh.Attribute("AutomationProperties.AutomationId"));

        var pull = Named(page, "ImagesPullPanel");
        Assert.Equal(ui + "Border", pull.Name);
        Assert.Equal(controls, pull.Parent);
        Assert.Equal(
            "{x:Bind local:ImagesPage.ImagePullVisibility(ShowsImagePull, ViewModel.Pull.IsPulling), Mode=OneWay}",
            (string?)pull.Attribute("Visibility"));
        Assert.Empty(pull.Descendants(ui + "TextBox"));
        var toolbar = controls.Elements().Last();
        Assert.All(new[] { controls.Elements().First(), toolbar }, element => Assert.Equal("WrapRow", element.Name.LocalName));
        Assert.Equal("220", (string?)search.Attributes().Single(attribute => attribute.Name.LocalName == "WrapRow.FillFrom"));
        Assert.Equal(["ImagesSort", "ImagesDangling", "ImagesUsageInfo", "ImagesInventoryStatus"], toolbar.DescendantsAndSelf()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .OfType<string>());
        var toolbarStatus = Assert.Single(page.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesInventoryStatus");
        Assert.Equal("{x:Bind ViewModel.IsToolbarStatusVisible, Mode=OneWay}",
            (string?)toolbarStatus.Attribute("Visibility"));
        var pullStatus = Assert.Single(pull.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesPullInventoryStatus");
        Assert.Equal(pull, pullStatus.Ancestors().Single(element => element == pull));
        Assert.Equal("{x:Bind ViewModel.IsPullInventoryStatusVisible, Mode=OneWay}",
            (string?)pullStatus.Attribute("Visibility"));
        Assert.Equal("{x:Bind ViewModel.InventoryStatus, Mode=OneWay}",
            (string?)pullStatus.Attribute("Text"));
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesDetails");
        var actionStatus = Named(page, "ImagesActionStatus");
        Assert.Equal("Polite", LiveRegionSource.Announces(actionStatus));
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)actionStatus.Attribute("Style"));
        Assert.Equal("{x:Bind local:ImagesPage.VisibleWithText(ImagesActionStatus.Text), Mode=OneWay}",
            (string?)actionStatus.Attribute("Visibility"));
        // A result banner has its own frame. Only the running operation needs a card.
        foreach (var name in new[] { "ImagesPullPanel", "ImagesLoadPanel" })
        {
            var panel = Named(page, name);
            Assert.Null(panel.Attribute("Style"));
            var card = Assert.Single(panel.Descendants(ui + "Border"),
                element => (string?)element.Attribute("Style") == "{StaticResource PodWinCardStyle}");
            Assert.NotEmpty(card.Descendants(ui + "ProgressBar"));
            Assert.Empty(card.Descendants(ui + "InfoBar"));
        }
        Assert.DoesNotContain(page.Descendants(), element => element.Attribute("Margin") is not null);
        AssertNoSizeClampsOrLiteralAccessibleNames(page);

        var list = Named(page, "ImageList");
        Assert.Equal("1", (string?)list.Attribute("Grid.Row"));
        var results = Named(page, "ImagesInventoryResults");
        Assert.Equal(layout, results.Parent);
        Assert.Equal(results, list.Parent);
        Assert.DoesNotContain(list.Ancestors(), element =>
            element.Name == ui + "ScrollViewer" || element.Name == ui + "StackPanel");
        var emptyState = Assert.Single(layout.Elements(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesEmptyState");
        Assert.Equal("1", (string?)emptyState.Attribute("Grid.Row"));
        Assert.Equal("{x:Bind ViewModel.IsEmptyStateVisible, Mode=OneWay}",
            (string?)emptyState.Attribute("Visibility"));

        var pullOpen = Named(page, "ImagesPullOpenButton");
        Assert.Equal("ImagesPullOpenButton", (string?)pullOpen.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind ViewModel.Pull.OpenButtonText, Mode=OneWay}",
            (string?)pullOpen.Attribute("AutomationProperties.Name"));
        var pullLabel = Assert.Single(pullOpen.Descendants(ui + "TextBlock"));
        Assert.Equal("{x:Bind ViewModel.Pull.OpenButtonText, Mode=OneWay}",
            (string?)pullLabel.Attribute("Text"));
    }

    [Theory]
    [InlineData("Images", "ImagesControlsViewport", "ImagesLayout")]
    [InlineData("Networks", "NetworksHeaderViewport", "NetworksLayout")]
    [InlineData("Volumes", "VolumesControlsViewport", "VolumesLayout")]
    [InlineData("Containers", "ContainersControlsViewport", "ContainersLayout")]
    public void AutoRowControlViewportsAreBoundedByTheirLayout(string pageName, string viewportName, string layoutName)
    {
        var page = Load(pageName);
        var viewport = Named(page, viewportName);
        var layout = Named(page, layoutName);
        Assert.Equal(layout, viewport.Parent);
        Assert.Equal("Auto", RowHeights(layout)[int.Parse((string?)viewport.Attribute("Grid.Row") ?? "0",
            System.Globalization.CultureInfo.InvariantCulture)]);
        var code = SourceTree.Read($@"src\PodWin.App\{pageName}Page.xaml.cs");
        if (pageName == "Containers")
        {
            var pageViewport = Named(page, "ContainersPageViewport");
            Assert.Equal(ui + "ScrollViewer", pageViewport.Name);
            Assert.Equal(layout, pageViewport.Element(ui + "Grid"));
            Assert.Equal(ui + "Border", viewport.Name);
            Assert.Contains("ContainersHeightBudgetCalculator.Calculate(", code, StringComparison.Ordinal);
            Assert.Contains("ContainerStatusPanel.ActualHeight,", code, StringComparison.Ordinal);
            Assert.Contains("ContainersLayout.RowSpacing,", code, StringComparison.Ordinal);
            Assert.Contains("ContainersLayout.Height = budget.ContentHeight", code, StringComparison.Ordinal);
            Assert.Contains("ContainerSelectionViewport.MaxHeight = budget.SelectionViewportMaxHeight",
                code, StringComparison.Ordinal);
        }
        else if (pageName == "Images")
        {
            var images = code.ReplaceLineEndings("\n");
            Assert.Contains("ImagesLayout.SizeChanged += (_, _) => UpdateImagesControlsCap();", images,
                StringComparison.Ordinal);
            Assert.Contains("ImagesLayout.ActualHeight, uiSettings.TextScaleFactor, rows.IsStacked, ImagesOutcomeBar.MeasureSpace()",
                images, StringComparison.Ordinal);
        }
        else
            Assert.Contains($"BoundedViewport.Attach({viewportName}, {layoutName});", code,
                StringComparison.Ordinal);
    }
    [Theory]
    [InlineData("Environment")]
    [InlineData("Settings")]
    [InlineData("AgentSandboxes")]
    public void ScrollingPagesHaveOneBoundedRootViewport(string pageName)
    {
        var page = Load(pageName);
        var viewport = Assert.Single(ContentChildren(page.Root!));
        Assert.Equal("ScrollViewer", viewport.Name.LocalName);
        Assert.True((string?)viewport.Attribute("VerticalScrollBarVisibility") is null or "Auto");
        Assert.True((string?)viewport.Attribute("HorizontalScrollBarVisibility") is null or "Disabled");
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("TextWrapping") == "NoWrap");
        // MaxWidth is the intentional reading-column cap, which stays inside a stretch Grid.
        Assert.DoesNotContain(page.Descendants(), element =>
            element.Name.LocalName is not ("RowDefinition" or "ColumnDefinition" or "ProgressRing")
            && element.Attributes().Any(attribute =>
                attribute.Name.LocalName != "MaxWidth" && sizeAttributes.Contains(attribute.Name.LocalName)));
    }

    [Fact]
    public void AgentSandboxesRegistryHeadingPrecedesItsEmptyState()
    {
        var page = Load("AgentSandboxes");
        var emptyState = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
            "AgentSandboxesEmptyState");
        var registryHeading = Assert.Single(page.Descendants(ui + "TextBlock"), element =>
            (string?)element.Attribute(xaml + "Uid") == "AgentSandboxesRegistryHeading");
        var scope = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentSandboxesPolicyQualifier");
        var children = emptyState.Parent!.Elements().ToList();
        var registryContainer = registryHeading.Ancestors().First(
            ancestor => ancestor.Parent == emptyState.Parent);
        var scopeContainer = scope.Ancestors().First(
            ancestor => ancestor.Parent == emptyState.Parent);

        Assert.Equal(emptyState.Parent, registryContainer.Parent);
        Assert.True(children.IndexOf(registryContainer) < children.IndexOf(emptyState));
        Assert.True(children.IndexOf(emptyState) < children.IndexOf(scopeContainer));
    }

    // At narrow widths the actions of the connection card stack under the heading, and at wide widths they stand beside it. The
    // status is not part of that: it stands in the heading's WrapRow and wraps by itself, so no state moves it.
    [Fact]
    public void AgentSandboxesConnectionActionsStackUnderTheHeadingAtNarrowWidthsAndNoStateMovesTheStatus()
    {
        var page = Load("AgentSandboxes");
        var narrow = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "NarrowConnection");
        var wide = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "WideConnection");
        static string? Set(XElement state, string target) => (string?)Assert.Single(state.Descendants(), element =>
            (string?)element.Attribute("Target") == target).Attribute("Value");

        Assert.Equal("1", Set(narrow, "AgentConnectionActions.(Grid.Row)"));
        Assert.Equal("0", Set(narrow, "AgentConnectionActions.(Grid.Column)"));
        Assert.Equal("2", Set(narrow, "AgentConnectionActions.(Grid.ColumnSpan)"));
        Assert.Equal("0", Set(wide, "AgentConnectionActions.(Grid.Row)"));
        Assert.Equal("1", Set(wide, "AgentConnectionActions.(Grid.Column)"));
        Assert.Equal("1", Set(wide, "AgentConnectionActions.(Grid.ColumnSpan)"));
        Assert.DoesNotContain(
            narrow.Descendants().Concat(wide.Descendants()),
            element => ((string?)element.Attribute("Target") ?? "").StartsWith("AgentMcpBadgeContainer.", StringComparison.Ordinal));
    }

    [Fact]
    public void AboutLinksCanWrapWithinTheirColumnAtEnlargedTextScale()
    {
        var about = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "AboutSection.xaml"));
        var links = about.Descendants(ui + "HyperlinkButton").ToArray();

        Assert.NotEmpty(links);
        Assert.All(links, link =>
        {
            Assert.Equal("0", (string?)link.Attribute("MinWidth"));
            Assert.Equal("Left", (string?)link.Attribute("HorizontalAlignment"));
            var template = (string?)link.Attribute("ContentTemplate");
            if (template is not null)
            {
                Assert.Equal("{StaticResource PodWinWrappedButtonContentTemplate}", template);
            }
            else
            {
                var label = Assert.Single(link.Descendants(ui + "TextBlock"));
                Assert.Equal("Wrap", (string?)label.Attribute("TextWrapping"));
            }
        });
    }

    [Fact]
    public void ContainerCountAndStatusesStayOutsideTheBoundedToolbarViewport()
    {
        var page = Load("Containers");
        var layout = Named(page, "ContainersLayout");
        Assert.Equal(["Auto", "Auto", "*"], RowHeights(layout));

        var viewport = Named(page, "ContainersControlsViewport");
        Assert.Equal("0", (string?)viewport.Attribute("Grid.Row"));
        Assert.Equal("ContainersControlsViewport",
            (string?)viewport.Attribute("AutomationProperties.AutomationId"));
        Assert.DoesNotContain(viewport.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") is "ItemCount" or "InventoryStatus" or "ActionStatus");

        var status = Named(page, "ContainerStatusPanel");
        Assert.Equal(layout, status.Parent);
        Assert.Equal("1", (string?)status.Attribute("Grid.Row"));
        Assert.All(["ItemCount", "InventoryStatus", "ActionStatus"], name =>
            Assert.Contains(Named(page, name).Ancestors(), ancestor => ancestor == status));
        var list = Named(page, "ContainerList");
        Assert.DoesNotContain(status.Ancestors(), ancestor => ancestor == list);
        var itemTemplate = list.Descendants(ui + "DataTemplate").Single();
        Assert.Equal(ui + "Grid", Assert.Single(ContentChildren(itemTemplate)).Name);
        Assert.Contains(itemTemplate.Descendants(ui + "Button"), button =>
            (string?)button.Attribute("AutomationProperties.AutomationId") ==
            "{x:Bind local:ContainerRowText.DetailsId(Id)}");
        Assert.Contains(itemTemplate.Descendants(ui + "Button"), button =>
            (string?)button.Attribute("AutomationProperties.AutomationId") ==
            "{x:Bind local:ContainerRowText.ActionsId(Id)}");
        Assert.Equal("2", (string?)Named(page, "ContainerContentLayout").Attribute("Grid.Row"));

        var code = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs");
        Assert.Contains("FrameworkElementAutomationPeer", code, StringComparison.Ordinal);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", code,
            StringComparison.Ordinal);
        Assert.Contains("UpdateLayout();", code, StringComparison.Ordinal);
        Assert.Contains(
            "AutomationProperties.SetAutomationId(args.ItemContainer,", code,
            StringComparison.Ordinal);
        Assert.Contains("ContainerRowText.ItemId(row.Id)", code, StringComparison.Ordinal);
        Assert.Contains("!args.InRecycleQueue && args.Item is ContainerSummary row", code,
            StringComparison.Ordinal);
        Assert.Contains("ContainerList.ItemsSource = displayedRows;", code);
        Assert.Contains("displayedRows.ResetFrom(ViewModel.Items);", code);
        Assert.Contains("RestoreFocusedRow", code, StringComparison.Ordinal);
        Assert.Contains("FocusManager.GetFocusedElement", code, StringComparison.Ordinal);
        Assert.Contains("nameof(ViewModel.SearchText)", code);
        Assert.Contains("nameof(ViewModel.OnlyRunning)", code);
        Assert.Contains("nameof(ViewModel.SortIndex)", code);
        Assert.Contains("QueueFilteredListPositionReset();", code);
        Assert.Contains("DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low", code);
        Assert.Contains("ContainerList.ScrollIntoView(ViewModel.Items[0]);", code);
        var collection = SourceTree.Read(@"src\PodWin.App\ResettableObservableCollection.cs");
        Assert.Contains("NotifyCollectionChangedAction.Reset", collection);
        Assert.Contains("Items.Add(item);", collection);
        Assert.Single(Regex.Matches(collection, @"OnCollectionChanged"));
        Assert.Contains("Count == items.Count", collection, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(Items[index], items[index])", collection, StringComparison.Ordinal);
    }

    [Fact]
    public void NetworksHeaderAndListShareBoundedRows()
    {
        var page = Load("Networks");
        var root = Assert.Single(ContentChildren(page.Root!));
        Assert.Equal("Grid", root.Name.LocalName);
        Assert.Equal(["Auto", "*"], RowHeights(root));
        var header = Named(page, "NetworksHeaderViewport");
        Assert.Equal("ScrollViewer", header.Name.LocalName);
        Assert.Same(root, header.Parent);
        Assert.Equal("0", (string?)header.Attribute("Grid.Row"));
        Assert.Equal("Auto", (string?)header.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)header.Attribute("HorizontalScrollBarVisibility"));
        var list = Assert.Single(page.Descendants(ui + "ListView"));
        Assert.Equal("1", (string?)list.Attribute("Grid.Row"));
        var results = Named(page, "NetworksResults");
        Assert.Same(root, results.Parent);
        Assert.Same(results, list.Parent);
        Assert.DoesNotContain(list.Ancestors(), ancestor => ancestor.Name.LocalName is "ScrollViewer" or "StackPanel");
        Assert.DoesNotContain(list.Descendants(), element => element.Name.LocalName == "ListView.Header");
        Assert.DoesNotContain(page.Descendants(ui + "Expander"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "NetworksDetails");
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") is "NetworksReferenceNote" or "NetworksMutationNote");
        var emptyState = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "NetworksEmptyState");
        Assert.Equal("1", (string?)emptyState.Attribute("Grid.Row"));
        Assert.Equal("NetworksEmptyStateTitle", (string?)emptyState.Attribute("TitleAutomationId"));
    }

    [Theory]
    [InlineData("Containers")]
    public void InventoryPagesKeepAStarRowAndWrap(string pageName)
    {
        var page = Load(pageName);
        var root = Assert.Single(ContentChildren(page.Root!));
        var layout = pageName == "Containers" ? Named(page, "ContainersLayout") : root;
        Assert.Equal(pageName == "Containers" ? "ScrollViewer" : "Grid", root.Name.LocalName);
        Assert.Contains(RowHeights(layout), height => height is "*" or "3*");
        Assert.DoesNotContain(page.Descendants(), element => (string?)element.Attribute("TextWrapping") == "NoWrap");
    }

    [Fact]
    public void NetworksPinsAlignedSingleLineColumnHeadersOutsideTheListScrollViewer()
    {
        var page = Load("Networks");
        var results = Named(page, "NetworksResults");
        var headers = Named(page, "NetworksColumnHeaders");
        var list = Named(page, "NetworksList");
        Assert.Same(results, headers.Parent);
        Assert.Empty(headers.Ancestors(ui + "ListView"));
        var itemGrid = list.Descendants().Single(grid => grid.Name.LocalName == "InventoryRow" &&
            (string?)grid.Attribute("Padding") == "{StaticResource PodWinListRowPadding}");
        Assert.Equal(ColumnWidths(headers), ColumnWidths(itemGrid));
        Assert.Equal(["NetworksColumnName", "NetworksColumnDriverScope", "NetworksColumnId",
            "NetworksColumnEndpoints", "NetworksColumnActions"], headers.Elements()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .Where(id => id is not null));
        var cells = itemGrid.Elements().Where(element => element.Name.LocalName is not "Grid.ColumnDefinitions");
        Assert.All(cells.Where(element => element.Name.LocalName == "TextBlock"),
            cell =>
            {
                Assert.Equal("1", (string?)cell.Attribute("MaxLines"));
                Assert.NotNull(cell.Attribute("ToolTipService.ToolTip"));
            });
    }

    [Fact]
    public void InventoryHeadersAreListSiblingsAndSharePageOwnedColumnResources()
    {
        var cases = new[]
        {
            new
            {
                Page = "Images", Results = "ImagesInventoryResults", Header = "ImageInventoryHeader",
                List = "ImageList",
                Widths = new[]
                {
                    "PodWinImageRepositoryColumnWidth", "PodWinImageTagColumnWidth",
                    "PodWinImageIdColumnWidth", "PodWinImageCreatedColumnWidth",
                    "PodWinImageSizeColumnWidth", "PodWinImageUsageColumnWidth",
                    "PodWinImageActionsColumnWidth"
                }
            },
            new
            {
                Page = "Containers", Results = "ContainerInventoryTable", Header = "ContainerInventoryHeader",
                List = "ContainerList",
                Widths = new[]
                {
                    "PodWinContainerNameColumnWidth", "PodWinContainerStateColumnWidth",
                    "PodWinContainerPortsColumnWidth", "PodWinContainerActionsColumnWidth"
                }
            },
            new
            {
                Page = "Volumes", Results = "VolumesInventoryResults", Header = "VolumeInventoryHeader",
                List = "VolumeList",
                Widths = new[]
                {
                    "PodWinVolumeNameColumnWidth", "PodWinVolumeDriverColumnWidth",
                    "PodWinVolumeScopeColumnWidth", "PodWinVolumeMountpointColumnWidth",
                    "PodWinVolumeSizeColumnWidth", "PodWinVolumeActionsColumnWidth"
                }
            }
        };

        foreach (var expected in cases)
        {
            var page = Load(expected.Page);
            var results = Named(page, expected.Results);
            var header = Named(page, expected.Header);
            var list = Named(page, expected.List);

            Assert.Same(results, header.Parent);
            Assert.Same(results, list.Parent);
            Assert.Equal(["Auto", "*"], RowHeights(results));
            Assert.Equal("0", (string?)header.Attribute("Grid.Row"));
            Assert.Equal("1", (string?)list.Attribute("Grid.Row"));
            Assert.Equal(expected.Header, (string?)header.Attribute("AutomationProperties.AutomationId"));
            Assert.Equal((string?)list.Attribute("Visibility"), (string?)header.Attribute("Visibility"));
            Assert.Equal("{x:Bind ViewModel.IsListVisible, Mode=OneWay}",
                (string?)list.Attribute("Visibility") ?? (string?)results.Attribute("Visibility"));
            Assert.Null(list.Element(ui + "ListView.Header"));
            Assert.DoesNotContain(list.Ancestors(ui + "ScrollViewer"), ancestor =>
                (string?)ancestor.Attribute(xaml + "Name") != "ContainersPageViewport");
            Assert.Single(list.Descendants(ui + "ItemsStackPanel"));
            var padding = Assert.Single(list.Descendants(ui + "Setter"), setter =>
                (string?)setter.Attribute("Property") == "Padding");
            Assert.Equal("{StaticResource PodWinNoPadding}", (string?)padding.Attribute("Value"));

            var resources = page.Root!.Element(ui + "Page.Resources")!
                .Elements(ui + "GridLength")
                .ToDictionary(resource => (string)resource.Attribute(xaml + "Key")!,
                    resource => resource.Value.Trim(), StringComparer.Ordinal);
            Assert.All(expected.Widths, key =>
            {
                if (key == "PodWinVolumeActionsColumnWidth")
                {
                    Assert.DoesNotContain(key, resources.Keys);
                    var sharedResources = XDocument.Load(Path.Combine(
                        SourceTree.Root(), "src", "PodWin.App", "Styles", "DesignResources.xaml"));
                    var sharedWidth = Assert.Single(sharedResources.Root!.Elements(), element =>
                        (string?)element.Attribute(xaml + "Key") == key);
                    Assert.Equal("GridLength", sharedWidth.Name.LocalName);
                    Assert.Equal("Auto", sharedWidth.Value.Trim());
                }
                else
                {
                    Assert.Contains(key, resources.Keys);
                }
            });
            var shared = expected.Widths.Select(key => "{StaticResource " + key + "}").ToArray();
            Assert.Equal(shared, ColumnWidths(header));
            var rowGrid = list.Descendants().Single(grid => grid.Name.LocalName is "Grid" or "InventoryRow" &&
                ColumnWidths(grid).Length == expected.Widths.Length &&
                ColumnWidths(grid).SequenceEqual(shared, StringComparer.Ordinal));
            Assert.Equal(shared, ColumnWidths(rowGrid));

            var code = SourceTree.Read($@"src\PodWin.App\{expected.Page}Page.xaml.cs");
            Assert.Contains($"InventoryColumnHeaders.Attach({expected.Header}, {expected.List});", code,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ImageUnknownUsageIsAOneLineExplainedPill()
    {
        var list = Named(Load("Images"), "ImageList");
        var pill = Assert.Single(list.Descendants(ui + "Border"), element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinPillStyle}");
        Assert.Equal("{x:Bind local:ImagesPage.UnknownUsageVisibility(IsUsageUnknown)}",
            (string?)pill.Parent!.Attribute("Visibility"));
        Assert.Equal("{x:Bind UsageHelp}", (string?)pill.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind UsageHelp}", (string?)pill.Attribute("AutomationProperties.HelpText"));
        var text = Assert.Single(pill.Descendants(ui + "TextBlock"));
        Assert.Equal("1", (string?)text.Attribute("MaxLines"));
        Assert.Equal("CharacterEllipsis", (string?)text.Attribute("TextTrimming"));
        Assert.Equal("{x:Bind UsageAutomationId}", (string?)text.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind UsageHelp}", (string?)text.Attribute("AutomationProperties.HelpText"));
    }

    private static string?[] ColumnWidths(XElement grid) => grid.Elements(ui + "Grid.ColumnDefinitions")
        .Elements().Select(element => (string?)element.Attribute("Width")).ToArray();

    [Fact]
    public void ContainersResponsiveStatesBelongToThePageContent()
    {
        var page = Load("Containers");
        var directContent = Assert.Single(page.Root!.Elements(),
            element => element.Name != ui + "Page.Resources");
        var stateGroups = Assert.Single(directContent.Elements(ui + "VisualStateManager.VisualStateGroups"));
        var stateNames = stateGroups.Descendants(ui + "VisualState")
            .Select(state => (string?)state.Attribute(xaml + "Name"))
            .ToArray();

        Assert.Contains("WideContainers", stateNames);
        Assert.Contains("NarrowContainers", stateNames);
    }

    [Fact]
    public void ContainersSelectionPaneSitsBesideTheInventory()
    {
        var page = Load("Containers");
        var layout = Named(page, "ContainerContentLayout");
        var table = Named(page, "ContainerInventoryTable");
        var list = Named(page, "ContainerList");
        var pane = Named(page, "ContainerSelectionPane");
        Assert.Equal(layout, pane.Parent);
        Assert.Equal(layout, table.Parent);
        Assert.Equal(table, list.Parent);
        Assert.Equal("1", (string?)pane.Attribute("Grid.Row"));
        Assert.Null(pane.Attribute("Padding"));

        var wide = page.Descendants(ui + "VisualState").Single(state =>
            (string?)state.Attribute(xaml + "Name") == "WideContainers");
        var setters = wide.Descendants(ui + "Setter").ToDictionary(
            setter => (string?)setter.Attribute("Target") ?? string.Empty,
            setter => (string?)setter.Attribute("Value") ?? string.Empty);
        Assert.Equal("0", setters["ContainerSelectionPane.(Grid.Row)"]);
        Assert.Equal("1", setters["ContainerSelectionPane.(Grid.Column)"]);
        Assert.Equal("{StaticResource PodWinInspectorPaneWidth}", setters["ContainerSelectionPane.Width"]);
        Assert.DoesNotContain(setters.Keys, key => key.EndsWith(".Orientation", StringComparison.Ordinal));

        var actions = Named(page, "ContainerSelectionActions");
        var viewport = Named(page, "ContainerSelectionViewport");
        Assert.Equal(pane, viewport.Parent);
        Assert.Equal(ui + "ScrollViewer", viewport.Name);
        Assert.Contains(actions.Ancestors(), ancestor => ancestor == viewport);
        var target = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerSelectionTarget");
        Assert.Contains(target.Ancestors(), ancestor => ancestor == Named(page, "ContainerSelectionStack"));
        Assert.Equal("{StaticResource PodWinInspectorPaneWidth}", (string?)target.Attribute("MaxWidth"));
        Assert.Equal("Collapsed", (string?)target.Attribute("Visibility"));
        var compactStackChildren = target.Parent!.Elements().ToList();
        Assert.True(compactStackChildren.IndexOf(target) < compactStackChildren.IndexOf(actions));
        var toolbar = Named(page, "ContainerToolbar");
        var resourceActions = Named(page, "ContainerResourceUsageActions");
        Assert.Same(toolbar, resourceActions.Parent);
        Assert.Equal("4", (string?)resourceActions.Attribute("Grid.Column"));

        var narrow = page.Descendants(ui + "VisualState").Single(state =>
            (string?)state.Attribute(xaml + "Name") == "NarrowContainers");
        var narrowSetters = narrow.Descendants(ui + "Setter").ToDictionary(
            setter => (string?)setter.Attribute("Target") ?? string.Empty,
            setter => (string?)setter.Attribute("Value") ?? string.Empty);
        var resources = XDocument.Parse(
            SourceTree.Read(@"src\PodWin.App\Styles\DesignResources.xaml"));
        Assert.DoesNotContain(resources.Descendants(xaml + "Double"),
            resource => (string?)resource.Attribute(xaml + "Key") == "PodWinCommandControlHeight");
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["ContainerToolbar.RowSpacing"] = "{StaticResource PodWinSpaceSmall}",
                ["ContainerFilter.(Grid.ColumnSpan)"] = "3",
                ["ContainerOnlyRunning.(Grid.Row)"] = "1",
                ["ContainerOnlyRunning.(Grid.Column)"] = "0",
                ["ContainerSort.(Grid.Row)"] = "1",
                ["ContainerSort.(Grid.Column)"] = "3",
                ["ContainerSort.(Grid.ColumnSpan)"] = "1",
                ["ContainerSort.HorizontalAlignment"] = "Right",
                ["ContainerResourceUsageActions.(Grid.Row)"] = "2",
                ["ContainerResourceUsageActions.(Grid.Column)"] = "0",
                ["ContainerResourceUsageActions.(Grid.ColumnSpan)"] = "5",
                ["ContainerResourceUsageActions.HorizontalAlignment"] = "Right",
            },
            narrowSetters);
        Assert.DoesNotContain(wide.Descendants(ui + "Setter"), setter =>
            ((string?)setter.Attribute("Target") ?? string.Empty).StartsWith("ContainerToolbar", StringComparison.Ordinal)
            || ((string?)setter.Attribute("Target") ?? string.Empty).StartsWith("ContainerFilter", StringComparison.Ordinal)
            || ((string?)setter.Attribute("Target") ?? string.Empty).StartsWith("ContainerSort", StringComparison.Ordinal)
            || ((string?)setter.Attribute("Target") ?? string.Empty).StartsWith("ContainerOnlyRunning", StringComparison.Ordinal));

        var code = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs");
        Assert.Contains("MinListHeight", code, StringComparison.Ordinal);
        Assert.Contains("ContainersHeightBudgetCalculator.Calculate", code, StringComparison.Ordinal);
        Assert.Contains("TextScaleFactor", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerSelectionTarget.Visibility", code, StringComparison.Ordinal);

        Assert.Contains("ContainerSelectionViewport.ChangeView(null, 0, null, true);", code, StringComparison.Ordinal);
        Assert.Contains("ContainerSingleSelectionIdentity.StartBringIntoView", code, StringComparison.Ordinal);
        Assert.Matches(
            @"if\s*\(realizeDecision\.BringAnchorIntoView && targetRow is not null\)\s*\{\s*" +
            @"\/\/ Realize only an off-screen anchor\.[^}]+ContainerList\.ScrollIntoView\(targetRow\);",
            code);
        Assert.DoesNotContain(
            "ContainerList.ScrollIntoView(targetRow);",
            Regex.Replace(
                code,
                @"if\s*\(realizeDecision\.BringAnchorIntoView && targetRow is not null\)\s*\{.*?\}\s*",
                string.Empty,
                RegexOptions.Singleline),
            StringComparison.Ordinal);
        Assert.Equal(
            2,
            Regex.Count(
                code,
                @"restore\.Decide\(\s*" +
                @"offset\.Value,\s*viewport\.ScrollableHeight,\s*anchorViewportTop,\s*" +
                @"(?:null|anchorContentTop),\s*" +
                @"targetRow is not null,\s*" +
                @"targetRow is not null && ContainerList\.ContainerFromItem\(targetRow\) is not null\s*\)",
                RegexOptions.Singleline));
        Assert.Matches(
            @"AddHandler\(\s*UIElement\.PointerPressedEvent,\s*" +
            @"new PointerEventHandler\(MarkRefreshInteraction\),\s*true\);",
            code);
        Assert.Matches(
            @"AddHandler\(\s*UIElement\.PointerWheelChangedEvent,\s*" +
            @"new PointerEventHandler\(MarkRefreshInteraction\),\s*true\);",
            code);
        Assert.Matches(
            @"AddHandler\(\s*UIElement\.KeyDownEvent,\s*" +
            @"new KeyEventHandler\(MarkRefreshInteraction\),\s*true\);",
            code);
        Assert.Matches(
            @"private void MarkRefreshInteraction\(object sender, RoutedEventArgs e\)\s*\{\s*" +
            @"refreshRestore\?\.MarkUserInteraction\(\);\s*" +
            @"staleRevealState\.MarkUserInteraction\(\);\s*\}",
            code);
        Assert.Matches(
            @"void ViewChanged\(object\? sender, ScrollViewerViewChangedEventArgs args\)\s*\{\s*" +
            @"if\s*\(refreshRestore is \{ \} restore\)\s*" +
            @"restore\.ObserveViewChange\(args\.IsIntermediate\);\s*\}",
            code);
        Assert.Matches(
            @"if\s*\(decision\.RestoreFocus && targetRow is not null\)\s*" +
            @"DispatcherQueue\.TryEnqueue\(DispatcherQueuePriority\.Low,\s*" +
            @"\(\) => RestoreFocusedRow\(targetRow\)\);",
            code);
        Assert.Matches(
            @"DispatcherQueue\.TryEnqueue\(DispatcherQueuePriority\.Low,\s*\(\) =>\s*AppShutdown\.Run\(this,\s*\(\) =>\s*\{\s*" +
            @"if\s*\(!InventoryRefreshRestore\.ShouldBringSelectionIntoView\(" +
            @"IsLoaded,\s*ViewModel\.HasSingleSelection\)\)\s*return;",
            code);
        Assert.Contains("var paneChrome = ContainerSelectionPane.Padding.Top", code, StringComparison.Ordinal);
        Assert.Contains("ContainerInventoryHeader.ActualHeight", code, StringComparison.Ordinal);
        Assert.Contains("ContainerContentLayout.RowSpacing", code, StringComparison.Ordinal);
        Assert.Contains("DesiredSize", code, StringComparison.Ordinal);
        Assert.Contains("var viewport = FindDescendant<ScrollViewer>(ContainerList);", code, StringComparison.Ordinal);
        Assert.Contains("var offset = viewport?.VerticalOffset;", code, StringComparison.Ordinal);
        Assert.Contains("ContainerList.SelectedItems.OfType<ContainerSummary>().FirstOrDefault()", code,
            StringComparison.Ordinal);
        Assert.Contains("InventoryRefreshRestore", code, StringComparison.Ordinal);
        Assert.Contains("restore.Decide(", code, StringComparison.Ordinal);
        Assert.Contains("TransformToVisual(viewport)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("if (!IsLoaded || refreshUserInteracted || viewport is null", code,
            StringComparison.Ordinal);
        Assert.Contains("viewport.ChangeView(null, target, null, true);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerToolbarHoldsAllActionsInOneWideRow()
    {
        var page = Load("Containers");
        var toolbar = Named(page, "ContainerToolbar");
        Assert.Equal(["Auto", "Auto", "Auto"], RowHeights(toolbar));
        Assert.Equal(["*", "Auto", "Auto", "Auto", "Auto"],
            toolbar.Elements(ui + "Grid.ColumnDefinitions").Elements().Select(column => column.Attribute("Width")?.Value));
        var controls = ContentChildren(toolbar).ToList();
        Assert.Equal(
            ["ContainerFilter", "ContainerOnlyRunning", "ContainerSort", "RefreshButton",
                "ContainerResourceUsageActions"],
            controls.Select(control => (string?)control.Attribute(xaml + "Name")));
        Assert.Equal(["0", "1", "2", "3", "4"],
            controls.Select(control => (string?)control.Attribute("Grid.Column") ?? "0"));
        Assert.All(controls, control => Assert.Null(control.Attribute("Grid.Row")));
        Assert.Equal("Right", (string?)Named(page, "RefreshButton").Attribute("HorizontalAlignment"));
    }

    [Fact]
    public void VolumesToolbarReflowsAtTextScaleInsteadOfCollapsingItsSearchEditor()
    {
        var page = Load("Volumes");
        var state = page.Descendants(ui + "VisualState").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "NarrowVolumes");
        var setters = state.Descendants(ui + "Setter").ToDictionary(
            setter => (string?)setter.Attribute("Target") ?? "",
            setter => (string?)setter.Attribute("Value") ?? "");
        Assert.Equal("3", setters["VolumesSearch.(Grid.ColumnSpan)"]);
        Assert.Equal("1", setters["VolumesSort.(Grid.Row)"]);
        Assert.Equal("1", setters["RefreshButton.(Grid.Row)"]);

        var code = SourceTree.Read(@"src\PodWin.App\VolumesPage.xaml.cs");
        Assert.Contains("WideContentWidth * Math.Max(1, uiSettings.TextScaleFactor)", code,
            StringComparison.Ordinal);
        Assert.Contains("VisualStateManager.GoToState", code, StringComparison.Ordinal);
    }

    [Fact]
    public void VolumesRowActionsCellFillsItsColumnAndKeepsMoreTrailing()
    {
        var page = Load("Volumes");
        var actionCell = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "VolumesRowActionsCell");
        var rowGrid = Assert.IsType<XElement>(actionCell.Parent);
        var actionColumn = rowGrid.Element(ui + "Grid.ColumnDefinitions")!.Elements().ElementAt(5);
        Assert.Equal((string?)actionColumn.Attribute("MinWidth"),
            (string?)actionCell.Attribute("MinWidth"));
        Assert.Equal("{StaticResource PodWinVolumeActionsColumnMinWidth}",
            (string?)actionCell.Attribute("MinWidth"));
        Assert.Equal("Stretch", (string?)actionCell.Attribute("HorizontalAlignment"));

        var columns = actionCell.Element(ui + "Grid.ColumnDefinitions")!.Elements().ToArray();
        Assert.Equal(["Auto", "*", "Auto"], columns.Select(column => (string?)column.Attribute("Width")));
        var details = Assert.Single(actionCell.Elements(ui + "Button"), button =>
            (string?)button.Attribute(xaml + "Uid") == "VolumesRowDetails");
        var actions = Assert.Single(actionCell.Elements(ui + "Button"), button =>
            (string?)button.Attribute(xaml + "Uid") == "VolumesRowActions");
        Assert.Equal("0", (string?)details.Attribute("Grid.Column") ?? "0");
        Assert.Equal("2", (string?)actions.Attribute("Grid.Column"));
    }

    [Theory]
    [InlineData("Settings", "SettingsDistributionDetails")]
    [InlineData("Settings", "SettingsSandboxDetails")]
    [InlineData("Settings", "SettingsPrivacyDetails")]
    [InlineData("Settings", "SettingsAboutDetails")]
    public void SecondarySectionsStartCollapsedAndStretchWithThePage(string pageName, string id)
    {
        var section = Load(pageName).Descendants(ui + "Expander").Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == id);
        Assert.Equal("False", (string?)section.Attribute("IsExpanded"));
        Assert.Equal("Stretch", (string?)section.Attribute("HorizontalAlignment"));
        Assert.Equal("Stretch", (string?)section.Attribute("HorizontalContentAlignment"));
        var header = section.Element(ui + "Expander.Header");
        Assert.NotNull(header);
        Assert.Equal("{StaticResource PodWinSettingsIconStyle}",
            (string?)header!.Descendants(ui + "FontIcon").Single().Attribute("Style"));
        Assert.Equal(id + "Title",
            (string?)header.Descendants(ui + "TextBlock").Single().Attribute(xaml + "Uid"));
    }

    [Fact]
    public void SettingsExpandersBringTheirExpandedContentIntoViewAfterLayout()
    {
        var page = Load("Settings");
        var sections = page.Descendants(ui + "Expander").ToArray();
        Assert.NotEmpty(sections);
        Assert.All(sections, section =>
            Assert.Equal("SettingsSection_Expanding", (string?)section.Attribute("Expanding")));
        var code = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs");
        Assert.Contains("DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low", code,
            StringComparison.Ordinal);
        Assert.Contains("section.IsExpanded", code, StringComparison.Ordinal);
        Assert.Contains("QueueExpandedSectionIntoView(section, remainingAttempts - 1)", code,
            StringComparison.Ordinal);
        Assert.Contains("DispatcherQueuePriority.Low,", code, StringComparison.Ordinal);
        Assert.Contains("QueueAboutExpansionTargetIntoView()", code, StringComparison.Ordinal);
        Assert.Contains("Stopwatch.StartNew()", code, StringComparison.Ordinal);
        Assert.Contains("DispatcherTimer", code, StringComparison.Ordinal);
        Assert.DoesNotContain("CompositionTarget.Rendering", code, StringComparison.Ordinal);
        Assert.Contains("SettingsScrollViewer.LayoutUpdated += AboutRevealLayoutUpdated",
            code, StringComparison.Ordinal);
        Assert.Contains("SettingsScrollViewer.LayoutUpdated -= AboutRevealLayoutUpdated",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "private void AboutRevealLayoutUpdated(object? sender, object e)\n" +
            "    {\n" +
            "        if (aboutRevealClock is null)\n" +
            "            return;\n" +
            "        RevealAboutExpansionTarget();\n" +
            "    }",
            code.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.Contains("SettingsScrollViewer.ExtentHeight", code, StringComparison.Ordinal);
        Assert.Contains("AboutRevealDecision.RequiredStableChecks", code,
            StringComparison.Ordinal);
        Assert.Contains("CancelAboutExpansionReveal()", code, StringComparison.Ordinal);
        Assert.Contains("AboutRevealDecision.ShouldContinue", code, StringComparison.Ordinal);
        Assert.Contains("AboutRevealDecision.TryGetDeadlineScrollTarget",
            code, StringComparison.Ordinal);
        Assert.Contains("SettingsScrollViewer.ChangeView(null, deadlineOffset, null, true);",
            code, StringComparison.Ordinal);
        Assert.Contains("SettingsScrollViewer.ChangeView", code, StringComparison.Ordinal);
        Assert.DoesNotContain("bringExpandedAboutIntoView", code, StringComparison.Ordinal);
        Assert.DoesNotContain("AboutContent_SizeChanged", code, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(section, SettingsAboutDetails)", code,
            StringComparison.Ordinal);
        Assert.Contains("VerticalAlignmentRatio = 0", code, StringComparison.Ordinal);
        var settingsScroller = page.Descendants(ui + "ScrollViewer").Single();
        Assert.Equal("SettingsScrollViewer",
            (string?)settingsScroller.Attribute(xaml + "Name"));
        var about = SourceTree.Read(@"src\PodWin.App\AboutSection.xaml.cs");
        Assert.Contains("GetExpansionTargetBounds(ScrollViewer scrollViewer)", about,
            StringComparison.Ordinal);
        Assert.Contains("WslcSetupLink.TransformToVisual(content)", about, StringComparison.Ordinal);
        Assert.DoesNotContain("scrollViewer.ChangeView", about, StringComparison.Ordinal);
        Assert.DoesNotContain("StartBringIntoView", about, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsAboutRevealPinsStableCheckCall()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\SettingsPage.xaml.cs");
        var method = ExtractMethodBody(code, "private bool ObserveSettledAboutLayout");
        var normalized = NormalizeWhitespace(method);

        Assert.True(
            normalized.Contains(
                "aboutStableChecks=AboutRevealDecision.NextStableChecks(aboutStableChecks,settled,countStableCheck);",
                StringComparison.Ordinal),
            "Settings About reveal must call NextStableChecks with countStableCheck.");
    }

    [Fact]
    public void SettingsAboutRevealTimerCountsStableChecks()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\SettingsPage.xaml.cs");
        var tickHandler = ExtractMethodBody(code, "private void AboutRevealTimer_Tick");
        var normalized = NormalizeWhitespace(tickHandler);

        Assert.True(normalized.Contains(
                "RevealAboutExpansionTarget(countStableCheck:true);",
                StringComparison.Ordinal),
            "AboutRevealTimer_Tick must count stable checks with named argument countStableCheck: true; positional arguments are not accepted.");
    }

    [Fact]
    public void SettingsAboutRevealForwardsStableCheckDecision()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\SettingsPage.xaml.cs");
        var revealMethod = NormalizeWhitespace(
            ExtractMethodBody(code, "private void RevealAboutExpansionTarget"));

        Assert.True(
            revealMethod.Contains(
                "if(!ObserveSettledAboutLayout(bounds,countStableCheck))return;",
                StringComparison.Ordinal),
            "RevealAboutExpansionTarget must forward its countStableCheck parameter to ObserveSettledAboutLayout.");
    }

    [Fact]
    public void SettingsAboutRevealDefaultsToNotCountingStableChecks()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\SettingsPage.xaml.cs");
        const string methodPrefix = "private void RevealAboutExpansionTarget";
        var signatureStart = code.IndexOf(methodPrefix, StringComparison.Ordinal);
        Assert.True(signatureStart >= 0,
            "Settings About reveal must contain the RevealAboutExpansionTarget method.");
        var signatureEnd = code.IndexOf('{', signatureStart);
        Assert.True(signatureEnd >= 0,
            "RevealAboutExpansionTarget must declare a block body.");
        var signature = NormalizeWhitespace(code[signatureStart..signatureEnd]);

        Assert.Equal(
            "privatevoidRevealAboutExpansionTarget(boolcountStableCheck=false)",
            signature,
            StringComparer.Ordinal);
    }

    [Fact]
    public void SettingsAboutRevealSubscribesToTheTimerTickBeforeStarting()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\SettingsPage.xaml.cs");
        var startMethod = NormalizeWhitespace(
            ExtractMethodBody(code, "private void StartAboutExpansionReveal"));
        const string subscription = "aboutRevealTimer.Tick+=AboutRevealTimer_Tick;";
        const string start = "aboutRevealTimer.Start();";
        var subscriptionIndex = startMethod.IndexOf(subscription, StringComparison.Ordinal);
        var startIndex = startMethod.IndexOf(start, StringComparison.Ordinal);

        Assert.True(subscriptionIndex >= 0,
            "StartAboutExpansionReveal must subscribe aboutRevealTimer to AboutRevealTimer_Tick.");
        Assert.True(startIndex >= 0,
            "StartAboutExpansionReveal must start aboutRevealTimer.");
        Assert.True(subscriptionIndex < startIndex,
            "StartAboutExpansionReveal must subscribe AboutRevealTimer_Tick before starting aboutRevealTimer.");
    }

    [Fact]
    public void AboutLinksUseBalancedGroupsAndWrappingControls()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\AboutSection.xaml"));
        var groups = page.Descendants(ui + "Grid").Single(grid =>
            (string?)grid.Attribute("ColumnDefinitions") == "*,*,*");
        Assert.Equal("{StaticResource PodWinSpaceLarge}", (string?)groups.Attribute("ColumnSpacing"));
        Assert.Equal(
            ["AboutHelpGroup", "AboutResourcesGroup", "AboutLegalGroup"],
            groups.Elements(ui + "StackPanel")
                .SelectMany(group => group.Elements(ui + "TextBlock"))
                .Select(header => (string?)header.Attribute("AutomationProperties.AutomationId"))
                .Where(id => id is not null));
        var links = page.Descendants(ui + "HyperlinkButton")
            .Where(link => (string?)link.Attribute("AutomationProperties.AutomationId") !=
                "AboutUserGuideLink")
            .ToArray();
        Assert.NotEmpty(links);
        Assert.All(links, button =>
            Assert.Equal("{StaticResource PodWinWrappedButtonContentTemplate}",
                (string?)button.Attribute("ContentTemplate")));
        var groupsWithClippedWidth = groups.Elements(ui + "StackPanel").Where(group =>
            (string?)group.Attribute("HorizontalAlignment") is "Center" or "Right");
        Assert.Empty(groupsWithClippedWidth);
    }

    [Fact]
    public void AboutLinksReflowAndRevealTheWholeVisibleLinkArea()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\AboutSection.xaml"));
        var groups = page.Descendants(ui + "Grid").Single(element =>
            (string?)element.Attribute(xaml + "Name") == "AboutLinkGroupsGrid");
        Assert.Equal("AboutLinkGroupsGrid_SizeChanged", (string?)groups.Attribute("SizeChanged"));
        Assert.Equal(
            ["AboutHelpLinks", "AboutResourceLinks", "AboutLegalLinks"],
            groups.Elements(ui + "StackPanel").Select(element =>
                (string?)element.Attribute(xaml + "Name")));

        var code = SourceTree.ReadCode(@"src\PodWin.App\AboutSection.xaml.cs");
        Assert.Contains(
            "AboutLinkGroupLayout.UseThreeColumns(availableWidth,uiSettings.TextScaleFactor)",
            NormalizeWhitespace(ExtractMethodBody(
                code, "private void UpdateLinkGroupLayout(double availableWidth)")),
            StringComparison.Ordinal);
        Assert.Contains("TextScaleFactorChanged +=", code, StringComparison.Ordinal);
        Assert.Contains("TextScaleFactorChanged -=", code, StringComparison.Ordinal);
        var expansion = NormalizeWhitespace(ExtractMethodBody(
            code, "internal Rect? GetExpansionTargetBounds(ScrollViewer scrollViewer)"));
        Assert.Contains("AboutExpansionBounds.Resolve", expansion, StringComparison.Ordinal);
        Assert.Contains("AboutExpansionBounds?visibleStoreLink=null", expansion, StringComparison.Ordinal);
        Assert.Contains(
            "if(link==StoreLink||link==StoreWebLink)visibleStoreLink=ToExpansionBounds(bounds)",
            expansion,
            StringComparison.Ordinal);
        Assert.Contains(
            "ToExpansionBounds(attributionBounds),ToExpansionBounds(setupBounds)," +
            "ToExpansionBounds(lowestVisibleLink),visibleStoreLink,scrollViewer.ViewportHeight",
            expansion,
            StringComparison.Ordinal);
        Assert.Contains("AboutPublisherAttribution.TransformToVisual(content)", code,
            StringComparison.Ordinal);
        Assert.Contains("WslcSetupLink.TransformToVisual(content)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void SandboxStatusConsentAndKillStayOutsideAnyExpander()
    {
        var page = Load("AgentSandboxes");
        foreach (var id in new[] { "AgentMcpState", "AgentMcpEnable", "AgentMcpDisable", "AgentSandboxesEmptyState" })
        {
            var control = page.Descendants().Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == id);
            Assert.DoesNotContain(control.Ancestors(), element => element.Name == ui + "Expander");
        }
        // Kill is per row: its AutomationId is an x:Bind function call, so select it by its command binding.
        var kill = page.Descendants().Single(element => (string?)element.Attribute("Command") == "{x:Bind KillCommand}");
        Assert.DoesNotContain(kill.Ancestors(), element => element.Name == ui + "Expander");
    }

    [Theory]
    [InlineData("Environment")]
    [InlineData("Settings")]
    [InlineData("AgentSandboxes")]
    public void CappedReadingColumnsAreArrangedByAGridNotTheScrollPresenter(string pageName)
    {
        var content = Load(pageName).Descendants(ui + "StackPanel").Single(element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinReadingLayoutStyle}");
        Assert.Equal(ui + "Grid", content.Parent!.Name);
        Assert.Equal(ui + "ScrollViewer", content.Parent.Parent!.Name);
        Assert.Null(content.Attribute("HorizontalAlignment"));
        Assert.Equal("0", (string?)content.Attribute("Grid.Column"));
        Assert.Equal("Stretch", (string?)content.Parent.Attribute("HorizontalAlignment"));
        var column = Assert.Single(Assert.Single(content.Parent.Elements(ui + "Grid.ColumnDefinitions"))
            .Elements(ui + "ColumnDefinition"));
        Assert.Equal("*", (string?)column.Attribute("Width"));
        Assert.Equal("{StaticResource PodWinReadingMaxWidth}", (string?)column.Attribute("MaxWidth"));
    }

    [Fact]
    public void EmptyStateKeepsItsCenteredLayoutWithoutGrowingUnconstrainedHosts()
    {
        var view = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\Controls\EmptyStateView.xaml"));
        var viewport = Assert.Single(ContentChildren(view.Root!));
        Assert.Equal(ui + "ScrollViewer", viewport.Name);
        Assert.Equal("Auto", (string?)viewport.Attribute("VerticalScrollMode"));
        Assert.Equal("Auto", (string?)viewport.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)viewport.Attribute("HorizontalScrollBarVisibility"));

        var canvas = Assert.Single(viewport.Elements(ui + "Grid"));
        var content = Assert.Single(canvas.Elements(ui + "StackPanel"));
        Assert.Equal("Center", (string?)content.Attribute("HorizontalAlignment"));
        Assert.Equal("Center", (string?)content.Attribute("VerticalAlignment"));

        var code = SourceTree.Read(@"src\PodWin.App\Controls\EmptyStateView.xaml.cs");
        Assert.Contains("protected override Size MeasureOverride(Size availableSize)", code,
            StringComparison.Ordinal);
        Assert.Contains("Parent is not (Grid or Page)", code, StringComparison.Ordinal);
        Assert.Contains("double.IsPositiveInfinity(availableSize.Height)", code,
            StringComparison.Ordinal);
        Assert.Contains("EmptyStateCanvas.ClearValue(FrameworkElement.MinHeightProperty);", code,
            StringComparison.Ordinal);
        Assert.Contains("EmptyStateCanvas.MinHeight = availableSize.Height;", code,
            StringComparison.Ordinal);
        Assert.DoesNotContain("EmptyStateViewport.SizeChanged", code,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EnvironmentFactsSitInAResponsiveTwoColumnTileGrid()
    {
        var page = Load("Environment");
        Assert.Empty(page.Descendants(ui + "Expander"));

        var bindings = page.Descendants().Attributes()
            .Select(attribute => attribute.Value)
            .Where(value => value.StartsWith("{x:Bind", StringComparison.Ordinal))
            .ToArray();
        foreach (var property in new[] { "ClientVersion", "WslVersion", "ManagerVersion", "SessionState", "ContainerCount", "ImageCount" })
        {
            Assert.Contains(bindings, value => value.Contains($"ViewModel.{property}", StringComparison.Ordinal));
        }

        var grid = Named(page, "TileGrid");
        var columns = grid.Elements(ui + "Grid.ColumnDefinitions").Elements().ToArray();
        Assert.Equal(2, columns.Length);
        Assert.All(columns, column => Assert.Equal("*", (string?)column.Attribute("Width")));
        Assert.Equal(3, grid.Elements().Count(element => element.Name == ui + "Border"));

        var handler = (string?)page.Root!.Attribute("SizeChanged");
        Assert.False(string.IsNullOrWhiteSpace(handler));
        var code = SourceTree.Read(@"src\PodWin.App\EnvironmentPage.xaml.cs");
        Assert.Contains("EnvironmentMetricValueStyle", code, StringComparison.Ordinal);
        Assert.Contains("EnvironmentUnknownValueStyle", code, StringComparison.Ordinal);
        Assert.Contains(
            "<StaticResource x:Key=\"EnvironmentMetricValueStyle\" ResourceKey=\"PodWinMetricValueStyle\" />",
            page.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            "<StaticResource x:Key=\"EnvironmentUnknownValueStyle\" ResourceKey=\"PodWinUnknownValueStyle\" />",
            page.ToString(), StringComparison.Ordinal);
        Assert.Contains($"private void {handler}(object sender, SizeChangedEventArgs e)", code, StringComparison.Ordinal);
        Assert.Contains("e.NewSize.Width", code, StringComparison.Ordinal);
        Assert.Contains("Grid.SetColumn(", code, StringComparison.Ordinal);
        Assert.Contains("Grid.SetColumnSpan(", code, StringComparison.Ordinal);
    }

    [Fact]
    public void EnvironmentTilesStackFromTheTokenAndTextScale()
    {
        var page = Load("Environment");
        var grid = Named(page, "TileGrid");
        Assert.Equal("{StaticResource PodWinEnvironmentTwoColumnMinWidth}", (string?)grid.Attribute("Tag"));

        var design = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\Styles\DesignResources.xaml"));
        var token = Assert.Single(design.Descendants(), element =>
            (string?)element.Attribute(xaml + "Key") == "PodWinEnvironmentTwoColumnMinWidth");
        Assert.Equal("960", token.Value);

        var code = SourceTree.ReadCode(@"src\PodWin.App\EnvironmentPage.xaml.cs");
        Assert.Contains("private void EnvironmentPage_SizeChanged(object sender, SizeChangedEventArgs e)", code, StringComparison.Ordinal);
        Assert.Contains("private void UpdateTileLayout(double availableWidth)", code, StringComparison.Ordinal);
        Assert.Contains("protected override void OnNavigatedTo(NavigationEventArgs e)", code, StringComparison.Ordinal);
        Assert.Contains("private void TextScaleFactor_Changed(UISettings sender, object args)", code, StringComparison.Ordinal);
        Assert.DoesNotContain(">= 640", code, StringComparison.Ordinal);

        var sizeChanged = NormalizeWhitespace(
            ExtractMethodBody(code, "private void EnvironmentPage_SizeChanged(object sender, SizeChangedEventArgs e)"));
        Assert.Equal("UpdateTileLayout(e.NewSize.Width);", sizeChanged, StringComparer.Ordinal);

        var updateLayout = NormalizeWhitespace(
            ExtractMethodBody(code, "private void UpdateTileLayout(double availableWidth)"));
        Assert.Contains(
            "EnvironmentTileLayout.UseTwoColumns(availableWidth,uiSettings.TextScaleFactor,(double)TileGrid.Tag)",
            updateLayout,
            StringComparison.Ordinal);

        var navigatedTo = NormalizeWhitespace(
            ExtractMethodBody(code, "protected override void OnNavigatedTo(NavigationEventArgs e)"));
        Assert.Contains("UpdateTileLayoutForCurrentWidth();", navigatedTo, StringComparison.Ordinal);

        var textScaleChanged = NormalizeWhitespace(
            ExtractMethodBody(code, "private void TextScaleFactor_Changed(UISettings sender, object args)"));
        Assert.Contains(
            "DispatcherQueue.TryEnqueue(UpdateTileLayoutForCurrentWidth);",
            textScaleChanged,
            StringComparison.Ordinal);
    }

    private static IEnumerable<XElement> ContentChildren(XElement element) =>
        element.Elements().Where(child => !child.Name.LocalName.Contains('.'));

    private static void AssertNoSizeClampsOrLiteralAccessibleNames(XDocument page)
    {
        var clamps = page.Descendants()
            .Where(element => element.Name != ui + "RowDefinition" &&
                element.Name != ui + "ColumnDefinition" && element.Name != ui + "ProgressRing" &&
                (string?)element.Attribute("AutomationProperties.AutomationId") != "ImagesUsageInfo" &&
                sizeAttributes.Any(attribute => element.Attribute(attribute) is not null))
            .Select(element => element.Name.LocalName);
        Assert.Empty(clamps);
        var literalAccessibleNames = page.Descendants().Attributes()
            .Where(attribute => attribute.Name.LocalName == "AutomationProperties.Name" &&
                !attribute.Value.StartsWith('{'))
            .Select(attribute => attribute.Value);
        Assert.Empty(literalAccessibleNames);
    }

    [Fact]
    public void ImagesPullOpenAccentIsInverseOfTheConnectCallToAction()
    {
        var page = Load("Images");
        var pullOpen = Named(page, "ImagesPullOpenButton");
        Assert.Equal("{StaticResource ImagesPullOpenDefaultStyle}", (string?)pullOpen.Attribute("Style"));
        Assert.DoesNotContain((string?)pullOpen.Attribute("Style") ?? "", "AccentButtonStyle",
            StringComparison.Ordinal);
        Assert.Equal(
            "{x:Bind local:ImagesPage.ImagePullOpenVisibility(ShowsImagePull, ViewModel.EmptyStateAction), Mode=OneWay}",
            (string?)pullOpen.Attribute("Visibility"));
        var emptyState = page.Descendants().Single(element => element.Name.LocalName == "EmptyStateView"
            && (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesEmptyState");
        Assert.Equal("{x:Bind ViewModel.IsEmptyStateActionVisible, Mode=OneWay}",
            (string?)emptyState.Attribute("IsActionVisible"));
        var code = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        Assert.Contains("if (e.PropertyName == nameof(ImagePullViewModel.IsOwnerRunning))", code);
        Assert.Contains("e.PropertyName == nameof(ImagePullViewModel.IsPulling)", code);
        Assert.Contains("ViewModel.Pull.IsOwnerRunning && ViewModel.Pull.IsIdle", code);
        Assert.Contains("\"ImagesPullOpenDefaultStyle\"", code);
        Assert.Contains("ImagesPullOpenButton.Style = style;", code);
        Assert.Contains("if (focus != FocusState.Unfocused)", code);
    }

    [Fact]
    public void NetworksEmptyStateOwnsTheStateDrivenAction()
    {
        var page = Load("Networks");
        Assert.DoesNotContain(page.Descendants(ui + "Button"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "NetworksOpenSessionControls");
        var emptyState = page.Descendants().Single(element => element.Name.LocalName == "EmptyStateView"
            && (string?)element.Attribute("AutomationProperties.AutomationId") == "NetworksEmptyState");
        Assert.Equal("{x:Bind ViewModel.IsEmptyStateActionVisible, Mode=OneWay}",
            (string?)emptyState.Attribute("IsActionVisible"));
        Assert.Equal("{x:Bind ViewModel.EmptyStateActionText, Mode=OneWay}",
            (string?)emptyState.Attribute("ActionText"));
        Assert.Equal(
            "{x:Bind local:NetworksPage.EmptyStateActionAutomationId(ViewModel.EmptyStateAction), Mode=OneWay}",
            (string?)emptyState.Attribute("ActionAutomationId"));
        Assert.Equal("EmptyStateAction_Click", (string?)emptyState.Attribute("ActionClick"));

        var code = SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs");
        Assert.Contains("case EmptyStateActionKind.Connect:\n                EmptyStateConnect_Click(sender, e);",
            code.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("case EmptyStateActionKind.OpenSessionControls:\n                OpenSessionControls_Click(sender, e);",
            code.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("case EmptyStateActionKind.Read:\n                Read_Click(sender, e);",
            code.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    private static string[] RowHeights(XElement grid) => grid.Elements(ui + "Grid.RowDefinitions").Elements()
        .Select(row => row.Attribute("Height")?.Value ?? "*").ToArray();
    private static string Key(XElement element) => (string?)element.Attribute(xaml + "Name") ??
        (string?)element.Attribute(xaml + "Uid") ?? element.Name.LocalName;

    private static XDocument Load(string pageName)
    {
        using var stream = typeof(ResponsivePageSourceContractTests).Assembly
            .GetManifestResourceStream($"PodWin.UiSource.{pageName}Page.xaml")
            ?? throw new InvalidOperationException($"Missing embedded source: {pageName}Page.xaml");
        return XDocument.Load(stream);
    }

    private static XElement Named(XDocument page, string name) =>
        page.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == name);

    private static string ExtractMethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Settings About reveal must contain the {signature} method.");
        var method = source[start..];
        var expression = method.IndexOf("=>", StringComparison.Ordinal);
        var brace = method.IndexOf('{', StringComparison.Ordinal);
        if (expression >= 0 && (brace < 0 || expression < brace))
        {
            var end = method.IndexOf(';', expression + 2);
            Assert.True(end >= 0, $"The {signature} expression body must end with a semicolon.");
            return method[(expression + 2)..(end + 1)];
        }

        Assert.True(brace >= 0, $"The {signature} method must contain a block or expression body.");
        var depth = 0;
        for (var index = brace; index < method.Length; index++)
        {
            if (method[index] == '{')
                depth++;
            else if (method[index] == '}' && --depth == 0)
                return method[(brace + 1)..index];
        }
        throw new InvalidOperationException($"Unterminated method body: {signature}");
    }

    private static string NormalizeWhitespace(string source) =>
        Regex.Replace(source, @"\s+", "").Trim();
}
