using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class WslcClientTests
{
    [Fact]
    public async Task DiscoveryNeverResolvesADefaultSession()
    {
        var runner = new FakeRunner(new CommandResult(0,
            """{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":4,"Name":"Dev"}]}}""", ""));
        Assert.Equal([new RuntimeSession(4, "Dev")],
            await new ExternalSessionDiscovery(new WslcClient(runner)).ListAsync(CancellationToken.None));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task BothInventoryCommandsAreExplicitlyScopedAndIncludeStoppedContainers()
    {
        var runner = new FakeRunner(new(0, "", ""), new(0, "", ""));
        var inventory = await new WslcClient(runner).ReadInventoryAsync(new(4, "Dev & Test"), CancellationToken.None);
        Assert.Empty(inventory.Containers);
        Assert.Equal(
            ["--session", "Dev & Test", "container", "list", "--all", "--no-trunc", "--format", "json"],
            runner.Calls[0]);
        Assert.Equal(
            ["--session", "Dev & Test", "image", "list", "--all", "--no-trunc", "--format", "json"],
            runner.Calls[1]);
    }

    [Fact]
    public async Task FailedCommandDoesNotPublishEvenValidOutputOrReadImages()
    {
        var runner = new FakeRunner(new CommandResult(5, "", "Access denied"));
        var exception = await Assert.ThrowsAsync<WslcCommandException>(
            () => new WslcClient(runner).ReadInventoryAsync(new(1, "test"), CancellationToken.None));
        Assert.Equal(5, exception.ExitCode);
        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task ImageFailurePreventsPartialInventorySuccess()
    {
        var runner = new FakeRunner(new(0, "", ""), new(6, "", "Image store unavailable"));
        await Assert.ThrowsAsync<WslcCommandException>(
            () => new WslcClient(runner).ReadInventoryAsync(new(1, "test"), CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("--default")]
    public async Task InvalidSessionNeverFallsBackToDefault(string name)
    {
        var runner = new FakeRunner();
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => new WslcClient(runner).ReadInventoryAsync(new(1, name), CancellationToken.None));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task ContainerStderrIsPreservedWhenLogsExitSuccessfully()
    {
        var runner = new FakeRunner(new CommandResult(0, "stdout\n", "container stderr\n"));
        var logs = await new WslcClient(runner).ReadLogsAsync(
            new(1, "test"), new("abc", "web", "nginx", "running", "Up", ""), CancellationToken.None);
        Assert.Equal("container stderr\n", logs.StandardError);
        Assert.Equal(
            ["--session", "test", "container", "logs", "--tail", "200", "--timestamps", "abc"],
            Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task LeadingOptionInContainerIdCannotBecomeACommandFlag()
    {
        var runner = new FakeRunner();
        await Assert.ThrowsAsync<ArgumentException>(() => new WslcClient(runner).ReadLogsAsync(
            new(1, "test"), new("--follow", "web", "nginx", "running", "Up", ""), CancellationToken.None));
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(9, false)]
    [InlineData(-1, false)]
    [InlineData(255, false)]
    public async Task VolumeRemovalUsesExitCodeAsConfirmation(
        int exitCode, bool expectedSuccess)
    {
        var runner = new FakeRunner(new CommandResult(exitCode, "private output", "private path and stderr"));
        var client = new WslcClient(runner);
        var session = new RuntimeSession(4, "Dev & Test");
        var capabilities = new RuntimeCapabilityContext(
            "3.0.3", "3.0.3", "3.0.3", 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        var succeeded = await client.RemoveVolumeAsync(
            session, "data", capabilities, CancellationToken.None);

        Assert.Equal(expectedSuccess, succeeded);
        Assert.Equal(["--session", "Dev & Test", "volume", "remove", "data"], Assert.Single(runner.Calls));
    }

    private sealed class FakeRunner(params CommandResult[] results) : ICommandRunner
    {
        private readonly Queue<CommandResult> responses = new(results);
        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(arguments.ToArray());
            return Task.FromResult(responses.Dequeue());
        }
    }
}
