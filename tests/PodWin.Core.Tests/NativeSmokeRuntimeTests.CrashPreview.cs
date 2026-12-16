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

    private static async Task<(int ExitCode, string Output, string Error)> RunFailingHarnessAsync(
        string executable, string recordPath)
    {
        var harness = HarnessSource.OutputEntry;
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
                     "-Executable", executable, "-FailureRecordPath", recordPath
                 })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await output, await error);
    }

    private static string PlantedMissingExecutable(out string marker)
    {
        marker = $"{Environment.UserName}-marker-{Guid.NewGuid():N}";
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            marker, "does-not-exist.exe");
    }

    [Fact]
    public async Task FailingLaneWritesRedactedLocalFailureRecordAndKeepsConsoleWithheld()
    {
        var executable = PlantedMissingExecutable(out var marker);
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "failure.json");
        try
        {
            var run = await RunFailingHarnessAsync(executable, recordPath);
            var console = run.Output + run.Error;

            Assert.NotEqual(0, run.ExitCode);
            Assert.Contains("exception details were withheld", run.Error, StringComparison.Ordinal);
            Assert.Matches(
                @"(?m)^SmokeScriptLine=\d+; HResult=-?\d+; Type=[A-Za-z]+; InnerType=[A-Za-z.]+\r?$",
                run.Error);
            Assert.DoesNotContain("because it does not exist", console, StringComparison.Ordinal);
            Assert.DoesNotContain("does-not-exist", console, StringComparison.Ordinal);
            Assert.DoesNotContain(marker, console, StringComparison.OrdinalIgnoreCase);

            var errorLines = run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToArray();
            Assert.Equal(3, errorLines.Length);
            Assert.StartsWith("Startup smoke failed during compiled runtime preflight;", errorLines[0],
                StringComparison.Ordinal);
            Assert.StartsWith("SmokeScriptLine=", errorLines[1], StringComparison.Ordinal);
            Assert.Matches(@"^FailureRecord=failure\.json; Sha256=[0-9A-F]{64}$", errorLines[2]);
            Assert.DoesNotContain(directory, console, StringComparison.OrdinalIgnoreCase);

            Assert.True(File.Exists(recordPath), "The local failure record was not written.");
            var bytes = await File.ReadAllBytesAsync(recordPath);
            Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "The record must be UTF-8 without a BOM.");
            Assert.Equal(
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
                errorLines[2][^64..]);

            var raw = System.Text.Encoding.UTF8.GetString(bytes);
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            Assert.Equal("podwin.native-smoke.failure/1", root.GetProperty("Schema").GetString());
            Assert.True(DateTime.TryParse(
                root.GetProperty("TimestampUtc").GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal, out _));
            Assert.Equal("Startup", root.GetProperty("Scenario").GetString());
            Assert.Equal("compiled runtime preflight", root.GetProperty("Phase").GetString());
            var scriptName = root.GetProperty("ScriptName").GetString()!;
            Assert.Equal(Path.GetFileName(HarnessSource.OutputEntry), scriptName);
            Assert.DoesNotContain('\\', scriptName);
            Assert.True(root.GetProperty("ScriptLineNumber").GetInt32() > 0);
            Assert.True(root.GetProperty("OffsetInLine").GetInt32() > 0);
            var chain = root.GetProperty("Exceptions").EnumerateArray().ToArray();
            Assert.NotEmpty(chain);
            Assert.False(string.IsNullOrWhiteSpace(chain[0].GetProperty("Message").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(chain[0].GetProperty("Type").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("ScriptStackTrace").GetString()));

            var decoded = raw.Replace("\\\\", "\\");
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Assert.DoesNotContain(profile, decoded, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(marker, decoded, StringComparison.OrdinalIgnoreCase);
            if (Environment.UserName.Length >= 4)
                Assert.DoesNotContain(Environment.UserName, decoded, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(
                "<USERPROFILE>", chain[0].GetProperty("Message").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExistingFailureRecordIsNeverOverwrittenAndConsoleStaysConstant()
    {
        var executable = PlantedMissingExecutable(out _);
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "failure.json");
        await File.WriteAllTextAsync(recordPath, "PRE-EXISTING");
        try
        {
            var run = await RunFailingHarnessAsync(executable, recordPath);

            Assert.NotEqual(0, run.ExitCode);
            Assert.Equal("PRE-EXISTING", await File.ReadAllTextAsync(recordPath));
            Assert.Contains("Local failure record unavailable.", run.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("FailureRecord=", run.Error, StringComparison.Ordinal);
            Assert.Contains("exception details were withheld", run.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("because it does not exist", run.Output + run.Error, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordRedactsEveryProfileValueLongestFirst()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "synthetic.json");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                $env:USERPROFILE = 'C:\Users\Alice'
                $env:LOCALAPPDATA = 'C:\Users\Alice\AppData\Local'
                $env:APPDATA = 'C:\Users\Alice\AppData\Roaming'
                $env:TEMP = 'C:\Users\Alice\AppData\Local\Temp'
                $env:USERNAME = 'Alice'
                $env:COMPUTERNAME = 'PODBOX9'
                $env:USERDOMAIN = 'FAKEDOM'
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                $process = $null
                $FailureRecordPath = '{{recordPath}}'
                $message = 'c:\users\ALICE\appdata\local\temp\x.tmp; C:\Users\Alice\AppData\Local\cache; ' +
                    'C:\Users\Alice\AppData\Roaming\z; C:\Users\Alice\source\f.ps1; host podbox9; ' +
                    'FAKEDOM\alice; D:\Users\Bob\docs\y'
                try {
                    throw [System.InvalidOperationException]::new(
                        $message, [System.ArgumentException]::new('inner on PODBOX9 for ALICE'))
                }
                catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                [IO.File]::ReadAllText($FailureRecordPath)
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(run.Output);
            var chain = document.RootElement.GetProperty("Exceptions").EnumerateArray().ToArray();
            Assert.Equal(2, chain.Length);
            Assert.Equal("System.InvalidOperationException", chain[0].GetProperty("Type").GetString());
            Assert.Equal("System.ArgumentException", chain[1].GetProperty("Type").GetString());
            Assert.Equal(
                "<TEMP>\\x.tmp; <LOCALAPPDATA>\\cache; <APPDATA>\\z; <USERPROFILE>\\source\\f.ps1; " +
                "host <COMPUTERNAME>; <USERDOMAIN>\\<USERNAME>; <USERS>\\<redacted>\\docs\\y",
                chain[0].GetProperty("Message").GetString());
            Assert.Equal(
                "inner on <COMPUTERNAME> for <USERNAME>",
                chain[1].GetProperty("Message").GetString()!.Replace("\r\n", "\n").Split('\n')[0]);
            var raw = await File.ReadAllTextAsync(recordPath);
            foreach (var leak in new[] { "alice", "podbox9", "fakedom", "bob" })
                Assert.DoesNotContain(leak, raw, StringComparison.OrdinalIgnoreCase);
            Assert.Matches(@"^FailureRecord=synthetic\.json; Sha256=[0-9A-F]{64}\r?$", run.Error.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordDefaultsUnderLocalAppDataNeverUnderTheRepository()
    {
        var root = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                $env:LOCALAPPDATA = '{{root}}'
                $phase = 'synthetic phase'
                $resolvedScenario = 'Crash Preview/1'
                $process = $null
                $FailureRecordPath = $null
                try { throw 'synthetic' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            var files = Directory.GetFiles(
                Path.Combine(root, "PodWin.NativeSmoke", "failures"), "*.json");
            var file = Assert.Single(files);
            Assert.Matches(@"^\d{8}T\d{9}Z-Crash_Preview_1\.json$", Path.GetFileName(file));
            Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
            Assert.StartsWith(
                $"FailureRecord={Path.GetFileName(file)}; Sha256=", run.Error.Trim(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PassingLaneNeverInvokesTheFailureRecordWriter()
    {
        // A native pass cannot run here; this executes the real main catch clause text around a stub writer.
        const string body = """
            $mainCatch = @($ast.FindAll({ param($node)
                $node -is [System.Management.Automation.Language.CatchClauseAst] -and
                $node.Body.Extent.Text.Contains('exception details were withheld') }, $true))
            if ($mainCatch.Count -ne 1) { throw 'The main catch was not found exactly once.' }
            function Write-LocalFailureRecord { [Console]::Out.WriteLine('WRITER-INVOKED') }
            $failed = $false
            $window = $null
            $process = $null
            $ContainerDetails = $false
            $phase = 'synthetic phase'
            $tryBody = if ($env:PODWIN_SYNTHETIC_FAIL -eq 'true') { 'throw ''synthetic failure''' } else { "'body ok'" }
            $script = "try { $tryBody } catch " + $mainCatch[0].Body.Extent.Text
            . ([scriptblock]::Create($script))
            """;

        var passing = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], body);
        Assert.True(passing.ExitCode == 0, $"{passing.Output}\n{passing.Error}");
        Assert.DoesNotContain("WRITER-INVOKED", passing.Output, StringComparison.Ordinal);

        var failing = await RunExtractedHarnessFunctionsAsync(
            ["Write-LocalFailureRecord"], "$env:PODWIN_SYNTHETIC_FAIL = 'true'\n" + body);
        Assert.Equal(1, failing.ExitCode);
        Assert.True(Regex.Count(failing.Output, "WRITER-INVOKED") == 1, failing.Output);
        Assert.DoesNotContain("synthetic failure", failing.Output + failing.Error, StringComparison.Ordinal);
    }
}
