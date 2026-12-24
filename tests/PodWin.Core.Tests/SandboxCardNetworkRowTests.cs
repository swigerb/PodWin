using System.Globalization;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

public sealed class SandboxCardNetworkRowTests
{
    private static IUiStrings English => LocalizationTests.English;
    private const string dot = " \u00B7 ";

    private static SandboxConfig Config(params string[] hosts) =>
        new("alpine:3.20", new NetworkPolicy(hosts), new SandboxLimits());

    private static SandboxNetworkStatus Status(
        SandboxNetworkState state, long notAllowed = 0, long notHttps = 0, long nonPublic = 0, long overLimit = 0,
        long connectFailed = 0) =>
        new(state, [], null, new SandboxNetworkCounts(100, notAllowed, notHttps, nonPublic, overLimit, connectFailed),
            SandboxEgressFailure.None, false);

    [Fact]
    public void AnUnknownConfigurationSaysSoAndAnEmptyListSaysOff()
    {
        Assert.Equal("Network: unknown", AgentSandboxItemViewModel.FormatNetwork(English, null, null));
        Assert.Equal("Network: unknown",
            AgentSandboxItemViewModel.FormatNetwork(English, null, Status(SandboxNetworkState.Active, 3)));
        Assert.Equal("Network: off", AgentSandboxItemViewModel.FormatNetwork(English, Config(), null));
        Assert.Equal("Network: off",
            AgentSandboxItemViewModel.FormatNetwork(English, Config(), SandboxNetworkStatus.Disabled(new NetworkPolicy([]))));
    }

    [Fact]
    public void APresetIsNamedWhateverTheOrderOfItsHostsAndAPartOfOnePresetIsNamedWithItsPart()
    {
        var registries = SandboxDestinationPresets.PackageRegistries.Hosts.Reverse().ToArray();
        var active = Status(SandboxNetworkState.Active, notAllowed: 2, notHttps: 1);

        Assert.Equal("Network: Package Registries Only, 7 destinations" + dot + "3 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config(registries), active));
        Assert.Equal("Network: Package Registries Only, 2 of 7 destinations" + dot + "3 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config("pypi.org", "crates.io"), active));
        Assert.Equal("Network: Package Registries Only, 6 of 7 destinations" + dot + "3 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config(registries[1..]), active));
        Assert.Equal("Network: Package Registries Only, 1 of 7 destinations" + dot + "3 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config("pypi.org"), active));
        Assert.Null(SandboxDestinationPresets.Match([]));
        Assert.Null(SandboxDestinationPresets.Match([.. registries, "extra.example.com"]));
    }

    [Fact]
    public void AListWithAHostThatNoListedPresetHasIsCustomAndNoHostIsNoPreset()
    {
        var active = Status(SandboxNetworkState.Active);

        Assert.Equal("Network: Custom Approved Hosts, 2 destinations" + dot + "0 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config("pypi.org", "evil.example.com"), active));
        Assert.Equal("Network: Custom Approved Hosts, 1 destination" + dot + "0 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config("evil.example.com"), active));
        Assert.Equal("Network: Custom Approved Hosts, 1 destination" + dot + "0 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config("*.pythonhosted.org"), active));
        Assert.Equal("Network: Custom Approved Hosts, 8 destinations" + dot + "0 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English,
                Config([.. SandboxDestinationPresets.PackageRegistries.Hosts, "extra.example.com"]), active));
        Assert.Null(SandboxDestinationPresets.Containing([]));
        Assert.Null(SandboxDestinationPresets.Containing(["pypi.org", "evil.example.com"]));
        Assert.Same(SandboxDestinationPresets.PackageRegistries, SandboxDestinationPresets.Containing(["pypi.org"]));
        // GitHub + Docs is not listed while it is hidden, so a part of it is not named for it.
        Assert.Null(SandboxDestinationPresets.Containing(["github.com"]));
    }

    [Fact]
    public void TheRefusedCountIsTheSumOfTheRefusedKindsAndNeverReadsAsZeroWhenItIsUnknown()
    {
        var one = Config("api.example.com");

        Assert.Equal("Network: Custom Approved Hosts, 1 destination" + dot + "0 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, one, Status(SandboxNetworkState.Active)));
        Assert.Equal("Network: Custom Approved Hosts, 1 destination" + dot + "1 connection refused",
            AgentSandboxItemViewModel.FormatNetwork(English, one, Status(SandboxNetworkState.Active, nonPublic: 1)));
        Assert.Equal("Network: Custom Approved Hosts, 1 destination" + dot + "10 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, one,
                Status(SandboxNetworkState.Active, 1, 2, 3, 4, connectFailed: 5)));
        Assert.Equal("Network: Custom Approved Hosts, 1 destination" + dot + "refused connections unknown",
            AgentSandboxItemViewModel.FormatNetwork(English, one, null));
    }

    [Theory]
    [InlineData(SandboxNetworkState.Starting, "Network: Custom Approved Hosts, 1 destination (starting)")]
    [InlineData(SandboxNetworkState.Stopped, "Network: Custom Approved Hosts, 1 destination (stopped)")]
    [InlineData(SandboxNetworkState.Failed, "Network: Custom Approved Hosts, 1 destination (unavailable)")]
    [InlineData(SandboxNetworkState.Active, "Network: Custom Approved Hosts, 1 destination")]
    public void TheStateIsAddedInWordsOnlyWhenTheNetworkIsNotSimplyActive(SandboxNetworkState state, string expected) =>
        Assert.Equal(expected + dot + "0 connections refused",
            AgentSandboxItemViewModel.FormatNetwork(English, Config("api.example.com"), Status(state)));

    [Fact]
    public async Task TheRowShowsOnlyWhereDestinationsAreAvailableAndThenTheCaptionStopsRepeatingTheRequest()
    {
        await using var h = new SandboxUiHarness();
        using var legacy = NewView(h, withDestinations: false);
        using var withDestinations = NewView(h, withDestinations: true);
        var config = Config(SandboxDestinationPresets.PackageRegistries.Hosts.ToArray());
        var status = Status(SandboxNetworkState.Active, notAllowed: 3);

        var before = new AgentSandboxItemViewModel(Instance(), null, config, legacy, null, status);
        var after = new AgentSandboxItemViewModel(Instance(), null, config, withDestinations, null, status);

        Assert.False(before.HasNetworkRow);
        Assert.Equal("", before.NetworkText);
        Assert.False(before.HasDestinations);
        Assert.Contains("requested; enforcement not qualified", before.Caption, StringComparison.Ordinal);
        Assert.Contains("requested; enforcement not qualified", before.CaptionToolTip, StringComparison.Ordinal);

        Assert.True(after.HasNetworkRow);
        Assert.Equal("Network: Package Registries Only, 7 destinations" + dot + "3 connections refused", after.NetworkText);
        Assert.True(after.HasDestinations);
        Assert.Equal(SandboxDestinationPresets.PackageRegistries.Hosts.ToArray(), after.DestinationHosts.ToArray());
        Assert.DoesNotContain("Allowlist", after.Caption, StringComparison.Ordinal);
        Assert.DoesNotContain("enforcement not qualified", after.Caption, StringComparison.Ordinal);
        Assert.Equal("", after.CaptionToolTip);
        Assert.Equal("Show destinations of sandbox " + after.ShortIdText, after.ShowDestinationsName);
        Assert.Equal("Destinations of this sandbox", after.DestinationsTitle);
        Assert.Equal(
            "This list stays fixed while the sandbox runs. Changes in Settings apply to new sandboxes.",
            after.DestinationsNote);
    }

    [Fact]
    public async Task ANetworkWithoutAKnownConfigurationOrWithDenyAllHasNoListToShow()
    {
        await using var h = new SandboxUiHarness();
        using var view = NewView(h, withDestinations: true);

        var unknown = new AgentSandboxItemViewModel(Instance(), null, null, view);
        var off = new AgentSandboxItemViewModel(Instance(), null, Config(), view);

        Assert.Equal("Network: unknown", unknown.NetworkText);
        Assert.False(unknown.HasDestinations);
        Assert.Equal("Network: off", off.NetworkText);
        Assert.False(off.HasDestinations);
    }

    [Fact]
    public async Task TheRowFollowsTheLatestStatusOfTheSameSandbox()
    {
        await using var h = new SandboxUiHarness();
        using var view = NewView(h, withDestinations: true);
        var instance = Instance();
        var config = Config("api.example.com", "cdn.example.com");
        var row = new AgentSandboxItemViewModel(instance, null, config, view, null, Status(SandboxNetworkState.Starting));

        Assert.Equal("Network: Custom Approved Hosts, 2 destinations (starting)" + dot + "0 connections refused", row.NetworkText);

        row.Update(instance, null, config, null, Status(SandboxNetworkState.Active, notAllowed: 4));

        Assert.Equal("Network: Custom Approved Hosts, 2 destinations" + dot + "4 connections refused", row.NetworkText);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public void EveryLanguageKeepsTheVisibleLabelInTheAccessibleNameOfTheNewButtons(string locale)
    {
        var values = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

        (string Label, string Name)[] pairs =
        [
            (values["SandboxPresetActionReview"], string.Format(CultureInfo.InvariantCulture, values["SandboxPresetActionReviewName"], "X")),
            (values["SandboxPresetActionDenyAll"], string.Format(CultureInfo.InvariantCulture, values["SandboxPresetActionDenyAllName"], "X")),
            (values["SandboxPresetUpdateReview.Content"], string.Format(CultureInfo.InvariantCulture, values["SandboxPresetUpdateReviewName"], "X")),
            (values["AgentSandboxNetworkShow.Header"], string.Format(CultureInfo.InvariantCulture, values["AgentSandboxNetworkShowName"], "X")),
        ];
        Assert.All(pairs, pair => Assert.Contains(pair.Label, pair.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    private static SandboxInstance Instance() => new(
        Guid.NewGuid(), "container-1", SandboxState.Running, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30), null);

    private static AgentSandboxesViewModel NewView(SandboxUiHarness h, bool withDestinations) => new(
        h.Manager, h.Consent, h.Controller, h.Dialogs, h.Dispatcher, h.Settings, English,
        PodWinChannelCapabilities.Direct,
        destinations: withDestinations ? new SandboxDestinationsViewModel(h.Settings, English) : null);
}
