using System.Text.Json;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxDestinationSettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(
        Path.GetTempPath(), "sandbox-destination-settings-test-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(directory, "settings.json");
    private JsonSettingsStore Store => new(directory);

    private static SandboxDestinationSelection Registries =>
        new(SandboxDestinationPresets.PackageRegistriesName, 1);

    [Fact]
    public async Task ASavedChoiceRoundTripsWithItsHostsAndKeepsTheHostsInTheirPresentForm()
    {
        var hosts = SandboxDestinationPresets.PackageRegistries.Policy;
        await Store.SaveAsync(new AppSettings(Appearance.Dark, null,
            new AgentSandboxSettings(true, hosts, new SandboxLimits(), 3, 3072, Registries)), CancellationToken.None);

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.Equal(Registries, sandbox.DestinationPreset);
        Assert.Equal(SandboxDestinationPresets.PackageRegistries.Hosts.ToArray(),
            sandbox.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(SandboxDestinationChoiceKind.Preset,
            SandboxDestinationChoice.Evaluate(sandbox.DestinationPreset, sandbox.NetworkPolicy.AllowedHosts).Kind);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        var block = json.RootElement.GetProperty("AgentSandboxes");
        Assert.Equal(
            SandboxDestinationPresets.PackageRegistries.Hosts.ToArray(),
            block.GetProperty("NetworkPolicy").GetProperty("AllowedHosts").EnumerateArray()
                .Select(host => host.GetString()).ToArray());
        Assert.Equal("PackageRegistries", block.GetProperty("DestinationPreset").GetProperty("Name").GetString());
        Assert.Equal(1, block.GetProperty("DestinationPreset").GetProperty("Version").GetInt32());
    }

    [Fact]
    public async Task AFileFromBeforePresetsLoadsAsDenyAllAndIsNotRewritten()
    {
        const string before =
            """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":[]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048}}""";
        await WriteAsync(before);

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(SettingsLoadNotice.None, loaded.Notice);
        var sandbox = loaded.Settings.AgentSandboxes!;
        Assert.Null(sandbox.DestinationPreset);
        Assert.Empty(sandbox.NetworkPolicy.AllowedHosts);
        Assert.Equal(SandboxDestinationChoiceKind.DenyAll,
            SandboxDestinationChoice.Evaluate(sandbox.DestinationPreset, sandbox.NetworkPolicy.AllowedHosts).Kind);
        Assert.Equal(before, await File.ReadAllTextAsync(SettingsPath));
    }

    [Fact]
    public async Task NothingIsAllowedWithoutASavedFileOrWithTheDefaults()
    {
        var loaded = await Store.LoadAsync(CancellationToken.None);
        var sandbox = loaded.Settings.AgentSandboxes ?? AgentSandboxSettings.DisabledDefaults;

        Assert.Empty(sandbox.NetworkPolicy.AllowedHosts);
        Assert.Null(sandbox.DestinationPreset);
        Assert.Equal(SandboxDestinationChoiceKind.DenyAll,
            SandboxDestinationChoice.Evaluate(sandbox.DestinationPreset, sandbox.NetworkPolicy.AllowedHosts).Kind);
        Assert.Empty(AgentSandboxSettings.DisabledDefaults.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task HostsWithoutASavedChoiceLoadAsDenyAllAndTheHostsAreKeptNotInForce()
    {
        await WriteAsync(
            """{"SchemaVersion":2,"Appearance":"Light","AgentSandboxes":{"Enabled":false,"NetworkPolicy":{"AllowedHosts":["pypi.org","*.example.com"]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048}}""");

        var sandbox = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;

        var state = sandbox.DestinationState;
        Assert.Equal(SandboxDestinationChoiceKind.DenyAll, state.Choice.Kind);
        Assert.Empty(state.InForce);
        Assert.Empty(sandbox.InForce.AllowedHosts);
        Assert.Equal(["pypi.org", "*.example.com"], state.Kept.ToArray());
    }

    [Fact]
    public async Task ASavedDenyAllChoiceBesideHostsIsDenyAllAndTheHostsAreKept()
    {
        await WriteAsync(
            """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["pypi.org"]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048,"DestinationPreset":{"Name":"DenyAll","Version":1}}}""");

        var sandbox = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;

        Assert.Equal(SandboxDestinationChoiceKind.DenyAll, sandbox.DestinationState.Choice.Kind);
        Assert.Empty(sandbox.InForce.AllowedHosts);
        Assert.Equal(["pypi.org"], sandbox.DestinationState.Kept.ToArray());
    }

    [Fact]
    public async Task ATypedListThatIsNotInForceRoundTripsAndIsNeverInForceByItself()
    {
        var typed = new NetworkPolicy(["example.com", "*.example.net"]);
        await Store.SaveAsync(new AppSettings(Appearance.Dark, null,
            new AgentSandboxSettings(true, new NetworkPolicy([]), new SandboxLimits(), 3, 3072, null, typed)),
            CancellationToken.None);

        var sandbox = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;

        Assert.Equal(["example.com", "*.example.net"], sandbox.CustomHosts.AllowedHosts.ToArray());
        Assert.Empty(sandbox.NetworkPolicy.AllowedHosts);
        Assert.Empty(sandbox.InForce.AllowedHosts);
        Assert.Equal(["example.com", "*.example.net"], sandbox.DestinationState.Kept.ToArray());
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SettingsPath));
        var block = json.RootElement.GetProperty("AgentSandboxes");
        Assert.Equal(["example.com", "*.example.net"],
            block.GetProperty("CustomHosts").GetProperty("AllowedHosts").EnumerateArray()
                .Select(host => host.GetString()!).ToArray());
        // What the app computes from the saved values is never saved as a second copy.
        Assert.False(block.TryGetProperty("DestinationState", out _));
        Assert.False(block.TryGetProperty("InForce", out _));
    }

    [Fact]
    public async Task AFileWithoutATypedListLoadsWithAnEmptyOneAndAnInvalidListFallsBackToDenyAllWithTheNotice()
    {
        await WriteAsync(
            """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":[]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048,"CustomHosts":null}}""");
        Assert.Empty((await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!.CustomHosts.AllowedHosts);

        await WriteAsync(
            """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":[]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048,"CustomHosts":{"AllowedHosts":["not a host"]}}}""");
        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Theory]
    [InlineData("""{"Name":"Package Registries","Version":1}""")]
    [InlineData("""{"Name":"PackageRegistries","Version":0}""")]
    [InlineData("""{"Name":"PackageRegistries","Version":-3}""")]
    [InlineData("""{"Name":"","Version":1}""")]
    [InlineData("""{"Name":null,"Version":1}""")]
    [InlineData("""{"Name":"PackageRegistries"}""")]
    [InlineData("""{"Name":"PackageRegistries","Version":"one"}""")]
    public async Task AnInvalidSavedChoiceFallsBackToDenyAllWithTheNoticeAndKeepsTheAppearance(string choice)
    {
        await WriteAsync(
            """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":true,"NetworkPolicy":{"AllowedHosts":["pypi.org"]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048,"DestinationPreset":"""
            + choice + "}}");

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(SettingsLoadNotice.AgentSandboxesIgnored, loaded.Notice);
        Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
        Assert.Null(loaded.Settings.AgentSandboxes);
    }

    [Fact]
    public async Task ASavedChoiceOfAFuturePresetIsDenyAllAndItsHostsAreKeptNotInForce()
    {
        await WriteAsync(
            """{"SchemaVersion":2,"Appearance":"Dark","AgentSandboxes":{"Enabled":false,"NetworkPolicy":{"AllowedHosts":["pypi.org"]},"Limits":{},"CpuCount":2,"MemorySizeInMB":2048,"DestinationPreset":{"Name":"FuturePreset","Version":4}}}""");

        var sandbox = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;

        Assert.Equal(new SandboxDestinationSelection("FuturePreset", 4), sandbox.DestinationPreset);
        Assert.Equal(SandboxDestinationChoiceKind.DenyAll, sandbox.DestinationState.Choice.Kind);
        Assert.Empty(sandbox.InForce.AllowedHosts);
        Assert.Equal(["pypi.org"], sandbox.DestinationState.Kept.ToArray());
    }

    [Fact]
    public void EveryOtherChangeKeepsTheSavedChoiceTheHostsAndTheTypedList()
    {
        var kept = new NetworkPolicy(["kept.example"]);
        var settings = new AgentSandboxSettings(
            false, SandboxDestinationPresets.PackageRegistries.Policy, new SandboxLimits(), 2, 2048, Registries, kept);

        var changed = new[]
        {
            settings.WithEnabled(true),
            settings.WithResources(4, 4096),
            settings.WithLimits(new SandboxLimits(cumulativeOutputBudgetBytes: 8388608)),
        };

        Assert.All(changed, next =>
        {
            Assert.Equal(Registries, next.DestinationPreset);
            Assert.Equal(settings.NetworkPolicy.AllowedHosts.ToArray(), next.NetworkPolicy.AllowedHosts.ToArray());
            Assert.Equal(["kept.example"], next.CustomHosts.AllowedHosts.ToArray());
        });
        Assert.True(changed[0].Enabled);
        Assert.Equal(4u, changed[1].CpuCount);
        Assert.Equal(8388608, changed[2].Limits.CumulativeOutputBudgetBytes);
        var hosts = settings.WithDestinations(new NetworkPolicy(["pypi.org"]), SandboxDestinationSelection.Custom);
        Assert.Equal(SandboxDestinationSelection.Custom, hosts.DestinationPreset);
        Assert.Equal(["kept.example"], hosts.CustomHosts.AllowedHosts.ToArray());
        var moved = settings.WithDestinations(new NetworkPolicy([]), null, new NetworkPolicy(["pypi.org"]));
        Assert.Null(moved.DestinationPreset);
        Assert.Equal(["pypi.org"], moved.CustomHosts.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task ChangingResourcesOrTheOutputBudgetOnDiskKeepsTheSavedChoice()
    {
        var settings = new SettingsViewModel(Store, LocalizationTests.English);
        await settings.LoadAsync(CancellationToken.None);
        Assert.True(await settings.SetAgentSandboxNetworkPolicyAsync(
            SandboxDestinationPresets.PackageRegistries.Policy, Registries, CancellationToken.None));

        Assert.True(await settings.SetAgentSandboxResourcesAsync(4, 4096, CancellationToken.None));
        Assert.True(await settings.SetAgentSandboxOutputBudgetAsync(2, CancellationToken.None));

        var reloaded = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;
        Assert.Equal(Registries, reloaded.DestinationPreset);
        Assert.Equal(SandboxDestinationPresets.PackageRegistries.Hosts.ToArray(),
            reloaded.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(4u, reloaded.CpuCount);
        Assert.Equal(2 * AgentSandboxSettings.BytesPerMiB, reloaded.Limits.CumulativeOutputBudgetBytes);
    }

    [Fact]
    public async Task ChangingTheHostsByHandMakesTheChoiceCustomAndNothingLeftIsDenyAll()
    {
        var settings = new SettingsViewModel(Store, LocalizationTests.English);
        await settings.LoadAsync(CancellationToken.None);
        Assert.True(await settings.SetAgentSandboxNetworkPolicyAsync(
            SandboxDestinationPresets.PackageRegistries.Policy, Registries, CancellationToken.None));

        Assert.True(await settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy(SandboxDestinationPresets.PackageRegistries.Hosts.Skip(1).ToArray()),
            CancellationToken.None));

        var saved = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;
        Assert.Equal(SandboxDestinationSelection.Custom, saved.DestinationPreset);
        Assert.Equal(SandboxDestinationChoiceKind.Custom, saved.DestinationState.Choice.Kind);
        Assert.Equal(SandboxDestinationPresets.PackageRegistries.Hosts.Skip(1).ToArray(), saved.InForce.AllowedHosts.ToArray());

        Assert.True(await settings.SetAgentSandboxNetworkPolicyAsync(new NetworkPolicy([]), CancellationToken.None));

        saved = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;
        Assert.Null(saved.DestinationPreset);
        Assert.Equal(SandboxDestinationChoiceKind.DenyAll, saved.DestinationState.Choice.Kind);
    }

    [Fact]
    public async Task MovingAListOutOfForceSavesTheHostsTheChoiceAndTheTypedListInOneWriteAndAFailedWriteChangesNothing()
    {
        var settings = new SettingsViewModel(Store, LocalizationTests.English);
        await settings.LoadAsync(CancellationToken.None);
        Assert.True(await settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy(["example.com", "*.example.net"]), CancellationToken.None));
        var before = await File.ReadAllTextAsync(SettingsPath);

        Assert.True(await settings.SetAgentSandboxDestinationsAsync(
            new NetworkPolicy([]), null, new NetworkPolicy(["example.com", "*.example.net"]), CancellationToken.None));

        var saved = (await Store.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;
        Assert.Empty(saved.NetworkPolicy.AllowedHosts);
        Assert.Null(saved.DestinationPreset);
        Assert.Equal(["example.com", "*.example.net"], saved.CustomHosts.AllowedHosts.ToArray());
        var written = await File.ReadAllTextAsync(SettingsPath);

        // A reader that holds the file makes the next write fail; the committed state and the file stay as they were.
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(await settings.SetAgentSandboxDestinationsAsync(
                new NetworkPolicy(["example.com", "*.example.net"]), SandboxDestinationSelection.Custom,
                new NetworkPolicy([]), CancellationToken.None));
        }

        Assert.Empty(settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts);
        Assert.Equal(["example.com", "*.example.net"], settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Equal(written, await File.ReadAllTextAsync(SettingsPath));
        Assert.NotEqual(before, written);
    }

    private async Task WriteAsync(string contents)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(SettingsPath, contents);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
