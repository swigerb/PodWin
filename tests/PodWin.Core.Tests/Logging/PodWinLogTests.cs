using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PodWin.Presentation;
using PodWin.Presentation.Logging;
using Serilog.Events;

namespace PodWin.Core.Tests.Logging;

public sealed class PodWinLogTests : IDisposable
{
    private const string marker = "marker-7f3a-never-write";
    private static readonly PodWinLogHost host = new("9.8.7", "X64", 26300);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "podwin-log-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void TheFileHasOneJsonLineForEachEventWithTheFactsAboutThisPodWin()
    {
        using (var log = PodWinLog.Create(directory, host))
            log.Operations.Started();

        var file = Assert.Single(Directory.GetFiles(directory));
        Assert.Matches(@"^podwin-\d{8}\.log$", Path.GetFileName(file));
        using var line = JsonDocument.Parse(Assert.Single(File.ReadAllLines(file)));
        var root = line.RootElement;
        Assert.Equal("Information", root.GetProperty("Level").GetString());
        Assert.Equal("PodWin started.", root.GetProperty("RenderedMessage").GetString());
        Assert.Equal(TimeSpan.Zero, root.GetProperty("Timestamp").GetDateTimeOffset().Offset);
        var properties = root.GetProperty("Properties");
        Assert.Equal("9.8.7", properties.GetProperty("Version").GetString());
        Assert.Equal("X64", properties.GetProperty("Architecture").GetString());
        Assert.Equal(26300, properties.GetProperty("WindowsBuild").GetInt32());
        Assert.Equal(typeof(OperationLog).FullName, properties.GetProperty("SourceContext").GetString());
    }

    [Fact]
    public void TheFactsAreFromTheProgramAndTheProcess()
    {
        var facts = PodWinLogHost.Of(typeof(PodWinLog));
        Assert.Matches(@"^\d+\.\d+\.\d+[^+]*$", facts.Version);
        Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(), facts.Architecture);
        Assert.Equal(Environment.OSVersion.Version.Build, facts.WindowsBuild);
    }

    [Fact]
    public void FilesAreForADayHaveASizeLimitAndAreKeptForFourteenDays()
    {
        Assert.Equal(TimeSpan.FromDays(14), PodWinLog.Retention);
        Directory.CreateDirectory(directory);
        var old = Path.Combine(directory, $"podwin-{DateTime.Now.AddDays(-20):yyyyMMdd}.log");
        var recent = Path.Combine(directory, $"podwin-{DateTime.Now.AddDays(-3):yyyyMMdd}.log");
        var other = Path.Combine(directory, "diagnostics.log");
        foreach (var path in new[] { old, recent, other })
            File.WriteAllText(path, "{}\n");
        var today = Path.Combine(directory, $"podwin-{DateTime.Now:yyyyMMdd}.log");
        File.WriteAllText(today, new string('x', (int)PodWinLog.MaxFileBytes) + "\n");

        using (var log = PodWinLog.Create(directory, host))
            log.Operations.Started();

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
        // The full file is left alone and the event is in the next one of the day.
        Assert.Equal(PodWinLog.MaxFileBytes + 1, new FileInfo(today).Length);
        Assert.Contains("PodWin started.", File.ReadAllText(today.Replace(".log", "_001.log", StringComparison.Ordinal)));
    }

    [Fact]
    public void AFolderThatCannotBeWrittenNeverStopsPodWinAndTheMemoryStillHasTheEvent()
    {
        File.WriteAllText(directory, "a file is where the folder should be");
        try
        {
            using var log = PodWinLog.Create(directory, host);
            log.Operations.Started();
            Assert.Single(log.Recent.Snapshot());
        }
        finally
        {
            File.Delete(directory);
        }
    }

    [Theory]
    [InlineData("password=" + marker)]
    [InlineData("Authorization: Bearer " + marker)]
    [InlineData("https://user:" + marker + "@registry.example")]
    [InlineData(@"C:\Users\" + marker + @"\folder")]
    [InlineData(marker + "@contoso.example")]
    public void NoPrivateTextReachesTheFileOrTheMemory(string text)
    {
        using var services = Services(out var log);
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("PodWin.Test");
        var exception = Thrown(text);

#pragma warning disable CA2254, CA1848, CA1873, CA1727
        logger.LogError(exception, text);
        logger.LogError(exception, "Failed for {Value} and {@Shape}", text, new { Secret = text });
        using (logger.BeginScope(new Dictionary<string, object> { ["Scope"] = text }))
            logger.LogError(LogTemplates.DiscoveryFailed, text);
        services.GetRequiredService<ILoggerFactory>().CreateLogger(text).LogCritical(text);
#pragma warning restore CA2254, CA1848, CA1873, CA1727
        log.Operations.Unhandled(DiagnosticEvent.UiCrash, exception);
        var remembered = log.Recent.Snapshot();
        log.Dispose();

        Assert.Equal(5, remembered.Count);
        Assert.All(remembered, item =>
        {
            Assert.Null(item.Exception);
            Assert.DoesNotContain(marker, item.RenderMessage(CultureInfo.InvariantCulture) + string.Join("|", item.Properties), StringComparison.Ordinal);
        });
        var written = ReadAll();
        Assert.Equal(5, written.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.DoesNotContain(marker, written, StringComparison.Ordinal);
        Assert.DoesNotContain(".cs", written, StringComparison.Ordinal);
    }

    // These messages can repeat container output, inspect data or the values of a Run.
    [Fact]
    public void AnExceptionThatCanRepeatRuntimeDataLeavesNoMessageInItsWholeChain()
    {
        using var log = PodWinLog.Create(directory, host);
        Exception[] causes =
        [
            new WslcCommandException(1, marker), new JsonException(marker), new FormatException(marker),
            new OrdinaryRunNativeException(OrdinaryContainerRunFailure.Unclassified, 1, new IOException(marker))
        ];
        foreach (var cause in causes)
        {
            log.Operations.Unhandled(DiagnosticEvent.UiCrash, cause);
            log.Operations.Unhandled(DiagnosticEvent.UiCrash, new InvalidOperationException(marker, cause));
            log.Operations.UnobservedTask(new AggregateException(new IOException(marker), cause));
        }

        log.Dispose();
        Assert.DoesNotContain(marker, ReadAll(), StringComparison.Ordinal);
    }

    [Fact]
    public void ABackgroundTaskLeavesTheMessageOfItsCauseOnce()
    {
        using var log = PodWinLog.Create(null, host);
        log.Operations.UnobservedTask(new AggregateException(new IOException(@"D:\data\x is in use")));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            Assert.Single(log.Recent.Snapshot()).Properties["Exception"].ToString(), "is in use"));
    }

    [Fact]
    public void EveryCauseOfABackgroundTaskIsThereAndADeepChainKeepsItsMessages()
    {
        using var log = PodWinLog.Create(null, host);
        log.Operations.UnobservedTask(new AggregateException(new IOException("first thing"), new IOException("second thing")));
        Exception chain = new IOException("deepest");
        for (var depth = 0; depth < 8; depth++)
            chain = new InvalidOperationException($"level {depth}", chain);
        log.Operations.Unhandled(DiagnosticEvent.UiCrash, chain);

        var facts = log.Recent.Snapshot().Select(item => item.Properties["Exception"].ToString()).ToArray();
        Assert.Contains("first thing", facts[0], StringComparison.Ordinal);
        Assert.Contains("second thing", facts[0], StringComparison.Ordinal);
        Assert.Contains("level 7", facts[1], StringComparison.Ordinal);
    }

    [Fact]
    public void WorkThatCannotStartIsLoggedAndThrowsTheSameException()
    {
        using var log = PodWinLog.Create(null, host);
        var error = new IOException("the session is gone");
        Assert.Same(error, Assert.Throws<IOException>(() => log.Operations.Begin<int>(WslcSdkWork.PullImage, () => throw error)));
        Assert.Equal(7, log.Operations.Begin(WslcSdkWork.PullImage, () => 7));
        Assert.EndsWith("WSLc said: \"the session is gone\"", Assert.Single(Messages(log)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("registry.example/team/token-service:1.2", "registry.example/team/token-service:1.2")]
    [InlineData("user:pw@registry.example/app", "(nothing)")]
    public void TheNameOfAnImageIsThereAsItIsUnlessItHoldsASignIn(string image, string expected)
    {
        using var log = PodWinLog.Create(null, host);
        log.Operations.RunRequested(OrdinaryRunRoute.Sdk, image, "run-360");
        Assert.Contains($"Image=\"{expected}\"", Assert.Single(Messages(log)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnExceptionLeavesItsTypesCodesMessagesAndMethodNames()
    {
        using var log = PodWinLog.Create(null, host);
        log.Operations.Unhandled(DiagnosticEvent.UiCrash, Thrown(@"The file D:\data\x is in use."));

        var entry = Assert.Single(log.Recent.Snapshot());
        Assert.Equal(LogEventLevel.Fatal, entry.Level);
        var facts = entry.Properties["Exception"].ToString();
        Assert.Contains("System.InvalidOperationException", facts, StringComparison.Ordinal);
        Assert.Contains("System.IO.IOException", facts, StringComparison.Ordinal);
        Assert.Contains("0x81234567", facts, StringComparison.Ordinal);
        Assert.Contains(@"D:\data\x is in use.", facts, StringComparison.Ordinal);
        Assert.Contains($"{typeof(PodWinLogTests).FullName}.{nameof(Thrown)}", facts, StringComparison.Ordinal);
    }

    [Fact]
    public void PodWinCodeLogsFromDebugAndOtherCodeFromWarning()
    {
        using var services = Services(out var log);
        var factory = services.GetRequiredService<ILoggerFactory>();
#pragma warning disable CA1848
        factory.CreateLogger("PodWin.Test").LogDebug("a");
        factory.CreateLogger("Microsoft.Test").LogInformation("b");
        factory.CreateLogger("Microsoft.Test").LogWarning("c");
#pragma warning restore CA1848
        Assert.Equal([LogEventLevel.Debug, LogEventLevel.Warning], log.Recent.Snapshot().Select(item => item.Level));
        log.Dispose();
    }

    [Fact]
    public void AFixedDiagnosticEventIsInBothLogsOnceEvenWhenItsOwnFileCannotBeWritten()
    {
        using var log = PodWinLog.Create(directory, host);
        using var diagnostics = new LocalDiagnostics(directory) { Log = log };
        Assert.True(diagnostics.Record(DiagnosticEvent.SessionVmUnavailable, unchecked((int)0x80070005)));
        using var unavailable = new LocalDiagnostics(null) { Log = log };
        Assert.False(unavailable.Record(DiagnosticEvent.ShutdownRequested));

        Assert.EndsWith("SessionVmUnavailable HResult=-2147024891\n",
            File.ReadAllText(Path.Combine(directory, "diagnostics.log")), StringComparison.Ordinal);
        Assert.Equal(
            ["Diagnostic event SessionVmUnavailable. Code=-2147024891.", "Diagnostic event ShutdownRequested."],
            Messages(log));
    }

    [Fact]
    public async Task ADiscoveryEventIsWrittenOnceToEachLog()
    {
        using var services = Services(out var log);
        var model = new MainViewModel(new WslcClient(new FailingRunner()),
            services.GetRequiredService<ILogger<MainViewModel>>(), LocalizationTests.English, new FakeRuntimePrerequisites());

        var failure = await Assert.ThrowsAsync<WslcCommandException>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.Equal([$"Runtime discovery failed. HResult=0x{failure.HResult:X8}."], Messages(log));
        Assert.Single(File.ReadAllLines(Path.Combine(directory, "diagnostics.log")));
        log.Dispose();
    }

    [Theory]
    [InlineData(OrdinaryRunRoute.Sdk)]
    [InlineData(OrdinaryRunRoute.Cli)]
    public async Task ARunThatWslcRefusesNamesTheStageTheCodeAndTheTypeAndWhatWslcSaidWithoutPrivateParts(OrdinaryRunRoute route)
    {
        using var log = PodWinLog.Create(directory, host);
        var cause = new IOException($"the container name run-360 is already in use, TOKEN={marker}", unchecked((int)0x800700B7));
        var session = RunLogging.Observe(new FakeSession
        {
            OnCreate = () => throw new OrdinaryRunNativeException(OrdinaryContainerRunFailure.Unclassified, cause.HResult, cause)
        }, Plan(route), log.Operations);

        var result = await OrdinaryContainerRunExecutor.RunAsync(
            Plan(route), OrdinaryRunQualification.Qualified, () => session, TimeProvider.System, CancellationToken.None);
        log.Operations.RunFinished(result);

        Assert.Equal(OrdinaryContainerRunOutcome.CreateFailed, result.Outcome);
        Assert.Equal(cause.HResult, result.NativeHResult);
        Assert.Equal("the container name run-360 is already in use, TOKEN=[hidden]", result.WslcMessage);
        var failed = Assert.Single(log.Recent.Snapshot(), item => item.Level == LogEventLevel.Error);
        Assert.Equal($"Run stage Create failed. Route={route} Failure=Unclassified HResult=0x800700B7. " +
            "WSLc said: \"the container name run-360 is already in use, TOKEN=[hidden]\"", failed.RenderMessage(CultureInfo.InvariantCulture));
        Assert.Contains("System.IO.IOException", failed.Properties["Exception"].ToString(), StringComparison.Ordinal);
        Assert.Equal("Run finished. Outcome=CreateFailed Failure=Unclassified HResult=0x800700B7.", Messages(log)[^1]);
        log.Dispose();
        var written = ReadAll();
        Assert.Contains("run-360 is already in use", written, StringComparison.Ordinal);
        foreach (var hidden in new[] { marker, digest })
            Assert.DoesNotContain(hidden, written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunThatWorksLogsEachStageOnceAndNotEveryLook()
    {
        using var log = PodWinLog.Create(null, host);
        var result = await OrdinaryContainerRunExecutor.RunAsync(
            Plan(OrdinaryRunRoute.Sdk), OrdinaryRunQualification.Qualified,
            () => RunLogging.Observe(new FakeSession(), Plan(OrdinaryRunRoute.Sdk), log.Operations),
            TimeProvider.System, CancellationToken.None);
        log.Operations.RunFinished(result);

        Assert.Equal(
            ["ListImages", "Create", "ReadId", "Start"],
            log.Recent.Snapshot().SkipLast(1).Select(item => item.Properties["Stage"].ToString()));
        Assert.Equal("Run finished. Outcome=ExitedQuickly Failure=None ExitCode=0.", Messages(log)[^1]);
    }

    [Fact]
    public async Task AroundTheRunAFailedRefreshIsLoggedAndTheResultAndTheExceptionGoOnUnchanged()
    {
        using var log = PodWinLog.Create(null, host);
        var expected = new OrdinaryContainerRunResult(
            OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, marker, null, null);
        var refresh = new IOException(marker, unchecked((int)0x80070020));
        var ports = RunLogging.Observe(new ContainerRunHostPorts(
            () => true, (_, _) => Task.FromResult(true),
            (_, _) => throw new InvalidOperationException("not used"),
            (_, _, _, _) => Task.FromResult(expected),
            _ => throw refresh,
            (_, _) => Task.FromResult<ContainerInspect?>(null)), log.Operations);

        Assert.Same(expected, await ports.Run(Plan(OrdinaryRunRoute.Sdk), null, null, CancellationToken.None));
        Assert.Same(refresh, await Assert.ThrowsAsync<IOException>(() => ports.RefreshContainers(CancellationToken.None)));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var stopping = RunLogging.Observe(
            ports with { RefreshContainers = token => Task.FromCanceled<Inventory>(token) }, log.Operations);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopping.RefreshContainers(canceled.Token));

        Assert.Equal(
            ["Run requested. Route=Sdk Image=\"registry.example/private:latest\" Container=\"run-360\".", "Run finished. Outcome=Running Failure=None.",
                "Run stage Refresh failed. HResult=0x80070020."],
            Messages(log));
    }

    [Fact]
    public async Task ACommandWhoseErrorCanHoldPrivateTextIsLoggedByItsKindItsTimeAndItsExitCodeOnly()
    {
        using var log = PodWinLog.Create(directory, host);
        var runner = new LoggedCommandRunner(new AnsweringRunner(new CommandResult(125, marker, marker)), log.Operations);

        await runner.RunAsync(
            ["--session", marker, "container", "create", "--name", marker, "--env-file", @"C:\" + marker, marker], CancellationToken.None);
        await runner.RunAsync([marker, marker], CancellationToken.None);
        await runner.RunAsync(["--session", marker, "container", "logs", marker], CancellationToken.None);

        Assert.Matches(@"^WSLc command Container Create finished in \d+ ms\. ExitCode=125\.$", Messages(log)[0]);
        Assert.Matches(@"^WSLc command Other Other finished in \d+ ms\. ExitCode=125\.$", Messages(log)[1]);
        log.Dispose();
        Assert.DoesNotContain(marker, ReadAll(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatWslcSaysAboutARefusedCommandIsLoggedWithItsPathsAndIdsButNotTheUserName()
    {
        using var log = PodWinLog.Create(directory, host);
        var id = new string('b', 64);
        var runner = new LoggedCommandRunner(new AnsweringRunner(new CommandResult(1, marker,
            $"The network '{id}' was not found in C:\\Users\\{marker}\\x.\r\nError code: WSLC_E_NETWORK_NOT_FOUND")), log.Operations);

        await runner.RunAsync(["--session", "owned", "network", "remove", id], CancellationToken.None);

        Assert.Equal("WSLc command Network Remove ended with ExitCode=1. WSLc said: " +
            $"\"The network '{id}' was not found in C:\\Users\\[user]\\x. Error code: WSLC_E_NETWORK_NOT_FOUND\"", Messages(log)[1]);
        log.Dispose();
        Assert.DoesNotContain(marker, ReadAll(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SdkWorkLogsHowItEndedAndThrowsTheSameException()
    {
        using var log = PodWinLog.Create(null, host);
        var error = new IOException("no such host: registry.example password=" + marker, unchecked((int)0x80072EE7));

        log.Operations.Watch(WslcSdkWork.StartSession, () => { });
        Assert.Same(error, Assert.Throws<IOException>(() => log.Operations.Watch(WslcSdkWork.EndSession, () => throw error)));
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(
            () => log.Operations.WatchAsync(WslcSdkWork.PullImage, Task.FromException(error))));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => log.Operations.WatchAsync(WslcSdkWork.LoadImage, Task.FromCanceled(new CancellationToken(true))));

        Assert.Equal(["WSLc operation StartSession finished.",
            "WSLc operation EndSession failed. HResult=0x80072EE7. WSLc said: \"no such host: registry.example password=[hidden]\"",
            "WSLc operation PullImage failed. HResult=0x80072EE7. WSLc said: \"no such host: registry.example password=[hidden]\""],
            Messages(log));
    }

    [Fact]
    public async Task ACommandThatFailsOrIsCanceledThrowsTheSameExceptionAsWithoutTheLog()
    {
        using var log = PodWinLog.Create(null, host);
        var timeout = new TimeoutException(marker);
        Assert.Same(timeout, await Assert.ThrowsAsync<TimeoutException>(() =>
            new LoggedCommandRunner(new AnsweringRunner(timeout), log.Operations).RunAsync(["info"], CancellationToken.None)));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new LoggedCommandRunner(new AnsweringRunner(new OperationCanceledException()), log.Operations)
                .RunAsync(["info"], canceled.Token));

        Assert.Equal([LogEventLevel.Error, LogEventLevel.Debug], log.Recent.Snapshot().Select(item => item.Level));
        Assert.StartsWith("WSLc command Info Other failed after", Messages(log)[0], StringComparison.Ordinal);
    }

    [Fact]
    public void TheMemoryKeepsTheNewestEventsInOrderAndCanBeCleared()
    {
        var recent = new RecentLogEvents(3);
        var seen = 0;
        recent.Added += _ => seen++;
        Assert.Empty(recent.Snapshot());
        for (var number = 1; number <= 5; number++)
            recent.Emit(Event(number));

        Assert.Equal([3, 4, 5], recent.Snapshot().Select(NumberOf));
        Assert.Equal(5, seen);
        recent.Clear();
        Assert.Empty(recent.Snapshot());
        recent.Emit(Event(6));
        Assert.Equal([6], recent.Snapshot().Select(NumberOf));
    }

    [Fact]
    public async Task TheMemoryStaysWithinItsLimitWhenManyThreadsLog()
    {
        var recent = new RecentLogEvents(100);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(() =>
        {
            for (var number = 0; number < 2000; number++)
            {
                recent.Emit(Event(thread * 10_000 + number));
                if (number % 50 == 0)
                    Assert.InRange(recent.Snapshot().Count, 1, 100);
            }
        })));

        var numbers = recent.Snapshot().Select(NumberOf).ToArray();
        Assert.Equal(100, numbers.Length);
        Assert.Equal(100, numbers.Distinct().Count());
        // The events of one thread stay in the order in which it logged them.
        Assert.All(numbers.GroupBy(number => number / 10_000), group => Assert.Equal(group.Order(), group));
    }

    private const string imageReference = "registry.example/private:latest";
    private static readonly string digest = new('a', 64);

    private static OrdinaryContainerRunPlan Plan(OrdinaryRunRoute route) => new(
        new RuntimeSession(7, "owned"), imageReference, "sha256:" + digest, "run-360", ImmutableArray<string>.Empty,
        ImmutableArray<OrdinaryRunPort>.Empty, route,
        restart: route == OrdinaryRunRoute.Cli ? OrdinaryRestartPolicy.Always : OrdinaryRestartPolicy.No);

    private ServiceProvider Services(out PodWinLog log)
    {
        var created = PodWinLog.Create(directory, host);
        log = created;
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            created.AddTo(logging);
            logging.AddProvider(new LocalDiagnostics(directory) { Log = created });
        });
        return services.BuildServiceProvider();
    }

    private static string[] Messages(PodWinLog log) => [.. log.Recent.Snapshot().Select(item => item.RenderMessage(CultureInfo.InvariantCulture))];

    private string ReadAll() => string.Concat(Directory.GetFiles(directory, "podwin-*.log").Select(File.ReadAllText));

    private static InvalidOperationException Thrown(string text)
    {
        try
        {
            throw new InvalidOperationException(text, new IOException(text, unchecked((int)0x81234567)) { Data = { [text] = text } });
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    private static LogEvent Event(int number) => new(DateTimeOffset.UnixEpoch, LogEventLevel.Information, null,
        new MessageTemplate([]), [new LogEventProperty("Number", new ScalarValue(number))]);

    private static int NumberOf(LogEvent item) => (int)((ScalarValue)item.Properties["Number"]).Value!;

    private sealed class FailingRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            Task.FromResult(new CommandResult(7, "", marker));
    }

    private sealed class AnsweringRunner(object answer) : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            answer is Exception exception ? Task.FromException<CommandResult>(exception) : Task.FromResult((CommandResult)answer);
    }

    private sealed class FakeSession : IOrdinaryRunNativeSession, IOrdinaryRunNativeContainer
    {
        public Action OnCreate { get; init; } = () => { };
        public string Id => "synthetic-id";
        public bool IsCapabilityAvailable() => true;
        public IReadOnlyList<OrdinaryNativeImage> ListImages() => [new(imageReference, digest)];
        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
        {
            OnCreate();
            return this;
        }

        public void Start() { }
        public OrdinaryNativeObservation Observe() => new(OrdinaryNativeState.Exited, 0);
        public void Dispose() { }
    }
}
