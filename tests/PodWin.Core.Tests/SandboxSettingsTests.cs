using System.Text.Json;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxSettingsTests : IDisposable
{
    private static readonly string[] exampleHosts = ["example.com"];
    private static readonly string[] apiHosts = ["api.example.com"];
    private static readonly string[] twoHosts = ["example.com", "api.example.com"];
    private readonly string directory = Path.Combine(Path.GetTempPath(), "sandbox-settings-test-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(directory, "settings.json");
    private JsonSettingsStore Store => new(directory);

    [Fact]
    public async Task SchemaTwoRoundTripPreservesSandboxSettings()
    {
        var settings = new AppSettings(Appearance.Dark, null,
            new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]),
                new SandboxLimits(tokenBudget: 5000), 4, 4096));
        await Store.SaveAsync(settings, CancellationToken.None);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.True(sandbox.Enabled);
        Assert.Equal(exampleHosts, sandbox.NetworkPolicy.AllowedHosts);
        Assert.Equal(5000, sandbox.Limits.TokenBudget);
        Assert.Equal(4u, sandbox.CpuCount);
        Assert.Equal(4096u, sandbox.MemorySizeInMB);
    }

    [Fact]
    public async Task SchemaTwoRoundTripsWildcardEntries()
    {
        var settings = new AppSettings(Appearance.Dark, null,
            new AgentSandboxSettings(true,
                new NetworkPolicy(["*.githubusercontent.com", "pypi.org"]),
                new SandboxLimits(), 2, 2048));

        await Store.SaveAsync(settings, CancellationToken.None);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        await Store.SaveAsync(loaded.Settings, CancellationToken.None);
        var reloaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(SettingsLoadNotice.None, reloaded.Notice);
        Assert.Equal(["*.githubusercontent.com", "pypi.org"],
            reloaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts.ToArray());
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
    }

    [Fact]
    public async Task InvalidWildcardFallsBackToIgnoredNotice()
    {
        const string invalid = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["*.com"]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(invalid);

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Null(loaded.Settings.AgentSandboxes);
        Assert.Equal(invalid, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task VersionOneFileWithoutSandboxBlockLoadsNullSandboxes()
    {
        const string v1 = """{"SchemaVersion":1,"Appearance":"Light"}""";
        await WriteAsync(v1);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(Appearance.Light, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
        // Loading never rewrites the file; only an explicit save migrates it to schema 2.
        Assert.Equal(v1, await File.ReadAllTextAsync(SettingsPath));
        await Store.SaveAsync(loaded.Settings, CancellationToken.None);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.False(json.RootElement.GetProperty("AgentSandboxes").GetProperty("Enabled").GetBoolean());
    }

    [Fact]
    public async Task VersionZeroFileMigratesAppearanceAndLoadsNullSandboxes()
    {
        const string v0 = """{"SchemaVersion":0,"Theme":"Dark"}""";
        await WriteAsync(v0);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
        // Loading never rewrites the file; only an explicit save migrates it to schema 2.
        Assert.Equal(v0, await File.ReadAllTextAsync(SettingsPath));
        await Store.SaveAsync(loaded.Settings, CancellationToken.None);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.False(json.RootElement.GetProperty("AgentSandboxes").GetProperty("Enabled").GetBoolean());
    }

    [Fact]
    public async Task VersionTwoFileWithValidSandboxBlockLoads()
    {
        const string v2 = """{"SchemaVersion":2,"Appearance":"Light","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["api.example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":null},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(Appearance.Light, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.True(sandbox.Enabled);
        Assert.Equal(apiHosts, sandbox.NetworkPolicy.AllowedHosts);
        Assert.Equal(600, sandbox.Limits.RuntimeTtlSeconds);
    }

    [Fact]
    public async Task SettingsRoundTripPersistsCumulativeBudget()
    {
        var settings = new AppSettings(Appearance.Dark, null,
            new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]),
                new SandboxLimits(cumulativeOutputBudgetBytes: 8388608), 2, 2048));
        await Store.SaveAsync(settings, CancellationToken.None);
        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath)))
        {
            Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        }
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(8388608, loaded.Settings.AgentSandboxes!.Limits.CumulativeOutputBudgetBytes);
    }

    [Fact]
    public async Task OutputBudgetSettingPersistsForFutureSandboxCreates()
    {
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);

        Assert.True(await model.SetAgentSandboxOutputBudgetAsync(8, CancellationToken.None));

        var reloaded = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(SettingsLoadNotice.None, reloaded.Notice);
        Assert.NotNull(reloaded.Settings.AgentSandboxes);
        Assert.False(reloaded.Settings.AgentSandboxes!.Enabled);
        Assert.Equal(8 * AgentSandboxSettings.BytesPerMiB,
            reloaded.Settings.AgentSandboxes.Limits.CumulativeOutputBudgetBytes);
    }

    [Fact]
    public async Task SettingsWithoutCumulativeBudgetLoadDefault()
    {
        const string v2 = """{"SchemaVersion":2,"Appearance":"Light","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["api.example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":null},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(4194304, loaded.Settings.AgentSandboxes!.Limits.CumulativeOutputBudgetBytes);
        await Store.SaveAsync(loaded.Settings, CancellationToken.None);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
    }

    [Fact]
    public async Task VersionTwoFileWithInvalidSandboxBlockFallsBackToDisabledWithNotice()
    {
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["192.168.1.1"]},"Limits":{"RuntimeTtlSeconds":1800,"CommandTimeoutSeconds":120,"OutputLimitBytes":65536,"TokenBudget":null},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task VersionTwoFileWithDuplicateAllowedHostsFallsBackToDisabledWithNotice()
    {
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"],"AllowedHosts":[]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task FutureFileWithSandboxBlockIsPreservedAndNotWritable()
    {
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        const string future = """{"SchemaVersion":3,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"]},"Limits":{"RuntimeTtlSeconds":1800,"CommandTimeoutSeconds":120,"OutputLimitBytes":65536,"TokenBudget":null},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(future);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.False(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.UnsupportedSchema, loaded.Notice);
        await model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
        Assert.Equal(future, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task AppearanceSavedBeforeSandboxIsRetainedByLaterSandboxSave()
    {
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        await model.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
        await model.SetAgentSandboxSettingsAsync(new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 2, 2048), CancellationToken.None);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.True(sandbox.Enabled);
    }

    [Fact]
    public async Task SandboxSavedBeforeAppearanceIsRetainedByLaterAppearanceSave()
    {
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        await model.SetAgentSandboxSettingsAsync(new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 2, 2048), CancellationToken.None);
        await model.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.True(sandbox.Enabled);
    }

    [Fact]
    public async Task SaveWritesSchemaTwoWithSandboxBlock()
    {
        await Store.SaveAsync(new(Appearance.Dark, null,
            new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 2, 2048)), CancellationToken.None);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.True(json.RootElement.GetProperty("AgentSandboxes").GetProperty("Enabled").GetBoolean());
    }

    [Fact]
    public async Task SaveWithoutSandboxSettingsWritesDisabledDefaults()
    {
        await Store.SaveAsync(new(Appearance.Dark), CancellationToken.None);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        Assert.Equal(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        Assert.False(json.RootElement.GetProperty("AgentSandboxes").GetProperty("Enabled").GetBoolean());
    }

    [Fact]
    public async Task FailedSandboxSavePreservesCommittedSettings()
    {
        await Store.SaveAsync(new(Appearance.Light, null,
            new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 2, 2048)), CancellationToken.None);
        var original = await File.ReadAllTextAsync(SettingsPath);
        using (var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var model = new SettingsViewModel(Store, LocalizationTests.English);
            await model.LoadAsync(CancellationToken.None);
            await model.SetAgentSandboxSettingsAsync(new AgentSandboxSettings(false, new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), 2, 2048), CancellationToken.None);
            Assert.True(model.HasNotice);
        }
        Assert.Equal(original, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task FailedUnchangedNetworkPolicySaveReturnsFalse()
    {
        var settings = new AppSettings(Appearance.Light, null,
            new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 2, 2048));
        await Store.SaveAsync(settings, CancellationToken.None);
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);

        var committed = await model.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy(["example.com"]), CancellationToken.None);

        Assert.False(committed);
        Assert.Equal(["example.com"],
            model.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task CanceledSandboxSavePreservesCommittedSettings()
    {
        await Store.SaveAsync(new(Appearance.Light, null,
            new AgentSandboxSettings(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 2, 2048)), CancellationToken.None);
        var original = await File.ReadAllTextAsync(SettingsPath);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store.SaveAsync(new(Appearance.Light, null,
                new AgentSandboxSettings(false, new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), 2, 2048)), new CancellationToken(true)));
        Assert.Equal(original, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task InvalidPlacementDeserializationPreservesValidSandbox()
    {
        // Placement {} fails deserialization (missing required properties); the sandbox block is valid.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","Placement":{},"AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.PlacementIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.Placement);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        Assert.True(loaded.Settings.AgentSandboxes!.Enabled);
    }

    [Fact]
    public async Task InvalidPlacementWithValidSandboxPreservesAllValuesThroughViewModelSave()
    {
        // Invalid placement plus a valid sandbox block: loading through the view model, saving
        // appearance, and reloading must preserve every allowlist, resource, and limit value,
        // not just Enabled. This guards the original placement data-loss bug end-to-end.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Light","Placement":{},"AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com","api.example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var model = new SettingsViewModel(Store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        await model.SetAppearanceAsync(Appearance.Dark, CancellationToken.None);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.True(sandbox.Enabled);
        Assert.Equal(twoHosts, sandbox.NetworkPolicy.AllowedHosts);
        Assert.Equal(600, sandbox.Limits.RuntimeTtlSeconds);
        Assert.Equal(60, sandbox.Limits.CommandTimeoutSeconds);
        Assert.Equal(8192, sandbox.Limits.OutputLimitBytes);
        Assert.Equal(5000, sandbox.Limits.TokenBudget);
        Assert.Equal(2u, sandbox.CpuCount);
        Assert.Equal(2048u, sandbox.MemorySizeInMB);
    }

    [Fact]
    public async Task StructurallyInvalidPlacementPreservesValidSandbox()
    {
        // Placement Version 2 deserializes but is structurally invalid (Version != 1); the sandbox block is valid.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","Placement":{"Version":2,"X":10,"Y":20,"Width":800,"Height":600,"IsMaximized":false,"Monitor":{"Id":"primary","X":0,"Y":0,"Width":1920,"Height":1080,"DpiScale":1.0,"IsPrimary":true}},"AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.PlacementIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.Placement);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        Assert.True(loaded.Settings.AgentSandboxes!.Enabled);
    }

    [Fact]
    public async Task ValidPlacementPreservedWhenSandboxInvalid()
    {
        // Placement is valid; the sandbox block holds an IP literal (invalid) and must fall back to disabled.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","Placement":{"Version":1,"X":10,"Y":20,"Width":800,"Height":600,"IsMaximized":false,"Monitor":{"Id":"primary","X":0,"Y":0,"Width":1920,"Height":1080,"DpiScale":1.0,"IsPrimary":true}},"AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["192.168.1.1"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.Placement);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task InvalidPlacementAndInvalidSandboxCombineNotices()
    {
        // Both placement (deserialize failure) and sandbox (IP literal) are invalid; the notice must name both.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","Placement":{},"AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["192.168.1.1"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.PlacementIgnored | SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Null(loaded.Settings.Placement);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task VersionOneFileWithSandboxBlockLoadsNullSandboxes()
    {
        // A v1 file that happens to contain an AgentSandboxes block must migrate to disabled (null), not parse it.
        const string v1 = """{"SchemaVersion":1,"Appearance":"Light","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v1);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(Appearance.Light, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task VersionZeroFileWithSandboxBlockLoadsNullSandboxes()
    {
        // A v0 file that happens to contain an AgentSandboxes block must migrate to disabled (null), not parse it.
        const string v0 = """{"SchemaVersion":0,"Theme":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v0);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task NullAllowedHostsFallsBackToDisabledWithNotice()
    {
        // AllowedHosts:null is an invalid nested network setting; it must produce a notice and disabled fallback.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":null},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task MissingAllowedHostsFallsBackToDisabledWithNotice()
    {
        // A NetworkPolicy object missing the required AllowedHosts property is invalid, like
        // null or a wrong type: it must produce a visible notice and a disabled fallback while
        // preserving the valid appearance, placement, and the file itself.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","Placement":{"Version":1,"X":10,"Y":20,"Width":800,"Height":600,"IsMaximized":false,"Monitor":{"Id":"primary","X":0,"Y":0,"Width":1920,"Height":1080,"DpiScale":1.0,"IsPrimary":true}},"AgentSandboxes":{"Enabled":true,"NetworkPolicy":{},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.Placement);
        Assert.Null(loaded.Settings.AgentSandboxes);
        Assert.Equal(v2, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task WrongTypeAllowedHostsFallsBackToDisabledWithNotice()
    {
        // AllowedHosts with a non-array value is an invalid nested network setting; it must produce a notice.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":"example.com"},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task EmptyAllowedHostsLoadsValidDenyAll()
    {
        // An empty AllowedHosts array is a valid deny-all, with no notice.
        const string v2 = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":[]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        Assert.True(loaded.Settings.AgentSandboxes!.Enabled);
        Assert.Empty(loaded.Settings.AgentSandboxes.NetworkPolicy.AllowedHosts);
    }

    [Theory]
    [InlineData(1u, 256u)]
    [InlineData(64u, 65536u)]
    public async Task SandboxCpuAndMemoryBoundsSurviveRealStoreRoundTrip(uint cpu, uint memory)
    {
        var settings = new AppSettings(Appearance.System, null,
            new AgentSandboxSettings(false, new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), cpu, memory));
        await Store.SaveAsync(settings, CancellationToken.None);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        Assert.NotNull(loaded.Settings.AgentSandboxes);
        Assert.Equal(cpu, loaded.Settings.AgentSandboxes!.CpuCount);
        Assert.Equal(memory, loaded.Settings.AgentSandboxes.MemorySizeInMB);
    }

    [Theory]
    [InlineData(0, 2048)]
    [InlineData(65, 2048)]
    [InlineData(2, 255)]
    [InlineData(2, 65537)]
    public async Task OutOfRangeCpuOrMemoryInFileFallsBackToDisabledWithNotice(int cpu, int memory)
    {
        var v2 = """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["example.com"]},"Limits":{"RuntimeTtlSeconds":600,"CommandTimeoutSeconds":60,"OutputLimitBytes":8192,"TokenBudget":5000},"CpuCount":CPU,"MemorySizeInMB":MEMORY}}"""
            .Replace("CPU", cpu.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("MEMORY", memory.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        await WriteAsync(v2);
        var loaded = await Store.LoadAsync(CancellationToken.None);
        Assert.True(loaded.CanSave);
        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    private async Task WriteAsync(string contents)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, contents);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
