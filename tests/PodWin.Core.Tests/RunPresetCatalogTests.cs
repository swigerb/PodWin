using System.Collections.Immutable;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The rules for the list of presets, with an in-memory store that can fail on demand.
public sealed class RunPresetCatalogTests
{
    [Fact]
    public async Task SavingAddsAPresetAndItIsKeptInTheOrderOfSaving()
    {
        var (catalog, store) = await Open();

        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("one", Values("a"), false, false, default));
        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("two", Values("b"), false, false, default));

        Assert.Equal(["one", "two"], catalog.Presets.Select(preset => preset.Name));
        Assert.Equal(["one", "two"], store.Saved!.Select(preset => preset.Name));
        Assert.Equal("a", catalog.Find("one")!.Values.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tab\tname")]
    [InlineData("line\nbreak")]
    public async Task AnInvalidNameIsRefusedBesideTheNameField(string name)
    {
        var (catalog, store) = await Open();

        Assert.Equal(RunPresetResult.NameInvalid, await catalog.SaveAsync(name, Values(), false, false, default));
        await catalog.SaveAsync("good", Values(), false, false, default);
        Assert.Equal(RunPresetResult.NameInvalid, await catalog.RenameAsync("good", name, default));

        Assert.Equal(["good"], catalog.Presets.Select(preset => preset.Name));
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task ANameIsTrimmedAndOneToSixtyFourCharactersLong()
    {
        var (catalog, _) = await Open();

        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("  spaced  ", Values(), false, false, default));
        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("x", Values(), false, false, default));
        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync(new string('n', 64), Values(), false, false, default));
        Assert.Equal(RunPresetResult.NameInvalid, await catalog.SaveAsync(new string('n', 65), Values(), false, false, default));

        Assert.Equal(["spaced", "x", new string('n', 64)], catalog.Presets.Select(preset => preset.Name));
    }

    [Fact]
    public async Task ANameThatIsTakenNeedsAnAnswerAndIsComparedWithoutRegardToCase()
    {
        var (catalog, _) = await Open();
        await catalog.SaveAsync("Web", Values("old"), false, false, default);

        Assert.Equal(RunPresetResult.NameTaken, await catalog.SaveAsync("web", Values("new"), false, false, default));
        Assert.Equal("old", catalog.Find("WEB")!.Values.Name);

        Assert.Equal(RunPresetResult.Replaced, await catalog.SaveAsync("web", Values("new"), false, true, default));
        var preset = Assert.Single(catalog.Presets);
        Assert.Equal("web", preset.Name);
        Assert.Equal("new", preset.Values.Name);
    }

    [Fact]
    public async Task FiftyPresetsAreTheLimitAndAReplacementStillWorksAtTheLimit()
    {
        var (catalog, _) = await Open();
        for (var index = 0; index < 50; index++)
            Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("p" + index, Values(), false, false, default));

        Assert.Equal(RunPresetResult.LimitReached, await catalog.SaveAsync("one more", Values(), false, false, default));
        Assert.Equal(RunPresetResult.Replaced, await catalog.SaveAsync("p7", Values("again"), false, true, default));
        Assert.Equal(RunPresetResult.Deleted, await catalog.DeleteAsync("p7", default));
        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("one more", Values(), false, false, default));

        Assert.Equal(50, catalog.Presets.Length);
    }

    [Fact]
    public async Task RenamingKeepsTheValuesAndRefusesAClashButAllowsAChangeOfCase()
    {
        var (catalog, _) = await Open();
        await catalog.SaveAsync("alpha", Values("a"), false, false, default);
        await catalog.SaveAsync("beta", Values("b"), false, false, default);

        Assert.Equal(RunPresetResult.NameTaken, await catalog.RenameAsync("alpha", "BETA", default));
        Assert.Equal(RunPresetResult.NotFound, await catalog.RenameAsync("gamma", "delta", default));
        Assert.Equal(RunPresetResult.Renamed, await catalog.RenameAsync("alpha", "ALPHA", default));
        Assert.Equal(RunPresetResult.Renamed, await catalog.RenameAsync("beta", "  gamma ", default));

        Assert.Equal(["ALPHA", "gamma"], catalog.Presets.Select(preset => preset.Name));
        Assert.Equal("b", catalog.Find("gamma")!.Values.Name);
    }

    [Fact]
    public async Task DeletingRemovesOnlyThatPresetAndAnUnknownNameIsNotFound()
    {
        var (catalog, _) = await Open();
        await catalog.SaveAsync("one", Values(), false, false, default);
        await catalog.SaveAsync("two", Values(), false, false, default);

        Assert.Equal(RunPresetResult.NotFound, await catalog.DeleteAsync("three", default));
        Assert.Equal(RunPresetResult.Deleted, await catalog.DeleteAsync("ONE", default));

        Assert.Equal(["two"], catalog.Presets.Select(preset => preset.Name));
        Assert.Null(catalog.Find("one"));
    }

    [Fact]
    public async Task TheHiddenValueChoiceIsPassedThroughAndRemembered()
    {
        var (catalog, store) = await Open();

        await catalog.SaveAsync("without", Values(), includeHiddenValues: false, replace: false, default);
        await catalog.SaveAsync("with", Values(), includeHiddenValues: true, replace: false, default);

        Assert.False(catalog.Find("without")!.IncludesHiddenValues);
        Assert.True(catalog.Find("with")!.IncludesHiddenValues);
        Assert.Equal([false, true], store.Saved!.Select(preset => preset.IncludesHiddenValues));
    }

    [Fact]
    public async Task AHiddenValueThatIsNotToBeSavedIsNotKeptInTheListAndNotHandedToTheStoreEither()
    {
        var (catalog, store) = await Open();
        var values = new RunFormValues
        {
            Environment =
            [
                new("MODE", new RunSecretText("dev")),
                new("DB_PASSWORD", new RunSecretText("s3cret"), Hidden: true)
            ]
        };

        await catalog.SaveAsync("without", values, includeHiddenValues: false, replace: false, default);
        await catalog.SaveAsync("with", values, includeHiddenValues: true, replace: false, default);

        // The list holds what a restart would read from the file: a hidden value only when the person asked for it.
        var without = catalog.Find("without")!.Values.Environment;
        Assert.Equal("dev", without[0].Value!.Reveal());
        Assert.Null(without[1].Value);
        Assert.True(without[1].Hidden);
        Assert.Equal("s3cret", catalog.Find("with")!.Values.Environment[1].Value!.Reveal());
        Assert.Null(store.Saved![0].Values.Environment[1].Value);
        Assert.Equal("s3cret", store.Saved![1].Values.Environment[1].Value!.Reveal());
    }

    [Fact]
    public async Task ARequiredFlagAndALicenseBelongToAStarterAndAreNotKeptInTheListLikeInTheFile()
    {
        var (catalog, _) = await Open();
        var values = new RunFormValues
        {
            Environment = [new("DB_PASSWORD", new RunSecretText("x"), Hidden: false, Required: true, License: new("EULA"), LicenseAccepted: true)]
        };

        await catalog.SaveAsync("db", values, includeHiddenValues: false, replace: false, default);

        var kept = Assert.Single(catalog.Find("db")!.Values.Environment);
        Assert.Equal("x", kept.Value!.Reveal());
        Assert.False(kept.Required);
        Assert.Null(kept.License);
        Assert.False(kept.LicenseAccepted);
    }

    [Fact]
    public async Task ADamagedOrNewerFileMakesEveryChangeUnavailableUntilANewListIsStarted()
    {
        var store = new FakeStore { Load = new([], RunPresetLoadNotice.Invalid, CanSave: false) };
        var catalog = new RunPresetCatalog(store);
        await catalog.LoadAsync(default);

        Assert.False(catalog.CanSave);
        Assert.Equal(RunPresetLoadNotice.Invalid, catalog.Notice);
        Assert.Equal(RunPresetResult.Unavailable, await catalog.SaveAsync("a", Values(), false, false, default));
        Assert.Equal(RunPresetResult.Unavailable, await catalog.RenameAsync("a", "b", default));
        Assert.Equal(RunPresetResult.Unavailable, await catalog.DeleteAsync("a", default));
        Assert.Equal(0, store.Saves);

        store.Load = new([]);
        await catalog.StartNewAsync(default);

        Assert.True(catalog.CanSave);
        Assert.Equal(RunPresetLoadNotice.None, catalog.Notice);
        Assert.Equal(1, store.StartNews);
        Assert.Equal(RunPresetResult.Saved, await catalog.SaveAsync("a", Values(), false, false, default));
    }

    [Fact]
    public async Task AFailedSaveLeavesTheListAsItWasAndReadsTheFileAgain()
    {
        var (catalog, store) = await Open();
        await catalog.SaveAsync("kept", Values(), false, false, default);
        store.FailWith = new IOException("disk full");
        store.Load = new([new("on disk", Values())]);

        Assert.Equal(RunPresetResult.Failed, await catalog.SaveAsync("lost", Values(), false, false, default));

        Assert.Equal(["on disk"], catalog.Presets.Select(preset => preset.Name));
    }

    [Fact]
    public async Task APresetBeyondTheLimitsOfTheFileIsTooLargeAndTheListIsUnchanged()
    {
        var (catalog, store) = await Open();
        await catalog.SaveAsync("kept", Values(), false, false, default);
        store.FailWith = new RunPresetsTooLargeException();

        Assert.Equal(RunPresetResult.TooLarge, await catalog.SaveAsync("big", Values(), false, false, default));

        Assert.Equal(["kept"], catalog.Presets.Select(preset => preset.Name));
    }

    [Fact]
    public async Task TheCatalogWorksOnTheRealStoreFromSaveToReload()
    {
        var root = Path.Combine(Path.GetTempPath(), "podwin-catalog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new RunPresetCatalog(new JsonRunPresetStore(root, new FakeHiddenValueProtector()));
            await first.LoadAsync(default);
            await first.SaveAsync("web", Values("w"), false, false, default);
            await first.RenameAsync("web", "Web server", default);
            await first.SaveAsync("db", Values("d"), false, false, default);
            await first.DeleteAsync("db", default);

            var second = new RunPresetCatalog(new JsonRunPresetStore(root, new FakeHiddenValueProtector()));
            await second.LoadAsync(default);

            Assert.Equal(["Web server"], second.Presets.Select(preset => preset.Name));
            Assert.Equal("w", second.Find("web server")!.Values.Name);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TheListAfterASaveIsWhatTheFileGivesBackAtTheNextStart()
    {
        var root = Path.Combine(Path.GetTempPath(), "podwin-catalog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var values = new RunFormValues
            {
                Name = "db",
                Environment =
                [
                    new("MODE", new RunSecretText("dev")),
                    new("DB_PASSWORD", new RunSecretText("s3cret"), Hidden: true),
                    new("DB_USER", new RunSecretText("admin"), Hidden: false, Required: true, License: new("EULA"), LicenseAccepted: true)
                ]
            };
            var first = new RunPresetCatalog(new JsonRunPresetStore(root, new FakeHiddenValueProtector()));
            await first.LoadAsync(default);
            await first.SaveAsync("without", values, includeHiddenValues: false, replace: false, default);
            await first.SaveAsync("with", values, includeHiddenValues: true, replace: false, default);

            var second = new RunPresetCatalog(new JsonRunPresetStore(root, new FakeHiddenValueProtector()));
            await second.LoadAsync(default);

            foreach (var name in new[] { "without", "with" })
                Assert.Equal(Describe(second.Find(name)!), Describe(first.Find(name)!));
            Assert.Null(first.Find("without")!.Values.Environment[1].Value);
            Assert.Equal("s3cret", first.Find("with")!.Values.Environment[1].Value!.Reveal());
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static string[] Describe(RunPreset preset) =>
    [
        preset.Name, preset.IncludesHiddenValues.ToString(),
        .. preset.Values.Environment.Select(variable =>
            $"{variable.Name}|{variable.Hidden}|{variable.Value?.Reveal() ?? "(null)"}|{variable.Required}|{variable.License?.Name}|{variable.LicenseAccepted}")
    ];

    private static async Task<(RunPresetCatalog Catalog, FakeStore Store)> Open()
    {
        var store = new FakeStore();
        var catalog = new RunPresetCatalog(store);
        await catalog.LoadAsync(default);
        return (catalog, store);
    }

    private static RunFormValues Values(string name = "") => new() { Name = name };

    private sealed class FakeStore : IRunPresetStore
    {
        public RunPresetLoadResult Load { get; set; } = new([]);
        public Exception? FailWith { get; set; }
        public IReadOnlyList<RunPreset>? Saved { get; private set; }
        public int Saves { get; private set; }
        public int StartNews { get; private set; }

        public Task<RunPresetLoadResult> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Load);

        public Task SaveAsync(ImmutableArray<RunPreset> presets, CancellationToken cancellationToken)
        {
            if (FailWith is { } failure)
            {
                FailWith = null;
                return Task.FromException(failure);
            }

            Saves++;
            Saved = presets;
            return Task.CompletedTask;
        }

        public Task StartNewAsync(CancellationToken cancellationToken)
        {
            StartNews++;
            return Task.CompletedTask;
        }
    }
}
