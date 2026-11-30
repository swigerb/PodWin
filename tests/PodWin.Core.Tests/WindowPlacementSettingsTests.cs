using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class WindowPlacementSettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "placement-settings-test-" + Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(directory, "settings.json");

    private static MonitorWorkArea Primary { get; } = new("primary", 0, 0, 1920, 1080, 1, true);

    private static WindowPlacement Placement { get; } = new(1, 100, 80, 1000, 700, false, Primary);

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [InlineData("""{"SchemaVersion":2,"Appearance":"unknown"}""")]
    [InlineData("""{"SchemaVersion":0,"Theme":"Dark"}""")]
    [InlineData("""{"SchemaVersion":1,"Appearance":"Dark"}""")]
    [InlineData("""{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":"yes"}}""")]
    public async Task DegradedFileIsNotRewrittenByPlacementUntilAnExplicitSave(string content)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, content);
        var model = new SettingsViewModel(new JsonSettingsStore(directory), LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);

        Assert.False(await model.SetPlacementAsync(Placement, CancellationToken.None));
        Assert.Equal(content, await File.ReadAllTextAsync(SettingsPath));
        Assert.True(model.CanEditAppearance);

        await model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        Assert.True(await model.SetPlacementAsync(Placement, CancellationToken.None));
        var reloaded = await new JsonSettingsStore(directory).LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.Light, reloaded.Settings.Appearance);
        Assert.Equal(Placement, reloaded.Settings.Placement);
        Assert.False(reloaded.Settings.AgentSandboxes?.Enabled);
        Assert.False(reloaded.RequiresExplicitSave);
    }

    [Fact]
    public async Task UnreadableFileIsNotOverwrittenByPlacementAfterTheReadRecovers()
    {
        const string content = """{"SchemaVersion":2,"Appearance":"Dark"}""";
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, content);
        var model = new SettingsViewModel(new JsonSettingsStore(directory), LocalizationTests.English);
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            await model.LoadAsync(CancellationToken.None);
        Assert.Equal(LocalizationTests.English.GetString("SettingsLoadUnreadable"), model.Notice);

        Assert.False(await model.SetPlacementAsync(Placement, CancellationToken.None));

        Assert.Equal(content, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task UnsupportedSchemaReplacedAfterLoadIsNotOverwrittenByPlacement()
    {
        const string replacement = """{"SchemaVersion":2,"Appearance":"Dark"}""";
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, """{"SchemaVersion":3,"Appearance":"Dark"}""");
        var model = new SettingsViewModel(new JsonSettingsStore(directory), LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        await File.WriteAllTextAsync(SettingsPath, replacement);

        Assert.False(await model.SetPlacementAsync(Placement, CancellationToken.None));

        Assert.Equal(replacement, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task InvalidSavedPlacementAloneIsReplacedByAValidOne()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, """{"SchemaVersion":2,"Appearance":"Dark","Placement":{"Version":9}}""");
        var model = new SettingsViewModel(new JsonSettingsStore(directory), LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        Assert.True(model.HasNotice);

        Assert.True(await model.SetPlacementAsync(Placement, CancellationToken.None));

        var reloaded = await new JsonSettingsStore(directory).LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.Dark, reloaded.Settings.Appearance);
        Assert.Equal(Placement, reloaded.Settings.Placement);
        Assert.Equal(SettingsLoadNotice.None, reloaded.Notice);
    }

    [Fact]
    public async Task PlacementIsPersistedWithoutChangingOtherSettings()
    {
        var sandbox = new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(tokenBudget: 5000), 2, 2048);
        var (model, store) = await LoadedAsync(new(Appearance.Dark, null, sandbox));

        Assert.True(await model.SetPlacementAsync(Placement, CancellationToken.None));

        var saved = Assert.Single(store.Saves);
        Assert.Equal(Placement, saved.Placement);
        Assert.Equal(Appearance.Dark, saved.Appearance);
        Assert.Same(sandbox, saved.AgentSandboxes);
        Assert.Equal(Placement, model.CurrentPlacement);
        Assert.True(model.CanEditAppearance);
    }

    [Fact]
    public async Task SaveFailureIsSilentAndKeepsThePreviousPlacement()
    {
        var (model, store) = await LoadedAsync(new(Appearance.Light, Placement, null));
        store.SaveError = new IOException();

        Assert.False(await model.SetPlacementAsync(Placement with { X = 300 }, CancellationToken.None));

        Assert.Null(model.Notice);
        Assert.Equal(Placement, model.CurrentPlacement);
        Assert.True(model.CanEditAppearance);
    }

    [Fact]
    public async Task NothingIsWrittenBeforeLoad()
    {
        var store = new RecordingSettingsStore();
        var model = new SettingsViewModel(store, LocalizationTests.English);

        Assert.False(await model.SetPlacementAsync(Placement, CancellationToken.None));

        Assert.Empty(store.Saves);
    }

    [Fact]
    public async Task InvalidPlacementIsRejectedWithoutAWrite()
    {
        var (model, store) = await LoadedAsync(new());

        Assert.False(await model.SetPlacementAsync(Placement with { Version = 2 }, CancellationToken.None));

        Assert.Empty(store.Saves);
        Assert.Null(model.CurrentPlacement);
    }

    [Fact]
    public async Task NullClearsTheSavedPlacement()
    {
        var (model, store) = await LoadedAsync(new(Appearance.Light, Placement, null));

        Assert.True(await model.SetPlacementAsync(null, CancellationToken.None));

        Assert.Null(Assert.Single(store.Saves).Placement);
        Assert.Null(model.CurrentPlacement);
    }

    [Fact]
    public async Task CancellationPropagatesAndReleasesTheSaveGate()
    {
        var (model, store) = await LoadedAsync(new());
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => model.SetPlacementAsync(Placement, canceled.Token));

        Assert.Empty(store.Saves);
        Assert.True(model.CanEditAppearance);
    }

    private static async Task<(SettingsViewModel Model, RecordingSettingsStore Store)> LoadedAsync(AppSettings settings)
    {
        var store = new RecordingSettingsStore(new(settings));
        var model = new SettingsViewModel(store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        return (model, store);
    }
}
