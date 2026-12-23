using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.App.Shell;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// #336. The ways into the PodWin session, with a failure at each step, on the real private storage in a scratch folder.
// The table below is the contract. Each row says what goes wrong, what the card and the flyout say and offer right after,
// and which cards the person passes on the way to a connected PodWin session. The person does what the card offers, and
// what its text says when it offers nothing: close and reopen PodWin, or remove the folder. A state that offers nothing
// and says nothing, a button that changes nothing, and a text that names a button that isn't there fail the test, so a
// new dead end shows up here first. Fakes behave like what they stand for: a lock stays held until PodWin closes, and a
// registered session stays registered until the program that keeps it open lets go. Not in the table: Repair access at
// startup, which needs a folder whose access list PodWin may repair.
[SupportedOSPlatform("windows")]
public sealed class SessionJourneyTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);
    private static readonly RuntimeSession externalSession = new(69, "UI smoke");
    private static readonly int generalFailure = unchecked((int)0x80004005);
    private static readonly int alreadyExists = unchecked((int)0x800700B7);
    private const long keptId = 29;
    private const long otherProgramsId = 50;
    private const int maximumMoves = 8;

    // What a failed reopen asks and what it says to do. A reopen never asks whether a session was "created".
    private const string opened = "whether the session was opened, and it still holds that attempt. Close PodWin";

    private enum Way { Startup, Create, Reopen, Switch }

    private enum Before { Fresh, Kept, KeptStillRegistered, KeptNameTaken, HalfCreated, KeptLocked, EmptyRoot, Running }

    private const FirstRunSessionSetupState held = FirstRunSessionSetupState.ResultUnknownHeld;
    private const FirstRunSessionSetupState reopenHeld = FirstRunSessionSetupState.ResultUnknownReopenHeld;
    private const FirstRunSessionSetupState nameHeld = FirstRunSessionSetupState.NameInUseHeld;
    private const FirstRunSessionSetupState nameInUse = FirstRunSessionSetupState.NameInUse;
    private const FirstRunSessionSetupState unusable = FirstRunSessionSetupState.Unusable;
    private const FirstRunSessionSetupState noSession = FirstRunSessionSetupState.None;
    private const FirstRunSessionSetupState kept = FirstRunSessionSetupState.Retained;
    private const FirstRunSessionSetupState emptyRoot = FirstRunSessionSetupState.EmptyPrivateRoot;
    private const FirstRunSessionSetupState sessionRuns = FirstRunSessionSetupState.Running;
    private const FirstRunSessionSetupState verifyFailed = FirstRunSessionSetupState.VerifyFailed;
    private const FirstRunSessionSetupState readFailed = FirstRunSessionSetupState.ReadFailed;
    private const FirstRunSessionSetupState stopped = FirstRunSessionSetupState.Stopped;
    private const FirstRunSessionSetupState checkFailed = FirstRunSessionSetupState.CheckFailed;
    private const FirstRunSessionSetupState connected = FirstRunSessionSetupState.Connected;

    private const FirstRunSetupAction checkAgain = FirstRunSetupAction.CheckAgain;
    private const FirstRunSetupAction checkAndConnect = FirstRunSetupAction.CheckAndConnect;
    private const FirstRunSetupAction reconnect = FirstRunSetupAction.Reconnect;
    private const FirstRunSetupAction connect = FirstRunSetupAction.Connect;
    private const FirstRunSetupAction removeEmptyRoot = FirstRunSetupAction.RemoveEmptyRoot;
    private const FirstRunSetupAction noAction = FirstRunSetupAction.None;

    private static readonly SessionFlyoutAction[] afterAHeldAttempt =
        [SessionFlyoutAction.CheckAgain, SessionFlyoutAction.Discover];

    private static readonly SessionFlyoutAction[] withASessionToCheck =
        [SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover];

    private static readonly SessionFlyoutAction[] withARunningSession =
        [SessionFlyoutAction.Connect, SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover];

    // One row per way in and per failing step. FirstCard, FirstAction, Says and FirstFlyout are what the person sees and
    // can do right after the failure. Path is every card that the person passes until PodWin is connected, which is
    // implied at the end.
    private sealed record Row(
        string Name, Way Way, Before Before,
        Action<Pc> Break, Action<Pc> Heal,
        FirstRunSessionSetupState FirstCard, FirstRunSetupAction FirstAction, string Says,
        SessionFlyoutAction[] FirstFlyout, FirstRunSessionSetupState[] Path)
    {
        public bool External { get; init; }
        public SessionSwitchPlan FirstPlan { get; init; }
        public int PressesBeforeHealing { get; init; }

        // The person checks the state from the flyout and connects with a second press, instead of Check & connect.
        public bool UsesCheckState { get; init; }
    }

    private static readonly Row[] table =
    [
        // ---- Create session (the card, the flyout, Create & connect) ----
        new("create: the session fails to start", Way.Create, Before.Fresh,
            pc => pc.World.StartFails = generalFailure, pc => pc.World.StartFails = null,
            held, checkAgain, "close PodWin", afterAHeldAttempt, [held, unusable, noSession]),
        new("create: another program has the name", Way.Create, Before.Fresh,
            pc => pc.World.StartFails = alreadyExists, pc => pc.World.StartFails = null,
            nameHeld, checkAgain, "another program has it open", afterAHeldAttempt, [nameHeld, unusable, noSession]),
        new("create: another program takes the name after the list was read", Way.Create, Before.Fresh,
            pc => pc.World.AnotherProgramKeepsOpen(new RuntimeSession(otherProgramsId, request.Name)),
            pc => pc.World.OtherProgramLetsGo(),
            nameInUse, checkAgain, "another program has it open", afterAHeldAttempt, [nameInUse, noSession])
        {
            PressesBeforeHealing = 1
        },
        new("create: the owner can't be made", Way.Create, Before.Fresh,
            pc => pc.World.OwnerCreationFails = true, pc => pc.World.OwnerCreationFails = false,
            held, checkAgain, "close PodWin", afterAHeldAttempt, [held, unusable, noSession]),
        new("create: the new registration isn't listed", Way.Create, Before.Fresh,
            pc => pc.World.RegistrationHidden = true, pc => pc.World.RegistrationHidden = false,
            held, checkAgain, "close PodWin", afterAHeldAttempt, [held, unusable, noSession]),
        new("create: step 2 fails", Way.Create, Before.Fresh,
            pc => pc.World.CheckFails = true, pc => pc.World.CheckFails = false,
            verifyFailed, checkAndConnect, "Step 2 of 3 failed", withASessionToCheck, [verifyFailed])
        {
            PressesBeforeHealing = 1
        },
        new("create: step 3 fails", Way.Create, Before.Fresh,
            pc => pc.World.ListsFail = true, pc => pc.World.ListsFail = false,
            readFailed, connect, "Step 3 of 3 failed", withARunningSession, [readFailed])
        {
            PressesBeforeHealing = 1
        },
        new("create: step 2 fails, then Check state and a separate Connect", Way.Create, Before.Fresh,
            pc => pc.World.CheckFails = true, pc => pc.World.CheckFails = false,
            verifyFailed, checkAndConnect, "Step 2 of 3 failed", withASessionToCheck, [verifyFailed, sessionRuns])
        {
            UsesCheckState = true
        },
        new("create: the session stops right after it starts", Way.Create, Before.Fresh,
            pc => pc.World.SessionStops = true, pc => pc.World.SessionStops = false,
            stopped, noAction, "Restart PodWin", withASessionToCheck, [stopped, kept]),
        new("create: a kept session appeared after the card was shown", Way.Create, Before.Fresh,
            pc => pc.SomeoneKeptAFolder(ready: true), pc => { },
            kept, reconnect, "can be reopened", [SessionFlyoutAction.Reconnect, SessionFlyoutAction.Discover], [kept]),
        new("create: a half-made folder appeared after the card was shown", Way.Create, Before.Fresh,
            pc => pc.SomeoneKeptAFolder(ready: false), pc => { },
            unusable, noAction, "remove the folder", [SessionFlyoutAction.Discover], [unusable, noSession]),

        // ---- Reopen a kept session whose registration is gone (Reconnect) ----
        new("reopen: the session fails to start", Way.Reopen, Before.Kept,
            pc => pc.World.StartFails = generalFailure, pc => pc.World.StartFails = null,
            reopenHeld, checkAgain, opened, afterAHeldAttempt, [reopenHeld, kept]),
        new("reopen: another program has the name", Way.Reopen, Before.Kept,
            pc => pc.World.StartFails = alreadyExists, pc => pc.World.StartFails = null,
            nameHeld, checkAgain, "another program has it open", afterAHeldAttempt, [nameHeld, kept]),
        new("reopen: another program's session has the name under another ID", Way.Reopen, Before.KeptNameTaken,
            pc => { }, pc => pc.World.OtherProgramLetsGo(),
            nameInUse, checkAgain, "another program has it open", afterAHeldAttempt, [nameInUse, kept])
        {
            PressesBeforeHealing = 1
        },
        new("reopen: the owner can't be made", Way.Reopen, Before.Kept,
            pc => pc.World.OwnerCreationFails = true, pc => pc.World.OwnerCreationFails = false,
            reopenHeld, checkAgain, opened, afterAHeldAttempt, [reopenHeld, kept]),
        new("reopen: the new registration isn't listed", Way.Reopen, Before.Kept,
            pc => pc.World.RegistrationHidden = true, pc => pc.World.RegistrationHidden = false,
            reopenHeld, checkAgain, opened, afterAHeldAttempt, [reopenHeld, kept]),
        new("reopen: step 2 fails", Way.Reopen, Before.Kept,
            pc => pc.World.CheckFails = true, pc => pc.World.CheckFails = false,
            verifyFailed, checkAndConnect, "Step 2 of 3 failed", withASessionToCheck, [verifyFailed])
        {
            PressesBeforeHealing = 1
        },
        new("reopen: step 3 fails", Way.Reopen, Before.Kept,
            pc => pc.World.ListsFail = true, pc => pc.World.ListsFail = false,
            readFailed, connect, "Step 3 of 3 failed", withARunningSession, [readFailed]),

        // ---- Reopen a session that another program keeps registered ----
        new("reopen registered: the session fails to start", Way.Reopen, Before.KeptStillRegistered,
            pc => pc.World.StartFails = generalFailure, pc => pc.World.StartFails = null,
            reopenHeld, checkAgain, opened, afterAHeldAttempt, [reopenHeld, kept]),
        new("reopen registered: WSLc refuses the name", Way.Reopen, Before.KeptStillRegistered,
            pc => pc.World.StartFails = alreadyExists,
            pc =>
            {
                pc.World.StartFails = null;
                pc.World.OtherProgramLetsGo();
            },
            nameHeld, checkAgain, "another program has it open", afterAHeldAttempt, [nameHeld, kept]),
        new("reopen registered: step 2 fails", Way.Reopen, Before.KeptStillRegistered,
            pc => pc.World.CheckFails = true, pc => pc.World.CheckFails = false,
            verifyFailed, checkAndConnect, "Step 2 of 3 failed", withASessionToCheck, [verifyFailed]),

        // ---- Switch to PodWin session (from another program's session) ----
        new("switch: creating, the session fails to start", Way.Switch, Before.Fresh,
            pc => pc.World.StartFails = generalFailure, pc => pc.World.StartFails = null,
            connected, noAction, "an attempt to create it. Close PodWin, then open it again",
            [SessionFlyoutAction.Disconnect], [unusable, noSession])
        {
            External = true,
            FirstPlan = SessionSwitchPlan.None
        },
        new("switch: reopening, the session fails to start", Way.Switch, Before.Kept,
            pc => pc.World.StartFails = generalFailure, pc => pc.World.StartFails = null,
            connected, noAction, "an attempt to open it. Close PodWin, then open it again",
            [SessionFlyoutAction.Disconnect], [kept])
        {
            External = true,
            FirstPlan = SessionSwitchPlan.None
        },
        new("switch: creating, step 2 fails", Way.Switch, Before.Fresh,
            pc => pc.World.CheckFails = true, pc => pc.World.CheckFails = false,
            connected, noAction, "Switch to it", [SessionFlyoutAction.CheckState, SessionFlyoutAction.Disconnect], [])
        {
            External = true,
            FirstPlan = SessionSwitchPlan.Check
        },
        new("switch: reopening, step 3 fails after the connection closed", Way.Switch, Before.Kept,
            pc => pc.World.ListsFail = true, pc => pc.World.ListsFail = false,
            readFailed, connect, "Step 3 of 3 failed", withARunningSession, [readFailed])
        {
            External = true
        },
        new("switch: reopening, another program's session has the name", Way.Switch, Before.KeptNameTaken,
            pc => { }, pc => pc.World.OtherProgramLetsGo(),
            connected, noAction, "Disconnect, then choose Check again", [SessionFlyoutAction.Disconnect],
            [nameInUse, kept])
        {
            External = true,
            FirstPlan = SessionSwitchPlan.None
        },
        new("switch: using the running session, step 3 fails after the connection closed", Way.Switch, Before.Running,
            pc => pc.World.ListsFail = true, pc => pc.World.ListsFail = false,
            readFailed, connect, "Step 3 of 3 failed", withARunningSession, [readFailed])
        {
            External = true
        },

        // ---- Opening PodWin with something kept ----
        new("startup: the kept folder is half made", Way.Startup, Before.HalfCreated,
            pc => { }, pc => { },
            unusable, noAction, "remove the folder", [SessionFlyoutAction.Discover], [unusable, noSession]),
        new("startup: an empty private folder blocks Create session", Way.Startup, Before.EmptyRoot,
            pc => { }, pc => { },
            emptyRoot, removeEmptyRoot, "Remove it before creating the session", [SessionFlyoutAction.RemoveEmptyRoot],
            [emptyRoot, noSession]),
        new("startup: another program holds the kept folder", Way.Startup, Before.KeptLocked,
            pc => { }, pc => pc.Unlock(),
            checkFailed, checkAgain, "couldn't check", afterAHeldAttempt, [checkFailed, kept])
        {
            PressesBeforeHealing = 1
        }
    ];

    public static TheoryData<string> Names()
    {
        var names = new TheoryData<string>();
        foreach (var row in table)
            names.Add(row.Name);
        return names;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task EveryWayIntoTheSessionEndsInOneAndNoStateIsADeadEnd(string name)
    {
        var row = Assert.Single(table, candidate => candidate.Name == name);
        await using var pc = await Pc.OpenAsync(row.Before, row.External);
        pc.UsesCheckState = row.UsesCheckState;
        row.Break(pc);
        await pc.StartAsync(row.Way);

        // What the person sees and can do right after the failure.
        var screen = pc.Look();
        Assert.Equal(row.FirstCard, screen.Card);
        Assert.Equal(row.FirstAction, screen.CardAction);
        Assert.Contains(row.Says, screen.CardText + " " + screen.Guidance, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(row.FirstFlyout, screen.Primary);
        Assert.Equal(row.FirstPlan, screen.Plan);
        screen.AssertEveryButtonItNamesIsOffered();

        // The person presses what is offered while the cause is still there. It must not lead to a state with no way on.
        for (var press = 0; press < row.PressesBeforeHealing; press++)
        {
            await pc.FollowAsync(screen);
            screen = pc.Look();
            screen.AssertHasAWayForward();
            screen.AssertEveryButtonItNamesIsOffered();
            Assert.True(screen.Card == row.FirstCard || screen.Connection != "none",
                $"{row.Name}: pressing the offer left the card at {screen.Card}.");
        }

        // The cause is fixed, as the text says. The person follows the card to a connected PodWin session, and every
        // press now moves on: a press that leaves the same screen without a report is a button that does nothing.
        row.Heal(pc);
        var seen = new List<FirstRunSessionSetupState>();
        if (row.Way != Way.Switch)
            seen.Add(row.FirstCard);
        string? previous = null;
        for (var move = 0; move < maximumMoves && pc.Connection != "podwin"; move++)
        {
            screen = pc.Look();
            screen.AssertHasAWayForward();
            screen.AssertEveryButtonItNamesIsOffered();
            if (screen.Connection == "none" && seen.LastOrDefault() != screen.Card)
                seen.Add(screen.Card);
            Assert.False(screen.Key == previous && !pc.Reported,
                $"{row.Name}: a button that does nothing. {screen.Card} offers {screen.CardAction}, and pressing " +
                $"\"{pc.Moves.LastOrDefault()}\" changed nothing and said nothing.");
            previous = screen.Key;
            await pc.FollowAsync(screen);
        }

        Assert.Equal("podwin", pc.Connection);
        Assert.Equal(row.Path, seen);
    }

    // The review showed settings, and those run. Another PodWin replaces the kept folder while the person reads the review,
    // so the folder has other settings by the time PodWin prepares the session. A preparation that read the folder again
    // would reopen the session under settings that nobody reviewed. The real preparation reopens only what was reviewed,
    // which the folder no longer has: it refuses, nothing starts, and the connection stays open.
    [Fact]
    public async Task AKeptFolderThatChangesWhileTheReviewIsOpenIsNeverReopenedUnderSettingsNobodyReviewed()
    {
        await using var pc = await Pc.OpenAsync(Before.Kept, external: true);
        var other = new SessionCreationRequest(request.Name, request.CpuCount + 2, request.MemorySizeInMB * 2);

        var result = await pc.SwitchAsync(whileReviewing: () => pc.ReplaceTheKeptFolder(other));

        Assert.Equal(SessionSwitchOutcome.FailedBeforeClose, result.Outcome);
        Assert.IsType<SessionSwitchPrepareException>(result.Failure);
        Assert.Equal("external", pc.Connection);
        Assert.Equal(0, pc.World.Starts);
        Assert.Empty(pc.World.Created);
    }

    // A session that the switch creates has the settings that the person chose, which are the ones that the review showed.
    [Fact]
    public async Task ASessionThatTheSwitchCreatesHasExactlyTheSettingsThatThePersonChoseAndTheReviewShowed()
    {
        await using var pc = await Pc.OpenAsync(Before.Fresh, external: true);
        var chosen = new SessionCreationRequest(request.Name, 3, 3072);

        var result = await pc.SwitchAsync(settingsToChoose: chosen);

        Assert.Equal(SessionSwitchOutcome.Switched, result.Outcome);
        Assert.Equal(chosen, Assert.Single(pc.World.Created));
        Assert.Equal("podwin", pc.Connection);
    }

    // WSLc keeps a session that another program holds open after PodWin let go of its owner, and only that session. Each
    // program keeps its own, so PodWin's session leaves the list when PodWin lets go, also while another program keeps a
    // different session open, as it does while PodWin is connected to that session.
    [Fact]
    public void OnlyASessionThatItsOwnProgramKeepsOpenStaysListedAfterPodWinLetsGo()
    {
        var world = new World();
        world.AnotherProgramKeepsOpen(externalSession);
        var owner = world.Create(request, "unused");
        owner.Start();
        Assert.Equal([externalSession.Name, request.Name], world.Listed.Select(session => session.Name));

        owner.Dispose();

        Assert.Equal([externalSession.Name], world.Listed.Select(session => session.Name));

        var sameName = new World();
        sameName.AnotherProgramKeepsOpen(new RuntimeSession(keptId, request.Name));
        var second = sameName.Create(request, "unused");
        second.Start();
        second.Dispose();

        Assert.Equal([request.Name], sameName.Listed.Select(session => session.Name));
    }

    // A screen reader says each text of the card. Each button that a text names must be one that the card or the flyout
    // offers right then, or the text sends the person to a button that isn't there. A state that offers nothing says what
    // to do in words, such as "Restart PodWin, then choose Reconnect", and names buttons that come after the restart.
    [Fact]
    public void TheCheckThatFindsATextNamingAMissingButtonCatchesIt()
    {
        var screen = new Screen("none", FirstRunSessionSetupState.Started, "Close that program, then select Check again.",
            checkAndConnect, [SessionFlyoutAction.CheckState, SessionFlyoutAction.Discover], null, SessionSwitchPlan.None, "");

        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(screen.AssertEveryButtonItNamesIsOffered);
        Assert.Contains("Check again", failure.Message, StringComparison.Ordinal);
    }

    private sealed record Screen(
        string Connection, FirstRunSessionSetupState Card, string CardText, FirstRunSetupAction CardAction,
        IReadOnlyList<SessionFlyoutAction> Primary, string? Guidance, SessionSwitchPlan Plan, string Notice)
    {
        private static readonly (string Label, FirstRunSetupAction? Card, SessionFlyoutAction? Flyout)[] buttons =
        [
            (english.GetString("FirstRunActionCheckAndConnect"), FirstRunSetupAction.CheckAndConnect, null),
            (english.GetString("FirstRunActionCheckAgain"), FirstRunSetupAction.CheckAgain, SessionFlyoutAction.CheckAgain),
            (english.GetString("FirstRunActionCreate"), FirstRunSetupAction.Create, SessionFlyoutAction.Create),
            (english.GetString("FirstRunActionReconnect"), FirstRunSetupAction.Reconnect, SessionFlyoutAction.Reconnect),
            (english.GetString("OwnedSessionObserveButton.Content"), null, SessionFlyoutAction.CheckState)
        ];

        public string Key => string.Join("|", Connection, Card, CardText, CardAction, string.Join(",", Primary), Plan);

        public void AssertEveryButtonItNamesIsOffered()
        {
            if (CardAction == noAction || Connection != "none")
                return;
            foreach (var text in new[] { CardText, Notice })
                foreach (var (label, card, flyout) in buttons)
                {
                    if (!Regex.IsMatch(text, @"\b" + Regex.Escape(label) + @"(?!\w)", RegexOptions.None, TimeSpan.FromSeconds(1)))
                        continue;
                    var offered = card is { } cardAction && CardAction == cardAction ||
                        flyout is { } flyoutAction && Primary.Contains(flyoutAction);
                    Assert.True(offered,
                        $"{Card}: \"{text}\" names {label}, and nothing offers it. The card offers {CardAction}; " +
                        $"the flyout offers {string.Join(", ", Primary)}.");
                }
        }

        // A person is never left with nothing: a button, or a text that says what to do, which a few states do by design.
        public void AssertHasAWayForward()
        {
            var textOnly = Card is unusable or stopped || Connection != "none";
            Assert.True(CardAction != noAction || textOnly || Plan != SessionSwitchPlan.None,
                $"Dead end: {Card} offers no action and says nothing to do: \"{CardText}\"");
        }
    }

    // The PC: the private storage on disk, PodWin's service and flow over it, and WSLc with the other programs.
    private sealed class Pc : IAsyncDisposable
    {
        private readonly string parent = Path.Combine(
            AppContext.BaseDirectory, "podwin-journey-" + Guid.NewGuid().ToString("N")[..12]);
        private FileStream? lockOnTheRecord;
        private IReadOnlyList<RuntimeSession>? listing;
        private RetainedSessionProbeResult retained = RetainedSessionProbeResult.Unknown;
        private bool probeExhausted;
        private int probesCompleted;

        private Pc()
        {
            Directory.CreateDirectory(parent);
            Root = Path.Combine(parent, "direct");
            Storage = new PrivateSessionStorage(Root);
            (Service, Flow) = Open();
        }

        public World World { get; } = new();
        public string Root { get; }
        public PrivateSessionStorage Storage { get; }
        public OwnedSessionService Service { get; private set; }
        public SessionLaunchFlowViewModel Flow { get; private set; }

        // Who PodWin is connected to: "none", "external" (another program's session), or "podwin".
        public string Connection { get; private set; } = "none";

        // The person checks the state from the flyout and then connects with a second press.
        public bool UsesCheckState { get; set; }

        // The moves of the person, and whether the last one ended with a report that says what it found.
        public List<string> Moves { get; } = [];
        public bool Reported { get; private set; }

        public static async Task<Pc> OpenAsync(Before before, bool external)
        {
            var pc = new Pc();
            switch (before)
            {
                case Before.Kept or Before.KeptStillRegistered or Before.KeptNameTaken or Before.KeptLocked:
                    // An earlier PodWin run kept a ready folder for session 29.
                    using (var lease = pc.Storage.CreateNew(request))
                        lease.MarkReady(new RuntimeSession(keptId, request.Name));
                    break;
                case Before.HalfCreated:
                    // A setup that didn't finish: the ownership record exists, and no session was ever recorded.
                    pc.Storage.CreateNew(request).Dispose();
                    break;
                case Before.EmptyRoot:
                    // What a removed session leaves behind: the private folder, with nothing in it.
                    string storagePath;
                    using (var lease = pc.Storage.CreateNew(request))
                        storagePath = lease.StoragePath;
                    Directory.Delete(storagePath);
                    File.Delete(Path.Combine(pc.Root, "owner-v2.json"));
                    break;
            }
            if (before == Before.KeptStillRegistered)
                pc.World.AnotherProgramKeepsOpen(new RuntimeSession(keptId, request.Name));
            if (before == Before.KeptNameTaken)
                pc.World.AnotherProgramKeepsOpen(new RuntimeSession(otherProgramsId, request.Name));
            if (before == Before.KeptLocked)
                pc.lockOnTheRecord = new FileStream(
                    Path.Combine(pc.Root, "owner-v2.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            await pc.StartUpAsync();
            // PodWin made its session and runs it. The connection below is another program's, so the session runs detached.
            if (before == Before.Running)
                await pc.CreateAsync();
            if (external)
            {
                pc.World.AnotherProgramKeepsOpen(externalSession);
                await pc.DiscoverAsync();
                pc.Connection = "external";
            }
            return pc;
        }

        public void Unlock()
        {
            lockOnTheRecord?.Dispose();
            lockOnTheRecord = null;
        }

        // A folder that appeared after PodWin read the disk, such as one that a second PodWin made. The card still
        // offers Create session until something reads the folder again.
        public void SomeoneKeptAFolder(bool ready)
        {
            using var lease = Storage.CreateNew(request);
            if (ready)
                lease.MarkReady(new RuntimeSession(keptId, request.Name));
        }

        // The kept folder is replaced by one that has other settings, as when another PodWin made it while the person
        // read a review.
        public void ReplaceTheKeptFolder(SessionCreationRequest settings)
        {
            Directory.Delete(Root, recursive: true);
            using var lease = Storage.CreateNew(settings);
            lease.MarkReady(new RuntimeSession(keptId, settings.Name));
        }

        public Task StartAsync(Way way) => way switch
        {
            Way.Create => CreateAsync(),
            Way.Reopen => ReopenAsync(),
            Way.Switch => SwitchAsync(),
            _ => Task.CompletedTask
        };

        // What the shell does when it opens: discovery, then the read of the kept folder.
        private async Task StartUpAsync()
        {
            await DiscoverAsync();
            Probe();
        }

        public async Task DiscoverAsync()
        {
            Flow.BeginDiscovery();
            var environment = await new WslcClient(World).DiscoverAsync(CancellationToken.None);
            listing = environment.Sessions;
            Flow.ApplyDiscoveredSessions(environment.Sessions);
        }

        // The same read and the same rules as RetainedSessionProbeCoordinator, without its retries: a folder that
        // can't be read answers Unknown, the last known answer stays, and the read is over.
        private void Probe()
        {
            if (!RetainedSessionProbePolicy.ShouldProbe(Flow.IsBusy, Flow.Target is not null))
                return;
            var outcome = Storage.ProbeRetainedSessionWithRepairPath(request);
            probeExhausted = outcome.State == RetainedSessionProbeResult.Unknown;
            retained = RetainedSessionProbePolicy.KeepLastOnUnknown(retained, outcome.State);
            probesCompleted++;
        }

        public Screen Look()
        {
            var isConnected = Connection != "none";
            var running = Flow.Target is not null && Flow.State == SessionState.Running && !Flow.IsBusy &&
                Flow.FlowState is not (SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown) &&
                !isConnected;
            // The card: the same facts that the shell hands to FirstRunSetupViewModel.
            var session = FirstRunSetupViewModel.SessionStateFrom(new()
            {
                IsConnected = isConnected,
                IsAwaitingConsent = Flow.IsAwaitingConsent,
                IsBusy = Flow.IsBusy,
                IsLaunchingOrObserving = Flow.FlowState is SessionLaunchFlowState.Launching or SessionLaunchFlowState.Observing,
                HasTarget = Flow.Target is not null,
                IsRunning = running,
                IsStopped = Flow.State == SessionState.Stopped,
                HasFailedOrUnknownOutcome = Flow.FlowState is SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown,
                Retained = retained,
                IsRetainedProbeInFlight = false,
                IsRetainedProbeExhausted = probeExhausted && retained == RetainedSessionProbeResult.Unknown,
                Step = Flow.SetupStep,
                FailedStep = Flow.FailedStep,
                Hold = Flow.SetupHold,
                HoldHeldByPodWin = Flow.SetupHoldHeldByPodWin
            });
            var storage = retained == RetainedSessionProbeResult.Unknown
                ? probeExhausted ? FirstRunStorageState.CheckFailed : FirstRunStorageState.Checking
                : FirstRunStorageState.Ready;
            var card = FirstRunSetupViewModel.Project(
                new(FirstRunPrerequisiteState.Ready, storage, session, isConnected, Flow.IsBusy,
                    SessionName: Flow.SetupHoldName,
                    BlockingStoragePath: session == unusable ? Root : null,
                    CheckReport: Flow.SetupCheckReport, CheckSerial: Flow.SetupCheckSerial),
                english);

            // The flyout: the same facts that the shell hands to SessionFlyoutState.
            var input = new SessionStatusInput(
                Connection == "none" ? null : Connection == "external" ? externalSession.Name : request.Name,
                Connection == "podwin", ContainerInventoryState.Ready,
                Connection == "external" ? externalSession.Name : null,
                Flow.Target is not null, Flow.State, SessionStatusOperation.None,
                Flow.FlowState == SessionLaunchFlowState.OutcomeUnknown, Flow.FlowState == SessionLaunchFlowState.Failed,
                false, false, true, true, true,
                RetainedSession: retained, RetainedSessionProbeFailed: probeExhausted,
                SetupHold: Flow.SetupHold, SetupHoldHeldByPodWin: Flow.SetupHoldHeldByPodWin);
            var flyout = SessionFlyoutState.Calculate(input, english);
            return new(Connection, session, card.SessionStatus, card.SessionAction,
                flyout.Actions.Primary, flyout.Guidance, flyout.SwitchPlan, Flow.StatusText);
        }

        // The person does what the card offers, and what its text says when it offers nothing.
        public async Task FollowAsync(Screen screen)
        {
            Reported = false;
            if (screen.Connection == "external")
            {
                if (screen.Plan != SessionSwitchPlan.None)
                    await SwitchAsync();
                else if (screen.Guidance == english.GetString("SessionFlyoutGuidanceExternalHeld") ||
                    screen.Guidance == english.GetString("SessionFlyoutGuidanceExternalHeldReopen"))
                    await RestartAsync();
                else if (screen.Guidance == english.GetString("SessionFlyoutGuidanceExternalCheck"))
                    Disconnect();
                else
                    Assert.Fail($"Dead end while connected to another session: the flyout says \"{screen.Guidance}\".");
                return;
            }

            switch (screen.CardAction)
            {
                case FirstRunSetupAction.Create:
                    await CreateAsync();
                    break;
                case FirstRunSetupAction.Reconnect:
                    await ReopenAsync();
                    break;
                case FirstRunSetupAction.CheckAndConnect when UsesCheckState:
                    await CheckStateAsync();
                    break;
                case FirstRunSetupAction.CheckAndConnect:
                    await CheckAndConnectAsync();
                    break;
                case FirstRunSetupAction.RemoveEmptyRoot:
                    RemoveTheEmptyFolder();
                    break;
                case FirstRunSetupAction.Connect:
                    await ConnectFromTheCardAsync();
                    break;
                case FirstRunSetupAction.CheckAgain when screen.Card is held or reopenHeld or nameHeld:
                    // The text says to close PodWin, then open it again.
                    await RestartAsync();
                    break;
                case FirstRunSetupAction.CheckAgain:
                    await CheckAgainAsync();
                    break;
                case FirstRunSetupAction.None when screen.Card == stopped:
                    await RestartAsync();
                    break;
                case FirstRunSetupAction.None when screen.Card == unusable:
                    await RemoveTheFolderAsync();
                    break;
                default:
                    Assert.Fail($"Dead end: {screen.Card} offers {screen.CardAction}: \"{screen.CardText}\"");
                    break;
            }
        }

        // The flyout's Disconnect: the card shows again, and its Check again can run.
        private void Disconnect()
        {
            Moves.Add("disconnect");
            Connection = "none";
        }

        // ---- The moves. Each runs the calls that the shell runs, in the order that it runs them. ----

        // Create & connect (SessionFlyoutPresenter.CreateOwnedSessionAsync).
        public async Task CreateAsync()
        {
            Moves.Add("create");
            Flow.AuthorizeConsolidatedConnect();
            var state = await Flow.CreateAsync(request, Accept, CancellationToken.None);
            var target = Flow.Target;
            var completion = await OwnedSessionCreateCompletionPolicy.CompleteAsync(
                state,
                state == SessionLaunchFlowState.ReadyForObservation && Flow.State == SessionState.Running && target is not null,
                () => Task.FromResult(true),
                () => ConnectAsync(target!),
                () => Flow.ConsentedConnectionCompleted(target!),
                CancellationToken.None);
            if (Flow.SetupStep == SessionSetupStep.Reading)
                Flow.EndReadingLists(failed: completion.ConnectionFailure is not null);
            Probe();
        }

        // Reconnect & connect (SessionFlyoutPresenter.ReconnectOwnedSessionAsync).
        public async Task ReopenAsync()
        {
            Moves.Add("reopen");
            Flow.AuthorizeConsolidatedConnect();
            var settings = Storage.ReadRetainedSessionRequest() ?? request;
            await EndConnectingOperationAsync(await Flow.ReconnectAsync(settings, Accept, CancellationToken.None));
        }

        // Check & connect (SessionFlyoutPresenter.CheckAndConnectOwnedSessionAsync).
        public async Task CheckAndConnectAsync()
        {
            Moves.Add("check and connect");
            Flow.AuthorizeConsolidatedConnect();
            await EndConnectingOperationAsync(await Flow.ObserveAsync(Accept, CancellationToken.None));
        }

        // The flyout's Check state (SessionFlyoutPresenter.ObserveOwnedSessionAsync): one check with its own consent. It
        // connects nothing, so a running session then waits for the person to choose Connect.
        public async Task CheckStateAsync()
        {
            Moves.Add("check state");
            await Flow.ObserveAsync(Accept, CancellationToken.None);
            Probe();
        }

        // The card's and the flyout's Remove empty folder (SessionFlyoutPresenter.RemoveEmptySessionRootAsync): after the
        // person confirmed the folder, PodWin removes it and reads the folder again.
        public void RemoveTheEmptyFolder()
        {
            Moves.Add("remove the empty folder");
            Storage.RemoveEmptyPrivateSessionRoot();
            Probe();
        }

        // Step 3 of Reconnect & connect and Check & connect (SessionFlyoutPresenter.RunConnectingOperationAsync).
        private async Task EndConnectingOperationAsync(SessionLaunchFlowState state)
        {
            Exception? failure = null;
            if (state is SessionLaunchFlowState.ReadyForObservation or SessionLaunchFlowState.Running &&
                Flow.State == SessionState.Running && Flow.Target is { } target)
            {
                try
                {
                    await ConnectAsync(target);
                    Flow.ConsentedConnectionCompleted(target);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failure = exception;
                }
            }
            if (Flow.SetupStep == SessionSetupStep.Reading)
                Flow.EndReadingLists(failed: failure is not null);
            Probe();
        }

        // The card's Connect, after step 3 failed or after a running session was left (MainWindow.ConnectSessionAsync).
        public async Task ConnectFromTheCardAsync()
        {
            Moves.Add("connect");
            try
            {
                await ConnectAsync(Flow.Target!);
            }
            catch (IOException)
            {
                // The shell shows its operation-failure notice. The card keeps saying that step 3 failed.
            }
        }

        // The shell's connection: the same checks that ConnectOwnedAfterConsentAsync and the connection service make.
        private async Task ConnectAsync(RuntimeSession target)
        {
            if (Flow.Target != target || Flow.State != SessionState.Running)
                throw new IOException("Session unavailable");
            var fresh = await new WslcClient(World).DiscoverAsync(CancellationToken.None);
            if (!fresh.Sessions.Contains(target))
                throw new IOException("The session changed.");
            if (World.ListsFail)
                throw new IOException("The lists could not be read.");
            Connection = "podwin";
            Flow.ConnectionSucceeded(target);
        }

        // The card's and the flyout's Check again (SessionFlyoutPresenter.CheckAgainAsync).
        public async Task CheckAgainAsync()
        {
            Moves.Add("check again");
            var serial = Flow.SetupCheckSerial;
            await Flow.CheckAgainAsync(new Ports(this), CancellationToken.None);
            Reported = Flow.SetupCheckSerial != serial;
        }

        private sealed class Ports(Pc pc) : ISetupCheckPorts
        {
            public bool IsClosing => false;

            public IReadOnlyList<RuntimeSession>? DiscoveredSessions() => pc.listing;

            public Task DiscoverAsync() => pc.DiscoverAsync();

            public Task<FolderRead> ReadFoldersAsync(CancellationToken cancellationToken)
            {
                var before = pc.retained;
                var completed = pc.probesCompleted;
                pc.Probe();
                var answered = pc.probesCompleted != completed && !pc.probeExhausted;
                return Task.FromResult(new FolderRead(before, answered ? pc.retained : null));
            }
        }

        // Switch to PodWin session (SessionFlyoutPresenter.SwitchToPodWinSessionAsync).
        public async Task<SessionSwitchResult> SwitchAsync(
            SessionCreationRequest? settingsToChoose = null, Action? whileReviewing = null)
        {
            Moves.Add("switch");
            var result = await SessionSwitchFlow.RunAsync(
                new SwitchPorts(this, settingsToChoose, whileReviewing), CancellationToken.None);
            if (Flow.SetupStep == SessionSetupStep.Reading)
                Flow.EndReadingLists(failed: result.Outcome == SessionSwitchOutcome.FailedAfterClose);
            Probe();
            return result;
        }

        private sealed class SwitchPorts(
            Pc pc, SessionCreationRequest? settingsToChoose = null, Action? whileReviewing = null) : ISessionSwitchPorts
        {
            public RuntimeSession? Connection => pc.Connection == "external" ? externalSession : null;

            public SessionSwitchPlan CurrentPlan() => pc.Look().Plan;

            public string? WhyCreateIsRefused() => null;

            public Task<SessionCreationRequest?> ChooseSettingsAsync(CancellationToken cancellationToken) =>
                Task.FromResult<SessionCreationRequest?>(settingsToChoose ?? request);

            public SessionSwitchReview Describe(SessionSwitchPlan plan, RuntimeSession connection, SessionCreationRequest? chosen) =>
                SessionSwitchRules.Review(
                    plan, connection, chosen,
                    plan == SessionSwitchPlan.Reopen ? pc.Storage.ReadRetainedSessionRequest() ?? request : null,
                    pc.Flow.Target);

            // The person reads the review. Whatever changes meanwhile happens here.
            public Task<bool> ReviewAsync(SessionSwitchReview review, CancellationToken cancellationToken)
            {
                whileReviewing?.Invoke();
                return Task.FromResult(true);
            }

            // The real preparation of the shell: SessionFlyoutPresenter hands the review to this very class.
            public Task<RuntimeSession> PrepareAsync(SessionSwitchReview review, CancellationToken cancellationToken) =>
                new SessionSwitchPreparation(pc.Flow, (_, _) => Task.FromResult(true))
                    .PrepareAsync(review, cancellationToken);

            public void CloseConnection(RuntimeSession connection) => pc.Connection = "none";

            public async Task ConnectToPodWinSessionAsync(RuntimeSession target, CancellationToken cancellationToken)
            {
                pc.Flow.BeginReadingLists();
                await pc.ConnectAsync(target);
                pc.Flow.ConsentedConnectionCompleted(target);
            }
        }

        // Closing PodWin releases the lease and the owner, and opening it again starts with a new service and a new flow.
        // The connection is gone with the window.
        public async Task RestartAsync()
        {
            Moves.Add("restart");
            await Service.DisposeAsync();
            await ReopenPodWinAsync();
        }

        // Closes PodWin, removes the folder that the card shows, and opens PodWin again, as the user guide says.
        public async Task RemoveTheFolderAsync()
        {
            Moves.Add("remove the folder");
            await Service.DisposeAsync();
            Directory.Delete(Root, recursive: true);
            await ReopenPodWinAsync();
        }

        private async Task ReopenPodWinAsync()
        {
            Connection = "none";
            (Service, Flow) = Open();
            retained = RetainedSessionProbeResult.Unknown;
            probeExhausted = false;
            await StartUpAsync();
        }

        private (OwnedSessionService, SessionLaunchFlowViewModel) Open()
        {
            var service = new OwnedSessionService(Storage, World, new WslcClient(World));
            var flow = new SessionLaunchFlowViewModel(
                new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
                english, PodWinChannelCapabilities.Direct);
            return (service, flow);
        }

        public async ValueTask DisposeAsync()
        {
            Unlock();
            await Service.DisposeAsync();
            Directory.Delete(parent, true);
        }
    }

    private static Task<bool> Accept(SessionLaunchConfirmation confirmation, CancellationToken token) =>
        Task.FromResult(true);

    // WSLc and the other programs. It is what PodWin meets when it opens again: a session that another program keeps open
    // stays registered after PodWin let go of its owner.
    private sealed class World : ICommandRunner, ISessionOwnerFactory
    {
        private readonly List<RuntimeSession> listed = [];
        private long nextId = 70;

        // The names of the sessions that another program keeps open. Each program keeps its own: a session that PodWin
        // started leaves the list when PodWin lets go, also while another program keeps a different session open.
        private readonly HashSet<string> keptOpenByOthers = [];

        public int? StartFails { get; set; }
        public bool OwnerCreationFails { get; set; }
        public bool RegistrationHidden { get; set; }
        public bool CheckFails { get; set; }
        public bool ListsFail { get; set; }
        public bool SessionStops { get; set; }

        // The settings of every owner that PodWin made, and how many of them started a session.
        public List<SessionCreationRequest> Created { get; } = [];
        public int Starts { get; private set; }

        // The sessions that WSLc lists right now.
        public IReadOnlyList<RuntimeSession> Listed => listed;

        public void AnotherProgramKeepsOpen(RuntimeSession session)
        {
            listed.Add(session);
            keptOpenByOthers.Add(session.Name);
        }

        // The program that keeps a session under PodWin's name lets go of it.
        public void OtherProgramLetsGo()
        {
            listed.RemoveAll(session => session.Name == request.Name);
            keptOpenByOthers.Remove(request.Name);
        }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (arguments.SequenceEqual(["info", "--format", "json"]))
            {
                var visible = RegistrationHidden ? listed.Where(session => session.Name != request.Name) : listed;
                var sessions = string.Join(",", visible.Select(session => $"{{\"ID\":{session.Id},\"Name\":\"{session.Name}\"}}"));
                return Task.FromResult(new CommandResult(0,
                    "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":[" +
                    sessions + "]}}", ""));
            }
            // The check of step 2 reads the containers and the images of the exact session. Nothing else is a call that
            // a test may make.
            if (arguments is ["--session", _, "container", "list", ..])
                return Task.FromResult(CheckFails
                    ? new CommandResult(1, "", "WSLc could not read the session")
                    : new CommandResult(0, "", ""));
            if (arguments is ["--session", _, "image", "list", ..])
                return Task.FromResult(new CommandResult(0, "", ""));
            return Task.FromResult(new CommandResult(1, "", "not allowed in a test"));
        }

        public ISessionOwner Create(SessionCreationRequest creation, string storagePath)
        {
            if (OwnerCreationFails)
                throw new IOException("no owner");
            Created.Add(creation);
            return new Owner(this, creation.Name);
        }

        // WSLc keeps the session that another program holds, and lists a new one for a session that it starts.
        private void Register(string name)
        {
            if (listed.Any(session => session.Name == name))
                return;
            listed.Add(new RuntimeSession(nextId++, name));
        }

        private void Release(string name)
        {
            if (!keptOpenByOthers.Contains(name))
                listed.RemoveAll(session => session.Name == name);
        }

        private sealed class Owner(World world, string name) : ISessionOwner
        {
            public event Action? Terminated;

            public void Start()
            {
                world.Starts++;
                if (world.StartFails is { } failure)
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
                    throw new COMException("start failed", failure);
#pragma warning restore CA2201
                world.Register(name);
                if (world.SessionStops)
                    Terminated?.Invoke();
            }

            public void Terminate() { }

            public void Dispose() => world.Release(name);
        }
    }
}
