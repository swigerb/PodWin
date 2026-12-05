using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageDetailsTests
{
    private const string digest = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly RuntimeSession session = new(4, "private-session");
    private const string discovery =
        """{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":4,"Name":"private-session"}]}}""";

    [Fact]
    public async Task ImageInspectUsesInspectGateAndTheExactConnectedSession()
    {
        var runner = new InspectRunner();
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(new(runner), new ConfirmDialogs(), prerequisites);
        await service.ConnectAsync(session, CancellationToken.None);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        var image = new ImageSummary(digest, "example", "latest", "1 MB");

        var result = await service.ReadImageInspectAsync(session, image, CancellationToken.None);

        Assert.Equal(digest, result.Id);
        Assert.Equal([RuntimeOperation.Inspect], prerequisites.Calls);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "image", "inspect", "--format", "json", image.Id], runner.Calls[1]);

        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReadImageInspectAsync(session with { Id = 5 }, image, CancellationToken.None));
        Assert.Empty(prerequisites.Calls);
        Assert.Empty(runner.Calls);

        prerequisites.Report = new([new(PrerequisiteFailure.PlatformMissing)]);
        await Assert.ThrowsAsync<RuntimePrerequisiteException>(() =>
            service.ReadImageInspectAsync(session, image, CancellationToken.None));
        Assert.Equal([RuntimeOperation.Inspect], prerequisites.Calls);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task ImageInspectRefusesAResponseForADifferentImageId()
    {
        const string differentDigest = "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var runner = new InspectRunner
        {
            InspectOutput = $$"""[{"Id":"{{differentDigest}}","Parent":"","Comment":"","Created":"2026-01-01T00:00:00Z","Author":"test","Architecture":"amd64","Os":"linux","Size":1024,"RepoTags":[],"RepoDigests":[]}]"""
        };
        var service = new ConnectionService(new(runner), new ConfirmDialogs(), new FakeRuntimePrerequisites());
        await service.ConnectAsync(session, CancellationToken.None);
        runner.Calls.Clear();
        var image = new ImageSummary(digest, "example", "latest", "1 MB");

        await Assert.ThrowsAsync<FormatException>(() =>
            service.ReadImageInspectAsync(session, image, CancellationToken.None));

        Assert.Equal(["info", "--format", "json"], runner.Calls[0]);
        Assert.Equal(["--session", session.Name, "image", "inspect", "--format", "json", image.Id], runner.Calls[1]);
        Assert.Equal(2, runner.Calls.Count);
    }

    [Fact]
    public async Task EnvironmentIsMaskedUntilRevealedAndDiscardClearsSensitiveData()
    {
        var inspect = CreateInspect(["API_KEY=<secret-value>"]);
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(inspect), _ => []);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal("API_KEY=<redacted>", Assert.Single(viewModel.EnvironmentVariables));
        Assert.DoesNotContain("<secret-value>", Assert.Single(viewModel.EnvironmentVariables));
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.True(viewModel.CanReveal);
        Assert.Equal("Reveal values", viewModel.RevealLabel);
        Assert.Equal("Reveal environment values for this image", viewModel.RevealAccessibleName);
        Assert.DoesNotContain("volume", viewModel.RevealAccessibleName, StringComparison.OrdinalIgnoreCase);

        viewModel.RevealEnvironmentValues();

        Assert.Equal("API_KEY=<secret-value>", Assert.Single(viewModel.EnvironmentVariables));
        Assert.True(viewModel.EnvironmentValuesRevealed);
        Assert.False(viewModel.CanReveal);
        Assert.Equal("Values revealed", viewModel.RevealLabel);
        Assert.Equal("Environment values revealed for this image", viewModel.RevealAccessibleName);
        Assert.DoesNotContain("volume", viewModel.RevealAccessibleName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("re-masked", viewModel.EnvironmentNotice, StringComparison.Ordinal);
        Assert.DoesNotContain("never copied", LocalizationTests.English.GetString(
            "ImageDetailsEnvironmentNoticeRedacted"), StringComparison.OrdinalIgnoreCase);

        viewModel.Discard();

        Assert.False(viewModel.HasInspect);
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.Empty(viewModel.EnvironmentVariables);
        Assert.Empty(viewModel.Layers);
        Assert.Empty(viewModel.LayerRows);
        Assert.Empty(viewModel.Overview);
        Assert.Empty(viewModel.OverviewRows);
        Assert.Empty(viewModel.UsedByItems);
        Assert.Empty(viewModel.Configuration);
        Assert.Empty(viewModel.ConfigurationRows);
    }

    [Fact]
    public async Task FailedInspectUsesSafeFailureMessage()
    {
        var viewModel = new ImageDetailsViewModel(new KeyStrings(),
            _ => Task.FromException<ImageInspect>(new IOException("secret runtime output")),
            _ => null);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.False(viewModel.HasInspect);
        Assert.False(viewModel.IsLoading);
        Assert.Equal("ImageDetailsFailed", viewModel.Status);
        Assert.DoesNotContain("secret runtime output", viewModel.Status);
    }

    [Fact]
    public async Task OlderLoadCannotApplyAfterANewerLoadStarts()
    {
        var firstResult = new TaskCompletionSource<ImageInspect>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondResult = new TaskCompletionSource<ImageInspect>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var viewModel = new ImageDetailsViewModel(new KeyStrings(),
            _ => Interlocked.Increment(ref reads) == 1 ? firstResult.Task : secondResult.Task,
            _ => []);
        var firstLoad = viewModel.LoadAsync(CancellationToken.None);

        var secondLoad = viewModel.LoadAsync(CancellationToken.None);
        firstResult.SetResult(CreateInspect([], ["stale-layer"]));
        await firstLoad;

        Assert.Null(viewModel.Inspect);
        Assert.Empty(viewModel.Layers);
        Assert.Equal("ImageDetailsLoading", viewModel.Status);
        Assert.True(viewModel.IsLoading);

        var currentInspect = CreateInspect([], ["current-layer"]);
        secondResult.SetResult(currentInspect);
        await secondLoad;

        Assert.Same(currentInspect, viewModel.Inspect);
        Assert.Equal(["current-layer"], viewModel.Layers);
        Assert.Equal("ImageDetailsReady", viewModel.Status);
    }

    [Fact]
    public async Task TenThousandLayersRemainTheOriginalVirtualizableArray()
    {
        var layers = Enumerable.Range(0, 10_000).Select(index => $"sha256:{index:x64}").ToArray();
        var viewModel = CreateViewModel(CreateInspect([], layers));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Same(layers, viewModel.Layers);
        Assert.Equal(10_000, viewModel.LayerRows.Count);

        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ImageDetailsDialog.xaml"));
        var layersSection = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(Xaml + "Name") == "LayersSection");
        var list = Assert.Single(layersSection.Descendants(), element =>
            element.Name.LocalName == "ListView" &&
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImageDetailsLayerList");
        Assert.Equal("{x:Bind ViewModel.LayerRows, Mode=OneWay}", (string?)list.Attribute("ItemsSource"));
        Assert.NotNull(list.Element(Presentation + "ListView.ItemsPanel")?
            .Descendants(Presentation + "ItemsStackPanel").SingleOrDefault());
        Assert.DoesNotContain(list.Ancestors(), element => element.Name.LocalName == "ScrollViewer");
    }

    [Fact]
    public void EnvironmentSectionScrollsControlsAndKeepsARealizedListAtDoubleText()
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ImageDetailsDialog.xaml"));
        var section = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "EnvironmentSection");
        Assert.Equal("ScrollViewer", section.Name.LocalName);

        var list = Assert.Single(section.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "ImageDetailsEnvironmentList");
        Assert.Equal("{StaticResource PodWinDetailsListMinHeight}",
            (string?)list.Attribute("MinHeight"));
        Assert.Equal("{StaticResource PodWinDetailsListMaxHeight}",
            (string?)list.Attribute("MaxHeight"));
        Assert.Contains(section, list.Ancestors());

        var reveal = Assert.Single(section.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImageDetailsReveal");
        Assert.Equal("{StaticResource PodWinDialogActionMaxWidth}",
            (string?)reveal.Attribute("MaxWidth"));
        Assert.Equal("Left", (string?)reveal.Attribute("HorizontalAlignment"));
        var revealLayout = Assert.IsAssignableFrom<XElement>(reveal.Elements().Single(
            element => element.Name.LocalName == "Grid"));
        Assert.Contains(revealLayout.Descendants(Presentation + "ColumnDefinition"),
            column => (string?)column.Attribute("Width") == "*");
        var revealLabel = Assert.Single(revealLayout.Descendants(Presentation + "TextBlock"));
        Assert.Equal("Wrap", (string?)revealLabel.Attribute("TextWrapping"));
    }

    [Fact]
    public void UsedByUsesOnlyCurrentSnapshotAndStaleImageIdentityIsRefused()
    {
        var image = new ImageSummary(digest, "example", "latest", "1 MB");
        ContainerSummary[] containers =
        [
            new("one", "web", digest, "exited", "Stopped", ""),
            new("two", "worker", "example:latest", "running", "Up", "")
        ];
        var viewModel = new ImagesViewModel(new KeyStrings()) { CanRefresh = true };
        viewModel.Apply([image], containers);
        var row = Assert.Single(viewModel.Items);

        Assert.True(viewModel.CanUseIdentity(row));
        Assert.Equal(["web (ID: one)", "worker (ID: two)"],
            viewModel.FindContainersUsing(CreateInspect([]))!.Select(container =>
                $"{container.Name} (ID: {container.Id})"));

        viewModel.Apply([image with { Id = "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" }],
            containers);

        Assert.False(viewModel.CanUseIdentity(row));
        Assert.False(viewModel.CanUseIdentity(image));
    }

    [Fact]
    public void ImageIdentityIsRefusedWhenInventoryIsNotReady()
    {
        var inventory = new ContainersViewModel(LocalizationTests.English);
        var viewModel = new ImagesViewModel(new KeyStrings(), inventory) { CanRefresh = true };
        var image = new ImageSummary(digest, "example", "latest", "1 MB");
        viewModel.Apply([image], []);
        inventory.Apply([]);
        Assert.True(viewModel.CanUseIdentity(image));

        inventory.Invalidate();

        Assert.Equal(ContainerInventoryState.Stale, viewModel.InventoryState);
        Assert.False(viewModel.CanUseIdentity(image));
    }

    [Fact]
    public async Task UsedByListIsBoundedToOneHundredRows()
    {
        var containers = Enumerable.Range(0, 105)
            .Select(index => new ContainerSummary(index.ToString(CultureInfo.InvariantCulture),
                $"container-{index}", digest, "exited", "", ""))
            .ToArray();
        var viewModel = new ImageDetailsViewModel(new KeyStrings(),
            _ => Task.FromResult(CreateInspect([])), _ => containers);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal(100, viewModel.UsedBy.Count);
        Assert.Equal(100, viewModel.UsedByItems.Count);
        Assert.Equal("ImageDetailsUsedByMore", viewModel.UsedByStatus);
    }

    [Fact]
    public void ImageDetailsUiUsesLocalizedAccessibleActionsAndVirtualizedLayers()
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var resources = XDocument.Load(LocalizationPath()).Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
        var dialog = XDocument.Load(AppSource("ImageDetailsDialog.xaml"));
        var imagesPage = XDocument.Load(AppSource("ImagesPage.xaml"));

        var sectionItems = dialog.Descendants().Where(element => element.Name.LocalName == "SelectorBarItem").ToList();
        Assert.Equal(5, sectionItems.Count);
        foreach (var tab in sectionItems)
        {
            var uid = (string)tab.Attribute(xaml + "Uid")!;
            Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(uid + ".Text")));
            Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(uid + ".AutomationProperties.Name")));
        }

        foreach (var key in new[]
        {
            "ImageDetailsDialog.Title", "ImageDetailsDialog.CloseButtonText",
            "ImageDetailsReveal.AccessKey", "ImageDetailsEnvironmentNotice.Text",
            "ImageDetailsLayerCount", "ImageDetailsUsedByUnknown", "ImageDetailsUsedByView.Content",
            "ImageDetailsUsedByView.AutomationProperties.Name", "ImageDetailsCopyImageId",
            "ImageDetailsSizeFormat", "ImageDetailsCopyConfiguration", "ImageDetailsCopyLayer",
            "ImageDetailsEnvironmentNoticeRevealed", "ImageDetailsRevealAccessibleName",
            "ImageDetailsValuesRevealedAccessibleName"
        })
            Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(key)), key);

        Assert.Equal("M", resources["ImageDetailsReveal.AccessKey"]);
        Assert.Contains("ImageDetailsLayerList", File.ReadAllText(AppSource("ImageDetailsDialog.xaml")));
        var overview = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImageDetailsOverview");
        Assert.Equal("PropertyGridControl", overview.Name.LocalName);
        Assert.Equal("ImageDetailsOverview", (string?)overview.Attribute("AutomationIdPrefix"));
        Assert.Equal("{x:Bind ViewModel.OverviewRows, Mode=OneWay}", (string?)overview.Attribute("ItemsSource"));
        Assert.Equal("Overview_CopyRequested", (string?)overview.Attribute("CopyRequested"));
        var configuration = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImageDetailsConfiguration");
        Assert.Equal("PropertyGridControl", configuration.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.ConfigurationRows, Mode=OneWay}",
            (string?)configuration.Attribute("ItemsSource"));
        Assert.Equal("True", (string?)configuration.Attribute("CollapseLongValues"));
        var environmentValue = Assert.Single(dialog.Descendants(), element =>
            element.Name.LocalName == "DataTemplate" &&
            (string?)element.Attribute(xaml + "DataType") == "x:String")
            .Descendants(Presentation + "TextBlock").Single();
        Assert.Equal("Wrap", (string?)environmentValue.Attribute("TextWrapping"));
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)environmentValue.Attribute("FontFamily"));
        var layerList = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImageDetailsLayerList");
        Assert.Equal("{x:Bind ViewModel.LayerRows, Mode=OneWay}", (string?)layerList.Attribute("ItemsSource"));
        var layerCopy = Assert.Single(layerList.Descendants(Presentation + "Button"));
        Assert.Equal("{x:Bind CopyName}", (string?)layerCopy.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind CopyAutomationId}",
            (string?)layerCopy.Attribute("AutomationProperties.AutomationId"));
        var layerBorder = Assert.Single(layerList.Descendants(Presentation + "Border"));
        Assert.Equal("{StaticResource PodWinCardStyle}", (string?)layerBorder.Attribute("Style"));
        var layerDigest = Assert.Single(layerList.Descendants(Presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") == "{x:Bind ShortDigest}");
        Assert.Equal("{x:Bind Digest}", (string?)layerDigest.Attribute("ToolTipService.ToolTip"));
        var revealLabel = Assert.Single(dialog.Descendants(Presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") ==
                "{x:Bind ViewModel.RevealLabel, Mode=OneWay}");
        Assert.Null(revealLabel.Attribute(xaml + "Uid"));
        var revealCheckGlyph = Assert.Single(dialog.Descendants(Presentation + "FontIcon"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "ImageDetailsRevealCheckGlyph");
        Assert.Equal("{x:Bind ViewModel.EnvironmentValuesRevealed, Mode=OneWay}",
            (string?)revealCheckGlyph.Attribute("Visibility"));
        Assert.NotNull(dialog.Descendants(Presentation + "TextBlock")
            .Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "ImageDetailsEnvironmentStatus"));
        var usedByList = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImageDetailsUsedByList");
        Assert.Equal("{x:Bind ViewModel.UsedByItems, Mode=OneWay}", (string?)usedByList.Attribute("ItemsSource"));
        var viewLink = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImageDetailsUsedByView");
        Assert.Equal("{x:Bind ViewAutomationId}", (string?)viewLink.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind IsAvailable}", (string?)viewLink.Attribute("IsEnabled"));
        var dialogCode = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ImageDetailsDialog.xaml.cs"));
        Assert.Contains("Overview_CopyRequested(object? sender, PropertyRow row)", dialogCode,
            StringComparison.Ordinal);
        Assert.Contains("ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance", dialogCode,
            StringComparison.Ordinal);
        Assert.Contains("NativeSmokeRuntime.Instance.CopyInspectText(value)", dialogCode,
            StringComparison.Ordinal);
        Assert.Contains("CopyValue(row.Digest)", dialogCode,
            StringComparison.Ordinal);
        Assert.Contains("Configuration_CopyRequested(object? sender, PropertyRow row)", dialogCode,
            StringComparison.Ordinal);
        Assert.Contains("=> CopyValue(row.Value);", dialogCode, StringComparison.Ordinal);

        Assert.DoesNotContain(imagesPage.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImagesDetails");
        Assert.Contains(imagesPage.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "ImageDetailsAction");
        Assert.False(resources.ContainsKey("ImageDetailsRevealLabel.Text"));
    }

    [Fact]
    public async Task OverviewRowsProvideOrderedLabelsReadableSizeAndCreatedTooltip()
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var inspect = CreateInspect([], size: 1_048_576);
            var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
                _ => Task.FromResult(inspect), _ => []);

            await viewModel.LoadAsync(CancellationToken.None);

            Assert.Equal(["Id", "Tags", "Digests", "Created", "Author", "Architecture",
                    "OperatingSystem", "Size", "Parent", "Comment"],
                viewModel.OverviewRows.Select(row => row.Key));
            var id = viewModel.OverviewRows[0];
            Assert.Equal(digest, id.Value);
            Assert.True(id.IsMonospace);
            Assert.Equal("Copy image ID", id.CopyName);
            var created = viewModel.OverviewRows.Single(row => row.Key == "Created");
            Assert.Equal(inspect.Created, created.ValueTooltip);
            Assert.Equal(DateTimeOffset.Parse(inspect.Created, CultureInfo.InvariantCulture)
                .ToLocalTime().ToString("g", CultureInfo.CurrentCulture), created.Value);
            Assert.Equal("1 MB (1,048,576 bytes)",
                viewModel.OverviewRows.Single(row => row.Key == "Size").Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
        }
    }

    [Fact]
    public async Task TableAndDetailsUseTheSameReadableImageSize()
    {
        const long sizeBytes = 10_400_000_000;
        var inspect = CreateInspect([], size: sizeBytes);
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(inspect), _ => []);

        await viewModel.LoadAsync(CancellationToken.None);

        var tableSize = ImagesViewModel.FormatSize(sizeBytes.ToString(CultureInfo.InvariantCulture) + " B");
        var detailsSize = viewModel.OverviewRows.Single(row => row.Key == "Size").Value;
        Assert.Equal("9.7 GB", tableSize);
        Assert.StartsWith(tableSize + " (", detailsSize, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LayerRowsAreNumberedInRootFsOrderWithoutInventedSizes()
    {
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(CreateInspect([], ["sha256:base", "sha256:next"])), _ => []);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal([(1, "sha256:base"), (2, "sha256:next")],
            viewModel.LayerRows.Select(row => (row.Index, row.Digest)));
        Assert.Equal("sha256:aaaaaaaaaaaa",
            new ImageDetailsLayerRow(1, digest, "Copy").ShortDigest);
        Assert.StartsWith("ImageDetailsLayerCopy_", viewModel.LayerRows[0].CopyAutomationId);
        Assert.Equal("Copy layer 1 digest", viewModel.LayerRows[0].CopyName);
        Assert.Equal("Copy layer 2 digest", viewModel.LayerRows[1].CopyName);
    }

    [Fact]
    public async Task ConfigurationLabelsKeepJsonLookingStringsQuoted()
    {
        var viewModel = CreateViewModel(CreateInspect([], labels: new()
        {
            ["n"] = "123",
            ["b"] = "true",
            ["z"] = "null"
        }));

        await viewModel.LoadAsync(CancellationToken.None);

        var labels = viewModel.ConfigurationRows.Single(row => row.Key == "Labels").Value;
        Assert.Contains("\"n\": \"123\"", labels, StringComparison.Ordinal);
        Assert.Contains("\"b\": \"true\"", labels, StringComparison.Ordinal);
        Assert.Contains("\"z\": \"null\"", labels, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LongConfigurationValuesArePrettyJsonAndExpandable()
    {
        var metadata = $$"""[{"id":"{{new string('x', 130)}}" }]""";
        var inspect = CreateInspect([], metadata: new()
        {
            ["devcontainer.metadata"] = metadata
        });
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(inspect), _ => []);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal(["Command", "Entrypoint", "WorkingDirectory", "User", "StopSignal",
                "ExposedPorts", "Volumes", "Labels", "Metadata"],
            viewModel.ConfigurationRows.Select(row => row.Key));
        var row = viewModel.ConfigurationRows.Single(item => item.Key == "Metadata");
        Assert.True(row.Value.Length > PropertyRow.LongValueThreshold);
        Assert.Contains(Environment.NewLine, row.Value);
        Assert.Contains("\"devcontainer.metadata\":", row.Value);
        Assert.Contains("\"id\":", row.Value);
        Assert.DoesNotContain("\\\"", row.Value);
        Assert.Equal("Copy full configuration value", row.CopyName);
        Assert.True(row.IsMonospace);
    }

    [Theory]
    [InlineData(PropertyRow.LongValueThreshold, false)]
    [InlineData(PropertyRow.LongValueThreshold + 1, true)]
    public async Task LongConfigurationCopyActionUsesTheSharedBoundary(int length, bool expectsCopy)
    {
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(CreateInspect([], workingDirectory: new string('x', length))), _ => []);

        await viewModel.LoadAsync(CancellationToken.None);

        var row = viewModel.ConfigurationRows.Single(item => item.Key == "WorkingDirectory");
        Assert.Equal(length, row.Value.Length);
        Assert.Equal(expectsCopy, row.CopyName is not null);
    }

    [Fact]
    public async Task ConfigurationJsonPreservesShellCharactersAndUnicodeForDisplayAndCopy()
    {
        const string command = "a && b > /dev/null < input 'quoted' + José";
        const string label = "npm i && echo <ok> 'café' +";
        var inspect = CreateInspect(
            [],
            command: [command],
            labels: new() { ["purpose"] = label },
            metadata: new() { ["devcontainer.metadata"] = """{"script":"npm i && echo <ok> 'café' +"}""" });
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(inspect), _ => []);

        await viewModel.LoadAsync(CancellationToken.None);

        var displayed = viewModel.ConfigurationRows.ToDictionary(row => row.Key, row => row.Value);
        Assert.Contains(command, displayed["Command"], StringComparison.Ordinal);
        Assert.Contains(label, displayed["Labels"], StringComparison.Ordinal);
        Assert.Contains("npm i && echo <ok> 'café' +", displayed["Metadata"], StringComparison.Ordinal);
        Assert.All(displayed.Values, value => Assert.DoesNotContain("\\u00", value, StringComparison.Ordinal));
        Assert.Contains("José", displayed["Command"], StringComparison.Ordinal);

        var dialogCode = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ImageDetailsDialog.xaml.cs"));
        Assert.Contains("Configuration_CopyRequested(object? sender, PropertyRow row)", dialogCode,
            StringComparison.Ordinal);
        Assert.Contains("=> CopyValue(row.Value);", dialogCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UsedByItemsKeepContainerIdentityAndRecheckNavigationAvailability()
    {
        var container = new ContainerSummary("smoke-container", "smoke-web", digest, "running", "Up", "");
        var available = true;
        var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
            _ => Task.FromResult(CreateInspect([])), _ => [container],
            image: null, canUseContainer: _ => available);

        await viewModel.LoadAsync(CancellationToken.None);

        var item = Assert.Single(viewModel.UsedByItems);
        Assert.Same(container, item.Container);
        Assert.Equal("smoke-web", item.Name);
        Assert.Equal("smoke-contai", item.ShortId);
        Assert.StartsWith("ImageUsedByView_", item.ViewAutomationId);
        Assert.True(item.IsAvailable);
        Assert.True(viewModel.CanViewContainer(item));

        available = false;
        Assert.False(viewModel.CanViewContainer(item));
    }

    [Fact]
    public async Task UsedByOverflowCountUsesCultureAwareGrouping()
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var containers = Enumerable.Range(0, 1001)
                .Select(index => new ContainerSummary(index.ToString(CultureInfo.InvariantCulture),
                    "container-" + index, digest, "exited", "", ""))
                .ToArray();
            var viewModel = new ImageDetailsViewModel(LocalizationTests.English,
                _ => Task.FromResult(CreateInspect([])), _ => containers);

            await viewModel.LoadAsync(CancellationToken.None);

            Assert.Contains("1.001", viewModel.UsedByStatus, StringComparison.Ordinal);
            Assert.Equal(100, viewModel.UsedByItems.Count);
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
        }
    }

    [Fact]
    public void ViewInContainersReusesCommandPaletteNavigationWithoutARead()
    {
        var mainWindow = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "MainWindow.xaml.cs"));
        var method = Assert.Single(Regex.Matches(mainWindow,
            @"(?ms)^    private void ShowContainer\(.*?^    \}")).Value;
        Assert.Contains("navigation.NavigateCommand.Execute(NavigationDestination.Containers);", method,
            StringComparison.Ordinal);
        Assert.Contains("page.FocusPaletteResult(container);", method, StringComparison.Ordinal);
        Assert.DoesNotContain("RefreshAsync", method, StringComparison.Ordinal);
        Assert.DoesNotContain("Inspect", method, StringComparison.Ordinal);
        Assert.Matches(@"ShowContainer,\s+lifetime\.Token", mainWindow);

        var paletteHost = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Shell", "ShellCommandPaletteHost.cs"));
        var activation = Assert.Single(Regex.Matches(paletteHost,
            @"(?ms)^    private async Task ActivatePaletteResultAsync\(.*?^    \}")).Value;
        Assert.Contains("ShowContainer(container);", activation, StringComparison.Ordinal);

        var page = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml.cs"));
        Assert.Contains("ContainerSummary? selected = null;", page, StringComparison.Ordinal);
        Assert.Contains("container => selected = container", page, StringComparison.Ordinal);
        Assert.Contains("selected is { } container", page, StringComparison.Ordinal);
        Assert.Contains("pages.ShowContainer(container);", page, StringComparison.Ordinal);
    }

    private static ImageDetailsViewModel CreateViewModel(ImageInspect inspect) =>
        new(new KeyStrings(), _ => Task.FromResult(inspect), _ => []);

    private static ImageInspect CreateInspect(
        string[] environment, string[]? layers = null, long size = 1024,
        Dictionary<string, string>? metadata = null, string[]? command = null,
        Dictionary<string, string>? labels = null, string? workingDirectory = null) => new()
    {
        Id = digest,
        RepoTags = ["example:latest"],
        RepoDigests = ["example@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"],
        Parent = "",
        Comment = "",
        Created = "2026-01-01T00:00:00Z",
        Author = "test",
        Architecture = "amd64",
        Os = "linux",
        Size = size,
        Metadata = metadata,
        Config = new()
        {
            Cmd = command,
            Env = environment,
            Labels = labels,
            StopSignal = "SIGTERM",
            User = "1000",
            WorkingDir = workingDirectory ?? "/app"
        },
        RootFS = new() { Type = "layers", Layers = layers ?? [] }
    };

    private static string AppSource(string file) =>
        Path.Combine(AppContext.BaseDirectory, "AppSource", file);

    private static string LocalizationPath() =>
        Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw");

    private static XNamespace Xaml => "http://schemas.microsoft.com/winfx/2006/xaml";
    private static XNamespace Presentation => "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private sealed class KeyStrings : IUiStrings
    {
        public string GetString(string key) => key;
    }

    private sealed class HeaderStrings : IUiStrings
    {
        public string GetString(string key) => key == "ImageDetailsHeaderId" ? "ID {0}" : key;
    }

    [Fact]
    public void PinnedHeaderPairsTheTaggedReferenceWithItsShortId()
    {
        var viewModel = new ImageDetailsViewModel(new HeaderStrings(),
            _ => Task.FromResult(CreateInspect([])), _ => [],
            new ImageSummary(digest, "example", "latest", "1 MB"));

        Assert.Equal("example:latest", viewModel.HeaderName);
        Assert.Equal("ID aaaaaaaaaaaa", viewModel.HeaderBadge);
    }

    [Fact]
    public void PinnedHeaderUsesTheShortIdForADanglingImage()
    {
        var viewModel = new ImageDetailsViewModel(new HeaderStrings(),
            _ => Task.FromResult(CreateInspect([])), _ => [],
            new ImageSummary(digest, "<none>", "<none>", "1 MB"));

        Assert.Equal("aaaaaaaaaaaa", viewModel.HeaderName);
        Assert.Equal("ID aaaaaaaaaaaa", viewModel.HeaderBadge);
    }

    [Fact]
    public async Task PinnedHeaderIsEmptyWithoutAnImageAndFallsBackToInspectAfterLoad()
    {
        var viewModel = new ImageDetailsViewModel(new HeaderStrings(),
            _ => Task.FromResult(CreateInspect([])), _ => []);

        Assert.Equal("", viewModel.HeaderName);
        Assert.Equal("", viewModel.HeaderBadge);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal("example:latest", viewModel.HeaderName);
        Assert.Equal("ID aaaaaaaaaaaa", viewModel.HeaderBadge);
    }

    private sealed class ConfirmDialogs : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession selected, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class InspectRunner : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public string InspectOutput { get; set; } =
            """[{"Id":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","Parent":"","Comment":"","Created":"2026-01-01T00:00:00Z","Author":"test","Architecture":"amd64","Os":"linux","Size":1024,"RepoTags":[],"RepoDigests":[]}]""";

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            var result = arguments[0] switch
            {
                "info" => new CommandResult(0, discovery, ""),
                _ when arguments.Contains("inspect", StringComparer.Ordinal) =>
                    new CommandResult(0, InspectOutput, ""),
                _ => new CommandResult(0, "", "")
            };
            return Task.FromResult(result);
        }
    }
}
