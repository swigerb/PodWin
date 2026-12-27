using System.Collections.Specialized;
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
        Assert.Equal(
            "Scroll to the end of this text to turn on Allow these destinations. With the keyboard, press Tab to reach the text, then End. Cancel is always available.",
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
        Assert.Equal(SandboxDestinationSelection.Custom, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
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
    public async Task DenyAllFromAPresetNeedsNoDialogAndKeepsNothingBecauseNobodyTypedThoseHosts()
    {
        var flow = await Flow.Create(Registries.Hosts.ToArray(), RegistriesChoice);

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Empty(flow.Confirmation.Calls);
        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Empty(saved.NetworkPolicy.AllowedHosts);
        Assert.Null(saved.DestinationPreset);
        Assert.Empty(saved.CustomHosts.AllowedHosts);
        Assert.Equal([SandboxDestinationPresets.DenyAllName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.False(flow.Row(SandboxDestinationText.CustomKey).HasAction);
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetDenyAllDone"), flow.Vm.Status);
    }

    [Fact]
    public async Task DenyAllNeedsNoDialogAndKeepsTheTypedListSavedButNotInForce()
    {
        var flow = await Flow.Create(["example.com", "*.example.net"]);
        Assert.Equal(["example.com", "*.example.net"], flow.Vm.Items.Select(item => item.Entry).ToArray());

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Empty(flow.Confirmation.Calls);
        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Empty(saved.NetworkPolicy.AllowedHosts);
        Assert.Null(saved.DestinationPreset);
        Assert.Equal(["example.com", "*.example.net"], saved.CustomHosts.AllowedHosts.ToArray());
        Assert.Empty(saved.InForce.AllowedHosts);
        Assert.Equal([SandboxDestinationPresets.DenyAllName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Empty(flow.Vm.Items);
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetDenyAllDone"), flow.Vm.Status);

        var custom = flow.Row(SandboxDestinationText.CustomKey);
        Assert.True(custom.HasAction);
        Assert.Equal("Review and allow", custom.ActionText);
        Assert.Equal("Review and allow Custom Approved Hosts", custom.ActionName);
        Assert.Equal("Hosts that you add one by one, below. Your saved list (2) is not allowed now.", custom.Description);
    }

    [Fact]
    public async Task ChoosingCustomApprovedHostsAgainShowsTheKeptListAndAsksOnceBeforeItComesBack()
    {
        var flow = await Flow.Create(["example.com", "*.example.net"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Store.Saves.Clear();

        await flow.Choose(SandboxDestinationText.CustomKey);

        var content = Assert.Single(flow.Confirmation.Calls);
        Assert.Equal("Allow agent sandboxes to reach your saved destinations?", content.Title);
        Assert.Equal("Destinations to allow (2)", content.HostList!.Heading);
        Assert.Equal(["example.com", "*.example.net"], content.HostList.Hosts.Select(host => host.Host).ToArray());
        Assert.All(content.HostList.Hosts, host => Assert.Equal(ConsentHostMark.None, host.Mark));
        Assert.True(content.RequiresReadingToEnd);
        Assert.Equal("Allow these destinations", content.PrimaryButton);
        Assert.Equal(
            ["Preset", "Protocol and port", "Applies to"], content.Fields.Select(field => field.Label).ToArray());
        Assert.Equal("Custom Approved Hosts", content.Fields[0].Value);
        Assert.Contains("Anything a sandbox can read could be sent to them.", content.Explanation, StringComparison.Ordinal);
        Assert.Contains("Entries that start with *. allow every subdomain", content.Explanation, StringComparison.Ordinal);
        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Equal(["example.com", "*.example.net"], saved.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(SandboxDestinationSelection.Custom, saved.DestinationPreset);
        Assert.Empty(saved.CustomHosts.AllowedHosts);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Equal(["example.com", "*.example.net"], flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.False(flow.Row(SandboxDestinationText.CustomKey).HasAction);
        Assert.Equal("Custom Approved Hosts is allowed for new agent sandboxes. Running sandboxes keep their destinations until they stop.",
            flow.Vm.Status);
    }

    [Fact]
    public async Task ACustomListWithoutAWildcardDoesNotTalkAboutWildcards()
    {
        var flow = await Flow.Create(["example.com"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        await flow.Choose(SandboxDestinationText.CustomKey);

        Assert.DoesNotContain("*.", Assert.Single(flow.Confirmation.Calls).Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelingTheReviewOfTheKeptListKeepsDenyAllAndTheList()
    {
        var flow = await Flow.Create(["example.com", "*.example.net"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Store.Saves.Clear();
        flow.Confirmation.Result = false;

        await flow.Choose(SandboxDestinationText.CustomKey);

        Assert.Single(flow.Confirmation.Calls);
        Assert.Empty(flow.Store.Saves);
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts);
        Assert.Equal(["example.com", "*.example.net"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Equal([SandboxDestinationPresets.DenyAllName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.True(flow.Row(SandboxDestinationText.CustomKey).HasAction);
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetCanceled"), flow.Vm.Status);
        Assert.False(flow.Vm.IsBusy);
    }

    [Fact]
    public async Task AFailedSaveOfTheKeptListReviewKeepsDenyAllAndTheListAsTheyWere()
    {
        var flow = await Flow.Create(["example.com", "*.example.net"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Store.Saves.Clear();
        flow.Store.SaveError = new IOException("disk");

        await flow.Choose(SandboxDestinationText.CustomKey);

        Assert.Empty(flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts);
        Assert.Equal(["example.com", "*.example.net"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Equal(flow.Settings.Notice, flow.Vm.Status);
        Assert.True(flow.Row(SandboxDestinationText.CustomKey).HasAction);
        Assert.False(flow.Vm.IsBusy);
    }

    [Fact]
    public async Task AFailedSaveOfDenyAllKeepsTheTypedListInForce()
    {
        var flow = await Flow.Create(["example.com"]);
        flow.Store.SaveError = new IOException("disk");

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Equal(["example.com"], flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts);
        Assert.Equal(["example.com"], flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Equal(flow.Settings.Notice, flow.Vm.Status);
    }

    [Fact]
    public async Task AChangeWhileTheKeptListIsReviewedSavesNothingMoreAndSaysSo()
    {
        var flow = await Flow.Create(["example.com"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Store.Saves.Clear();
        flow.Confirmation.OnConfirm = async () => Assert.True(await flow.Settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy(["other.example"]), CancellationToken.None));

        await flow.Choose(SandboxDestinationText.CustomKey);

        Assert.Single(flow.Store.Saves);
        Assert.Equal(["other.example"], flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
        Assert.Equal(["example.com"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Equal(LocalizationTests.English.GetString("SandboxPresetChangedMeanwhile"), flow.Vm.Status);
    }

    [Fact]
    public async Task APresetReplacesATypedListThatIsInForceAndTheListIsKeptNotThrownAway()
    {
        var flow = await Flow.Create(["example.com", "*.example.net"]);

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        var saved = Assert.Single(flow.Store.Saves).AgentSandboxes!;
        Assert.Equal(Registries.Hosts.ToArray(), saved.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(RegistriesChoice, saved.DestinationPreset);
        Assert.Equal(["example.com", "*.example.net"], saved.CustomHosts.AllowedHosts.ToArray());
        var custom = flow.Row(SandboxDestinationText.CustomKey);
        Assert.True(custom.HasAction);
        Assert.Contains("Your saved list (2)", custom.Description, StringComparison.Ordinal);

        flow.Confirmation.Calls.Clear();
        await flow.Choose(SandboxDestinationText.CustomKey);

        var review = Assert.Single(flow.Confirmation.Calls);
        Assert.Equal(["Preset", "Replaces", "Protocol and port", "Applies to"],
            review.Fields.Select(field => field.Label).ToArray());
        Assert.Equal("Your current destinations (7)", review.Fields[1].Value);
        Assert.Equal(["example.com", "*.example.net"], flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts);
    }

    [Fact]
    public async Task LeavingCustomAgainKeepsTheOlderKeptListToo()
    {
        var flow = await Flow.Create(["first.example"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        Assert.Equal(["first.example"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());

        // A new typed list starts while the older one is saved, and neither is lost when the person leaves Custom again.
        flow.Vm.Input = "second.example";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Equal(["second.example"], flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
        Assert.Equal(["first.example"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.False(flow.Row(SandboxDestinationText.CustomKey).HasAction);

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Empty(flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts);
        Assert.Equal(["second.example", "first.example"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Contains("Your saved list (2)", flow.Row(SandboxDestinationText.CustomKey).Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddingAHostNeverBringsTheKeptListIntoForce()
    {
        var flow = await Flow.Create(["first.example", "second.example"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        flow.Vm.Input = "third.example";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Equal(["third.example"], flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
        Assert.Equal(["third.example"], flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Equal(["first.example", "second.example"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
    }

    [Fact]
    public async Task AllowedAndKeptHostsShareTheLimitOfSixtyFourSoTheKeptListAlwaysFitsBack()
    {
        var kept = Enumerable.Range(0, 60).Select(index => $"kept{index}.example").ToArray();
        var flow = await Flow.Create(kept);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Store.Saves.Clear();
        flow.Confirmation.Calls.Clear();
        for (var index = 0; index < 5; index++)
        {
            flow.Vm.Input = $"typed{index}.example";
            await flow.Vm.AddAsync(CancellationToken.None);
            if (index < 4) Assert.Empty(flow.Vm.InputError);
        }

        Assert.Equal(fullSavedWhileCustomIsInForce, flow.Vm.InputError);
        Assert.Equal(4, flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.Length);
        Assert.Equal(60, flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.Length);
        Assert.Equal(4, flow.Store.Saves.Count);
        Assert.Equal(4, flow.Confirmation.Calls.Count);
    }

    private const string fullSavedWhileCustomIsInForce =
        "Your allowed and saved destinations together are at the limit of 64. Choose Deny all, then review your saved list, and remove what you don't need.";

    private const string fullSavedWhileAnotherChoiceIsInForce =
        "Your allowed and saved destinations together are at the limit of 64. Review and allow your saved list, then remove what you don't need.";

    private static string[] Many(string prefix, int count) =>
        [.. Enumerable.Range(0, count).Select(index => $"{prefix}{index}.example")];

    // The text of a full list names a way out that the page has in that state. The Custom row offers to review the saved list
    // only while Custom Approved Hosts is not in force, so while it is, the text names Deny all first.
    [Theory]
    [InlineData("Custom", false)]
    [InlineData("DenyAll", true)]
    [InlineData("Preset", true)]
    [InlineData("PresetChanged", true)]
    public async Task TheTextOfAFullListNamesAWayThatTheCustomRowOffersInThatState(string state, bool customRowReviews)
    {
        var old = Registries.Hosts.Where(host => host != "static.crates.io").Append("old.example.com").ToArray();
        var flow = state switch
        {
            "Custom" => await Flow.Create(Many("typed", 4), SandboxDestinationSelection.Custom, Many("kept", 60)),
            "DenyAll" => await Flow.Create(null, null, Many("kept", 64)),
            "Preset" => await Flow.Create(Registries.Hosts.ToArray(), RegistriesChoice, Many("kept", 60)),
            _ => await Flow.Create(old, RegistriesChoice, Many("kept", 60))
        };
        Assert.Equal(customRowReviews, flow.Row(SandboxDestinationText.CustomKey).HasAction);
        if (!customRowReviews)
            Assert.True(flow.Row(SandboxDestinationPresets.DenyAllName).HasAction);

        flow.Vm.Input = "new.example";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Equal(
            customRowReviews ? fullSavedWhileAnotherChoiceIsInForce : fullSavedWhileCustomIsInForce, flow.Vm.InputError);
        Assert.Empty(flow.Confirmation.Calls);
        Assert.Empty(flow.Store.Saves);
    }

    [Fact]
    public async Task TheWayThatTheTextOfAFullListNamesWhileCustomIsInForceReallyWorks()
    {
        var flow = await Flow.Create(Many("typed", 4), SandboxDestinationSelection.Custom, Many("kept", 60));
        flow.Vm.Input = "new.example";
        await flow.Vm.AddAsync(CancellationToken.None);
        Assert.Equal(fullSavedWhileCustomIsInForce, flow.Vm.InputError);

        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        Assert.True(flow.Row(SandboxDestinationText.CustomKey).HasAction);
        await flow.Choose(SandboxDestinationText.CustomKey);
        Assert.Equal(64, flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.Length);
        Assert.True(flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.IsEmpty);

        await flow.Vm.RemoveAsync("typed0.example", CancellationToken.None);
        flow.Vm.Input = "new.example";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Empty(flow.Vm.InputError);
        Assert.Contains(flow.Vm.Items, item => item.Entry == "new.example");
        Assert.Equal(64, flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.Length);
    }

    [Fact]
    public async Task ARowOfTheCurrentCustomListHasNoReviewButtonAndTheKeptListIsNotAnnouncedThere()
    {
        var flow = await Flow.Create(["first.example"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Vm.Input = "second.example";
        await flow.Vm.AddAsync(CancellationToken.None);

        var custom = flow.Row(SandboxDestinationText.CustomKey);

        Assert.True(custom.IsCurrent);
        Assert.False(custom.HasAction);
        Assert.Equal("Hosts that you add one by one, below.", custom.Description);
    }

    [Fact]
    public async Task DenyAllFromAPresetLeavesTheOlderKeptListAsItWas()
    {
        var flow = await Flow.Create(["first.example"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Equal(["first.example"], flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts.ToArray());
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts);
    }

    [Fact]
    public async Task AWildcardEntryInAKeptListIsShownLikeAnyOtherEntryAndTheNoteExplainsWildcards()
    {
        var flow = await Flow.Create(["*.example.net"]);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        await flow.Choose(SandboxDestinationText.CustomKey);

        var content = Assert.Single(flow.Confirmation.Calls);
        Assert.Equal("*.example.net", Assert.Single(content.HostList!.Hosts).Host);
        Assert.EndsWith(
            "Entries that start with *. allow every subdomain of that domain, including names created later by whoever controls it. Allow them only if you trust everyone who can publish under those domains.",
            content.Explanation, StringComparison.Ordinal);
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
        // Reviewing and canceling keeps the saved list. Only allowing the new list replaces it, and the notice says so.
        Assert.Equal(
            "This version of PodWin lists 7 destinations. Your saved list (7) stays in force until you allow the new list.",
            flow.Vm.PresetUpdateMessage);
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

        Assert.Equal(SandboxDestinationSelection.Custom, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.True(flow.Row(SandboxDestinationPresets.PackageRegistriesName).HasAction);
        Assert.Equal("Current", flow.Row(SandboxDestinationText.CustomKey).StateText);

        await flow.Vm.ChoosePresetAsync(Registries, CancellationToken.None);
        Assert.Equal(RegistriesChoice, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal(
            [SandboxDestinationPresets.PackageRegistriesName],
            flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));

        await flow.Vm.RemoveAsync("pypi.org", CancellationToken.None);

        Assert.Equal(SandboxDestinationSelection.Custom, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.DoesNotContain("pypi.org", flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task ASavedChoiceThatPodWinDoesNotKnowIsDenyAllAndItsHostsAreKeptNotInForce()
    {
        var flow = await Flow.Create(["pypi.org"], new SandboxDestinationSelection("FuturePreset", 3));

        Assert.False(flow.Vm.HasPresetUpdate);
        Assert.Equal([SandboxDestinationPresets.DenyAllName], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Empty(flow.Vm.Items);
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts);
        Assert.True(flow.Row(SandboxDestinationText.CustomKey).HasAction);
        Assert.Contains("Your saved list (1)", flow.Row(SandboxDestinationText.CustomKey).Description, StringComparison.Ordinal);

        await flow.Choose(SandboxDestinationText.CustomKey);

        Assert.Equal("pypi.org", Assert.Single(Assert.Single(flow.Confirmation.Calls).HostList!.Hosts).Host);
        Assert.Equal(["pypi.org"], flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
        Assert.Equal(SandboxDestinationSelection.Custom, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
    }

    [Fact]
    public async Task ASavedPresetThatThisVersionDoesNotListKeepsItsHostsInForceAndReadsAsCustom()
    {
        var hidden = SandboxDestinationPresets.GitHubDocs;
        var flow = await Flow.Create(hidden.Hosts.ToArray(), new SandboxDestinationSelection(hidden.Name, hidden.Version));

        Assert.False(flow.Vm.HasPresetUpdate);
        Assert.Equal([SandboxDestinationText.CustomKey], flow.Vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key));
        Assert.Equal(hidden.Hosts.ToArray(), flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Equal(hidden.Hosts.ToArray(), flow.Settings.CurrentAgentSandboxes.InForce.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task AFailedSaveIsReportedAndTheListStaysAsItWas()
    {
        var flow = await Flow.Create(["example.com"]);
        flow.Store.SaveError = new IOException("disk");

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Equal(["example.com"], flow.Settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(SandboxDestinationSelection.Custom, flow.Settings.CurrentAgentSandboxes.DestinationPreset);
        Assert.Empty(flow.Settings.CurrentAgentSandboxes.CustomHosts.AllowedHosts);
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
    [InlineData(0, 100, 100.4, true)]
    [InlineData(0, 100, 101, true)]
    [InlineData(0, 100, 101.01, false)]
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

    [Theory]
    [InlineData(true, true, ConsentReadGateMode.Measured)]
    [InlineData(true, false, ConsentReadGateMode.Closed)]
    [InlineData(false, true, ConsentReadGateMode.NotRequired)]
    [InlineData(false, false, ConsentReadGateMode.NotRequired)]
    public void ATextThatAsksToBeReadIsNeverLeftWithoutAGateBecauseItsEndCannotBeMeasured(
        bool asksToBeRead, bool endCanBeMeasured, ConsentReadGateMode expected)
    {
        var content = new ConsentContent("Title", [], "Explanation", "Primary", "Cancel",
            ReadToEndHint: asksToBeRead ? "Scroll to the end." : "");

        Assert.Equal(expected, ConsentReadGating.Decide(content, endCanBeMeasured));
    }

    [Fact]
    public async Task PresetRowsAreOneObjectEachForAsLongAsTheListIsShownAndSayWhatChangedWhereTheyStand()
    {
        var flow = await Flow.Create();
        var before = flow.Vm.Presets.ToArray();
        var registries = flow.Row(SandboxDestinationPresets.PackageRegistriesName);
        var denyAll = flow.Row(SandboxDestinationPresets.DenyAllName);
        var told = new List<string?>();
        registries.PropertyChanged += (_, args) => told.Add(args.PropertyName);
        Assert.True(denyAll.IsCurrent);
        Assert.True(registries.HasAction);

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.All(before.Zip(flow.Vm.Presets), pair => Assert.Same(pair.First, pair.Second));
        Assert.Equal(before.Length, flow.Vm.Presets.Count);
        Assert.True(registries.IsCurrent);
        Assert.Equal("Current", registries.StateText);
        Assert.True(registries.HasState);
        Assert.False(registries.HasAction);
        Assert.False(denyAll.IsCurrent);
        Assert.True(denyAll.HasAction);
        Assert.False(denyAll.HasState);
        Assert.Equal("", denyAll.StateText);
        foreach (var property in new[] { "IsCurrent", "StateText", "HasState", "HasAction", "Description" })
            Assert.Contains(property, told);
        Assert.True(denyAll.ChooseCommand.CanExecute(null));
        Assert.False(registries.ChooseCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheCustomRowGainsItsReviewActionAndTheKeptCountInPlaceWhenATypedListIsKept()
    {
        var flow = await Flow.Create(["example.com", "*.example.net"]);
        var custom = flow.Row(SandboxDestinationText.CustomKey);
        Assert.False(custom.HasAction);

        await flow.Choose(SandboxDestinationPresets.DenyAllName);

        Assert.Same(custom, flow.Row(SandboxDestinationText.CustomKey));
        Assert.True(custom.HasAction);
        Assert.False(custom.IsCurrent);
        Assert.Contains("Your saved list (2)", custom.Description, StringComparison.Ordinal);
        Assert.True(custom.ChooseCommand.CanExecute(null));

        await flow.Choose(SandboxDestinationText.CustomKey);

        Assert.Same(custom, flow.Row(SandboxDestinationText.CustomKey));
        Assert.True(custom.IsCurrent);
        Assert.False(custom.HasAction);
        Assert.DoesNotContain("Your saved list", custom.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChoiceTellsThePageHowItEndedWhateverTheAnswerWasAndOnlyASavedOneIsCommitted()
    {
        var flow = await Flow.Create();
        var seen = new List<SandboxDestinationChange>();
        flow.Vm.ChangeEnded += (_, change) => seen.Add(change);

        flow.Confirmation.Result = false;
        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);
        flow.Confirmation.Result = true;
        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);
        await flow.Choose(SandboxDestinationPresets.DenyAllName);
        flow.Store.SaveError = new IOException("disk");
        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Equal(
            [
                new SandboxDestinationChange(SandboxDestinationChangeKind.PresetChosen,
                    SandboxDestinationPresets.PackageRegistriesName, false),
                new SandboxDestinationChange(SandboxDestinationChangeKind.PresetChosen,
                    SandboxDestinationPresets.PackageRegistriesName, true),
                new SandboxDestinationChange(SandboxDestinationChangeKind.PresetChosen,
                    SandboxDestinationPresets.DenyAllName, true),
                new SandboxDestinationChange(SandboxDestinationChangeKind.PresetChosen,
                    SandboxDestinationPresets.PackageRegistriesName, false)
            ],
            seen);
    }

    [Fact]
    public async Task TheReviewOfTheKeptListAndTheReviewOfAChangedListTellThePageToo()
    {
        var kept = await Flow.Create(["example.com"], SandboxDestinationSelection.Custom);
        await kept.Choose(SandboxDestinationPresets.DenyAllName);
        var seen = new List<SandboxDestinationChange>();
        kept.Vm.ChangeEnded += (_, change) => seen.Add(change);
        kept.Confirmation.Result = false;
        await kept.Choose(SandboxDestinationText.CustomKey);
        kept.Confirmation.Result = true;
        await kept.Choose(SandboxDestinationText.CustomKey);

        Assert.Equal(
            [
                new SandboxDestinationChange(SandboxDestinationChangeKind.PresetChosen, SandboxDestinationText.CustomKey, false),
                new SandboxDestinationChange(SandboxDestinationChangeKind.PresetChosen, SandboxDestinationText.CustomKey, true)
            ],
            seen);

        var old = Registries.Hosts.Where(host => host != "static.crates.io").Append("old.example.com").ToArray();
        var changed = await Flow.Create(old, RegistriesChoice);
        var reviewed = new List<SandboxDestinationChange>();
        changed.Vm.ChangeEnded += (_, change) => reviewed.Add(change);
        await changed.Vm.ReviewUpdateCommand.ExecuteAsync(null);

        Assert.Equal(
            [new SandboxDestinationChange(SandboxDestinationChangeKind.UpdateReviewed, Registries.Name, true)], reviewed);
    }

    [Fact]
    public async Task AnAddThatAskedAQuestionTellsThePageHowItEndedAndOnlyASavedHostIsCommitted()
    {
        var flow = await Flow.Create(["pypi.org"]);
        var seen = new List<(SandboxDestinationChange Change, bool Busy)>();
        flow.Vm.ChangeEnded += (_, change) => seen.Add((change, flow.Vm.IsBusy));

        // No question is asked for an input that is not valid or that is allowed already, and for an add that cannot ask, so
        // the keyboard focus was never taken.
        flow.Vm.Input = "pypi.org";
        await flow.Vm.AddAsync(CancellationToken.None);
        flow.Vm.Input = "https://example.com";
        await flow.Vm.AddAsync(CancellationToken.None);
        flow.Vm.AttachConfirmation(null);
        flow.Vm.Input = "example.com";
        await flow.Vm.AddAsync(CancellationToken.None);
        flow.Vm.AttachConfirmation(flow.Confirmation);
        Assert.Empty(seen);

        flow.Confirmation.Result = false;
        await flow.Vm.AddAsync(CancellationToken.None);
        flow.Confirmation.Result = true;
        flow.Store.SaveError = new IOException("disk");
        await flow.Vm.AddAsync(CancellationToken.None);
        flow.Store.SaveError = null;
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Equal(
            [
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostAdded, "example.com", false),
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostAdded, "example.com", false),
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostAdded, "example.com", true)
            ],
            seen.Select(end => end.Change));
        Assert.All(seen, end => Assert.False(end.Busy));
        Assert.Contains(flow.Vm.Items, item => item.Entry == "example.com");
    }

    [Fact]
    public async Task AHostThatIsAllowedWhileTheQuestionIsOpenTellsThePageThatNothingWasAdded()
    {
        var flow = await Flow.Create(["pypi.org"]);
        var seen = new List<SandboxDestinationChange>();
        flow.Vm.ChangeEnded += (_, change) => seen.Add(change);
        flow.Confirmation.OnConfirm = async () => Assert.True(await flow.Settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy(["pypi.org", "example.com"]), CancellationToken.None));

        flow.Vm.Input = "example.com";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Equal([new SandboxDestinationChange(SandboxDestinationChangeKind.HostAdded, "example.com", false)], seen);
    }

    [Fact]
    public async Task ARemovalTellsThePageWhichRemoveButtonTakesTheFocusAndThatNothingIsBusyThen()
    {
        var flow = await Flow.Create(["first.example", "second.example", "third.example"]);
        var seen = new List<(SandboxDestinationChange Change, bool Busy)>();
        flow.Vm.ChangeEnded += (_, change) => seen.Add((change, flow.Vm.IsBusy));

        await flow.Vm.RemoveAsync("second.example", CancellationToken.None);
        await flow.Vm.RemoveAsync("third.example", CancellationToken.None);
        flow.Store.SaveError = new IOException("disk");
        await flow.Vm.RemoveAsync("first.example", CancellationToken.None);
        flow.Store.SaveError = null;
        await flow.Vm.RemoveAsync("first.example", CancellationToken.None);

        Assert.Equal(
            [
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostRemoved, "second.example", true, "third.example"),
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostRemoved, "third.example", true, "first.example"),
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostRemoved, "first.example", false, "first.example"),
                new SandboxDestinationChange(SandboxDestinationChangeKind.HostRemoved, "first.example", true, null)
            ],
            seen.Select(end => end.Change));
        Assert.All(seen, end => Assert.False(end.Busy));
        Assert.Empty(flow.Vm.Items);
    }

    [Fact]
    public async Task ABusyRemovalAndABusyChoiceAreNotAnEnd()
    {
        var flow = await Flow.Create(["pypi.org", "example.com"]);
        var seen = new List<SandboxDestinationChange>();
        flow.Vm.ChangeEnded += (_, change) => seen.Add(change);

        var first = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        flow.Confirmation.OnConfirmAsync = () => first.Task;
        var open = flow.Choose(SandboxDestinationPresets.PackageRegistriesName);
        while (!flow.Vm.IsBusy) await Task.Yield();
        await flow.Vm.ChoosePresetAsync(Registries, CancellationToken.None);
        await flow.Vm.RemoveAsync("example.com", CancellationToken.None);
        Assert.Empty(seen);
        first.SetResult(false);
        await open;

        Assert.Single(seen);
        Assert.Equal(["pypi.org", "example.com"], flow.Vm.Items.Select(item => item.Entry).ToArray());
    }

    // After a removal the Remove button of the host that took its place has the focus, else that of the host before it.
    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "c")]
    [InlineData("c", "b")]
    [InlineData("z", null)]
    public void TheHostThatTakesTheFocusAfterARemovalIsTheNextOneElseThePreviousOne(string removed, string? expected) =>
        Assert.Equal(expected, SandboxDestinationsViewModel.HostToFocusAfterRemoving(["a", "b", "c"], removed));

    [Fact]
    public void NoHostTakesTheFocusAfterTheOnlyHostWasRemovedSoItGoesToTheBox()
    {
        Assert.Null(SandboxDestinationsViewModel.HostToFocusAfterRemoving(["a"], "a"));
        Assert.Null(SandboxDestinationsViewModel.HostToFocusAfterRemoving([], "a"));
    }

    // A row that was replaced would take its Remove button with it, and WinUI leaves the focus nowhere when the button that has
    // it is destroyed. The list changes where it stands: only what was added or removed shows up as a change of the collection.
    [Fact]
    public async Task HostRowsKeepTheirObjectsAndTheListChangesWhereItStandsWhenAHostIsAddedOrRemoved()
    {
        var flow = await Flow.Create(["first.example", "second.example", "third.example"]);
        var before = flow.Vm.Items.ToArray();
        var actions = new List<NotifyCollectionChangedAction>();
        flow.Vm.Items.CollectionChanged += (_, args) => actions.Add(args.Action);

        flow.Vm.Input = "fourth.example";
        await flow.Vm.AddAsync(CancellationToken.None);

        Assert.Equal([NotifyCollectionChangedAction.Add], actions);
        Assert.All(before.Zip(flow.Vm.Items), pair => Assert.Same(pair.First, pair.Second));
        var fourth = flow.Vm.Items[3];
        Assert.Equal("fourth.example", fourth.Entry);

        actions.Clear();
        await flow.Vm.RemoveAsync("second.example", CancellationToken.None);

        Assert.Equal([NotifyCollectionChangedAction.Remove], actions);
        Assert.Equal(["first.example", "third.example", "fourth.example"], flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Same(before[0], flow.Vm.Items[0]);
        Assert.Same(before[2], flow.Vm.Items[1]);
        Assert.Same(fourth, flow.Vm.Items[2]);
        Assert.All(flow.Vm.Items, item => Assert.True(item.RemoveCommand.CanExecute(null)));
    }

    [Fact]
    public async Task ARowThatStaysWhenAPresetIsChosenKeepsItsObjectAndEveryRowIsAtItsPlace()
    {
        var flow = await Flow.Create(["files.pythonhosted.org", "registry.npmjs.org", "example.com"]);
        var files = flow.Vm.Items[0];
        var npm = flow.Vm.Items[1];

        await flow.Choose(SandboxDestinationPresets.PackageRegistriesName);

        Assert.Equal(Registries.Hosts.ToArray(), flow.Vm.Items.Select(item => item.Entry).ToArray());
        Assert.Same(npm, flow.Vm.Items[0]);
        Assert.Same(files, flow.Vm.Items[2]);
        Assert.DoesNotContain(flow.Vm.Items, item => item.Entry == "example.com");
    }

    [Fact]
    public async Task AFailedRemovalLeavesEveryRowWhereItWas()
    {
        var flow = await Flow.Create(["first.example", "second.example"]);
        var before = flow.Vm.Items.ToArray();
        var actions = new List<NotifyCollectionChangedAction>();
        flow.Vm.Items.CollectionChanged += (_, args) => actions.Add(args.Action);
        flow.Store.SaveError = new IOException("disk");

        await flow.Vm.RemoveAsync("first.example", CancellationToken.None);

        Assert.Empty(actions);
        Assert.Equal(before, flow.Vm.Items.ToArray());
    }

    private sealed class Flow
    {
        public required RecordingSettingsStore Store { get; init; }
        public required SettingsViewModel Settings { get; init; }
        public required SandboxDestinationsViewModel Vm { get; init; }
        public required Confirmation Confirmation { get; init; }

        // Hosts that are passed without a saved choice are hosts that the person typed: Custom Approved Hosts. Kept is the typed
        // list that is saved but not in force.
        public static async Task<Flow> Create(
            string[]? hosts = null, SandboxDestinationSelection? selection = null, string[]? kept = null)
        {
            var typed = selection is null && hosts is { Length: > 0 };
            var sandbox = new AgentSandboxSettings(
                true, new NetworkPolicy(hosts ?? []), new SandboxLimits(), 3, 3072,
                typed ? SandboxDestinationSelection.Custom : selection, kept is null ? null : new NetworkPolicy(kept));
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
