using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class StartupDiagnosticsTests
{
    private static readonly TimeSpan startupDiagnosticsOuterBudget = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task HarmlessFilesAndFakeStartExerciseLaunchFailureDiagnostics()
    {
        var startInfo = new ProcessStartInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        // A PowerShell 7 parent can otherwise hide Windows PowerShell's built-in modules.
        startInfo.Environment["PSModulePath"] = Path.Combine(
            Path.GetDirectoryName(startInfo.FileName)!, "Modules");
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-File",
            Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-StartupDiagnostics.ps1") })
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        // The full diagnostic contract runs multiple Windows PowerShell AST probes.
        // Native ARM64 hosted runners can exceed the former one-minute x64 bound.
        using var timeout = new CancellationTokenSource(startupDiagnosticsOuterBudget);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }
        var output = await stdout;
        var errors = await stderr;
        Assert.True(process.ExitCode == 0, $"Diagnostic contract failed: {output}\n{errors}");
        Assert.Contains("PASS: native smoke exit classifier rejects nonzero, timeout, missing exit code, and remaining windows.", output);
        Assert.Contains("PASS: a close that does not end cleanly reports the app exit code and how long after its last result it came.", output);
        Assert.Contains("PASS: actual native finalizer rejects non-clean exits before fake cleanup; seven cases, no app launch.", output);
        Assert.Contains("PASS: prerequisite retry: 18 availability cases, 6 readiness cases, prior null failure, 6 enabled-guard mutation detections; original helpers restored.", output);
        Assert.Contains("PASS: Agent MCP badge: a badge in view, out of view and never in view; the check without the scroll fails as the hosted run did; the scroll never moves the focus.", output);
        Assert.Contains("PASS: footer snapshot: a footer that is late, empty or still an earlier count is waited for; one that stays wrong or missing fails with the text read last; the single read fails as the hosted run did.", output);
        Assert.Contains("PASS: Invoke-Button: a button that the page scrolls away after it was seen is scrolled to again and pressed in view; one that is cut off or never stays in place fails unpressed; the two looks that were there fail as the hosted run did.", output);
        Assert.Contains("PASS: startup diagnostics, redaction, malformed PE, probe failures, original exception, no retry, unchanged success, Environment content negative/mutation cases, and native viewport oracle cases.", output);
    }

    [Fact]
    public void StartupDiagnosticsInnerBoundIsBelowConsumedOuterBudget()
    {
        var artifact = Path.Combine(
            AppContext.BaseDirectory,
            "StartupDiagnostics",
            "Test-StartupDiagnostics.ps1");
        Assert.True(File.Exists(artifact), $"Startup diagnostics runner artifact not found: {artifact}");

        AssertInnerBoundBelowOuterBudget(File.ReadAllText(artifact), startupDiagnosticsOuterBudget);
    }

    [Fact]
    public void StartupDiagnosticsInnerBoundDiscoveryFailsWhenCallIsMissing()
    {
        var exception = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertInnerBoundBelowOuterBudget("Write-Output 'no process wait here'", TimeSpan.FromMinutes(5)));

        Assert.Contains("expected exactly one executable", exception.Message);
        Assert.Contains("$child.WaitForExit(<milliseconds>)", exception.Message);
    }

    [Fact]
    public void StartupDiagnosticsInnerBoundDiscoveryFailsWhenCallIsDuplicated()
    {
        var exception = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertInnerBoundBelowOuterBudget(
                "$child.WaitForExit(120000)\n$child.WaitForExit(120000)",
                TimeSpan.FromMinutes(5)));

        Assert.Contains("expected exactly one executable", exception.Message);
        Assert.Contains("found 2", exception.Message);
    }

    [Fact]
    public void StartupDiagnosticsInnerBoundDiscoveryFailsWhenArgumentIsNotNumeric()
    {
        var exception = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertInnerBoundBelowOuterBudget(
                "$child.WaitForExit('not-a-number')",
                TimeSpan.FromMinutes(5)));

        Assert.Contains("not numeric", exception.Message);
        Assert.Contains("'not-a-number'", exception.Message);
    }

    [Fact]
    public void StartupDiagnosticsInnerBoundDiscoveryIgnoresCommentedCalls()
    {
        var exception = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertInnerBoundBelowOuterBudget(
                "# $child.WaitForExit(300000)\n<# $child.WaitForExit(300000) #>",
                TimeSpan.FromMinutes(5)));

        Assert.Contains("expected exactly one executable", exception.Message);
    }

    [Fact]
    public void StartupDiagnosticsOuterBudgetRejectsInnerBoundAtOrAboveIt()
    {
        var exception = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertInnerBoundBelowOuterBudget(
                "$child.WaitForExit(300000)",
                TimeSpan.FromMilliseconds(300000)));

        Assert.Contains("300000 ms", exception.Message);
        Assert.Contains("300000 ms", exception.Message);

        exception = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertInnerBoundBelowOuterBudget(
                "$child.WaitForExit(300001)",
                TimeSpan.FromMilliseconds(300000)));

        Assert.Contains("300001 ms", exception.Message);
        Assert.Contains("300000 ms", exception.Message);
    }

    private static void AssertInnerBoundBelowOuterBudget(string scriptText, TimeSpan outerBudget)
    {
        var executableText = Regex.Replace(scriptText, @"(?s)<#.*?#>", string.Empty);
        executableText = Regex.Replace(executableText, @"(?m)#.*$", string.Empty);

        var calls = Regex.Matches(
            executableText,
            @"\$child\.WaitForExit\(\s*([^)\r\n]+)\s*\)",
            RegexOptions.CultureInvariant);
        Assert.True(
            calls.Count == 1,
            $"Startup diagnostics inner-bound discovery expected exactly one executable $child.WaitForExit(<milliseconds>) call; found {calls.Count}. " +
            "Discovery matches only the exact $child.WaitForExit(<argument>) call in executable PowerShell text after removing line and block comments.");

        var argument = calls[0].Groups[1].Value.Trim();
        Assert.True(
            long.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var innerMilliseconds),
            $"Startup diagnostics inner-bound argument '{argument}' is not numeric; " +
            "discovery requires the exact $child.WaitForExit(<milliseconds>) call with a decimal millisecond integer.");

        var outerMilliseconds = checked((long)outerBudget.TotalMilliseconds);
        Assert.True(
            innerMilliseconds < outerMilliseconds,
            $"Startup diagnostics inner bound must be below the outer budget: inner={innerMilliseconds} ms, outer={outerMilliseconds} ms.");
    }
}
