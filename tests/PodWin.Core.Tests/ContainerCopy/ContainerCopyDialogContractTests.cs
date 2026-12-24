using System.Xml.Linq;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>The dialogs of a copy: what the buttons offer, what Enter does and what each way of closing them means.</summary>
public sealed class ContainerCopyDialogContractTests
{
    private static ContainerCopyClash Clash(bool canReplace) => new("report.txt", false, false, canReplace);

    [Fact]
    public void KeepBothIsTheDefaultOfTheQuestionAboutATakenName()
    {
        Assert.Equal(ContainerCopyClashButton.Primary, ContainerCopyClashQuestion.DefaultButton);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplaceIsOfferedOnlyWhenTheCopyAllowsIt(bool canReplace)
    {
        Assert.Equal(canReplace, ContainerCopyClashQuestion.OffersReplace(Clash(canReplace)));
    }

    [Theory]
    [InlineData("Primary", true, "KeepBoth")]
    [InlineData("Primary", false, "KeepBoth")]
    [InlineData("Secondary", true, "Replace")]
    [InlineData("Secondary", false, "Cancel")]
    [InlineData("Close", true, "Cancel")]
    [InlineData("Close", false, "Cancel")]
    [InlineData(null, true, "Cancel")]
    [InlineData(null, false, "Cancel")]
    public void EveryWayOfEndingTheQuestionHasOneAnswerAndOnlyReplaceNeedsTheCopyToAllowIt(
        string? button, bool canReplace, string expected)
    {
        ContainerCopyClashButton? pressed = button is null ? null : Enum.Parse<ContainerCopyClashButton>(button);

        var answer = ContainerCopyClashQuestion.Answer(pressed, Clash(canReplace));

        Assert.Equal(Enum.Parse<ContainerCopyClashChoice>(expected), answer);
    }

    [Fact]
    public void TheClashDialogAsksTheQuestionAndHasNoAnswerOfItsOwn()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainerCopyClashDialog.cs");

        Assert.Contains("DefaultButton = ToDialog(ContainerCopyClashQuestion.DefaultButton)", source, StringComparison.Ordinal);
        Assert.Contains("ContainerCopyClashQuestion.OffersReplace(clash)", source, StringComparison.Ordinal);
        Assert.Contains("ContainerCopyClashQuestion.Answer(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerCopyClashChoice.", source, StringComparison.Ordinal);
        // A dialog that could not be shown saves nothing.
        Assert.Contains("if (xamlRoot is null)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheThreeButtonsOfTheClashDialogWrapTheirTextAndKeepTheirAutomationIds()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainerCopyClashDialog.cs");

        // The buttons share the footer, so a longer word or a larger text size has to wrap in its button and not be cut off.
        Assert.Contains("\"PodWinWrappedButtonContentTemplate\"", source, StringComparison.Ordinal);
        Assert.Contains("button.ContentTemplate = wrapped", source, StringComparison.Ordinal);
        foreach (var (part, id) in new[]
        {
            ("PrimaryButton", "ContainerCopyClashKeepBoth"),
            ("SecondaryButton", "ContainerCopyClashReplace"),
            ("CloseButton", "ContainerCopyClashCancel")
        })
            Assert.Contains($"Prepare(\"{part}\", \"{id}\")", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTwoChooseButtonsOfTheCopyToDialogShareARowThatWraps()
    {
        var root = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainerCopyToDialog.xaml")).Root!;
        XElement Button(string id) => Assert.Single(root.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == id);

        var file = Button("ContainerCopyToChooseFile");
        var folder = Button("ContainerCopyToChooseFolder");

        Assert.Same(file.Parent, folder.Parent);
        Assert.Equal("WrapRow", file.Parent!.Name.LocalName);
    }

    [Theory]
    [InlineData("ContainerCopyFromDialog.xaml")]
    [InlineData("ContainerCopyToDialog.xaml")]
    public void BothInputDialogsDefaultToCloseSoEnterNeverStartsAReview(string file)
    {
        var root = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\" + file)).Root!;

        Assert.Equal("Close", (string?)root.Attribute("DefaultButton"));
    }
}
