using System.Diagnostics;

namespace PodWin.Core.Tests;

public sealed class StartupDiagnosticsTests
{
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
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
        Assert.Contains("PASS: actual native finalizer rejects non-clean exits before fake cleanup; seven cases, no app launch.", output);
        Assert.Contains("PASS: prerequisite retry: 17 availability cases, 6 readiness cases, prior null failure, 5 enabled-guard mutation detections; original helpers restored.", output);
        Assert.Contains("PASS: startup diagnostics, redaction, malformed PE, probe failures, original exception, no retry, unchanged success, Environment content negative/mutation cases, and native viewport oracle cases.", output);
    }
}
