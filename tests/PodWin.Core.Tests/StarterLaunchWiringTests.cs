using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// How the window and the Images page hand "Pull & run" to the flow. The flow's own behavior is in StarterLaunchFlowTests; these pin
// the order and the guards that only the window code can keep, because the flow sees the window only through its ports.
public sealed class StarterLaunchWiringTests
{
    private static string Launch => SourceTree.Read(@"src\PodWin.App\MainWindow.StarterLaunch.cs").ReplaceLineEndings("\n");

    private static string Window => SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");

    private static string Page => SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs").ReplaceLineEndings("\n");

    private static string DialogCode => SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml.cs").ReplaceLineEndings("\n");

    private static string DialogXaml => SourceTree.Read(@"src\PodWin.App\ImagePullDialog.xaml").ReplaceLineEndings("\n");

    // The pull is reviewed with Cancel as the default button, the owner is read again after the consent, and the pull starts only then.
    // Nothing in this step reaches the Run executor, so no container can exist before the second confirmation.
    [Fact]
    public void StepOneReviewsThePullWithCancelAsDefaultChecksTheOwnerAgainAndNeverReachesTheRunExecutor()
    {
        var body = Body(Launch, "private async Task<StarterPullResult> PullStarterAsync(");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", body, StringComparison.Ordinal);
        Assert.Contains("Title = model.StarterConfirmationTitle", body, StringComparison.Ordinal);
        Assert.Contains("model.ConfirmationMessage(request, target, startsRun: true)", body, StringComparison.Ordinal);
        AssertInOrder(body,
            "ContentDialogPresenter.ShowAsync(dialog, ContentDialogPresentationKind.Consent, token)",
            "StarterPullRules.IsChosenOwnerRunning(confirmed, target, connectedSession)",
            "CloseStalePullFailureNotice();",
            "pullConfirmed();",
            "model.RunAsync(",
            "StarterPullRules.AfterPullAsync(report.Result,",
            "ReadStarterInventoryAsync(");
        Assert.Contains("continuesOnSuccess: true", body, StringComparison.Ordinal);
        // Whether the pull goes on is decided in Presentation, where a failed, a canceled and an unknown pull are tested. The window
        // only hands over what the pull reported, and reads the list in a callback that the rule calls after a success.
        Assert.Equal(1, Count(body, "report.Result"));
        Assert.DoesNotContain("OperationResult.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("RunContainerAsync", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerRunComposition", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerRunHostPorts", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerRunViewModel", body, StringComparison.Ordinal);
        Assert.Equal(1, Count(body, "RunOperationAsync("));
        Assert.Contains("validation: true", body, StringComparison.Ordinal);
    }

    // At 900 x 640 with 200% text, in the longest language, the review of step 1 is taller than the dialog. The template of a dialog does
    // not scroll its content, so the text is the content of a scroll viewer that takes the keyboard, and the dialog is a consent, so
    // the focus still starts on Cancel although the text is a tab stop.
    [Fact]
    public void TheReviewOfStepOneScrollsAndTakesTheKeyboardAndStillStartsOnCancel()
    {
        var body = Body(Launch, "private async Task<StarterPullResult> PullStarterAsync(");
        var scroll = SourceTree.Read(@"src\PodWin.App\ScrollingReviewText.cs").ReplaceLineEndings("\n");

        Assert.Contains("Content = ScrollingReviewText.Build(", body, StringComparison.Ordinal);
        Assert.Contains("strings.GetString(\"StarterLaunchPullScrollName\")", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Content = model.ConfirmationMessage(", body, StringComparison.Ordinal);
        Assert.Contains("IsTabStop = true", scroll, StringComparison.Ordinal);
        Assert.Contains("VerticalScrollBarVisibility = ScrollBarVisibility.Auto", scroll, StringComparison.Ordinal);
        Assert.Contains("VerticalScrollMode = ScrollMode.Auto", scroll, StringComparison.Ordinal);
        Assert.Contains("HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled", scroll, StringComparison.Ordinal);
        Assert.Contains("TextWrapping = TextWrapping.Wrap", scroll, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(scroll, name)", scroll, StringComparison.Ordinal);
        // A scroll viewer in a vertical StackPanel measures its content with unlimited height and never scrolls.
        Assert.DoesNotContain("StackPanel", scroll, StringComparison.Ordinal);
        Assert.DoesNotContain("StackPanel", body, StringComparison.Ordinal);
        // The kinds that start the focus on Cancel are the ones that the presenter attaches its guard to.
        Assert.True(PodWin.Presentation.ContentDialogInitialCloseFocusAttachment.ShouldAttach(
            PodWin.Presentation.ContentDialogPresentationKind.Consent, closeIsDefault: true));
    }

    // The scroll area says what it is in every language, in the same words as the shared consent layout.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void TheScrollAreaOfTheReviewOfStepOneHasTheNameOfTheSharedConsentLayout(string language)
    {
        var resources = System.Xml.Linq.XDocument.Load(
            Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", language, "Resources.resw"));
        string Text(string key) => resources.Root!.Elements("data")
            .Single(element => (string?)element.Attribute("name") == key).Element("value")!.Value;

        Assert.Equal(Text("ConsentContentScroll.AutomationProperties.Name"), Text("StarterLaunchPullScrollName"));
    }

    // The window takes the pulled starter's request from the starter alone, and never the picker's own checkbox for all tags.
    [Fact]
    public void StepOnePullsTheExactReferenceOfTheStarterAndNeverAllTags()
    {
        var body = Body(Launch, "private async Task<StarterPullResult> PullStarterAsync(");

        Assert.Contains("model.Reference = starter.Starter.PullReference", body, StringComparison.Ordinal);
        Assert.Contains("new ImagePullRequest(model.Reference);", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AllTags", body, StringComparison.Ordinal);
        Assert.Contains("StarterPullRules.IsChosenOwnerRunning(lifecycle, starter.Target, connectedSession)", body, StringComparison.Ordinal);
    }

    // The one list read after the pull runs inside the same operation, so it never waits for the busy flag that it holds, and it is
    // issued and applied only while the same running environment is connected.
    [Fact]
    public void TheListIsReadOnceAfterThePullInsideTheSameOperationAndOnlyForTheSameOwner()
    {
        var read = Body(Launch, "private async Task<StarterPullResult> ReadStarterInventoryAsync(");

        Assert.Equal(1, Count(read, "ReadResultInventoryAsync("));
        Assert.DoesNotContain("RunOperationAsync(", read, StringComparison.Ordinal);
        Assert.DoesNotContain("RefreshAsync", read, StringComparison.Ordinal);
        Assert.DoesNotContain("TryReadResultInventoryAsync(", read, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(ownedSession.Lifecycle, confirmed)", read, StringComparison.Ordinal);
        Assert.Contains("StarterPullRules.IsChosenOwnerRunning(confirmed, target, connectedSession)", read, StringComparison.Ordinal);
        Assert.Contains("!closing && !closePending", read, StringComparison.Ordinal);
        Assert.Contains("ReadResultInventoryAsync(target, SameOwner, token)", read, StringComparison.Ordinal);
    }

    // Who the owner is, and whether it is still the chosen one, is decided in one tested function. The window compares no session by
    // hand, in any of the four places that ask.
    [Fact]
    public void EveryCheckOfTheChosenOwnerInTheLaunchGoesThroughOneTestedFunction()
    {
        Assert.Equal(4, Count(Launch, "StarterPullRules.IsChosenOwnerRunning("));
        Assert.DoesNotContain("SessionState.", Launch, StringComparison.Ordinal);
        Assert.DoesNotContain(".Target ==", Launch, StringComparison.Ordinal);
        Assert.DoesNotContain(".Target !=", Launch, StringComparison.Ordinal);
        Assert.DoesNotContain("== connectedSession", Launch, StringComparison.Ordinal);
        Assert.DoesNotContain("!= connectedSession", Launch, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOwnerIsReadyOnlyWhileTheWindowIsOpenTheBuildCanPullAndRunAndTheChosenSessionIsStillTheConnectedOne()
    {
        var ready = Expression(Launch, "private bool IsStarterOwnerReady(");

        Assert.Contains("!closing && !closePending", ready, StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.SupportsImagePull", ready, StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.SupportsContainerRun", ready, StringComparison.Ordinal);
        Assert.Contains("StarterPullRules.IsChosenOwnerRunning(ownedSession.Lifecycle, target, connectedSession)", ready, StringComparison.Ordinal);
    }

    // Where the second step could not work, the first would only fill the disk, so the picker is told whether the runtime can run a
    // container, in the real context for the build and the synthetic one for the NativeSmoke build.
    [Fact]
    public void PullAndRunIsOfferedOnlyWhereTheBuildAndTheRuntimeCanRunAContainer()
    {
        var offer = Body(Launch, "private bool CanOfferPullAndRun()");

        Assert.Contains("channelCapabilities.SupportsImagePull", offer, StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.SupportsContainerRun", offer, StringComparison.Ordinal);
        Assert.Contains("ContainerRunCapabilityContext(AppServices.DistributionChannel)", offer, StringComparison.Ordinal);
        Assert.Contains("ContainerCapabilityContext()", offer, StringComparison.Ordinal);
        Assert.Contains(
            "RuntimeCapabilities.Evaluate(context, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable", offer, StringComparison.Ordinal);
        Assert.Equal(1, Count(Window, "CanOfferPullAndRun = CanOfferPullAndRun,"));
    }

    // The flow is given the target that the window was connected to when the person chose Pull & run, so a later connection to another
    // session is a different session as far as the flow is concerned.
    [Fact]
    public void TheFlowGetsTheSessionThatWasConnectedWhenThePersonChoseAndTheFormOfTheRowThatThePullMade()
    {
        var start = Body(Launch, "private Task<StarterLaunchResult> RunStarterLaunchAsync(");
        var form = Launch[Launch.IndexOf("private ContainerRunViewModel? CreateStarterRunViewModel(", StringComparison.Ordinal)..];

        Assert.Contains("var target = connectedSession ?? new RuntimeSession(0, \"\")", start, StringComparison.Ordinal);
        Assert.Contains("IsOwnerReady: () => IsStarterOwnerReady(target)", start, StringComparison.Ordinal);
        Assert.Contains("flow.RunAsync(starter, target, cancellationToken)", start, StringComparison.Ordinal);
        Assert.Contains("WaitUntilVisible: page.WaitUntilVisibleAsync", start, StringComparison.Ordinal);
        Assert.Contains("RunContainer: (model, observe, _) => RunContainerAsync(model, xamlRoot, observe)", start, StringComparison.Ordinal);
        Assert.Contains("item.Image == image", form, StringComparison.Ordinal);
        Assert.Contains("CreateContainerRunViewModel(row)", form, StringComparison.Ordinal);
    }

    // Step 2 is the same run as a plain Run: the same ports, with the flow's decorator on top for its review and its dispatch.
    [Fact]
    public void StepTwoIsTheSameRunAsAPlainRunWithTheFlowSeeingItsReviewAndItsDispatch()
    {
        var window = Window;
        var run = Body(window, "private async Task<ContainerRunFlowResult> RunContainerAsync(");

        Assert.Contains("RunContainerAsync(model, xamlRoot, observe: null);", window, StringComparison.Ordinal);
        Assert.Contains("observe is null ? host : observe(host)", run, StringComparison.Ordinal);
        Assert.Equal(1, Count(run, "Run: ownedSession.RunContainerAsync,"));
        Assert.Contains("RunStarterLaunchAsync = RunStarterLaunchAsync,", window, StringComparison.Ordinal);
        Assert.Equal(1, Count(window, "RunStarterLaunchAsync = RunStarterLaunchAsync,"));
    }

    // The page starts the flow only for the starter that Pull & run… chose, and never twice at once. It does not reach the Run executor
    // itself: the flow is the only way from the picker to a Run.
    [Fact]
    public void ThePageStartsTheFlowOnlyForAChosenStarterOnceAtATimeAndNeverRunsAContainerItself()
    {
        var page = Page;
        var click = Body(page, "private async void Pull_Click(");
        var launch = Body(page, "private async Task LaunchStarterAsync(");
        var form = Body(page, "public async Task<bool> ShowRunFormAsync(");

        AssertInOrder(click, "dialog.StarterToRun is { } starter", "await LaunchStarterAsync(starter)", "await pages.PullImageAsync()");
        Assert.Contains("picker.OffersRun = pages.ChannelCapabilities.ShowsContainerRun && pages.CanOfferPullAndRun()", click, StringComparison.Ordinal);
        Assert.Contains("Interlocked.CompareExchange(ref launchInFlight, 1, 0) != 0", launch, StringComparison.Ordinal);
        Assert.Contains("Volatile.Write(ref launchInFlight, 0)", launch, StringComparison.Ordinal);
        AssertInOrder(launch,
            "pages.RunStarterLaunchAsync(starter, this, XamlRoot, pages.AppLifetimeToken)",
            "StarterLaunchPresenter.PresentAsync(");
        Assert.Contains("catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)", launch, StringComparison.Ordinal);
        foreach (var part in new[] { click, launch, form })
            Assert.DoesNotContain("RunContainerAsync", part, StringComparison.Ordinal);
        Assert.Contains("dialog?.Accepted == true", form, StringComparison.Ordinal);
    }

    // A dialog never opens over another page: a person who leaves the Images page during the pull finds step 2 when they come back.
    [Fact]
    public void StepTwoWaitsForTheImagesPageToBeOnScreenAndEndsWithTheLifetimeOfTheApp()
    {
        var page = Page;
        var shown = Body(page, "protected override void OnNavigatedTo(");
        var left = Body(page, "protected override void OnNavigatedFrom(");
        var wait = Body(page, "public Task WaitUntilVisibleAsync(");
        var mark = Body(page, "private void MarkShown()");

        Assert.Contains("MarkShown();", shown, StringComparison.Ordinal);
        Assert.Contains("isShown = false;", left, StringComparison.Ordinal);
        Assert.Contains("if (isShown)", wait, StringComparison.Ordinal);
        Assert.Contains("WaitAsync(cancellationToken)", wait, StringComparison.Ordinal);
        Assert.Contains("TaskCreationOptions.RunContinuationsAsynchronously", wait, StringComparison.Ordinal);
        Assert.Contains("isShown = true;", mark, StringComparison.Ordinal);
        Assert.Contains("shownAgain?.TrySetResult();", mark, StringComparison.Ordinal);
    }

    // What the dialog offers: Pull & run… is its first button only for a starter that keeps running, Pull only… is the second, and the
    // review that has no second step never carries a starter. Both buttons wrap their text, so no label is cut off.
    [Fact]
    public void ThePickerPassesAStarterOnlyFromPullAndRunAndBothReviewButtonsWrapTheirText()
    {
        var code = DialogCode;
        var primary = Body(code, "private void Dialog_PrimaryButtonClick(");
        var secondary = Body(code, "private void Dialog_SecondaryButtonClick(");
        var buttons = Body(code, "private void ApplyActionButtons()");
        var xaml = DialogXaml;

        Assert.Contains("StarterToRun = Accepted ? Picker.ServiceStarter : null;", primary, StringComparison.Ordinal);
        Assert.Contains("StarterToRun = null;", secondary, StringComparison.Ordinal);
        Assert.DoesNotContain("ServiceStarter", secondary, StringComparison.Ordinal);
        Assert.Contains("Picker.CanAccept(ViewModel.CheckDraft())", secondary, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = !Accepted;", secondary, StringComparison.Ordinal);
        Assert.Contains("var runs = ViewModel.HasRunningOwner && Picker.CanPullAndRun;", buttons, StringComparison.Ordinal);
        Assert.Contains("runs ? \"ImagePullAndRun\" : \"ImagePullStart\"", buttons, StringComparison.Ordinal);
        Assert.Contains("SetAutomationId(secondary, \"ImagePullStart\")", buttons, StringComparison.Ordinal);
        Assert.Contains("IsSecondaryButtonEnabled=\"{x:Bind Picker.CanReview, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("SecondaryButtonClick=\"Dialog_SecondaryButtonClick\"", xaml, StringComparison.Ordinal);
        Assert.Equal(2, Count(xaml, "<Setter Property=\"ContentTemplate\" Value=\"{StaticResource PodWinWrappedButtonContentTemplate}\" />"));
        Assert.Contains("<ContentDialog.PrimaryButtonStyle>", xaml, StringComparison.Ordinal);
        Assert.Contains("<ContentDialog.SecondaryButtonStyle>", xaml, StringComparison.Ordinal);
    }

    // A row of buttons that wraps is higher than the one line that the dialog's allowance counts, so the body is fitted again after a
    // layout pass changed it, and it gives up exactly what the row takes beyond Cancel's line.
    [Fact]
    public void TheDialogFitsItsBodyToTheRowOfButtonsThatWrapAndFitsAgainWhenTheRowChanges()
    {
        var code = DialogCode;
        var fit = Body(code, "internal void FitToWindow()");
        var extra = Body(code, "private double ButtonRowExtra()");

        Assert.Contains("DialogBodyLayout.Fit(", fit, StringComparison.Ordinal);
        Assert.Contains("ButtonRowExtra()", fit, StringComparison.Ordinal);
        Assert.Contains("GetTemplateChild(\"CloseButton\")", extra, StringComparison.Ordinal);
        Assert.Contains("\"PrimaryButton\", \"SecondaryButton\"", extra, StringComparison.Ordinal);
        Assert.Contains("highest - close.DesiredSize.Height", extra, StringComparison.Ordinal);
        Assert.Contains("GetTemplateChild(\"CommandSpace\")", code, StringComparison.Ordinal);
        Assert.Contains("row.SizeChanged += ButtonRow_SizeChanged", code, StringComparison.Ordinal);
        Assert.Contains("buttonRow.SizeChanged -= ButtonRow_SizeChanged", code, StringComparison.Ordinal);
    }

    // The banner comes after the dialog of the run, so one of them speaks at a time, and it is the only banner of a launch.
    [Fact]
    public void ALaunchShowsTheResultOfTheRunInItsDialogFirstAndThenOneBanner()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\StarterLaunchPresenter.cs").ReplaceLineEndings("\n");

        AssertInOrder(presenter,
            "ContainerRunResultDialog.PresentAsync(",
            "StarterLaunchOutcome.For(pages.Strings, result)",
            "images.Outcome.Show(banner.Report, result.Target, InventoryRefreshReads.After(banner.Refresh, readInDialog))");
        Assert.Equal(1, Count(presenter, "Outcome.Show("));
        Assert.Equal(2, Count(presenter, "pages.AppLifetimeToken.IsCancellationRequested"));
        // A read that the person made in the dialog of the run is newer than the one that the banner would report.
        Assert.Contains("readInDialog = await ContainerRunResultDialog.PresentAsync(", presenter, StringComparison.Ordinal);
    }

    // The dialog of the run hands over what the person's own reads found, so the banner that follows does not offer a read that was made.
    [Fact]
    public void TheDialogOfTheRunHandsTheBannerWhatTheReadsInItFound()
    {
        var dialog = SourceTree.Read(@"src\PodWin.App\ContainerRunResultDialog.cs").ReplaceLineEndings("\n");

        Assert.Contains("public static async Task<InventoryRefresh> PresentAsync(", dialog, StringComparison.Ordinal);
        AssertInOrder(dialog,
            "var readHere = InventoryRefresh.NotRun;",
            "var refresh = await pages.RefreshResultAsync(target);",
            "readHere = InventoryRefreshReads.After(readHere, refresh);",
            "ContentDialogPresenter.ShowAsync(dialog, ContentDialogPresentationKind.Result, cancellationToken);",
            "return readHere;");
    }

    // The words of a starter are not translated, so the form shows what a folder holds on a line of its own, above the sentence of the app.
    [Fact]
    public void TheFormShowsWhatAFolderHoldsOnALineOfItsOwnAboveTheSentenceThatSaysItIsOptional()
    {
        var xaml = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml").ReplaceLineEndings("\n");

        AssertInOrder(xaml,
            "Text=\"{x:Bind Purpose, Mode=OneWay}\"",
            "ContainerRunDialog.RowId('MountPurpose', Number)",
            "Text=\"{x:Bind OptionalNote, Mode=OneWay}\"");
        Assert.Contains("VisibleWithText(Purpose)", xaml, StringComparison.Ordinal);
    }

    private static void AssertInOrder(string text, params string[] parts)
    {
        var position = -1;
        foreach (var part in parts)
        {
            var found = text.IndexOf(part, StringComparison.Ordinal);
            Assert.True(found >= 0, $"Missing: {part}");
            Assert.True(found > position, $"Out of order: {part}");
            position = found;
        }
    }

    private static int Count(string text, string part) => Regex.Count(text, Regex.Escape(part));

    // The text of a member with an expression body, from its signature to the semicolon that ends it.
    private static string Expression(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = source.IndexOf(";\n", start, StringComparison.Ordinal);
        Assert.True(end > start, signature);
        return source[start..end];
    }

    // The block that follows a signature, from its first brace to the brace that closes it.
    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[open..(index + 1)];
        }
        throw new InvalidOperationException($"No end of the block that follows {signature}.");
    }
}
