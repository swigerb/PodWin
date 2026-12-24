using PodWin.Core;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// The Containers page and Open shell (#338): when the action is offered, what the review shows, and what happens after Open
// shell. A fake launcher stands in for Windows Terminal and wslc, so nothing here starts a process.
public sealed class ContainerShellFlowTests
{
    private static readonly RuntimeSession other = new(71, "Other");

    private static readonly Func<ConsentContent, ShellReviewModel, CancellationToken, Task<bool>> decline =
        (_, _, _) => Task.FromResult(false);

    private static Func<ConsentContent, ShellReviewModel, CancellationToken, Task<bool>> Accept(
        Action<ConsentContent, ShellReviewModel>? choose = null) =>
        (content, review, _) =>
        {
            choose?.Invoke(content, review);
            return Task.FromResult(true);
        };

    private static Func<ShellLaunchRequest, IShellLaunchGuard, IProgress<ShellLaunchState>, CancellationToken, Task<ShellLaunchResult>>
        Returns(ShellLaunchResult result) =>
        async (_, guard, progress, token) =>
        {
            progress.Report(ShellLaunchState.Pending);
            if (!await guard.IsStillValidAsync(token))
                return new(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged);
            progress.Report(ShellLaunchState.Running);
            return result;
        };

    // ---- When the action is offered

    [Fact]
    public void TheActionIsShownOnlyWhereTheHostSwitchIsOn()
    {
        Assert.False(PodWinChannelCapabilities.Store.ShowsOpenShell);
        Assert.False(PodWinChannelCapabilities.Direct.ShowsOpenShell);
        Assert.True(new PodWinChannelCapabilities(RuntimeChannel.Store, supportsOpenShell: true).ShowsOpenShell);
        Assert.False(new PodWinChannelCapabilities(RuntimeChannel.Store, supportsOpenShell: false).ShowsOpenShell);
    }

    [Fact]
    public void ARunningContainerOfThePodWinSessionCanOpenAShell()
    {
        var model = new ShellUiKit().Model();
        var row = Assert.Single(model.Items);

        Assert.True(model.ShowsShellAction);
        Assert.True(model.CanOpenShell(row));
        Assert.Equal(ShellUnavailableReason.None, model.ShellUnavailable(row));
        Assert.Equal("", model.ShellUnavailableText(row));
    }

    [Fact]
    public void WhereTheActionIsNotOfferedNothingIsSaidAboutIt()
    {
        var model = new ShellUiKit { Visible = false }.Model();
        var row = Assert.Single(model.Items);

        Assert.False(model.ShowsShellAction);
        Assert.False(model.CanOpenShell(row));
        Assert.Equal(ShellUnavailableReason.Hidden, model.ShellUnavailable(row));
        Assert.Equal("", model.ShellUnavailableText(row));
    }

    [Fact]
    public async Task APageWithoutAHostHasNoActionAndStartsNothing()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([ShellUiKit.Row()], DateTimeOffset.UtcNow);
        var row = Assert.Single(model.Items);

        Assert.False(model.ShowsShellAction);
        Assert.Equal(ShellUnavailableReason.Hidden, model.ShellUnavailable(row));
        Assert.True(model.ShellCountsFor(ShellUiKit.Session, row.Id).IsNone);
        Assert.False((await model.OpenShellAsync(row, Accept(), default)).Started);
    }

    [Theory]
    [InlineData(true, true, true, true, true, ShellLaunchReason.TerminalMissing, ShellUnavailableReason.NotPodWinSession)]
    [InlineData(false, true, true, true, true, ShellLaunchReason.TerminalMissing, ShellUnavailableReason.Managed)]
    [InlineData(false, false, true, true, true, ShellLaunchReason.TerminalMissing, ShellUnavailableReason.NotRunning)]
    [InlineData(false, false, false, true, true, ShellLaunchReason.TerminalMissing, ShellUnavailableReason.WslcVersion)]
    [InlineData(false, false, false, false, true, ShellLaunchReason.TerminalMissing, ShellUnavailableReason.Capability)]
    [InlineData(false, false, false, false, false, ShellLaunchReason.TerminalMissing, ShellUnavailableReason.TerminalMissing)]
    [InlineData(false, false, false, false, false, ShellLaunchReason.None, ShellUnavailableReason.None)]
    public void TheReasonsComeInOneFixedOrder(
        bool otherSession, bool managed, bool stopped, bool oldWslc, bool unknownArchitecture,
        ShellLaunchReason prerequisite, ShellUnavailableReason expected)
    {
        var kit = new ShellUiKit();
        kit.Launcher.Prerequisite = prerequisite;
        var model = kit.Model(stopped ? "exited" : "running");
        if (managed)
            model.SetManagedContainerIds([ShellUiKit.RunningId]);
        var context = ShellUiKit.Capable;
        if (oldWslc)
            context = context with { ClientVersion = "3.0.5", InstalledRuntimeVersion = "3.0.5" };
        if (unknownArchitecture)
            context = context with { Architecture = RuntimeArchitecture.Unknown };
        model.SetMutationContext(ShellUiKit.Session, ShellUiKit.Session, context);
        if (otherSession)
            kit.PodWinSession = other;
        var row = Assert.Single(model.Items);

        Assert.Equal(expected, model.ShellUnavailable(row));
        Assert.Equal(expected == ShellUnavailableReason.None, model.CanOpenShell(row));
    }

    [Fact]
    public void WithoutAnyPodWinSessionTheActionNeedsTheConnectedPodWinSession()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        kit.PodWinSession = null;

        Assert.Equal(ShellUnavailableReason.NotPodWinSession, model.ShellUnavailable(Assert.Single(model.Items)));
    }

    [Theory]
    [InlineData("3.1.0", "3.1.0", true)]
    [InlineData("3.2.0", "3.2.0", true)]
    [InlineData("4.0.0", "3.1.0", true)]
    [InlineData("3.0.5", "3.1.0", false)]
    [InlineData("3.1.0", "3.0.5", false)]
    [InlineData("3.1.0", "", false)]
    [InlineData("garbage", "3.1.0", false)]
    public void ANewerWslcNeverTurnsTheActionOffAndAnOlderOneDoes(string client, string runtime, bool available)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        model.SetMutationContext(
            ShellUiKit.Session, ShellUiKit.Session,
            ShellUiKit.Capable with { ClientVersion = client, InstalledRuntimeVersion = runtime });

        Assert.Equal(available, model.CanOpenShell(Assert.Single(model.Items)));
    }

    [Theory]
    [InlineData("identity", "The container needs a unique full ID from a current inventory.")]
    [InlineData("session", "Open shell needs the connected PodWin session.")]
    [InlineData("managed", "Open shell isn't available for containers that Agent Sandboxes manage.")]
    [InlineData("stopped", "Open shell needs a running container.")]
    [InlineData("wslc", "Open shell needs WSLc client and runtime 3.1.0 or later.")]
    [InlineData("architecture", "Open shell is unavailable: The processor architecture could not be recognized.")]
    [InlineData("terminal", "Windows Terminal isn't installed. Get it from the Microsoft Store.")]
    [InlineData("alias", "Turn on the wt.exe app execution alias in Windows Settings.")]
    public void EveryReasonIsSaidInItsOwnWords(string gate, string expected)
    {
        var kit = new ShellUiKit();
        var model = kit.Model(gate == "stopped" ? "exited" : "running", gate == "identity" ? "short" : ShellUiKit.RunningId);
        if (gate == "session")
            kit.PodWinSession = other;
        if (gate == "managed")
            model.SetManagedContainerIds([ShellUiKit.RunningId]);
        if (gate == "wslc")
            model.SetMutationContext(ShellUiKit.Session, ShellUiKit.Session, ShellUiKit.Capable with { ClientVersion = "3.0.5" });
        if (gate == "architecture")
            model.SetMutationContext(
                ShellUiKit.Session, ShellUiKit.Session, ShellUiKit.Capable with { Architecture = RuntimeArchitecture.Unknown });
        if (gate == "terminal")
            kit.Launcher.Prerequisite = ShellLaunchReason.TerminalMissing;
        if (gate == "alias")
            kit.Launcher.Prerequisite = ShellLaunchReason.TerminalAliasOff;

        Assert.Equal(expected, model.ShellUnavailableText(Assert.Single(model.Items)));
    }

    [Fact]
    public void ARowThatIsNotInTheCurrentListCannotOpenAShell()
    {
        var model = new ShellUiKit().Model();

        Assert.Equal(
            ShellUnavailableReason.Identity, model.ShellUnavailable(ShellUiKit.Row(id: ShellUiKit.OtherId)));
    }

    // The connection and the list must both belong to the PodWin session. A list that was read from another session, or a
    // connection to another session, never offers a shell, whichever one of the two differs.
    [Theory]
    [InlineData("list")]
    [InlineData("connection")]
    public void AListOrAConnectionOfAnotherSessionThanThePodWinSessionNeverOffersAShell(string differs)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var row = Assert.Single(model.Items);
        Assert.True(model.CanOpenShell(row));

        model.SetMutationContext(
            differs == "connection" ? other : ShellUiKit.Session,
            differs == "list" ? other : ShellUiKit.Session,
            ShellUiKit.Capable);

        Assert.Equal(ShellUnavailableReason.NotPodWinSession, model.ShellUnavailable(row));
        Assert.Equal(new ShellMenuState(true, false, "Open shell needs the connected PodWin session."), model.ShellMenu(row));
    }

    // What both menus show for one row. The item is there only where the action is offered, it can be used only when every
    // check holds, and an item that is there and can't be used always carries its reason, so no menu shows a dead end.
    [Theory]
    [InlineData("available", true, true, "")]
    [InlineData("hidden", false, false, "")]
    [InlineData("identity", true, false, "The container needs a unique full ID from a current inventory.")]
    [InlineData("session", true, false, "Open shell needs the connected PodWin session.")]
    [InlineData("managed", true, false, "Open shell isn't available for containers that Agent Sandboxes manage.")]
    [InlineData("stopped", true, false, "Open shell needs a running container.")]
    [InlineData("wslc", true, false, "Open shell needs WSLc client and runtime 3.1.0 or later.")]
    [InlineData("architecture", true, false, "Open shell is unavailable: The processor architecture could not be recognized.")]
    [InlineData("terminal", true, false, "Windows Terminal isn't installed. Get it from the Microsoft Store.")]
    [InlineData("alias", true, false, "Turn on the wt.exe app execution alias in Windows Settings.")]
    public void TheMenuItemIsOnlyThereWhereTheActionIsOfferedAndAnItemThatCannotBeUsedSaysWhy(
        string gate, bool visible, bool enabled, string reason)
    {
        var kit = new ShellUiKit { Visible = gate != "hidden" };
        var model = kit.Model(gate == "stopped" ? "exited" : "running", gate == "identity" ? "short" : ShellUiKit.RunningId);
        if (gate == "session")
            kit.PodWinSession = other;
        if (gate == "managed")
            model.SetManagedContainerIds([ShellUiKit.RunningId]);
        if (gate == "wslc")
            model.SetMutationContext(ShellUiKit.Session, ShellUiKit.Session, ShellUiKit.Capable with { ClientVersion = "3.0.5" });
        if (gate == "architecture")
            model.SetMutationContext(
                ShellUiKit.Session, ShellUiKit.Session, ShellUiKit.Capable with { Architecture = RuntimeArchitecture.Unknown });
        if (gate == "terminal")
            kit.Launcher.Prerequisite = ShellLaunchReason.TerminalMissing;
        if (gate == "alias")
            kit.Launcher.Prerequisite = ShellLaunchReason.TerminalAliasOff;
        var row = Assert.Single(model.Items);

        var menu = model.ShellMenu(row);

        Assert.Equal(new ShellMenuState(visible, enabled, reason), menu);
        Assert.Equal(model.CanOpenShell(row), menu.Enabled);
        Assert.False(menu.Visible && !menu.Enabled && menu.Reason.Length == 0);
        Assert.False(!menu.Visible && (menu.Enabled || menu.Reason.Length > 0));
    }

    [Fact]
    public void APageWithoutAHostHasNoMenuItemAtAll()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([ShellUiKit.Row()], DateTimeOffset.UtcNow);

        Assert.Equal(ShellMenuState.Hidden, model.ShellMenu(Assert.Single(model.Items)));
        Assert.Equal(new ShellMenuState(false, false, ""), ShellMenuState.Hidden);
    }

    [Fact]
    public void TheDetailsDialogAsksThePageToOpenTheReviewOnceAndOnlyForAnAvailableRow()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var row = Assert.Single(model.Items);

        model.RequestShell(row);

        Assert.True(model.TakeRequestedShell(row));
        Assert.False(model.TakeRequestedShell(row));
        kit.Launcher.Prerequisite = ShellLaunchReason.TerminalMissing;
        model.RequestShell(row);
        Assert.False(model.TakeRequestedShell(row));
    }

    [Fact]
    public void TheShellItemAndItsReasonHaveIdsThatTheCodeBehindCanTellApartFromEveryOtherAction()
    {
        var shell = ContainersViewModel.RowShellAutomationId(ShellUiKit.RunningId);
        var reason = ContainersViewModel.RowShellReasonAutomationId(ShellUiKit.RunningId);

        Assert.Equal("ContainerShellAction_" + ShellUiKit.RunningId, shell);
        Assert.Equal("ContainerShellReason_" + ShellUiKit.RunningId, reason);
        Assert.True(ContainersViewModel.IsRowShell(shell));
        Assert.False(ContainersViewModel.IsRowShell(reason));
        Assert.True(ContainersViewModel.IsRowShellReason(reason));
        Assert.False(ContainersViewModel.IsRowShellReason(shell));
        Assert.Null(ContainersViewModel.RowMutationAction(shell));
        Assert.False(ContainersViewModel.IsRowActionReason(reason));
        Assert.Equal(shell, PodWin.App.ContainerRowText.ShellActionId(ShellUiKit.RunningId));
        Assert.Equal(reason, PodWin.App.ContainerRowText.ShellReasonId(ShellUiKit.RunningId));
        Assert.NotEqual(shell, ContainersViewModel.RowShellAutomationId(ShellUiKit.OtherId));
    }

    // ---- The review

    [Fact]
    public async Task TheReviewComesAfterOneReadOfTheContainerAndShowsWhatWasRead()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var row = Assert.Single(model.Items);
        ConsentContent? shown = null;
        ShellReviewModel? choice = null;
        var readsBeforeTheReview = -1;

        var opened = await model.OpenShellAsync(
            row,
            (content, review, _) =>
            {
                shown = content;
                choice = review;
                readsBeforeTheReview = kit.Reads.Count;
                return Task.FromResult(false);
            },
            default);

        Assert.False(opened.Started);
        Assert.Equal(1, readsBeforeTheReview);
        Assert.Equal(ShellUiKit.RunningId, Assert.Single(kit.Reads));
        Assert.Equal(["PodWin", "web", ShellUiKit.RunningId, "app"], shown!.Fields.Select(field => field.Value));
        Assert.Equal("/bin/sh", choice!.ShellPath);
        Assert.Equal(ConsentTone.Caution, shown.Tone);
    }

    [Fact]
    public async Task CancelInTheReviewStartsNothingAndShowsNothing()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        model.Outcome.Show(new OperationReport(OperationResult.Succeeded, "Earlier result"), ShellUiKit.Session);

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), decline, default);

        Assert.False(opened.Started);
        Assert.Empty(kit.Launcher.Requests);
        Assert.True(kit.Shells.Counts.IsNone);
        Assert.False(model.Outcome.IsOpen);
        Assert.Equal("", model.ContainerActionStatus);
        Assert.Equal("", model.ShellStatus);
    }

    [Fact]
    public async Task ARowThatCannotOpenAShellGetsItsReasonAndNoRead()
    {
        var kit = new ShellUiKit();
        var model = kit.Model("exited");
        var reviews = 0;

        var opened = await model.OpenShellAsync(
            Assert.Single(model.Items), (_, _, _) =>
            {
                reviews++;
                return Task.FromResult(true);
            }, default);

        Assert.False(opened.Started);
        Assert.Equal(0, reviews);
        Assert.Empty(kit.Reads);
        Assert.Equal("Open shell needs a running container.", model.ContainerActionStatus);
    }

    [Theory]
    [InlineData("stopped", "Open shell needs a running container.")]
    [InlineData("fails", "PodWin couldn't read the container's details. Nothing was started in the container.")]
    [InlineData("other", "PodWin couldn't read the container's details. Nothing was started in the container.")]
    [InlineData("garbage", "PodWin couldn't read the container's details. Nothing was started in the container.")]
    public async Task AContainerThatCannotBeReadAsRunningIsNeverReviewed(string read, string detail)
    {
        var kit = new ShellUiKit();
        kit.Inspect = read switch
        {
            "stopped" => id => ShellUiKit.InspectJson(id, "web", running: false, user: "app"),
            "fails" => _ => throw new InvalidOperationException("secret runtime text"),
            "other" => _ => ShellUiKit.InspectJson(ShellUiKit.OtherId, "web", running: true, user: "app"),
            _ => _ => "not json"
        };
        var model = kit.Model();
        var reviews = 0;

        var opened = await model.OpenShellAsync(
            Assert.Single(model.Items), (_, _, _) =>
            {
                reviews++;
                return Task.FromResult(true);
            }, default);

        Assert.False(opened.Started);
        Assert.Equal(0, reviews);
        Assert.Equal("The shell wasn't opened", model.Outcome.Title);
        Assert.Equal(detail, model.Outcome.Message);
        Assert.DoesNotContain("secret", model.Outcome.Message);
        Assert.True(kit.Shells.Counts.IsNone);
    }

    [Fact]
    public async Task AWindowThatClosesDuringTheReadEndsTheCallInsteadOfShowingAnything()
    {
        var kit = new ShellUiKit();
        using var window = new CancellationTokenSource();
        kit.Inspect = _ =>
        {
            window.Cancel();
            throw new OperationCanceledException(window.Token);
        };
        var model = kit.Model();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.OpenShellAsync(Assert.Single(model.Items), decline, window.Token));

        Assert.False(model.Outcome.IsOpen);
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("session")]
    [InlineData("stopped in the list")]
    [InlineData("managed")]
    [InlineData("disconnected")]
    public async Task WhateverChangesWhileTheReviewIsOpenStopsTheLaunch(string change)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var row = Assert.Single(model.Items);

        var opened = await model.OpenShellAsync(
            row,
            (_, _, _) =>
            {
                switch (change)
                {
                    case "connection": kit.Generation++; break;
                    case "session": kit.PodWinSession = other; break;
                    case "stopped in the list": model.Apply([ShellUiKit.Row("exited")], DateTimeOffset.UtcNow); break;
                    case "managed": model.SetManagedContainerIds([ShellUiKit.RunningId]); break;
                    default: model.SetMutationContext(null, ShellUiKit.Session, ShellUiKit.Capable); break;
                }
                return Task.FromResult(true);
            },
            default);

        Assert.False(opened.Started);
        Assert.Empty(kit.Launcher.Requests);
        Assert.True(kit.Shells.Counts.IsNone);
        Assert.Equal("The shell wasn't opened", model.Outcome.Title);
        Assert.Equal("The container or the connection changed. Refresh the list and try again.", model.Outcome.Message);
    }

    // A path is refused as it was typed: nothing is trimmed or cleaned on the way to the launch, so a path that the review
    // showed with a tab, a line break or a space at an end never runs as something else.
    [Theory]
    [InlineData("zsh")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/bin/s\u0007h")]
    [InlineData(" /usr/bin/zsh")]
    [InlineData("/usr/bin/zsh ")]
    [InlineData(" /usr/bin/zsh\t")]
    [InlineData("/usr/bin/zsh\t")]
    [InlineData("\t/usr/bin/zsh")]
    [InlineData("/usr/bin/zsh\n")]
    [InlineData("/usr/bin/zsh\u00A0")]
    [InlineData("/usr/bin/zsh\u3000")]
    [InlineData("/usr/bin/z\tsh")]
    [InlineData("/usr/bin/z\u2028sh")]
    [InlineData("/usr/bin/zsh\u0007")]
    [InlineData("/bin/\u202Ehsab")]
    [InlineData("/bin/ba\u200Esh")]
    [InlineData("/bin/ba\u200Fsh")]
    [InlineData("/bin/ba\u2066sh")]
    [InlineData("/bin/ba\u200Bsh")]
    [InlineData("\uFEFF/bin/bash")]
    [InlineData("/bin/bash\u061C")]
    public async Task APathThatTheRuleRefusesNeverReachesTheLauncher(string path)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();

        var opened = await model.OpenShellAsync(
            Assert.Single(model.Items),
            Accept((_, review) => (review.Choice, review.CustomPath) = (ShellChoice.Other, path)),
            default);

        Assert.False(opened.Started);
        Assert.Empty(kit.Launcher.Requests);
        Assert.Equal("PodWin couldn't prepare the request. Nothing was started in the container.", model.Outcome.Message);
    }

    [Theory]
    [InlineData(ShellChoice.Sh, "", "/bin/sh")]
    [InlineData(ShellChoice.Bash, "", "/bin/bash")]
    [InlineData(ShellChoice.Other, "/usr/bin/zsh", "/usr/bin/zsh")]
    [InlineData(ShellChoice.Other, "/opt/my shell/bash", "/opt/my shell/bash")]
    [InlineData(ShellChoice.Other, "/opt/a;b/sh", "/opt/a;b/sh")]
    [InlineData(ShellChoice.Other, "/opt/ü/zsh", "/opt/ü/zsh")]
    public async Task TheLaunchRunsExactlyTheShellThatWasChosen(ShellChoice choice, string path, string expected)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        using var window = new CancellationTokenSource();

        var opened = await model.OpenShellAsync(
            Assert.Single(model.Items), Accept((_, review) => (review.Choice, review.CustomPath) = (choice, path)),
            window.Token);

        Assert.True(opened.Started);
        Assert.Equal(expected, Assert.Single(kit.Launcher.Requests).ShellPath);
        window.Cancel();
        await opened.Completion;
    }

    [Fact]
    public void ThePathOfTheirOwnIsCheckedWithTheOneRuleOfCore()
    {
        var model = new ShellReviewModel(LocalizationTests.English);

        Assert.Equal("/bin/sh", model.ShellPath);
        Assert.True(model.IsValid);
        Assert.Equal("", model.PathMessage);

        model.Choice = ShellChoice.Other;
        Assert.False(model.IsValid);
        Assert.Equal("Enter the path of the shell. It starts with /.", model.PathMessage);

        model.CustomPath = "zsh";
        Assert.Equal(
            $"A path starts with /, has at most {ShellLimits.MaxShellPathLength} characters and has no control characters.",
            model.PathMessage);

        model.CustomPath = "/" + new string('a', ShellLimits.MaxShellPathLength - 1);
        Assert.True(model.IsValid);
        model.CustomPath += "a";
        Assert.False(model.IsValid);

        model.Choice = ShellChoice.Bash;
        Assert.True(model.IsValid);
        Assert.Equal("", model.PathMessage);
    }

    // What the review shows is what runs: the path is exactly the text, and a text that the rule can't take, because of a
    // space at an end or a control character, says so beside the field instead of being changed.
    [Theory]
    [InlineData("/usr/bin/zsh", true, "")]
    [InlineData("/opt/my shell/bash", true, "")]
    [InlineData("", false, "Enter the path of the shell. It starts with /.")]
    [InlineData("   ", false, "Enter the path of the shell. It starts with /.")]
    [InlineData("\t", false, "Enter the path of the shell. It starts with /.")]
    [InlineData(" /usr/bin/zsh", false, "Remove the space at the start or end of the path.")]
    [InlineData("/usr/bin/zsh ", false, "Remove the space at the start or end of the path.")]
    [InlineData("/usr/bin/zsh\u00A0", false, "Remove the space at the start or end of the path.")]
    [InlineData("\u3000/usr/bin/zsh", false, "Remove the space at the start or end of the path.")]
    [InlineData("/usr/bin/zsh\t", false, "Remove control characters, such as a tab or a line break, from the path.")]
    [InlineData(" \t/usr/bin/zsh", false, "Remove control characters, such as a tab or a line break, from the path.")]
    [InlineData("/usr/bin/z\u0007sh", false, "Remove control characters, such as a tab or a line break, from the path.")]
    [InlineData("/usr/bin/z\u2028sh", false, "Remove control characters, such as a tab or a line break, from the path.")]
    [InlineData("usr/bin/zsh", false, "A path starts with /, has at most 255 characters and has no control characters.")]
    public void APathOfTheirOwnIsNeverChangedAndEveryRefusalSaysWhatToRemove(string text, bool valid, string message)
    {
        var model = new ShellReviewModel(LocalizationTests.English) { Choice = ShellChoice.Other, CustomPath = text };

        Assert.Equal(text, model.ShellPath);
        Assert.Equal(valid, model.IsValid);
        Assert.Equal(message, model.PathMessage);
        Assert.Equal(valid, ShellInput.IsValidShellPath(text) && text == text.Trim());
    }

    // A format character can't be seen, or turns the text around: with U+202E the field shows "/bin/bash" for "/bin/\u202Ehsab".
    // The review shows what runs, so such a path is refused like a control character. Letters and marks of other scripts are
    // fine, and nothing is changed on the way.
    [Theory]
    [InlineData("/bin/\u202Ehsab", false)]
    [InlineData("/bin/ba\u200Esh", false)]
    [InlineData("/bin/ba\u200Fsh", false)]
    [InlineData("/bin/\u2066bash\u2069", false)]
    [InlineData("/bin/ba\u200Bsh", false)]
    [InlineData("/bin/ba\u00ADsh", false)]
    [InlineData("\uFEFF/bin/bash", false)]
    [InlineData("/bin/bash\u061C", false)]
    [InlineData("\u202E /bin/bash", false)]
    [InlineData("/usr/bin/\u30B7\u30A7\u30EB", true)]
    [InlineData("/usr/bin/ba\u0301sh", true)]
    [InlineData("/opt/\u00DF/zsh", true)]
    [InlineData("/opt/\u05E9\u05DC\u05D5\u05DD/sh", true)]
    public void APathWithACharacterThatTurnsTheTextAroundOrCantBeSeenIsRefusedBesideItsField(string text, bool valid)
    {
        var model = new ShellReviewModel(LocalizationTests.English) { Choice = ShellChoice.Other, CustomPath = text };

        Assert.Equal(text, model.ShellPath);
        Assert.Equal(valid, model.IsValid);
        Assert.Equal(
            valid ? "" : "Remove control characters, such as a tab or a line break, from the path.", model.PathMessage);
    }

    // A lone surrogate can't travel through the attribute of a theory, so the path is made here.
    [Fact]
    public void ABrokenPairOfSurrogatesInAPathIsRefusedWithTheGeneralRule()
    {
        var model = new ShellReviewModel(LocalizationTests.English)
        {
            Choice = ShellChoice.Other,
            CustomPath = "/usr/bin/" + (char)0xD800
        };

        Assert.False(model.IsValid);
        Assert.Equal(
            "A path starts with /, has at most 255 characters and has no control characters.", model.PathMessage);
    }

    [Theory]
    [InlineData(" /bin/zsh ", "/bin/zsh")]
    [InlineData("\u00A0/bin/zsh\u3000", "/bin/zsh")]
    [InlineData("/opt/my shell/bash", "/opt/my shell/bash")]
    [InlineData("/bin/zsh\t", "/bin/zsh\t")]
    [InlineData(" \t/bin/zsh", "\t/bin/zsh")]
    [InlineData("/bin/zsh \t ", "/bin/zsh \t")]
    [InlineData("/bin/zsh\u200B", "/bin/zsh\u200B")]
    [InlineData("\u202E /bin/zsh", "\u202E /bin/zsh")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void OnlySpacesAtTheEndsOfAPathAreTakenOffAndControlCharactersStayToBeRefused(string? typed, string expected) =>
        Assert.Equal(expected, ShellReviewModel.WithoutOuterSpaces(typed));

    [Fact]
    public void ASpaceThatCameWithAPasteIsTakenOffBeforeThePathIsJudgedAndTheReviewShowsTheResult()
    {
        var model = new ShellReviewModel(LocalizationTests.English) { Choice = ShellChoice.Other, CustomPath = "/usr/bin/zsh " };
        Assert.False(model.IsValid);

        model.CustomPath = ShellReviewModel.WithoutOuterSpaces(model.CustomPath);

        Assert.True(model.IsValid);
        Assert.Equal("/usr/bin/zsh", model.ShellPath);
        Assert.Equal("", model.PathMessage);
    }

    // ---- The launch

    [Fact]
    public async Task OpenShellStartsOneLaunchForTheReviewedContainerAndFreesThePage()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        using var window = new CancellationTokenSource();

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), Accept(), window.Token);

        Assert.True(opened.Started);
        var request = Assert.Single(kit.Launcher.Requests);
        Assert.Equal(("PodWin", ShellUiKit.RunningId, "/bin/sh"), (request.SessionName, request.ContainerId, request.ShellPath));
        Assert.Equal("PodWin shell: container web in session PodWin", request.Texts.Banner);
        Assert.True(ShellInput.IsValid(request));
        Assert.Equal(new ShellCounts(1, 0), kit.Shells.Counts);
        Assert.Equal(new ShellCounts(1, 0), model.ShellCountsFor(ShellUiKit.Session, ShellUiKit.RunningId));
        Assert.True(model.ShellCountsFor(other, ShellUiKit.RunningId).IsNone);
        Assert.False(opened.Completion.IsCompleted);
        Assert.Equal("Shell opened for web", model.Outcome.Title);
        Assert.Equal(OutcomeSeverity.Success, model.Outcome.Severity);
        Assert.False(model.Outcome.OffersRefresh);
        Assert.Equal("", model.ShellStatus);

        window.Cancel();
        await opened.Completion;
        Assert.True(kit.Shells.Counts.IsNone);
    }

    [Fact]
    public async Task EachShellHasItsOwnReviewAndItsOwnEntryInTheList()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        using var window = new CancellationTokenSource();
        var reviews = 0;
        var row = Assert.Single(model.Items);

        Func<ConsentContent, ShellReviewModel, CancellationToken, Task<bool>> review = (_, _, _) =>
        {
            reviews++;
            return Task.FromResult(true);
        };
        var first = await model.OpenShellAsync(row, review, window.Token);
        var second = await model.OpenShellAsync(row, review, window.Token);

        Assert.Equal(2, reviews);
        Assert.Equal(2, kit.Launcher.Requests.Count);
        Assert.Equal(new ShellCounts(2, 0), kit.Shells.Counts);
        window.Cancel();
        await Task.WhenAll(first.Completion, second.Completion);
        Assert.True(kit.Shells.Counts.IsNone);
    }

    [Fact]
    public async Task TheStatusLineSaysOpeningShellWhileTheShellStartsAndIsGoneWhenItOpened()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var end = new TaskCompletionSource<ShellLaunchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        IProgress<ShellLaunchState>? progress = null;
        kit.Launcher.Behavior = async (_, guard, report, token) =>
        {
            progress = report;
            report.Report(ShellLaunchState.Pending);
            await guard.IsStillValidAsync(token);
            report.Report(ShellLaunchState.Running);
            return await end.Task;
        };

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default);

        Assert.Equal("Opening shell…", model.ShellStatus);
        Assert.False(model.Outcome.IsOpen);
        Assert.Equal(new ShellCounts(1, 0), kit.Shells.Counts);
        progress!.Report(ShellLaunchState.Opened);
        Assert.Equal("", model.ShellStatus);
        Assert.Equal("Shell opened for web", model.Outcome.Title);

        end.SetResult(new(ShellLaunchState.Ended));
        await opened.Completion;
        Assert.Equal("The shell for web ended or was detached", model.Outcome.Title);
        Assert.True(kit.Shells.Counts.IsNone);
    }

    [Fact]
    public async Task APendingShellCountsAsOpenBeforeWslcRuns()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        kit.Launcher.Behavior = async (_, _, report, _) =>
        {
            report.Report(ShellLaunchState.Pending);
            await gate.Task;
            return new(ShellLaunchState.NoBroker);
        };

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default);

        Assert.Equal(new ShellCounts(Open: 0, Opening: 1), kit.Shells.Counts);
        Assert.Equal("Opening shell…", model.ShellStatus);
        gate.SetResult(true);
        await opened.Completion;
        Assert.True(kit.Shells.Counts.IsNone);
        Assert.Equal("", model.ShellStatus);
    }

    // ---- The guard before the request

    [Fact]
    public async Task TheGuardConfirmsTheReviewedContainerWithAFreshReadByItsFullId()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var answer = (bool?)null;
        kit.Launcher.Behavior = async (_, guard, _, token) =>
        {
            answer = await guard.IsStillValidAsync(token);
            return new(ShellLaunchState.Ended);
        };

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default)).Completion;

        Assert.True(answer);
        Assert.Equal([ShellUiKit.RunningId, ShellUiKit.RunningId], kit.Reads);
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("stopped")]
    [InlineData("user")]
    [InlineData("other container")]
    [InlineData("read fails")]
    [InlineData("not json")]
    public async Task TheGuardSaysNoWhenAnythingThatWasReviewedChanged(string change)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var answer = (bool?)null;
        kit.Launcher.Behavior = async (_, guard, _, token) =>
        {
            switch (change)
            {
                case "connection": kit.Generation++; break;
                case "stopped": kit.Inspect = id => ShellUiKit.InspectJson(id, "web", running: false, user: "app"); break;
                case "user": kit.Inspect = id => ShellUiKit.InspectJson(id, "web", running: true, user: "root"); break;
                case "other container": kit.Inspect = _ => ShellUiKit.InspectJson(ShellUiKit.OtherId, "web", true, "app"); break;
                case "read fails": kit.Inspect = _ => throw new InvalidOperationException("runtime text"); break;
                default: kit.Inspect = _ => "not json"; break;
            }
            answer = await guard.IsStillValidAsync(token);
            return new(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged);
        };

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default)).Completion;

        Assert.False(answer);
    }

    // The read of the guard is itself the moment in which the connection can change. The container that comes back is the
    // reviewed one, running, with the reviewed user, so only the generation tells that the answer is already stale.
    [Fact]
    public async Task TheGuardSaysNoWhenTheConnectionChangesDuringItsOwnRead()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var answer = (bool?)null;
        kit.Launcher.Behavior = async (_, guard, _, token) =>
        {
            kit.Inspect = id =>
            {
                kit.Generation++;
                return ShellUiKit.InspectJson(id, "web", running: true, user: "app");
            };
            answer = await guard.IsStillValidAsync(token);
            return new(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged);
        };

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default)).Completion;

        Assert.False(answer);
        Assert.Equal([ShellUiKit.RunningId, ShellUiKit.RunningId], kit.Reads);
    }

    [Fact]
    public async Task TheGuardPassesAWindowThatClosesOnToItsCaller()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        Exception? thrown = null;
        using var window = new CancellationTokenSource();
        kit.Launcher.Behavior = async (_, guard, _, token) =>
        {
            kit.Inspect = _ => throw new OperationCanceledException(window.Token);
            try
            {
                await guard.IsStillValidAsync(token);
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
            return new(ShellLaunchState.Cancelled);
        };

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), window.Token)).Completion;

        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
    }

    // ---- What the page says when the launch ends

    public static TheoryData<ShellLaunchState, ShellLaunchReason, string, OutcomeSeverity> EndStates()
    {
        var data = new TheoryData<ShellLaunchState, ShellLaunchReason, string, OutcomeSeverity>();
        data.Add(ShellLaunchState.Ended, ShellLaunchReason.None, "The shell for web ended or was detached", OutcomeSeverity.Informational);
        data.Add(ShellLaunchState.ShellNotFound, ShellLaunchReason.None, "The shell didn't start", OutcomeSeverity.Error);
        data.Add(ShellLaunchState.StartFailed, ShellLaunchReason.None, "The shell didn't start", OutcomeSeverity.Error);
        data.Add(ShellLaunchState.ConnectionLost, ShellLaunchReason.None, "PodWin lost contact with the shell window for web", OutcomeSeverity.Warning);
        data.Add(ShellLaunchState.Abandoned, ShellLaunchReason.None, "PodWin lost contact with the shell window for web", OutcomeSeverity.Warning);
        data.Add(ShellLaunchState.NoBroker, ShellLaunchReason.None, "The shell wasn't opened", OutcomeSeverity.Warning);
        data.Add(ShellLaunchState.TerminalNotStarted, ShellLaunchReason.None, "The shell wasn't opened", OutcomeSeverity.Error);
        data.Add(ShellLaunchState.ElevationDiffers, ShellLaunchReason.None, "The shell wasn't opened", OutcomeSeverity.Warning);
        data.Add(ShellLaunchState.Refused, ShellLaunchReason.PeerClosedEarly, "The shell wasn't opened", OutcomeSeverity.Error);
        data.Add(ShellLaunchState.Declined, ShellLaunchReason.NotConfirmed, "The shell wasn't opened", OutcomeSeverity.Warning);
        data.Add(ShellLaunchState.Cancelled, ShellLaunchReason.None, "The shell wasn't opened", OutcomeSeverity.Informational);
        data.Add(ShellLaunchState.Unavailable, ShellLaunchReason.TerminalMissing, "The shell wasn't opened", OutcomeSeverity.Warning);
        return data;
    }

    [Theory]
    [MemberData(nameof(EndStates))]
    public async Task EveryEndStateLeavesNoShellInTheListAndOneBannerThatSaysWhatPodWinSaw(
        ShellLaunchState state, ShellLaunchReason reason, string title, OutcomeSeverity severity)
    {
        var kit = new ShellUiKit();
        kit.Launcher.Behavior = Returns(new(state, reason));
        var model = kit.Model();

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default)).Completion;

        Assert.True(kit.Shells.Counts.IsNone);
        Assert.Equal("", model.ShellStatus);
        Assert.Equal(title, model.Outcome.Title);
        Assert.Equal(severity, model.Outcome.Severity);
        Assert.False(model.Outcome.OffersRefresh);
    }

    [Theory]
    [InlineData("stopped", true)]
    [InlineData("running", false)]
    [InlineData("unreadable", false)]
    public async Task AFailedStartSaysThatTheContainerIsStoppedOnlyWhenPodWinReadThatItIsStopped(string read, bool saysStopped)
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        kit.Launcher.Behavior = async (_, guard, _, token) =>
        {
            Assert.True(await guard.IsStillValidAsync(token));
            kit.Inspect = read switch
            {
                "stopped" => id => ShellUiKit.InspectJson(id, "web", running: false, user: "app"),
                "running" => id => ShellUiKit.InspectJson(id, "web", running: true, user: "app"),
                _ => _ => throw new InvalidOperationException("runtime text")
            };
            return new(ShellLaunchState.StartFailed);
        };

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default)).Completion;

        Assert.Equal("The shell didn't start", model.Outcome.Title);
        Assert.Equal(saysStopped, model.Outcome.Message.Contains("The container isn't running.", StringComparison.Ordinal));
        Assert.Contains("The terminal window shows why.", model.Outcome.Message);
    }

    [Fact]
    public async Task ALauncherThatThrowsLeavesNoPendingShellAndOneHonestBanner()
    {
        var kit = new ShellUiKit();
        kit.Launcher.Behavior = (_, _, report, _) =>
        {
            report.Report(ShellLaunchState.Pending);
            throw new InvalidOperationException("secret runtime text");
        };
        var model = kit.Model();

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default);
        await opened.Completion;

        Assert.True(kit.Shells.Counts.IsNone);
        Assert.Equal("", model.ShellStatus);
        Assert.Equal("The shell wasn't opened", model.Outcome.Title);
        Assert.Equal("PodWin couldn't prepare the request. Nothing was started in the container.", model.Outcome.Message);
        Assert.DoesNotContain("secret", model.Outcome.Message);
    }

    [Fact]
    public async Task AWindowThatClosesWhileTheShellIsOpenEndsTheLaunchWithoutAnException()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        using var window = new CancellationTokenSource();

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), Accept(), window.Token);
        window.Cancel();
        await opened.Completion;

        Assert.True(kit.Shells.Counts.IsNone);
        Assert.Equal("", model.ShellStatus);
    }

    [Fact]
    public async Task AResultIsShownOnlyWhilePodWinIsStillConnectedToTheSessionOfTheShell()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var end = new TaskCompletionSource<ShellLaunchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        kit.Launcher.Behavior = async (_, guard, report, token) =>
        {
            await guard.IsStillValidAsync(token);
            report.Report(ShellLaunchState.Running);
            return await end.Task;
        };

        var opened = await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default);
        model.SetMutationContext(null, null, null);
        end.SetResult(new(ShellLaunchState.Ended));
        await opened.Completion;

        Assert.False(model.Outcome.IsOpen);
        Assert.True(kit.Shells.Counts.IsNone);
    }

    [Fact]
    public async Task NothingRunsOnThePageOnceTheWindowDropsWhatWasPosted()
    {
        var kit = new ShellUiKit { PostAtOnce = false };
        kit.Launcher.Behavior = Returns(new(ShellLaunchState.Ended));
        var model = kit.Model();

        await (await model.OpenShellAsync(Assert.Single(model.Items), Accept(), default)).Completion;

        Assert.True(kit.Shells.Counts.IsNone);
        Assert.False(model.Outcome.IsOpen);
        Assert.NotEmpty(kit.Posted);
    }

    [Fact]
    public void APageThatWasConfiguredAgainFollowsOnlyTheNewList()
    {
        var oldKit = new ShellUiKit();
        var model = oldKit.Model();
        var newKit = new ShellUiKit();
        model.ConfigureShells(newKit.Host);

        using var oldShell = oldKit.Shells.Begin(ShellUiKit.Session, ShellUiKit.RunningId, "web");
        Assert.Equal("", model.ShellStatus);
        using var newShell = newKit.Shells.Begin(ShellUiKit.Session, ShellUiKit.RunningId, "web");
        Assert.Equal("Opening shell…", model.ShellStatus);
    }

    [Fact]
    public async Task ANewActionClosesTheBannerOfTheLastOne()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        model.Outcome.Show(new OperationReport(OperationResult.Failed, "Earlier failure"), ShellUiKit.Session);

        await model.OpenShellAsync(Assert.Single(model.Items), decline, default);

        Assert.False(model.Outcome.IsOpen);
    }

    // ---- The questions that name the shells

    [Theory]
    [InlineData(ContainerMutationAction.Stop, true)]
    [InlineData(ContainerMutationAction.Restart, true)]
    [InlineData(ContainerMutationAction.Delete, true)]
    [InlineData(ContainerMutationAction.Start, false)]
    public async Task StoppingRestartingOrDeletingAContainerNamesTheShellsInItAndStartingDoesNot(
        ContainerMutationAction action, bool named)
    {
        var kit = new ShellUiKit();
        var model = kit.Model(action == ContainerMutationAction.Start ? "exited" : "running");
        model.SetMutationContext(
            ShellUiKit.Session, ShellUiKit.Session,
            new RuntimeCapabilityContext("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        using var shell = kit.Shells.Begin(ShellUiKit.Session, ShellUiKit.RunningId, "web");
        using var elsewhere = kit.Shells.Begin(ShellUiKit.Session, ShellUiKit.OtherId, "db");
        ContainerMutationPrompt? prompt = null;

        await model.MutateAsync(
            Assert.Single(model.Items), action,
            (shown, _) =>
            {
                prompt = shown;
                return Task.FromResult<ContainerMutationOptions?>(null);
            },
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ => Task.FromResult(new Inventory([ShellUiKit.Row()], [], DateTimeOffset.UtcNow)),
            default);

        Assert.Equal(named, prompt!.Content.Explanation.Contains(
            "1 shell is open or opening in this container. It ends when the container stops.", StringComparison.Ordinal));
        Assert.DoesNotContain("2 shells", prompt.Content.Explanation);
    }
}
