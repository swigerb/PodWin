using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class VolumeMutationServiceTests
{
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.3", "3.0.3", WslcSdk.PackageVersion, 22621, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string[] exactPair = ["Alpha", "beta"];
    private static readonly string[] firstSecond = ["first", "second"];

    [Fact]
    public async Task EmptyPruneDoesNotRequireConsentOrReadOrDispatch()
    {
        var plan = VolumeMutationPlanner.CreatePrunePreview(Inventory(), capable);
        var port = new FakePort();

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, null, capable, CancellationToken.None);

        Assert.False(plan.IsExecutable);
        Assert.Empty(result.Items);
        Assert.Empty(port.Events);
    }

    [Fact]
    public async Task BlockedEmptyPreviewIsRejectedBeforeTheNoOpReturn()
    {
        var plan = VolumeMutationPlanner.CreatePrunePreview(Inventory(("unknown", null)), capable);
        var port = new FakePort();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new VolumeMutationService(port).ExecuteAsync(plan, null, capable, CancellationToken.None));

        Assert.False(plan.IsExecutable);
        Assert.NotEmpty(plan.BlockedReasons);
        Assert.Empty(port.Events);
    }

    [Fact]
    public async Task ConsentMustMatchExactSessionAndOrderedNames()
    {
        var inventory = Inventory(("Alpha", 0), ("beta", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, exactPair, capable);
        var consent = Consent(plan);

        var validPort = new FakePort(inventory, inventory);
        var result = await new VolumeMutationService(validPort).ExecuteAsync(
            plan, consent, capable, CancellationToken.None);
        Assert.All(result.Items, item => Assert.Equal(VolumeMutationItemStatus.Succeeded, item.Status));
        Assert.Equal(["Alpha", "beta"], validPort.RemovedNames);

        var mismatchedConsentPort = new FakePort();
        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() =>
            new VolumeMutationService(mismatchedConsentPort).ExecuteAsync(
                plan,
                new VolumeMutationConsent(new RuntimeSession(8, "Other"), ["Alpha", "beta"]),
                capable,
                CancellationToken.None));
        Assert.Empty(mismatchedConsentPort.Events);

        Assert.Throws<ArgumentNullException>(() => new VolumeMutationConsent(null!, ["data"]));
        Assert.Throws<ArgumentException>(() => new VolumeMutationConsent(session, []));
        Assert.Throws<ArgumentException>(() => new VolumeMutationConsent(session, ["data", "data"]));
    }

    [Fact]
    public async Task ExecutorPassesTheExactSessionAndCapabilitiesToRuntime()
    {
        var inventory = Inventory(("data", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, ["data"], capable);
        var port = new FakePort(inventory, inventory);

        await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal([session], port.ReadSessions);
        Assert.Equal([capable], port.ReadContexts);
        Assert.Equal([session], port.RemovedSessions);
        Assert.Equal([capable], port.RemovedContexts);
    }

    [Theory]
    [InlineData("in-use")]
    [InlineData("unknown")]
    [InlineData("missing")]
    [InlineData("changed-session")]
    [InlineData("incomplete")]
    public async Task FreshInventoryBlocksCurrentAndRemainingVolumes(string change)
    {
        var initial = Inventory(("first", 0), ("second", 0), ("third", 0), ("fourth", 0));
        var changed = change switch
        {
            "in-use" => Inventory(("second", 1), ("third", 0), ("fourth", 0)),
            "unknown" => Inventory(("second", null), ("third", 0), ("fourth", 0)),
            "missing" => Inventory(("third", 0), ("fourth", 0)),
            "changed-session" => Inventory(("second", 0), ("third", 0), ("fourth", 0)) with
                { Session = new RuntimeSession(8, "Other") },
            _ => Inventory(("second", 0), ("third", 0), ("fourth", 0)) with { UsageUnavailableReason = "incomplete" }
        };
        var plan = VolumeMutationPlanner.CreateRemovePlan(initial, ["first", "second", "third", "fourth"], capable);
        var port = new FakePort(initial, changed);

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal(
            [VolumeMutationItemStatus.Succeeded, VolumeMutationItemStatus.Failed,
                VolumeMutationItemStatus.NotAttempted, VolumeMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal(["first", "second", "third", "fourth"], result.Items.Select(item => item.VolumeName));
        Assert.Equal(["first"], port.RemovedNames);
        Assert.Equal(["read", "remove:first", "read"], port.Events);
    }

    [Fact]
    public async Task PruneDispatchesOnlyItsExactPreviewNamesOneAtATime()
    {
        var inventory = Inventory(("used", 1), ("beta", 0), ("Alpha", 0));
        var plan = VolumeMutationPlanner.CreatePrunePreview(inventory, capable);
        var port = new FakePort(inventory, inventory);

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal(["Alpha", "beta"], plan.Preview.Select(item => item.Name));
        Assert.All(result.Items, item => Assert.Equal(VolumeMutationItemStatus.Succeeded, item.Status));
        Assert.All(result.Items, item => Assert.Equal("Volume removal succeeded.", item.Message));
        Assert.Equal(["Alpha", "beta"], port.RemovedNames);
        Assert.Equal(["read", "remove:Alpha", "read", "remove:beta"], port.Events);
    }

    [Fact]
    public async Task EngineRefusalFailsWithoutRetryAndExceptionTextIsSanitized()
    {
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("data", 0)), ["data"], capable);
        var refusingPort = new FakePort(Inventory(("data", 0)))
            { DispatchSucceeded = false };

        var refused = await new VolumeMutationService(refusingPort).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal(VolumeMutationItemStatus.Failed, Assert.Single(refused.Items).Status);
        Assert.Equal("WSLc did not confirm volume removal.", refused.Items[0].Message);
        Assert.Equal(["data"], refusingPort.RemovedNames);

        var throwingPort = new FakePort(Inventory(("data", 0)))
            { DispatchError = new IOException("private path and stderr") };
        var unknown = await new VolumeMutationService(throwingPort).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal(VolumeMutationItemStatus.Unknown, Assert.Single(unknown.Items).Status);
        Assert.Equal("Volume removal outcome is unknown.", unknown.Items[0].Message);
        Assert.DoesNotContain("private", unknown.Items[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationAfterDispatchRechecksAndLeavesOutcomeUnknown()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, ["first", "second"], capable);
        using var cancellation = new CancellationTokenSource();
        var port = new FakePort(inventory, inventory)
            {
                DispatchError = new OperationCanceledException(),
                OnRemove = () => cancellation.Cancel()
            };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.Equal(
            [VolumeMutationItemStatus.Unknown, VolumeMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal(
            "Outcome unknown after cancellation; refresh inventory before continuing.",
            result.Items[0].Message);
        Assert.Equal(["read", "remove:first", "read"], port.Events);
    }

    [Fact]
    public async Task CancellationBeforeDispatchDoesNotReadOrRemove()
    {
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("data", 0)), ["data"], capable);
        var port = new FakePort();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.Equal(VolumeMutationItemStatus.NotAttempted, Assert.Single(result.Items).Status);
        Assert.Empty(port.Events);
    }

    [Fact]
    public async Task EngineRefusalStopsTheRemainingVolumes()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, firstSecond, capable);
        var port = new FakePort(inventory, inventory) { DispatchSucceeded = false };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal([VolumeMutationItemStatus.Failed, VolumeMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal(["first"], port.RemovedNames);
        Assert.Equal(["read", "remove:first"], port.Events);
    }

    [Fact]
    public async Task ThrownDispatchStopsTheRemainingVolumesWithoutLeakingText()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, firstSecond, capable);
        var port = new FakePort(inventory, inventory)
            { DispatchError = new IOException("private path and stderr") };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal([VolumeMutationItemStatus.Unknown, VolumeMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal("Volume removal outcome is unknown.", result.Items[0].Message);
        Assert.Equal(["first"], port.RemovedNames);
        Assert.All(result.Items, item =>
            Assert.DoesNotContain("private", item.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThrownFreshReadStopsWithAFixedMessageAndNoDispatch()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, firstSecond, capable);
        var port = new FakePort(inventory)
            { ReadFault = _ => new IOException("private path and stderr") };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.Equal([VolumeMutationItemStatus.Failed, VolumeMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal("Fresh volume inventory could not be verified.", result.Items[0].Message);
        Assert.Empty(port.RemovedNames);
        Assert.All(result.Items, item =>
            Assert.DoesNotContain("private", item.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancellationAfterTheFreshReadAndBeforeDispatchDispatchesNothing()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, firstSecond, capable);
        using var cancellation = new CancellationTokenSource();
        var port = new FakePort(inventory) { OnRead = _ => cancellation.Cancel() };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.All(result.Items, item => Assert.Equal(VolumeMutationItemStatus.NotAttempted, item.Status));
        Assert.Empty(port.RemovedNames);
        Assert.Equal(["read"], port.Events);
    }

    [Fact]
    public async Task FailedRecheckAfterCancellationStaysUnknownAndRequestsRefresh()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, firstSecond, capable);
        using var cancellation = new CancellationTokenSource();
        var port = new FakePort(inventory, inventory)
        {
            DispatchError = new OperationCanceledException(),
            OnRemove = cancellation.Cancel,
            ReadFault = call => call == 2 ? new IOException("private path and stderr") : null
        };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.Equal([VolumeMutationItemStatus.Unknown, VolumeMutationItemStatus.NotAttempted],
            result.Items.Select(item => item.Status));
        Assert.Equal("Outcome unknown after cancellation; inventory refresh failed.", result.Items[0].Message);
        Assert.DoesNotContain("private", result.Items[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostCancellationRecheckUsesAnUncanceledToken()
    {
        var inventory = Inventory(("first", 0), ("second", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, firstSecond, capable);
        using var cancellation = new CancellationTokenSource();
        var port = new FakePort(inventory, inventory)
        {
            DispatchError = new OperationCanceledException(),
            OnRemove = cancellation.Cancel
        };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, cancellation.Token);

        Assert.True(result.WasCanceled);
        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal([false, false], port.ReadCancellationRequested);
    }

    [Fact]
    public async Task PostCancellationRecheckIsBoundedByItsOverallTimeout()
    {
        var inventory = Inventory(("data", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, ["data"], capable);
        using var cancellation = new CancellationTokenSource();
        var pendingRecheck = new TaskCompletionSource<VolumeInventory>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var port = new FakePort(inventory)
        {
            DispatchError = new OperationCanceledException(),
            OnRemove = cancellation.Cancel,
            ReadAsync = async (call, token) =>
            {
                if (call == 2)
                    return await pendingRecheck.Task;
                return inventory;
            }
        };

        var result = await new VolumeMutationService(port)
            .ExecuteAsync(plan, Consent(plan), capable, cancellation.Token)
            .WaitAsync(TimeSpan.FromSeconds(35));

        Assert.True(result.WasCanceled);
        Assert.Equal("Outcome unknown after cancellation; inventory refresh failed.", result.Items[0].Message);
        Assert.True(port.ReadCancellationCanBeCanceled[1]);
        Assert.False(pendingRecheck.Task.IsCompleted);
    }

    [Fact]
    public async Task UnexpectedDispatchCancellationIsUnknownButNotCallerCancellation()
    {
        var inventory = Inventory(("data", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, ["data"], capable);
        var port = new FakePort(inventory)
            { DispatchError = new OperationCanceledException() };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.False(result.WasCanceled);
        Assert.Equal("Volume removal outcome is unknown.", Assert.Single(result.Items).Message);
        Assert.Equal(["read", "remove:data"], port.Events);
    }

    [Fact]
    public async Task UnexpectedFreshReadCancellationIsFailureButNotCallerCancellation()
    {
        var plan = VolumeMutationPlanner.CreateRemovePlan(Inventory(("data", 0)), ["data"], capable);
        var port = new FakePort
        {
            ReadFault = _ => new OperationCanceledException()
        };

        var result = await new VolumeMutationService(port).ExecuteAsync(
            plan, Consent(plan), capable, CancellationToken.None);

        Assert.False(result.WasCanceled);
        Assert.Equal(VolumeMutationItemStatus.Failed, Assert.Single(result.Items).Status);
        Assert.Equal("Fresh volume inventory could not be verified.", result.Items[0].Message);
        Assert.Equal(["read"], port.Events);
    }

    [Fact]
    public async Task MissingConsentIsRejectedBeforeAnyReadOrDispatch()
    {
        var inventory = Inventory(("first", 0));
        var plan = VolumeMutationPlanner.CreateRemovePlan(inventory, ["first"], capable);
        var port = new FakePort(inventory);

        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() =>
            new VolumeMutationService(port).ExecuteAsync(plan, null, capable, CancellationToken.None));

        Assert.Empty(port.Events);
    }

    private static VolumeInventory Inventory(params (string Name, int? References)[] entries) =>
        new(session, entries.Select(entry => new VolumeInventoryItem(new VolumeSummary
        {
            Availability = "available",
            Driver = "local",
            Group = "",
            Labels = "",
            Links = "",
            Mountpoint = "",
            Name = entry.Name,
            Scope = "local",
            Size = "",
            Status = ""
        }, entry.References)).ToArray(), DateTimeOffset.UtcNow, null);

    private static VolumeMutationConsent Consent(VolumeMutationPlan plan) =>
        new(plan.Session, plan.Preview.Select(item => item.Name));

    private sealed class FakePort(params VolumeInventory[] inventories) : IVolumeMutationPort
    {
        private readonly Queue<VolumeInventory> pendingInventories = new(inventories);
        public List<string> Events { get; } = [];
        public List<string> RemovedNames { get; } = [];
        public List<RuntimeSession> ReadSessions { get; } = [];
        public List<RuntimeSession> RemovedSessions { get; } = [];
        public List<RuntimeCapabilityContext> ReadContexts { get; } = [];
        public List<RuntimeCapabilityContext> RemovedContexts { get; } = [];
        public bool DispatchSucceeded { get; init; } = true;
        public Exception? DispatchError { get; init; }
        public Func<int, Exception?>? ReadFault { get; init; }
        public Func<int, CancellationToken, Task<VolumeInventory>>? ReadAsync { get; init; }
        public Action<int>? OnRead { get; init; }
        public Action? OnRemove { get; init; }
        public List<bool> ReadCancellationRequested { get; } = [];
        public List<bool> ReadCancellationCanBeCanceled { get; } = [];
        private int reads;

        public Task<VolumeInventory> ReadVolumeInventoryAsync(
            RuntimeSession target, RuntimeCapabilityContext context, CancellationToken cancellationToken)
        {
            Events.Add("read");
            ReadSessions.Add(target);
            ReadContexts.Add(context);
            ReadCancellationRequested.Add(cancellationToken.IsCancellationRequested);
            ReadCancellationCanBeCanceled.Add(cancellationToken.CanBeCanceled);
            reads++;
            OnRead?.Invoke(reads);
            if (ReadAsync is { } readAsync)
                return readAsync(reads, cancellationToken);
            return ReadFault?.Invoke(reads) is { } fault
                ? Task.FromException<VolumeInventory>(fault)
                : Task.FromResult(pendingInventories.Dequeue());
        }

        public Task<bool> RemoveVolumeAsync(
            RuntimeSession target, string exactVolumeName, RuntimeCapabilityContext context,
            CancellationToken cancellationToken)
        {
            Events.Add($"remove:{exactVolumeName}");
            RemovedNames.Add(exactVolumeName);
            RemovedSessions.Add(target);
            RemovedContexts.Add(context);
            OnRemove?.Invoke();
            return DispatchError is { } error
                ? Task.FromException<bool>(error)
                : Task.FromResult(DispatchSucceeded);
        }

        public Task<ResourceCreatePortStatus> CreateVolumeAsync(
            RuntimeSession target, VolumeCreateRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
