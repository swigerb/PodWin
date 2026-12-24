using System.Xml.Linq;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>Every load, pull, run and removal shows two results: what it did, and whether the list was read again.</summary>
public sealed class OperationOutcomeTests
{
    private static readonly IUiStrings strings = LocalizationTests.English;
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string containerId = new('a', 64);
    private static readonly string networkId = new('c', 64);
    private static readonly string firstImage = "sha256:" + new string('1', 64);
    private static readonly string secondImage = "sha256:" + new string('2', 64);
    private const string runtimeText = "private runtime output";

    /// <param name="Results">What this flow can report. The runtime can't produce the others.</param>
    /// <param name="CanSkipRead">Whether a result can come without any read of the list after it.</param>
    private sealed record Flow(
        string Succeeded, string Failed, OperationResult[] Results,
        Func<OperationResult, InventoryRefresh, Task<OutcomeBannerViewModel>> RunAsync, bool CanSkipRead = false);

    private static readonly OperationResult[] mutationResults =
        [OperationResult.NotStarted, OperationResult.Succeeded, OperationResult.Failed, OperationResult.Unknown];

    private static readonly Dictionary<string, Flow> flows = new()
    {
        ["Load"] = new("Archive loaded", "Archive not loaded",
            [OperationResult.Succeeded, OperationResult.Canceled, OperationResult.Failed], LoadAsync, CanSkipRead: true),
        ["Pull"] = new("Image pulled", "Image not pulled",
            [OperationResult.Succeeded, OperationResult.Canceled, OperationResult.Failed, OperationResult.Unknown], PullAsync,
            CanSkipRead: true),
        ["Run"] = new("Container is running", "Container could not be created",
            [.. mutationResults, OperationResult.NeedsAttention], RunContainerAsync, CanSkipRead: true),
        ["Start"] = new("Container started", "Container not started",
            [.. mutationResults, OperationResult.NeedsAttention], (result, refresh) => ContainerAsync(ContainerMutationAction.Start, result, refresh)),
        ["Stop"] = new("Container stopped", "Container not stopped", mutationResults,
            (result, refresh) => ContainerAsync(ContainerMutationAction.Stop, result, refresh)),
        ["Restart"] = new("Container restarted", "Container not restarted", mutationResults,
            (result, refresh) => ContainerAsync(ContainerMutationAction.Restart, result, refresh)),
        ["DeleteContainer"] = new("Container deleted", "Container not deleted", mutationResults,
            (result, refresh) => ContainerAsync(ContainerMutationAction.Delete, result, refresh)),
        ["RemoveImage"] = new("Image removed", "Image not removed", mutationResults,
            (result, refresh) => RemoveImagesAsync(prune: false, result, refresh)),
        ["RemoveUnusedImages"] = new("2 images removed", "Images not removed",
            [.. mutationResults, OperationResult.NeedsAttention], (result, refresh) => RemoveImagesAsync(prune: true, result, refresh)),
        ["DeleteVolume"] = new("Volume deleted", "Volume not deleted", mutationResults, DeleteVolumeAsync),
        ["DeleteNetwork"] = new("Network deleted", "Network not deleted", mutationResults, DeleteNetworkAsync)
    };

    public static TheoryData<string, OperationResult, InventoryRefresh> Combinations()
    {
        var data = new TheoryData<string, OperationResult, InventoryRefresh>();
        foreach (var (name, flow) in flows)
            foreach (var result in flow.Results)
                foreach (var refresh in Enum.GetValues<InventoryRefresh>())
                    // Most flows read before they show a result. Three can come without a read: a pull leaves it to the
                    // user, a load stops before WSLc was asked or loses its session, and a run skips it when the window closes.
                    if (refresh != InventoryRefresh.NotRun || flow.CanSkipRead)
                        data.Add(name, result, refresh);
        return data;
    }

    private static OutcomeSeverity ExpectedSeverity(OperationResult result, InventoryRefresh refresh) => result switch
    {
        OperationResult.NotStarted => OutcomeSeverity.Informational,
        OperationResult.Succeeded => refresh == InventoryRefresh.Failed ? OutcomeSeverity.Warning : OutcomeSeverity.Success,
        OperationResult.Failed => OutcomeSeverity.Error,
        _ => OutcomeSeverity.Warning
    };

    [Theory]
    [MemberData(nameof(Combinations))]
    public async Task EveryFlowShowsBothResults(string name, OperationResult result, InventoryRefresh refresh)
    {
        var flow = flows[name];
        var outcome = await flow.RunAsync(result, refresh);
        var text = outcome.Title + "\n" + outcome.Message;

        Assert.True(outcome.IsOpen);
        Assert.Equal(ExpectedSeverity(result, refresh), outcome.Severity);
        Assert.Equal(result != OperationResult.NotStarted && refresh != InventoryRefresh.Succeeded, outcome.OffersRefresh);
        Assert.DoesNotContain(runtimeText, text, StringComparison.Ordinal);
        Assert.Equal(session, outcome.Session);

        if (result == OperationResult.Succeeded)
            Assert.Equal(refresh == InventoryRefresh.Failed
                ? flow.Succeeded + ". Inventory refresh failed." : flow.Succeeded, outcome.Title);
        else
            Assert.False(outcome.Title.StartsWith(flow.Succeeded, StringComparison.Ordinal), outcome.Title);
        if (result == OperationResult.Failed)
            Assert.Equal(flow.Failed, outcome.Title);
        if (result == OperationResult.Unknown)
            foreach (var invitation in new[] { "try again", "retry", "repeat", "once more" })
                Assert.DoesNotContain(invitation, text, StringComparison.OrdinalIgnoreCase);
        if (result == OperationResult.NotStarted)
            Assert.DoesNotContain("refresh", text, StringComparison.OrdinalIgnoreCase);
        else
            Assert.Contains(refresh == InventoryRefresh.Succeeded
                ? "Inventory refreshed." : "Refresh inventory to see the current list.", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOperationResultIsUsedByAFlow() =>
        Assert.Equal(Enum.GetValues<OperationResult>().Order(), flows.Values.SelectMany(flow => flow.Results).Distinct().Order());

    // ---- The banner

    private static OutcomeBannerViewModel Banner() => Connected(new(strings));

    private static OutcomeBannerViewModel Connected(OutcomeBannerViewModel outcome)
    {
        outcome.SetConnectedSession(session);
        return outcome;
    }

    private static DateTimeOffset Later(int seconds = 1) => DateTimeOffset.UtcNow.AddSeconds(seconds);

    [Fact]
    public void ListenersHearEachResultOnceAndEveryFailedRefresh()
    {
        var outcome = Banner();
        var announced = new List<string>();
        outcome.OpenResultChanged += (_, _) => announced.Add(outcome.Title);

        // The bar announces that it opened, so the model must not add a second announcement.
        outcome.Show(new(OperationResult.Succeeded, "Archive loaded"), session, InventoryRefresh.Failed);
        Assert.Empty(announced);

        // The user asked for this read, so its failure is said again although the text is the same.
        outcome.NoteRefreshFailed(session);
        outcome.NoteRefreshed(session, Later());
        Assert.Equal(["Archive loaded. Inventory refresh failed.", "Archive loaded"], announced);

        outcome.SetConnectedSession(null);
        outcome.NoteRefreshed(session, Later(2));
        outcome.NoteRefreshFailed(session);
        Assert.Equal(2, announced.Count);
    }

    [Fact]
    public void ALaterFailedReadDoesNotUndoAConfirmedResult()
    {
        var outcome = Banner();
        outcome.Show(new(OperationResult.Succeeded, "Volume deleted"), session, InventoryRefresh.Succeeded);

        outcome.NoteRefreshFailed(session);

        Assert.Equal(new(OutcomeSeverity.Success, "Volume deleted", "Inventory refreshed.", false), outcome.Current);
    }

    [Fact]
    public void OnlyAReadOfTheResultsOwnSessionConfirmsItOrBlamesIt()
    {
        var other = new RuntimeSession(71, "PodWin");
        var outcome = Banner();
        outcome.Show(new(OperationResult.Succeeded, "Image pulled"), session);
        var announced = 0;
        outcome.OpenResultChanged += (_, _) => announced++;
        var unread = new OutcomePresentation(OutcomeSeverity.Success, "Image pulled", "Refresh inventory to see the current list.", true);

        // Another session has the same name but isn't the one that was changed, and a read that names no session
        // can't be placed anywhere.
        outcome.NoteRefreshFailed(other);
        outcome.NoteRefreshed(other, Later());
        outcome.NoteRefreshFailed(null);
        outcome.NoteRefreshed(null, Later());
        Assert.Equal(unread, outcome.Current);
        Assert.Equal(0, announced);

        outcome.NoteRefreshFailed(session);
        Assert.Equal(OutcomeSeverity.Warning, outcome.Severity);
        outcome.NoteRefreshed(session, Later(2));
        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Inventory refreshed.", false), outcome.Current);
        Assert.Equal(2, announced);
    }

    [Fact]
    public void OnlyTheReadThatSettlesAResultSaysSo()
    {
        var other = new RuntimeSession(71, "PodWin");
        var outcome = Banner();
        outcome.Show(new(OperationResult.Succeeded, "Archive loaded"), session, InventoryRefresh.Failed);

        // A read of another session, a read that names none and a read that is not newer than the result prove nothing.
        Assert.False(outcome.NoteRefreshed(other, Later()));
        Assert.False(outcome.NoteRefreshed(null, Later()));
        Assert.False(outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddMinutes(-5)));

        // The first newer read of its own session settles it, and a read after that settles nothing.
        Assert.True(outcome.NoteRefreshed(session, Later(2)));
        Assert.False(outcome.NoteRefreshed(session, Later(3)));

        // A result whose own read worked has nothing left to settle.
        outcome.Show(new(OperationResult.Succeeded, "Archive loaded"), session, InventoryRefresh.Succeeded);
        Assert.False(outcome.NoteRefreshed(session, Later(4)));
    }

    [Fact]
    public void TheStaleNoticeStepsAsideOnlyWhileTheBannerOffersTheRefresh()
    {
        var containers = new ContainersViewModel(strings);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply([Container("running")], DateTimeOffset.UtcNow);
        containers.Outcome.Show(new(OperationResult.Succeeded, "Container stopped"), session);
        var notified = 0;
        containers.PropertyChanged += (_, args) => notified += args.PropertyName == nameof(containers.IsStaleNoticeVisible) ? 1 : 0;

        containers.Invalidate();
        Assert.True(containers.IsSnapshotStale);
        Assert.False(containers.IsStaleNoticeVisible);
        Assert.Equal("Container stopped. Inventory refresh failed.", containers.Outcome.Title);

        containers.Outcome.Dismiss();
        Assert.True(containers.IsStaleNoticeVisible);
        Assert.True(notified >= 2);

        // A stopped session is news that the banner doesn't have.
        containers.Outcome.Show(new(OperationResult.Succeeded, "Container stopped"), session, InventoryRefresh.Failed);
        containers.MarkSessionStopped(DateTimeOffset.UtcNow);
        Assert.True(containers.IsStaleNoticeVisible);
    }

    [Fact]
    public async Task ImagesHearsEveryFailedReadOfTheSharedList()
    {
        var containers = new ContainersViewModel(strings);
        var images = new ImagesViewModel(strings, containers);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply([Container("running")], DateTimeOffset.UtcNow);
        Connected(images.Outcome).Show(new(OperationResult.Succeeded, "Image pulled"), session);
        var announced = 0;
        images.Outcome.OpenResultChanged += (_, _) => announced++;

        containers.Invalidate(InventoryStaleReason.ImagePull);
        Assert.Equal(OutcomeSeverity.Success, images.Outcome.Severity);
        // Refresh runs with CanRefresh off, and a failed read keeps the last list.
        for (var read = 0; read < 2; read++)
        {
            containers.CanRefresh = images.CanRefresh = false;
            await Assert.ThrowsAsync<IOException>(() =>
                containers.ReadInventoryAsync(_ => Task.FromException<Inventory>(new IOException()), default));
            containers.CanRefresh = images.CanRefresh = true;
        }

        Assert.Equal("Image pulled. Inventory refresh failed.", images.Outcome.Title);
        Assert.Equal(2, announced);
    }

    [Fact]
    public void AFailedConnectToAnotherSessionDoesNotBlameTheResultsOfTheFirst()
    {
        var other = new RuntimeSession(69, "UI smoke");
        var containers = new ContainersViewModel(strings);
        var images = new ImagesViewModel(strings, containers);
        var snapshot = new Inventory([Container("running")], [], DateTimeOffset.UtcNow);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply(snapshot.Containers, snapshot.CapturedAt);
        images.SetMutationContext(snapshot, session, capabilities);
        images.Apply(snapshot.Images, snapshot.Containers, snapshot.CapturedAt);
        images.Outcome.Show(new(OperationResult.Succeeded, "Image pulled"), session);
        containers.Outcome.Show(new(OperationResult.Succeeded, "Container stopped"), session);

        // Switching sessions clears the connection while the app is busy, and then reads the other session.
        containers.CanRefresh = images.CanRefresh = false;
        containers.Apply(null);
        containers.SetMutationContext(null, null, null);
        images.Apply(null);
        containers.Invalidate(InventoryStaleReason.ReadFailed, other);

        foreach (var (outcome, title) in new[] { (images.Outcome, "Image pulled"), (containers.Outcome, "Container stopped") })
        {
            Assert.Equal(title, outcome.Title);
            Assert.Equal("Connect to PodWin again to see the current list.", outcome.Message);
            Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
        }

        // A failed read of the result's own session is still its failure.
        containers.Invalidate(InventoryStaleReason.ReadFailed, session);
        Assert.Equal("Image pulled. Inventory refresh failed.", images.Outcome.Title);
        Assert.Equal("Container stopped. Inventory refresh failed.", containers.Outcome.Title);
    }

    [Fact]
    public void TheFooterBlamesTheReadAndNeverTheOperation()
    {
        var snapshot = new Inventory([], [], DateTimeOffset.Now);
        var status = new SessionStatusSummary("Connected", "Connected", SessionStatusTone.Caution, "", SessionStatusPrimaryAction.None);
        var text = ShellFooterText.Compose(
            status, snapshot, ContainerInventoryState.Stale, strings, InventoryStaleReason.ReadFailed);
        Assert.EndsWith("The last refresh failed.", text, StringComparison.Ordinal);

        foreach (var (locale, word) in new[]
                 {
                     ("en-US", "operation"), ("de-DE", "Operation"), ("de-DE", "Vorgang"), ("es-ES", "operación"),
                     ("fr-FR", "opération"), ("ja-JP", "操作")
                 })
            Assert.DoesNotContain(word, Resources(locale)["ShellSnapshotStale"], StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageNamesBothResultsAndTheTarget(string locale)
    {
        var table = Resources(locale);
        var local = new ResourceStrings(key => table[key]);
        var loaded = new OperationReport(OperationResult.Succeeded, table["ImageLoadSucceeded"]);

        var failedRead = OutcomeRule.Present(local, loaded, InventoryRefresh.Failed);
        Assert.StartsWith(table["ImageLoadSucceeded"], failedRead.Title, StringComparison.Ordinal);
        Assert.True(failedRead.Title.Length > table["ImageLoadSucceeded"].Length + 5);
        Assert.Contains("PodWin", OutcomeRule.Present(local, loaded, InventoryRefresh.NotRun, reconnectTo: "PodWin").Message,
            StringComparison.Ordinal);
        Assert.Contains("smoke-web", OperationReport.Unknown(local, "smoke-web").Detail, StringComparison.Ordinal);
        Assert.Contains("smoke-web", OperationReport.Failed(local, "ContainersDeleteFailed", "smoke-web").Detail, StringComparison.Ordinal);
        // Titles are joined into sentences, so none of them may end like one.
        foreach (var key in table.Keys.Where(key => key.StartsWith("Containers", StringComparison.Ordinal) ||
                     key.StartsWith("Volumes", StringComparison.Ordinal) || key.StartsWith("Networks", StringComparison.Ordinal) ||
                     key is "ImageLoadSucceeded" or "ImagePullOutcomeSucceededTitle" or "ContainerRunOutcomeRunningTitle" ||
                     key.StartsWith("ImagesRemoveSucceeded", StringComparison.Ordinal))
                     .Where(key => key.EndsWith("Succeeded", StringComparison.Ordinal) || key.EndsWith("SucceededOne", StringComparison.Ordinal) ||
                         key.EndsWith("Title", StringComparison.Ordinal) && key.StartsWith("Image", StringComparison.Ordinal)))
            Assert.DoesNotMatch(@"[.。]$", table[key]);
    }

    [Fact]
    public void TheRefreshButtonReadsOneSessionAndRepeatsNothing()
    {
        var window = SourceTree.Read(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs")).ReplaceLineEndings("\n");
        var start = window.IndexOf("    // \"Refresh inventory\" in a result banner.", StringComparison.Ordinal);
        var end = window.IndexOf("    private async Task<bool> MutateContainerAsync(", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var reads = window[start..end];

        Assert.Contains("() => connectedSession == session, token", reads, StringComparison.Ordinal);
        Assert.Contains("if (connectedSession != session)\n            return;", reads, StringComparison.Ordinal);
        foreach (var mutation in new[] { "LoadImageAsync", "PullImageAsync", "RunContainerAsync", "MutateContainer", "Remove", "Delete" })
            Assert.DoesNotContain(mutation, reads, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBarLetsALongWordWrapInsteadOfCuttingItOff()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        var start = code.IndexOf("    private void WrapLongWords()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var wrap = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        var apply = code[code.IndexOf("    private void Apply()", StringComparison.Ordinal)..];
        apply = apply[..apply.IndexOf("\n    }\n", StringComparison.Ordinal)];

        // InfoBar's template breaks its title and message only between words, so a 64-character container ID is cut off
        // at the edge although UI Automation reads all of it. Both parts must let a word that doesn't fit wrap anywhere.
        Assert.Contains("Bar.ApplyTemplate();", wrap, StringComparison.Ordinal);
        Assert.Contains("text.Name is \"Title\" or \"Message\"", wrap, StringComparison.Ordinal);
        Assert.Contains("text.TextWrapping = TextWrapping.Wrap;", wrap, StringComparison.Ordinal);
        Assert.Contains("wrapsLongWords = wrapped == 2;", wrap, StringComparison.Ordinal);
        // The parts exist once the bar is shown, or once its template is applied later.
        Assert.True(apply.IndexOf("Visibility = Visibility.Visible;", StringComparison.Ordinal) <
            apply.IndexOf("WrapLongWords();", StringComparison.Ordinal));
        Assert.Contains("Bar.Loaded += (_, _) => WrapLongWords();", code, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBarShowsItselfWholeAndKeepsCheckingWhileThePageAroundItSettles()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        string Method(string signature)
        {
            var start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            return code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        }
        var apply = Method("    private void Apply()");
        var startReveal = Method("    private void StartReveal()");
        var stopReveal = Method("    private void StopReveal()");
        var tick = Method("    private void RevealTimer_Tick(");
        var once = Method("    private void RevealOnce(");
        var watch = Method("    private void WatchInput(");
        var unwatch = Method("    private void UnwatchInput()");

        // StartBringIntoView() without options animates the view, and an animation ends where the layout was when it began.
        // Other scrolls that follow it, such as focus returning to the toolbar, replace it. The About reveal left it too.
        Assert.DoesNotContain("StartBringIntoView", code, StringComparison.Ordinal);
        Assert.Contains("ScrollRevealOffset.CalculateWhole(", once, StringComparison.Ordinal);
        Assert.Contains("viewer.ChangeView(null, requested, null, disableAnimation: true);", once, StringComparison.Ordinal);
        // The buttons that made the result are shown with it when both fit.
        Assert.Contains("var buttons = ButtonsTop(content);", once, StringComparison.Ordinal);
        Assert.Contains("viewer.ScrollableHeight, buttons);", once, StringComparison.Ordinal);

        // It checks from the first layout on and every few frames after. How long it does is the window's to say
        // (RevealWindow): at least its minimum, and on after that while the layout still changes. Any change to the open
        // result that shows gets a fresh window, however long ago the result opened.
        var interval = System.Text.RegularExpressions.Regex.Match(code, @"revealInterval = TimeSpan\.FromMilliseconds\((\d+)\)");
        Assert.InRange(int.Parse(interval.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 16, 100);
        Assert.DoesNotContain("Stopwatch", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Elapsed", code, StringComparison.Ordinal);
        Assert.Contains("revealTimer.Interval = revealInterval;", startReveal, StringComparison.Ordinal);
        Assert.Contains("revealWindow = new();", startReveal, StringComparison.Ordinal);
        // Each look tells the window what the layout looked like, and each tick looks first and asks the window after it.
        // The window ends the checks when it says so and when the result closed. A window that ran out pays the reveal
        // only if the bar was on screen for it, and a result that closed pays it in any case.
        Assert.Contains(
            "revealWindow?.Saw(\n            new(viewer.ExtentHeight, viewer.ViewportHeight, top, Bar.ActualHeight, buttons), scrolled: offset is not null);",
            once, StringComparison.Ordinal);
        Assert.True(tick.IndexOf("RevealOnce(settleLayout: false);", StringComparison.Ordinal) <
            tick.IndexOf("if (revealWindow?.IsOver() == true)", StringComparison.Ordinal));
        Assert.Contains("if (!Bar.IsOpen)\n            {\n                EndReveal();", tick, StringComparison.Ordinal);
        Assert.Contains("pendingReveal.WindowRanOut(IsLoaded);", tick, StringComparison.Ordinal);
        Assert.Contains("RevealOnce(settleLayout: true)", startReveal, StringComparison.Ordinal);
        Assert.Contains("Bar.IsOpen = true;\n        StartReveal();", apply, StringComparison.Ordinal);
        Assert.Contains("EndReveal();\n            reportedSpace = null;\n            Bar.IsOpen = false;", apply,
            StringComparison.Ordinal);

        // Work that was queued for a window that has ended must not scroll the person's view.
        Assert.Contains("if (generation == revealGeneration)", startReveal, StringComparison.Ordinal);
        Assert.Contains("revealGeneration++;", stopReveal, StringComparison.Ordinal);
        Assert.Contains("revealWindow = null;", stopReveal, StringComparison.Ordinal);
        Assert.Contains("revealLook = null;", stopReveal, StringComparison.Ordinal);
        Assert.Contains("UnwatchInput();", stopReveal, StringComparison.Ordinal);

        // Whoever scrolls, clicks or types in the viewer has taken over, handled or not. WinUI removes a routed handler by
        // the COM object that it was given, and every new delegate is a new COM object, so the delegates that are added
        // are fields and the same ones are removed. A pan or assistive technology that scrolls sends none of these.
        Assert.DoesNotContain("new PointerEventHandler(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new KeyEventHandler(", code, StringComparison.Ordinal);
        Assert.Contains("private readonly PointerEventHandler revealPointerInput;", code, StringComparison.Ordinal);
        Assert.Contains("private readonly KeyEventHandler revealKeyInput;", code, StringComparison.Ordinal);
        Assert.Contains("revealPointerInput = RevealInput;\n        revealKeyInput = RevealInput;\n        InitializeComponent();", code, StringComparison.Ordinal);
        foreach (var (input, handler) in new[]
                 {
                     ("PointerPressedEvent", "revealPointerInput"), ("PointerWheelChangedEvent", "revealPointerInput"),
                     ("KeyDownEvent", "revealKeyInput")
                 })
        {
            Assert.Contains($"viewer.AddHandler({input}, {handler}, true);", watch, StringComparison.Ordinal);
            Assert.Contains($"viewer.RemoveHandler({input}, {handler});", unwatch, StringComparison.Ordinal);
        }
        Assert.Contains("private void RevealInput(object sender, RoutedEventArgs e)\n    {", code, StringComparison.Ordinal);

        // A view that moved without the bar, the page or focus is the person's, so the window ends. The page's own
        // changes move the view too, and the window is there to correct those. WinUI scrolls the element that gets focus into
        // view when its layout next runs, so a scroll is the page's for a moment after the window began and after a look
        // that found the focus elsewhere.
        Assert.Contains("ScrollRevealGuard.IsForeignScroll(", once, StringComparison.Ordinal);
        Assert.Contains("viewer.VerticalOffset, look.Offset, look.Requested,", once, StringComparison.Ordinal);
        Assert.Contains("pageChanged: Math.Abs(viewer.ExtentHeight - look.Extent) >= 0.5 ||", once, StringComparison.Ordinal);
        Assert.Contains("Math.Abs(viewer.ViewportHeight - look.Viewport) >= 0.5,", once, StringComparison.Ordinal);
        Assert.Contains("focusMoved: revealWindow?.FocusScrollMayStillCome() == true", once, StringComparison.Ordinal);
        Assert.Contains(
            "if (revealLook is { } previous && !ReferenceEquals(focus, previous.Focus))\n            revealWindow?.FocusMoved();",
            once, StringComparison.Ordinal);
        Assert.True(once.IndexOf("revealWindow?.FocusMoved();", StringComparison.Ordinal) <
            once.IndexOf("IsForeignScroll(", StringComparison.Ordinal));
        Assert.True(once.IndexOf("TakeOver();", once.IndexOf("IsForeignScroll(", StringComparison.Ordinal), StringComparison.Ordinal) <
            once.IndexOf("ChangeView(", StringComparison.Ordinal));
        Assert.Contains("revealLook = new(viewer.VerticalOffset, offset, viewer.ExtentHeight, viewer.ViewportHeight, focus);",
            once, StringComparison.Ordinal);

        // Focus stays where it is.
        Assert.DoesNotContain("Focus(", once + startReveal + tick, StringComparison.Ordinal);
    }

    // The toolbar wraps with the width of the page and the length of its labels, so the buttons that made a result are on
    // the last line only in some languages and sizes. The bar shows the result with the first line that holds one of the
    // buttons that it was given, and with the last line where none of them is shown.
    [Fact]
    public void TheButtonsThatMadeTheResultAreFoundWhereTheToolbarPutThemAndNotOnItsLastLine()
    {
        var bar = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        var row = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "WrapRow.cs")).ReplaceLineEndings("\n");
        var start = bar.IndexOf("    private double? ButtonsTop(UIElement content) =>", StringComparison.Ordinal);
        Assert.True(start > 0);
        var buttonsTop = bar[start..bar.IndexOf("\n    private ScrollViewer? FindViewer()", start, StringComparison.Ordinal)];

        Assert.Contains("public IReadOnlyCollection<UIElement> RevealButtons { get; set; } = [];", bar, StringComparison.Ordinal);
        Assert.Contains("(toolbar.FirstLineTopOf(RevealButtons) ?? toolbar.LastLineTop) is { } line", buttonsTop, StringComparison.Ordinal);
        Assert.DoesNotContain("LastLineTop: { } line", buttonsTop, StringComparison.Ordinal);
        // The row says where each line starts as it arranges them, and finds the line by the rule that the tests cover.
        Assert.Contains("lineTops.Clear();", row, StringComparison.Ordinal);
        Assert.Contains("lastLine = top;\n            lineTops.Add(top);", row, StringComparison.Ordinal);
        Assert.Contains("WrapLayout.FirstLineTop(", row, StringComparison.Ordinal);
        Assert.Contains("public double? FirstLineTopOf(IReadOnlyCollection<UIElement> elements)", row, StringComparison.Ordinal);
    }

    // ---- The flows, driven through the real view models with injected results

    private static async Task<OutcomeBannerViewModel> LoadAsync(OperationResult result, InventoryRefresh refresh)
    {
        var outcome = Banner();
        // The list is read only after WSLc was asked to load. A load that stopped before that has no read to show, and a
        // load that finished can still lose its session before the read starts.
        var dispatched = refresh != InventoryRefresh.NotRun || result == OperationResult.Succeeded;
        var reads = 0;
        await new ImageLoadViewModel(strings, outcome).RunAsync(session, (_, _) => Task.FromResult(new ImageLoadResult(
                result switch
                {
                    OperationResult.Succeeded => ImageLoadOutcome.Succeeded,
                    OperationResult.Canceled => ImageLoadOutcome.Canceled,
                    _ => ImageLoadOutcome.Failed
                }, ImageLoadRefusal.None, ArchiveStageFailure.None, null, new(ArchiveCleanupState.Succeeded), dispatched)),
            _ =>
            {
                reads++;
                return refresh == InventoryRefresh.Failed
                    ? throw new IOException(runtimeText) : Task.FromResult(new ImageLoadRefresh(refresh));
            }, default);
        Assert.Equal(dispatched ? 1 : 0, reads);
        return outcome;
    }

    private static async Task<OutcomeBannerViewModel> PullAsync(OperationResult result, InventoryRefresh refresh)
    {
        var outcome = Banner();
        var pull = new ImagePullViewModel(strings, outcome) { Reference = "alpine" };
        await pull.RunAsync(session, (_, token) =>
        {
            switch (result)
            {
                case OperationResult.Succeeded:
                    return Task.CompletedTask;
                case OperationResult.Canceled:
                    pull.CancelCommand.Execute(null);
                    return Task.FromCanceled(token);
                case OperationResult.Unknown:
                    return Task.FromException(new TimeoutException(runtimeText));
                default:
                    return Task.FromException(new InvalidOperationException(runtimeText));
            }
        }, default);
        if (refresh == InventoryRefresh.Succeeded)
            outcome.NoteRefreshed(session, Later());
        else if (refresh == InventoryRefresh.Failed)
            outcome.NoteRefreshFailed(session);
        return outcome;
    }

    private static Task<OutcomeBannerViewModel> RunContainerAsync(OperationResult result, InventoryRefresh refresh)
    {
        var outcome = Banner();
        outcome.Show(ContainerRunOutcomePresenter.Report(strings, new(result switch
        {
            OperationResult.NotStarted => OrdinaryContainerRunOutcome.Refused,
            OperationResult.Succeeded => OrdinaryContainerRunOutcome.Running,
            OperationResult.NeedsAttention => OrdinaryContainerRunOutcome.ExitedQuickly,
            OperationResult.Failed => OrdinaryContainerRunOutcome.CreateFailed,
            _ => OrdinaryContainerRunOutcome.Unknown
        }, OrdinaryContainerRunFailure.Unclassified, null, null, null)), session, ContainerRunOutcomePresenter.Refresh(refresh switch
        {
            InventoryRefresh.Succeeded => ContainerRunPostRun.Refreshed,
            InventoryRefresh.Failed => ContainerRunPostRun.RefreshFailed,
            _ => ContainerRunPostRun.Skipped
        }));
        return Task.FromResult(outcome);
    }

    private static ContainerSummary Container(string state) => new(containerId, "web", "nginx:latest", state, "status", "");

    private static async Task<OutcomeBannerViewModel> ContainerAsync(
        ContainerMutationAction action, OperationResult result, InventoryRefresh refresh)
    {
        var model = new ContainersViewModel(strings) { CanRefresh = true };
        model.SetMutationContext(session, session, capabilities);
        model.Apply([Container(action == ContainerMutationAction.Start ? "exited" : "running")], DateTimeOffset.UtcNow);
        await model.MutateAsync(
            Assert.Single(model.Items), action,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(result switch
            {
                OperationResult.Succeeded or OperationResult.NeedsAttention => ContainerLifecycleItemStatus.Succeeded,
                OperationResult.Failed => ContainerLifecycleItemStatus.Failed,
                OperationResult.NotStarted => ContainerLifecycleItemStatus.NotAttempted,
                _ => ContainerLifecycleItemStatus.Unknown
            }),
            _ => refresh == InventoryRefresh.Failed
                ? throw new IOException(runtimeText)
                : Task.FromResult(new Inventory(
                    [Container(result == OperationResult.NeedsAttention ? "exited" : "running")], [], DateTimeOffset.UtcNow)),
            default);
        // Without a read, nobody knows yet that a started container exited. The next read finds out.
        if (result == OperationResult.NeedsAttention && refresh == InventoryRefresh.Failed)
        {
            Assert.Equal("Container started. Inventory refresh failed.", model.Outcome.Title);
            model.Apply([Container("exited")], Later());
            model.Outcome.Show(new(OperationResult.NeedsAttention, model.Outcome.Title), session, InventoryRefresh.Failed);
        }
        Assert.Equal("", model.ContainerActionStatus);
        return model.Outcome;
    }

    private static async Task<OutcomeBannerViewModel> RemoveImagesAsync(
        bool prune, OperationResult result, InventoryRefresh refresh)
    {
        var tag = prune ? "<none>" : "latest";
        var inventory = new Inventory([],
            prune
                ? [new(firstImage, "<none>", tag, "1 MB"), new(secondImage, "<none>", tag, "1 MB")]
                : [new(firstImage, "nginx", tag, "1 MB")], DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(strings) { CanRefresh = true };
        model.SetMutationContext(inventory, session, capabilities);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        await model.MutateAsync(
            prune ? null : Assert.Single(model.Items), session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (plan, _) => Task.FromResult(new ImageMutationExecutionResult(plan.Targets.Select((target, index) =>
                new ImageMutationItemResult(target.ImageId, result switch
                {
                    OperationResult.Succeeded => ImageMutationItemStatus.Succeeded,
                    OperationResult.NeedsAttention => index == 0 ? ImageMutationItemStatus.Succeeded : ImageMutationItemStatus.Failed,
                    OperationResult.Failed => ImageMutationItemStatus.Failed,
                    OperationResult.NotStarted => ImageMutationItemStatus.NotAttempted,
                    _ => ImageMutationItemStatus.Unknown
                }, runtimeText)).ToArray(), false)),
            _ => refresh == InventoryRefresh.Failed ? throw new IOException(runtimeText) : Task.FromResult(inventory),
            default);
        return model.Outcome;
    }

    private static async Task<OutcomeBannerViewModel> DeleteVolumeAsync(OperationResult result, InventoryRefresh refresh)
    {
        var volume = new VolumeSummary
        {
            Availability = "", Driver = "local", Group = "", Labels = "", Links = "", Mountpoint = "/data",
            Name = "data", Scope = "local", Size = "1 GB", Status = ""
        };
        var inventory = new VolumeInventory(session, [new(volume, 0)], DateTimeOffset.UtcNow, null);
        var model = new VolumesViewModel(strings);
        model.SetSessionConnected(true, session);
        // The app builds the rows during a read, so CanRefresh is off, and it stays off for the whole deletion.
        model.CanRefresh = false;
        model.Apply(inventory, capabilities);
        var deleted = await model.DeleteAsync(
            Assert.Single(model.Items), (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult([new("data", result switch
            {
                OperationResult.Succeeded => VolumeMutationItemStatus.Succeeded,
                OperationResult.Failed => VolumeMutationItemStatus.Failed,
                OperationResult.NotStarted => VolumeMutationItemStatus.NotAttempted,
                _ => VolumeMutationItemStatus.Unknown
            }, runtimeText)], false)),
            _ => refresh == InventoryRefresh.Failed ? throw new IOException(runtimeText) : Task.FromResult(inventory),
            capabilities, default);
        model.CanRefresh = true;
        Assert.Equal(result == OperationResult.Succeeded && refresh == InventoryRefresh.Succeeded, deleted);
        return model.Outcome;
    }

    private static async Task<OutcomeBannerViewModel> DeleteNetworkAsync(OperationResult result, InventoryRefresh refresh)
    {
        var network = WslcJson.ParseNetworkInspect($$"""
            [{"Id":"{{networkId}}","Name":"podwin-empty","Created":"2026-01-01T00:00:00Z","Driver":"bridge","Scope":"local",
              "EnableIPv4":true,"EnableIPv6":false,"Internal":false,"Attachable":false,"Ingress":false,"ConfigOnly":false,
              "ConfigFrom":{"Network":""},"IPAM":{"Driver":"default","Config":[],"Options":{} },"Options":{},"Labels":{},
              "Containers":{},"Status":{} }]
            """);
        var inventory = new NetworkMutationInventory(session, [new(network, 0)]);
        var model = new NetworksViewModel(strings, new Reader(), () => true);
        model.SetSessionConnected(session);
        model.UpdateAvailability();
        model.Apply(inventory, capabilities);
        await model.DeleteAsync(
            Assert.Single(model.Items), (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(result switch
            {
                OperationResult.Succeeded => NetworkMutationStatus.Succeeded,
                OperationResult.Failed => NetworkMutationStatus.Failed,
                OperationResult.NotStarted => NetworkMutationStatus.NotAttempted,
                _ => NetworkMutationStatus.Unknown
            }, false, runtimeText)),
            _ => refresh == InventoryRefresh.Failed ? throw new IOException(runtimeText) : Task.FromResult(inventory),
            capabilities, default);
        return model.Outcome;
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target => session;
        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession target, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!, StringComparer.Ordinal);
}
