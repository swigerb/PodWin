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
        // The template comes from a copy of the design resources, never from the application-wide resources.
        Assert.Contains("\"PodWinWrappedButtonContentTemplate\"", source, StringComparison.Ordinal);
        Assert.Contains("new(\"ms-appx:///Styles/DesignResources.xaml\")", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current", source, StringComparison.Ordinal);
        Assert.Contains("button.ContentTemplate = wrapped", source, StringComparison.Ordinal);
        foreach (var (part, id) in new[]
        {
            ("PrimaryButton", "ContainerCopyClashKeepBoth"),
            ("SecondaryButton", "ContainerCopyClashReplace"),
            ("CloseButton", "ContainerCopyClashCancel")
        })
            Assert.Contains($"Prepare(\"{part}\", \"{id}\", wrapped)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOperationOfACopyAsksTheListAndNotTheGateOfThePage()
    {
        // PrepareCopy runs inside RunOperationAsync, which sets the page busy before it begins. CanCopy asks the gate and says no for
        // every row then (the hosted run of ec41c01e: "Copy isn't available" at every click).
        var code = SourceTree.Read(@"src\PodWin.App\MainWindow.ContainerCopy.cs").ReplaceLineEndings("\n");
        var start = code.IndexOf("private RuntimeSession? PrepareCopy(", StringComparison.Ordinal);
        Assert.True(start >= 0, "PrepareCopy is gone.");
        var body = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];

        Assert.Contains("viewModel.Containers.CanCopyDuringOperation(container)", body, StringComparison.Ordinal);
        Assert.DoesNotContain(".CanCopy(", body, StringComparison.Ordinal);
        // Both copies begin in the operation, before PrepareCopy.
        Assert.Matches(@"CopyFromContainerAsync\(ContainerSummary container\) => RunOperationAsync\(async token =>\s*\{\s*if \(PrepareCopy\(container\)", code);
        Assert.Matches(@"CopyToContainerAsync\(ContainerSummary container\) => RunOperationAsync\(async token =>\s*\{\s*if \(PrepareCopy\(container\)", code);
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
    [InlineData("ContainerCopyFromDialog", "ContainerCopyFromIssue", "ContainerCopyFromScroll", "BrowseButton", "PathBox")]
    [InlineData("ContainerCopyToDialog", "ContainerCopyToIssue", "ContainerCopyToScroll", "ChooseFileButton", "FolderBox")]
    public void WhenReviewIsRefusedTheDialogShowsTheMessageAndFocusesTheControlThatFixesIt(
        string dialog, string issueId, string viewerId, string chooseButton, string box)
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var root = XDocument.Parse(SourceTree.Read($@"src\PodWin.App\{dialog}.xaml")).Root!;
        var bar = Assert.Single(root.Descendants(), element => element.Name.LocalName == "InfoBar");
        var viewer = Assert.Single(root.Descendants(), element => element.Name.LocalName == "ScrollViewer");
        var code = SourceTree.Read($@"src\PodWin.App\{dialog}.xaml.cs").ReplaceLineEndings("\n");
        string Member(string signature)
        {
            var start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"{signature} is gone.");
            var end = code.IndexOf("\n    }\n", start, StringComparison.Ordinal);
            return code[start..(end < 0 ? code.Length : end)];
        }

        // The bar has a name and keeps the id that the harness reads it by. The viewer has the name that the reveal takes, and
        // an id that the NativeSmoke build publishes the reading of the reveal under.
        Assert.Equal("IssueBar", (string?)bar.Attribute(xaml + "Name"));
        Assert.Equal(issueId, (string?)bar.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("FormScroll", (string?)viewer.Attribute(xaml + "Name"));
        Assert.Equal(viewerId, (string?)viewer.Attribute("AutomationProperties.AutomationId"));
        // Which control fixes the problem is the view model's answer, and the dialog follows it.
        Assert.Contains($"ViewModel.IssueTarget == ContainerCopyIssueTarget.ChooseButton ? {chooseButton} : {box}", code, StringComparison.Ordinal);
        // The one reveal of the forms, as in the Run form, and no request of its own: a request at the moment that the message
        // opens is made before its layout pass and reveals its old, empty slot.
        Assert.Contains("reveal = new(this, FormScroll);", code, StringComparison.Ordinal);
        Assert.Contains("private void RevealIssue() => reveal.Show(IssueToReveal);", code, StringComparison.Ordinal);
        Assert.Contains(
            "ViewModel.HasIssue ? new ScrollReveal.Target(IssueBar, FixingControl(), () => ViewModel.HasIssue) : null",
            code, StringComparison.Ordinal);
        Assert.DoesNotContain("StartBringIntoView", code, StringComparison.Ordinal);
        Assert.DoesNotContain("TryEnqueue", code, StringComparison.Ordinal);
        Assert.Contains("reveal.Stop();", Member("public ValueTask DisposeAsync()"), StringComparison.Ordinal);
        // After the focus has moved, because the reveal never moves it.
        var refused = Member("private void Dialog_PrimaryButtonClick(");
        var focused = refused.IndexOf("FixingControl().Focus(FocusState.Programmatic);", StringComparison.Ordinal);
        Assert.True(focused >= 0, "A refused Review moves the focus to the control that fixes the problem.");
        Assert.True(
            refused.IndexOf("RevealIssue();", StringComparison.Ordinal) > focused,
            "A refused Review has to move the focus first and then reveal the message.");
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
