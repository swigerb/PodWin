using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Egress;
using Xunit;

namespace PodWin.Core.Tests;

// With the switch off, the shipped app behaves as 1.6.0 did. These tests pin the places where the new code asks the switch.
public sealed class SandboxDestinationsDarkGateTests
{
    private static string Read(string path) => SourceTree.Read(path).ReplaceLineEndings("\n");

    [Fact]
    public void TheSwitchStaysOffAndGitHubDocsStaysOutOfTheList()
    {
        Assert.False(SandboxEgressFeature.IsEnabled);
        Assert.False(SandboxDestinationPresets.ShowGitHubDocs);
        Assert.DoesNotContain(SandboxDestinationPresets.GitHubDocs, SandboxDestinationPresets.Listed);
    }

    [Fact]
    public void TheShippedCompositionAsksTheSwitchForTheDialogsAndForTheReadingOfARequest()
    {
        var services = Read(@"src\PodWin.App\AppServices.Sandboxes.cs");

        Assert.Contains("DestinationsAvailable = static () => SandboxEgressFeature.IsEnabled", services,
            StringComparison.Ordinal);
        Assert.Contains(
            "SandboxEgressFeature.IsEnabled ? SandboxHostRequestMode.NarrowToAllowed : SandboxHostRequestMode.Legacy",
            services, StringComparison.Ordinal);
        Assert.DoesNotContain("NativeSmoke", services, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheNativeSmokeCompositionTurnsTheDialogsOnWithoutTheSwitch()
    {
        var services = Read(@"src\PodWin.App\AppServices.cs");
        var smokeOnly = "SandboxEgressFeature.IsEnabled || NativeSmokeRuntime.Instance.AgentOperationDestinations";

        var at = services.IndexOf(smokeOnly, StringComparison.Ordinal);
        Assert.True(at >= 0, "The smoke override was not found.");
        var start = services.LastIndexOf("#if !PODWIN_UI_SMOKE", at, StringComparison.Ordinal);
        var otherwise = services.IndexOf("#else", start, StringComparison.Ordinal);
        var end = services.IndexOf("#endif", otherwise, StringComparison.Ordinal);
        Assert.True(start >= 0 && otherwise > start && at > otherwise && at < end,
            "The smoke override escaped the NativeSmoke branch.");
        Assert.Equal(1, Regex.Count(services, "DestinationsAvailable =", RegexOptions.CultureInvariant));
    }

    [Fact]
    public void TheDialogsAskForTheAnswerAtTheTimeOfTheDialogAndNotOnce()
    {
        var consent = Read(@"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs");

        Assert.Contains("private bool Destinations => DestinationsAvailable?.Invoke() == true;", consent,
            StringComparison.Ordinal);
        Assert.Contains("AgentMcpText.Enable(strings, Destinations)", consent, StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.Channel,\n                Destinations)", consent, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsKeepsItsOldSentenceUnlessDestinationsAreAvailable()
    {
        var code = Read(@"src\PodWin.App\SettingsPage.xaml.cs");
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        string? Visibility(string uid) => (string?)page.Descendants()
            .Single(element => (string?)element.Attribute(xaml + "Uid") == uid).Attribute("Visibility");

        Assert.Contains("LegacyDisclosureVisibility = Destinations is null ? Visibility.Visible : Visibility.Collapsed;",
            code, StringComparison.Ordinal);
        Assert.Equal("{x:Bind LegacyDisclosureVisibility, Mode=OneWay}", Visibility("AgentSandboxSettingsDisclosure"));
        Assert.Equal("{x:Bind DestinationCardVisibility, Mode=OneWay}",
            Visibility("AgentSandboxSettingsDisclosureDestinations"));
    }

    [Fact]
    public void TheCardAndItsCaptionChangeOnlyWhereDestinationsAreAvailable()
    {
        var viewModel = Read(@"src\PodWin.Presentation\AgentSandboxesViewModel.cs");
        var item = Read(@"src\PodWin.Presentation\AgentSandboxItemViewModel.cs");

        Assert.Contains("public bool ShowsNetworkRow => destinations is not null;", viewModel, StringComparison.Ordinal);
        Assert.Contains("var showsNetwork = parent.ShowsNetworkRow;", item, StringComparison.Ordinal);
        Assert.Contains("if (config is not null && !showsNetwork)", item, StringComparison.Ordinal);
    }
}
