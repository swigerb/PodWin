using System.Globalization;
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

    [Fact]
    public async Task CaptureTextUsesTheTimeProvidersLocalClock()
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
                [Sample("id", "name", "1%", "1GiB / 2GiB")]),
            new FixedTimeProvider(-5));
        Eligible(model);

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));

        var local = new DateTimeOffset(2026, 12, 3, 7, 34, 0, TimeSpan.FromHours(-5));
        Assert.Equal($"Captured {local.ToString("g", CultureInfo.CurrentCulture)}", model.CaptureText);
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
    public async Task TargetChangeDuringConsentDoesNotDispatchTheRead()
    {
        var reads = 0;
        var model = Create((_, _) =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
                [Sample("id", "name", "1%", "1MiB / 1GiB")]);
        });
        Eligible(model);

        Assert.False(await model.ReadWithConsentAsync((_, _) =>
        {
            model.UpdateContext(new(
                new RuntimeSession(71, "Other"),
                new RuntimeSession(71, "Other"),
                SessionState.Running,
                true));
            return Task.FromResult(true);
        }, default));
        Assert.Equal(0, reads);
        Assert.True(model.IsStale);
        Assert.Empty(model.Rows);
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
    public async Task ContextBounceDuringReadDoesNotPublishTheLateSnapshot()
    {
        var completion = new TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var model = Create((_, _) => completion.Task);
        Eligible(model);
        var reading = model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default);
        await WaitUntilAsync(() => model.IsBusy);

        var other = new RuntimeSession(71, "Other");
        model.UpdateContext(new(other, other, SessionState.Running, true));
        Eligible(model);
        completion.SetResult([Sample("late", "late", "9%", "9MiB / 1GiB")]);

        Assert.True(await reading);
        Assert.Empty(model.Rows);
        Assert.Null(model.CaptureTime);
        Assert.True(model.IsStale);
        Assert.Equal(ContainerResourceUsageState.Stale, model.State);
        Assert.DoesNotContain("displayed values", model.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BusyReadCannotDispatchASecondSnapshot()
    {
        var reads = 0;
        var completion = new TaskCompletionSource<IReadOnlyList<ContainerStatsSample>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var model = Create((_, _) =>
        {
            reads++;
            return completion.Task;
        });
        Eligible(model);
        var reading = model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default);
        await WaitUntilAsync(() => model.IsBusy);

        Assert.False(model.CanRead);
        Assert.False(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal(1, reads);

        completion.SetResult([]);
        Assert.True(await reading);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task CompletedSnapshotBecomesStaleAfterContextLoss(int change)
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
                [Sample("id", "name", "1%", "1MiB / 1GiB")]));
        Eligible(model);
        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));

        model.UpdateContext(change switch
        {
            0 => new(null, target, SessionState.Running, true),
            1 => new(new RuntimeSession(71, "Other"), new RuntimeSession(71, "Other"), SessionState.Running, true),
            2 => new(target, new RuntimeSession(69, "Previous"), SessionState.Unknown, true),
            _ => new(target, target, SessionState.Stopped, true)
        });

        Assert.True(model.IsStale);
        Assert.Equal(ContainerResourceUsageState.Stale, model.State);
        Assert.Contains("stale", model.Status, StringComparison.OrdinalIgnoreCase);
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
        Assert.Equal(["0.00%", "0 B / 1 GiB"], new[] { model.Rows[1].Cpu, model.Rows[1].Memory });
    }

    [Theory]
    [InlineData("0B", "0 B")]
    [InlineData("1KiB / 2KiB", "1 KiB / 2 KiB")]
    [InlineData("1MiB / 1GiB", "1 MiB / 1 GiB")]
    [InlineData("1.5GiB / 2GiB", "1.5 GiB / 2 GiB")]
    [InlineData("1536B / 1048576B", "1.5 KiB / 1 MiB")]
    public void MemoryMetricFormatsValidatedValuesInBinaryUnits(string value, string expected)
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]));
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(expected, model.MemoryMetric(value));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("Not available")]
    [InlineData("1GiB / nope")]
    [InlineData("100000000000000000000000PB / 1GiB")]
    [InlineData("garbage")]
    [InlineData("1GiB / 2\t3GiB")]
    [InlineData("1GiB / 2\n3GiB")]
    public void MemoryMetricReportsPatternFailingRuntimeTextAsUnavailable(string value)
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]));

        Assert.Equal("Not reported", model.MemoryMetric(value));
    }

    [Fact]
    public void MemoryMetricPreservesValidatedButUnparseableRuntimeText()
    {
        const string value = "100000000000000000000000TiB / 1GiB";
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]));

        Assert.False(BinarySizeFormatter.TryParse(value.Split('/')[0].Trim(), out var bytes));
        Assert.Equal(0, bytes);
        Assert.Equal(value, model.MemoryMetric(value));
        Assert.NotEqual("0", model.MemoryMetric(value));
    }

    [Fact]
    public void MemoryMetricAcceptsReportedWslcUnits()
    {
        var model = Create((_, _) =>
            Task.FromResult<IReadOnlyList<ContainerStatsSample>>([]));
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("488.3 MiB / 953.7 MiB", model.MemoryMetric("512MB / 1GB"));
            Assert.NotEqual("Not reported", model.MemoryMetric("1.5TB / 2TB"));
            Assert.NotEqual("Not reported", model.MemoryMetric("3PiB"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void RowShowsTwelveCharacterIdAndPreservesFullAccessibleIdentity()
    {
        const string fullId = "0123456789abcdef0123456789abcdef";
        var row = new ContainerResourceUsageRow(
            fullId, "smoke", "1%", "1 MiB / 1 GiB", $"smoke, container ID {fullId}, CPU 1%, memory 1 MiB / 1 GiB");

        Assert.Equal("0123456789ab", row.ShortId);
        Assert.Contains(fullId, row.AccessibleName, StringComparison.Ordinal);
        Assert.Equal(fullId, row.Id);
    }

    [Fact]
    public async Task CopySnapshotUsesShownRowsPrivatelyWithoutReadingAgain()
    {
        var reads = 0;
        var model = Create((_, _) =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
            [
                Sample("0123456789abcdef", "alpha", "1%", "1MiB / 1GiB"),
                Sample("short", "beta", "2%", "0B / 1GiB")
            ]);
        });
        Eligible(model);
        await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default);
        reads = 0;
        var clipboard = new RecordingClipboardWriter();

        Assert.True(model.CopySnapshot(clipboard));
        Assert.Equal(
            "alpha\t0123456789ab\t1%\t1 MiB / 1 GiB" + Environment.NewLine +
            "beta\tshort\t2%\t0 B / 1 GiB",
            clipboard.Text);
        Assert.Equal(ClipboardWriteOptions.Private, clipboard.Options);
        Assert.Equal(0, reads);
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
        Func<RuntimeSession, CancellationToken, Task<IReadOnlyList<ContainerStatsSample>>> read,
        TimeProvider? timeProvider = null) =>
        new(LocalizationTests.English, read, timeProvider ?? new FixedTimeProvider());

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

    private sealed class FixedTimeProvider(int localOffsetHours = 0) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone(
            $"UTC{localOffsetHours:+0;-0;+0}", TimeSpan.FromHours(localOffsetHours), "Test local time", "Test local time");

        public override DateTimeOffset GetUtcNow() =>
            new(2026, 12, 3, 12, 34, 0, TimeSpan.Zero);
    }

    private sealed class RecordingClipboardWriter : IClipboardTextWriter
    {
        public string Text { get; private set; } = "";
        public ClipboardWriteOptions Options { get; private set; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Text = text;
            Options = options;
            return true;
        }
    }
}
