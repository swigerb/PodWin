using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SettingsReadinessTests
{
    [Fact]
    public async Task PendingLoadBlocksWritesAndPublishesPersistedAppearanceBeforeEnablingEditing()
    {
        var store = new DeferredSettingsStore();
        var model = new SettingsViewModel(store, LocalizationTests.English);
        var appearanceUpdates = new List<Appearance>();
        var appearanceIndexUpdates = new List<int>();
        var readinessUpdates = new List<bool>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Appearance))
            {
                appearanceUpdates.Add(model.Appearance);
                Assert.False(model.CanEditAppearance);
            }
            if (args.PropertyName == nameof(model.AppearanceIndex))
            {
                appearanceIndexUpdates.Add(model.AppearanceIndex);
                Assert.False(model.CanEditAppearance);
            }
            if (args.PropertyName == nameof(model.CanEditAppearance))
                readinessUpdates.Add(model.CanEditAppearance);
        };

        await model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        var load = model.LoadAsync(CancellationToken.None);
        var reentry = model.LoadAsync(CancellationToken.None);
        Assert.False(load.IsCompleted);
        Assert.False(model.IsLoaded);
        Assert.False(model.CanEditAppearance);
        await model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        Assert.Empty(store.Writes);
        Assert.Equal(Appearance.System, model.Appearance);
        Assert.Equal(0, model.AppearanceIndex);
        Assert.Equal(1, store.LoadCount);

        store.LoadCompletion.SetResult(new(new(Appearance.Dark), SettingsLoadNotice.Invalid));
        await Task.WhenAll(load, reentry);

        Assert.Equal(Appearance.Dark, model.Appearance);
        Assert.Equal(Appearance.Dark, Assert.Single(appearanceUpdates));
        Assert.Equal(2, model.AppearanceIndex);
        Assert.Equal(2, Assert.Single(appearanceIndexUpdates));
        Assert.True(Assert.Single(readinessUpdates));
        Assert.Equal(LocalizationTests.English.GetString("SettingsLoadInvalid"), model.Notice);
        Assert.True(model.IsLoaded);
        Assert.True(model.CanEditAppearance);
        Assert.Empty(store.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReentryDuringSaveKeepsChosenAppearanceAndGateUntilSaveFinishes(bool failSave)
    {
        var store = new DeferredSettingsStore();
        var model = new SettingsViewModel(store, LocalizationTests.English);
        store.LoadCompletion.SetResult(new(new(Appearance.Dark)));
        await model.LoadAsync(CancellationToken.None);

        var save = model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        Assert.False(save.IsCompleted);
        Assert.True(model.IsSaving);
        Assert.False(model.CanEditAppearance);
        Assert.Equal(Appearance.Light, model.Appearance);
        await model.LoadAsync(CancellationToken.None);
        await model.SetAppearanceAsync(Appearance.System, CancellationToken.None);
        Assert.False(await model.SetPlacementAsync(
            new WindowPlacement(1, 0, 0, 1000, 700, false, new("primary", 0, 0, 1920, 1080, 1, true)), CancellationToken.None));
        Assert.Equal(1, store.LoadCount);
        Assert.Equal(new AppSettings(Appearance.Light), Assert.Single(store.Writes));
        Assert.Equal(Appearance.Light, model.Appearance);

        if (failSave)
            store.SaveCompletion.SetException(new IOException("Synthetic failure"));
        else
            store.SaveCompletion.SetResult();
        await save;

        Assert.False(model.IsSaving);
        Assert.True(model.CanEditAppearance);
        Assert.Equal(Appearance.Light, model.Appearance);
        Assert.Equal(failSave, model.HasNotice);
        Assert.Equal(failSave ? Appearance.Dark : Appearance.Light, store.PersistedAppearance);
        await model.LoadAsync(CancellationToken.None);
        Assert.Equal(1, store.LoadCount);
        Assert.Equal(Appearance.Light, model.Appearance);
    }

    private sealed class DeferredSettingsStore : ISettingsStore
    {
        public TaskCompletionSource<SettingsLoadResult> LoadCompletion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SaveCompletion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<AppSettings> Writes { get; } = [];
        public int LoadCount { get; private set; }
        public Appearance PersistedAppearance { get; private set; } = Appearance.Dark;

        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
        {
            LoadCount++;
            return LoadCompletion.Task;
        }

        public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        {
            Writes.Add(settings);
            await SaveCompletion.Task;
            PersistedAppearance = settings.Appearance;
        }
    }
}
