using Microsoft.Extensions.Logging;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Policy;

public sealed class ManagedSetupNoticeTests
{
    private const string discoveryJson =
        """{"Client":{"Version":"3.1.0"},"Server":{"SessionManagerVersion":"3.1.0","Sessions":[{"ID":4,"Name":"UI smoke"}]}}""";
    private const string refusal = "Error code: WSLC_E_CONTAINER_DISABLED";
    private static readonly IUiStrings english = LocalizationTests.English;

    private static WslPolicySnapshot Snapshot(WslPolicyState containers) => new(
        new(containers), new(WslPolicyState.NotConfigured), RegistryAllowlist.NotConfigured);

    [Theory]
    // PodWin's reading explains early, before WSLc has answered.
    [InlineData(WslPolicyState.Blocked, WslcContainersAnswer.None, true)]
    [InlineData(WslPolicyState.Allowed, WslcContainersAnswer.None, false)]
    [InlineData(WslPolicyState.NotConfigured, WslcContainersAnswer.None, false)]
    // A reading that could not be made blocks nothing, because WSLc decides.
    [InlineData(WslPolicyState.CouldNotRead, WslcContainersAnswer.None, false)]
    // WSLc refuses: it wins over every reading, also over "Allowed" and over "not configured".
    [InlineData(WslPolicyState.Blocked, WslcContainersAnswer.Refused, true)]
    [InlineData(WslPolicyState.Allowed, WslcContainersAnswer.Refused, true)]
    [InlineData(WslPolicyState.NotConfigured, WslcContainersAnswer.Refused, true)]
    [InlineData(WslPolicyState.CouldNotRead, WslcContainersAnswer.Refused, true)]
    // WSLc accepts: it wins over a reading that says Blocked.
    [InlineData(WslPolicyState.Blocked, WslcContainersAnswer.Accepted, false)]
    [InlineData(WslPolicyState.Allowed, WslcContainersAnswer.Accepted, false)]
    [InlineData(WslPolicyState.NotConfigured, WslcContainersAnswer.Accepted, false)]
    [InlineData(WslPolicyState.CouldNotRead, WslcContainersAnswer.Accepted, false)]
    public void WslcsAnswerWinsAndTheReadingOnlyExplainsEarlier(
        WslPolicyState reading, WslcContainersAnswer answer, bool blocked)
    {
        Assert.Equal(blocked, ManagedSetupNotice.Blocks(Snapshot(reading), answer));
    }

    [Theory]
    [InlineData(WslcContainersAnswer.None, false)]
    [InlineData(WslcContainersAnswer.Accepted, false)]
    [InlineData(WslcContainersAnswer.Refused, true)]
    public void BeforeTheFirstReadOnlyWslcCanBlock(WslcContainersAnswer answer, bool blocked)
    {
        Assert.Equal(blocked, ManagedSetupNotice.Blocks(null, answer));
    }

    [Fact]
    public void AnAnswerCountsUntilWslcIsAskedAgainAndNoReadingTakesItBack()
    {
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var policy = new ManagedPolicy(() => new WslPolicyReader(registry).Read());
        var notice = new ManagedSetupNotice(policy, english);

        policy.Refresh();
        Assert.True(notice.Update());

        // WSLc accepts although the reading says Blocked. Neither the same reading nor a lifted policy nor a new block
        // after the answer changes that: only WSLc can, when it is asked again.
        policy.NoteAnswer(WslcContainersAnswer.Accepted);
        Assert.False(notice.Update());
        policy.Refresh();
        Assert.False(notice.Update());
        registry.Key("");
        policy.Refresh();
        Assert.False(notice.Update());
        registry.Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        policy.Refresh();
        Assert.Equal(WslcContainersAnswer.Accepted, policy.Answer);
        Assert.False(notice.Update());

        // WSLc is asked again: until it answers, the reading explains.
        policy.ForgetAnswer();
        Assert.Equal(WslcContainersAnswer.None, policy.Answer);
        Assert.True(notice.Update());

        // WSLc refuses although nothing is set. A policy that is set in the meantime and one that is lifted change nothing.
        registry.Key("");
        policy.Refresh();
        policy.NoteAnswer(WslcContainersAnswer.Refused);
        Assert.True(notice.Update());
        registry.Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 1));
        policy.Refresh();
        Assert.True(notice.Update());
    }

    [Fact]
    public void ANoticeThatChangesTellsTheCardThroughItsProperty()
    {
        var policy = new ManagedPolicy(() => Snapshot(WslPolicyState.Blocked));
        var notice = new ManagedSetupNotice(policy, english);
        var changed = new List<string?>();
        notice.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        notice.Update();
        notice.Update();
        policy.Refresh();
        notice.Update();
        policy.NoteAnswer(WslcContainersAnswer.Accepted);
        notice.Update();

        Assert.Equal([nameof(ManagedSetupNotice.IsBlocked), nameof(ManagedSetupNotice.IsBlocked)], changed);
        Assert.False(notice.IsBlocked);
    }

    [Fact]
    public void TheFirstStepSaysTheMessageWhileBlockedAndItsOwnTextOtherwise()
    {
        Assert.Equal("blocked", ManagedSetupNotice.Choose(true, "blocked", "Finish the checklist"));
        Assert.Equal("Finish the checklist", ManagedSetupNotice.Choose(false, "blocked", "Finish the checklist"));
    }

    [Theory]
    [InlineData(FirstRunPrerequisiteState.Ready, true, FirstRunPrerequisiteState.NeedsAttention)]
    [InlineData(FirstRunPrerequisiteState.Ready, false, FirstRunPrerequisiteState.Ready)]
    [InlineData(FirstRunPrerequisiteState.Checking, true, FirstRunPrerequisiteState.Checking)]
    [InlineData(FirstRunPrerequisiteState.Checking, false, FirstRunPrerequisiteState.Checking)]
    [InlineData(FirstRunPrerequisiteState.NeedsAttention, true, FirstRunPrerequisiteState.NeedsAttention)]
    [InlineData(FirstRunPrerequisiteState.NeedsAttention, false, FirstRunPrerequisiteState.NeedsAttention)]
    public void BlockedContainersTurnAReadyFirstStepIntoOneThatNeedsAttention(
        FirstRunPrerequisiteState state, bool blocked, FirstRunPrerequisiteState expected)
    {
        Assert.Equal(expected, ManagedSetupNotice.Gate(state, blocked));
    }

    [Fact]
    public void WhileContainersAreBlockedNoStateOfTheSessionStepOffersAnAction()
    {
        // The setup card applies the same order: the first step first, then the card projects the steps from it.
        foreach (var session in Enum.GetValues<FirstRunSessionSetupState>())
        {
            var ready = Project(FirstRunPrerequisiteState.Ready, session);
            var blocked = Project(ManagedSetupNotice.Gate(FirstRunPrerequisiteState.Ready, containersBlocked: true), session);

            Assert.Equal(FirstRunSetupAction.None, blocked.StorageAction);
            Assert.Equal(FirstRunSetupAction.None, blocked.SessionAction);
            Assert.Equal(FirstRunSetupAction.CheckAgain, blocked.PrerequisiteAction);
            Assert.True(blocked.IsVisible);
            // Without the block the same state offers what it always did, so the test would see the difference.
            if (session is FirstRunSessionSetupState.None)
                Assert.Equal(FirstRunSetupAction.Create, ready.SessionAction);
        }

        static FirstRunSetupProjection Project(FirstRunPrerequisiteState prerequisites, FirstRunSessionSetupState session) =>
            FirstRunSetupViewModel.Project(
                new(prerequisites, FirstRunStorageState.Ready, session, Connected: false, IsBusy: false), english);
    }

    [Fact]
    public void TheMessageNamesThePolicyAndTheAdministratorAndOffersCheckAgain()
    {
        var message = english.GetString("ManagedSetupContainersBlocked");

        Assert.Contains("\"Allow WSL container\"", message, StringComparison.Ordinal);
        Assert.Contains("administrator", message, StringComparison.Ordinal);
        Assert.Contains("choose " + english.GetString("PrerequisiteCheckAgain.Content"), message, StringComparison.Ordinal);
        Assert.Contains("can't create a session", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiscoveryReadsThePolicyThenAsksWslcAndNoLaterReadingTakesItsAnswerBack()
    {
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var runner = new ScriptedRunner(new CommandResult(0, discoveryJson, ""));
        var model = Model(runner, registry, out var prerequisites);

        Assert.Equal(0, model.Policy.Reads);
        Assert.False(model.ManagedSetup.Update());

        // PodWin checks first. The reading says Blocked, and WSLc answers anyway: WSLc wins.
        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.Equal(1, model.Policy.Reads);
        Assert.Equal(["", WslPolicyReader.RegistryAllowlistKeyName], registry.Reads);
        Assert.Equal([RuntimeOperation.Discover], prerequisites.Calls);
        Assert.Single(runner.Calls);
        Assert.Equal(WslcContainersAnswer.Accepted, model.Policy.Answer);
        Assert.False(model.ManagedSetup.Update());
        Assert.NotNull(model.Environment);

        // The person chooses Refresh on Environment. The reading is the same, and a reading never replaces WSLc's answer.
        model.EnvironmentPage.Managed.Refresh();

        Assert.Equal(2, model.Policy.Reads);
        Assert.Equal(WslcContainersAnswer.Accepted, model.Policy.Answer);
        Assert.False(model.ManagedSetup.Update());
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task AWslcRefusalBlocksWhereTheReadingSaysNothingAndCheckAgainRecoversWhenWslcAcceptsAgain()
    {
        var registry = new FakePolicyRegistry();
        var runner = new ScriptedRunner(new CommandResult(1, "", refusal), new CommandResult(0, discoveryJson, ""));
        var model = Model(runner, registry, out _);

        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.Null(model.Environment);
        Assert.True(model.Discovery.IsError);
        Assert.True(model.Discovery.ContainersRefused);
        Assert.Equal(english.GetString("WslcFailureContainersBlocked"), model.Discovery.Message);
        Assert.Equal(WslcContainersAnswer.Refused, model.Policy.Answer);
        Assert.Equal(WslPolicyState.NotConfigured, model.Policy.Snapshot!.Containers.State);
        Assert.True(model.ManagedSetup.Update());

        // The administrator lifts the policy. Check again reads it, and WSLc accepts.
        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.False(model.Discovery.ContainersRefused);
        Assert.Equal(WslcContainersAnswer.Accepted, model.Policy.Answer);
        Assert.False(model.ManagedSetup.Update());
        Assert.Equal(2, model.Policy.Reads);
    }

    [Fact]
    public async Task AFailureThatIsNotARefusalNeitherBlocksNorAcceptsAnything()
    {
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var runner = new ScriptedRunner(new CommandResult(1, "", "unrelated stderr"));
        var model = Model(runner, registry, out _);

        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.False(model.Discovery.ContainersRefused);
        Assert.Equal(WslcContainersAnswer.None, model.Policy.Answer);
        // PodWin's own reading explains: WSLc has not answered.
        Assert.True(model.ManagedSetup.Update());
    }

    [Fact]
    public async Task AskingWslcAgainForgetsItsLastAnswerEvenWhenTheNewAnswerNeverComes()
    {
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var runner = new ScriptedRunner(new CommandResult(0, discoveryJson, ""), new CommandResult(1, "", "unrelated stderr"));
        var model = Model(runner, registry, out _);

        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.Equal(WslcContainersAnswer.Accepted, model.Policy.Answer);
        Assert.False(model.ManagedSetup.Update());

        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        // The old success is not a success of this check, so only the reading is left to explain.
        Assert.Equal(WslcContainersAnswer.None, model.Policy.Answer);
        Assert.True(model.ManagedSetup.Update());
    }

    [Fact]
    public async Task ARefusalInThePrerequisiteReportCountsAsWslcsAnswer()
    {
        var runner = new ScriptedRunner(new CommandResult(0, discoveryJson, ""));
        var model = Model(runner, new FakePolicyRegistry(), out var prerequisites);
        prerequisites.Report = new([new(PrerequisiteFailure.SdkProbe, HResult: unchecked((int)0x8004060C))]);

        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.True(model.Discovery.ContainersRefused);
        Assert.Equal(WslcContainersAnswer.Refused, model.Policy.Answer);
        Assert.Empty(runner.Calls);

        prerequisites.Report = new([new(PrerequisiteFailure.SdkProbe, HResult: unchecked((int)0x8004060D))]);
        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        // A registry refusal is not a refusal of containers.
        Assert.False(model.Discovery.ContainersRefused);
        Assert.Equal(WslcContainersAnswer.None, model.Policy.Answer);
    }

    [Theory]
    [InlineData(0x8004060Bu)]
    [InlineData(0x8004060Du)]
    [InlineData(0x80040615u)]
    public async Task AnotherFailureThatWslcClassifiesIsNotARefusalOfContainersAndNoAnswer(uint hresult)
    {
        // PodWin must update (0x8004060B), the registry is refused (0x8004060D), WSL must update (0x80040615): each has
        // its own sentence, and none of them says that the organization turned off containers.
        var failure = new IOException("A classified failure.", unchecked((int)hresult));
        Assert.False(DiscoveryNotice.FromFailure(english, failure).ContainersRefused);
        Assert.True(DiscoveryNotice.FromFailure(
            english, new IOException("The refusal.", unchecked((int)0x8004060C))).ContainersRefused);

        var runner = new ScriptedRunner(new CommandResult(0, discoveryJson, ""));
        var model = Model(runner, new FakePolicyRegistry(), out var prerequisites);
        prerequisites.Report = new([new(PrerequisiteFailure.SdkProbe, HResult: unchecked((int)hresult))]);

        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.False(model.Discovery.ContainersRefused);
        Assert.Equal(WslcContainersAnswer.None, model.Policy.Answer);
        Assert.False(model.ManagedSetup.Update());
    }

    [Fact]
    public async Task ACanceledCheckLeavesTheAnswerNoneSoTheReadingStillExplains()
    {
        var registry = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        var model = new MainViewModel(new(new HangingRunner()), new Logger(), english, new FakeRuntimePrerequisites(),
            managedPolicy: new ManagedPolicy(() => new WslPolicyReader(registry).Read()));

        var pending = model.DiscoverCommand.ExecuteAsync(null);
        model.DiscoverCommand.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        Assert.Equal(1, model.Policy.Reads);
        Assert.Equal(WslcContainersAnswer.None, model.Policy.Answer);
        Assert.True(model.ManagedSetup.Update());
    }

    [Theory]
    [InlineData("regedit")]
    [InlineData("gpedit")]
    [InlineData("Group Policy Editor")]
    [InlineData("bypass")]
    [InlineData("workaround")]
    [InlineData("override")]
    [InlineData("turn on")]
    [InlineData("enable")]
    public void NoTextOfThePolicySuggestsAWayAroundIt(string forbidden)
    {
        var keys = new[]
        {
            "ManagedPolicyHeading", "ManagedPolicyCaption", "ManagedPolicyContainersBlocked", "ManagedPolicyContainersNotConfigured",
            "ManagedPolicyPrivilegedNote", "ManagedPolicyRegistriesNotConfigured", "ManagedPolicyRegistriesAllowedOne",
            "ManagedPolicyRegistriesAllowedMany", "ManagedPolicyCouldNotRead", "ManagedSetupContainersBlocked",
            "WslcFailureContainersBlocked", "WslcFailureRegistryBlocked"
        };

        Assert.All(keys, key => Assert.DoesNotContain(forbidden, english.GetString(key), StringComparison.OrdinalIgnoreCase));
    }

    private static MainViewModel Model(ScriptedRunner runner, FakePolicyRegistry registry, out FakeRuntimePrerequisites prerequisites)
    {
        prerequisites = new FakeRuntimePrerequisites();
        return new MainViewModel(new(runner), new Logger(), english, prerequisites,
            managedPolicy: new ManagedPolicy(() => new WslPolicyReader(registry).Read()));
    }

    // Each call takes the next result and repeats the last one.
    private sealed class ScriptedRunner(params CommandResult[] results) : ICommandRunner
    {
        private int next;
        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add([.. arguments]);
            return Task.FromResult(results[Math.Min(next++, results.Length - 1)]);
        }
    }

    private sealed class HangingRunner : ICommandRunner
    {
        public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new(0, "", "");
        }
    }

    private sealed class Logger : ILogger<MainViewModel>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => false;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }
    }
}
