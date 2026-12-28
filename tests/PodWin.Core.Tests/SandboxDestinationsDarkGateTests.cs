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
        Assert.Equal(1, Regex.Count(services, "new SandboxDestinationsAvailability\\(", RegexOptions.CultureInvariant));
        Assert.Equal(1, Regex.Count(services, "DestinationsAvailable =", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("NativeSmoke", Read(@"src\PodWin.App\AppServices.Sandboxes.cs"), StringComparison.Ordinal);
    }

    // The dialog glue is the one part of the composition that the tests cannot build, because it needs a WinUI root. It must
    // ask the answer when the dialog is built, lay a Create out by its request, and refuse before it shows less than is enforced.
    [Fact]
    public void TheDialogGlueAsksTheAnswerWhenTheDialogIsBuiltAndRefusesWhatItCannotListInFull()
    {
        var consent = Read(@"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs");

        Assert.Contains("private bool Destinations => DestinationsAvailable?.IsAvailable == true;", consent,
            StringComparison.Ordinal);
        Assert.Contains("AgentMcpText.Enable(strings, Destinations)", consent, StringComparison.Ordinal);
        var layout = consent.IndexOf("AgentMcpText.UsesDestinationsLayout(operation, config, Destinations)",
            StringComparison.Ordinal);
        var refuse = consent.IndexOf("if (!AgentMcpText.CanAsk(operation, config, destinations))", layout,
            StringComparison.Ordinal);
        var dialog = consent.IndexOf("return await ConfirmAsync(", refuse, StringComparison.Ordinal);
        Assert.True(layout >= 0 && refuse > layout && dialog > refuse,
            "The layout is chosen, then a dialog that cannot list every enforced host is refused, then the dialog is shown.");
        // The dialog gets the destinations layout and, for a Create, what it says about the Linux privileges.
        Assert.Matches(@"channelCapabilities\.Channel, destinations,\s*operation == SandboxOperation\.Create \? " +
            @"Privileges\?\.ForReview\(\) \?\? SandboxPrivilegeState\.Unknown : default\),", consent);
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
}
