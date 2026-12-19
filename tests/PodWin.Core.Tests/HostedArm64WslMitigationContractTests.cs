using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class HostedArm64WslMitigationContractTests
{
    private const string stepName = "Disable hosted ARM64 WSL launchers";

    private static string Workflow() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Workflows", "build-and-test.yml"));

    private static string Script() => Tool("Disable-HostedWslLaunchers.ps1");

    private const string allowlist = @"^(?!.*(gh[pousr]_|github_pat_))(WslLauncher|WslIfeo)(; (DryRun|SampleSeconds|PostSampleSeconds|HostedArm64|Step|Failed|Service|State|StartMode|Task|RunKey|Value|Start|Parent|Grandparent|SvchostGroup|WouldDisableService|WouldDisableTask|WouldStop|WouldCompile|WouldRegisterDebugger|DisabledService|DisabledTask|Stopped|StopFailed|Dropped|Skipped|Registered|PostMitigation|Seconds|WslStarts|StubLaunches|Utc|PodWinAncestor|Launches|Rejected)(=[A-Za-z0-9_.:\-]{1,64})?)+$";

    private static readonly string[] shellArguments = ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass"];

    private static readonly string[] runnerVariables =
        ["GITHUB_ACTIONS", "RUNNER_ENVIRONMENT", "RUNNER_ARCH", "RUNNER_TEMP", "PROCESSOR_ARCHITEW6432"];

    // Commands that can change a service, task, process or registry value. RunDisableAsync shadows all of them, and the
    // launcher may call no other command than these and launcherReaders.
    private static readonly string[] launcherMutators =
    [
        "Stop-Service", "Set-Service", "Restart-Service", "Suspend-Service",
        "Disable-ScheduledTask", "Stop-ScheduledTask", "Set-ScheduledTask", "Unregister-ScheduledTask", "Stop-Process",
        "New-Item", "Set-Item", "Remove-Item", "New-ItemProperty", "Set-ItemProperty", "Remove-ItemProperty",
        "Rename-ItemProperty", "Clear-ItemProperty",
    ];

    private static readonly string[] launcherReaders =
        ["Write-Host", "Get-CimInstance", "Where-Object", "Get-ScheduledTask", "Get-ItemProperty", "Get-Date", "Start-Sleep", "Get-Process", "Out-Null"];

    private static string PsList(IEnumerable<string> names) => string.Join(", ", names.Select(name => "'" + name + "'"));

    // On ARM64, Windows sets a child's PROCESSOR_ARCHITECTURE from the child's real architecture and ignores the
    // environment block, so every harness pins it inside the child before running the script and fails if it cannot.
    private const string architecturePin =
        """
        $env:PROCESSOR_ARCHITEW6432 = $null
        $env:PROCESSOR_ARCHITECTURE = $Pin
        if ($env:PROCESSOR_ARCHITECTURE -cne $Pin -or $null -ne $env:PROCESSOR_ARCHITEW6432) { Write-Host 'ARCHITECTURE-PIN-FAILED'; exit 76 }
        """;

    private static readonly string wow64PowerShell =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "WindowsPowerShell", "v1.0", "powershell.exe");

    private static Dictionary<string, string> Variables(string variables)
    {
        var environment = variables.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
        environment.TryAdd("PROCESSOR_ARCHITECTURE", "AMD64");
        return environment;
    }

    private static string Tool(string name) => File.ReadAllText(ToolPath(name));

    private static string ToolPath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "tools", name)))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "tools", name);
    }

    private static Dictionary<string, string> HostedArm64() => new()
    {
        ["GITHUB_ACTIONS"] = "true",
        ["RUNNER_ENVIRONMENT"] = "github-hosted",
        ["RUNNER_ARCH"] = "ARM64",
        ["PROCESSOR_ARCHITECTURE"] = "ARM64",
    };

    private sealed record ScriptResult(int ExitCode, string[] Lines, string Error)
    {
        public string Text => string.Join("\n", Lines) + "\n" + Error;
    }

    // Harmless child process: runner variables are removed so a CI test job never looks like the hosted target.
    private static Task<ScriptResult> RunAsync(string shell, IReadOnlyDictionary<string, string>? environment, params string[] arguments) =>
        RunInAsync(null, shell, environment, arguments);

    private static async Task<ScriptResult> RunInAsync(string? workingDirectory, string shell, IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        var start = new ProcessStartInfo(shell)
        {
            WorkingDirectory = workingDirectory ?? "",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in shellArguments.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var name in runnerVariables)
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException(shell + " did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var lines = (await stdout).Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        return new ScriptResult(process.ExitCode, lines, await stderr);
    }

    private sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "podwin-wsl-ifeo-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private const string stubName = "wsl-ifeo-stub.exe";

    // Every Register-WslIfeoStub.ps1 run goes through here. A directory named like the stub occupies every place the
    // stub could be written (the private root, which is also the working directory, TEMP and TMP), so compiling it,
    // and therefore writing the IFEO Debugger and stopping wsl, is impossible even if a guard under test regressed.
    // The architecture-pinning wrapper lives in a separate directory so the root holds only the collision entry.
    private static Task<ScriptResult> RunRegisterAsync(TempDir root, IReadOnlyDictionary<string, string>? environment, params string[] arguments) =>
        RunRegisterAsAsync(root, "powershell.exe", environment, PinnedArchitecture(environment), arguments);

    private static async Task<ScriptResult> RunRegisterAsAsync(TempDir root, string shell, IReadOnlyDictionary<string, string>? environment, string pin, params string[] arguments)
    {
        Directory.CreateDirectory(Path.Combine(root.Path, stubName));
        using var harnessDir = new TempDir();
        var wrapper = Path.Combine(harnessDir.Path, "register-harness.ps1");
        File.WriteAllText(wrapper,
            $$"""
            param([string] $Script, [string] $Pin, [string] $StubDirectory, [int] $PostSampleSeconds, [switch] $DryRun)
            {{architecturePin}}
            $forward = @{} + $PSBoundParameters
            $forward.Remove('Script'); $forward.Remove('Pin')
            & $Script @forward
            exit $LASTEXITCODE
            """);
        var isolated = new Dictionary<string, string>(environment ?? new Dictionary<string, string>())
        {
            ["TEMP"] = root.Path,
            ["TMP"] = root.Path,
        };
        return await RunInAsync(root.Path, shell, isolated, ["-File", wrapper, "-Script", ToolPath("Register-WslIfeoStub.ps1"), "-Pin", pin, .. arguments]);
    }

    private static string PinnedArchitecture(IReadOnlyDictionary<string, string>? environment) =>
        environment?.GetValueOrDefault("PROCESSOR_ARCHITECTURE") ?? "AMD64";

    private static void AssertOnlyTheCollisionEntry(TempDir root) =>
        Assert.Equal([Path.Combine(root.Path, stubName)], Directory.GetFileSystemEntries(root.Path));

    // Every Disable-HostedWslLaunchers.ps1 run goes through here. Each launcherMutators command is shadowed by a global
    // function that prints a non-allowlisted marker and exits 75, so even a regressed host guard cannot stop or disable a
    // WSL service, task or process on the machine running the tests.
    private static Task<ScriptResult> RunDisableAsync(TempDir root, string shell, string variables, params string[] arguments) =>
        RunDisableAsAsync(root, shell, variables, PinnedArchitecture(Variables(variables)), arguments);

    private static Task<ScriptResult> RunDisableAsAsync(TempDir root, string shell, string variables, string pin, params string[] arguments)
    {
        var harness = Path.Combine(root.Path, "launcher-harness.ps1");
        File.WriteAllText(harness,
            $$"""
            param([string] $Script, [string] $Pin, [int] $SampleSeconds, [switch] $DryRun)
            {{architecturePin}}
            foreach ($name in @({{PsList(launcherMutators)}})) {
                Microsoft.PowerShell.Management\Set-Item -LiteralPath "function:global:$name" -Value { Write-Host 'BLOCKED-MUTATION'; exit 75 }
            }
            & $Script -SampleSeconds $SampleSeconds -DryRun:$DryRun
            exit $LASTEXITCODE
            """);
        return RunInAsync(root.Path, shell, Variables(variables), ["-File", harness, "-Script", ToolPath("Disable-HostedWslLaunchers.ps1"), "-Pin", pin, .. arguments]);
    }

    private static string TestSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        const string relative = @"tests\PodWin.Core.Tests\HostedArm64WslMitigationContractTests.cs";
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative)))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    private static void AssertAllowlisted(ScriptResult result)
    {
        Assert.True(result.Error.Length == 0, "No error record may reach the log: " + result.Error);
        foreach (var line in result.Lines)
        {
            Assert.Matches(allowlist, line);
        }
    }

    private static string NativeSmokeJob(string text)
    {
        var start = text.IndexOf("\n  native-smoke:", StringComparison.Ordinal);
        Assert.True(start >= 0, "native-smoke job is missing.");
        var next = Regex.Match(text[(start + 1)..], @"\n  [A-Za-z0-9_-]+:\r?\n");
        return next.Success ? text.Substring(start, next.Index + 1) : text[start..];
    }

    private static string Step(string job, string name)
    {
        var start = job.IndexOf("- name: " + name, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Step '{name}' is missing.");
        var next = job.IndexOf("\n      - ", start + 1, StringComparison.Ordinal);
        return next < 0 ? job[start..] : job[start..next];
    }

    [Fact]
    public void StepIsArm64OnlyBoundedAndRunsBeforeSmoke()
    {
        var job = NativeSmokeJob(Workflow());
        var step = Step(job, stepName);
        Assert.Contains("if: matrix.architecture == 'arm64'", step);
        Assert.Contains("timeout-minutes: 3", step);
        Assert.Contains("continue-on-error: true", step);
        Assert.Contains("Disable-HostedWslLaunchers.ps1 -SampleSeconds 75", step);

        var at = job.IndexOf("- name: " + stepName, StringComparison.Ordinal);
        Assert.True(job.IndexOf("- name: Configure hosted desktop for NativeSmoke", StringComparison.Ordinal) < at);
        Assert.True(at < job.IndexOf("- name: Smoke native navigation", StringComparison.Ordinal));
        Assert.True(at < job.IndexOf("- name: Smoke native combined NativeSmoke scenarios", StringComparison.Ordinal));
    }

    [Fact]
    public void LauncherLoggingIsNamesOnly()
    {
        var step = Step(NativeSmokeJob(Workflow()), stepName);
        Assert.DoesNotMatch("CommandLine|Arguments|WorkingDirectory", step);

        var script = Script();
        Assert.DoesNotContain(".Arguments", script);
        Assert.DoesNotContain("WorkingDirectory", script);
        Assert.DoesNotContain("PathName=", script);
        foreach (var line in script.Split('\n').Where(l => l.Contains("CommandLine", StringComparison.Ordinal)))
        {
            Assert.DoesNotMatch("Write-|Out-|Select-Object|Format-", line);
        }
    }

    [Fact]
    public void IfeoRegistrationRunsArm64OnlyBeforeSmokeInTheBoundedStep()
    {
        var job = NativeSmokeJob(Workflow());
        var step = Step(job, stepName);
        var register = step.IndexOf("powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\\tools\\Register-WslIfeoStub.ps1", StringComparison.Ordinal);
        Assert.True(register > step.IndexOf("Disable-HostedWslLaunchers.ps1", StringComparison.Ordinal));
        Assert.Contains("-PostSampleSeconds 30", step);
        Assert.True(job.IndexOf("- name: " + stepName, StringComparison.Ordinal)
            < job.IndexOf("- name: Smoke native navigation", StringComparison.Ordinal));

        var script = Tool("Register-WslIfeoStub.ps1");
        Assert.Contains(@"Image File Execution Options\wsl.exe", script);
        Assert.Contains("-Name Debugger", script);
        Assert.Contains("-OutputType WindowsApplication", script);
        Assert.Contains("[switch] $DryRun", script);
        Assert.Contains("return 1;", script);
        Assert.Contains("PostMitigation; Seconds=", script);
        Assert.EndsWith("exit 0", script.TrimEnd());
    }

    [Fact]
    public void LogCheckRunsAfterLastSmokeStepAlwaysAndFailsOnPodWinAncestor()
    {
        var job = NativeSmokeJob(Workflow());
        var step = Step(job, "Check hosted ARM64 wsl.exe stub log");
        Assert.Contains("if: always() && matrix.architecture == 'arm64'", step);
        Assert.Contains("timeout-minutes: 2", step);
        Assert.Contains("Test-WslIfeoLog.ps1", step);
        Assert.True(job.IndexOf("- name: Smoke native combined NativeSmoke scenarios", StringComparison.Ordinal)
            < job.IndexOf("- name: Check hosted ARM64 wsl.exe stub log", StringComparison.Ordinal));

        var script = Tool("Test-WslIfeoLog.ps1");
        Assert.Contains("PodWinAncestor=True", script);
        Assert.Contains("exit 1", script);
        Assert.Contains("Select-Object -First 200", script);
    }

    [Fact]
    public void OutputAllowlistAndSanitizerArePinnedInEveryScript()
    {
        foreach (var name in new[] { "Disable-HostedWslLaunchers.ps1", "Register-WslIfeoStub.ps1", "Test-WslIfeoLog.ps1" })
        {
            Assert.Contains(allowlist, Tool(name));
        }

        Assert.DoesNotContain("Write-Host \"WslLauncher", Script());
        Assert.Contains(@"-replace '[^A-Za-z0-9_.\-]', '_'", Script());
        Assert.Contains("$s.Substring(0, 64)", Script());
        Assert.Matches(allowlist, "WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False");
        Assert.DoesNotMatch(allowlist, @"WslIfeo; Path=C:\Windows\wsl.exe");
        Assert.DoesNotMatch(allowlist, "WslIfeo; Args=-d \"x\"");
    }

    [Fact]
    public void StubAndLogRecordNamesOnly()
    {
        var all = Tool("Register-WslIfeoStub.ps1") + Tool("Test-WslIfeoLog.ps1");
        Assert.DoesNotMatch("CommandLine|GetCommandLineArgs|Arguments|MainModule|UserName|GetEnvironmentVariable|WorkingDirectory", all);
        Assert.Contains("PodWinAncestor=", all);
        Assert.Contains("i < 8", all);
    }

    [Theory]
    [InlineData("WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False", true)]
    [InlineData("WslLauncher; Start=wsl; Parent=svchost.exe; Grandparent=services.exe; SvchostGroup=netsvcs", true)]
    [InlineData("WslIfeo; DryRun; WouldStop=wsl", true)]
    [InlineData("WslIfeo; Parent=pwsh.exe; X=--exec env GITHUB_TOKEN=ghp_abc123", false)]
    [InlineData("WslIfeo; GITHUB_TOKEN=ghp_abc123", false)]
    [InlineData("WslIfeo; Value=ghp_abc123def456", false)]
    [InlineData("WslIfeo; Parent=github_pat_11ABCDEF", false)]
    [InlineData("WslIfeo; Parent=pwsh.exe; Secret=abc123", false)]
    [InlineData(@"WslIfeo; Parent=C:\Windows\system32\wsl.exe", false)]
    [InlineData("WslIfeo; Parent=--exec env", false)]
    [InlineData("WslIfeo; Args=-d \"x\"", false)]
    [InlineData("WslIfeo; Parent=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
    public void AllowlistAcceptsOnlyFixedKeysWithBoundedTokenValues(string line, bool allowed)
    {
        Assert.Equal(allowed, Regex.IsMatch(line, allowlist));
    }

    [Fact]
    public async Task LogCheckPassesCleanLogAndPrintsItExactly()
    {
        using var dir = new TempDir();
        var log = Path.Combine(dir.Path, "wsl-ifeo.log");
        string[] lines =
        [
            "WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=services.exe; PodWinAncestor=False",
            "WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=unknown; Grandparent=unknown; PodWinAncestor=False",
        ];
        File.WriteAllLines(log, lines);

        var result = await RunAsync("pwsh", null, "-File", ToolPath("Test-WslIfeoLog.ps1"), "-LogPath", log);

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["WslIfeo; Launches=2; Rejected=0", .. lines], result.Lines);
    }

    [Theory]
    [InlineData("True", "WslIfeo; Failed=PodWinLaunchedWsl")]
    [InlineData("Unknown", "WslIfeo; Failed=PodWinAncestorUnknown")]
    public async Task LogCheckFailsWhenOneLaunchHasAPodWinOrUnknownAncestor(string ancestor, string failure)
    {
        using var dir = new TempDir();
        var log = Path.Combine(dir.Path, "wsl-ifeo.log");
        var hit = "WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; Grandparent=explorer.exe; PodWinAncestor=" + ancestor;
        File.WriteAllLines(log, ["WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False", hit]);

        var result = await RunAsync("pwsh", null, "-File", ToolPath("Test-WslIfeoLog.ps1"), "-LogPath", log);

        AssertAllowlisted(result);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(failure, result.Lines[^1]);
        Assert.Contains(hit, result.Lines);
    }

    [Fact]
    public async Task LogCheckCountsRejectedLinesFailsAndNeverPrintsThem()
    {
        using var dir = new TempDir();
        var log = Path.Combine(dir.Path, "wsl-ifeo.log");
        var clean = "WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False";
        File.WriteAllLines(log,
        [
            clean,
            "WslIfeo; Parent=pwsh.exe; X=--exec env GITHUB_TOKEN=ghp_abc123",
            @"WslIfeo; Parent=C:\Users\someone\wsl.exe; PodWinAncestor=False",
        ]);

        var result = await RunAsync("pwsh", null, "-File", ToolPath("Test-WslIfeoLog.ps1"), "-LogPath", log);

        AssertAllowlisted(result);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["WslIfeo; Launches=3; Rejected=2", clean, "WslIfeo; Failed=RejectedLines"], result.Lines);
        Assert.DoesNotContain("ghp_", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", result.Text, StringComparison.Ordinal);
    }

    private const string cleanRecord = "WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False";

    [Theory]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; PodWinAncestor=True; Grandparent=explorer.exe", "PodWinLaunchedWsl")]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; PodWinAncestor=Unknown; Grandparent=explorer.exe", "PodWinAncestorUnknown")]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; Grandparent=explorer.exe; PodWinAncestor=True; PodWinAncestor=False", "PodWinLaunchedWsl")]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; Grandparent=explorer.exe; PodWinAncestor=Unknown; PodWinAncestor=False", "PodWinAncestorUnknown")]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False; PodWinAncestor=False", null)]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=svchost.exe; Grandparent=unknown", null)]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor", null)]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=Invalid", null)]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=false", null)]
    [InlineData("WslIfeo; PodWinAncestor=False; Utc=2026-12-19T10:25:14Z; Parent=svchost.exe; Grandparent=unknown", null)]
    [InlineData("WslIfeo; Parent=svchost.exe; PodWinAncestor=False", null)]
    public async Task LogCheckRejectsNonCanonicalRecordsAndFailsOnUnsafeAncestryInAnyPosition(string record, string? ancestryFailure)
    {
        using var dir = new TempDir();
        var log = Path.Combine(dir.Path, "wsl-ifeo.log");
        File.WriteAllLines(log, [cleanRecord, record]);

        var result = await RunAsync("pwsh", null, "-File", ToolPath("Test-WslIfeoLog.ps1"), "-LogPath", log);

        AssertAllowlisted(result);
        Assert.Equal(1, result.ExitCode);
        string[] failures = ancestryFailure is null
            ? ["WslIfeo; Failed=RejectedLines"]
            : ["WslIfeo; Failed=" + ancestryFailure, "WslIfeo; Failed=RejectedLines"];
        Assert.Equal(["WslIfeo; Launches=2; Rejected=1", cleanRecord, .. failures], result.Lines);
        Assert.DoesNotContain(record, result.Lines);
    }

    [Theory]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; PodWinAncestor=True; Grandparent=explorer.exe", "PodWinLaunchedWsl")]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; PodWinAncestor=Unknown; Grandparent=explorer.exe", "PodWinAncestorUnknown")]
    [InlineData("WslIfeo; Utc=2026-12-19T10:25:14Z; Parent=PodWin.exe; Grandparent=explorer.exe; PodWinAncestor=True", "PodWinLaunchedWsl")]
    public async Task LogCheckChecksRecordsBeyondThePrintCapAtTheDefaultPath(string record, string failure)
    {
        using var dir = new TempDir();
        File.WriteAllLines(Path.Combine(dir.Path, "wsl-ifeo.log"), [.. Enumerable.Repeat(cleanRecord, 200), record]);

        var result = await RunAsync("pwsh", new Dictionary<string, string> { ["RUNNER_TEMP"] = dir.Path }, "-File", ToolPath("Test-WslIfeoLog.ps1"));

        AssertAllowlisted(result);
        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("WslIfeo; Launches=201; Rejected=", result.Lines[0], StringComparison.Ordinal);
        Assert.Equal(200, result.Lines.Count(line => line == cleanRecord));
        Assert.Contains("WslIfeo; Failed=" + failure, result.Lines);
        Assert.DoesNotContain(record, result.Lines);
    }

    [Fact]
    public async Task LogCheckWithoutRunnerTempOrLogPassesWithoutAnErrorRecord()
    {
        var result = await RunAsync("pwsh", null, "-File", ToolPath("Test-WslIfeoLog.ps1"));

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["WslIfeo; Launches=0"], result.Lines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=self-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64")]
    [InlineData("GITHUB_ACTIONS=false;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64")]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=X64;PROCESSOR_ARCHITECTURE=ARM64")]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=AMD64")]
    public async Task RegistrationRefusesEverythingButAHostedArm64RunnerAndChangesNothing(string variables)
    {
        using var dir = new TempDir();
        var environment = variables.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
        environment.TryAdd("PROCESSOR_ARCHITECTURE", "AMD64");

        var result = await RunRegisterAsync(dir, environment, "-StubDirectory", dir.Path, "-PostSampleSeconds", "0");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["WslIfeo; DryRun=False; PostSampleSeconds=0; HostedArm64=False", "WslIfeo; Skipped=NotHostedArm64"], result.Lines);
        AssertOnlyTheCollisionEntry(dir);
    }

    [Fact]
    public async Task DryRunOnAHostedArm64RunnerChangesNothing()
    {
        using var dir = new TempDir();

        var result = await RunRegisterAsync(dir, HostedArm64(), "-StubDirectory", dir.Path, "-DryRun");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            [
                "WslIfeo; DryRun=True; PostSampleSeconds=30; HostedArm64=True",
                "WslIfeo; DryRun; WouldCompile=WindowsApplication",
                "WslIfeo; DryRun; WouldRegisterDebugger=wsl.exe",
                "WslIfeo; DryRun; WouldStop=wsl",
            ],
            result.Lines);
        AssertOnlyTheCollisionEntry(dir);
    }

    [Fact]
    public async Task RegistrationWithoutAStubDirectoryEmitsOnlyAFixedLine()
    {
        using var dir = new TempDir();

        var result = await RunRegisterAsync(dir, HostedArm64(), "-PostSampleSeconds", "0");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["WslIfeo; DryRun=False; PostSampleSeconds=0; HostedArm64=True", "WslIfeo; Registered=False; Failed=NoStubDirectory"], result.Lines);
        AssertOnlyTheCollisionEntry(dir);
    }

    [Fact]
    public async Task CompileFailureEmitsOnlyTheExceptionTypeAndNeverRegisters()
    {
        using var dir = new TempDir();

        var result = await RunRegisterAsync(dir, HostedArm64(), "-StubDirectory", dir.Path, "-PostSampleSeconds", "0");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(2, result.Lines.Length);
        Assert.Equal("WslIfeo; DryRun=False; PostSampleSeconds=0; HostedArm64=True", result.Lines[0]);
        Assert.Matches(@"^WslIfeo; Registered=False; Failed=[A-Za-z]*Exception$", result.Lines[1]);
        Assert.DoesNotContain(dir.Path, result.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RegisteredTrueRequiresTheDebuggerValueToReadBack()
    {
        var script = Tool("Register-WslIfeoStub.ps1");
        var readBack = script.IndexOf("$readBack = (Get-ItemProperty -LiteralPath $ifeoKey -Name Debugger -ErrorAction Stop).Debugger", StringComparison.Ordinal);
        var compare = script.IndexOf("if ($readBack -cne $debugger) {", StringComparison.Ordinal);
        var registered = script.IndexOf("Emit 'WslIfeo; Registered=True'", StringComparison.Ordinal);
        Assert.True(readBack > 0 && readBack < compare && compare < registered);
        Assert.Contains("-OutputType WindowsApplication -Language CSharp -ErrorAction Stop", script);
        Assert.Contains("-PropertyType String -Force -ErrorAction Stop", script);
    }

    [Theory]
    [InlineData("powershell.exe", "")]
    [InlineData("wow64", ";PROCESSOR_ARCHITEW6432=ARM64")]
    public async Task RegistrationFollowsTheInProcessArchitectureNotTheEnvironmentBlock(string shell, string extra)
    {
        using var dir = new TempDir();
        var environment = Variables("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64" + extra);

        var result = await RunRegisterAsAsync(dir, shell == "wow64" ? wow64PowerShell : shell, environment, "AMD64",
            "-StubDirectory", dir.Path, "-PostSampleSeconds", "0");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["WslIfeo; DryRun=False; PostSampleSeconds=0; HostedArm64=False", "WslIfeo; Skipped=NotHostedArm64"], result.Lines);
        AssertOnlyTheCollisionEntry(dir);
    }

    [Fact]
    public void EveryRegistrationRunGoesThroughTheCollisionHelper()
    {
        var source = TestSource();
        Assert.Single(Regex.Matches(source, Regex.Escape("\"-Script\", ToolPath(\"Register-WslIfeoStub.ps1\")")));
        Assert.DoesNotMatch(Regex.Escape("\"-File\", ToolPath(\"Register-WslIfeoStub.ps1\")"), source);
        Assert.Contains("[\"-File\", wrapper, \"-Script\", ToolPath(\"Register-WslIfeoStub.ps1\"), \"-Pin\", pin, .. arguments]", source);
        Assert.Contains("var wrapper = Path.Combine(harnessDir.Path, \"register-harness.ps1\");", source);
        var hosted = nameof(HostedArm64) + "()";
        var uses = source.Split('\n').Where(l => l.Contains(hosted, StringComparison.Ordinal)
            && !l.Contains("private static Dictionary<string, string> " + hosted, StringComparison.Ordinal)).ToList();
        Assert.Equal(3, uses.Count);
        foreach (var line in uses)
        {
            Assert.Contains("RunRegisterAsync(", line);
        }
    }

    [Fact]
    public async Task LogCheckFailsWhenTheLogCannotBeRead()
    {
        using var dir = new TempDir();
        var log = Path.Combine(dir.Path, "wsl-ifeo.log");
        File.WriteAllLines(log, ["WslIfeo; Utc=2026-12-19T10:24:44Z; Parent=svchost.exe; Grandparent=unknown; PodWinAncestor=False"]);
        using var held = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = await RunAsync("pwsh", null, "-File", ToolPath("Test-WslIfeoLog.ps1"), "-LogPath", log);

        AssertAllowlisted(result);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(["WslIfeo; Failed=LogUnreadable"], result.Lines);
    }

    [Fact]
    public void StoppedIsEmittedOnlyAfterASuccessfulStop()
    {
        var script = Tool("Register-WslIfeoStub.ps1");
        var stop = script.IndexOf("Stop-Process -Id $p.Id -Force -ErrorAction Stop", StringComparison.Ordinal);
        var stopped = script.IndexOf("Emit \"WslIfeo; Stopped=$name\"", StringComparison.Ordinal);
        var failed = script.IndexOf("catch { Emit \"WslIfeo; StopFailed=$name; Failed=$(TypeName $_)\" }", StringComparison.Ordinal);
        Assert.True(stop > 0 && stop < stopped && stopped < failed);
        Assert.Single(Regex.Matches(script, Regex.Escape("Stopped=")));
        Assert.DoesNotContain("Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue", script);
    }

    [Fact]
    public async Task StubLogsNamesOnlyAndDetectsAPodWinParent()
    {
        using var dir = new TempDir();
        var harness = Path.Combine(dir.Path, "stub-harness.ps1");
        File.WriteAllText(harness,
            """
            param([string] $Register, [string] $Dir)
            $ErrorActionPreference = 'Stop'
            $text = [IO.File]::ReadAllText($Register)
            $start = $text.IndexOf("`n", $text.IndexOf("`$stubSource = @'")) + 1
            $source = $text.Substring($start, $text.IndexOf("`n'@", $start) - $start).Replace('__LOG__', (Join-Path $Dir 'wsl-ifeo.log'))
            $stub = Join-Path $Dir 'stub.exe'
            $podwin = Join-Path $Dir 'PodWin.exe'
            Add-Type -TypeDefinition $source -OutputAssembly $stub -OutputType WindowsApplication -Language CSharp
            Add-Type -TypeDefinition 'using System.Diagnostics; public static class Launcher { public static int Main(string[] a) { var p = Process.Start(new ProcessStartInfo(a[0], a[1]) { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(); return p.ExitCode; } }' -OutputAssembly $podwin -OutputType ConsoleApplication -Language CSharp
            $direct = Start-Process -FilePath $stub -ArgumentList '--exec env GITHUB_TOKEN=ghp_abc123' -Wait -PassThru
            $child = Start-Process -FilePath $podwin -ArgumentList "`"$stub`" `"--exec env GITHUB_TOKEN=ghp_abc123`"" -Wait -PassThru -NoNewWindow
            "Exit=$($direct.ExitCode),$($child.ExitCode)"
            """);

        var result = await RunAsync("powershell.exe", null, "-File", harness, "-Register", ToolPath("Register-WslIfeoStub.ps1"), "-Dir", dir.Path);

        Assert.True(result.Error.Length == 0, result.Error);
        Assert.Equal(["Exit=1,1"], result.Lines);
        var log = File.ReadAllLines(Path.Combine(dir.Path, "wsl-ifeo.log"));
        Assert.Equal(2, log.Length);
        Assert.Matches(@"^WslIfeo; Utc=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ; Parent=powershell\.exe; Grandparent=[A-Za-z0-9_.\-]+; PodWinAncestor=False$", log[0]);
        Assert.Matches(@"^WslIfeo; Utc=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ; Parent=PodWin\.exe; Grandparent=powershell\.exe; PodWinAncestor=True$", log[1]);
        Assert.All(log, line => Assert.Matches(allowlist, line));
        var all = string.Join("\n", log);
        Assert.DoesNotContain("ghp_", all, StringComparison.Ordinal);
        Assert.DoesNotContain("exec", all, StringComparison.Ordinal);
        Assert.DoesNotContain(dir.Path, all, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StubHasNoArgumentEntryPointAndFailsClosed()
    {
        var script = Tool("Register-WslIfeoStub.ps1");
        var stub = script[script.IndexOf("$stubSource = @'", StringComparison.Ordinal)..script.IndexOf("\n'@", StringComparison.Ordinal)];
        Assert.Single(Regex.Matches(stub, @"\bMain\s*\("));
        Assert.Contains("public static int Main()", stub);
        Assert.DoesNotContain("string[]", stub);
        Assert.Contains("var state = \"Unknown\";", stub);
        Assert.Contains("catch { state = \"Unknown\"; }", stub);
        Assert.Contains("\"; PodWinAncestor=\" + state", stub);
    }

    [Theory]
    [InlineData("Disable-HostedWslLaunchers.ps1", "WslLauncher")]
    [InlineData("Register-WslIfeoStub.ps1", "WslIfeo")]
    [InlineData("Test-WslIfeoLog.ps1", "WslIfeo")]
    public async Task EmitIsTheOnlyWriterAndEnforcesTheAllowlist(string name, string prefix)
    {
        using var dir = new TempDir();
        var harness = Path.Combine(dir.Path, "emit-harness.ps1");
        File.WriteAllText(harness,
            """
            param([string] $Path)
            $ErrorActionPreference = 'Stop'
            $tokens = $null; $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
            if ($errors.Count -gt 0) { 'ParseErrors'; exit 2 }
            function Inside($node, [scriptblock] $test) {
                for ($n = $node.Parent; $n; $n = $n.Parent) { if (& $test $n) { return $true } }
                return $false
            }
            $inEmit = { param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Emit' }
            $inAssignment = { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -or $n -is [System.Management.Automation.Language.ReturnStatementAst] }
            $writer = '^(Write-\w+|echo|Out-(Host|Default|String|File|GridView|Printer)|Tee-Object|Format-\w+|Add-Content|Set-Content|Export-\w+)$'
            foreach ($c in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
                $command = $c.GetCommandName()
                if ($command -and $command -match $writer -and -not (Inside $c $inEmit)) { "Writer=$command" }
            }
            foreach ($t in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.TypeExpressionAst] -and $n.TypeName.Name -match 'Console' }, $true)) { 'Writer=Console' }
            foreach ($p in $ast.FindAll({ param($n)
                    $n -is [System.Management.Automation.Language.PipelineAst] -and $n.PipelineElements.Count -eq 1 -and
                    $n.PipelineElements[0] -is [System.Management.Automation.Language.CommandExpressionAst] -and
                    ($n.PipelineElements[0].Expression -is [System.Management.Automation.Language.StringConstantExpressionAst] -or
                     $n.PipelineElements[0].Expression -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) }, $true)) {
                if (-not (Inside $p $inAssignment)) { 'Writer=BareString' }
            }
            $allowedAst = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq '$allowedLine' }, $true)
            $emitAst = $ast.Find($inEmit, $true)
            . ([scriptblock]::Create($allowedAst.Extent.Text + "`n" + $emitAst.Extent.Text))
            Emit $env:SAMPLE_GOOD
            Emit $env:SAMPLE_SECRET
            Emit $env:SAMPLE_PATH
            """);
        var environment = new Dictionary<string, string>
        {
            ["SAMPLE_GOOD"] = prefix + "; Parent=svchost.exe; PodWinAncestor=False",
            ["SAMPLE_SECRET"] = prefix + "; Task=x; X=--exec env GITHUB_TOKEN=ghp_abc123",
            ["SAMPLE_PATH"] = prefix + @"; Task=\Microsoft\Windows\Wsl\Launch",
        };

        var result = await RunAsync("powershell.exe", environment, "-File", harness, "-Path", ToolPath(name));

        Assert.True(result.Error.Length == 0, result.Error);
        Assert.Equal(
            [environment["SAMPLE_GOOD"], prefix + "; Dropped=NonAllowlisted", prefix + "; Dropped=NonAllowlisted"],
            result.Lines);
    }

    [Theory]
    [InlineData("Disable-HostedWslLaunchers.ps1")]
    [InlineData("Register-WslIfeoStub.ps1")]
    [InlineData("Test-WslIfeoLog.ps1")]
    public void ErrorsPrintOnlyTheExceptionTypeName(string name)
    {
        var script = Tool(name);
        Assert.Contains("$ErrorActionPreference = 'Stop'", script);
        Assert.DoesNotMatch(@"Message|ErrorDetails|ScriptStackTrace|InvocationInfo|TargetObject|CategoryInfo|FullyQualifiedErrorId|Out-String|""\$_""|\$\(\$_\)", script);
        Assert.DoesNotContain("Join-Path \"$", script);
    }

    [Fact]
    public void WatcherFailureRulesStayInEverySmokeStep()
    {
        var job = NativeSmokeJob(Workflow());
        Assert.Equal(2, Regex.Count(job, Regex.Escape("PodWinLaunchedWsl=True|ChainFailed; Process=wsl")));
    }

    [Fact]
    public void ScriptMitigationFailuresNeverFailTheJob()
    {
        var script = Script();
        Assert.Contains("[switch] $DryRun", script);
        Assert.Contains("[int] $SampleSeconds", script);
        Assert.EndsWith("exit 0", script.TrimEnd());
    }

    [Theory]
    [InlineData("")]
    [InlineData("RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64")]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=self-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64")]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=X64;PROCESSOR_ARCHITECTURE=ARM64")]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=AMD64")]
    public async Task LauncherDisablingRefusesEverythingButAHostedArm64RunnerBeforeAnyAction(string variables)
    {
        foreach (var shell in new[] { "pwsh", "powershell.exe" })
        {
            using var dir = new TempDir();

            var result = await RunDisableAsync(dir, shell, variables, "-SampleSeconds", "0");

            AssertAllowlisted(result);
            Assert.Equal(0, result.ExitCode);
            Assert.Equal(["WslLauncher; Skipped=NotHostedArm64"], result.Lines);
        }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64", true)]
    public async Task LauncherDryRunReportsTheHostDecisionAndOnlyLists(string variables, bool hosted)
    {
        using var dir = new TempDir();

        var result = await RunDisableAsync(dir, "pwsh", variables, "-SampleSeconds", "0", "-DryRun");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal($"WslLauncher; DryRun=True; SampleSeconds=0; HostedArm64={hosted}", result.Lines[0]);
        Assert.DoesNotContain(result.Lines, line => Regex.IsMatch(line, "Skipped=|DisabledService=|DisabledTask=|Stopped="));
    }

    [Fact]
    public async Task EveryLauncherMutationFollowsTheHostGuard()
    {
        using var dir = new TempDir();
        var copy = Path.Combine(dir.Path, "launcher-copy.ps1");
        File.WriteAllText(copy, Script());
        var harness = Path.Combine(dir.Path, "guard-harness.ps1");
        File.WriteAllText(harness,
            $$"""
            param([string] $Path)
            $ErrorActionPreference = 'Stop'
            $tokens = $null; $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
            if ($errors.Count -gt 0) { 'ParseErrors'; exit 2 }
            $guards = @($ast.EndBlock.Statements | Where-Object {
                $_ -is [System.Management.Automation.Language.IfStatementAst] -and $_.Clauses.Count -eq 1 -and -not $_.ElseClause -and
                $_.Clauses[0].Item1.Extent.Text -ceq '-not $DryRun -and -not $hosted' -and
                ((@($_.Clauses[0].Item2.Statements) | ForEach-Object { $_.Extent.Text }) -join '|') -ceq "Emit 'WslLauncher; Skipped=NotHostedArm64'|exit 0" })
            "Guards=$($guards.Count)"
            if ($guards.Count -ne 1) { exit 0 }
            $end = $guards[0].Extent.EndOffset
            $functions = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true) | ForEach-Object { $_.Name })
            $mutators = @({{PsList(launcherMutators)}})
            $readers = @({{PsList(launcherReaders)}})
            foreach ($c in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
                $name = $c.GetCommandName()
                if (-not $name -or $functions -contains $name -or $readers -contains $name) { continue }
                if ($mutators -notcontains $name) { "Unshadowed=$name"; continue }
                $inFunction = $false
                for ($n = $c.Parent; $n; $n = $n.Parent) { if ($n -is [System.Management.Automation.Language.FunctionDefinitionAst]) { $inFunction = $true } }
                "Mutator=$name; AfterGuard=$($c.Extent.StartOffset -gt $end -and -not $inFunction)"
            }
            """);

        var result = await RunAsync("powershell.exe", null, "-File", harness, "-Path", copy);

        Assert.True(result.Error.Length == 0, result.Error);
        Assert.Equal(
            [
                "Guards=1",
                "Mutator=Stop-Service; AfterGuard=True",
                "Mutator=Set-Service; AfterGuard=True",
                "Mutator=Disable-ScheduledTask; AfterGuard=True",
                "Mutator=Stop-Process; AfterGuard=True",
            ],
            result.Lines);

        static string Guard(string text) => Regex.Match(text, @"function Test-HostedArm64 \{\r?\n[\s\S]*?\r?\n\}").Value;
        Assert.NotEmpty(Guard(Script()));
        Assert.Equal(Guard(Tool("Register-WslIfeoStub.ps1")), Guard(Script()));
    }

    [Theory]
    [InlineData("pwsh", "")]
    [InlineData("powershell.exe", "")]
    [InlineData("wow64", ";PROCESSOR_ARCHITEW6432=ARM64")]
    public async Task LauncherDisablingFollowsTheInProcessArchitectureNotTheEnvironmentBlock(string shell, string extra)
    {
        using var dir = new TempDir();

        var result = await RunDisableAsAsync(dir, shell == "wow64" ? wow64PowerShell : shell,
            "GITHUB_ACTIONS=true;RUNNER_ENVIRONMENT=github-hosted;RUNNER_ARCH=ARM64;PROCESSOR_ARCHITECTURE=ARM64" + extra, "AMD64",
            "-SampleSeconds", "0");

        AssertAllowlisted(result);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["WslLauncher; Skipped=NotHostedArm64"], result.Lines);
    }

    [Fact]
    public void EveryHarnessPinsTheArchitectureInProcessAndChecksThePin()
    {
        Assert.Equal(
            [
                "$env:PROCESSOR_ARCHITEW6432 = $null",
                "$env:PROCESSOR_ARCHITECTURE = $Pin",
                "if ($env:PROCESSOR_ARCHITECTURE -cne $Pin -or $null -ne $env:PROCESSOR_ARCHITEW6432) { Write-Host 'ARCHITECTURE-PIN-FAILED'; exit 76 }",
            ],
            architecturePin.Split('\n').Select(line => line.TrimEnd('\r')));
        var source = TestSource();
        Assert.Equal(2, Regex.Count(source, Regex.Escape("{{" + nameof(architecturePin) + "}}")));
        Assert.Equal(2, Regex.Count(source, Regex.Escape("\"-Pin\", pin, .. arguments]")));
    }

    [Fact]
    public void EveryLauncherRunGoesThroughTheShadowHelper()
    {
        var source = TestSource();
        Assert.Single(Regex.Matches(source, Regex.Escape("ToolPath(\"Disable-HostedWslLaunchers.ps1\")")));
        Assert.Contains("[\"-File\", harness, \"-Script\", ToolPath(\"Disable-HostedWslLaunchers.ps1\"), \"-Pin\", pin, .. arguments]", source);
    }
}
