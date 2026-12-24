using System.Runtime.InteropServices;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The session UI reaches the SDK through SessionLaunchFlowViewModel, SessionLaunchCoordinator and OwnedSessionService,
// which swallow the exception. These tests start at the flow and fail the fake SDK owner at each stage.
public sealed class SessionLaunchSdkFailureTests
{
    public enum Stage { Capability, CreateOwner, Start, Discovery }

    private const string unknownOutcome = "PodWin could not confirm the outcome. The session state is unknown.";
    private const string heldHint = "PodWin still holds this attempt. Close PodWin, then open it again.";

    // The WinRT projection raises COMException for a failed HRESULT, so PodWin has to handle that exact type.
    private static COMException Native(string message, int hresult)
    {
#pragma warning disable CA2201
        return new COMException(message, hresult);
#pragma warning restore CA2201
    }

    private static readonly (int HResult, string Reason)[] reasons =
    [
        (unchecked((int)0x8004060B),
            "This version of PodWin does not support the installed version of WSL. Check the Microsoft Store for a PodWin update."),
        (unchecked((int)0x80040615),
            "The installed version of WSL is too old for this action. Run wsl --update in a terminal, then try again."),
        (unchecked((int)0x8004060C),
            "Your organization has turned off WSL containers on this PC. Contact your administrator."),
        (unchecked((int)0x8004060D),
            "Your organization does not allow images from this registry. Use an allowed registry, or contact your administrator.")
    ];

    public static TheoryData<int, string, Stage, bool> Refusals
    {
        get
        {
            var data = new TheoryData<int, string, Stage, bool>();
            foreach (var (hresult, reason) in reasons)
            {
                data.Add(hresult, reason, Stage.Capability, false);
                foreach (var reconnect in new[] { false, true })
                {
                    data.Add(hresult, reason, Stage.CreateOwner, reconnect);
                    data.Add(hresult, reason, Stage.Start, reconnect);
                }
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task CreateAndReconnectSayWhyTheSdkRefused(int hresult, string reason, Stage stage, bool reconnect)
    {
        await using var rig = new Rig(stage, reconnect, Native(@"native text at C:\secret\owner", hresult));

        var state = await rig.RunAsync();

        // Before storage is touched nothing was started, so that refusal is a plain failure. After that PodWin
        // cannot know what the owner left behind, so it keeps the unknown outcome. It also holds the attempt until it
        // closes, and the text says so and says what to do.
        var untouched = stage == Stage.Capability;
        Assert.Equal(untouched ? SessionLaunchFlowState.Failed : SessionLaunchFlowState.OutcomeUnknown, state);
        Assert.Equal(!untouched, rig.Service.HoldsUnfinishedAttempt);
        // Containers turned off is WSLc's answer, and only that one: the setup card hears it at once, as a failure or as
        // an unknown result, at Create session and at Reconnect.
        Assert.Equal(hresult == unchecked((int)0x8004060C), rig.Flow.RefusedByPolicy);
        Assert.Equal(untouched ? reason : $"{reason} {unknownOutcome} {heldHint}", rig.Flow.StatusText);
        Assert.Equal(
            untouched ? null : LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecoveryHeld"),
            rig.Flow.RecoveryText);
        Assert.DoesNotContain("0x", rig.Flow.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("native text", rig.Flow.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", rig.Flow.StatusText, StringComparison.Ordinal);
        Assert.Equal(untouched ? 0 : 1, rig.OwnersCreated);
    }

    [Theory]
    [InlineData(Stage.Capability, false)]
    [InlineData(Stage.CreateOwner, false)]
    [InlineData(Stage.Start, true)]
    public async Task OtherSdkFailuresKeepTheGeneralText(Stage stage, bool reconnect)
    {
        await using var rig = new Rig(stage, reconnect, Native(@"native text at C:\secret\owner", unchecked((int)0x80004005)));

        var state = await rig.RunAsync();

        var untouched = stage == Stage.Capability;
        Assert.Equal(untouched ? SessionLaunchFlowState.Failed : SessionLaunchFlowState.OutcomeUnknown, state);
        Assert.Equal(untouched ? LocalizationTests.English.GetString("OwnedSessionUnavailable") : $"{unknownOutcome} {heldHint}",
            rig.Flow.StatusText);
        Assert.False(rig.Flow.RefusedByPolicy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenWslcDiscoveryNamesThePolicyTheFlowSaysSoBeforeAnythingStarts(bool reconnect)
    {
        // wslc info fails before it lists anything when containers are turned off by policy.
        await using var rig = new Rig(Stage.Discovery, reconnect, failure: null);

        var state = await rig.RunAsync();

        Assert.Equal(SessionLaunchFlowState.Failed, state);
        Assert.Equal(reasons[2].Reason, rig.Flow.StatusText);
        Assert.True(rig.Flow.RefusedByPolicy);
        Assert.Null(rig.Flow.RecoveryText);
        Assert.DoesNotContain("WSLC_E_", rig.Flow.StatusText, StringComparison.Ordinal);
        Assert.Equal(0, rig.OwnersCreated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusalIsHeardOnlyByTheCallThatGotItAndNotByALaterCallThatLearnedNothing(bool reconnect)
    {
        await using var rig = new Rig(Stage.Discovery, reconnect, failure: null);

        Assert.Equal(SessionLaunchFlowState.Failed, await rig.RunAsync());
        Assert.True(rig.Flow.RefusedByPolicy);

        // The administrator lifts the policy, and Check again hears WSLc accept. The person then opens Create session and
        // chooses Cancel. That says nothing about WSLc, so the setup card must not hear the older refusal again.
        var declined = await rig.RunAsync((_, _) => Task.FromResult(false), default);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, declined);
        Assert.False(rig.Flow.RefusedByPolicy);

        using var closing = new CancellationTokenSource();
        await closing.CancelAsync();
        Assert.Equal(SessionLaunchFlowState.Canceled, await rig.RunAsync((_, _) => Task.FromResult(true), closing.Token));
        Assert.False(rig.Flow.RefusedByPolicy);

        // A call that WSLc refuses again is new information, and it is heard.
        Assert.Equal(SessionLaunchFlowState.Failed, await rig.RunAsync());
        Assert.True(rig.Flow.RefusedByPolicy);
    }

    [Fact]
    public async Task TheCoordinatorCarriesTheCauseWithoutChangingWhatItReportsAboutTheSession()
    {
        foreach (var (hresult, _) in reasons)
        {
            await using var started = new Rig(Stage.Start, false, Native("native", hresult));
            var unknown = await started.Launch.CreateAsync(started.Request, started.Request, default);
            Assert.Equal(SessionLaunchFailureKind.OutcomeUnknown, unknown.FailureKind);
            Assert.Equal(WslcSdkFailures.Classify(hresult), unknown.SdkFailure);
            Assert.NotEqual(WslcSdkFailure.None, unknown.SdkFailure);

            await using var refused = new Rig(Stage.Capability, false, Native("native", hresult));
            var failed = await refused.Launch.CreateAsync(refused.Request, refused.Request, default);
            Assert.Equal(SessionLaunchFailureKind.Failed, failed.FailureKind);
            Assert.Equal(WslcSdkFailures.Classify(hresult), failed.SdkFailure);
        }

        await using var other = new Rig(Stage.Start, false, Native("native", unchecked((int)0x80004005)));
        var general = await other.Launch.CreateAsync(other.Request, other.Request, default);
        Assert.Equal(SessionLaunchFailureKind.OutcomeUnknown, general.FailureKind);
        Assert.Equal(WslcSdkFailure.None, general.SdkFailure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedSessionNameIsAKnownFailureAndPodWinHoldsTheAttemptUntilItCloses(bool reconnect)
    {
        const int alreadyExists = unchecked((int)0x800700B7);
        await using var rig = new Rig(Stage.Start, reconnect, Native(@"native text at C:\secret\owner", alreadyExists));

        var state = await rig.RunAsync();

        // WSLc created nothing, so this is a plain failure with its own text. It is not an unknown result. The start
        // failed after PodWin took its storage, so PodWin holds the attempt, and the text says to close PodWin.
        Assert.Equal(SessionLaunchFlowState.Failed, state);
        Assert.True(rig.Service.HoldsUnfinishedAttempt);
        Assert.Equal(
            "The session PodWin SDK refusal 333 is still running, because another program has it open. " +
            "PodWin still holds this attempt. Close that program, close PodWin, then open PodWin again.",
            rig.Flow.StatusText);
        Assert.Null(rig.Flow.RecoveryText);
        Assert.Equal(SessionSetupHold.NameInUse, rig.Flow.SetupHold);
        Assert.DoesNotContain("secret", rig.Flow.StatusText, StringComparison.Ordinal);
        Assert.Equal(1, rig.OwnersCreated);

        await using var coordinated = new Rig(Stage.Start, reconnect, Native("native", alreadyExists));
        var outcome = reconnect
            ? await coordinated.Launch.ReconnectAsync(coordinated.Request, coordinated.Request, default)
            : await coordinated.Launch.CreateAsync(coordinated.Request, coordinated.Request, default);
        Assert.Equal(SessionLaunchFailureKind.Failed, outcome.FailureKind);
        Assert.Equal(WslcSdkFailure.SessionNameInUse, outcome.SdkFailure);
    }

    [Fact]
    public async Task AnExistingFileBeforeTheStartIsNotATakenNameAndStaysAnUnknownResult()
    {
        await using var rig = new Rig(Stage.CreateOwner, false, Native("exists", unchecked((int)0x800700B7)));

        var state = await rig.RunAsync();

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
        Assert.Equal($"{unknownOutcome} {heldHint}", rig.Flow.StatusText);
        Assert.Equal(SessionSetupHold.ResultUnknown, rig.Flow.SetupHold);
    }

    private sealed class Rig : IAsyncDisposable
    {
        private static readonly RuntimeSession target = new(29, "PodWin SDK refusal 333");
        private readonly Factory factory;
        private readonly bool reconnect;

        public Rig(Stage stage, bool reconnect, Exception? failure)
        {
            this.reconnect = reconnect;
            Request = new SessionCreationRequest(target.Name, 4, 4096);
            factory = new Factory(stage, failure);
            var runner = new Runner(stage == Stage.Discovery);
            Service = new OwnedSessionService(
                new Storage(reconnect ? target : null), factory, new WslcClient(runner));
            Launch = new SessionLaunchCoordinator(Service);
            Flow = new SessionLaunchFlowViewModel(
                new OwnedSessionLaunchFlowActions(Service, Launch), LocalizationTests.English,
                PodWinChannelCapabilities.Direct);
        }

        public SessionCreationRequest Request { get; }
        public OwnedSessionService Service { get; }
        public SessionLaunchCoordinator Launch { get; }
        public SessionLaunchFlowViewModel Flow { get; }
        public int OwnersCreated => factory.Created;

        public Task<SessionLaunchFlowState> RunAsync() => RunAsync(Accept, default);

        public Task<SessionLaunchFlowState> RunAsync(
            Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken token) => reconnect
            ? Flow.ReconnectAsync(Request, confirm, token)
            : Flow.CreateAsync(Request, confirm, token);

        public ValueTask DisposeAsync()
        {
            Flow.Dispose();
            return Service.DisposeAsync();
        }

        private static Task<bool> Accept(SessionLaunchConfirmation confirmation, CancellationToken token) =>
            Task.FromResult(true);
    }

    private sealed class Factory(Stage stage, Exception? failure) : ISessionOwnerFactory
    {
        public int Created { get; private set; }

        public void EnsureCreateCapability()
        {
            if (stage == Stage.Capability)
                throw failure!;
        }

        public ISessionOwner Create(SessionCreationRequest request, string storagePath)
        {
            Created++;
            return stage == Stage.CreateOwner ? throw failure! : new Owner(stage == Stage.Start ? failure : null);
        }
    }

    private sealed class Owner(Exception? failure) : ISessionOwner
    {
        public event Action? Terminated;
        public void Start()
        {
            if (failure is not null)
                throw failure;
        }
        public void Terminate() => Terminated?.Invoke();
        public void Dispose() { }
    }

    private sealed class Storage(RuntimeSession? retained) : ISessionStorage, ISessionStorageLease
    {
        public string StoragePath => "private-storage";
        public RuntimeSession? ExpectedSession { get; private set; } = retained;
        public ISessionStorageLease CreateNew(SessionCreationRequest request) => this;
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) =>
            ExpectedSession is not null ? this : throw new IOException("No retained session.");
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        public void Dispose() { }
    }

    private sealed class Runner(bool policyBlocked) : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token) =>
            Task.FromResult(policyBlocked
                ? new CommandResult(1, "", "private text\r\nError code: WSLC_E_CONTAINER_DISABLED\r\n")
                : new CommandResult(0,
                    "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":[]}}", ""));
    }
}
