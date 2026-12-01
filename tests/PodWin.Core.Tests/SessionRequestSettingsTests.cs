using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionRequestSettingsTests : IDisposable
{
    private readonly string directory =
        Path.Combine(Path.GetTempPath(), "session-settings-" + Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(directory, "settings.json");

    [Fact]
    public async Task MissingPersistedRequestUsesLegacyChannelRequest()
    {
        var legacy = new SessionCreationRequest("PodWinStore", 2, 2048);
        var viewModel = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal(legacy, viewModel.CurrentOwnedSession(legacy));
    }

    [Fact]
    public async Task ConfirmedRequestPersistsAndReloads()
    {
        var viewModel = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);
        await viewModel.LoadAsync(CancellationToken.None);
        var confirmed = new SessionCreationRequest("Workstation", 4, 8192);

        Assert.True(await viewModel.SetOwnedSessionAsync(
            confirmed, CancellationToken.None));

        var reloaded = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);
        await reloaded.LoadAsync(CancellationToken.None);
        Assert.Equal(confirmed,
            reloaded.CurrentOwnedSession(new("PodWin", 2, 2048)));
    }

    [Fact]
    public async Task InvalidPersistedRequestIsIgnoredAndUsesLegacyFallback()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, JsonSerializer.Serialize(new
        {
            SchemaVersion = JsonSettingsStore.CurrentSchemaVersion,
            Appearance = "System",
            OwnedSession = new SessionCreationRequest("default", 0, 0)
        }));
        var legacy = new SessionCreationRequest("PodWin", 2, 2048);
        var viewModel = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal(legacy, viewModel.CurrentOwnedSession(legacy));
        Assert.True(viewModel.HasNotice);
        Assert.Contains("legacy session settings",
            viewModel.Notice, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }
}
