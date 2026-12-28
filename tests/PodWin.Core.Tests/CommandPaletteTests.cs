using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class CommandPaletteTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly Dictionary<string, string> resources =
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

    [Fact]
    public void SearchIncludesUnfilteredContainerAndImageSnapshotsCaseInsensitively()
    {
        var containers = new ContainersViewModel(LocalizationTests.English);
        var visible = new ContainerSummary("visible-id", "visible", "busybox:latest", "running", "Up", "");
        var target = new ContainerSummary("target-id", "postgres-db", "postgres:16", "stopped", "Exited", "");
        containers.Apply([visible, target]);
        containers.SearchText = "visible";
        Assert.Equal([visible], containers.Items);
        Assert.Equal([visible, target], containers.InventoryItems);

        var image = new ImageListItem(
            new ImageSummary("sha256:" + new string('a', 64), "registry.example/postgres", "16", "24 MB"),
            0, "Not reported", "Not in use");
        var images = new ImagesViewModel(LocalizationTests.English);
        images.Apply([image.Image], []);
        images.SearchText = "visible";
        Assert.Empty(images.Items);
        Assert.Equal([image.Id], images.InventoryItems!.Select(item => item.Id));

        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search("POSTGRES", ContainerInventoryState.Ready, containers.InventoryItems, images.InventoryItems);

        Assert.Equal(
            [CommandPaletteResultKind.Container, CommandPaletteResultKind.Image],
            palette.Results.Select(result => result.Kind));
        Assert.Equal("postgres-db", palette.Results[0].Title);
        Assert.Contains("registry.example/postgres:16", palette.Results[1].Title);
        Assert.All(palette.Results, result => Assert.False(string.IsNullOrWhiteSpace(result.Detail)));
    }

    [Fact]
    public void ContainerResultsUseNameTitleAndStateImageShortIdSubtitle()
    {
        var runningId = "0123456789ab" + new string('c', 52);
        var running = new ContainerSummary(runningId, "smoke-web", "smoke:latest", "running", "Up", "");
        var exited = new ContainerSummary("0123456789ab" + new string('d', 52), "smoke-api", "smoke:latest", "exited", "Exited", "");
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("smoke", ContainerInventoryState.Ready, [running, exited], []);

        var runningResult = Assert.Single(palette.Results, result => result.Container == running);
        Assert.Equal("smoke-web", runningResult.Title);
        Assert.Equal("Running · smoke:latest · 0123456789ab", runningResult.Detail);

        var exitedResult = Assert.Single(palette.Results, result => result.Container == exited);
        Assert.StartsWith("Exited · ", exitedResult.Detail);

        palette.Search(runningId, ContainerInventoryState.Ready, [running, exited], []);
        Assert.Contains(palette.Results, result => result.Container == running);
    }

    [Theory]
    [InlineData("target-id", CommandPaletteResultKind.Container)]
    [InlineData("sha256:bbbb", CommandPaletteResultKind.Image)]
    public void SearchMatchesContainerAndImageIds(string query, CommandPaletteResultKind expectedKind)
    {
        var container = new ContainerSummary("target-id", "api", "busybox", "running", "Up", "");
        var image = new ImageListItem(
            new ImageSummary("sha256:bbbb", "example/api", "latest", "1 MB"), 0, "Not reported", "Not in use");
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search(query, ContainerInventoryState.Ready, [container], [image]);

        Assert.Equal(expectedKind, Assert.Single(palette.Results).Kind);
    }

    [Fact]
    public void SearchMatchesCanonicalImageReferenceAndKeepsPartialMatchesSpecific()
    {
        var smokeLatest = new ImageListItem(
            new ImageSummary("smoke-id", "smoke", "latest", "1 MB"), 0, "Not reported", "Not in use");
        var smokeStable = new ImageListItem(
            new ImageSummary("stable-id", "smoke", "stable", "2 MB"), 0, "Not reported", "Not in use");
        var otherLatest = new ImageListItem(
            new ImageSummary("other-id", "other", "latest", "3 MB"), 0, "Not reported", "Not in use");
        var images = new[] { smokeLatest, smokeStable, otherLatest };
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("smoke:latest", ContainerInventoryState.Ready, [], images);
        Assert.Equal(smokeLatest, Assert.Single(palette.Results).Image);

        palette.Search("smoke:", ContainerInventoryState.Ready, [], images);
        Assert.Equal([smokeLatest, smokeStable], palette.Results.Select(result => result.Image));

        palette.Search("latest", ContainerInventoryState.Ready, [], images);
        Assert.Equal([smokeLatest, otherLatest], palette.Results.Select(result => result.Image));

        palette.Search("smoke:stable", ContainerInventoryState.Ready, [], images);
        Assert.Equal(smokeStable, Assert.Single(palette.Results).Image);
    }

    [Fact]
    public void ActivatingTaggedImageClearsDanglingFilterAndShowsTheImage()
    {
        var model = new ImagesViewModel(LocalizationTests.English);
        var image = new ImageSummary("smoke-image", "smoke", "latest", "1 MB");
        model.Apply([image], []);
        model.DanglingOnly = true;
        Assert.Empty(model.Items);

        model.SearchForPaletteResult(Assert.Single(model.InventoryItems!));

        Assert.False(model.DanglingOnly);
        Assert.Equal(image.Id, model.SearchText);
        Assert.Equal(image.Id, Assert.Single(model.Items).Id);
    }

    [Fact]
    public void SearchDistinguishesUnavailableInventoryFromSuccessfulEmptyInventory()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        var row = new ContainerSummary("container-id", "api", "busybox", "running", "Up", "");

        palette.Search("api", ContainerInventoryState.Unknown, null, null);
        Assert.Equal(resources["CommandPaletteInventoryUnknown"], palette.InventoryNotice);
        Assert.Equal(
            "Not connected. Showing pages only. Connect to a WSLc session to search containers and images.",
            palette.InventoryNotice);
        Assert.DoesNotContain("unknown", palette.InventoryNotice, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(palette.Results, result => result.Kind == CommandPaletteResultKind.Container);

        palette.Search("api", ContainerInventoryState.Failed, [row], []);
        Assert.Contains("failed or was canceled", palette.InventoryNotice, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(palette.Results, result => result.Kind == CommandPaletteResultKind.Container);

        palette.Search("api", ContainerInventoryState.Ready, [], []);
        Assert.Contains("0 containers and 0 images", palette.InventoryNotice);
        Assert.Contains("No actions or inventory results", palette.EmptyState);
    }

    [Fact]
    public void ReadyInventoryUsesSingularAndPluralCountText()
    {
        var container = new ContainerSummary("container-id", "api", "busybox", "running", "Up", "");
        var image = new ImageListItem(
            new ImageSummary("image-id", "example/api", "latest", "1 MB"),
            0, "Not reported", "Not in use");
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("", ContainerInventoryState.Ready, [container], [image]);
        Assert.Equal("Last successful inventory: 1 container and 1 image.", palette.InventoryNotice);

        palette.Search("", ContainerInventoryState.Ready, [container, container with { Id = "container-2" }], []);
        Assert.Equal("Last successful inventory: 2 containers and 0 images.", palette.InventoryNotice);
    }

    [Fact]
    public void ReadyInventoryFormatsCountsWithTheCurrentCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var containers = Enumerable.Range(1, 1000)
                .Select(number => new ContainerSummary(
                    $"container-{number}", $"api-{number}", "busybox", "running", "Up", ""))
                .ToArray();
            var palette = new CommandPaletteViewModel(LocalizationTests.English);

            palette.Search("", ContainerInventoryState.Ready, containers, []);

            Assert.Equal(
                "Last successful inventory: 1.000 containers and 0 images.",
                palette.InventoryNotice);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void StaleResultsRemainSearchableButAreClearlyMarkedLastKnown()
    {
        var row = new ContainerSummary("container-id", "api", "busybox", "running", "Up", "");
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("api", ContainerInventoryState.Stale, [row], []);

        var result = Assert.Single(palette.Results, item => item.Kind == CommandPaletteResultKind.Container);
        Assert.True(result.IsLastKnown);
        Assert.Contains("Last known", result.Detail);
        Assert.Contains("Current inventory is unknown", palette.InventoryNotice);
    }

    [Fact]
    public void SelectedResultCanBeActivatedWithoutDispatchingRuntimeWork()
    {
        var row = new ContainerSummary("target-id", "api", "busybox", "running", "Up", "");
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search("target-id", ContainerInventoryState.Ready, [row], []);

        Assert.True(palette.TryActivateSelected(out var result));
        Assert.Equal(CommandPaletteResultKind.Container, result!.Kind);
        Assert.Same(row, result.Container);

        palette.SelectedResult = null;
        Assert.False(palette.TryActivateSelected(out result));
        Assert.Null(result);
    }

    [Fact]
    public void CanOpenTracksSelectionAndFilteredResultCount()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        var notifications = new List<bool>();
        palette.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CommandPaletteViewModel.CanOpen))
                notifications.Add(palette.CanOpen);
        };

        palette.Search("no-such-palette-result", ContainerInventoryState.Unknown, null, null);
        Assert.False(palette.CanOpen);

        palette.Search("", ContainerInventoryState.Unknown, null, null);
        palette.SelectedResult = null;
        Assert.False(palette.CanOpen);
        palette.SelectedResult = palette.Results[0];
        Assert.True(palette.CanOpen);

        palette.Search("no-such-palette-result", ContainerInventoryState.Unknown, null, null);
        Assert.False(palette.CanOpen);
        Assert.Contains(false, notifications);
        Assert.Contains(true, notifications);
    }

    [Fact]
    public void PaletteXamlLocalizesAndNamesKeyboardOperableControls()
    {
        var dialog = LoadDialog();
        Assert.Equal("PodWin.App.CommandPaletteDialog", (string?)dialog.Root!.Attribute(xaml + "Class"));
        Assert.Equal("CommandPaletteDialog", (string?)dialog.Root.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("Primary", (string?)dialog.Root.Attribute("DefaultButton"));
        Assert.Equal("{x:Bind ViewModel.CanOpen, Mode=OneWay}",
            (string?)dialog.Root.Attribute("IsPrimaryButtonEnabled"));
        Assert.Equal("CommandPalette_Opened", (string?)dialog.Root.Attribute("Opened"));
        Assert.Equal("PrimaryButton_Click", (string?)dialog.Root.Attribute("PrimaryButtonClick"));
        var content = Assert.Single(dialog.Root.Descendants(presentation + "Grid"),
            element => element.Attribute("MinWidth") is not null);
        Assert.Equal("500", (string?)content.Attribute("MinWidth"));
        Assert.Equal("620", (string?)content.Attribute("MaxWidth"));
        Assert.Equal("600", (string?)content.Attribute("MaxHeight"));
        Assert.True(resources.ContainsKey("CommandPaletteDialog.Title"));
        Assert.True(resources.ContainsKey("CommandPaletteDialog.PrimaryButtonText"));
        Assert.True(resources.ContainsKey("CommandPaletteDialog.CloseButtonText"));
        Assert.True(resources.ContainsKey("CommandPaletteDialog.AutomationProperties.Name"));

        foreach (var (uid, id, nameKey) in new[]
        {
            ("CommandPaletteSearch", "CommandPaletteSearch", "CommandPaletteSearch.AutomationProperties.Name"),
            ("CommandPaletteResults", "CommandPaletteResults", "CommandPaletteResults.AutomationProperties.Name")
        })
        {
            var control = Assert.Single(dialog.Descendants(), element => (string?)element.Attribute(xaml + "Uid") == uid);
            Assert.Equal(id, (string?)control.Attribute("AutomationProperties.AutomationId"));
            Assert.False(string.IsNullOrWhiteSpace(resources[nameKey]));
        }

        var search = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "CommandPaletteSearch");
        Assert.True(resources.ContainsKey("CommandPaletteSearch.PlaceholderText"));
        Assert.True(resources.ContainsKey("CommandPaletteSearch.AutomationProperties.HelpText"));
        var resultsList = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "CommandPaletteResults");
        Assert.Equal("{Binding Source={StaticResource GroupedResults}}", (string?)resultsList.Attribute("ItemsSource"));
        Assert.Equal("{StaticResource PodWinCommandPaletteResultsMaxHeight}",
            (string?)resultsList.Attribute("MaxHeight"));
        Assert.DoesNotContain(dialog.Root.Elements(presentation + "ContentDialog.Resources").Elements(),
            element => (string?)element.Attribute(xaml + "Key") == "PodWinCommandPaletteResultsMaxHeight");
        var groupStyle = Assert.Single(resultsList.Elements(presentation + "ListView.GroupStyle")
            .Elements(presentation + "GroupStyle"));
        Assert.Equal("{StaticResource PodWinCompactListHeaderItemStyle}",
            (string?)groupStyle.Attribute("HeaderContainerStyle"));
        var compactHeaderStyle = Assert.Single(dialog.Descendants(presentation + "Style"),
            element => (string?)element.Attribute(xaml + "Key") == "PodWinCompactListHeaderItemStyle");
        Assert.Equal("ListViewHeaderItem", (string?)compactHeaderStyle.Attribute("TargetType"));
        Assert.Equal("{StaticResource PodWinCommandPaletteHeaderMinHeight}",
            (string?)Assert.Single(compactHeaderStyle.Descendants(presentation + "Setter"),
                element => (string?)element.Attribute("Property") == "MinHeight").Attribute("Value"));
        var keycapStyle = Assert.Single(dialog.Descendants(presentation + "Style"),
            element => (string?)element.Attribute(xaml + "Key") == "PodWinKeycapStyle");
        Assert.Equal("Border", (string?)keycapStyle.Attribute("TargetType"));
        Assert.Equal("{StaticResource PodWinPillStyle}", (string?)keycapStyle.Attribute("BasedOn"));
        var headerTemplate = Assert.Single(resultsList.Elements(presentation + "ListView.GroupStyle")
            .Descendants(presentation + "DataTemplate"));
        Assert.Equal("presentation:CommandPaletteResultGroup", (string?)headerTemplate.Attribute(xaml + "DataType"));
        Assert.Equal("Level2", (string?)headerTemplate.Descendants().Single().Attribute("AutomationProperties.HeadingLevel"));
        var itemTemplate = Assert.Single(resultsList.Elements(presentation + "ListView.ItemTemplate")
            .Descendants(presentation + "DataTemplate"));
        Assert.Equal("presentation:CommandPaletteResult", (string?)itemTemplate.Attribute(xaml + "DataType"));
        var templateRoot = itemTemplate.Elements().Single();
        Assert.Equal("{x:Bind AccessibleName}", (string?)templateRoot.Attribute("AutomationProperties.Name"));
        var glyph = Assert.Single(templateRoot.Descendants(presentation + "FontIcon"));
        Assert.Equal("{x:Bind Glyph}", (string?)glyph.Attribute("Glyph"));
        Assert.Equal("{StaticResource PodWinCommandPaletteIconSize}",
            (string?)glyph.Attribute("FontSize"));
        Assert.Equal("Raw", (string?)glyph.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("{StaticResource PodWinCommandPaletteRowPadding}",
            (string?)templateRoot.Attribute("Padding"));
        Assert.Equal("{StaticResource PodWinCommandPaletteItemTextSpacing}",
            (string?)Assert.Single(templateRoot.Descendants(presentation + "StackPanel"),
                element => (string?)element.Attribute("Grid.Column") == "1").Attribute("Spacing"));
        var detail = Assert.Single(templateRoot.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") == "{x:Bind Detail}");
        Assert.Equal("{x:Bind HasDetail}", (string?)detail.Attribute("Visibility"));
        var keycap = Assert.Single(templateRoot.Descendants(presentation + "Border"),
            element => (string?)element.Attribute("Style") == "{StaticResource PodWinKeycapStyle}");
        Assert.Equal("{x:Bind HasShortcut}", (string?)keycap.Attribute("Visibility"));
        var notice = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "CommandPaletteInventoryNotice");
        Assert.Equal("{x:Bind ViewModel.InventoryNotice, Mode=OneWay}", (string?)notice.Attribute("Text"));
        var hint = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "CommandPaletteKeyboardLegend");
        Assert.Equal("NoWrap", (string?)hint.Attribute("TextWrapping"));
        Assert.Equal("CharacterEllipsis", (string?)hint.Attribute("TextTrimming"));
        Assert.Equal("Raw", (string?)hint.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("↑↓ Move · Enter Open · Esc Close",
            resources["CommandPaletteKeyboardLegend.Text"]);
        Assert.Equal(
            "Use the arrow keys to move, Enter to open, and Esc to close.",
            resources["CommandPaletteSearch.AutomationProperties.HelpText"]);
        Assert.Equal(
            resources["CommandPaletteSearch.AutomationProperties.HelpText"],
            resources["CommandPaletteKeyboardLegend.ToolTipService.ToolTip"]);
        Assert.DoesNotContain("CommandPaletteNavigateAction", resources.Keys);
        var summary = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "CommandPaletteResultSummary");
        Assert.Equal("Polite", LiveRegionSource.Announces(summary));
        Assert.Contains(dialog.Descendants().Attributes(), attribute =>
            attribute.Name.LocalName == "Text" && attribute.Value == "{x:Bind ViewModel.EmptyState, Mode=OneWay}");
        Assert.DoesNotContain(dialog.Descendants().Attributes(), attribute =>
            attribute.Name.LocalName is "Text" or "Content" or "Title" or "PlaceholderText" &&
            !attribute.Value.StartsWith('{'));
        _ = search;
    }

    [Fact]
    public void PaletteXamlUsesOnlyPaletteDesignTokensForCompactMeasurements()
    {
        var source = SourceTree.Read(@"src\PodWin.App\CommandPaletteDialog.xaml");

        Assert.DoesNotContain("FontSize=\"16\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Spacing=\"3\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Padding=\"6,2\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Padding=\"8,6\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MinHeight=\"32\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("<x:Double x:Key=\"PodWinCommandPaletteResultsMaxHeight\"", source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ViewportPolicyHandlesEmptyAndSingleGroupResults()
    {
        Assert.Null(CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300, []));
        Assert.Null(CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [Group(280, 300, true, 300, 340)]));
        Assert.Null(CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [Group(260, 280, true, 280, 320)]));
    }

    [Fact]
    public void ViewportPolicyDistinguishesTrailingRowsFromTrailingHeaders()
    {
        var visiblePrecedingRow = Group(20, 40, true, 40, 80);
        Assert.Null(CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [visiblePrecedingRow, Group(260, 280, true, 280, 320)]));
        Assert.Equal(280, CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [Group(280, 300, true, 300, 340), visiblePrecedingRow]));
    }

    [Fact]
    public void ViewportPolicyLeavesTheViewportUnchangedWithoutARowBeforeTheHeader()
    {
        Assert.Null(CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [Group(0, 20, true, 300, 340)]));
        Assert.Null(CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [Group(280, 300, true, null, null)]));
    }

    [Fact]
    public void ViewportPolicyTreatsAnUnrealizedTrailingRowAsOrphaned()
    {
        Assert.Equal(280, CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [
                Group(20, 40, true, 40, 80),
                Group(280, 300, true, null, null),
            ]));
    }

    [Fact]
    public void ViewportPolicyFitsOnlyTheLastVisibleNonemptyTrailingHeader()
    {
        Assert.Equal(280, CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            300,
            [
                Group(280, 300, true, 300, 340),
                Group(320, 340, true, 340, 380),
                Group(20, 40, true, 40, 80),
                Group(290, 310, false, null, null),
            ]));
    }

    [Fact]
    public void PaletteViewportFitWiringIsPinnedInCodeBehind()
    {
        var source = StripComments(File.ReadAllText(SourcePath("CommandPaletteDialog.xaml.cs")));
        var opened = MethodBody(source, "private void CommandPalette_Opened");
        var showResults = MethodBody(source, "private void ShowResults");
        var fit = MethodBody(source, "private void EnsureTrailingHeaderHasAVisibleRow");

        Assert.Contains("ScheduleViewportFit();", opened);
        var restore = "ResultsList.MaxHeight = resultsMaxHeight;";
        Assert.Contains(restore, showResults);
        Assert.True(
            showResults.IndexOf(restore, StringComparison.Ordinal) <
            showResults.IndexOf("groupedResults.Source = ViewModel.ResultGroups;",
                StringComparison.Ordinal));
        Assert.Contains("ScheduleViewportFit();", showResults);
        Assert.Contains("CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(", fit);
        Assert.Contains("if (fittedHeight is { } height)", fit);
        Assert.Contains("ResultsList.MaxHeight = height;", fit);
    }

    [Fact]
    public void ShellOpensPaletteAndRestoresFocusWithoutReadingInventory()
    {
        var shell = XDocument.Load(SourcePath("MainWindow.xaml"));
        var accelerator = Assert.Single(shell.Descendants(presentation + "KeyboardAccelerator"),
            element => (string?)element.Attribute("Key") == "K");
        Assert.Equal("Control", (string?)accelerator.Attribute("Modifiers"));
        Assert.Equal("CommandPaletteAccelerator_Invoked", (string?)accelerator.Attribute("Invoked"));
        var root = Assert.Single(shell.Descendants(presentation + "Grid"),
            element => (string?)element.Attribute(xaml + "Name") == "Root");
        Assert.Equal("Root_PreviewKeyDown", (string?)root.Attribute("PreviewKeyDown"));

        var windowSource = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("await paletteHost.ShowAsync();", windowSource);
        Assert.Contains("args.Handled = true;", windowSource);
        Assert.Contains("NavigationShortcuts.IsCommandPalette(args.Key == VirtualKey.K", windowSource);
        var hostSource = SourceTree.Read(@"src\PodWin.App\Shell\ShellCommandPaletteHost.cs");
        var showMethod = Regex.Match(hostSource, @"(?ms)^    public async Task ShowAsync\(\)\s*\{.*?^    \}");
        Assert.True(showMethod.Success, "ShowAsync must keep the palette lifecycle in one method.");
        Assert.Contains("FocusManager.GetFocusedElement(root)", showMethod.Value);
        Assert.Contains("if (root is null)", showMethod.Value);
        Assert.Contains("await ContentDialogPresenter.ShowAsync(dialog, lifetimeToken);", showMethod.Value);
        Assert.Contains("if (dialog.ActivatedResult is { } result)", showMethod.Value);
        Assert.Contains("await ActivatePaletteResultAsync(result, previousFocus);", showMethod.Value);
        Assert.Contains("FocusRestorer.RestoreAfterDialog(previousFocus, xamlRoot, closing);",
            showMethod.Value);
        Assert.DoesNotContain(".Focus(FocusState.Programmatic);", showMethod.Value);
        var restorerSource = SourceTree.Read(@"src\PodWin.App\FocusRestorer.cs");
        var restoreAfterDialog = Regex.Match(restorerSource,
            @"(?ms)^    public static void RestoreAfterDialog\(.*?^    \}");
        Assert.True(restoreAfterDialog.Success);
        Assert.Contains(
            "root.Content is not FrameworkElement content || content.XamlRoot != root",
            restoreAfterDialog.Value);
        Assert.DoesNotContain("ReadInventoryAsync", showMethod.Value);
        Assert.DoesNotContain("DiscoverAsync", showMethod.Value);
        var activationMethod = Regex.Match(hostSource,
            @"(?ms)^    private async Task ActivatePaletteResultAsync\(" +
            @"CommandPaletteResult result, Control\? previousFocus\)\s*\{.*?^    \}");
        Assert.True(activationMethod.Success);
        Assert.Contains("ShowContainer(container);", activationMethod.Value);
        Assert.Contains("navigation.NavigateCommand.Execute(NavigationDestination.Images);", activationMethod.Value);
        Assert.Contains(
            "if (channelCapabilities.IsNavigationAvailable(destination))",
            activationMethod.Value);
        Assert.Contains("page.FocusPaletteResult(image);", activationMethod.Value);
        Assert.Contains("result.Action == CommandPaletteAction.OpenSessionControls", activationMethod.Value);
        Assert.Contains("openSessionControls();", activationMethod.Value);
        Assert.Contains("result.Action == CommandPaletteAction.OpenUserGuide", activationMethod.Value);
        Assert.Contains("await OpenUserGuideAsync(previousFocus);", activationMethod.Value);
        Assert.Contains(
            "result.Action == CommandPaletteAction.RefreshInventory",
            activationMethod.Value);
        var refreshBranch = Regex.Match(activationMethod.Value,
            @"(?ms)case CommandPaletteResultKind\.Action when\s+result\.Action == " +
            @"CommandPaletteAction\.RefreshInventory:.*?break;");
        Assert.True(refreshBranch.Success, "Refresh inventory must keep its own activation branch.");
        Assert.Contains("FocusRestorer.TryRestoreAfterDialogNow(", refreshBranch.Value);
        Assert.Contains("previousFocus,", refreshBranch.Value);
        Assert.Contains("ReferenceEquals(focused, focusParkedByPalette)", refreshBranch.Value);
        Assert.True(
            refreshBranch.Value.IndexOf("FocusRestorer.TryRestoreAfterDialogNow(",
                StringComparison.Ordinal) <
            refreshBranch.Value.IndexOf(
                "CommandPaletteViewModel.TryExecuteInventoryRefreshAsync(",
                StringComparison.Ordinal),
            "the palette must restore focus before dispatching Refresh inventory");
        Assert.Single(Regex.Matches(
            activationMethod.Value,
            @"CommandPaletteViewModel\.TryExecuteInventoryRefreshAsync"));
        Assert.Contains(
            "contentFrame.Content as ICommandPaletteInventoryRefresh",
            refreshBranch.Value);
        Assert.DoesNotContain("ReadInventoryAsync", activationMethod.Value);
        Assert.DoesNotContain("DiscoverAsync", activationMethod.Value);

        var guideMethod = Regex.Match(hostSource,
            @"(?ms)^    private async Task OpenUserGuideAsync\(Control\? previousFocus\)\s*\{.*?^    \}");
        Assert.True(guideMethod.Success);
        Assert.Contains("root is null || closing()", guideMethod.Value);
        Assert.Contains("Action handoffFocus = () =>", guideMethod.Value);
        Assert.Contains("void RestoreOnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)",
            guideMethod.Value);
        var restoreOnClosed = Regex.Match(guideMethod.Value,
            @"(?ms)^            void RestoreOnClosed\(ContentDialog sender, ContentDialogClosedEventArgs args\)\s*\{.*?^            \}");
        Assert.True(restoreOnClosed.Success);
        Assert.DoesNotContain(".Focus(", restoreOnClosed.Value);
        Assert.DoesNotMatch(@"previousFocus\??\.Focus\(", restoreOnClosed.Value);
        var restoreOnClosedNormalized = Regex.Replace(restoreOnClosed.Value, @"\s+", " ");
        Assert.Contains(
            "focused => ReferenceEquals(focused, focusParkedByPalette) || " +
            "ReferenceEquals(focused, firstFocusableAtClose) || " +
            "ReferenceEquals(focused, windowTitleBar), closing);",
            restoreOnClosedNormalized);
        Assert.Contains("sender.Closed -= RestoreOnClosed;", guideMethod.Value);
        Assert.Contains("FocusRestorer.TryRestoreAfterDialogNow(", guideMethod.Value);
        Assert.Contains("FocusManager.FindFirstFocusableElement(", guideMethod.Value);
        Assert.Contains("ReferenceEquals(focused, firstFocusableAtClose)", guideMethod.Value);
        Assert.Contains("FindWindowTitleBar(windowContent)", guideMethod.Value);
        Assert.Contains("ReferenceEquals(focused, windowTitleBar)", guideMethod.Value);
        Assert.Contains("dialog.Closed += RestoreOnClosed;", guideMethod.Value);
        Assert.Contains(
            "await ContentDialogPresenter.ShowAsync(dialog, handoffFocus, lifetimeToken);",
            guideMethod.Value);
        Assert.Contains("FocusRestoration.ShouldHandoffBeforeDialog(", guideMethod.Value);
        Assert.Single(Regex.Matches(
            guideMethod.Value, @"FocusRestoration\.ShouldHandoffBeforeDialog\("));
        Assert.True(
            guideMethod.Value.IndexOf("FocusRestoration.ShouldHandoffBeforeDialog(",
                StringComparison.Ordinal) <
            guideMethod.Value.IndexOf("dialog.Closed +=",
                StringComparison.Ordinal),
            "the synchronous handoff must be bound before the guide opens");
        Assert.Single(Regex.Matches(
            guideMethod.Value, @"previousFocus\.Focus\(FocusState\.Programmatic\);"));
        Assert.Single(Regex.Matches(guideMethod.Value, @"\.Focus\("));
        Assert.DoesNotContain("await Task.Yield();", guideMethod.Value);
        Assert.DoesNotContain("TryEnqueue", guideMethod.Value);
        Assert.DoesNotContain("handoffFocus();", guideMethod.Value);
        var presenterSource = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var presenterMethod = Regex.Match(presenterSource,
            @"(?ms)^    private static async Task<ContentDialogResult\?> ShowAsyncCore\(.*?^    \}");
        Assert.True(presenterMethod.Success);
        Assert.Contains("beforeShow?.Invoke();", presenterMethod.Value);
        Assert.True(
            presenterMethod.Value.IndexOf("beforeShow?.Invoke();", StringComparison.Ordinal) <
            presenterMethod.Value.IndexOf("return await dialog.ShowAsync();", StringComparison.Ordinal),
            "the opener handoff must run immediately before ContentDialog starts");
        var showContainer = Regex.Match(windowSource,
            @"(?ms)^    private void ShowContainer\(ContainerSummary container\)\s*\{.*?^    \}");
        Assert.True(showContainer.Success);
        Assert.Contains("navigation.NavigateCommand.Execute(NavigationDestination.Containers);",
            showContainer.Value);
        Assert.Contains("page.FocusPaletteResult(container);", showContainer.Value);

        var dialogSource = File.ReadAllText(SourcePath("CommandPaletteDialog.xaml.cs"));
        Assert.Contains("SearchInventory();", dialogSource);
        Assert.Contains("main.Containers.InventoryItems, main.Images.InventoryItems", dialogSource);
        Assert.Contains("main.Containers.InventoryState", dialogSource);
        Assert.Contains("VirtualKey.Up or VirtualKey.Down", dialogSource);
        Assert.Contains("VirtualKey.Enter", dialogSource);
        Assert.Contains("SearchBox.Focus(FocusState.Programmatic);", dialogSource);
        Assert.Contains("SearchBox.SelectAll();", dialogSource);
        Assert.Contains("ActivateSelection();", dialogSource);
        Assert.DoesNotContain("ReadInventoryAsync", dialogSource);
        Assert.DoesNotContain("WslcClient", dialogSource);

        var containersSource = File.ReadAllText(SourcePath("ContainersPage.xaml.cs"));
        Assert.Contains("ViewModel.SearchText = row.Id;", containersSource);
        Assert.Contains("ContainerFilter.Focus(FocusState.Programmatic);", containersSource);
        var imagesSource = File.ReadAllText(SourcePath("ImagesPage.xaml.cs"));
        Assert.Contains("ViewModel.SearchForPaletteResult(image);", imagesSource);
        Assert.Contains("ImagesSearch.Focus(FocusState.Programmatic);", imagesSource);
    }

    [Theory]
    [InlineData(true, true, false, false, true)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    public void CommandPaletteCaptureAcceptsOnlyControlK(
        bool isK, bool controlDown, bool menuDown, bool shiftDown, bool expected) =>
        Assert.Equal(expected,
            NavigationShortcuts.IsCommandPalette(isK, controlDown, menuDown, shiftDown));

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void DialogOpenerHandoffRequiresALoadedAttachedUsableTarget(
        bool targetLoaded,
        bool targetAttachedToRoot,
        bool targetUsable,
        bool expected) =>
        Assert.Equal(expected, FocusRestoration.ShouldHandoffBeforeDialog(
            targetLoaded,
            targetAttachedToRoot,
            targetUsable));

    private static string FocusRestorerSource() =>
        SourceTree.Read(@"src\PodWin.App\FocusRestorer.cs");

    private static CommandPaletteGroupBounds Group(
        double headerTop,
        double headerBottom,
        bool hasRows,
        double? rowTop,
        double? rowBottom) =>
        new(
            new CommandPaletteHeaderBounds(headerTop, headerBottom),
            hasRows,
            rowTop is { } top && rowBottom is { } bottom
                ? new CommandPaletteRowBounds(top, bottom)
                : null);

    private static string StripComments(string source) =>
        Regex.Replace(source, @"/\*.*?\*/|//[^\r\n]*", string.Empty, RegexOptions.Singleline);

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method signature not found: {signature}");
        var open = source.IndexOf('{', start);
        Assert.True(open >= 0, $"Method body not found: {signature}");
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source.Substring(open, index - open + 1);
        }

        throw new Xunit.Sdk.XunitException($"Unterminated method body: {signature}");
    }

    [Theory]
    [InlineData(FocusedElementKind.None, true, true, true, true)]
    [InlineData(FocusedElementKind.Control, false, true, true, true)]
    [InlineData(FocusedElementKind.Control, true, false, true, true)]
    [InlineData(FocusedElementKind.Control, true, true, false, true)]
    [InlineData(FocusedElementKind.Control, true, true, true, false)]
    [InlineData(FocusedElementKind.FrameworkElement, true, true, false, false)]
    [InlineData(FocusedElementKind.FrameworkElement, false, true, true, true)]
    [InlineData(FocusedElementKind.FrameworkElement, true, false, true, true)]
    [InlineData(FocusedElementKind.Other, false, false, false, false)]
    public void DialogFocusRestoreAllowsOnlyAnAbsentOrInvalidNewTarget(
        FocusedElementKind currentFocusKind,
        bool currentFocusLoaded,
        bool currentFocusAttachedToRoot,
        bool currentFocusUsable,
        bool expected)
    {
        Assert.Equal(expected, FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: true,
            targetUsable: true,
            otherDialogOpen: false,
            currentFocusKind: currentFocusKind,
            currentFocusLoaded: currentFocusLoaded,
            currentFocusAttachedToRoot: currentFocusAttachedToRoot,
            currentFocusUsable: currentFocusUsable,
            currentFocusIsTarget: false));
    }

    [Theory]
    [InlineData(FocusedElementKind.Control, true, true, true, false, false)]
    [InlineData(FocusedElementKind.None, false, false, false, false, true)]
    [InlineData(FocusedElementKind.Control, true, true, true, true, true)]
    [InlineData(FocusedElementKind.Control, false, true, true, false, true)]
    public void DialogFocusRestoreHonorsParkedInvalidAndSecondDialogState(
        FocusedElementKind currentFocusKind,
        bool currentFocusLoaded,
        bool currentFocusAttachedToRoot,
        bool currentFocusUsable,
        bool currentFocusIsParked,
        bool expected)
    {
        Assert.Equal(expected, FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: true,
            targetUsable: true,
            otherDialogOpen: false,
            currentFocusKind: currentFocusKind,
            currentFocusLoaded: currentFocusLoaded,
            currentFocusAttachedToRoot: currentFocusAttachedToRoot,
            currentFocusUsable: currentFocusUsable,
            currentFocusIsTarget: false,
            currentFocusIsParked: currentFocusIsParked));
    }

    [Fact]
    public void DialogFocusRestorePreservesAUsableForeignControl()
    {
        Assert.False(FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: true,
            targetUsable: true,
            otherDialogOpen: false,
            currentFocusKind: FocusedElementKind.Control,
            currentFocusLoaded: true,
            currentFocusAttachedToRoot: true,
            currentFocusUsable: true,
            currentFocusIsTarget: false,
            currentFocusIsParked: false));
    }

    [Fact]
    public void DialogFocusRestoreRefusesToOverwriteFocusWhileASecondDialogIsOpen()
    {
        Assert.False(FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: true,
            targetUsable: true,
            otherDialogOpen: true,
            currentFocusKind: FocusedElementKind.None,
            currentFocusLoaded: false,
            currentFocusAttachedToRoot: false,
            currentFocusUsable: false,
            currentFocusIsTarget: false,
            currentFocusIsParked: true));
    }

    [Fact]
    public void DialogFocusRestoreTreatsANonTabStopControlAsLost()
    {
        Assert.True(FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: true,
            targetUsable: true,
            otherDialogOpen: false,
            currentFocusKind: FocusedElementKind.Control,
            currentFocusLoaded: true,
            currentFocusAttachedToRoot: true,
            currentFocusUsable: false,
            currentFocusIsTarget: false));
    }

    [Fact]
    public void DialogFocusRestoreReturnsToThePreviousTargetWhenItIsStillFocused()
    {
        Assert.True(FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: true,
            targetUsable: true,
            otherDialogOpen: false,
            currentFocusKind: FocusedElementKind.Control,
            currentFocusLoaded: true,
            currentFocusAttachedToRoot: true,
            currentFocusUsable: true,
            currentFocusIsTarget: true));
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void DialogFocusRestoreRequiresAUsableTargetAndNoCoveringDialog(
        bool targetLoaded, bool targetUsable, bool otherDialogOpen)
    {
        Assert.False(FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded,
            targetUsable,
            otherDialogOpen,
            currentFocusKind: FocusedElementKind.None,
            currentFocusLoaded: false,
            currentFocusAttachedToRoot: false,
            currentFocusUsable: false,
            currentFocusIsTarget: false));
    }

    [Fact]
    public void DialogFocusRestoreProductionWiringGuardsTheOnlyFocusCall()
    {
        var source = SourceTree.Read(@"src\PodWin.App\FocusRestorer.cs");
        var method = Regex.Match(source,
            @"(?ms)^    public static void RestoreAfterDialog\(.*?^    \}");
        Assert.True(method.Success);
        var callback = Regex.Match(method.Value,
            @"(?ms)target\.DispatcherQueue\.TryEnqueue\(DispatcherQueuePriority\.Low, \(\) =>\s*\{.*?^        \}\);");
        Assert.True(callback.Success);
        Assert.Contains("TryRestoreAfterDialogNow(target, root, IsParked, closing);",
            callback.Value);
        Assert.Contains("bool IsParked(object? focused) => IsParkedByWinUI(focused) || ReferenceEquals(focused, leftByWinUI);",
            callback.Value);

        var synchronous = Regex.Match(source,
            @"(?ms)^    public static bool TryRestoreAfterDialogNow\(.*?^    \}");
        Assert.True(synchronous.Success);
        Assert.Contains("if (target is null || closing() ||", synchronous.Value);
        Assert.Contains("FocusManager.GetFocusedElement(root);", synchronous.Value);
        Assert.Contains("var focusedFrameworkElement = focused as FrameworkElement;",
            synchronous.Value);
        Assert.Contains("Control => FocusedElementKind.Control", synchronous.Value);
        Assert.Contains("FrameworkElement => FocusedElementKind.FrameworkElement",
            synchronous.Value);
        Assert.Contains("var dialogOpen = VisualTreeHelper.GetOpenPopupsForXamlRoot(root)",
            synchronous.Value);
        Assert.Contains(".Any(popup => popup.Child is ContentDialog)", synchronous.Value);
        Assert.Contains("targetLoaded: target.IsLoaded && target.XamlRoot == root",
            synchronous.Value);
        Assert.Contains("targetUsable: IsUsable(target)", synchronous.Value);
        Assert.Contains("otherDialogOpen: dialogOpen", synchronous.Value);
        Assert.Contains("currentFocusKind: focusedKind", synchronous.Value);
        Assert.Contains("currentFocusLoaded: focusedFrameworkElement?.IsLoaded ?? true",
            synchronous.Value);
        Assert.Contains("currentFocusAttachedToRoot: focusedFrameworkElement is null ||",
            synchronous.Value);
        Assert.Contains("focusedFrameworkElement.XamlRoot == root", synchronous.Value);
        Assert.Contains(
            "currentFocusUsable: focusedControl is null || IsUsable(focusedControl)",
            synchronous.Value);
        Assert.Contains("currentFocusIsTarget: ReferenceEquals(focused, target)",
            synchronous.Value);
        Assert.Contains("currentFocusIsParked: isParked(focused)", synchronous.Value);
        Assert.Matches(@"if \(restore\)\s*target\.Focus\(FocusState\.Programmatic\);",
            synchronous.Value);
        Assert.Single(Regex.Matches(synchronous.Value, @"\.Focus\("));
    }

    [Fact]
    public void NavigationResultsNavigateToTheirShortcutAndSpeakTheShortcut()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search("", ContainerInventoryState.Unknown, null, null);
        var navigationResults = palette.Results.Where(result => result.Kind == CommandPaletteResultKind.Navigation).ToArray();
        var capabilities = PodWinChannelCapabilities.Direct;
        Assert.Equal(ShortcutDestinations(capabilities),
            navigationResults.Select(result => result.Destination).ToArray());
        Assert.Equal(
            ["Ctrl+1", "Ctrl+2", "Ctrl+3", "Ctrl+4", "Ctrl+5", "Ctrl+6", "Ctrl+,"],
            navigationResults.Select(result => result.Shortcut));
        Assert.DoesNotContain(navigationResults, result =>
            result.Destination == NavigationDestination.Compose);

        foreach (var result in navigationResults)
        {
            var shortcut = NavigationShortcutMap.NumberFor(result.Destination!.Value);
            Assert.NotNull(shortcut);
            using var navigation = new NavigationViewModel(new NavigationService(), capabilities);

            Assert.True(NavigationShortcuts.TryNavigate(
                navigation, shortcut.Value, capabilities.IsNavigationAvailable));
            Assert.Equal(result.Destination, navigation.Current);
            Assert.Empty(result.Detail);
            Assert.False(string.IsNullOrWhiteSpace(result.Glyph));
            Assert.StartsWith(result.Title, result.AccessibleName);
            Assert.EndsWith($"Shortcut: {result.Shortcut}", result.AccessibleName);
        }
    }

    [Fact]
    public void NavigationGlyphsMatchTheShellNavigationDefinition()
    {
        var shell = XDocument.Load(SourcePath("MainWindow.xaml"));
        var byTag = new Dictionary<string, NavigationDestination>(StringComparer.OrdinalIgnoreCase)
        {
            ["containers"] = NavigationDestination.Containers,
            ["images"] = NavigationDestination.Images,
            ["volumes"] = NavigationDestination.Volumes,
            ["networks"] = NavigationDestination.Networks,
            ["compose"] = NavigationDestination.Compose,
            ["environment"] = NavigationDestination.Environment,
            ["agentsandboxes"] = NavigationDestination.AgentSandboxes,
        };

        foreach (var (tag, destination) in byTag)
        {
            var item = Assert.Single(shell.Descendants(presentation + "NavigationViewItem"),
                element => (string?)element.Attribute("Tag") == tag);
            var glyph = Assert.Single(item.Descendants(presentation + "FontIcon"));
            Assert.Equal(NavigationGlyphs.For(destination), (string?)glyph.Attribute("Glyph"));
        }

        Assert.Equal("\uE713", NavigationGlyphs.For(NavigationDestination.Settings));
    }

    [Fact]
    public void ActionResultsUseTheirGlyphsWithoutShortcutsOrDetails()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("", ContainerInventoryState.Unknown, null, null);

        var actions = palette.Results.Where(result => result.Kind == CommandPaletteResultKind.Action).ToArray();
        Assert.Equal(
            [CommandPaletteAction.OpenSessionControls, CommandPaletteAction.OpenUserGuide],
            actions.Select(result => result.Action!.Value));
        Assert.All(actions, result =>
        {
            Assert.Empty(result.Detail);
            Assert.Empty(result.Shortcut);
            Assert.Empty(result.ShortcutAccessibleText);
            Assert.Null(result.Destination);
            Assert.Equal(ActionGlyphs.For(result.Action!.Value), result.Glyph);
            Assert.Equal(result.Title, result.AccessibleName);
        });
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void RefreshInventoryVisibilityMatchesPageAndCommandState(
        bool pageHasInventoryRefresh,
        bool canExecute,
        bool expected)
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        ICommandPaletteInventoryRefresh? command = pageHasInventoryRefresh
            ? new InventoryRefreshStub(canExecute)
            : null;

        palette.Search("", ContainerInventoryState.Ready, [], [], command);

        Assert.Equal(
            expected,
            palette.Results.Any(result =>
                result.Action == CommandPaletteAction.RefreshInventory));
    }

    [Fact]
    public void RefreshInventoryPageBoundariesPinConnectionAndBusyState()
    {
        foreach (var pagePath in new[]
                 {
                     @"src\PodWin.App\ContainersPage.xaml.cs",
                     @"src\PodWin.App\ImagesPage.xaml.cs",
                     @"src\PodWin.App\VolumesPage.xaml.cs",
                 })
        {
            var pageSource = SourceTree.Read(pagePath);
            Assert.Contains(
                "public bool CanExecute => ViewModel?.CanRefresh == true;",
                pageSource);
        }

        var windowSource = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.Contains(
            "var canRefresh = canUseRuntime && connectedSession is not null;",
            windowSource);
        var canUseRuntime = Regex.Match(
            windowSource,
            @"(?ms)^    private bool CanUseRuntime\(\)\s*\{.*?^    \}");
        Assert.True(canUseRuntime.Success);
        Assert.Contains("!busy && !closing && !closePending", canUseRuntime.Value);
    }

    [Fact]
    public void RefreshInventoryPinsViewModelAssignmentsAndDialogProviderWiring()
    {
        var windowSource = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.Contains(
            "viewModel.Containers.CanRefresh = viewModel.Images.CanRefresh = canRefresh;",
            windowSource);
        Assert.Contains(
            "viewModel.Volumes.CanRefresh = canRefresh;",
            windowSource);

        var hostSource = SourceTree.Read(@"src\PodWin.App\Shell\ShellCommandPaletteHost.cs");
        Assert.Contains(
            "() => contentFrame.Content as ICommandPaletteInventoryRefresh",
            hostSource);

        var dialogSource = SourceTree.Read(@"src\PodWin.App\CommandPaletteDialog.xaml.cs");
        Assert.Contains(
            "inventoryRefresh());",
            dialogSource);
    }

    [Fact]
    public void RefreshInventoryUsesOneExistingPagePathPerPage()
    {
        AssertRefreshPageContract(
            @"src\PodWin.App\ContainersPage.xaml.cs",
            "pages.RefreshAsync");
        AssertRefreshPageContract(
            @"src\PodWin.App\ImagesPage.xaml.cs",
            "pages.RefreshAsync");
        AssertRefreshPageContract(
            @"src\PodWin.App\VolumesPage.xaml.cs",
            "pages.RefreshVolumesAsync");
    }

    [Fact]
    public void ContainerRefreshKeepsThePlaceOfTheListThroughTheOneSharedKeeper()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs");
        Assert.Contains("public Task ExecuteAsync() => refreshPlace.KeepAsync(pages.RefreshAsync);", source);

        var keeper = Regex.Match(
            SourceTree.Read(@"src\PodWin.App\Controls\RefreshPlaceKeeper.cs"),
            @"(?ms)^    public async Task KeepAsync\(.*?^    \}");
        Assert.True(keeper.Success);
        var begin = keeper.Value.IndexOf("Begin(", StringComparison.Ordinal);
        Assert.True(
            begin >= 0 && begin < keeper.Value.LastIndexOf("await refresh()", StringComparison.Ordinal),
            "the place of the list must be captured before refreshing inventory");
    }

    [Fact]
    public void SearchMatchesRefreshInventoryLabelWithTheRefreshGlyph()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("inventory", ContainerInventoryState.Ready, [], [],
            new InventoryRefreshStub(true));

        var action = Assert.Single(palette.Results,
            result => result.Action == CommandPaletteAction.RefreshInventory);
        Assert.Equal("Refresh inventory", action.Title);
        Assert.Equal("\uE72C", action.Glyph);
        Assert.Equal(action.Title, action.AccessibleName);
    }

    [Fact]
    public async Task RefreshInventoryDispatchesExactlyOncePerInvoke()
    {
        var command = new InventoryRefreshStub(true);

        Assert.True(await CommandPaletteViewModel.TryExecuteInventoryRefreshAsync(command));
        Assert.Equal(1, command.DispatchCount);

        Assert.True(await CommandPaletteViewModel.TryExecuteInventoryRefreshAsync(command));
        Assert.Equal(2, command.DispatchCount);

        var disabled = new InventoryRefreshStub(false);
        Assert.False(await CommandPaletteViewModel.TryExecuteInventoryRefreshAsync(disabled));
        Assert.Equal(0, disabled.DispatchCount);
    }

    [Theory]
    [InlineData("session controls", CommandPaletteAction.OpenSessionControls, "Open session controls")]
    [InlineData("user guide", CommandPaletteAction.OpenUserGuide, "Open user guide")]
    public void SearchMatchesQuickActions(
        string query, CommandPaletteAction expectedAction, string expectedTitle)
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search(query, ContainerInventoryState.Unknown, null, null);

        var action = Assert.Single(palette.Results, result => result.Kind == CommandPaletteResultKind.Action);
        Assert.Equal(expectedAction, action.Action);
        Assert.Equal(expectedTitle, action.Title);
    }

    [Theory]
    [InlineData("Volumes")]
    [InlineData("Images")]
    [InlineData("Compose")]
    [InlineData("container")]
    public void ActionSearchTextDoesNotMatchInventoryOrPageFilters(string query)
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search(query, ContainerInventoryState.Unknown, null, null);

        Assert.DoesNotContain(palette.Results, result => result.Kind == CommandPaletteResultKind.Action);
    }

    [Theory]
    [InlineData(CommandPaletteAction.OpenSessionControls, "session controls")]
    [InlineData(CommandPaletteAction.OpenUserGuide, "user guide")]
    public void QuickActionsActivateWithoutDispatchingRuntimeWork(
        CommandPaletteAction action, string query)
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search(query, ContainerInventoryState.Unknown, null, null);

        Assert.True(palette.TryActivateSelected(out var result));
        Assert.Equal(CommandPaletteResultKind.Action, result!.Kind);
        Assert.Equal(action, result.Action);
        Assert.Null(result.Destination);
        Assert.Null(result.Container);
        Assert.Null(result.Image);
    }

    [Fact]
    public void MainWindowBindsCtrlDigitAcceleratorsToEveryNavigationShortcut()
    {
        var shell = XDocument.Load(SourcePath("MainWindow.xaml"));
        var accelerators = shell.Descendants(presentation + "KeyboardAccelerator").ToArray();

        for (var number = 1; number <= 6; number++)
        {
            var accelerator = Assert.Single(accelerators, element => (string?)element.Attribute("Key") == $"Number{number}");
            Assert.Equal("Control", (string?)accelerator.Attribute("Modifiers"));
            Assert.Equal("NavigationAccelerator_Invoked", (string?)accelerator.Attribute("Invoked"));
        }
        Assert.DoesNotContain(accelerators, element =>
            (string?)element.Attribute("Key") is "Number7" or "Number8");
        var code = File.ReadAllText(SourcePath("MainWindow.xaml.cs"));
        Assert.Contains("args.Key == (VirtualKey)188", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadyInventoryGroupsResultsAsPagesContainersAndImages()
    {
        var (container, image) = ContainerAndImageRows();
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("container", ContainerInventoryState.Ready, [container], [image]);

        Assert.Equal(["Pages", "Containers", "Images"], palette.ResultGroups.Select(group => group.Name));
        Assert.Equal(["Pages", "Containers", "Images"], palette.ResultGroups.Select(group => group.ToString()));
        Assert.Equal(palette.Results, palette.ResultGroups.SelectMany(group => group.Items));
    }

    [Fact]
    public void EmptyQueryShowsPagesThenActionsWithEveryPageShortcut()
    {
        var (container, image) = ContainerAndImageRows();
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("", ContainerInventoryState.Ready, [container], [image]);

        Assert.Equal(["Pages", "Actions"], palette.ResultGroups.Select(group => group.Name));
        var pages = palette.ResultGroups[0];
        Assert.Equal(ShortcutDestinations(PodWinChannelCapabilities.Direct),
            pages.Items.Select(item => item.Destination).ToArray());
        Assert.DoesNotContain(pages.Items, item =>
            item.Destination == NavigationDestination.Compose);
        var actions = palette.ResultGroups[1];
        Assert.Equal(
            [CommandPaletteAction.OpenSessionControls, CommandPaletteAction.OpenUserGuide],
            actions.Items.Select(item => item.Action!.Value));
        Assert.All(actions.Items, action => Assert.Null(action.Destination));
    }

    [Theory]
    [InlineData(ContainerInventoryState.Failed)]
    [InlineData(ContainerInventoryState.Unknown)]
    public void UnavailableInventoryLeavesOnlyThePageGroup(ContainerInventoryState inventoryState)
    {
        var (container, image) = ContainerAndImageRows();
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("container", inventoryState, [container], [image]);

        Assert.Equal(["Pages"], palette.ResultGroups.Select(group => group.Name));
    }

    [Fact]
    public void MoveSelectionCrossesGroupsAndClampsAtBothEnds()
    {
        var (container, image) = ContainerAndImageRows();
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search("container", ContainerInventoryState.Ready, [container], [image]);
        Assert.Equal(3, palette.Results.Count);
        var page = palette.Results[0];
        var containerResult = palette.Results[1];
        var imageResult = palette.Results[2];

        palette.SelectedResult = page;
        palette.MoveSelection(1);
        Assert.Equal(containerResult, palette.SelectedResult);

        palette.MoveSelection(-1);
        Assert.Equal(page, palette.SelectedResult);

        palette.MoveSelection(-1);
        Assert.Equal(page, palette.SelectedResult);

        palette.MoveSelection(1);
        palette.MoveSelection(1);
        palette.MoveSelection(1);
        Assert.Equal(imageResult, palette.SelectedResult);
    }

    [Fact]
    public void MoveSelectionWithoutSelectionStartsAtTheFirstOrLastResult()
    {
        var (container, image) = ContainerAndImageRows();
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search("container", ContainerInventoryState.Ready, [container], [image]);

        palette.SelectedResult = null;
        palette.MoveSelection(1);
        Assert.Equal(palette.Results[0], palette.SelectedResult);

        palette.SelectedResult = null;
        palette.MoveSelection(-1);
        Assert.Equal(palette.Results[^1], palette.SelectedResult);
    }

    [Fact]
    public void MoveSelectionIsANoOpWithoutResults()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);
        palette.Search("no-such-palette-result", ContainerInventoryState.Ready, [], []);
        Assert.Empty(palette.Results);

        palette.MoveSelection(1);
        palette.MoveSelection(-1);

        Assert.Null(palette.SelectedResult);
    }

    [Theory]
    [InlineData("Volumes", "1 result")]
    [InlineData("", "9 results")]
    [InlineData("no-such-palette-result", "0 results")]
    public void ResultSummaryAnnouncesSingularPluralAndEmptyCounts(string query, string expected)
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search(query, ContainerInventoryState.Unknown, null, null);

        Assert.Equal(expected, palette.ResultSummary);
    }

    [Fact]
    public void EmptyQueryResultSummaryUsesTheNavigablePageCount()
    {
        var palette = new CommandPaletteViewModel(LocalizationTests.English);

        palette.Search("", ContainerInventoryState.Unknown, null, null);

        var expected = CountText.Format(
            ShortcutDestinations(PodWinChannelCapabilities.Direct).Length +
            // Open session controls and user guide; Refresh inventory is conditional.
            2,
            "CommandPaletteResultCountOne",
            "CommandPaletteResultCountMany",
            LocalizationTests.English);
        Assert.Equal(expected, palette.ResultSummary);
    }

    // A page reads through one existing path of its own, once. It calls it, or hands it to LiveText.Confirming, which
    // calls it and has the lines that report the read say it again when the person asked for it.
    private static void AssertRefreshPageContract(string pagePath, string expectedRead)
    {
        var source = SourceTree.Read(pagePath);
        Assert.Contains(
            "private async void Refresh_Click(object sender, RoutedEventArgs e) => await ExecuteAsync();",
            source);

        var execute = Regex.Match(
            source,
            @"(?ms)^    public (?:async )?Task ExecuteAsync\(\).*?" +
            @"(?=^    (?:public|private|internal|protected))");
        Assert.True(execute.Success, $"{pagePath} must expose the shared ExecuteAsync path.");
        Assert.Single(Regex.Matches(execute.Value, $@"\b{Regex.Escape(expectedRead)}\b"));
        Assert.DoesNotContain(
            expectedRead == "pages.RefreshVolumesAsync"
                ? "pages.RefreshAsync"
                : "pages.RefreshVolumesAsync",
            execute.Value);
    }

    private sealed class InventoryRefreshStub(bool canExecute) : ICommandPaletteInventoryRefresh
    {
        public bool CanExecute { get; } = canExecute;

        public int DispatchCount { get; private set; }

        public Task ExecuteAsync()
        {
            DispatchCount++;
            return Task.CompletedTask;
        }
    }

    private static NavigationDestination?[] ShortcutDestinations(
        PodWinChannelCapabilities? capabilities = null)
    {
        capabilities ??= PodWinChannelCapabilities.Direct;
        var destinations = new List<NavigationDestination?>();
        foreach (var shortcut in new[]
                 {
                     1, 2, 3, 4, 5, 6, NavigationShortcutMap.CommaKeyCode
                 })
        {
            NavigationShortcutMap.TryGetDestination(shortcut, out var destination);
            if (capabilities.IsNavigationAvailable(destination))
                destinations.Add(destination);
        }
        return destinations.ToArray();
    }

    private static (ContainerSummary Container, ImageListItem Image) ContainerAndImageRows() =>
        (new ContainerSummary("container-id", "container-api", "busybox", "running", "Up", ""),
         new ImageListItem(new ImageSummary("sha256:bbbb", "example/container-api", "latest", "1 MB"),
             0, "Not reported", "Not in use"));

    private static XDocument LoadDialog()
    {
        using var stream = typeof(CommandPaletteTests).Assembly
            .GetManifestResourceStream("PodWin.UiSource.CommandPaletteDialog.xaml")
            ?? throw new InvalidOperationException("Missing embedded command palette XAML.");
        return XDocument.Load(stream);
    }

    private static string SourcePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "ShellSource", name);
}
