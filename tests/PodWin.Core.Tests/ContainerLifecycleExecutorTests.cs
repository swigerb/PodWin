using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerLifecycleExecutorTests
{
    private const string firstId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string secondId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(ContainerLifecycleAction.Start, "start")]
    [InlineData(ContainerLifecycleAction.Stop, "stop")]
    [InlineData(ContainerLifecycleAction.Restart, "restart")]
    public async Task ExecutesExactSessionArgvForEachConsentedTarget(ContainerLifecycleAction action, string subcommand)
    {
        var runner = new FakeRunner(new CommandResult(0, "private stdout", "private stderr"));
        var executor = new ContainerLifecycleExecutor(new WslcClient(runner));
        string[] ids = [firstId, secondId];

        var result = await executor.ExecuteAsync(session, action, ids, Consent(action, ids), capable, CancellationToken.None);

        Assert.All(result.Items, item => Assert.Equal(ContainerLifecycleItemStatus.Succeeded, item.Status));
        Assert.Equal(
            [
                ["--session", session.Name, "container", subcommand, firstId],
                ["--session", session.Name, "container", subcommand, secondId]
            ],
            runner.Arguments);
        Assert.All(result.Items, item =>
        {
            Assert.DoesNotContain("private", item.SafeMessage, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(ContainerLifecycleAction.Start, "start")]
    [InlineData(ContainerLifecycleAction.Stop, "stop")]
    [InlineData(ContainerLifecycleAction.Restart, "restart")]
    public async Task NonzeroExitIsFailedForEachActionWithExactArgv(
        ContainerLifecycleAction action, string subcommand)
    {
        var runner = new FakeRunner(new CommandResult(17, "private stdout", "private stderr"));
        var executor = new ContainerLifecycleExecutor(new WslcClient(runner));

        var result = await executor.ExecuteAsync(
            session, action, [firstId],
            Consent(action, [firstId]), capable, CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal(ContainerLifecycleItemStatus.Failed, item.Status);
        Assert.Equal("The container operation failed.", item.SafeMessage);
        Assert.DoesNotContain("private", item.SafeMessage, StringComparison.Ordinal);
        Assert.Equal([["--session", session.Name, "container", subcommand, firstId]], runner.Arguments);
    }

    [Fact]
    public async Task CancellationDuringCommandIsUnknownAndNeverSuccess()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new FakeRunner((_, token) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<CommandResult>(token);
        });
        var executor = new ContainerLifecycleExecutor(new WslcClient(runner));

        var result = await executor.ExecuteAsync(
            session, ContainerLifecycleAction.Start, [firstId],
            Consent(ContainerLifecycleAction.Start, [firstId]), capable, cancellation.Token);

        var item = Assert.Single(result.Items);
        Assert.Equal(ContainerLifecycleItemStatus.Unknown, item.Status);
        Assert.True(result.WasCanceled);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task TimeoutIsUnknownAndNeverSuccess()
    {
        var runner = new FakeRunner((_, _) =>
            Task.FromException<CommandResult>(new TimeoutException("private process details")));
        var executor = new ContainerLifecycleExecutor(new WslcClient(runner));

        var result = await executor.ExecuteAsync(
            session, ContainerLifecycleAction.Restart, [firstId],
            Consent(ContainerLifecycleAction.Restart, [firstId]), capable, CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal(ContainerLifecycleItemStatus.Unknown, item.Status);
        Assert.False(result.IsSuccess);
        Assert.DoesNotContain("private", item.SafeMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsentMustMatchExactSessionActionAndOrderedIdsBeforeDispatch()
    {
        var port = new FakePort();
        var executor = new ContainerLifecycleExecutor(port);
        string[] ids = [firstId, secondId];
        var mismatches = new[]
        {
            new ContainerLifecycleConsent(new(8, session.Name), ContainerLifecycleAction.Start, ids),
            new ContainerLifecycleConsent(session, ContainerLifecycleAction.Stop, ids),
            new ContainerLifecycleConsent(session, ContainerLifecycleAction.Start, [secondId, firstId]),
            new ContainerLifecycleConsent(session, ContainerLifecycleAction.Start, [firstId])
        };

        foreach (var consent in mismatches)
        {
            await Assert.ThrowsAsync<ContainerLifecycleConsentRequiredException>(() =>
                executor.ExecuteAsync(session, ContainerLifecycleAction.Start, ids, consent, capable, CancellationToken.None));
        }

        Assert.Empty(port.Calls);
        await Assert.ThrowsAsync<ContainerLifecycleConsentRequiredException>(() =>
            executor.ExecuteAsync(session, ContainerLifecycleAction.Start, ids, null, capable, CancellationToken.None));
        Assert.Empty(port.Calls);
    }

    [Theory]
    [InlineData("Other")]
    [InlineData("dev & Test")]
    public async Task ConsentMustMatchExactSessionNameIncludingCase(string consentSessionName)
    {
        var port = new FakePort();
        var executor = new ContainerLifecycleExecutor(port);
        string[] ids = [firstId];
        var consent = new ContainerLifecycleConsent(
            new RuntimeSession(session.Id, consentSessionName), ContainerLifecycleAction.Start, ids);

        await Assert.ThrowsAsync<ContainerLifecycleConsentRequiredException>(() =>
            executor.ExecuteAsync(session, ContainerLifecycleAction.Start, ids, consent, capable, CancellationToken.None));

        Assert.Empty(port.Calls);
    }

    [Fact]
    public void ConsentRejectsEmptyDuplicateOrMalformedIds()
    {
        Assert.Throws<ArgumentException>(() => new ContainerLifecycleConsent(session, ContainerLifecycleAction.Start, []));
        Assert.Throws<ArgumentException>(() =>
            new ContainerLifecycleConsent(session, ContainerLifecycleAction.Start, [firstId, firstId]));
        Assert.Throws<ArgumentException>(() =>
            new ContainerLifecycleConsent(session, ContainerLifecycleAction.Start, ["short"]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ContainerLifecycleConsent(session, (ContainerLifecycleAction)99, [firstId]));
    }

    private static ContainerLifecycleConsent Consent(ContainerLifecycleAction action, IEnumerable<string> ids) =>
        new(session, action, ids);

    private sealed class FakeRunner : ICommandRunner
    {
        private readonly Func<IReadOnlyList<string>, CancellationToken, Task<CommandResult>> run;

        public FakeRunner(CommandResult result) : this((_, _) => Task.FromResult(result)) { }

        public FakeRunner(Func<IReadOnlyList<string>, CancellationToken, Task<CommandResult>> run) => this.run = run;

        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            return run(arguments, cancellationToken);
        }
    }

    private sealed class FakePort : IContainerLifecyclePort
    {
        public List<string> Calls { get; } = [];

        public Task<bool> StartContainerAsync(RuntimeSession target, string id, RuntimeCapabilityContext context, CancellationToken token)
        {
            Calls.Add($"start:{target.Id}:{id}");
            return Task.FromResult(true);
        }

        public Task<bool> StopContainerAsync(RuntimeSession target, string id, RuntimeCapabilityContext context, CancellationToken token)
        {
            Calls.Add($"stop:{target.Id}:{id}");
            return Task.FromResult(true);
        }

        public Task<bool> RestartContainerAsync(RuntimeSession target, string id, RuntimeCapabilityContext context, CancellationToken token)
        {
            Calls.Add($"restart:{target.Id}:{id}");
            return Task.FromResult(true);
        }
    }
}
