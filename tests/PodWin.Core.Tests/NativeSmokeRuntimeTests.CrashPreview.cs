using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Theory]
    [InlineData("saved")]
    [InlineData("unavailable")]
    [InlineData(null)]
    [InlineData("invalid")]
    public void TryGetCrashPreviewSelectsTheRequestedFixture(string? scenario)
    {
        var args = scenario is null
            ? Array.Empty<string>()
            : new[] { NativeSmokeRuntime.CrashPreviewArgument + scenario };
        var baseDirectory = Path.Combine(Path.GetTempPath(), "PodWinSmoke");

        if (scenario == "invalid")
        {
            Assert.Throws<ArgumentException>(
                () => NativeSmokeRuntime.TryGetCrashPreview(args, baseDirectory, out _));
            return;
        }

        var found = NativeSmokeRuntime.TryGetCrashPreview(args, baseDirectory, out var directory);
        Assert.Equal(scenario is not null, found);
        Assert.Equal(scenario == "saved"
            ? Path.Combine(baseDirectory, "NativeSmokeCrashPreview")
            : null, directory);
    }

    [Fact]
    public async Task MissingEvidenceDirectoryFailsBeforeLaunchingPodWin()
    {
        var harness = Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var executable = Path.Combine(AppContext.BaseDirectory, $"does-not-exist-{Guid.NewGuid():N}.exe");
        var evidenceDirectory = Path.Combine(
            AppContext.BaseDirectory, $"missing-evidence-{Guid.NewGuid():N}");
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", harness,
                     "-Executable", executable, "-EvidenceDirectory", evidenceDirectory
                 })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var standardOutput = await output;
        var standardError = await error;
        var combinedOutput = standardOutput + standardError;

        Assert.NotEqual(0, process.ExitCode);
        Assert.Contains(
            $"-EvidenceDirectory '{evidenceDirectory}' does not exist; create it before running the harness.",
            combinedOutput,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Started PodWin PID", combinedOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("SmokeScriptLine=", combinedOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void CrashPreviewHarnessUsesTaskDialogNamesAndSafeDismissal()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", "Test-Startup.ps1");
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length >= 3, "Test-Startup.ps1 is empty.");
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var body = FunctionBody(HarnessSource.ReadOutput().ReplaceLineEndings("\n"),
            "function Assert-CrashPreview {");
        Assert.Contains("[System.Windows.Automation.AutomationElement]::NameProperty",
            body, StringComparison.Ordinal);
        Assert.Contains("& $buttonByName 'Open diagnostics folder'", body, StringComparison.Ordinal);
        Assert.Contains("& $buttonByName 'Close'", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AutomationIdProperty", body, StringComparison.Ordinal);
        Assert.Contains("$close.TryGetCurrentPattern", body, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", body,
            StringComparison.Ordinal);
        Assert.Contains("0x0466, [IntPtr] 8", body, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x1B)", body, StringComparison.Ordinal);
        Assert.Contains("Send-Chord @([uint16] 0x11) ([uint16] 0x43)", body, StringComparison.Ordinal);
        Assert.Contains("DwmGetWindowAttribute", body, StringComparison.Ordinal);
        Assert.Contains("$close.Current.AutomationId -ceq '8'", body, StringComparison.Ordinal);
        Assert.Contains("$close.Current.AutomationId -clike 'CommandButton_*'", body, StringComparison.Ordinal);
        Assert.Contains("MeanLuminance", body, StringComparison.Ordinal);
        Assert.Contains("$mean -gt 0.25", body, StringComparison.Ordinal);
        Assert.Contains("TextContrast", body, StringComparison.Ordinal);
        Assert.Contains("$contrastRatio -lt 4.5", body, StringComparison.Ordinal);
        Assert.Contains("($highContrast.Flags -band 1) -ne 0", body, StringComparison.Ordinal);
        Assert.Contains("HKCU:\\Control Panel\\Accessibility\\HighContrast", body,
            StringComparison.Ordinal);
        Assert.Contains("TaskDialog High Contrast fallback", body, StringComparison.Ordinal);
        Assert.Contains("0x534B0008", body, StringComparison.Ordinal);
        Assert.Contains("GetFocusedWindow($process.MainWindowHandle)", body,
            StringComparison.Ordinal);
        Assert.Contains("MeasureText", body, StringComparison.Ordinal);
        Assert.Contains("$buttonWidthPixels -lt $measuredTextWidth + 8", body,
            StringComparison.Ordinal);
        Assert.Contains("The Dark crash preview did not use the owner-drawn dark path.",
            body, StringComparison.Ordinal);
        Assert.Contains("$CrashPreviewAppearance -eq 'Dark'", body, StringComparison.Ordinal);
        Assert.Contains("$_.Current.AutomationId -in @('100', '8')", body, StringComparison.Ordinal);
        Assert.Contains("DWMWA", body.Replace("20, [ref] $immersiveDark", "DWMWA"),
            StringComparison.Ordinal);
        Assert.DoesNotContain("GetDlgItem", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Choose OK to open", body, StringComparison.Ordinal);
        Assert.Contains("StartupCrash", body, StringComparison.Ordinal);
    }
}
