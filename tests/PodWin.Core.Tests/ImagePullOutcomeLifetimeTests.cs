using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>How long the Images banner keeps a result. Pull is the flow that never reads the list on its own.</summary>
public sealed class ImagePullOutcomeLifetimeTests
{
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);
    private static readonly ImageSummary alpine = new("sha256:" + new string('a', 64), "alpine", "latest", "8 MB");
    private static readonly DateTimeOffset start = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Apply(ImagesViewModel images, DateTimeOffset? capturedAt, params ImageSummary[] rows)
    {
        images.SetMutationContext(new([], rows, capturedAt ?? default), session, capabilities);
        images.Apply(rows, [], capturedAt);
    }

    private static async Task<(ImagesViewModel Images, ManualClock Clock)> SettledAsync(
        Func<IProgress<ImagePullProgress>, CancellationToken, Task>? operation = null)
    {
        var clock = new ManualClock(start);
        var images = new ImagesViewModel(LocalizationTests.English, null, clock);
        images.Pull.HasRunningOwner = true;
        Apply(images, start.AddSeconds(-5));
        await images.Pull.RunAsync(session, operation ?? ((_, _) => Task.CompletedTask), CancellationToken.None);
        return (images, clock);
    }

    [Fact]
    public async Task APullThatAFlowContinuesAfterShowsNoResultOfItsOwnAndStillSaysWhatItDid()
    {
        var images = new ImagesViewModel(LocalizationTests.English, null, new ManualClock(start));
        images.Pull.HasRunningOwner = true;
        Apply(images, start.AddSeconds(-5));

        var report = await images.Pull.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None, continuesOnSuccess: true);

        Assert.Equal(OperationResult.Succeeded, report.Result);
        Assert.Equal("Image pulled", report.Title);
        Assert.False(images.Outcome.IsOpen);
        Assert.False(images.Pull.IsPulling);
    }

    [Theory]
    [InlineData(false, OperationResult.Failed, OutcomeSeverity.Error)]
    [InlineData(true, OperationResult.Canceled, OutcomeSeverity.Warning)]
    public async Task APullThatDidNotFinishShowsItsOwnResultEvenWhenAFlowWouldHaveContinued(
        bool cancel, OperationResult expected, OutcomeSeverity severity)
    {
        var images = new ImagesViewModel(LocalizationTests.English, null, new ManualClock(start));
        images.Pull.HasRunningOwner = true;
        Apply(images, start.AddSeconds(-5));
        using var source = new CancellationTokenSource();

        var report = await images.Pull.RunAsync(session, async (_, token) =>
        {
            if (!cancel)
                throw new InvalidOperationException("registry rejected the reference");
            images.Pull.CancelCommand.Execute(null);
            await Task.Delay(Timeout.Infinite, token);
        }, source.Token, continuesOnSuccess: true);

        Assert.Equal(expected, report.Result);
        Assert.Equal(severity, images.Outcome.Severity);
        Assert.Equal(report.Title, images.Outcome.Title);
    }

    [Fact]
    public void TheReviewOfStepOneNamesTheStepAndSaysWhatFollowsThePullInsteadOfThatNothingStarts()
    {
        var images = new ImagesViewModel(LocalizationTests.English, null, new ManualClock(start));
        var request = new ImagePullRequest("docker.io/library/nginx:alpine");

        Assert.Equal("Step 1 of 2: Pull this image?", images.Pull.StarterConfirmationTitle);
        var starter = images.Pull.ConfirmationMessage(request, session, startsRun: true);
        var plain = images.Pull.ConfirmationMessage(request, session);

        Assert.StartsWith("Download docker.io/library/nginx:alpine into PodWin?", starter, StringComparison.Ordinal);
        Assert.Contains("asks you again, in step 2, before it creates or starts anything", starter, StringComparison.Ordinal);
        Assert.DoesNotContain("Inventory will need a refresh", starter, StringComparison.Ordinal);
        Assert.Contains("No environment will be created or started", plain, StringComparison.Ordinal);
        Assert.Equal("Pull this image?", images.Pull.ConfirmationTitle);
    }

    [Fact]
    public async Task ANewerSnapshotConfirmsTheSuccessAndTheNextOneClosesIt()
    {
        var (images, _) = await SettledAsync();
        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Refresh inventory to see the current list.", true),
            images.Outcome.Current);
        Assert.True(images.Outcome.CanReadSession);
        Assert.False(images.IsStatusVisible);

        Apply(images, start.AddSeconds(1), alpine);
        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Inventory refreshed.", false), images.Outcome.Current);

        // The same snapshot can be applied twice in one refresh. Only a later read closes the banner.
        Apply(images, start.AddSeconds(1), alpine);
        Assert.True(images.Outcome.IsOpen);

        Apply(images, start.AddSeconds(60));
        Assert.False(images.Outcome.IsOpen);
        Assert.True(images.IsStatusVisible || images.IsEmptyStateVisible);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(null)]
    public async Task ASnapshotThatIsNotNewerProvesNothing(int? seconds)
    {
        var (images, clock) = await SettledAsync();
        clock.Now = start.AddSeconds(30);

        Apply(images, seconds is { } offset ? start.AddSeconds(offset) : null);

        Assert.True(images.Outcome.OffersRefresh);
        Assert.Equal("Image pulled", images.Outcome.Title);
    }

    [Theory]
    [InlineData(false, OutcomeSeverity.Error, "Image not pulled")]
    [InlineData(true, OutcomeSeverity.Warning, "Pull canceled")]
    public async Task FailedAndCanceledResultsSurviveEveryRefresh(bool cancel, OutcomeSeverity severity, string title)
    {
        var clock = new ManualClock(start);
        var images = new ImagesViewModel(LocalizationTests.English, null, clock);
        images.Pull.HasRunningOwner = true;
        Apply(images, start.AddSeconds(-5));
        using var source = new CancellationTokenSource();
        await images.Pull.RunAsync(session, async (_, token) =>
        {
            if (!cancel)
                throw new InvalidOperationException("registry rejected the reference");
            images.Pull.CancelCommand.Execute(null);
            await Task.Delay(Timeout.Infinite, token);
        }, source.Token);

        for (var minute = 1; minute <= 3; minute++)
        {
            Apply(images, start.AddMinutes(minute), alpine);
            Assert.Equal(severity, images.Outcome.Severity);
            Assert.Equal(title, images.Outcome.Title);
            Assert.EndsWith(" Inventory refreshed.", images.Outcome.Message, StringComparison.Ordinal);
            Assert.False(images.Outcome.OffersRefresh);
        }
        images.Outcome.Dismiss();
        Assert.False(images.Outcome.IsOpen);
    }

    [Fact]
    public async Task APullInProgressIgnoresOlderResultsAndSnapshots()
    {
        var (images, _) = await SettledAsync();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = images.Pull.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), CancellationToken.None);
        var status = images.Pull.Status;
        Assert.False(images.Outcome.IsOpen);

        Apply(images, start.AddHours(1), alpine);

        Assert.True(images.Pull.IsPulling);
        Assert.Equal(status, images.Pull.Status);
        completion.SetResult();
        await pending;
        Assert.Equal("Image pulled", images.Outcome.Title);
    }

    [Fact]
    public async Task DisconnectKeepsAnUnreadResultButItCanOnlyReadItsOwnSession()
    {
        var (images, _) = await SettledAsync();

        images.Apply(null);
        Assert.Equal("Connect to PodWin again to see the current list.", images.Outcome.Message);
        Assert.False(images.Outcome.CanReadSession);

        // Another session's list says nothing about this pull.
        images.SetMutationContext(new([], [], start.AddSeconds(1)), new(71, "Other"), capabilities);
        images.Apply([alpine], [], start.AddSeconds(1));
        Assert.False(images.Outcome.IsOpen);
    }

    [Fact]
    public async Task ReconnectingToTheSameSessionConfirmsTheResult()
    {
        var (images, _) = await SettledAsync();
        images.Apply(null);

        Apply(images, start.AddSeconds(1), alpine);

        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Inventory refreshed.", false), images.Outcome.Current);
    }

    [Fact]
    public async Task DisconnectClosesAResultThatNeedsNothing()
    {
        var (images, _) = await SettledAsync();
        Apply(images, start.AddSeconds(1), alpine);

        images.Apply(null);

        Assert.False(images.Outcome.IsOpen);
    }

    // The result says that the list is out of date until a read confirms it. After that, the page has to say it again
    // when a later read fails. The app runs every read and operation with CanRefresh off.
    [Fact]
    public async Task AReadThatFailsAfterThePullWasConfirmedShowsTheStaleNotice()
    {
        var clock = new ManualClock(start);
        var containers = new ContainersViewModel(LocalizationTests.English, clock);
        var images = new ImagesViewModel(LocalizationTests.English, containers, clock);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply([], start.AddSeconds(-5));
        Apply(images, start.AddSeconds(-5));
        images.Pull.HasRunningOwner = true;

        containers.CanRefresh = images.CanRefresh = false;
        await images.Pull.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None);
        containers.CanRefresh = images.CanRefresh = true;
        Assert.True(images.Outcome.OffersRefresh);
        Assert.False(images.IsStatusVisible);

        // Refresh inventory reads once.
        containers.CanRefresh = images.CanRefresh = false;
        await containers.ReadInventoryAsync(
            _ => Task.FromResult(new Inventory([], [alpine], start.AddSeconds(1))), CancellationToken.None);
        Apply(images, start.AddSeconds(1), alpine);
        containers.CanRefresh = images.CanRefresh = true;
        var confirmed = new OutcomePresentation(OutcomeSeverity.Success, "Image pulled", "Inventory refreshed.", false);
        Assert.Equal(confirmed, images.Outcome.Current);

        // The next Refresh fails.
        containers.CanRefresh = images.CanRefresh = false;
        await Assert.ThrowsAsync<IOException>(() => containers.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(new IOException()), CancellationToken.None));
        containers.CanRefresh = images.CanRefresh = true;

        Assert.Equal(confirmed, images.Outcome.Current);
        Assert.Equal(ContainerInventoryState.Stale, images.InventoryState);
        Assert.True(images.IsStatusVisible);
        Assert.Equal(LocalizationTests.English.GetString("ImagesReadStale"), images.InventoryStatus);
    }

    // The pull reads no list, so an empty page right after it isn't a failure. It says what to do, and only a read that really
    // fails brings the title of the unavailable inventory. The pull itself runs once whatever the reads do.
    [Fact]
    public async Task APullIntoAnEmptyListAsksForARefreshUntilAReadAnswersOrReallyFails()
    {
        var clock = new ManualClock(start);
        var containers = new ContainersViewModel(LocalizationTests.English, clock);
        var images = new ImagesViewModel(LocalizationTests.English, containers, clock);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply([], start.AddSeconds(-5));
        Apply(images, start.AddSeconds(-5));
        images.Pull.HasRunningOwner = true;
        var titles = new List<string>();
        images.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImagesViewModel.EmptyStateTitle))
                titles.Add(images.EmptyStateTitle);
        };
        var pulls = await PullAsync(containers, images);

        Assert.Equal("Pulled. Refresh to show the image.", images.EmptyStateTitle);
        Assert.Equal("The pull succeeded. PodWin hasn't read the image list since then.", images.EmptyStateSubtitle);
        Assert.Equal("Pulled. Refresh to show the image.", titles[^1]);
        // The result offers the refresh, so the empty state doesn't offer the same one twice.
        Assert.True(images.Outcome.OffersRefresh);
        Assert.False(images.IsEmptyStateActionVisible);
        images.Outcome.Dismiss();
        Assert.Equal(EmptyStateActionKind.Refresh, images.EmptyStateAction);
        Assert.Equal("Refresh inventory", images.EmptyStateActionText);
        Assert.True(images.IsEmptyStateActionVisible);

        await FailReadAsync(containers, images);

        Assert.Equal("Last-known inventory unavailable", images.EmptyStateTitle);
        Assert.False(images.IsEmptyStateActionVisible);
        Assert.Equal(1, pulls());

        await containers.ReadInventoryAsync(
            _ => Task.FromResult(new Inventory([], [alpine], start.AddSeconds(1))), CancellationToken.None);
        Apply(images, start.AddSeconds(1), alpine);

        Assert.Single(images.Items);
        Assert.Equal("", images.EmptyStateTitle);
        Assert.Equal(1, pulls());
    }

    [Fact]
    public async Task APullOverOlderRowsKeepsThemAndAFilterThatHidesThemStillSaysWhatToDo()
    {
        var clock = new ManualClock(start);
        var containers = new ContainersViewModel(LocalizationTests.English, clock);
        var images = new ImagesViewModel(LocalizationTests.English, containers, clock);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply([], start.AddSeconds(-5));
        Apply(images, start.AddSeconds(-5), alpine);
        images.Pull.HasRunningOwner = true;

        var pulls = await PullAsync(containers, images);

        Assert.Single(images.Items);
        Assert.False(images.IsEmptyStateVisible);
        Assert.NotEqual("Last-known inventory unavailable", images.EmptyStateTitle);

        images.SearchText = "nothing-has-this-name";
        Assert.Empty(images.Items);
        Assert.Equal("Pulled. Refresh to show the image.", images.EmptyStateTitle);
        // The rows are hidden, not gone, so the text isn't the one of an unread list.
        Assert.NotEqual("The pull succeeded. PodWin hasn't read the image list since then.", images.EmptyStateSubtitle);
        images.SearchText = "";

        await FailReadAsync(containers, images);

        Assert.Single(images.Items);
        Assert.Equal(1, pulls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APullThatDidNotSucceedNeverSaysPulled(bool canceled)
    {
        var clock = new ManualClock(start);
        var containers = new ContainersViewModel(LocalizationTests.English, clock);
        var images = new ImagesViewModel(LocalizationTests.English, containers, clock);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply([], start.AddSeconds(-5));
        Apply(images, start.AddSeconds(-5));
        images.Pull.HasRunningOwner = true;
        _ = await PullAsync(containers, images);
        Assert.True(images.Pull.HasSucceeded);

        try
        {
            await images.Pull.RunAsync(session, (_, _) => Task.FromException(
                canceled ? new OperationCanceledException() : new IOException()), CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException) { }

        Assert.False(images.Pull.HasSucceeded);
        Assert.NotEqual("Pulled. Refresh to show the image.", images.EmptyStateTitle);
        Assert.NotEqual(EmptyStateActionKind.Refresh, images.EmptyStateAction);
    }

    // What the window does: with CanRefresh off it marks the list as out of date because of the pull, then pulls.
    private static async Task<Func<int>> PullAsync(ContainersViewModel containers, ImagesViewModel images)
    {
        var pulls = 0;
        containers.CanRefresh = images.CanRefresh = false;
        containers.Invalidate(InventoryStaleReason.ImagePull);
        await images.Pull.RunAsync(session, (_, _) =>
        {
            pulls++;
            return Task.CompletedTask;
        }, CancellationToken.None);
        containers.CanRefresh = images.CanRefresh = true;
        return () => pulls;
    }

    private static async Task FailReadAsync(ContainersViewModel containers, ImagesViewModel images)
    {
        containers.CanRefresh = images.CanRefresh = false;
        await Assert.ThrowsAsync<IOException>(() => containers.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(new IOException()), CancellationToken.None));
        containers.CanRefresh = images.CanRefresh = true;
    }

    [Fact]
    public async Task AReadThatFailsAfterTheRemovalWasConfirmedShowsTheStaleNotice()
    {
        var other = new ImageSummary("sha256:" + new string('b', 64), "nginx", "stable", "9 MB");
        var containers = new ContainersViewModel(LocalizationTests.English);
        var images = new ImagesViewModel(LocalizationTests.English, containers);
        var inventory = new Inventory([], [alpine, other], DateTimeOffset.UtcNow);
        containers.SetMutationContext(session, session, capabilities);
        containers.Apply(inventory.Containers, inventory.CapturedAt);
        images.SetMutationContext(inventory, session, capabilities);
        images.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);

        containers.CanRefresh = images.CanRefresh = false;
        await images.MutateAsync(
            Assert.Single(images.Items, row => row.Id == alpine.Id), session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (plan, _) => Task.FromResult(new ImageMutationExecutionResult(plan.Targets.Select(target =>
                new ImageMutationItemResult(target.ImageId, ImageMutationItemStatus.Succeeded, "")).ToArray(), false)),
            async token =>
            {
                var fresh = new Inventory([], [other], DateTimeOffset.UtcNow.AddSeconds(1));
                await containers.ReadInventoryAsync(_ => Task.FromResult(fresh), token);
                return fresh;
            },
            CancellationToken.None);
        containers.CanRefresh = images.CanRefresh = true;
        Assert.Equal("Image removed", images.Outcome.Title);
        Assert.EndsWith("Inventory refreshed.", images.Outcome.Message, StringComparison.Ordinal);
        Assert.False(images.Outcome.OffersRefresh);

        containers.CanRefresh = images.CanRefresh = false;
        await Assert.ThrowsAsync<IOException>(() => containers.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(new IOException()), CancellationToken.None));
        containers.CanRefresh = images.CanRefresh = true;

        Assert.Equal(ContainerInventoryState.Stale, images.InventoryState);
        Assert.True(images.IsStatusVisible);
        Assert.Equal(LocalizationTests.English.GetString("ImagesReadStale"), images.InventoryStatus);
    }

    [Fact]
    public void EveryPageShowsItsResultInTheOneSharedBar()
    {
        XNamespace controls = "using:PodWin.App.Controls";
        foreach (var page in new[] { "ContainersPage", "ImagesPage", "VolumesPage", "NetworksPage" })
        {
            var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", page + ".xaml"));
            var bar = Assert.Single(markup.Descendants(controls + "OutcomeBar"));
            Assert.Equal("{x:Bind ViewModel.Outcome, Mode=OneWay}", (string?)bar.Attribute("Outcome"));
            Assert.Equal("Outcome_RefreshRequested", (string?)bar.Attribute("RefreshRequested"));
            Assert.Equal(page[..^4] + "Outcome", (string?)bar.Attribute("OutcomeId"));
        }
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs"));
        Assert.Contains("args.Reason == InfoBarCloseReason.CloseButton", code, StringComparison.Ordinal);
        Assert.Contains("outcome?.Dismiss();", code, StringComparison.Ordinal);
    }

    [Fact]
    public void FocusMovesToRefreshInventoryOnlyIfNobodyChoseAnotherPlaceWhileTheDeleteRan()
    {
        var bar = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        var page = SourceTree.Read(Path.Combine("src", "PodWin.App", "NetworksPage.xaml.cs")).ReplaceLineEndings("\n");
        var focus = bar[bar.IndexOf("    public void FocusRefresh(", StringComparison.Ordinal)..];
        focus = focus[..focus.IndexOf("\n    });\n", StringComparison.Ordinal)];

        // The question is asked when focus would move, not when the delete ends: the callback is queued behind other work.
        Assert.Contains("public void FocusRefresh(Func<bool> isStillWanted)", focus, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueuePriority.Low", focus, StringComparison.Ordinal);
        Assert.True(focus.IndexOf("isStillWanted()", StringComparison.Ordinal) < focus.IndexOf("RefreshButton.Focus(", StringComparison.Ordinal));

        // A press or a key anywhere in the window, handled or not, is the person choosing: the title-bar search and the
        // navigation pane count too, not only this page. It is counted from the start of the delete. The same delegates
        // that were added are removed, because WinUI matches a handler by the COM object that it was given.
        Assert.Contains("root.AddHandler(UIElement.PointerPressedEvent, pointerInput, true);", page, StringComparison.Ordinal);
        Assert.Contains("root.AddHandler(UIElement.KeyDownEvent, keyInput, true);", page, StringComparison.Ordinal);
        Assert.Contains("root.RemoveHandler(UIElement.PointerPressedEvent, pointerInput);", page, StringComparison.Ordinal);
        Assert.Contains("root.RemoveHandler(UIElement.KeyDownEvent, keyInput);", page, StringComparison.Ordinal);
        Assert.Contains("XamlRoot?.Content is not { } root", page, StringComparison.Ordinal);
        Assert.Contains("Loaded += (_, _) => WatchWindowInput();", page, StringComparison.Ordinal);
        Assert.Contains("UnwatchWindowInput();", page[page.IndexOf("private void Page_Unloaded(", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.DoesNotContain("new PointerEventHandler(", page, StringComparison.Ordinal);
        Assert.DoesNotContain("new KeyEventHandler(", page, StringComparison.Ordinal);
        Assert.Contains("private void MarkInteraction(object sender, RoutedEventArgs e) => interactions++;", page, StringComparison.Ordinal);
        // Where focus is when it would move says nothing by itself: WinUI moves it when the list closes with the focused
        // row, to the title bar control or to nothing. Focus on something else outside the page does say it, for Narrator,
        // Voice Access and a click inside a popup move focus without a key or a pointer press in the window. What WinUI
        // parks is decided in one place, FocusRestorer, and the page has no rule of its own for it.
        Assert.DoesNotContain("FocusIsOutsideThePage", page, StringComparison.Ordinal);
        Assert.DoesNotContain("TitleBar", page, StringComparison.Ordinal);
        var elsewhere = page[page.IndexOf("    private bool FocusIsElsewhere() =>", StringComparison.Ordinal)..];
        elsewhere = elsewhere[..(elsewhere.IndexOf(";\n", StringComparison.Ordinal) + 1)];
        Assert.Equal(
            "    private bool FocusIsElsewhere() =>\n" +
            "        XamlRoot is { } root &&\n" +
            "        FocusManager.GetFocusedElement(root) is { } focused &&\n" +
            "        !FocusRestorer.IsParkedByWinUI(focused) &&\n" +
            "        focused is DependencyObject element &&\n" +
            "        !VisualTree.IsWithin(element, this);",
            elsewhere);
        var delete = page[page.IndexOf("private async void Delete_Click(", StringComparison.Ordinal)..];
        delete = delete[..delete.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(delete.IndexOf("var before = interactions;", StringComparison.Ordinal) <
            delete.IndexOf("await pages.DeleteNetworkAsync(", StringComparison.Ordinal));
        // Both are asked when focus would move, inside the callback that the bar runs as late work.
        Assert.Contains(
            "NetworksOutcomeBar.FocusRefresh(() => OutcomeFocus.ShouldMoveToRefresh(\n" +
            "                before, interactions, XamlRoot is { } root && ContentDialogPresenter.IsShowing(root), FocusIsElsewhere()));",
            delete, StringComparison.Ordinal);
    }

    // One rule says that WinUI parked focus: the title bar control itself, nothing, or the log button after the page. Anywhere else is a person's choice.
    [Fact]
    public void OneRuleTellsFocusThatWinUIParkedFromFocusThatSomeoneChose()
    {
        var restorer = SourceTree.Read(Path.Combine("src", "PodWin.App", "FocusRestorer.cs")).ReplaceLineEndings("\n");
        Assert.Contains("public static bool IsParkedByWinUI(object? focused) =>\n        focused is null or TitleBar or Button { Name: \"LogsButton\" };", restorer, StringComparison.Ordinal);
        // The rule names the button that the window has after its page.
        Assert.Contains("<Button x:Name=\"LogsButton\"", SourceTree.Read(Path.Combine("src", "PodWin.App", "MainWindow.xaml")), StringComparison.Ordinal);
        Assert.Contains("TryRestoreAfterDialogNow(target, root, IsParkedByWinUI, closing);", restorer, StringComparison.Ordinal);

        // The close dialog is the one that a person can open while the log button has the focus, and Cancel leaves it there.
        var window = SourceTree.Read(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs"));
        var had = window.IndexOf("var onLogs = ReferenceEquals(FocusManager.GetFocusedElement(root), LogsButton);", StringComparison.Ordinal);
        var asked = window.IndexOf("var confirmed = await ContentDialogPresenter.ConfirmAsync(root, content", StringComparison.Ordinal);
        Assert.True(had > 0 && asked > had);
        Assert.Contains("if (!confirmed && !onLogs)", window, StringComparison.Ordinal);

        // No second copy of the rule: no other code asks whether the focused element is the title bar control.
        var copies = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) &&
                           !path.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
            .Where(path => System.Text.RegularExpressions.Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)), @"\bfocused\s+is\b[^;]*\bTitleBar\b"))
            .Select(path => Path.GetFileName(path)!)
            .ToArray();
        Assert.Equal(["FocusRestorer.cs"], copies);
    }
}
