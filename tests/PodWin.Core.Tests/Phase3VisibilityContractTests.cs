using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class Phase3VisibilityContractTests
{
    [Theory]
    [InlineData("ContainersPage.xaml", "ContainerToolbar")]
    [InlineData("ImagesPage.xaml", "ImagesToolbar")]
    [InlineData("ImagesPage.xaml", "ImagesInventoryToolbar")]
    [InlineData("VolumesPage.xaml", "VolumesToolbar")]
    [InlineData("NetworksPage.xaml", "NetworksToolbar")]
    public void InventoryToolbarsBindToThePresentationVisibilityProperty(string page, string name)
    {
        var toolbar = Assert.Single(LoadPage(page).Descendants(), element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == name);

        Assert.Equal("{x:Bind ViewModel.IsInventoryToolbarVisible, Mode=OneWay}",
            (string?)toolbar.Attribute("Visibility"));
    }

    [Theory]
    [InlineData("ContainerReadResourceUsage")]
    [InlineData("ContainerResourceUsageReading")]
    public void ResourceUsageActionsCollapseWithTheInventoryToolbar(string automationId)
    {
        var element = Assert.Single(LoadPage("ContainersPage.xaml").Descendants(), el =>
            (string?)el.Attribute("AutomationProperties.AutomationId") == automationId);

        Assert.Contains(element.Ancestors(), ancestor =>
            (string?)ancestor.Attribute("Visibility") == "{x:Bind ViewModel.IsInventoryToolbarVisible, Mode=OneWay}");
    }

    [Theory]
    [InlineData("ContainersPage.xaml", "ContainersPageReady", "ContainersPageContent")]
    [InlineData("ImagesPage.xaml", "ImagesPageReady", "ImagesPageContent")]
    [InlineData("VolumesPage.xaml", "VolumesPageReady", "VolumesPageContent")]
    [InlineData("NetworksPage.xaml", "NetworksPageReady", "NetworksPageContent")]
    public void PageReadyAutomationIdsLiveOutsideCollapsibleToolbars(
        string page, string automationId, string resourceId)
    {
        var document = LoadPage(page);
        var marker = Assert.Single(document.Root!.DescendantsAndSelf(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);

        if (page == "ContainersPage.xaml")
        {
            var pageViewport = Assert.Single(document.Root!.Elements(),
                element => element.Name.LocalName == "ScrollViewer");
            Assert.Equal("ScrollViewer", pageViewport.Name.LocalName);
            Assert.Same(pageViewport, marker.Parent);
        }
        else
            Assert.Same(document.Root, marker.Parent);
        Assert.Equal("Grid", marker.Name.LocalName);
        Assert.Equal(resourceId,
            (string?)marker.Attribute(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")));
        Assert.Equal("Content",
            (string?)marker.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Null(marker.Attribute("Visibility"));
        Assert.DoesNotContain(marker.Ancestors(), element =>
            element.Attribute("Visibility") is not null);
    }

    [Fact]
    public void ContainersDisconnectedEmptyStateUsesSetupCardSuppression()
    {
        var page = LoadPage("ContainersPage.xaml");
        var host = Assert.Single(page.Descendants(), element => element.Name.LocalName == "EmptyStateView");

        Assert.Equal("{x:Bind ViewModel.IsDisconnectedEmptyStateVisible, Mode=OneWay}",
            (string?)host.Attribute("Visibility"));
    }

    [Fact]
    public void VolumeConnectActionFlipsWithSessionConnectionAndNotifies()
    {
        var page = new VolumesViewModel(LocalizationTests.English);
        var changes = new List<string?>();
        page.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        Assert.False(page.IsSessionConnected);
        Assert.True(page.IsConnectActionVisible);

        page.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;
        Assert.False(page.IsConnectActionVisible);
        Assert.Equal(EmptyStateActionKind.Unavailable, page.EmptyStateAction);
        Assert.Equal("Can't look for sessions yet", page.EmptyStateTitle);
        Assert.Equal("PodWin can't look for WSLc sessions until the prerequisites above are met.",
            page.EmptyStateSubtitle);
        Assert.Contains(nameof(page.IsConnectActionVisible), changes);
        page.RuntimeAvailability = RuntimeAvailability.Available;

        page.SetSessionConnected(true);
        Assert.False(page.IsConnectActionVisible);
        Assert.Equal(VolumeInventoryState.NotRead, page.InventoryState);
        Assert.Contains(nameof(page.IsConnectActionVisible), changes);
        Assert.Contains(nameof(page.EmptyStateAction), changes);
        Assert.Contains(nameof(page.EmptyStateActionText), changes);
        Assert.Contains(nameof(page.IsEmptyStateActionVisible), changes);

        changes.Clear();
        page.Apply([]);
        Assert.True(page.HasInventory);
        Assert.Contains(nameof(page.EmptyStateAction), changes);
        Assert.Contains(nameof(page.EmptyStateActionText), changes);
        Assert.Contains(nameof(page.HasInventory), changes);

        changes.Clear();
        page.SetSessionConnected(false);
        Assert.True(page.IsConnectActionVisible);
        Assert.Contains(nameof(page.IsConnectActionVisible), changes);
        Assert.False(page.HasInventory);
        Assert.Contains(nameof(page.HasInventory), changes);
    }

    [Fact]
    public void ContainersStatusShowsOnlyProseThatAddsToTheCaption()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.False(model.IsStatusVisible);

        model.Apply([new ContainerSummary("c1", "web", "nginx", "running", "Up", "")]);
        Assert.Equal(model.ItemCountText, model.InventoryStatus);
        Assert.False(model.IsStatusVisible);

        model.Invalidate();
        Assert.Equal(InventoryEmptyKind.None, model.EmptyStateKind);
        Assert.Empty(model.InventoryStatus);
        Assert.False(model.IsStatusVisible);
    }

    [Fact]
    public void ContainersStatusStaysVisibleForFailedInventory()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Invalidate();

        Assert.Equal(InventoryEmptyKind.Unavailable, model.EmptyStateKind);
        Assert.True(model.IsStatusVisible);
    }

    [Fact]
    public async Task ContainersFilterControlsStayAvailableForEveryLastKnownSnapshot()
    {
        var model = new ContainersViewModel(LocalizationTests.English);

        Assert.False(model.IsCountVisible);
        model.Apply([new ContainerSummary("c1", "web", "nginx", "running", "Up", "")]);
        Assert.True(model.IsCountVisible);
        var pending = new TaskCompletionSource<Inventory>();
        var read = model.ReadInventoryAsync(_ => pending.Task, CancellationToken.None);
        Assert.True(model.IsCountVisible);
        pending.SetException(new IOException());
        await Assert.ThrowsAsync<IOException>(() => read);
        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.True(model.IsCountVisible);

        model.Apply(null);
        Assert.False(model.IsCountVisible);
    }

    [Fact]
    public void ImagesStatusHidesOnlyWhenEmptyStateSaysNotConnected()
    {
        var model = new ImagesViewModel(LocalizationTests.English);
        model.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.False(model.IsStatusVisible);

        model.Apply([new ImageSummary("sha256:1", "nginx", "latest", "10 MB")]);
        Assert.Equal(InventoryEmptyKind.None, model.EmptyStateKind);
        Assert.True(model.IsStatusVisible);
    }

    [Fact]
    public void ContainersAndImagesConnectActionTracksNotConnectedOnly()
    {
        var containers = new ContainersViewModel(LocalizationTests.English);
        var images = new ImagesViewModel(LocalizationTests.English);

        containers.Apply(null);
        images.Apply(null);
        Assert.True(containers.IsConnectActionVisible);
        Assert.True(images.IsConnectActionVisible);

        containers.RuntimeAvailability = images.RuntimeAvailability =
            RuntimeAvailability.PrerequisitesBlocked;
        Assert.False(containers.IsConnectActionVisible);
        Assert.False(images.IsConnectActionVisible);
        containers.RuntimeAvailability = images.RuntimeAvailability =
            RuntimeAvailability.Available;

        containers.Apply([]);
        images.Apply([]);
        Assert.False(containers.IsConnectActionVisible);
        Assert.False(images.IsConnectActionVisible);
    }

    [Fact]
    public void MicaBackdropUsesBaseAltKind()
    {
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"))
            .ReplaceLineEndings("\n");

        Assert.Matches(
            @"new MicaBackdrop\s*\{\s*Kind\s*=\s*(Microsoft\.UI\.Composition\.SystemBackdrops\.)?MicaKind\.BaseAlt\s*\}",
            code);
        Assert.DoesNotMatch(@"MicaKind\.Base(?!Alt)\b", code);
    }

    private static XDocument LoadPage(string page)
    {
        using var stream = typeof(Phase3VisibilityContractTests).Assembly.GetManifestResourceStream(
            "PodWin.UiSource." + page);
        Assert.NotNull(stream);
        return XDocument.Load(stream!);
    }
}
