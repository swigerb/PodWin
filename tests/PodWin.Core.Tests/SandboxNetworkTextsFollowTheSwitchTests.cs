using System.Collections.Immutable;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

// With destinations available a sandbox can reach what the person allowed, so a text that says that networking is disabled, that
// allowlisting beyond deny-all is unavailable or that a policy is only requested would be false. Every such text exists twice: the
// legacy text for 1.6.0, and a variant that says what PodWin does. A page shows the one that its availability chooses.
public sealed class SandboxNetworkTextsFollowTheSwitchTests
{
    private static IUiStrings English => LocalizationTests.English;

    // The words that are true only while sandboxes have no destinations.
    private static readonly string[] legacyClaims =
    [
        "networking disabled", "beyond deny-all", "requested only", "enforcement not qualified",
        "enforcement is not qualified"
    ];

    // Every English text that makes one of those claims, with the variant that a page shows when destinations are available.
    // No variant means that the text is not shown there at all: the network row of a card replaces it.
    private static readonly Dictionary<string, string?> legacyOnly = new()
    {
        ["AboutNotesAgentBody.Text"] = "AboutNotesAgentBodyDestinations.Text",
        ["AgentSandboxQualifier"] = "AgentSandboxQualifierDestinations",
        ["AgentSandboxesCapability"] = "AgentSandboxesCapabilityDestinations",
        ["AgentSandboxAuthorizeCreateNote"] = "AgentSandboxAuthorizeCreateNoteDestinations",
        ["AgentSandboxSettingsDisclosure.Text"] = "AgentSandboxSettingsDisclosureDestinations.Text",
        ["AgentSandboxCaptionPolicy"] = null,
        ["AgentSandboxPolicy"] = null,
        ["AgentSandboxPolicyUnavailable"] = null,
    };

    private static bool MakesALegacyClaim(string text) =>
        legacyClaims.Any(claim => text.Contains(claim, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void EveryTextWithALegacyClaimIsKnownHereAndHasAVariantOrIsReplacedByTheNetworkRow()
    {
        var claiming = LocalizationTests.resources
            .Where(pair => MakesALegacyClaim(pair.Value)).Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();

        // A new text with one of these claims fails here until its variant is made and a page is told which one to show.
        Assert.Equal(legacyOnly.Keys.Order(StringComparer.Ordinal).ToArray(), claiming);
        foreach (var (legacy, variant) in legacyOnly.Where(pair => pair.Value is not null))
        {
            Assert.True(LocalizationTests.resources.TryGetValue(variant!, out var text), $"{legacy} has no variant {variant}.");
            Assert.False(MakesALegacyClaim(text!), $"{variant} still makes a legacy claim.");
            Assert.NotEqual(LocalizationTests.resources[legacy], text);
        }
    }

    [Fact]
    public async Task WithDestinationsAvailableNoTextOfTheAgentSandboxPagesAndDialogsMakesALegacyClaim()
    {
        await using var h = new SandboxUiHarness();
        using var view = NewView(h, destinations: true);
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(["pypi.org"]), new SandboxLimits());
        SandboxRequestedDestinations.Record(config, ["pypi.org"]);
        var item = new AgentSandboxItemViewModel(
            new SandboxInstance(Guid.NewGuid(), "container-1", SandboxState.Running, DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddMinutes(30), null),
            null, config, view);

        var shown = new List<(string Where, string Text)>
        {
            ("the qualifier of the page", view.PolicyQualifier),
            ("the scope caption of the page", view.ScopeCaption),
            ("the caption of a card", item.Caption),
            ("the tooltip of the caption of a card", item.CaptionToolTip),
            ("the qualifier help of a card", item.QualifierHelp),
            ("the network row of a card", item.NetworkText),
            ("the Enable dialog", Everything(AgentMcpText.Enable(English, destinations: true))),
        };
        foreach (var operation in new[]
                 {
                     SandboxOperation.Create, SandboxOperation.Execute, SandboxOperation.Kill, SandboxOperation.Destroy,
                     SandboxOperation.Reclaim
                 })
        {
            var argv = operation == SandboxOperation.Execute ? ImmutableArray.Create("echo") : ImmutableArray<string>.Empty;
            shown.Add(($"the {operation} dialog", Everything(AgentMcpText.Operation(
                English, operation, config, Guid.NewGuid(), operation == SandboxOperation.Create ? null : "container-1",
                argv, RuntimeChannel.Store, destinations: true))));
        }

        Assert.All(shown, entry => Assert.False(MakesALegacyClaim(entry.Text), $"{entry.Where} says: {entry.Text}"));
        Assert.Equal(English.GetString("AgentSandboxQualifierDestinations"), view.PolicyQualifier);
        Assert.Equal(view.PolicyQualifier, item.QualifierHelp);
    }

    [Fact]
    public async Task WithoutDestinationsThePageKeepsItsLegacyQualifier()
    {
        await using var h = new SandboxUiHarness();
        using var view = NewView(h, destinations: false);

        Assert.Equal(English.GetString("AgentSandboxQualifier"), view.PolicyQualifier);
        Assert.Contains("requested only", view.PolicyQualifier, StringComparison.Ordinal);
        Assert.True(MakesALegacyClaim(Everything(AgentMcpText.Enable(English, destinations: false))));
    }

    [Fact]
    public void TheAboutNoteHasBothTextsAndThePageChoosesByTheSameAvailabilityAsTheSettingsCard()
    {
        var about = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\AboutSection.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var legacy = Assert.Single(about.Descendants(), element => (string?)element.Attribute(xaml + "Uid") == "AboutNotesAgentBody");
        var variant = Assert.Single(about.Descendants(), element => (string?)element.Attribute(xaml + "Uid") == "AboutNotesAgentBodyDestinations");
        Assert.Null(legacy.Attribute("Visibility"));
        Assert.Equal("Collapsed", (string?)variant.Attribute("Visibility"));
        Assert.Equal(legacy.Parent, variant.Parent);

        var code = SourceTree.Read(@"src\PodWin.App\AboutSection.xaml.cs");
        Assert.Contains("AgentNoteLegacy.Visibility = destinationsAvailable ? Visibility.Collapsed : Visibility.Visible;", code, StringComparison.Ordinal);
        Assert.Contains("AgentNoteDestinations.Visibility = destinationsAvailable ? Visibility.Visible : Visibility.Collapsed;", code, StringComparison.Ordinal);
        var page = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs");
        Assert.Contains("new AboutSection(pages.Strings, pages.AppLifetimeToken, Destinations is not null)", page, StringComparison.Ordinal);
        Assert.Contains("DestinationCardVisibility = Destinations is null ? Visibility.Collapsed : Visibility.Visible;", page, StringComparison.Ordinal);
        Assert.Contains("LegacyDisclosureVisibility = Destinations is null ? Visibility.Visible : Visibility.Collapsed;", page, StringComparison.Ordinal);
    }

    private static string Everything(ConsentContent content)
    {
        var parts = new List<string>
        {
            content.Title, content.Explanation, content.PrimaryButton, content.CloseButton, content.Consequence
        };
        foreach (var field in content.Fields)
        {
            parts.Add(field.Label);
            parts.Add(field.Value);
        }
        if (content.HostList is { } list)
        {
            parts.Add(list.Heading);
            parts.Add(list.EmptyText);
            parts.Add(list.Note);
            if (!list.Hosts.IsDefaultOrEmpty)
                parts.AddRange(list.Hosts.Select(host => host.AccessibleName));
        }
        return string.Join('\n', parts);
    }

    private static AgentSandboxesViewModel NewView(SandboxUiHarness h, bool destinations) => new(
        h.Manager, h.Consent, h.Controller, h.Dialogs, h.Dispatcher, h.Settings, English,
        PodWinChannelCapabilities.Direct,
        destinations: destinations ? new SandboxDestinationsViewModel(h.Settings, English) : null);
}
