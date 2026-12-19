using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class HostedArm64WslMitigationContractTests
{
    private const string stepName = "Disable hosted ARM64 WSL launchers";

    private static string Workflow() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Workflows", "build-and-test.yml"));

    private static string Script() => Tool("Disable-HostedWslLaunchers.ps1");

    private const string allowlist = @"^(WslLauncher|WslIfeo); [A-Za-z0-9=;_ .:\-]*$";

    private static string Tool(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "tools", name)))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "tools", name));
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
}
