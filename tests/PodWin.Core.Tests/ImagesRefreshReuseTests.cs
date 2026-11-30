using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagesRefreshReuseTests
{
    private static readonly string digestA = "sha256:" + new string('a', 64);
    private static readonly string digestB = "sha256:" + new string('b', 64);
    private static readonly ImageSummary a = new(digestA, "example/web", "stable", "24 MB");
    private static readonly ImageSummary b = new(digestB, "example/api", "v2", "12 MB");

    [Fact]
    public void UnchangedApplyKeepsTheItemsInstanceAndRaisesNoItemsChange()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a, b]);
        var items = model.Items;
        var changes = 0;
        model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.Items) ? 1 : 0;

        model.Apply([a with { }, b with { }]);

        Assert.Same(items, model.Items);
        Assert.Same(a, Item(model, digestA).Image);
        Assert.Same(b, Item(model, digestB).Image);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void ReusedRowsKeepIdentityUsable()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a, b]);
        model.Apply([a with { }, b with { }]);

        Assert.True(model.CanUseIdentity(model.Items[0]));
        Assert.True(model.CanUseIdentity(model.Items[0].Image));
    }

    [Fact]
    public void ChangedRowIsReplacedAndUnchangedRowsAreReused()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a, b]);
        var items = model.Items;
        var changed = a with { Size = "25 MB" };

        model.Apply([changed, b with { }]);

        Assert.NotSame(items, model.Items);
        Assert.Same(changed, Item(model, digestA).Image);
        Assert.Same(b, Item(model, digestB).Image);
    }

    [Fact]
    public void UsageChangeReplacesTheItemButKeepsTheImage()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a]);
        var previousItem = Item(model, digestA);
        var firstUsage = previousItem.Usage;

        model.Apply([a with { }], []);

        var item = Item(model, digestA);
        Assert.NotSame(previousItem, item);
        Assert.Same(a, item.Image);
        Assert.NotEqual(firstUsage, item.Usage);
    }

    [Fact]
    public void DuplicateIdsAreReusedAtMostOnce()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a]);
        model.Apply([a with { }, a with { }]);

        Assert.Equal(2, model.Items.Count);
        Assert.NotSame(model.Items[0].Image, model.Items[1].Image);
        Assert.Contains(model.Items, row => ReferenceEquals(row.Image, a));
    }

    [Fact]
    public void SearchThatKeepsTheSameMatchesDoesNotReplaceItems()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a, b]);
        model.SearchText = "example";
        var items = model.Items;
        var changes = 0;
        model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.Items) ? 1 : 0;

        model.SearchText = "exampl";

        Assert.Same(items, model.Items);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void UnchangedApplyKeepsTheSelectedImageAndAChangedImageDropsIt()
    {
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a, b]);
        var selected = Item(model, digestA);
        model.SelectedImage = selected;
        var selectionChanges = 0;
        model.PropertyChanged += (_, args) => selectionChanges += args.PropertyName == nameof(ImagesViewModel.SelectedImage) ? 1 : 0;

        model.Apply([a with { }, b with { }]);
        Assert.Same(selected, model.SelectedImage);
        Assert.True(model.CanInspectSelected);
        Assert.Equal(0, selectionChanges);

        model.Apply([a with { Size = "25 MB" }, b with { }]);
        Assert.Null(model.SelectedImage);
        Assert.Equal(1, selectionChanges);
    }

    [Fact]
    public async Task LoadingKeepsButAFailedReadDiscardsTheSelectedImage()
    {
        var containers = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var model = new ImagesViewModel(LocalizationTests.English, containers) { CanRefresh = true };
        containers.Apply([]);
        model.Apply([a, b], []);
        var selected = Item(model, digestA);
        model.SelectedImage = selected;
        var pending = new TaskCompletionSource<Inventory>();

        var read = containers.ReadInventoryAsync(_ => pending.Task, default);
        Assert.Same(selected, model.SelectedImage);
        Assert.False(model.CanInspectSelected);
        pending.SetException(new IOException());
        await Assert.ThrowsAsync<IOException>(() => read);

        Assert.Null(model.SelectedImage);
    }

    [Fact]
    public void ImageStatusMirrorsStaleReasonChangesWithoutWaitingForAStateTransition()
    {
        var containers = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var model = new ImagesViewModel(LocalizationTests.English, containers) { CanRefresh = true };
        containers.Apply([new ContainerSummary("1", "web", digestA, "running", "Up", "")]);
        model.Apply([a], containers.InventoryItems);

        containers.Invalidate(InventoryStaleReason.ImagePull);
        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.Equal(LocalizationTests.English.GetString("ImagesStaleAfterPull"), model.InventoryStatus);

        containers.Invalidate();
        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.Equal(LocalizationTests.English.GetString("ImagesReadStale"), model.InventoryStatus);
    }

    [Fact]
    public void ImagesPageMirrorsTheViewModelSelectionBackToTheList()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        Assert.Contains("ViewModel.PropertyChanged += Images_PropertyChanged;", source, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= Images_PropertyChanged;", source, StringComparison.Ordinal);
        Assert.Contains("e.PropertyName == nameof(ImagesViewModel.SelectedImage)", source, StringComparison.Ordinal);
        Assert.Contains("ImageList.SelectedItem = ViewModel.SelectedImage;", source, StringComparison.Ordinal);
        Assert.Contains("try { ImageList.ItemsSource = ViewModel.Items; }", source, StringComparison.Ordinal);
        Assert.Contains("if (!synchronizingRows)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ItemsSource=", SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void MultiTagImageUnchangedRefreshKeepsTheItemsInstance()
    {
        var aLatest = a with { Tag = "latest" };
        var model = new ImagesViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([a, aLatest, b]);
        var items = model.Items;
        var changes = 0;
        model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.Items) ? 1 : 0;

        model.Apply([a with { }, aLatest with { }, b with { }]);

        Assert.Same(items, model.Items);
        Assert.Equal(0, changes);
        Assert.Same(a, Assert.Single(model.Items, r => r.Image.Tag == "stable").Image);
        Assert.Same(aLatest, Assert.Single(model.Items, r => r.Image.Tag == "latest").Image);
    }

    private static ImageListItem Item(ImagesViewModel model, string id) =>
        Assert.Single(model.Items, row => row.Id == id);
}
