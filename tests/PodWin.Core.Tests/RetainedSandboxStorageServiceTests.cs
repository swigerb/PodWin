using System.Collections.Immutable;
using System.Text;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

#pragma warning disable IDE1006
public sealed class RetainedSandboxStorageServiceTests
{
    private static readonly Guid Id = Guid.Parse("0f8fad5bd9cb469fa16570867728950e");

    [Fact]
    public async Task ListExcludesLiveSandboxesAndOrdersDeterministically()
    {
        var now = DateTimeOffset.UtcNow;
        var ids = Enumerable.Range(0, 7).Select(_ => Guid.NewGuid()).ToArray();
        var store = new FakeStore
        {
            Entries = [
                Entry(ids[0], RetainedSandboxStorageState.Unreadable, now),
                Entry(ids[1], RetainedSandboxStorageState.Removable, now.AddMinutes(-2)),
                Entry(ids[2], RetainedSandboxStorageState.InUse, now),
                Entry(ids[3], RetainedSandboxStorageState.PartiallyRemoved, now.AddMinutes(-1)),
                Entry(ids[4], RetainedSandboxStorageState.Unverifiable, now),
                Entry(ids[5], RetainedSandboxStorageState.Removable, now.AddMinutes(-1)),
                Entry(ids[6], RetainedSandboxStorageState.Removable, now.AddMinutes(-1))
            ]
        };
        var manager = new FakeManager([ids[2]]);
        var service = Service(store, manager);

        var result = await service.ListAsync(default);

        var expected = new[] { ids[3], ids[5], ids[6] }
            .OrderBy(id => id.ToString("N"), StringComparer.Ordinal)
            .Concat([ids[1], ids[4], ids[0]]).ToArray();
        Assert.Equal(expected, result.Select(item => item.SandboxId));
        Assert.Equal(1, manager.ListCalls);
    }

    [Fact]
    public async Task ListSettlesMissingInnerObjectEvenWhenOtherRetainedDataExists()
    {
        var other = Guid.NewGuid();
        var store = new FakeStore();
        var candidateReads = 0;
        store.ReadAction = requested =>
        {
            if (requested is null)
            {
                candidateReads++;
                return [TransientMissing(Id), Entry(other)];
            }
            candidateReads++;
            return candidateReads <= 2 ? [TransientMissing(Id)] : [Entry(Id)];
        };
        var manager = new FakeManager();
        var service = Service(store, manager);
        var delays = 0;
        service.DelayAsync = (_, _) =>
        {
            delays++;
            return Task.CompletedTask;
        };

        var result = await service.ListAsync(default);

        Assert.Equal(
            new[] { Id, other }.Select(item => item.ToString("N")).Order(StringComparer.Ordinal),
            result.Select(item => item.SandboxId.ToString("N")).Order(StringComparer.Ordinal));
        Assert.All(result, entry => Assert.Equal(RetainedSandboxStorageState.Removable, entry.State));
        Assert.Equal(3, candidateReads);
        Assert.Equal(3, store.ReadCalls);
        Assert.Equal(2, delays);
        Assert.Equal(1, manager.ListCalls);
    }

    [Fact]
    public async Task ListOmitsCandidateWhenItsRootDisappearsDuringSettling()
    {
        var store = new FakeStore
        {
            ReadAction = requested => requested is null ? [TransientMissing(Id)] : []
        };
        var service = Service(store, new FakeManager());
        service.DelayAsync = static (_, _) => Task.CompletedTask;

        var result = await service.ListAsync(default);

        Assert.Empty(result);
        Assert.Equal(2, store.ReadCalls);
    }

    [Fact]
    public async Task ListKeepsPersistentInnerMissingAsUnreadableAndNeverRemovable()
    {
        var store = new FakeStore
        {
            ReadAction = _ => [TransientMissing(Id)]
        };
        var service = Service(store, new FakeManager());
        var delays = 0;
        service.DelayAsync = (_, _) =>
        {
            delays++;
            return Task.CompletedTask;
        };

        var entry = Assert.Single(await service.ListAsync(default));

        Assert.Equal(RetainedSandboxStorageState.Unreadable, entry.State);
        Assert.Equal(RetainedSandboxStorageIssue.None, entry.Issue);
        Assert.Equal(unchecked((int)0x80070003), entry.ErrorCode);
        Assert.Empty(entry.Objects);
        Assert.Equal(5, store.ReadCalls);
        Assert.Equal(4, delays);
    }

    #pragma warning restore IDE1006

    [Theory]
    [InlineData("live", RetainedSandboxRemovalRefusal.Live, 0)]
    [InlineData("missing", RetainedSandboxRemovalRefusal.NotFound, 0)]
    [InlineData("in-use", RetainedSandboxRemovalRefusal.InUse, 0)]
    [InlineData("unverifiable", RetainedSandboxRemovalRefusal.Unverifiable, 0)]
    [InlineData("unreadable", RetainedSandboxRemovalRefusal.Unreadable, 0)]
    [InlineData("unavailable", RetainedSandboxRemovalRefusal.StorageUnavailable, 0)]
    [InlineData("registered", RetainedSandboxRemovalRefusal.Registered, 1)]
    [InlineData("registered-upper", RetainedSandboxRemovalRefusal.Registered, 1)]
    public async Task CheckRefusesBeforeConsent(string scenario, RetainedSandboxRemovalRefusal expected, int runs)
    {
        var store = new FakeStore { Entries = [Entry(Id)] };
        var manager = new FakeManager();
        var runner = new FakeRunner(EnvironmentJson());
        var prerequisites = new FakeRuntimePrerequisites();
        if (scenario == "live") manager.Ids = [Id];
        if (scenario == "missing") store.Entries = [];
        if (scenario == "in-use") store.Entries = [Entry(Id, RetainedSandboxStorageState.InUse)];
        if (scenario == "unverifiable") store.Entries = [Entry(Id, RetainedSandboxStorageState.Unverifiable)];
        if (scenario == "unreadable") store.Entries = [Entry(Id, RetainedSandboxStorageState.Unreadable)];
        if (scenario == "unavailable") store.IsAvailable = false;
        if (scenario.StartsWith("registered", StringComparison.Ordinal))
            runner.Output = EnvironmentJson(new(RuntimeSessionName(scenario), 17));
        var service = Service(store, manager, runner, prerequisites);

        var result = await service.CheckRemovalAsync(Id, default);

        Assert.Equal(expected, result.Refusal);
        Assert.Equal(runs, runner.Calls);
        Assert.Equal(0, store.AcquireCalls);
    }

    [Theory]
    [InlineData("prerequisite")]
    [InlineData("exit")]
    [InlineData("json")]
    [InlineData("version")]
    [InlineData("ambiguous")]
    public async Task CheckReportsUnknownRegistrationForUnsafeDiscovery(string scenario)
    {
        var store = new FakeStore { Entries = [Entry(Id)] };
        var runner = new FakeRunner(EnvironmentJson());
        var prerequisites = new FakeRuntimePrerequisites();
        if (scenario == "prerequisite")
            prerequisites.Report = new([new(PrerequisiteFailure.WslMissing)]);
        if (scenario == "exit") runner.ExitCode = 7;
        if (scenario == "json") runner.Output = "not json";
        if (scenario == "version") runner.Output = EnvironmentJson(clientVersion: "3.0.2");
        if (scenario == "ambiguous")
            runner.Output = EnvironmentJson(new(Id.ToString("N"), 1), new(Id.ToString("N").ToUpperInvariant(), 2));
        var service = Service(store, new FakeManager(), runner, prerequisites);

        var result = await service.CheckRemovalAsync(Id, default);

        Assert.Equal(RetainedSandboxRemovalRefusal.RegistrationUnknown, result.Refusal);
        Assert.Equal(scenario == "prerequisite" ? 0 : 1, runner.Calls);
    }

    [Fact]
    public async Task RemoveRequiresTheExactCheckedInstance()
    {
        var store = new FakeStore();
        var runner = new FakeRunner(EnvironmentJson());
        var service = Service(store, new FakeManager(), runner);
        var entry = Entry(Id);
        var equal = entry with { };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RemoveConfirmedAsync(entry, equal, null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RemoveConfirmedAsync(entry, null, null, default));
        Assert.Equal(0, store.ReadCalls);
        Assert.Equal(0, store.AcquireCalls);
        Assert.Equal(0, runner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveHoldsLocksAcrossTheRegistrationRead(bool registered)
    {
        List<string> trace = [];
        var store = new FakeStore { Trace = trace, Lock = new FakeLock(trace) { Result = Removed(Id) } };
        store.Entries = [Entry(Id)];
        var runner = new FakeRunner(registered
            ? EnvironmentJson(new(Id.ToString("N"), 17)) : EnvironmentJson())
        { Trace = trace };
        var prerequisites = new TracingPrerequisites(trace);
        var manager = new FakeManager { Trace = trace };
        var service = Service(store, manager, runner, prerequisites);
        var entry = Entry(Id);

        var result = await service.RemoveConfirmedAsync(entry, entry, null, default);

        Assert.Equal(registered ? RetainedSandboxRemovalOutcome.Refused : RetainedSandboxRemovalOutcome.Removed,
            result.Outcome);
        Assert.Equal(registered
                ? ["list", "acquire", "gate:Discover", "info", "dispose"]
                : ["list", "acquire", "gate:Discover", "info", "delete", "dispose"],
            trace);
    }

    [Fact]
    public async Task RemoveRechecksLiveSandboxesBeforeAcquire()
    {
        var store = new FakeStore();
        var manager = new FakeManager(Id);
        var runner = new FakeRunner(EnvironmentJson());
        var service = Service(store, manager, runner);
        var entry = Entry(Id);

        var result = await service.RemoveConfirmedAsync(entry, entry, null, default);

        Assert.Equal(RetainedSandboxRemovalOutcome.Refused, result.Outcome);
        Assert.Equal(RetainedSandboxRemovalRefusal.Live, result.Refusal);
        Assert.Equal(0, store.AcquireCalls);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task CancellationAtGateChangesNothing()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new FakeStore
        {
            ReadAction = _ =>
            {
                entered.TrySetResult();
                release.Task.GetAwaiter().GetResult();
                return [];
            }
        };
        var service = Service(store, new FakeManager());
        var inventory = service.ListAsync(default);
        await entered.Task;
        using var cancellation = new CancellationTokenSource();
        var entry = Entry(Id);
        var removal = service.RemoveConfirmedAsync(entry, entry, null, cancellation.Token);

        Assert.False(removal.IsCompleted);
        cancellation.Cancel();
        release.SetResult();
        await inventory;
        Assert.Equal(RetainedSandboxRemovalOutcome.Canceled, (await removal).Outcome);
        Assert.Equal(0, store.AcquireCalls);
    }

    [Theory]
    [InlineData("info")]
    [InlineData("after")]
    public async Task CancellationBeforeRemovingChangesNothing(string point)
    {
        using var cancellation = new CancellationTokenSource();
        var trace = new List<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner(EnvironmentJson());
        runner.Action = async token =>
        {
            trace.Add("info");
            if (point == "info")
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
            }
            else
                cancellation.Cancel();
            return new CommandResult(0, EnvironmentJson(), "");
        };
        var lockHandle = new FakeLock(trace);
        var store = new FakeStore { Trace = trace, Lock = lockHandle };
        var service = Service(store, new FakeManager(), runner);
        var entry = Entry(Id);

        var resultTask = service.RemoveConfirmedAsync(entry, entry, null, cancellation.Token);
        if (point == "info")
        {
            await entered.Task;
            cancellation.Cancel();
            release.SetResult();
        }
        var result = await resultTask;

        Assert.Equal(RetainedSandboxRemovalOutcome.Canceled, result.Outcome);
        Assert.Equal(0, lockHandle.DeleteCalls);
        Assert.True(lockHandle.Disposed);
    }

    [Fact]
    public async Task CancellationAfterRemovingStartsIsIgnored()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new FakeLock
        {
            Result = Removed(Id),
            DeleteAction = () => { entered.SetResult(); release.Task.GetAwaiter().GetResult(); }
        };
        var store = new FakeStore { Lock = deletion };
        var phases = new List<RetainedSandboxRemovalPhase>();
        var progress = new InlineProgress(phase => phases.Add(phase));
        var service = Service(store, new FakeManager());
        var entry = Entry(Id);

        var resultTask = service.RemoveConfirmedAsync(entry, entry, progress, cancellation.Token);
        await entered.Task;
        cancellation.Cancel();
        release.SetResult();
        var result = await resultTask;

        Assert.Equal(RetainedSandboxRemovalOutcome.Removed, result.Outcome);
        Assert.Equal([RetainedSandboxRemovalPhase.Checking, RetainedSandboxRemovalPhase.Removing], phases);
        Assert.Equal(1, deletion.DeleteCalls);
    }

    [Fact]
    public async Task OperationsAreSerialized()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new FakeLock
        {
            Result = Removed(Id),
            DeleteAction = () => { entered.SetResult(); release.Task.GetAwaiter().GetResult(); }
        };
        var acquireCalls = 0;
        var store = new FakeStore
        {
            AcquireAction = () =>
                ++acquireCalls == 1
                    ? deletion
                    : throw new RetainedSandboxStorageRefusedException(RetainedSandboxRemovalRefusal.Changed)
        };
        var service = Service(store, new FakeManager());
        var entry = Entry(Id);

        var first = service.RemoveConfirmedAsync(entry, entry, null, default);
        await entered.Task;
        var second = service.RemoveConfirmedAsync(entry, entry, null, default);
        await Task.Yield();
        Assert.False(second.IsCompleted);
        release.SetResult();
        Assert.Equal(RetainedSandboxRemovalOutcome.Removed, (await first).Outcome);
        Assert.Equal(RetainedSandboxRemovalRefusal.Changed, (await second).Refusal);
    }

    [Fact]
    public async Task ReporterGetsOnlyFixedEvents()
    {
        var events = new List<(RetainedSandboxStorageEvent Event, int? Code)>();
        var reporter = new RecordingReporter(events);
        foreach (var outcome in new[]
        {
            RetainedSandboxRemovalOutcome.Removed,
            RetainedSandboxRemovalOutcome.Incomplete,
            RetainedSandboxRemovalOutcome.Failed
        })
        {
            const int accessDenied = unchecked((int)0x80070005);
            var code = outcome == RetainedSandboxRemovalOutcome.Removed ? (int?)null : accessDenied;
            var store = new FakeStore { Lock = new FakeLock { Result = new(Id, outcome,
                RetainedSandboxRemovalRefusal.None, outcome == RetainedSandboxRemovalOutcome.Removed ? 7 : 0,
                outcome == RetainedSandboxRemovalOutcome.Removed ? 0 : null, code) } };
            var service = Service(store, new FakeManager(), reporter: reporter);
            var entry = Entry(Id);
            await service.RemoveConfirmedAsync(entry, entry, null, default);
        }
        Assert.Equal([
            (RetainedSandboxStorageEvent.Removed, (int?)null),
            (RetainedSandboxStorageEvent.RemovalIncomplete, (int?)unchecked((int)0x80070005)),
            (RetainedSandboxStorageEvent.RemovalFailed, (int?)unchecked((int)0x80070005))
        ], events);

        var failed = new FakeStore { ReadException = new IOException("synthetic") };
        await Assert.ThrowsAsync<IOException>(() => Service(failed, new FakeManager(),
            reporter: reporter).ListAsync(default));
        Assert.Equal((RetainedSandboxStorageEvent.InventoryFailed, failed.ReadException.HResult), events[^1]);
    }

    [Fact]
    public async Task RemovalRefusalsAndCancellationAreNotReported()
    {
        var reporter = new RecordingReporter([]);
        var store = new FakeStore
        {
            AcquireAction = () => throw new RetainedSandboxStorageRefusedException(
                RetainedSandboxRemovalRefusal.Registered)
        };
        var service = Service(store, new FakeManager(), reporter: reporter);
        var entry = Entry(Id);
        await service.RemoveConfirmedAsync(entry, entry, null, default);
        Assert.Empty(reporter.Events);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await service.RemoveConfirmedAsync(entry, entry, null, cancellation.Token);
        Assert.Empty(reporter.Events);
    }

    [Fact]
    public void RemovalIsUnreachableFromMcpAndHasOnePresentationCaller()
    {
        var sourceRoot = Path.Combine(SourceTree.Root(), "src");
        var mcpSources = Directory.EnumerateFiles(
            Path.Combine(sourceRoot, "PodWin.McpServer"), "*.cs", SearchOption.AllDirectories);
        var agentSources = Directory.EnumerateFiles(
            Path.Combine(sourceRoot, "PodWin.App", "AgentSandboxes"), "AgentMcp*.cs",
            SearchOption.AllDirectories);
        foreach (var path in mcpSources.Concat(agentSources))
            Assert.DoesNotContain("RetainedSandbox", File.ReadAllText(path), StringComparison.Ordinal);
        var sources = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src"), "*.cs",
            SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\bin\") && !path.Contains(@"\obj\"));
        var calls = sources.SelectMany(path => File.ReadLines(path)
                .Select(line => (path, line)))
            .Where(call => call.line.Contains("RemoveConfirmedAsync(", StringComparison.Ordinal))
            .Select(call => call.path)
            .ToArray();
        Assert.Contains(calls, path => path.EndsWith(
            @"src\PodWin.Presentation\RetainedSandboxStorageViewModel.cs", StringComparison.Ordinal));
        Assert.Contains(calls, path => path.EndsWith(
            @"src\PodWin.Presentation\RetainedSandboxStorageViewModel.Selection.cs", StringComparison.Ordinal));
        // The declaration and the two consent-owning presentation callers: one sandbox, and one review for several.
        Assert.Equal(3, calls.Length);
    }

    private static RetainedSandboxStorageService Service(
        FakeStore store, FakeManager manager, FakeRunner? runner = null,
        IRuntimePrerequisites? prerequisites = null, IRetainedSandboxStorageReporter? reporter = null) =>
        new(store, manager, new WslcClient(runner ?? new FakeRunner(EnvironmentJson())),
            prerequisites ?? new FakeRuntimePrerequisites(), reporter);

    private static RetainedSandboxStorageEntry Entry(
        Guid id, RetainedSandboxStorageState state = RetainedSandboxStorageState.Removable,
        DateTimeOffset? lastUsed = null, int? errorCode = null)
    {
        ImmutableArray<RetainedSandboxStorageObject> objects =
            state is RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved
                ? ImmutableArray.Create(new RetainedSandboxStorageObject(
                    "owner-v2.json", false, 1, 2, 4096, lastUsed ?? DateTimeOffset.UtcNow))
                : [];
        return new(id, state, RetainedSandboxStorageIssue.None, objects, errorCode);
    }

    private static RetainedSandboxStorageEntry TransientMissing(Guid id) =>
        Entry(id, RetainedSandboxStorageState.Unreadable, errorCode: unchecked((int)0x80070003));

    private static RetainedSandboxRemovalResult Removed(Guid id) =>
        new(id, RetainedSandboxRemovalOutcome.Removed, RetainedSandboxRemovalRefusal.None, 4096, 0, null);

    private static string EnvironmentJson(
        RuntimeSessionRegistration? session = null, RuntimeSessionRegistration? duplicate = null,
        string clientVersion = "3.0.4")
    {
        var sessions = session is null ? "[]" :
            $"[{{\"ID\":{session.Id},\"Name\":\"{session.Name}\"}}" +
            (duplicate is null ? "]" :
                $",{{\"ID\":{duplicate.Id},\"Name\":\"{duplicate.Name}\"}}]");
        return "{\"Client\":{\"Version\":\"" + clientVersion +
            "\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}";
    }

    private static string EnvironmentJson(RuntimeSessionRegistration session) =>
        EnvironmentJson(session, null);

    private static string RuntimeSessionName(string scenario) =>
        scenario == "registered-upper" ? Id.ToString("N").ToUpperInvariant() : Id.ToString("N");

    private sealed record RuntimeSessionRegistration(string Name, long Id);

    private sealed class FakeStore : IRetainedSandboxStore
    {
        public bool IsAvailable { get; set; } = true;
        public ImmutableArray<RetainedSandboxStorageEntry> Entries { get; set; } = [Entry(Id)];
        public Func<Guid?, ImmutableArray<RetainedSandboxStorageEntry>>? ReadAction { get; set; }
        public Func<IRetainedSandboxRemovalLock>? AcquireAction { get; set; }
        public Exception? ReadException { get; set; }
        public IRetainedSandboxRemovalLock? Lock { get; set; }
        public List<string>? Trace { get; set; }
        public int ReadCalls { get; private set; }
        public int AcquireCalls { get; private set; }
        public ImmutableArray<RetainedSandboxStorageEntry> Read(Guid? sandboxId, CancellationToken token)
        {
            ReadCalls++;
            Trace?.Add("read");
            if (ReadException is not null) throw ReadException;
            return ReadAction?.Invoke(sandboxId) ?? Entries;
        }
        public IRetainedSandboxRemovalLock Acquire(RetainedSandboxStorageEntry confirmed)
        {
            AcquireCalls++;
            Trace?.Add("acquire");
            return AcquireAction?.Invoke() ?? Lock ?? new FakeLock();
        }
    }

    private sealed class FakeManager : ISandboxManager
    {
        public ImmutableArray<Guid> Ids { get; set; } = [];
        public List<string>? Trace { get; set; }
        public int ListCalls { get; private set; }
        public FakeManager() { }
        public FakeManager(params Guid[] ids) => Ids = [.. ids];
        public event EventHandler? Changed { add { } remove { } }
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ListCalls++;
            Trace?.Add("list");
            return Task.FromResult<ImmutableArray<SandboxInstance>>(
                [.. Ids.Select(id => new SandboxInstance(id, "fixture", SandboxState.Running,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1), null))]);
        }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) => throw new NotSupportedException();
        public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeRunner(string output) : ICommandRunner
    {
        public string Output { get; set; } = output;
        public int ExitCode { get; set; }
        public int Calls { get; private set; }
        public List<string>? Trace { get; set; }
        public Func<CancellationToken, Task<CommandResult>>? Action { get; set; }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            Assert.Equal(["info", "--format", "json"], arguments);
            Calls++;
            Trace?.Add("info");
            return Action?.Invoke(token) ?? Task.FromResult(new CommandResult(ExitCode, Output, ""));
        }
    }

    private sealed class TracingPrerequisites(List<string> trace) : IRuntimePrerequisites
    {
        public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            trace.Add($"gate:{operation}");
            return Task.FromResult(new RuntimePrerequisiteReport([]));
        }
    }

    private sealed class FakeLock(List<string>? trace = null) : IRetainedSandboxRemovalLock
    {
        public RetainedSandboxRemovalResult Result { get; set; } = Removed(Id);
        public Action? DeleteAction { get; set; }
        public int DeleteCalls { get; private set; }
        public bool Disposed { get; private set; }
        public RetainedSandboxRemovalResult DeleteAndVerify()
        {
            DeleteCalls++;
            trace?.Add("delete");
            DeleteAction?.Invoke();
            return Result;
        }
        public void Dispose()
        {
            if (!Disposed)
            {
                Disposed = true;
                trace?.Add("dispose");
            }
        }
    }

    private sealed class RecordingReporter(List<(RetainedSandboxStorageEvent Event, int? Code)> events)
        : IRetainedSandboxStorageReporter
    {
        public List<(RetainedSandboxStorageEvent Event, int? Code)> Events => events;
        public void Report(RetainedSandboxStorageEvent storageEvent, int? errorCode) =>
            events.Add((storageEvent, errorCode));
    }

    private sealed class InlineProgress(Action<RetainedSandboxRemovalPhase> report)
        : IProgress<RetainedSandboxRemovalPhase>
    {
        public void Report(RetainedSandboxRemovalPhase value) => report(value);
    }
}
