using PodWin.App;
using PodWin.Core.Catalog;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// #372: the form says that a known shell image stops at once, and never touches the arguments.
public sealed class ContainerRunShellNoteTests
{
    private const string fullId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static string Note => LocalizationTests.English.GetString("ContainerRunArgumentsShellNote");

    private static Task<SafeStartersCatalog?> Shipped(CancellationToken _) => Task.FromResult(SafeStartersCatalogLoader.Load(
        File.ReadAllBytes(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Assets", "Catalog", "safe-starters.json"))).Catalog);

    private static async Task<ContainerRunViewModel> FormAsync(
        string repository, string tag, Func<CancellationToken, Task<SafeStartersCatalog?>>? load = null)
    {
        var model = new ContainerRunViewModel(LocalizationTests.English, new ImageSummary(fullId, repository, tag, "1"),
            RunFormFixtures.Target, RunFormFixtures.Capabilities(), services: new RunFormServices { LoadStarters = load ?? Shipped });
        await model.LoadStarterFactsAsync(default);
        return model;
    }

    [Theory]
    [InlineData("alpine", "latest", true)]
    [InlineData("docker.io/library/alpine", "latest", true)]
    [InlineData("mcr.microsoft.com/dotnet/sdk", "10.0", true)]
    [InlineData("nginx", "alpine", false)]
    [InlineData("alpine", "3.20", false)]
    [InlineData("somebody/alpine", "latest", false)]
    [InlineData("example.invalid/alpine", "latest", false)]
    [InlineData("<none>", "<none>", false)]
    public async Task OnlyAnExactKnownShellImageHasTheNote(string repository, string tag, bool expected)
    {
        var model = await FormAsync(repository, tag);

        Assert.Equal(expected ? Note : "", model.ArgumentsNote);
        Assert.Equal("", model.ArgumentsText);
    }

    [Fact]
    public async Task TheNoteGoesWithTheFirstArgumentAndComesBackAndThePlanHasExactlyWhatWasTyped()
    {
        var model = await FormAsync("alpine", "latest");
        model.Name = "shell-test";
        Assert.Empty(model.Plan!.Command);
        List<string?> changed = [];
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.ArgumentsText = "sleep\r\n300";

        Assert.Equal("", model.ArgumentsNote);
        Assert.Contains(nameof(ContainerRunViewModel.ArgumentsNote), changed);
        Assert.Equal(["sleep", "300"], model.Plan!.Command.ToArray());

        model.ArgumentsText = "";
        Assert.Equal(Note, model.ArgumentsNote);
        Assert.Empty(model.Plan!.Command);
        // A note is not a problem: the form can still be reviewed.
        Assert.True(model.IsRunEnabled);
    }

    [Fact]
    public async Task ACatalogThatCanNotBeReadLeavesTheNoteOut()
    {
        Assert.Equal("", (await FormAsync("alpine", "latest", _ => Task.FromResult<SafeStartersCatalog?>(null))).ArgumentsNote);
        Assert.Equal("", (await FormAsync("alpine", "latest",
            _ => Task.FromException<SafeStartersCatalog?>(new IOException("synthetic")))).ArgumentsNote);
    }

    [Fact]
    public async Task TheFixtureAddsItsOwnShellImageAndKeepsTheShippedOnes()
    {
        var shipped = (await Shipped(default))!;

        var catalog = NativeSmokeRuntime.WithShellStarter(shipped)!;

        Assert.True(ShellStarters.Contains(catalog, NativeSmokeRuntime.RunShellReference));
        Assert.False(ShellStarters.Contains(shipped, NativeSmokeRuntime.RunShellReference));
        Assert.False(ShellStarters.Contains(catalog, NativeSmokeRuntime.RunRunningReference));
        Assert.Equal(shipped.Items.Length + 1, catalog.Items.Length);
    }

    [Fact]
    public void TheFormLooksTheImageUpBeforeItOpensAndTiesTheNoteToTheField()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        var load = page.IndexOf("await model.LoadStarterFactsAsync(pages.AppLifetimeToken);", StringComparison.Ordinal);
        Assert.InRange(load, 1, page.IndexOf("new ContainerRunDialog(model)", StringComparison.Ordinal));
        Assert.Contains("AutomationProperties.GetDescribedBy(ArgumentsBox).Add(ArgumentsNoteText);",
            SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml.cs"), StringComparison.Ordinal);
    }
}
