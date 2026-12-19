using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerLogSourceTests
{
    private static readonly TimeSpan childStartupTimeout = TimeSpan.FromSeconds(30);
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly ContainerSummary container = new("id-1", "web", "image", "running", "Up", "");
    private const string environment =
        """{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":7,"Name":"Dev & Test"}]}}""";

    [Fact]
    public async Task ProcessSourcePassesExactSessionArgumentsAndKeepsStreamsSeparate()
    {
        var (directory, script) = CreateScript(
            "[Console]::Write(($args -join '|')); " +
            "[Console]::Error.Write('stderr-line')");
        try
        {
            var source = new WslcContainerLogSource(PowerShell, session, "web & worker",
                new(true, 12, DateTimeOffset.UnixEpoch, false),
                ["-NoLogo", "-NoProfile", "-File", script]);
            List<LogChunk> chunks = [];
            await foreach (var chunk in source.ReadAsync(CancellationToken.None))
            {
                Assert.InRange(chunk.Bytes.Length, 1, 4096);
                chunks.Add(chunk);
            }
            string stdout = string.Concat(chunks.Where(item => item.Stream == LogOutput.StandardOutput)
                .Select(item => Encoding.UTF8.GetString(item.Bytes.Span)));
            string stderr = string.Concat(chunks.Where(item => item.Stream == LogOutput.StandardError)
                .Select(item => Encoding.UTF8.GetString(item.Bytes.Span)));
            Assert.Equal(
                "--session|Dev & Test|container|logs|--tail|12|--follow|--since|1970-01-01T00:00:00.0000000Z|web & worker",
                stdout);
            Assert.Equal("stderr-line", stderr);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task NonzeroProcessExitIsFailureAfterOutputIsDrained()
    {
        var (directory, script) = CreateScript("[Console]::Write('partial'); exit 7");
        try
        {
            var source = new WslcContainerLogSource(PowerShell, session, "id",
                new(), ["-NoLogo", "-NoProfile", "-File", script]);
            var output = new StringBuilder();
            var error = await Assert.ThrowsAsync<IOException>(async () =>
            {
                await foreach (var chunk in source.ReadAsync(CancellationToken.None))
                    output.Append(Encoding.UTF8.GetString(chunk.Bytes.Span));
            });
            Assert.Equal("partial", output.ToString());
            Assert.Contains("code 7", error.Message);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task StopDrainsOutputAlreadyWrittenByHarmlessChildProcess()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"PodWin-logs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string markerPath = Path.Combine(directory, "written");
        string pidPath = Path.Combine(directory, "child.pid");
        string escapedMarkerPath = markerPath.Replace("'", "''", StringComparison.Ordinal);
        string escapedPidPath = pidPath.Replace("'", "''", StringComparison.Ordinal);
        var (_, script) = CreateScript(
            "$current = [Diagnostics.Process]::GetCurrentProcess(); " +
            $"[IO.File]::WriteAllLines('{escapedPidPath}', @([string]$current.Id, [string]$current.StartTime.ToUniversalTime().Ticks)); " +
            "$line = 'x' * 4095; " +
            "1..256 | ForEach-Object { [Console]::Out.WriteLine($line) }; " +
            "[Console]::Out.Write('last-before-stop'); [Console]::Out.Flush(); " +
            $"[IO.File]::WriteAllText('{escapedMarkerPath}', 'written'); " +
            "Start-Sleep -Seconds 30",
            directory);
        TestProcessIdentity? processIdentity = null;
        try
        {
            var source = new WslcContainerLogSource(PowerShell, session, "id", new(Follow: true),
                ["-NoLogo", "-NoProfile", "-File", script]);
            await using var model = new ContainerLogsViewModel(_ => source);
            await model.StartAsync();
            await WaitForFileAsync(pidPath, childStartupTimeout);
            processIdentity = await WaitForProcessIdentityAsync(
                pidPath, "powershell", childStartupTimeout);
            await WaitForFileAsync(markerPath, childStartupTimeout, processIdentity);

            await model.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("last-before-stop", model.Lines[^1].Line.Text);
        }
        finally
        {
            StopTestProcess(processIdentity);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationOrEnumeratorDisposalKillsChildProcess(bool cancel)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"PodWin-logs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string pidPath = Path.Combine(directory, "child.pid");
        string escapedPidPath = pidPath.Replace("'", "''", StringComparison.Ordinal);
        var (_, script) = CreateScript(
            "$current = [Diagnostics.Process]::GetCurrentProcess(); " +
            $"[IO.File]::WriteAllLines('{escapedPidPath}', @([string]$current.Id, [string]$current.StartTime.ToUniversalTime().Ticks)); " +
            "[Console]::Write('ready`n'); Start-Sleep -Seconds 30", directory);
        using var cancellation = new CancellationTokenSource();
        var source = new WslcContainerLogSource(PowerShell, session, "id", new(Follow: true),
            ["-NoLogo", "-NoProfile", "-File", script]);
        var enumerator = source.ReadAsync(cancellation.Token).GetAsyncEnumerator();
        int processId = 0;
        TestProcessIdentity? processIdentity = null;
        try
        {
            Assert.True(await enumerator.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            await WaitForFileAsync(pidPath);
            // The fixture's recorded start time protects the PID/file-to-handle gap.
            processIdentity = TestProcessIdentity.OpenFile(pidPath, "powershell");
            Assert.NotNull(processIdentity);
            processId = processIdentity.ProcessId;
            if (cancel)
            {
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => enumerator.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            }
            else
            {
                await enumerator.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            }
            await WaitForExitAsync(processId);
            Assert.False(IsRunning(processId));
        }
        finally
        {
            await cancellation.CancelAsync();
            try { await enumerator.DisposeAsync(); }
            catch (Exception) { }
            StopTestProcess(processIdentity);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SourceCannotUseImplicitDefaultSession()
    {
        var source = new WslcContainerLogSource(PowerShell, new(0, "default"), "id", new());
        await using var enumerator = source.ReadAsync(CancellationToken.None).GetAsyncEnumerator();
        await Assert.ThrowsAsync<InvalidOperationException>(() => enumerator.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task StreamingSourceGateRevalidatesBeforeCreatingProcessSource()
    {
        var runner = new FakeRunner();
        var prerequisites = new FakePrerequisites();
        var service = new ConnectionService(new(runner), new FakeDialogs(), prerequisites);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateLogSourceAsync(session, container, () => throw new Xunit.Sdk.XunitException("factory ran"), default));

        await service.ConnectAsync(session, default);
        runner.Calls.Clear();
        prerequisites.Calls.Clear();
        bool created = false;
        var result = await service.CreateLogSourceAsync(session, container, () =>
        {
            created = true;
            Assert.Collection(prerequisites.Calls,
                operation => Assert.Equal(RuntimeOperation.Logs, operation));
            Assert.Collection(runner.Calls,
                call => Assert.Equal(["info", "--format", "json"], call));
            return new EmptySource();
        }, default);

        Assert.IsType<EmptySource>(result);
        Assert.True(created);
    }

    private static string PowerShell => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    private static (string Directory, string Script) CreateScript(string contents, string? directory = null)
    {
        directory ??= Path.Combine(Path.GetTempPath(), $"PodWin-logs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string script = Path.Combine(directory, "fake-wslc.ps1");
        File.WriteAllText(script, contents, new UTF8Encoding(false));
        return (directory, script);
    }

    private static async Task WaitForFileAsync(
        string path, TimeSpan? timeout = null, TestProcessIdentity? processIdentity = null)
    {
        timeout ??= childStartupTimeout;
        var deadline = Stopwatch.StartNew();
        while (!File.Exists(path) && deadline.Elapsed < timeout)
            await Task.Delay(20);
        var state = processIdentity?.ReadState();
        Assert.True(
            File.Exists(path),
            $"The harmless child did not create its process marker after " +
            $"{deadline.Elapsed.TotalMilliseconds:0}ms. HasExited: {state?.HasExited.ToString() ?? "unknown"}; " +
            $"ExitCode: {state?.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}.");
    }

    private static async Task<TestProcessIdentity> WaitForProcessIdentityAsync(
        string path, string expectedProcessName, TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        TestProcessIdentity? identity;
        while ((identity = TestProcessIdentity.OpenFile(
                   path, expectedProcessName)) is null &&
               deadline.Elapsed < timeout)
        {
            await Task.Delay(20);
        }

        Assert.True(
            identity is not null,
            $"The harmless child did not publish a complete process identity after " +
            $"{deadline.Elapsed.TotalMilliseconds:0}ms.");
        return identity!;
    }

    private static async Task WaitForExitAsync(int processId)
    {
        var deadline = Stopwatch.StartNew();
        while (IsRunning(processId) && deadline.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
    }

    private static bool IsRunning(int processId)
    {
        try { return !Process.GetProcessById(processId).HasExited; }
        catch (ArgumentException) { return false; }
    }

    private static void StopTestProcess(TestProcessIdentity? identity)
    {
        using (identity)
            identity?.StopProcessTree();
    }

    private sealed class EmptySource : IContainerLogSource
    {
        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            Calls.Add(arguments.ToArray());
            if (arguments[0] == "info")
                return Task.FromResult(new CommandResult(0, environment, ""));
            return Task.FromResult(new CommandResult(0, "", ""));
        }
    }

    private sealed class FakePrerequisites : IRuntimePrerequisites
    {
        public List<RuntimeOperation> Calls { get; } = [];
        public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken token)
        {
            Calls.Add(operation);
            return Task.FromResult(new RuntimePrerequisiteReport([]));
        }
    }

    private sealed class FakeDialogs : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession selected, CancellationToken token) =>
            Task.FromResult(true);
    }
}
