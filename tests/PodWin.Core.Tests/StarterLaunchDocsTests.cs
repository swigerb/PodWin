using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The guide quotes the texts that the dialogs show, so a translation of English or a rename in the resource file can't leave the
// guide describing a button that isn't there.
public sealed class StarterLaunchDocsTests
{
    private static string Guide() => Regex.Replace(SourceTree.Read(@"docs\user-guide.rst"), @"\s+", " ");

    [Fact]
    public void TheGuideNamesTheButtonsAndTheStepTitlesThatTheDialogsShow()
    {
        var strings = LocalizationTests.English;
        var guide = Guide();

        foreach (var shown in new[]
        {
            strings.GetString("StarterLaunchPullAndRunText"),
            strings.GetString("StarterLaunchPullOnlyText"),
            strings.GetString("ImagePullDialog.PrimaryButtonText"),
            StarterLaunchText.WithStep(strings, 1, strings.GetString("ImagePullConfirmationTitle")),
            StarterLaunchText.WithStep(strings, 2, strings.GetString("StarterLaunchRunFormTitle"))
        })
            Assert.Contains($"**{shown}**", guide, StringComparison.Ordinal);
    }

    // What the guide promises about the second step is what the flow does: nothing before the second confirmation, Cancel as the
    // default, a password that PodWin never makes up, and no browser that opens by itself.
    [Fact]
    public void TheGuideStatesWhatEveryExitDoesAndThatNothingStartsBeforeTheSecondConfirmation()
    {
        var guide = Guide();

        foreach (var promise in new[]
        {
            "each step asks for its own confirmation",
            "**Cancel** is the default",
            "Nothing is created or started in this step.",
            "PodWin never makes up a password.",
            "A license, such as the one of SQL Server, is accepted only when you select its check box.",
            "it never starts a container before you confirmed step 2",
            "PodWin never opens the browser by itself.",
            "the image stays in the list",
            "Every other way out ends in one result on the Images page that says what happened to the image and to the container."
        })
            Assert.Contains(promise, guide, StringComparison.Ordinal);
        Assert.Contains("Pull & run is offered only for a starter of **Safe starters** that keeps running.", guide, StringComparison.Ordinal);
    }

    // A person who sees a result with one of these titles looks for it in the troubleshooting page.
    [Fact]
    public void TroubleshootingQuotesTheTitleOfEveryResultThatAFailedLaunchShows()
    {
        var strings = LocalizationTests.English;
        var troubleshooting = Regex.Replace(SourceTree.Read(@"docs\troubleshooting.rst"), @"\s+", " ");

        foreach (var key in new[]
        {
            "StarterLaunchOutcomeNotIdentifiedTitle",
            "StarterLaunchOutcomeChangedTitle",
            "StarterLaunchOutcomeNotStartedTitle",
            "StarterLaunchOutcomeUnknownTitle",
            "StarterLaunchOutcomeExitedTitle"
        })
            Assert.Contains($"**{strings.GetString(key)}:**", troubleshooting, StringComparison.Ordinal);
    }
}
