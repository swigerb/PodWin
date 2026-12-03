using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerResourceUsageViewModelTests
{
    private static readonly RuntimeSession target = new(70, "PodWin");

    [Fact]
    public async Task OpenAndCancelTakeZeroSamples()
    {
        var reads = 0;
        var model = Create((_, _) =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]);
        });
        Eligible(model);

        Assert.Equal(0, reads);
        Assert.False(await model.ReadWithConsentAsync((_, _) => Task.FromResult(false), default));
        Assert.Equal(0, reads);
        Assert.Equal(ContainerResourceUsageState.Canceled, model.State);
    }

    [Fact]
    public async Task EachConfirmedReadTakesExactlyOneFiniteSnapshot()
    {
        var reads = 0;
        var model = Create((_, _) =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
                [Sample("id", "name", "12.50%", "64MiB / 1GiB")]);
        });
        Eligible(model);

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(1, reads);
        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(2, reads);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task StoppedExternalOrUnqualifiedTargetsDoNotDispatch(
        bool exactOwner, bool running, bool qualified)
    {
        var reads = 0;
        var model = Create((_, _) =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]);
        });
        model.UpdateContext(new(
            target, exactOwner ? target : new RuntimeSession(69, "External"),
            running ? SessionState.Running : SessionState.Stopped, qualified,
            "why unavailable"));

        Assert.False(model.CanRead);
        Assert.Equal("why unavailable", model.UnavailableReason);
        Assert.False(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task OwnerLossDuringReadDoesNotPublishPartialOrLateRows()
    {
        var completion = new TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var model = Create((_, _) => completion.Task);
        Eligible(model);
        var reading = model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default);
        await WaitUntilAsync(() => model.IsBusy);

        model.UpdateContext(new(null, target, SessionState.Running, true));
        completion.SetResult([Sample("late", "late", "9%", "9MiB / 1GiB")]);

        Assert.True(await reading);
        Assert.Empty(model.Rows);
        Assert.Null(model.CaptureTime);
        Assert.True(model.IsStale);
        Assert.Equal(ContainerResourceUsageState.Stale, model.State);
    }

    [Fact]
    public async Task SuccessfulEmptySnapshotIsDistinctFromFailure()
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]));
        Eligible(model);

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Empty(model.Rows);
        Assert.NotNull(model.CaptureTime);
        Assert.Equal(ContainerResourceUsageState.Empty, model.State);
        Assert.False(model.IsStale);
    }

    [Fact]
    public async Task MissingMetricsAreNotReportedWhileReportedZeroRemainsZero()
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
            [
                Sample("missing", "missing", "garbage", "Not available"),
                Sample("zero", "zero", "0.00%", "0B / 1GiB")
            ]));
        Eligible(model);

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(["Not reported", "Not reported"], model.Rows[0] is var missing
            ? new[] { missing.Cpu, missing.Memory }
            : []);
        Assert.Equal(["0.00%", "0B / 1GiB"], new[] { model.Rows[1].Cpu, model.Rows[1].Memory });
    }

    [Fact]
    public async Task FailedRefreshMarksPreviousValuesStale()
    {
        var fail = false;
        var model = Create((_, _) => fail
            ? Task.FromException<IReadOnlyList<ContainerStatsSample>>(new IOException("failed"))
            : Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
                [Sample("id", "name", "1%", "1MiB / 1GiB")]));
        Eligible(model);
        await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default);
        fail = true;

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Single(model.Rows);
        Assert.True(model.IsStale);
        Assert.Equal(ContainerResourceUsageState.Failed, model.State);
        Assert.Contains("failed", model.Status, StringComparison.OrdinalIgnoreCase);
    }

    private static ContainerResourceUsageViewModel Create(
        Func<RuntimeSession, CancellationToken, Task<IReadOnlyList<ContainerStatsSample>>> read) =>
        new(LocalizationTests.English, read, new FixedTimeProvider());

    private static void Eligible(ContainerResourceUsageViewModel model) =>
        model.UpdateContext(new(target, target, SessionState.Running, true));

    private static ContainerStatsSample Sample(string id, string name, string cpu, string memory) =>
        new()
        {
            ID = id,
            Name = name,
            CPUPerc = cpu,
            MemUsage = memory,
            MemPerc = cpu,
            NetIO = "",
            BlockIO = "",
            PIDs = 0
        };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new(2026, 12, 3, 12, 34, 0, TimeSpan.Zero);
    }
}
