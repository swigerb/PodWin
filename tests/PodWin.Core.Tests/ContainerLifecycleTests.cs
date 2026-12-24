using System.Globalization;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerLifecycleTests
{
    private const string containerId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData("start")]
    [InlineData("stop")]
    [InlineData("restart")]
    [InlineData("kill")]
    [InlineData("rm")]
    public void EveryActionBuildsTheExactDefaultArgumentVector(string action)
    {
        var actual = Build(action, new(7, "Dev & Test"), Known);

        Assert.Equal(["--session", "Dev & Test", "container", action, containerId], actual);
    }

    [Fact]
    public void OptionalMutationFlagsAreExplicitAndOrderedBeforeTheFullId()
    {
        Assert.Equal(
            ["--session", "owned", "container", "stop", "--time", "300", containerId],
            ContainerLifecycleCommandBuilder.BuildStop(new(0, "owned"), containerId, Known, 300));
        Assert.Equal(
            ["--session", "owned", "container", "restart", "--timeout", "60", containerId],
            ContainerLifecycleCommandBuilder.BuildRestart(new(0, "owned"), containerId, Known, 60));
        Assert.Equal(
            ["--session", "owned", "container", "kill", "--signal", "SIGTERM", containerId],
            ContainerLifecycleCommandBuilder.BuildKill(new(0, "owned"), containerId, Known, ContainerKillSignal.Terminate));
        Assert.Equal(
            ["--session", "owned", "container", "rm", "--force", "--volumes", containerId],
            ContainerLifecycleCommandBuilder.BuildRemove(new(0, "owned"), containerId, Known, force: true, removeVolumes: true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(300)]
    public void StopAndRestartAcceptBothTimeoutBounds(int seconds)
    {
        Assert.Equal(seconds.ToString(CultureInfo.InvariantCulture), ContainerLifecycleCommandBuilder
            .BuildStop(new(0, "owned"), containerId, Known, seconds)[^2]);
        Assert.Equal(seconds.ToString(CultureInfo.InvariantCulture), ContainerLifecycleCommandBuilder
            .BuildRestart(new(0, "owned"), containerId, Known, seconds)[^2]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void StopAndRestartRejectTimeoutsOutsideBounds(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContainerLifecycleCommandBuilder.BuildStop(new(0, "owned"), containerId, Known, seconds));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContainerLifecycleCommandBuilder.BuildRestart(new(0, "owned"), containerId, Known, seconds));
    }

    [Theory]
    [InlineData(ContainerKillSignal.Interrupt, "SIGINT")]
    [InlineData(ContainerKillSignal.Kill, "SIGKILL")]
    [InlineData(ContainerKillSignal.Terminate, "SIGTERM")]
    public void KillAcceptsOnlyTheExplicitSignalAllowlist(ContainerKillSignal signal, string expected)
    {
        Assert.Equal(
            ["--session", "owned", "container", "kill", "--signal", expected, containerId],
            ContainerLifecycleCommandBuilder.BuildKill(new(0, "owned"), containerId, Known, signal));
    }

    [Fact]
    public void KillRejectsSignalsOutsideTheAllowlist()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContainerLifecycleCommandBuilder.BuildKill(new(0, "owned"), containerId, Known, (ContainerKillSignal)99));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("stop")]
    [InlineData("restart")]
    [InlineData("kill")]
    [InlineData("rm")]
    public void EveryActionUsesTheSameQualifiedCapabilityGateInBothChannels(string action)
    {
        var store = Known with { Channel = RuntimeChannel.Store };

        Assert.Equal(
            Build(action, new(0, "owned"), Known),
            Build(action, new(0, "owned"), store));
    }

    [Theory]
    [InlineData("start", "3.0.2")]
    [InlineData("start", "2.9.9")]
    [InlineData("start", null)]
    [InlineData("stop", "3.0.2")]
    [InlineData("stop", "2.9.9")]
    [InlineData("stop", null)]
    [InlineData("restart", "3.0.2")]
    [InlineData("restart", "2.9.9")]
    [InlineData("restart", null)]
    [InlineData("kill", "3.0.2")]
    [InlineData("kill", "2.9.9")]
    [InlineData("kill", null)]
    [InlineData("rm", "3.0.2")]
    [InlineData("rm", "2.9.9")]
    [InlineData("rm", null)]
    public void EveryActionRejectsUnreviewedClientVersions(string action, string? clientVersion)
    {
        var capabilities = Known with { ClientVersion = clientVersion };

        var error = Assert.Throws<NotSupportedException>(() => Build(action, new(0, "owned"), capabilities));
        Assert.Equal("CLI preview requires a reviewed WSLc client version.", error.Message);
    }

    [Theory]
    [InlineData("start", "3.0.3")]
    [InlineData("start", "3.0.4")]
    [InlineData("start", "3.1.0")]
    [InlineData("stop", "3.0.3")]
    [InlineData("stop", "3.0.4")]
    [InlineData("stop", "3.1.0")]
    [InlineData("restart", "3.0.3")]
    [InlineData("restart", "3.0.4")]
    [InlineData("restart", "3.1.0")]
    [InlineData("kill", "3.0.3")]
    [InlineData("kill", "3.0.4")]
    [InlineData("kill", "3.1.0")]
    [InlineData("rm", "3.0.3")]
    [InlineData("rm", "3.0.4")]
    [InlineData("rm", "3.1.0")]
    public void EveryActionAcceptsReviewedClientVersions(string action, string clientVersion)
    {
        var capabilities = Known with { ClientVersion = clientVersion };

        Assert.Equal(["--session", "owned", "container", action, containerId], Build(action, new(0, "owned"), capabilities));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(0, " ")]
    [InlineData(0, "-x")]
    [InlineData(0, "--session")]
    [InlineData(0, "a\u0001b")]
    [InlineData(-1, "owned")]
    public void BuildersRejectInvalidSessions(int id, string name)
    {
        Assert.Throws<ArgumentException>(() => Build("start", new(id, name), Known));
    }

    [Theory]
    [InlineData(0xD800)]
    [InlineData(0xDC00)]
    public void BuildersRejectUnpairedSurrogatesInSessionName(int codeUnit)
    {
        var name = $"a{(char)codeUnit}b";

        Assert.Throws<ArgumentException>(() => Build("start", new(0, name), Known));
    }

    [Fact]
    public void BuildersAcceptWellFormedSurrogatePairInSessionName()
    {
        Assert.Equal(
            ["--session", "dev \uD83D\uDE80", "container", "start", containerId],
            Build("start", new(0, "dev \uD83D\uDE80"), Known));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("--" + containerId)]
    public void BuildersRejectNamesAndTruncatedOrOptionLikeIds(string id)
    {
        Assert.Throws<ArgumentException>(() =>
            ContainerLifecycleCommandBuilder.BuildStart(new(0, "owned"), id, Known));
    }

    [Fact]
    public async Task BulkAggregatorPreservesPartialFailureAndUsesSafeMessages()
    {
        string[] ids = [containerId, containerId.Replace('a', 'b'), containerId.Replace('a', 'c')];
        var outcomes = new[]
        {
            ContainerLifecycleItemStatus.Succeeded,
            ContainerLifecycleItemStatus.Failed,
            ContainerLifecycleItemStatus.Unknown
        };
        var calls = 0;

        var result = await ContainerLifecycleBulkAggregator.ExecuteAsync(
            ids,
            (_, _) => Task.FromResult(outcomes[calls++]),
            CancellationToken.None);

        Assert.Equal(ContainerLifecycleOverallStatus.PartialFailure, result.Status);
        Assert.False(result.IsSuccess);
        Assert.Equal(ids, result.Items.Select(item => item.ContainerId));
        Assert.Equal(outcomes, result.Items.Select(item => item.Status));
        Assert.Equal(
            [
                "The container operation succeeded.",
                "The container operation failed.",
                "The container operation outcome could not be confirmed."
            ],
            result.Items.Select(item => item.SafeMessage));
    }

    [Fact]
    public async Task CancellationBeforeAnItemLeavesItAndTheRemainderNotAttempted()
    {
        using var cancellation = new CancellationTokenSource();
        string[] ids = [containerId, containerId.Replace('a', 'b'), containerId.Replace('a', 'c')];
        var calls = 0;
        var result = await ContainerLifecycleBulkAggregator.ExecuteAsync(
            ids,
            (_, _) =>
            {
                calls++;
                cancellation.Cancel();
                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            cancellation.Token);

        Assert.Equal(1, calls);
        Assert.True(result.WasCanceled);
        Assert.Equal(ContainerLifecycleOverallStatus.Canceled, result.Status);
        Assert.Equal(
            [
                ContainerLifecycleItemStatus.Succeeded,
                ContainerLifecycleItemStatus.NotAttempted,
                ContainerLifecycleItemStatus.NotAttempted
            ],
            result.Items.Select(item => item.Status));
    }

    [Fact]
    public async Task CancellationDuringAnItemMarksItUnknownAndSkipsTheRemainder()
    {
        using var cancellation = new CancellationTokenSource();
        string[] ids = [containerId, containerId.Replace('a', 'b'), containerId.Replace('a', 'c')];
        var calls = 0;

        var result = await ContainerLifecycleBulkAggregator.ExecuteAsync(
            ids,
            (_, _) =>
            {
                if (calls++ == 1)
                {
                    cancellation.Cancel();
                    return Task.FromCanceled<ContainerLifecycleItemStatus>(cancellation.Token);
                }

                return Task.FromResult(ContainerLifecycleItemStatus.Succeeded);
            },
            cancellation.Token);

        Assert.Equal(2, calls);
        Assert.True(result.WasCanceled);
        Assert.Equal(
            [
                ContainerLifecycleItemStatus.Succeeded,
                ContainerLifecycleItemStatus.Unknown,
                ContainerLifecycleItemStatus.NotAttempted
            ],
            result.Items.Select(item => item.Status));
        Assert.Equal("The container operation outcome could not be confirmed.", result.Items[1].SafeMessage);
    }

    [Fact]
    public async Task UnexpectedExceptionsBecomeUnknownWithoutLeakingTheirText()
    {
        var result = await ContainerLifecycleBulkAggregator.ExecuteAsync(
            [containerId],
            (_, _) => Task.FromException<ContainerLifecycleItemStatus>(new InvalidOperationException("private runtime output")),
            CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal(ContainerLifecycleItemStatus.Unknown, item.Status);
        Assert.Equal("The container operation outcome could not be confirmed.", item.SafeMessage);
        Assert.DoesNotContain("private runtime output", item.SafeMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallbackCannotMarkAnAttemptedContainerNotAttempted()
    {
        var result = await ContainerLifecycleBulkAggregator.ExecuteAsync(
            [containerId],
            (_, _) => Task.FromResult(ContainerLifecycleItemStatus.NotAttempted),
            CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal(ContainerLifecycleItemStatus.Unknown, item.Status);
        Assert.False(result.IsSuccess);
    }

    private static IReadOnlyList<string> Build(
        string action, RuntimeSession session, RuntimeCapabilityContext capabilities) => action switch
    {
        "start" => ContainerLifecycleCommandBuilder.BuildStart(session, containerId, capabilities),
        "stop" => ContainerLifecycleCommandBuilder.BuildStop(session, containerId, capabilities),
        "restart" => ContainerLifecycleCommandBuilder.BuildRestart(session, containerId, capabilities),
        "kill" => ContainerLifecycleCommandBuilder.BuildKill(session, containerId, capabilities),
        "rm" => ContainerLifecycleCommandBuilder.BuildRemove(session, containerId, capabilities),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}
