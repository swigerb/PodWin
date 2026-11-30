using System.Text.Json;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "settings-test-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(directory, "settings.json");
    private JsonSettingsStore Store => new(directory);

    [Theory]
    [InlineData(Appearance.System)]
    [InlineData(Appearance.Light)]
    [InlineData(Appearance.Dark)]
    public async Task AppearanceSurvivesFreshViewModelAndStore(Appearance appearance)
    {
        var first = new SettingsViewModel(Store, LocalizationTests.English);
        await first.LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.System, first.Appearance);
        Assert.False(first.HasNotice);
        await first.SetAppearanceAsync(appearance, CancellationToken.None);
        await first.SetAppearanceAsync(appearance, CancellationToken.None); // Exercise replacement, not just creation.
        var next = new SettingsViewModel(Store, LocalizationTests.English);
        await next.LoadAsync(CancellationToken.None);
        Assert.Equal(appearance, next.Appearance);
        Assert.False(next.HasNotice);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal(appearance.ToString(), json.RootElement.GetProperty("Appearance").GetString());
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public async Task VersionZeroMigratesWithoutRewritingUntilSave()
    {
        const string legacy = """{"SchemaVersion":0,"Theme":"Dark"}""";
        await WriteAsync(legacy);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Equal(legacy, await File.ReadAllTextAsync(SettingsPath));
        await Store.SaveAsync(loaded.Settings, CancellationToken.None);
        Assert.Contains("\"SchemaVersion\":2", await File.ReadAllTextAsync(SettingsPath));
        Assert.DoesNotContain("\"Theme\"", await File.ReadAllTextAsync(SettingsPath));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"SchemaVersion":-1}""")]
    [InlineData("""{"SchemaVersion":1,"Appearance":"unknown"}""")]
    [InlineData("""{"SchemaVersion":1,"Appearance":2}""")]
    public async Task CorruptSettingsUseDefaultsAndVisibleNoticeThenRecover(string contents)
    {
        await WriteAsync(contents);
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.System, model.Appearance);
        Assert.Equal(LocalizationTests.English.GetString("SettingsLoadInvalid"), model.Notice);
        Assert.Equal(contents, await File.ReadAllTextAsync(SettingsPath));
        await model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        Assert.False(model.HasNotice);
        Assert.Equal(Appearance.Light, (await Store.LoadAsync(CancellationToken.None)).Settings.Appearance);
    }

    [Theory]
    [InlineData("99")]
    [InlineData("2147483648")]
    public async Task FutureFileIsPreservedEvenWhenItArrivesAfterLoad(string version)
    {
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        var future = $$"""{"SchemaVersion":{{version}},"SecretNewField":"preserve"}""";
        await WriteAsync(future);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.False(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.UnsupportedSchema, loaded.Notice);
        Assert.Equal(Appearance.System, loaded.Settings.Appearance);
        await model.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
        Assert.Equal(future, await File.ReadAllTextAsync(SettingsPath));
        Assert.True(model.HasNotice);
        Assert.Equal(Appearance.Dark, model.Appearance);
    }

    [Fact]
    public async Task CanceledSaveAndFailedAtomicReplacePreserveCommittedSettings()
    {
        await Store.SaveAsync(new(Appearance.Light), CancellationToken.None);
        var original = await File.ReadAllTextAsync(SettingsPath);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store.SaveAsync(new(Appearance.Dark), new CancellationToken(true)));
        using (var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var model = new SettingsViewModel(Store, LocalizationTests.English);
            await model.LoadAsync(CancellationToken.None);
            Assert.False(model.HasNotice);
            await model.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
            Assert.True(model.HasNotice);
        }
        Assert.Equal(original, await File.ReadAllTextAsync(SettingsPath));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public async Task CommitRetriesWhileTheTargetIsBrieflyLocked()
    {
        await WriteAsync("old");
        var staging = SettingsPath + ".staged.tmp";
        await File.WriteAllTextAsync(staging, "new");
        Task commit;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            commit = JsonSettingsStore.CommitAsync(staging, SettingsPath, CancellationToken.None);
            Assert.False(commit.IsCompleted);
        }
        await commit;
        Assert.Equal("new", await File.ReadAllTextAsync(SettingsPath));
        Assert.False(File.Exists(staging));
    }

    [Fact]
    public async Task CommitGivesUpAndPreservesTheTargetWhileTheLockPersists()
    {
        await WriteAsync("old");
        var staging = SettingsPath + ".staged.tmp";
        await File.WriteAllTextAsync(staging, "new");
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAnyAsync<IOException>(() => JsonSettingsStore.CommitAsync(staging, SettingsPath, CancellationToken.None));
        Assert.Equal("old", await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal("new", await File.ReadAllTextAsync(staging));
    }

    private async Task WriteAsync(string contents)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, contents);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
