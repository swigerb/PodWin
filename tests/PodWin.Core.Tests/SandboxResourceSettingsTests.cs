using System.Globalization;
using System.Xml.Linq;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxResourceSettingsTests
{
    private static readonly AgentSandboxSettings original =
        new(true, new NetworkPolicy(["example.com"]), new SandboxLimits(tokenBudget: 5000), 2, 2048);

    [Fact]
    public async Task ResourcesRoundTripThroughStore()
    {
        var (model, store) = await LoadedAsync(original);

        Assert.True(await model.SetAgentSandboxResourcesAsync(4, 4096, CancellationToken.None));

        var saved = Assert.Single(store.Saves);
        var sandbox = Assert.IsType<AgentSandboxSettings>(saved.AgentSandboxes);
        Assert.Equal(4u, sandbox.CpuCount);
        Assert.Equal(4096u, sandbox.MemorySizeInMB);
        Assert.True(sandbox.Enabled);
        Assert.Equal(original.NetworkPolicy.AllowedHosts, sandbox.NetworkPolicy.AllowedHosts);
        Assert.Equal(original.Limits, sandbox.Limits);
        Assert.Equal(Appearance.Dark, saved.Appearance);
        Assert.Equal(4, model.AgentSandboxCpuValue);
        Assert.Equal(4096, model.AgentSandboxMemoryValue);
    }

    [Fact]
    public async Task OutputBudgetRoundTripsAsMiBAndPreservesTheOtherDefaults()
    {
        var (model, store) = await LoadedAsync(original);

        Assert.True(await model.SetAgentSandboxOutputBudgetAsync(8, CancellationToken.None));

        var saved = Assert.Single(store.Saves);
        var sandbox = Assert.IsType<AgentSandboxSettings>(saved.AgentSandboxes);
        Assert.Equal(8 * AgentSandboxSettings.BytesPerMiB,
            sandbox.Limits.CumulativeOutputBudgetBytes);
        Assert.Equal(original.Limits.RuntimeTtlSeconds, sandbox.Limits.RuntimeTtlSeconds);
        Assert.Equal(original.Limits.CommandTimeoutSeconds, sandbox.Limits.CommandTimeoutSeconds);
        Assert.Equal(original.Limits.OutputLimitBytes, sandbox.Limits.OutputLimitBytes);
        Assert.Equal(original.Limits.TokenBudget, sandbox.Limits.TokenBudget);
        Assert.Equal(original.CpuCount, sandbox.CpuCount);
        Assert.Equal(original.MemorySizeInMB, sandbox.MemorySizeInMB);
        Assert.True(sandbox.Enabled);
        Assert.Equal(original.NetworkPolicy.AllowedHosts, sandbox.NetworkPolicy.AllowedHosts);
        Assert.Equal(8, model.AgentSandboxOutputBudgetMiBValue);
    }

    [Theory]
    [InlineData(double.NaN, 2048)]
    [InlineData(0, 2048)]
    [InlineData(65, 2048)]
    [InlineData(2.5, 2048)]
    [InlineData(double.PositiveInfinity, 2048)]
    [InlineData(2, 255)]
    [InlineData(2, 65537)]
    [InlineData(2, 2048.5)]
    public async Task OutOfRangeAndNonIntegerValuesAreRejectedWithoutWrite(double cpu, double memory)
    {
        var (model, store) = await LoadedAsync(original);

        Assert.False(await model.SetAgentSandboxResourcesAsync(cpu, memory, CancellationToken.None));

        Assert.Empty(store.Saves);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(65)]
    [InlineData(4.5)]
    [InlineData(double.PositiveInfinity)]
    public async Task InvalidOutputBudgetValuesAreRejectedWithoutWrite(double outputBudgetMiB)
    {
        var (model, store) = await LoadedAsync(original);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.False(await model.SetAgentSandboxOutputBudgetAsync(outputBudgetMiB, CancellationToken.None));

        Assert.Empty(store.Saves);
        Assert.Equal(
            original.Limits.CumulativeOutputBudgetBytes / (double)AgentSandboxSettings.BytesPerMiB,
            model.AgentSandboxOutputBudgetMiBValue);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxOutputBudgetMiBValue), changed);
    }

    [Fact]
    public async Task StoredSubMiBOutputBudgetRemainsCommittedWhenTheControlRepublishesIt()
    {
        var limits = original.Limits;
        var stored = new AgentSandboxSettings(
            original.Enabled,
            original.NetworkPolicy,
            new SandboxLimits(limits.RuntimeTtlSeconds, limits.CommandTimeoutSeconds,
                limits.OutputLimitBytes, limits.TokenBudget, cumulativeOutputBudgetBytes: 1),
            original.CpuCount,
            original.MemorySizeInMB);
        var (model, store) = await LoadedAsync(stored);

        Assert.False(await model.SetAgentSandboxOutputBudgetAsync(
            model.AgentSandboxOutputBudgetMiBValue, CancellationToken.None));

        Assert.Empty(store.Saves);
        Assert.Equal(1, model.CurrentAgentSandboxes.Limits.CumulativeOutputBudgetBytes);
    }

    [Fact]
    public async Task UnchangedValuesDoNotWrite()
    {
        var (model, store) = await LoadedAsync(null);

        Assert.True(await model.SetAgentSandboxResourcesAsync(2, 2048, CancellationToken.None));

        Assert.Empty(store.Saves);
    }

    [Fact]
    public async Task ResourceSaveNeverEnablesTheListenerOrWidensNetworkPolicy()
    {
        var (model, store) = await LoadedAsync(null);

        Assert.True(await model.SetAgentSandboxResourcesAsync(4, 4096, CancellationToken.None));

        var sandbox = Assert.IsType<AgentSandboxSettings>(Assert.Single(store.Saves).AgentSandboxes);
        Assert.False(sandbox.Enabled);
        Assert.Empty(sandbox.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task FailedSaveKeepsCommittedValuesAndRepublishesThem()
    {
        var (model, store) = await LoadedAsync(original);
        store.SaveError = new IOException();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.False(await model.SetAgentSandboxResourcesAsync(4, 4096, CancellationToken.None));

        Assert.Equal(2, model.AgentSandboxCpuValue);
        Assert.Equal(2048, model.AgentSandboxMemoryValue);
        Assert.NotNull(model.Notice);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxCpuValue), changed);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxMemoryValue), changed);
    }

    [Fact]
    public async Task FailedOutputBudgetSaveKeepsCommittedValueAndRepublishesIt()
    {
        var (model, store) = await LoadedAsync(original);
        store.SaveError = new IOException();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.False(await model.SetAgentSandboxOutputBudgetAsync(8, CancellationToken.None));

        Assert.Equal(4, model.AgentSandboxOutputBudgetMiBValue);
        Assert.NotNull(model.Notice);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxOutputBudgetMiBValue), changed);
    }

    [Fact]
    public async Task NothingIsWrittenBeforeLoad()
    {
        var store = new RecordingSettingsStore(new(new(Appearance.Dark, null, original)));
        var model = new SettingsViewModel(store, LocalizationTests.English);

        Assert.False(await model.SetAgentSandboxResourcesAsync(4, 4096, CancellationToken.None));

        Assert.Empty(store.Saves);
    }

    [Fact]
    public async Task LoadPublishesStoredValues()
    {
        var stored = new AgentSandboxSettings(false, new NetworkPolicy([]),
            new SandboxLimits(cumulativeOutputBudgetBytes: 12 * AgentSandboxSettings.BytesPerMiB), 8, 8192);
        var store = new RecordingSettingsStore(new(new(Appearance.Dark, null, stored)));
        var model = new SettingsViewModel(store, LocalizationTests.English);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        await model.LoadAsync(CancellationToken.None);

        Assert.Equal(8, model.AgentSandboxCpuValue);
        Assert.Equal(8192, model.AgentSandboxMemoryValue);
        Assert.Equal(12, model.AgentSandboxOutputBudgetMiBValue);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxCpuValue), changed);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxMemoryValue), changed);
        Assert.Contains(nameof(SettingsViewModel.AgentSandboxOutputBudgetMiBValue), changed);
    }

    [Fact]
    public void SettingsPageDeclaresAllBoxesWithBoundsFromTheSandboxContracts()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        XElement Box(string name) => page.Descendants().Single(element => (string?)element.Attribute(x + "Name") == name);
        static string Text(uint value) => value.ToString(CultureInfo.InvariantCulture);

        var cpu = Box("SandboxCpuBox");
        var memory = Box("SandboxMemoryBox");
        var outputBudget = Box("SandboxOutputBudgetBox");

        Assert.Equal(Text(AgentSandboxSettings.MinCpuCount), (string?)cpu.Attribute("Minimum"));
        Assert.Equal(Text(AgentSandboxSettings.MaxCpuCount), (string?)cpu.Attribute("Maximum"));
        Assert.Equal(Text(AgentSandboxSettings.MinMemorySizeInMB), (string?)memory.Attribute("Minimum"));
        Assert.Equal(Text(AgentSandboxSettings.MaxMemorySizeInMB), (string?)memory.Attribute("Maximum"));
        Assert.Equal(Text((uint)AgentSandboxSettings.MinOutputBudgetMiB), (string?)outputBudget.Attribute("Minimum"));
        Assert.Equal(Text((uint)AgentSandboxSettings.MaxOutputBudgetMiB), (string?)outputBudget.Attribute("Maximum"));
        Assert.Equal("Disabled", (string?)outputBudget.Attribute("ValidationMode"));
        Assert.Equal("SandboxResources_ValueChanged", (string?)cpu.Attribute("ValueChanged"));
        Assert.Equal("SandboxResources_ValueChanged", (string?)memory.Attribute("ValueChanged"));
        Assert.Equal("SandboxOutputBudget_ValueChanged", (string?)outputBudget.Attribute("ValueChanged"));
        Assert.Equal("{x:Bind ViewModel.AgentSandboxOutputBudgetMiBValue, Mode=OneWay}",
            (string?)outputBudget.Attribute("Value"));
        Assert.Equal("SettingsSandboxOutputBudgetBox",
            (string?)outputBudget.Attribute("AutomationProperties.AutomationId"));

        var strings = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");
        foreach (var key in new[]
        {
            "AgentSandboxSettingsCpuHeader.Text",
            "AgentSandboxSettingsCpuDescription.Text",
            "AgentSandboxSettingsCpu.AutomationProperties.Name",
            "AgentSandboxSettingsMemoryHeader.Text",
            "AgentSandboxSettingsMemoryDescription.Text",
            "AgentSandboxSettingsMemory.AutomationProperties.Name",
            "AgentSandboxSettingsOutputBudgetHeader.Text",
            "AgentSandboxSettingsOutputBudgetDescription.Text",
            "AgentSandboxSettingsOutputBudget.AutomationProperties.Name",
            "AgentSandboxSettingsOutputBudget.AccessKey",
            "AgentSandboxSettingsDefaultsNote.Text",
        })
            Assert.Contains($"<data name=\"{key}\"", strings, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsPageHandlerNeverReadsThePossiblyStaleOtherBox()
    {
        var handler = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs");

        Assert.Contains("args.NewValue", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("SandboxCpuBox.Value", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("SandboxMemoryBox.Value", handler, StringComparison.Ordinal);
        Assert.Contains("SetAgentSandboxOutputBudgetAsync(args.NewValue", handler, StringComparison.Ordinal);
    }

    private static async Task<(SettingsViewModel Model, RecordingSettingsStore Store)> LoadedAsync(AgentSandboxSettings? sandbox)
    {
        var store = new RecordingSettingsStore(new(new(Appearance.Dark, null, sandbox)));
        var model = new SettingsViewModel(store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        return (model, store);
    }
}
