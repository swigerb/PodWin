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
            "No container is created or started in this step.",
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

    // Step 1 downloads an image, which is a change, so the text must not say that nothing is created: it says that no container is.
    // Japanese already did.
    [Theory]
    [InlineData("en-US", "No container is created or started in this step.")]
    [InlineData("de-DE", "In diesem Schritt wird kein Container erstellt oder gestartet.")]
    [InlineData("es-ES", "En este paso no se crea ni se inicia ningún contenedor.")]
    [InlineData("fr-FR", "Aucun conteneur n’est créé ni démarré à cette étape.")]
    [InlineData("ja-JP", "このステップでは、コンテナーの作成も起動も行われません。")]
    public void StepOneSaysThatNoContainerIsCreatedAndNeverThatNothingIs(string language, string sentence)
    {
        var resources = System.Xml.Linq.XDocument.Load(
            Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", language, "Resources.resw"));
        var message = resources.Root!.Elements("data")
            .Single(element => (string?)element.Attribute("name") == "StarterLaunchPullMessage").Element("value")!.Value;

        Assert.EndsWith(sentence, message, StringComparison.Ordinal);
    }

    // The first steps of the README and of the guide pick a Safe starter. For one that keeps running the button of the review is Pull
    // only…, and the way to one flow is Pull & run…, so a person who follows them does not look for a button that is not there.
    [Fact]
    public void TheFirstStepsOfTheReadmeAndTheGuideNameTheButtonsThatAStarterThatKeepsRunningHas()
    {
        var strings = LocalizationTests.English;
        var only = $"**{strings.GetString("StarterLaunchPullOnlyText")}**";
        var run = $"**{strings.GetString("StarterLaunchPullAndRunText")}**";
        var review = $"**{strings.GetString("ImagePullDialog.PrimaryButtonText")}** (for a starter that keeps running, {only})";
        var readme = Regex.Replace(SourceTree.Read("README.rst"), @"\s+", " ");

        Assert.Contains(review, readme, StringComparison.Ordinal);
        Assert.Contains(review, Guide(), StringComparison.Ordinal);
        Assert.Contains(run, readme, StringComparison.Ordinal);
        Assert.Contains(run, Guide(), StringComparison.Ordinal);
        Assert.Contains("docs/user-guide.rst#start-an-app-from-a-starter", readme, StringComparison.Ordinal);
    }

    // The button that starts the flow and the title of its second step name the same action, so they use one word for it in every
    // language. German said "starten" on the button and "ausführen" in step 2.
    [Theory]
    [InlineData("en-US", "run")]
    [InlineData("de-DE", "ausführen")]
    [InlineData("es-ES", "jecut")]
    [InlineData("fr-FR", "xécut")]
    [InlineData("ja-JP", "実行")]
    public void TheButtonAndTheTitleOfStepTwoUseOneWordForRun(string language, string word)
    {
        var resources = System.Xml.Linq.XDocument.Load(
            Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", language, "Resources.resw"));
        string Text(string key) => resources.Root!.Elements("data")
            .Single(element => (string?)element.Attribute("name") == key).Element("value")!.Value;

        Assert.Contains(word, Text("StarterLaunchPullAndRunText"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(word, Text("StarterLaunchRunFormTitle"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(word, Text("ContainerRunConsentTitle"), StringComparison.OrdinalIgnoreCase);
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
