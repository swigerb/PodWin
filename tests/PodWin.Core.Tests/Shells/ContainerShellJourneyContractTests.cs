using System.Text.RegularExpressions;

namespace PodWin.Core.Tests.Shells;

// The -ContainerShell journey (#338) runs only in a UI session, so no unit test runs it. These guards keep it from losing what a
// review asked of it: the access key must fail the journey when it is missing, the second entry point (Container details) must
// be driven with its focus check, and Disconnect with a shell open must be asked, answered with Cancel and then confirmed.
public sealed class ContainerShellJourneyContractTests
{
    // The journey is read through the harness include, like every other test of the harness, and cut at its own functions.
    private static string Journey()
    {
        var harness = Regex.Replace(
            Regex.Replace(HarnessSource.ReadSource(), @"(?m)^\s*#.*$", ""), @"\s+", " ");
        var start = harness.IndexOf("function Get-ContainerShellTrace", StringComparison.Ordinal);
        var main = harness.IndexOf("function Assert-ContainerShell {", StringComparison.Ordinal);
        Assert.True(start >= 0 && main > start, "The Open shell journey is missing from the harness.");
        var end = harness.IndexOf(" function ", main + 10, StringComparison.Ordinal);
        return end < 0 ? harness[start..] : harness[start..end];
    }

    private static string Function(string journey, string name)
    {
        var start = journey.IndexOf($"function {name}", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is missing.");
        var next = journey.IndexOf(" function ", start + 10, StringComparison.Ordinal);
        return next < 0 ? journey[start..] : journey[start..next];
    }

    // Each marker has to exist, and has to come after the one before it; a missing marker must not pass as "earlier".
    private static void AssertInOrder(string text, params string[] markers)
    {
        var at = -1;
        foreach (var marker in markers)
        {
            var next = text.IndexOf(marker, at + 1, StringComparison.Ordinal);
            Assert.True(next > at, $"'{marker}' is missing or out of order.");
            at = next;
        }
    }

    [Fact]
    public void TheAccessKeyFailsTheJourneyWhenItIsMissingAndIsNeverJustANote()
    {
        var journey = Journey();
        var press = Function(journey, "Invoke-ContainerShellAccessKey");

        Assert.DoesNotContain("NOTE", journey, StringComparison.Ordinal);
        // The keys of a menu are a scope of their own, entered in access key mode only: the plain key does nothing in an open menu
        // and the chord Alt+key reaches only the main window. So the mode comes first, the key tip is waited for, and then the
        // plain key is pressed, once.
        Assert.Equal(1, Regex.Count(press, @"Send-Chord"));
        AssertInOrder(
            press,
            "Enter-ContainerShellAccessKeyMode",
            "Get-AccessKeyTipWindows",
            "Send-Chord ([uint16[]] @()) ([uint16] [char] $key)",
            "opened no Open shell review");
        Assert.DoesNotContain("0x12", press, StringComparison.Ordinal);
        Assert.DoesNotContain("@([uint16] 0x12)", journey, StringComparison.Ordinal);
        Assert.Contains("throw", press, StringComparison.Ordinal);
        Assert.Contains("Invoke-ContainerShellAccessKey 'Open shell in the row menu'", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-ContainerShellAccessKey 'Open shell in Container details'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerShellExposedAccessKey $item 'Open shell in the row menu'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerShellExposedAccessKey $item 'Open shell in Container details'", journey, StringComparison.Ordinal);
    }

    // The mode is entered the way the access key tips journey enters it, with the toggle of the smoke build, which has to be the
    // id that the app sets. Where the toggle can't be reached, a person's Alt tap is sent: Alt alone, never Alt with the key.
    [Fact]
    public void TheAccessKeyModeIsEnteredWithTheSmokeToggleOrAnAltTapAndTheIdIsTheOneTheAppSets()
    {
        var enter = Function(Journey(), "Enter-ContainerShellAccessKeyMode");

        Assert.Contains("By-Id 'NativeSmokeAccessKeyToggle'", enter, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.InvokePattern]::Pattern).Invoke()", enter, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(enter, @"Send-Chord"));
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x12)", enter, StringComparison.Ordinal);
        Assert.Contains(
            "SetAutomationId(accessKeyToggle, \"NativeSmokeAccessKeyToggle\")",
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerDetailsIsDrivenByItsKeyAndByChoosingTheItemAndTheFocusMustReturnToTheDetailsButton()
    {
        var journey = Journey();
        var assertFromDetails = Function(journey, "Assert-ContainerShellFromDetails");
        var close = Function(journey, "Close-ContainerShellReview");

        Assert.Equal(2, Regex.Count(journey, @"Assert-ContainerShellFromDetails \$runningId \$name \$user"));
        Assert.Equal(1, Regex.Count(journey, @"Assert-ContainerShellFromDetails \$runningId \$name \$user -AccessKey"));
        Assert.Contains("Assert-ContainerShellDetailsMenu $runningId $true ''", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerShellDetailsMenu $stoppedId $false 'ContainerShellReasonNotRunning'", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ContainerDetailsShell' -Popup", assertFromDetails, StringComparison.Ordinal);
        Assert.Contains("-FromDetails", assertFromDetails, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId \"ContainerDetails_$ContainerId\"", close, StringComparison.Ordinal);
        // The Start journey closes Container details with its header button while the Actions menu is open, and this journey does
        // the same. A key sent to a menu inside a dialog is not what it is about.
        var closeDetails = Function(journey, "Close-ContainerShellDetails");
        Assert.Contains("Invoke-Button 'ContainerDetailsHeaderClose'", closeDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-Chord", closeDetails, StringComparison.Ordinal);
    }

    [Fact]
    public void DisconnectWithAShellOpenIsAskedThenCanceledThenConfirmedBeforePodWinIsClosed()
    {
        var journey = Journey();
        var disconnect = Function(journey, "Assert-ContainerShellDisconnect");

        AssertInOrder(
            journey,
            "Open shell: Windows Terminal that goes missing",
            "Open shell: Disconnect with a shell open",
            "Assert-ContainerShellDisconnect $runningId",
            "Open shell: closing PodWin with a shell open");
        Assert.Contains("ContainerShellDisconnectOne", disconnect, StringComparison.Ordinal);
        AssertInOrder(
            disconnect,
            "Invoke-Button 'DisconnectButton'",
            "Assert-FocusedId 'CloseButton'",
            "Invoke-Button 'CloseButton'",
            "Connected · PodWin session",
            "Invoke-Button 'DisconnectButton'",
            "Invoke-Button 'PrimaryButton'",
            "SessionFlyoutBadgeDetachedRunning");
    }

    [Fact]
    public void TheReviewOfTheJourneyIsMeasuredWithItsLongestReasonShowingAndBeforeThePathIsChanged()
    {
        var review = Function(Journey(), "Assert-ContainerShellReview(");

        // A path without a slash gives the longest reason, so the review is as tall as it gets: this is where it has to fit.
        AssertInOrder(
            review,
            "Set-ContainerShellPath 'bin/sh'",
            "'the message for a path that is not absolute'",
            "'Open shell to refuse a path that is not absolute'",
            "Assert-DialogGeometry 'Open shell review'",
            "Set-ContainerShellPath ' /usr/bin/zsh'");
        var geometry = Regex.Match(
            review,
            @"Assert-DialogGeometry 'Open shell review' '[A-Za-z]+' ` -Ids @\((?<ids>[^)]*)\) ` -Buttons @\((?<buttons>[^)]*)\)");
        Assert.True(geometry.Success, "The review is not measured with the ids and the buttons that it has to show.");
        foreach (var id in new[] { "ContainerShellChoices", "ContainerShellPath", "ContainerShellPathMessage", "ConsentExplanation" })
            Assert.Contains($"'{id}'", geometry.Groups["ids"].Value, StringComparison.Ordinal);
        foreach (var button in new[] { "PrimaryButton", "CloseButton" })
            Assert.Contains($"'{button}'", geometry.Groups["buttons"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewOfTheJourneyRefusesASpaceAndATabInThePathWithTheirOwnReasons()
    {
        var journey = Journey();

        Assert.Contains("Set-ContainerShellPath ' /usr/bin/zsh'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ContainerShellPathSpaces'", journey, StringComparison.Ordinal);
        Assert.Contains("Set-ContainerShellPath \"/usr/bin/zsh`t\"", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ContainerShellPathControl'", journey, StringComparison.Ordinal);
    }

    // The UX criterion of Open shell is "a green hosted run at both settings". Only the scenarios of this list run on a push to dev.
    [Fact]
    public void TheHostedJourneyListRunsTheContainerShellScenarioOnce()
    {
        var workflow = SourceTree.Read(@".github\workflows\ui-journeys.yml");
        var list = Regex.Match(workflow, @"(?s)\$all = @\((?<items>.*?)\r?\n\s*\)").Groups["items"].Value;
        var items = Regex.Matches(list, "'(?<item>[^']+)'").Select(match => match.Groups["item"].Value).ToArray();

        Assert.Contains("default", items);
        Assert.Equal(1, items.Count(item => item == "-ContainerShell"));
    }
}
