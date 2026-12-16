using System.Text.Json;
using System.Reflection;
using PodWin.App;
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

    [Theory]
    [InlineData("io")]
    [InlineData("cancel")]
    [InlineData("busy")]
    public async Task FailedOrSkippedSettingsSaveStillUsesRecordedRequestForReconnectAndProbe(
        string failure)
    {
        var recorded = new SessionCreationRequest("RecordedWorkstation", 6, 12288);
        var legacy = new SessionCreationRequest("PodWinStore", 2, 2048);
        var store = new FailingSettingsStore(failure);
        var viewModel = new SettingsViewModel(store, LocalizationTests.English);
        if (failure != "busy")
            await viewModel.LoadAsync(CancellationToken.None);

        Assert.False(await viewModel.SetOwnedSessionAsync(
            recorded, CancellationToken.None));

        var storage = new RecordedRequestStorage(recorded);
        var resolved = RetainedSessionRequestResolver.Resolve(
            storage, viewModel, legacy);
        Assert.Equal(recorded, resolved);
        Assert.Equal(
            RetainedSessionProbeResult.Reusable,
            storage.ProbeRetainedSession(resolved));
        Assert.Equal(recorded, storage.LastProbeRequest);
    }

    [Fact]
    public async Task CustomizedSettingsWithoutRetainedStorageKeepCreateApplicable()
    {
        var legacy = new SessionCreationRequest("PodWinStore", 2, 2048);
        var customized = new SessionCreationRequest("CustomPodWin", 6, 12288);
        var viewModel = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);
        await viewModel.LoadAsync(CancellationToken.None);
        Assert.True(await viewModel.SetOwnedSessionAsync(customized, CancellationToken.None));
        var storage = new NoRecordStorage();
        var request = RetainedSessionRequestResolver.Resolve(storage, viewModel, legacy);
        var probed = RetainedSessionProbePolicy.Probe(storage, request);
        var normalize = typeof(RetainedSessionRequestResolver).GetMethod(
            "NormalizeProbeOutcome", BindingFlags.Static | BindingFlags.Public);

        Assert.DoesNotContain(
            "resolvedRequest != legacyRequest",
            SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"),
            StringComparison.Ordinal);
        Assert.NotNull(normalize);
        var normalized = (RetainedSessionProbeOutcome)normalize.Invoke(
            null,
            [probed, false])!;
        var state = SessionFlyoutState.Calculate(
            new(
                null, false, ContainerInventoryState.Unknown, null, false,
                SessionState.Unknown, SessionStatusOperation.None, false, false,
                false, false, true, true, true, normalized.State),
            LocalizationTests.English);

        Assert.Equal(RetainedSessionProbeResult.None, normalized.State);
        Assert.True(state.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.False(state.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        Assert.Contains(
            "CreateOwnedSessionButton.IsEnabled = launchable &&" +
            "\n            sessionFlyout.RetainedSessionState == RetainedSessionProbeResult.None;",
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedRetainedRequestReadKeepsProbeNoneRecoverableAsUnknown()
    {
        var legacy = new SessionCreationRequest("PodWinStore", 2, 2048);
        var customized = new SessionCreationRequest("CustomPodWin", 6, 12288);
        var viewModel = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);
        await viewModel.LoadAsync(CancellationToken.None);
        Assert.True(await viewModel.SetOwnedSessionAsync(customized, CancellationToken.None));
        var storage = new NoRecordStorage(failRead: true);
        var resolver = typeof(RetainedSessionRequestResolver).GetMethod(
            "ResolveWithStatus", BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic);

        Assert.NotNull(resolver);
        var resolution = resolver.Invoke(null, [storage, viewModel, legacy])!;
        Assert.True((bool)resolution.GetType().GetProperty("StorageReadFailed")!.GetValue(resolution)!);
        var request = (SessionCreationRequest)resolution.GetType().GetProperty("Request")!
            .GetValue(resolution)!;
        var probed = RetainedSessionProbePolicy.Probe(storage, request);
        var normalize = typeof(RetainedSessionRequestResolver).GetMethod(
            "NormalizeProbeOutcome", BindingFlags.Static | BindingFlags.Public)!;
        var normalized = (RetainedSessionProbeOutcome)normalize.Invoke(
            null, [probed, true])!;

        Assert.Equal(RetainedSessionProbeResult.None, probed.State);
        Assert.Equal(RetainedSessionProbeResult.Unknown, normalized.State);
        var state = SessionFlyoutState.Calculate(
            new(
                null, false, ContainerInventoryState.Unknown, null, false,
                SessionState.Unknown, SessionStatusOperation.None, false, false,
                false, false, true, true, true, normalized.State, false, false, true),
            LocalizationTests.English);
        Assert.False(state.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.False(state.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        Assert.True(state.Actions.IsVisible(SessionFlyoutAction.CheckAgain));
    }

    [Fact]
    public async Task PersistedRequestAboveSyntheticCurrentLimitsSurvivesLoadAndSave()
    {
        var constrained = new SessionResourceLimits(1, 1024);
        var persisted = new SessionCreationRequest("LargeWorkstation", 12, 32768);
        Assert.True(
            persisted.CpuCount > constrained.MaxCpuCount &&
            persisted.MemorySizeInMB > constrained.MaxMemorySizeInMB);
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, JsonSerializer.Serialize(new
        {
            SchemaVersion = JsonSettingsStore.CurrentSchemaVersion,
            Appearance = "Dark",
            OwnedSession = persisted
        }));

        var viewModel = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);
        await viewModel.LoadAsync(CancellationToken.None);
        Assert.Equal(persisted, viewModel.CurrentOwnedSession(new("PodWin", 2, 2048)));
        Assert.True(await viewModel.SetOwnedSessionAsync(persisted, CancellationToken.None));

        var reloaded = new SettingsViewModel(
            new JsonSettingsStore(directory), LocalizationTests.English);
        await reloaded.LoadAsync(CancellationToken.None);
        Assert.Equal(persisted, reloaded.CurrentOwnedSession(new("PodWin", 2, 2048)));
        Assert.False(reloaded.HasNotice);
    }

    private sealed class FailingSettingsStore(string failure) : ISettingsStore
    {
        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new SettingsLoadResult(new()));

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken) =>
            failure == "cancel"
                ? Task.FromCanceled(new CancellationToken(true))
                : Task.FromException(new IOException("Settings save failed."));
    }

    private sealed class RecordedRequestStorage(SessionCreationRequest recorded) : ISessionStorage
    {
        public SessionCreationRequest? LastProbeRequest { get; private set; }

        public ISessionStorageLease CreateNew(SessionCreationRequest request) =>
            throw new NotSupportedException();

        public ISessionStorageLease OpenExisting(SessionCreationRequest request) =>
            throw new NotSupportedException();

        public SessionCreationRequest? ReadRetainedSessionRequest() => recorded;

        public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request)
        {
            LastProbeRequest = request;
            return request == recorded
                ? RetainedSessionProbeResult.Reusable
                : RetainedSessionProbeResult.Unusable;
        }
    }

    private sealed class NoRecordStorage(bool failRead = false) : ISessionStorage
    {
        public ISessionStorageLease CreateNew(SessionCreationRequest request) =>
            throw new NotSupportedException();

        public ISessionStorageLease OpenExisting(SessionCreationRequest request) =>
            throw new NotSupportedException();

        public SessionCreationRequest? ReadRetainedSessionRequest() =>
            failRead ? throw new IOException("read failed") : null;

        public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request) =>
            RetainedSessionProbeResult.None;
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }
}
