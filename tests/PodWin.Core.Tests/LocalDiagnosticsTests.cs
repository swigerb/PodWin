using Microsoft.Extensions.Logging;
using PodWin.Core;
using PodWin.Presentation;
using System.Globalization;

namespace PodWin.Core.Tests;

public sealed class LocalDiagnosticsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "diagnostics-test-" + Guid.NewGuid().ToString("N"));
    private string LogPath => Path.Combine(directory, "diagnostics.log");

    [Theory]
    [InlineData("TOKEN=<synthetic-secret>")]
    [InlineData("password=<synthetic-password>")]
    [InlineData("environment-value-without-a-label")]
    [InlineData("{\"inspect\":\"private payload\"}")]
    [InlineData("container stdout and stderr")]
    [InlineData("C:\\private\\path --private-command")]
    [InlineData("HTTPS_PROXY=http://synthetic-user:synthetic-password@proxy.example:8080")]
    public void AllowedEventsDiscardAllFreeTextAndPreserveOnlyNumericError(string sensitive)
    {
        using var diagnostics = new LocalDiagnostics(directory);
        var logger = diagnostics.CreateLogger(typeof(MainViewModel).FullName!);
        var exception = new IOException(sensitive, unchecked((int)0x81234567));
        exception.Data["private"] = sensitive;
        using var scope = logger.BeginScope(sensitive);
        logger.Log(LogLevel.Warning, new EventId(1002, sensitive),
            new Dictionary<string, object?> { ["HResult"] = exception.HResult, ["secret"] = sensitive },
            exception, (_, _) => throw new InvalidOperationException("Formatter must never run."));

        var line = Assert.Single(File.ReadAllLines(LogPath));
        Assert.Matches(@"^\S+ DiscoveryFailed HResult=-2128394905$", line);
        Assert.DoesNotContain(sensitive, line);
    }

    [Fact]
    public void UnknownCategoriesEventsAndNonNumericFieldsNeverPersist()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        Write(diagnostics.CreateLogger("private-category"), 1002);
        var logger = diagnostics.CreateLogger(typeof(MainViewModel).FullName!);
        Write(logger, 9999);
        Write(logger, 1001);
        Assert.False(diagnostics.Record((DiagnosticEvent)999));
        Assert.False(Directory.Exists(directory));
        Write(logger, 1002, "private-token");
        Assert.EndsWith("DiscoveryFailed HResult=none\n", File.ReadAllText(LogPath));
        logger.Log(LogLevel.Information, new EventId(1001), "private success prose", null, (_, _) => throw new InvalidOperationException());
        Assert.EndsWith("DiscoveryCompleted HResult=none\n", File.ReadAllText(LogPath));
    }

    [Fact]
    public void UnavailableStorageKeepsStartupFailureReportingNonThrowing()
    {
        using var diagnostics = new LocalDiagnostics(null);
        Assert.False(diagnostics.Record(DiagnosticEvent.StartupCrash, -1));
        Assert.Equal(string.Empty, diagnostics.DirectoryPath);
    }

    [Fact]
    public void RetainedSandboxDiagnosticsUseOnlyFixedEventsAndNumericErrors()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        using var diagnostics = new LocalDiagnostics(directory);
        var reporter = new RetainedSandboxStorageDiagnostics(diagnostics);
        reporter.Report(RetainedSandboxStorageEvent.Removed, null);
        reporter.Report(RetainedSandboxStorageEvent.RemovalIncomplete, unchecked((int)0x80070091));
        var lines = File.ReadAllLines(LogPath);
        Assert.EndsWith(" SandboxStorageRemoved HResult=none", lines[0], StringComparison.Ordinal);
        Assert.EndsWith(" SandboxStorageRemovalIncomplete HResult=-2147024751", lines[1], StringComparison.Ordinal);
        var payloads = Payloads(LogPath);
        Assert.All(payloads, payload => Assert.DoesNotContain(id.ToString("N"), payload, StringComparison.Ordinal));
        Assert.All(payloads, payload => Assert.DoesNotContain(directory, payload, StringComparison.Ordinal));
        Assert.All(payloads, payload => Assert.DoesNotContain("4096", payload, StringComparison.Ordinal));
    }

    [Fact]
    public void AgentSandboxCreateFailureUsesOnlyItsFixedEventAndNumericError()
    {
        using var diagnostics = new LocalDiagnostics(directory);

        Assert.True(diagnostics.Record(DiagnosticEvent.AgentSandboxCreateFailed, unchecked((int)0x80070005)));

        var line = Assert.Single(File.ReadAllLines(LogPath));
        Assert.EndsWith(" AgentSandboxCreateFailed HResult=-2147024891", line, StringComparison.Ordinal);
        Assert.DoesNotContain("sandbox", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DiagnosticEvent.AgentSandboxNetworkPolicyNarrowed, "AgentSandboxNetworkPolicyNarrowed")]
    [InlineData(DiagnosticEvent.AgentSandboxNetworkPolicyRejected, "AgentSandboxNetworkPolicyRejected")]
    public void AgentSandboxNetworkPolicyDiagnosticsContainOnlyTheFixedEvent(
        DiagnosticEvent operation, string expected)
    {
        using var diagnostics = new LocalDiagnostics(directory);

        Assert.True(diagnostics.Record(operation));

        var line = Assert.Single(File.ReadAllLines(LogPath));
        Assert.EndsWith($" {expected} HResult=none", line, StringComparison.Ordinal);
        Assert.DoesNotContain("example.com", line, StringComparison.Ordinal);
        Assert.DoesNotContain("allowed_hosts", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiscoveryFailureFlowsThroughProductionLoggerWithoutRuntimeOutput()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        var model = new MainViewModel(new WslcClient(new FailingRunner()), new TypedLogger(diagnostics), LocalizationTests.English, new FakeRuntimePrerequisites());
        var failure = await Assert.ThrowsAsync<WslcCommandException>(() => model.DiscoverCommand.ExecuteAsync(null));
        Assert.EndsWith($"DiscoveryFailed HResult={failure.HResult}\n", File.ReadAllText(LogPath));
        Assert.DoesNotContain("private", File.ReadAllText(LogPath));
    }

    [Fact]
    public void FalseRecordReplayNamesSharingViolationAndCurrentHolder()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        Assert.True(diagnostics.Record(DiagnosticEvent.ProcessCrash, 1));
        File.AppendAllText(LogPath, new string('x', LocalDiagnostics.MaxFileBytes - (int)new FileInfo(LogPath).Length));
        var previous = LogPath + ".1";
        using var holder = new FileStream(previous, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);

        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertRecordSucceeded(diagnostics, DiagnosticEvent.ProcessCrash, -1));
        var detail = failure.Message;

        Assert.Contains("HResult=0x80070020", detail, StringComparison.Ordinal);
        Assert.Contains($"ProcessId={Environment.ProcessId}", detail, StringComparison.Ordinal);
        Assert.Contains($"RestartManagerOwners={Environment.ProcessId}:", detail, StringComparison.Ordinal);
    }

    [Fact]
    public void FalseRecordReplayReportsTheDiagnosticsLog2Holder()
    {
        using var diagnostics = new LocalDiagnostics(directory);
        Assert.True(diagnostics.Record(DiagnosticEvent.ProcessCrash, 1));
        File.AppendAllText(LogPath, new string('x', LocalDiagnostics.MaxFileBytes - (int)new FileInfo(LogPath).Length));
        Assert.True(diagnostics.Record(DiagnosticEvent.ProcessCrash, 2));
        File.AppendAllText(LogPath, new string('x', LocalDiagnostics.MaxFileBytes - (int)new FileInfo(LogPath).Length));
        using var holder = new FileStream(LogPath + ".2", FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None);

        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertRecordSucceeded(diagnostics, DiagnosticEvent.ProcessCrash, -1));
        var detail = failure.Message;

        Assert.Contains("HResult=0x80070005", detail, StringComparison.Ordinal);
        Assert.Contains($"ProcessId={Environment.ProcessId}", detail, StringComparison.Ordinal);
        Assert.Contains($"RestartManagerOwners={Environment.ProcessId}:", detail, StringComparison.Ordinal);
        Assert.False(File.Exists(LogPath + ".1.2"));
    }

    [Theory]
    [InlineData(DiagnosticEvent.UiCrash)]
    [InlineData(DiagnosticEvent.ProcessCrash)]
    [InlineData(DiagnosticEvent.StartupCrash)]
    [InlineData(DiagnosticEvent.ShutdownFailed)]
    [InlineData(DiagnosticEvent.SandboxNotificationFailed)]
    [InlineData(DiagnosticEvent.SandboxExpiryFailed)]
    [InlineData(DiagnosticEvent.SandboxExecutionFailed)]
    [InlineData(DiagnosticEvent.PlacementSaveFailed)]
    public void RotationRetainsOnlyThreeCappedFilesAndStorageFailureReturnsFalse(DiagnosticEvent operation)
    {
        using var diagnostics = new LocalDiagnostics(directory);
        for (var generation = 0; generation < 5; generation++)
        {
            AssertRecordSucceeded(diagnostics, operation, generation);
            Assert.EndsWith($"{operation} HResult={generation}\n", File.ReadAllText(LogPath));
            File.AppendAllText(LogPath, new string('x', LocalDiagnostics.MaxFileBytes - (int)new FileInfo(LogPath).Length));
        }
        Assert.Equal(3, Directory.GetFiles(directory, "diagnostics.log*").Length);
        Assert.All(Directory.GetFiles(directory, "diagnostics.log*"), path => Assert.Equal(LocalDiagnostics.MaxFileBytes, new FileInfo(path).Length));
        Assert.Contains($" {operation} HResult=3\n", File.ReadAllText(LogPath + ".1"));
        Assert.Contains($" {operation} HResult=2\n", File.ReadAllText(LogPath + ".2"));
        using (var lease = new FileStream(Path.Combine(directory, ".writer.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(diagnostics.Record(operation, -1));
        AssertRecordSucceeded(diagnostics, operation, -2);
        using var unavailable = new LocalDiagnostics(LogPath);
        Assert.False(unavailable.Record(DiagnosticEvent.ProcessCrash, -1));
    }

    private static void AssertRecordSucceeded(LocalDiagnostics diagnostics, DiagnosticEvent operation, int hresult)
    {
        if (diagnostics.Record(operation, hresult))
            return;

        Assert.Fail(ReplayRecordFailure(diagnostics.DirectoryPath));
    }

    private static string ReplayRecordFailure(string directory)
    {
        try
        {
            using (var lease = new FileStream(
                       Path.Combine(directory, ".writer.lock"),
                       FileMode.OpenOrCreate,
                       FileAccess.ReadWrite,
                       FileShare.None))
            {
            }

            var previous = Path.Combine(directory, "diagnostics.log.1");
            if (File.Exists(previous))
                File.Move(previous, Path.Combine(directory, "diagnostics.log.2"), true);

            var current = Path.Combine(directory, "diagnostics.log");
            if (File.Exists(current))
                File.Move(current, previous, true);

            return "LocalDiagnostics.Record returned false, but replaying its steps succeeded.";
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            var failure = ex as IOException ?? new IOException(ex.Message, ex.HResult);
            return FileContentionDiagnostics.Enrich(failure, directory);
        }
    }

    private static void Write(ILogger logger, int id, object? code = null) =>
        logger.Log(LogLevel.Warning, new EventId(id),
            new Dictionary<string, object?> { ["HResult"] = code, ["message"] = "private prose" },
            null, (_, _) => throw new InvalidOperationException("Formatter must never run."));

    private static string[] Payloads(string logPath) =>
        File.ReadAllLines(logPath)
            .Select(line =>
            {
                var separator = line.IndexOf(' ');
                Assert.True(separator > 0 && DateTimeOffset.TryParseExact(line[..separator], "O",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _), line);
                return line[(separator + 1)..];
            })
            .ToArray();

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    private sealed class FailingRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            Task.FromResult(new CommandResult(1, "private stdout", "private token and inspect payload"));
    }

    private sealed class TypedLogger(LocalDiagnostics diagnostics) : ILogger<MainViewModel>
    {
        private readonly ILogger inner = diagnostics.CreateLogger(typeof(MainViewModel).FullName!);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);
        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
