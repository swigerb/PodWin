using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

public sealed class SandboxDestinationPresetFlowTests
{
    private static SandboxDestinationPreset Registries => SandboxDestinationPresets.PackageRegistries;
    private static SandboxDestinationSelection RegistriesChoice => new(Registries.Name, Registries.Version);

    [Fact]
    public async Task DenyAllIsCurrentByDefaultAndOnlyThePresetsThatPeopleSeeAreListed()
    {
        var flow = await Flow.Create();

        Assert.Equal(
            [SandboxDestinationPresets.DenyAllName, SandboxDestinationPresets.PackageRegistriesName,
                SandboxDestinationText.CustomKey],
            flow.Vm.Presets.Select(row => row.Key).ToArray());
        Assert.Equal([SandboxDestinationPresets.DenyAllName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.DoesNotContain(flow.Vm.Presets, row => row.Key == SandboxDestinationPresets.GitHubDocsName);
        Assert.False(flow.Vm.HasPresetUpdate);
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task ChoosingAPresetShowsTheWholeListOnceAndSavesExactlyThatListWithItsNameAndVersion()
    {
        var flow = await Flow.Create();

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        var content = Assert.Single(flow.Confirmation.Calls);
        Assert.Equal(Registries.Hosts.ToArray(), content.HostList!.Hosts.Select(host => host.Host).ToArray());
        Assert.True(content.RequiresReadingToEnd);
        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Equal(Registries.Hosts.ToArray(), saved.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(RegistriesChoice, saved.DestinationPreset);
        Assert.Equal([SandboxDestinationPresets.PackageRegistriesName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Equal(Registries.Hosts.ToArray(), flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Contains("Package Registries Only", flow.Vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDialogListsTheHostsBeforeAnythingElseAndSaysWhatTheyCanDo()
    {
        var flow = await Flow.Create(["example.com"]);

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        var content = Assert.Single(flow.Confirmation.Calls);
        var strings = LocalizationTests.English;
        Assert.Equal("Destinations to allow (7)", content.HostList!.Heading);
        Assert.All(content.HostList.Hosts, host => Assert.Equal(ConsentHostMark.None, host.Mark));
        Assert.Equal(
            [strings.GetString("SandboxPresetFieldPreset"), strings.GetString("SandboxPresetFieldReplaces"),
                strings.GetString("SandboxDestinationFieldProtocol"), strings.GetString("SandboxDestinationFieldAppliesTo")],
            content.Fields.Select(field => field.Label).ToArray());
        Assert.Equal("Your current destinations (1)", content.Fields[1].Value);
        Assert.Contains("Anything a sandbox can read could be sent to them.", content.Explanation, StringComparison.Ordinal);
        Assert.Contains("Agents can't add destinations; only you can.", content.Explanation, StringComparison.Ordinal);
        Assert.Equal("Allow these destinations", content.PrimaryButton);
        Assert.Equal(strings.GetString("AgentSandboxConsentCancel"), content.CloseButton);
        Assert.Equal("Scroll to the end of this text to turn on Allow these destinations. Cancel is always available.",
            content.ReadToEndHint);
        Assert.Equal("You reached the end of the text. Allow these destinations is now available.", content.ReadToEndDone);
    }

    [Fact]
    public async Task CancelingSavesNothingAndSaysSo()
    {
        var flow = await Flow.Create();
        flow.Confirmation.Result = false;

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Single(flow.Confirmation.Calls);
        Assert.Empty(flow.Store.Saves);
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts);
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetCanceled"), flow.Vm.Status);
        Assert.False(flow.Vm.IsBusy);
    }

    [Fact]
    public async Task WithoutAnApprovalDialogNothingIsSaved()
    {
        var flow = await Flow.Create();
        flow.Vm.AttachConfirmation(null);

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Empty(flow.Store.Saves);
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task AChangeWhileTheDialogIsOpenSavesNothingMoreAndSaysSo()
    {
        var flow = await Flow.Create();
        flow.Confirmation.OnConfirm = async () => Assert.True(await flow.Settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy(["example.com"]), CancellationToken.None));

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Equal(["example.com"], flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Null(flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Single(flow.Store.Saves);
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetChangedMeanwhile"), flow.Vm.Status);
        Assert.Equal(["example.com"], flow.Vm.Items.Select(item => item.Entry).ToArray());
    }

    [Fact]
    public async Task ASecondChoiceWhileOneIsOpenIsIgnored()
    {
        var flow = await Flow.Create();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        flow.Confirmation.OnConfirmAsync = () => gate.Task;

        var first = flow.Choose(SandboxDestinationPresets.PackageRegistriesName);
        while (!flow.Vm.IsBusy) await Task.Yield();
        var row = flow.Row(SandboxDestinationPresets.PackageRegistriesName);
        Assert.False(row.ChooseCommand.CanExecute(null));
        await flow.Vm.ChoosePresetAsync(Registries, CancellationToken.None);
        gate.SetResult(true);
        await first;

        Assert.Single(flow.Confirmation.Calls);
        Assert.Single(flow.Store.Saves);
    }

    [Fact]
    public async Task DenyAllNeedsNoDialogAndRemovesTheHostsAndTheChoice()
    {
        var flow = await Flow.Create(Registries.Hosts.ToArray(), RegistriesChoice);

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Empty(flow.Confirmation.Calls);
        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Empty(saved.NetworkPolicy.AllowedHosts);
        Assert.Null(saved.DestinationPreset);
        Assert.Equal([SandboxDestinationPresets.DenyAllName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetDenyAllDone"), flow.Vm.Status);
    }

    [Fact]
    public async Task ARowOfTheCurrentChoiceHasNoButtonAndTheStateIsInWords()
    {
        var flow = await Flow.Create(Registries.Hosts.ToArray(), RegistriesChoice);

        var current = flow.Row(SandboxDestinationPresets.PackageRegistriesName);
        var denyAll = flow.Row(SandboxDestinationPresets.DenyAllName);
        var custom = flow.Row(SandboxDestinationText.CustomKey);

        Assert.True(current.IsCurrent);
        Assert.Equal("Current", current.StateText);
        Assert.False(current.HasAction);
        Assert.True(denyAll.HasAction);
        Assert.Equal("Deny all", denyAll.ActionText);
        Assert.Equal("Deny all destinations for new agent sandboxes", denyAll.ActionName);
        Assert.False(custom.HasAction);
        Assert.False(custom.HasState);
        Assert.Equal("Custom Approved Hosts", custom.Name);
        Assert.Equal("7 exact hosts for npm, PyPI, NuGet, and crates.io.", current.Description);
    }

    [Fact]
    public async Task AnUpdatedListKeepsTheSavedHostsInForceAndAsksBeforeTheNewOnesAreUsed()
    {
        var old = Registries.Hosts.Where(host => host != "static.crates.io").Append("old.example.com").ToArray();
        var flow = await Flow.Create(old, RegistriesChoice);

        Assert.True(flow.Vm.HasPresetUpdate);
        Assert.Equal("The list for Package Registries Only changed", flow.Vm.PresetUpdateTitle);
        Assert.Equal("Review new list: Package Registries Only", flow.Vm.PresetUpdateActionName);
        Assert.Equal(old, flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal("Current, new list available", flow.Row(SandboxDestinationPresets.PackageRegistriesName).StateText);
        Assert.True(flow.Vm.ReviewUpdateCommand.CanExecute(null));
        Assert.Empty(flow.Store.Saves);

        flow.Confirmation.Result = false;
        await flow.Vm.ReviewUpdateCommand.ExecuteAsync(null);

        Assert.Equal(old, flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Empty(flow.Store.Saves);
        Assert.True(flow.Vm.HasPresetUpdate);
        var shown = Assert.Single(flow.Confirmation.Calls);
        Assert.Equal("Allow the new Package Registries Only list?", shown.Title);
        Assert.Equal("Allow the new list", shown.PrimaryButton);
        Assert.Equal(
            ["static.crates.io"],
            shown.HostList!.Hosts.Where(host => host.Mark == ConsentHostMark.New).Select(host => host.Host));
        // The mark is part of the accessible name, because the mark's own text is not read a second time.
        Assert.Equal(
            "static.crates.io, New in this list",
            Assert.Single(shown.HostList.Hosts, host => host.Mark == ConsentHostMark.New).AccessibleName);
        Assert.All(shown.HostList.Hosts.Where(host => host.Mark == ConsentHostMark.None),
            host => Assert.Equal("", host.AccessibleName));
        Assert.Equal(Registries.Hosts.ToArray(), shown.HostList.Hosts.Select(host => host.Host).ToArray());
        Assert.Contains(shown.Fields, field => field.Label == "No longer listed" && field.Value == "old.example.com");
        Assert.Contains(shown.Fields, field => field.Label == "Saved list" && field.Value.StartsWith("Your saved destinations (7).", StringComparison.Ordinal));

        flow.Confirmation.Result = true;
        await flow.Vm.ReviewUpdateCommand.ExecuteAsync(null);

        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Equal(Registries.Hosts.ToArray(), saved.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(RegistriesChoice, saved.DestinationPreset);
        Assert.False(flow.Vm.HasPresetUpdate);
        Assert.Equal("Current", flow.Row(SandboxDestinationPresets.PackageRegistriesName).StateText);
    }

    [Fact]
    public async Task AddingOrRemovingOneHostTurnsTheChoiceIntoCustomApprovedHosts()
    {
        var flow = await Flow.Create(Registries.Hosts.ToArray(), RegistriesChoice);

        flow.Vm.Input = "example.com";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Null(flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.True(flow.Row(SandboxDestinationPresets.PackageRegistriesName).HasAction);
        Assert.Equal("Current", flow.Row(SandboxDestinationText.CustomKey).StateText);

        await flow.Vm.ChoosePresetAsync(Registries, CancellationToken.None);
        Assert.Equal(RegistriesChoice, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal(
            [SandboxDestinationPresets.PackageRegistriesName],
            flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));

        await flow.Vm.RemoveAsync("pypi.org", CancellationToken.None);

        Assert.Null(flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.DoesNotContain("pypi.org", flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task ASavedPresetThatThisVersionNoLongerListsStaysInForceAndReadsAsCustom()
    {
        var flow = await Flow.Create(["pypi.org"], new SandboxDestinationSelection("FuturePreset", 3));

        Assert.False(flow.Vm.HasPresetUpdate);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Equal(["pypi.org"], flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task AFailedSaveIsReportedAndTheListStaysAsItWas()
    {
        var flow = await Flow.Create(["example.com"]);
        flow.Store.SaveError = new IOException("disk");

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Equal(["example.com"], flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Null(flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal(flow.Settings.Notice, flow.Vm.Status);
        Assert.False(flow.Vm.IsBusy);
    }

    [Fact]
    public async Task OnlyAPresetThatPeopleSeeCanBeChosen()
    {
        var flow = await Flow.Create();

        await flow.Vm.ChoosePresetAsync(SandboxDestinationPresets.GitHubDocs, CancellationToken.None);
        await flow.Vm.ChoosePresetAsync(new SandboxDestinationPreset("Evil", 1, ["evil.example"]), CancellationToken.None);

        Assert.Empty(flow.Confirmation.Calls);
        Assert.Empty(flow.Store.Saves);
    }

    [Theory]
    [InlineData(0, 100, 100, true)]
    [InlineData(0, 100, 101, true)]
    [InlineData(0, 100, 102, false)]
    [InlineData(1, 100, 101, true)]
    [InlineData(50, 100, 200, false)]
    [InlineData(100, 100, 200, true)]
    [InlineData(99.5, 100, 200, true)]
    [InlineData(98, 100, 200, false)]
    [InlineData(0, 0, 100, false)]
    [InlineData(0, 100, 0, false)]
    [InlineData(double.NaN, 100, 200, false)]
    public void TheGateOpensOnlyWhenTheEndIsInViewOrTheTextFits(
        double offset, double viewport, double extent, bool expected)
    {
        var gate = new ConsentReadGate();

        Assert.Equal(expected, gate.Update(offset, viewport, extent));
        Assert.Equal(expected, gate.IsOpen);
    }

    [Fact]
    public void TheGateStaysOpenAfterTheEndWasSeenAndNeverWaitsForALayoutThatIsNotThereYet()
    {
        var gate = new ConsentReadGate();

        Assert.False(gate.Update(0, 0, 0));
        Assert.False(gate.Update(0, 100, 400));
        Assert.False(gate.Update(150, 100, 400));
        Assert.True(gate.Update(300, 100, 400));
        Assert.True(gate.Update(0, 100, 400));
        Assert.True(gate.Update(0, 0, 0));
        Assert.True(gate.IsOpen);
    }

    private sealed class Flow
    {
        public required RecordingSettingsStore Store { get; init; }
        public required SettingsViewModel Settings { get; init; }
        public required SandboxDestinationsViewModel Vm { get; init; }
        public required Confirmation Confirmation { get; init; }

        public static async Task<Flow> Create(string[]? hosts = null, SandboxDestinationSelection? selection = null)
        {
            var sandbox = new AgentSandboxSettings(
                true, new NetworkPolicy(hosts ?? []), new SandboxLimits(), 3, 3072, selection);
            var store = new RecordingSettingsStore(new(new AppSettings(Appearance.Light, null, sandbox)));
            var strings = LocalizationTests.English;
            var settings = new SettingsViewModel(store, strings);
            await settings.LoadAsync(CancellationToken.None);
            var confirmation = new Confirmation();
            var vm = new SandboxDestinationsViewModel(settings, strings);
            vm.AttachConfirmation(confirmation);
            vm.Refresh();
            return new Flow { Store = store, Settings = settings, Vm = vm, Confirmation = confirmation };
        }

        public SandboxDestinationPresetRowViewModel Row(string key) => Vm.Presets.Single(row => row.Key == key);

        public Task Choose(string key) => Row(key).ChooseCommand.ExecuteAsync(null);
    }

    private sealed class Confirmation : IDestinationConfirmation
    {
        public bool Result { get; set; } = true;
        public List<ConsentContent> Calls { get; } = [];
        public Func<Task>? OnConfirm { get; set; }
        public Func<Task<bool>>? OnConfirmAsync { get; set; }

        public async Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token)
        {
            Calls.Add(content);
            if (OnConfirmAsync is not null) return await OnConfirmAsync();
            if (OnConfirm is not null) await OnConfirm();
            return Result;
        }
    }
}
