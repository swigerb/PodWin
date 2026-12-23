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
    [InlineData("0x80370102 HCS_E_SERVICE_NOT_AVAILABLE.", WslcCommandFailureKind.SessionVirtualMachineUnavailable)]
    [InlineData("XHCS_E_SERVICE_NOT_AVAILABLE HCS_E_SERVICE_NOT_AVAILABLE",
        WslcCommandFailureKind.SessionVirtualMachineUnavailable)]
    [InlineData("HCS_E_SERVICE_NOT_AVAILABLE", WslcCommandFailureKind.SessionVirtualMachineUnavailable)]
    [InlineData("HCS_E_SERVICE_NOT_AVAILABLE\n", WslcCommandFailureKind.SessionVirtualMachineUnavailable)]
    [InlineData("xHCS_E_SERVICE_NOT_AVAILABLE", WslcCommandFailureKind.Unknown)]
    [InlineData("HCS_E_SERVICE_NOT_AVAILABLEx", WslcCommandFailureKind.Unknown)]
    [InlineData("_HCS_E_SERVICE_NOT_AVAILABLE", WslcCommandFailureKind.Unknown)]
    [InlineData("HCS_E_SERVICE_NOT_AVAILABLE_", WslcCommandFailureKind.Unknown)]
    [InlineData("hcs_e_service_not_available", WslcCommandFailureKind.Unknown)]
    [InlineData("", WslcCommandFailureKind.Unknown)]
    [InlineData("unrelated stderr", WslcCommandFailureKind.Unknown)]
    public async Task InventoryFailureClassificationRequiresWholeTokenInStderr(
        string stderr, WslcCommandFailureKind expected)
    {
        var runner = new FakeRunner(new CommandResult(7, "", stderr));

        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => new WslcClient(runner).ReadInventoryAsync(new(1, "test"), CancellationToken.None));

        Assert.Equal(7, failure.ExitCode);
        Assert.Equal(expected, failure.FailureKind);
    }

    [Fact]
    public async Task InventoryFailureDoesNotClassifyTokenFromStdout()
    {
        var runner = new FakeRunner(new CommandResult(
            7, "HCS_E_SERVICE_NOT_AVAILABLE ", "unrelated stderr"));

        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => new WslcClient(runner).ReadInventoryAsync(new(1, "test"), CancellationToken.None));

        Assert.Equal(WslcCommandFailureKind.Unknown, failure.FailureKind);
    }

    // What wslc prints when AllowWSLContainer is 0: the message, then "Error code: <name>", then a support link.
    private const string containersDisabledStderr =
        "Your organization has turned off WSL containers on this PC.\r\nError code: WSLC_E_CONTAINER_DISABLED\r\n" +
        "If this error was unexpected, please consider searching for existing issues or filing a new issue at " +
        "https://github.com/microsoft/WSL/issues\r\n";

    [Theory]
    [InlineData(containersDisabledStderr, WslcCommandFailureKind.ContainersBlockedByPolicy)]
    [InlineData("WSLC_E_CONTAINER_DISABLED", WslcCommandFailureKind.ContainersBlockedByPolicy)]
    [InlineData("HCS_E_SERVICE_NOT_AVAILABLE and WSLC_E_CONTAINER_DISABLED",
        WslcCommandFailureKind.ContainersBlockedByPolicy)]
    [InlineData("XWSLC_E_CONTAINER_DISABLED", WslcCommandFailureKind.Unknown)]
    [InlineData("WSLC_E_CONTAINER_DISABLEDx", WslcCommandFailureKind.Unknown)]
    [InlineData("_WSLC_E_CONTAINER_DISABLED_", WslcCommandFailureKind.Unknown)]
    [InlineData("wslc_e_container_disabled", WslcCommandFailureKind.Unknown)]
    [InlineData("Error code: WSLC_E_REGISTRY_BLOCKED_BY_POLICY", WslcCommandFailureKind.Unknown)]
    public async Task DiscoveryFailureNamesAPolicyBlockOnlyByTheWholeCodeNameInStderr(
        string stderr, WslcCommandFailureKind expected)
    {
        var runner = new FakeRunner(new CommandResult(1, "WSLC_E_CONTAINER_DISABLED", stderr));

        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => new WslcClient(runner).DiscoverAsync(CancellationToken.None));

        Assert.Equal(1, failure.ExitCode);
        Assert.Equal(expected, failure.FailureKind);
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task LogCommandUsesTheSameStderrOnlyClassificationRule()
    {
        var runner = new FakeRunner(new CommandResult(
            8, "", "HCS_E_SERVICE_NOT_AVAILABLE private log failure"));

        var failure = await Assert.ThrowsAsync<WslcCommandException>(() =>
            new WslcClient(runner).ReadLogsAsync(
                new(1, "test"), new("container", "name", "image", "running", "", ""), CancellationToken.None));

        Assert.Equal(WslcCommandFailureKind.SessionVirtualMachineUnavailable, failure.FailureKind);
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
            "3.0.3", "3.0.3", WslcSdk.PackageVersion, 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        var succeeded = await client.RemoveVolumeAsync(
            session, "data", capabilities, CancellationToken.None);

        Assert.Equal(expectedSuccess, succeeded);
        Assert.Equal(["--session", "Dev & Test", "volume", "remove", "data"], Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ContainerRemovalBuildsExactOptionArgumentVector(bool force, bool removeVolumes)
    {
        var id = new string('a', 64);
        var runner = new FakeRunner(new CommandResult(0, id + "\n", ""));
        var session = new RuntimeSession(4, "Dev & Test");
        var capabilities = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        var status = await new WslcClient(runner).RemoveContainerAsync(
            session, id, capabilities, force, removeVolumes, CancellationToken.None);

        Assert.Equal(ContainerLifecycleItemStatus.Succeeded, status);
        List<string> expected = ["--session", session.Name, "container", "rm"];
        if (force)
            expected.Add("--force");
        if (removeVolumes)
            expected.Add("--volumes");
        expected.Add(id);
        Assert.Equal(expected, Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(1, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n", "", ContainerLifecycleItemStatus.Failed)]
    [InlineData(0, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n", "", ContainerLifecycleItemStatus.Succeeded)]
    [InlineData(0, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\n", "", ContainerLifecycleItemStatus.Unknown)]
    [InlineData(0, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n", "", ContainerLifecycleItemStatus.Unknown)]
    [InlineData(0, "", "", ContainerLifecycleItemStatus.Unknown)]
    [InlineData(0, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n", "unexpected\n", ContainerLifecycleItemStatus.Unknown)]
    public async Task ContainerRemovalRequiresExactCliSuccessEcho(
        int exitCode, string output, string error, ContainerLifecycleItemStatus expected)
    {
        var id = new string('a', 64);
        var runner = new FakeRunner(new CommandResult(exitCode, output, error));
        var session = new RuntimeSession(4, "Dev & Test");
        var capabilities = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        var status = await new WslcClient(runner).RemoveContainerAsync(
            session, id, capabilities, false, false, CancellationToken.None);

        Assert.Equal(expected, status);
        Assert.Equal(
            ["--session", session.Name, "container", "rm", id],
            Assert.Single(runner.Calls));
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
