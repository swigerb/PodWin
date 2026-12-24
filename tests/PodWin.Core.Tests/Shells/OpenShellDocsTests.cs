using System.Text.RegularExpressions;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// What the guide, the troubleshooting page, the accessibility notes and the developer notes say about Open shell (#338). The
// pages must not describe an action that no build shows, and what they promise about Windows Terminal must be there.
public sealed class OpenShellDocsTests
{
    private const string turnedOff = "**Open shell…** is turned off in this version of PodWin";
    private const string heldByAShell =
        "A shell window that you opened with **Open shell…** is such a program. End the shell or close its window.";
    private const string clipboardSetting = "``\"compatibility.allowOSC52\": false``";

    private static bool NothingIsProven =>
        !ShellQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.X64) &&
        !ShellQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.Arm64);

    private static string Page(string path) => Regex.Replace(SourceTree.Read(path), @"\s+", " ");

    private static string Between(string page, string start, string end)
    {
        var from = page.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"{start} is missing.");
        var to = page.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"{end} is missing after {start}.");
        return page[from..to];
    }

    // While no architecture is proven, each page says that Open shell is turned off in this version, and when the owner turns it
    // on, each page has to lose that sentence.
    [Fact]
    public void EveryPageThatDescribesOpenShellSaysThatItIsTurnedOffExactlyWhileNoArchitectureIsProven()
    {
        var off = NothingIsProven;
        var guide = Page(@"docs\user-guide.rst");

        Assert.Equal(off, guide.Contains($"Open a shell ------------ {turnedOff}", StringComparison.Ordinal));
        Assert.Equal(off, guide.Contains($"* {turnedOff}. When it is on, it uses Windows Terminal", StringComparison.Ordinal));
        Assert.Equal(off, guide.Contains($"{turnedOff}, so no menu shows it yet", StringComparison.Ordinal));
        Assert.Equal(
            off, Page(@"docs\troubleshooting.rst").Contains($"Open shell ---------- {turnedOff}, so no menu shows it", StringComparison.Ordinal));
        Assert.Equal(
            off,
            Page(@"docs\accessibility.rst").Contains("**Open shell…** (H) is turned off in this version of PodWin", StringComparison.Ordinal));
    }

    [Fact]
    public void TheGuideNamesTheWindowsTerminalSettingThatStopsTheClipboardInTheSectionAndInLimits()
    {
        var guide = Page(@"docs\user-guide.rst");
        var section = Between(guide, "Open a shell ------------", "Volumes and networks ------------------");
        var limits = Between(guide, "Limits ------", "Source and related guides ---");

        Assert.Contains("(OSC 52)", section, StringComparison.Ordinal);
        Assert.Contains($"To stop it, set {clipboardSetting} for the default profile in Windows Terminal's settings file", section, StringComparison.Ordinal);
        Assert.Contains($"To stop this, set {clipboardSetting} for the default profile in Windows Terminal's settings file", limits, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGuideAndTheTroubleshootingPageSayThatAShellWindowThatHoldsTheSessionIsAProgramThatHasItOpen()
    {
        var guide = Page(@"docs\user-guide.rst");
        var troubleshooting = Page(@"docs\troubleshooting.rst");

        Assert.Equal(2, Regex.Count(guide, Regex.Escape(heldByAShell)));
        Assert.Equal(1, Regex.Count(troubleshooting, Regex.Escape(heldByAShell)));
        Assert.Contains("because another program has it open. " + heldByAShell, guide, StringComparison.Ordinal);
        Assert.Contains("another program still has the session open after PodWin closed. " + heldByAShell, troubleshooting, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDeveloperNotesSayWhichLineChangesForACheckOnARealPcAndThatSuchABuildIsNeverShipped()
    {
        var notes = Page(@"docs\development.rst");
        var section = Between(
            notes, "Turning Open shell on for a check on a real PC ~~~~", "Navigation, keyboard, and localization");
        var qualification = SourceTree.Read(@"src\PodWin.Core\Shells\ShellQualification.cs");

        Assert.Contains(@"``src\PodWin.Core\Shells\ShellQualification.cs``", section, StringComparison.Ordinal);
        Assert.Contains("``provenArchitectures = [];``", section, StringComparison.Ordinal);
        Assert.Contains("**Shell. Off until checked.**", section, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", section);
        Assert.Contains("Such a build is never shipped.", section, StringComparison.Ordinal);
        Assert.Equal(NothingIsProven, qualification.Contains("provenArchitectures = [];", StringComparison.Ordinal));
        Assert.Contains("Turning Open shell on for a check on a real PC", qualification, StringComparison.Ordinal);
        Assert.Contains(@"docs\development.rst", qualification, StringComparison.Ordinal);
    }

    // A local Store package is unsigned and has the reserved identity, so Add-AppxPackage -Path refuses it. The notes say how
    // the owner installs it for the check, with the commands of Phase A, and never just "install that package".
    [Fact]
    public void TheDeveloperNotesSayHowTheOwnerInstallsTheUnsignedLocalStoreBuildForACheck()
    {
        var notes = Page(@"docs\development.rst");
        var section = Between(
            notes, "Turning Open shell on for a check on a real PC ~~~~", "Navigation, keyboard, and localization");
        var phaseA = Page(@"docs\distribution\physical-release-validation.rst");

        Assert.DoesNotContain("install that package", section, StringComparison.Ordinal);
        Assert.Contains("Windows refuses an unsigned package that is given to ``Add-AppxPackage -Path``", section, StringComparison.Ordinal);
        Assert.Contains("``makeappx.exe unpack /p <package> /d <directory> /o``", section, StringComparison.Ordinal);
        Assert.Contains(@"``Add-AppxPackage -Register <directory>\AppxManifest.xml``", section, StringComparison.Ordinal);
        Assert.Contains(@"``docs\distribution\physical-release-validation.rst``", section, StringComparison.Ordinal);
        Assert.Contains("unpack /p $msix /d <unpacked-directory> /o", phaseA, StringComparison.Ordinal);
        Assert.Contains(@"Add-AppxPackage -Register <unpacked-directory>\AppxManifest.xml", phaseA, StringComparison.Ordinal);
        Assert.Contains("*Owner-run Store sideload validation*", section, StringComparison.Ordinal);
        Assert.Contains("Owner-run Store sideload validation ~~~~", notes, StringComparison.Ordinal);
        Assert.Contains("``Get-AppxPackage MightyB.PodWin | Remove-AppxPackage``", section, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<![\w/&])#\d+\b", section);
    }

    // The guide and the accessibility notes say what the review refuses in a path, and which late reports of a shell never take
    // the banner from a result that still needs the person.
    [Fact]
    public void TheGuideAndTheAccessibilityNotesSayWhatTheReviewRefusesAndWhichLateReportsKeepTheBanner()
    {
        var guide = Page(@"docs\user-guide.rst");
        var accessibility = Page(@"docs\accessibility.rst");

        Assert.Contains(
            "contain a control character, such as a tab or a character that changes the direction of the text, and the review says which of the two it is",
            guide, StringComparison.Ordinal);
        Assert.Contains(
            "Neither report replaces an error, a warning or an offer to refresh that is still open on the page: that result stays, and the terminal window just opens or closes.",
            guide, StringComparison.Ordinal);
        Assert.Contains(
            "a control character (so is a character that isn't shown or that changes the direction of the text), and the general rule",
            accessibility, StringComparison.Ordinal);
        Assert.Contains(
            "Two reports are the exception: that a shell opened and that it ended never replace an error, a warning or a result that offers **Refresh inventory**. A shell that is lost, and one that could not be opened, always show their reports.",
            accessibility, StringComparison.Ordinal);
    }
}
