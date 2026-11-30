using System.Runtime.Versioning;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class PresentationTests
{
    [Fact]
    public void ProductionPresentationAssemblyIsIndependentOfWinUI()
    {
        var assembly = typeof(MainViewModel).Assembly;
        Assert.Equal("PodWin.Presentation", assembly.GetName().Name);
        Assert.Same(assembly, typeof(SettingsViewModel).Assembly);
        Assert.Same(assembly, typeof(ISettingsStore).Assembly);
        Assert.Same(assembly, typeof(JsonSettingsStore).Assembly);
        Assert.Same(assembly, typeof(NavigationService).Assembly);
        Assert.Same(assembly, typeof(NavigationViewModel).Assembly);
        Assert.Same(assembly, typeof(ConnectionService).Assembly);
        Assert.Equal(".NETCoreApp,Version=v11.0",
            Assert.Single(assembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
                .Cast<TargetFrameworkAttribute>()).FrameworkName);
        Assert.Empty(assembly.GetCustomAttributes(typeof(TargetPlatformAttribute), false));
        Assert.Empty(assembly.GetCustomAttributes(typeof(SupportedOSPlatformAttribute), false));
        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();
        Assert.Contains("PodWin.Core", references);
        Assert.DoesNotContain("PodWin", references);
        Assert.DoesNotContain("Microsoft.WinUI", references);
        Assert.DoesNotContain("Microsoft.UI.Xaml", references);
        Assert.DoesNotContain("Microsoft.Windows.SDK.NET", references);
    }

    [Fact]
    public async Task SettingsLoadPublishesFakeStoreResultAndObservableNotice()
    {
        var store = new FakeSettingsStore { Result = new(new(Appearance.Dark), SettingsLoadNotice.Unreadable, false) };
        var model = new SettingsViewModel(store, LocalizationTests.English);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        using var cancellation = new CancellationTokenSource();

        await model.LoadAsync(cancellation.Token);

        Assert.Equal(Appearance.Dark, model.Appearance);
        Assert.Equal(LocalizationTests.English.GetString("SettingsLoadUnreadable"), model.Notice);
        Assert.True(model.HasNotice);
        Assert.Contains(nameof(model.Appearance), changed);
        Assert.Contains(nameof(model.Notice), changed);
        Assert.Contains(nameof(model.HasNotice), changed);
        Assert.Equal(cancellation.Token, store.LastToken);
        Assert.Null(store.Saved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedSettingsSaveKeepsLaunchAppearanceAndSuccessfulRetryClearsNotice(bool accessDenied)
    {
        var store = new FakeSettingsStore
        {
            SaveError = accessDenied ? new UnauthorizedAccessException("Synthetic failure") : new IOException("Synthetic failure")
        };
        var model = new SettingsViewModel(store, LocalizationTests.English);
        using var cancellation = new CancellationTokenSource();

        await model.LoadAsync(cancellation.Token);
        await model.SetAppearanceAsync(Appearance.Light, cancellation.Token);

        Assert.Equal(Appearance.Light, model.Appearance);
        Assert.True(model.HasNotice);
        Assert.Contains("this launch only", model.Notice);
        Assert.Null(store.Saved);
        Assert.Equal(cancellation.Token, store.LastToken);

        store.SaveError = null;
        await model.SetAppearanceAsync(Appearance.Dark, cancellation.Token);

        Assert.Equal(new AppSettings(Appearance.Dark), store.Saved);
        Assert.Equal(Appearance.Dark, model.Appearance);
        Assert.Null(model.Notice);
        Assert.False(model.HasNotice);
    }

    [Fact]
    public async Task CanceledSettingsOperationsPropagateWithoutReportingPersistenceSuccess()
    {
        var store = new FakeSettingsStore();
        var model = new SettingsViewModel(store, LocalizationTests.English) { Notice = "Previous notice" };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.LoadAsync(cancellation.Token));
        Assert.Equal(Appearance.System, model.Appearance);
        Assert.False(model.CanEditAppearance);
        await model.LoadAsync(CancellationToken.None);
        model.Notice = "Previous notice";
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.SetAppearanceAsync(Appearance.Dark, cancellation.Token));

        Assert.Equal(cancellation.Token, store.LastToken);
        Assert.Equal(Appearance.Dark, model.Appearance);
        Assert.Equal("Previous notice", model.Notice);
        Assert.Null(store.Saved);
    }

    private sealed class FakeSettingsStore : ISettingsStore
    {
        public SettingsLoadResult Result { get; init; } = new(new());
        public Exception? SaveError { get; set; }
        public AppSettings? Saved { get; private set; }
        public CancellationToken LastToken { get; private set; }

        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
        {
            LastToken = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Result);
        }

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        {
            LastToken = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            if (SaveError is not null)
                throw SaveError;
            Saved = settings;
            return Task.CompletedTask;
        }
    }
}
