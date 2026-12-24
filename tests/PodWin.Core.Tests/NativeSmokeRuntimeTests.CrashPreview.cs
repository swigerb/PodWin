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
                AssertNoStandaloneWord(Environment.UserName, decoded);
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

    private static async Task<string> RunFailureRecordWriterAsync(string preamble)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "record.json");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                foreach ($n in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP', 'USERNAME', 'COMPUTERNAME',
                    'USERDOMAIN', 'USERDNSDOMAIN', 'LOGONSERVER') { [Environment]::SetEnvironmentVariable($n, $null) }
                function New-SyntheticFailure([string] $Message) {
                    try { throw [System.InvalidOperationException]::new($Message) } catch { return $_ }
                }
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                $process = $null
                $FailureRecordPath = '{{recordPath}}'
                {{preamble}}
                Write-LocalFailureRecord $failure
                """);
            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            return await File.ReadAllTextAsync(recordPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordIncludesTheStackTraceForEveryException()
    {
        var raw = await RunFailureRecordWriterAsync("""
            Add-Type -TypeDefinition 'public sealed class SyntheticStackException : System.Exception { private readonly string trace; public SyntheticStackException(string message, string trace, System.Exception inner) : base(message, inner) { this.trace = trace; } public override string StackTrace { get { return trace; } } }'
            $inner = [SyntheticStackException]::new('inner', 'inner stack text', $null)
            try { throw [SyntheticStackException]::new('outer', 'outer stack text', $inner) }
            catch { $failure = $_ }
            """);

        using var document = JsonDocument.Parse(raw);
        var chain = document.RootElement.GetProperty("Exceptions").EnumerateArray().ToArray();
        Assert.Equal(2, chain.Length);
        Assert.Equal("outer stack text", chain[0].GetProperty("StackTrace").GetString());
        Assert.Equal("inner stack text", chain[1].GetProperty("StackTrace").GetString());
    }

    [Fact]
    public async Task HandledWaitTimeoutIsLabeledAsTheLastTimeoutOnAnUnrelatedFailure()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-wait-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "wait-timeout.json");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Wait-ForUi", "Get-WaitTimeoutElements", "Get-WaitTimeoutElementPriority",
                    "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails",
                    "Test-UiElementUnavailable", "Write-LocalFailureRecord"], $$"""
                $phase = 'synthetic wait'
                $resolvedScenario = 'Startup'
                $TimeoutSeconds = 0
                $env:COMPUTERNAME = 'PODBOX9'
                $process = [pscustomobject]@{ HasExited = $false; Id = 73 }
                $script:syntheticElement = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = 73
                        NativeWindowHandle = [IntPtr]::Zero
                        AutomationId = 'SyntheticControl'
                        ClassName = 'SyntheticControlClass'
                        ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Text' }
                        Name = 'visible synthetic text from PODBOX9'
                        ItemStatus = 'synthetic status'
                    }
                }
                $script:syntheticElement | Add-Member NoteProperty FirstChild $null
                $script:syntheticElement | Add-Member NoteProperty NextSibling $null
                $window = [pscustomobject]@{}
                $window | Add-Member NoteProperty FirstChild $script:syntheticElement
                $window | Add-Member NoteProperty NextSibling $null
                $desktop = [pscustomobject]@{ FirstChild = $window; NextSibling = $null }
                function Get-UiRootElement { $desktop }
                function Get-UiFirstChildElement($Element) { $Element.FirstChild }
                function Get-UiNextSiblingElement($Element) { $Element.NextSibling }
                $FailureRecordPath = '{{recordPath}}'
                try { Wait-ForUi { $false } 'synthetic wait condition' }
                catch {
                    if ($_.Exception.Message -cne 'Native UI assertion timed out.') { throw }
                }
                $phase = 'unrelated later failure'
                try { throw 'later synthetic failure' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(recordPath));
            Assert.Equal(
                "unrelated later failure",
                document.RootElement.GetProperty("Phase").GetString());
            Assert.Equal(
                "later synthetic failure",
                document.RootElement.GetProperty("Exceptions")[0].GetProperty("Message").GetString());
            var wait = document.RootElement.GetProperty("LastWaitTimeout");
            Assert.True(DateTime.TryParse(
                wait.GetProperty("TimestampUtc").GetString(),
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out _));
            Assert.Equal("synthetic wait condition", wait.GetProperty("Description").GetString());
            Assert.False(wait.TryGetProperty("Condition", out _));
            Assert.True(wait.GetProperty("ElapsedMilliseconds").GetInt32() >= 0);
            Assert.True(wait.GetProperty("WindowAvailable").GetBoolean());
            Assert.False(wait.GetProperty("ObservedElementsTruncated").GetBoolean());
            var element = Assert.Single(wait.GetProperty("ObservedElements").EnumerateArray())
                .GetString();
            Assert.Equal(
                "Id=SyntheticControl; Class=SyntheticControlClass; ControlType=ControlType.Text; " +
                "Name=visible synthetic text from <COMPUTERNAME>",
                element);
            Assert.DoesNotContain("PODBOX9", await File.ReadAllTextAsync(recordPath),
                StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WaitTimeoutObservationPrioritizesPageContentAndPopupWithinTheNodeBound()
    {
        var setup = """
            function New-Node([string] $Id, [string] $Class, [string] $Name = '') {
                $node = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = 73
                        NativeWindowHandle = [IntPtr]::Zero
                        AutomationId = $Id
                        ClassName = $Class
                        ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Custom' }
                        Name = $Name
                    }
                    FirstChild = $null
                    NextSibling = $null
                }
                $node
            }
            function Link-Children($Parent, [object[]] $Children) {
                $Parent.FirstChild = if ($Children.Count) { $Children[0] } else { $null }
                for ($index = 0; $index -lt $Children.Count - 1; $index++) {
                    $Children[$index].NextSibling = $Children[$index + 1]
                }
            }
            $process = [pscustomobject]@{ HasExited = $false; Id = 73 }
            $shell = New-Node 'ShellNavigation' 'NavigationView' 'Main navigation'
            $shellChildren = 40
            $shellNodes = for ($index = 0; $index -lt $shellChildren; $index++) {
                New-Node "Navigate$index" 'NavigationViewItem' "Navigation $index"
            }
            Link-Children $shell $shellNodes
            $page = New-Node 'VolumesToolbar' 'CommandBar' 'Volumes toolbar'
            $window = New-Node '' 'Window' 'PodWin'
            Link-Children $window @($shell, $page)
            $flyout = New-Node 'SessionFlyout' 'Popup' 'Session flyout'
            $desktop = New-Node '' 'Desktop' 'Desktop'
            Link-Children $desktop @($window, $flyout)
            function Get-UiRootElement { $desktop }
            function Get-UiFirstChildElement($Element) { $Element.FirstChild }
            function Get-UiNextSiblingElement($Element) { $Element.NextSibling }
            $observation = Get-WaitTimeoutElements $window
            $observation.ObservedElements
            """;
        var names = new[]
        {
            "Get-WaitTimeoutElements", "Get-WaitTimeoutElementPriority",
            "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails",
            "Test-UiElementUnavailable"
        };
        var run = await RunExtractedHarnessFunctionsAsync(names, setup);
        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var lines = run.Output
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Id=SessionFlyout;", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, line =>
            line.StartsWith("Id=VolumesToolbar;", StringComparison.Ordinal));
        Assert.True(
            Array.FindIndex(lines, line =>
                line.StartsWith("Id=VolumesToolbar;", StringComparison.Ordinal)) <
            Array.FindIndex(lines, line =>
                line.StartsWith("Id=ShellNavigation;", StringComparison.Ordinal)));

        var source = await File.ReadAllTextAsync(HarnessSource.ExpandedOutputPath());
        var mutation = source.Replace(
            "Sort-Object Priority, Sequence",
            "Sort-Object @{ Expression = { -$_.Priority } }, Sequence",
            StringComparison.Ordinal);
        Assert.NotEqual(source, mutation);
        var mutationPath = Path.Combine(
            Path.GetTempPath(), $"PodWin-timeout-mutation-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(mutationPath, mutation);
        try
        {
            var mutated = await RunExtractedHarnessFunctionsAsync(
                names, setup, harnessPath: mutationPath);
            Assert.True(mutated.ExitCode == 0, $"{mutated.Output}\n{mutated.Error}");
            var mutatedLines = mutated.Output
                .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
            Assert.False(
                mutatedLines[0].StartsWith("Id=SessionFlyout;", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(mutationPath);
        }
    }

    [Fact]
    public async Task WaitTimeoutObservationReportsTheNodeCapWithoutExceedingIt()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-WaitTimeoutElements", "Get-WaitTimeoutElementPriority",
                "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails",
                "Test-UiElementUnavailable"], """
            function New-Node([string] $Id) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = 73
                        NativeWindowHandle = [IntPtr]::Zero
                        AutomationId = $Id
                        ClassName = 'TextBlock'
                        ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Text' }
                        Name = $Id
                    }
                    FirstChild = $null
                    NextSibling = $null
                }
            }
            $process = [pscustomobject]@{ HasExited = $false; Id = 73 }
            $window = New-Node 'Window'
            $items = for ($index = 0; $index -lt 160; $index++) { New-Node "Item$index" }
            $window.FirstChild = $items[0]
            for ($index = 0; $index -lt $items.Count - 1; $index++) {
                $items[$index].NextSibling = $items[$index + 1]
            }
            $desktop = [pscustomobject]@{ FirstChild = $window; NextSibling = $null }
            function Get-UiRootElement { $desktop }
            function Get-UiFirstChildElement($Element) { $Element.FirstChild }
            function Get-UiNextSiblingElement($Element) { $Element.NextSibling }
            $observation = Get-WaitTimeoutElements $window
            [pscustomobject]@{
                Count = @($observation.ObservedElements).Count
                Truncated = $observation.Truncated
                Reason = $observation.TruncationReason
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(96, document.RootElement.GetProperty("Count").GetInt32());
        Assert.True(document.RootElement.GetProperty("Truncated").GetBoolean());
        Assert.Contains(
            "node limit",
            document.RootElement.GetProperty("Reason").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task WaitTimeoutObservationKeepsSiblingsWhenAnElementVanishes()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-WaitTimeoutElements", "Get-WaitTimeoutElementPriority",
                "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails",
                "Test-UiElementUnavailable"], """
            function New-Node([string] $Id) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = 73
                        NativeWindowHandle = [IntPtr]::Zero
                        AutomationId = $Id
                        ClassName = 'TextBlock'
                        ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Text' }
                        Name = $Id
                    }
                    FirstChild = $null
                    NextSibling = $null
                }
            }
            $process = [pscustomobject]@{ HasExited = $false; Id = 73 }
            $window = New-Node 'Window'
            $stale = New-Node 'Stale'
            $later = New-Node 'Later'
            $stale.NextSibling = $later
            $window.FirstChild = $stale
            $desktop = [pscustomobject]@{ FirstChild = $window; NextSibling = $null }
            function Get-UiRootElement { $desktop }
            function Get-UiFirstChildElement($Element) {
                if ($Element.PSObject.Properties['Current'] -and
                    $Element.Current.AutomationId -eq 'Stale') {
                    throw [System.Windows.Automation.ElementNotAvailableException]::new('stale node')
                }
                $Element.FirstChild
            }
            function Get-UiNextSiblingElement($Element) { $Element.NextSibling }
            $observation = Get-WaitTimeoutElements $window
            [pscustomobject]@{
                Elements = @($observation.ObservedElements)
                Truncated = $observation.Truncated
                Reason = $observation.TruncationReason
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var elements = document.RootElement.GetProperty("Elements")
            .EnumerateArray()
            .Select(element => element.GetString()!)
            .ToArray();
        Assert.Contains(elements, element =>
            element.StartsWith("Id=Stale;", StringComparison.Ordinal));
        Assert.Contains(elements, element =>
            element.StartsWith("Id=Later;", StringComparison.Ordinal));
        Assert.True(
            document.RootElement.GetProperty("Truncated").GetBoolean(),
            run.Output);
        Assert.Contains(
            "element unavailable",
            document.RootElement.GetProperty("Reason").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task WaitTimeoutObservationEnumeratesOwnedTopLevelChildrenOnce()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-WaitTimeoutElements", "Get-WaitTimeoutElementPriority",
                "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails",
                "Test-UiElementUnavailable"], """
            function New-Node([string] $Id, [int] $ProcessId = 73) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = $ProcessId
                        NativeWindowHandle = [IntPtr]::Zero
                        AutomationId = $Id
                        ClassName = 'Custom'
                        ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Custom' }
                        Name = $Id
                    }
                    FirstChild = $null
                    NextSibling = $null
                }
            }
            $process = [pscustomobject]@{ HasExited = $false; Id = 73 }
            $window = New-Node 'Window'
            $popup = New-Node 'SessionFlyout'
            $child = New-Node 'ConnectButton'
            $grandchild = New-Node 'ButtonText'
            $child.FirstChild = $grandchild
            $popup.FirstChild = $child
            $desktop = [pscustomobject]@{ FirstChild = $popup; NextSibling = $null }
            $popup.NextSibling = $window
            function Get-UiRootElement { $desktop }
            function Get-UiFirstChildElement($Element) { $Element.FirstChild }
            function Get-UiNextSiblingElement($Element) { $Element.NextSibling }
            (Get-WaitTimeoutElements $window).ObservedElements
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var lines = run.Output
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines, line =>
            line.StartsWith("Id=SessionFlyout;", StringComparison.Ordinal));
        Assert.Single(lines, line =>
            line.StartsWith("Id=ConnectButton;", StringComparison.Ordinal));
        Assert.Single(lines, line =>
            line.StartsWith("Id=ButtonText;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WaitTimeoutObservationExcludesNonPodWinOwnedElements()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-WaitTimeoutElements", "Get-WaitTimeoutElementPriority",
                "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails",
                "Test-UiElementUnavailable"], """
            function New-Node([string] $Id, [int] $ProcessId, [string] $Name) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = $ProcessId
                        NativeWindowHandle = [IntPtr]::Zero
                        AutomationId = $Id
                        ClassName = 'Custom'
                        ControlType = [pscustomobject]@{ ProgrammaticName = 'ControlType.Custom' }
                        Name = $Name
                    }
                    FirstChild = $null
                    NextSibling = $null
                }
            }
            $process = [pscustomobject]@{ HasExited = $false; Id = 73 }
            $window = New-Node 'Window' 73 'PodWin'
            $popup = New-Node 'Popup' 73 'PodWin popup'
            $other = New-Node 'OtherWindow' 999 'Other recognizable title'
            $popup.FirstChild = $other
            $desktop = [pscustomobject]@{ FirstChild = $window; NextSibling = $null }
            $window.NextSibling = $popup
            function Get-UiRootElement { $desktop }
            function Get-UiFirstChildElement($Element) { $Element.FirstChild }
            function Get-UiNextSiblingElement($Element) { $Element.NextSibling }
            function Get-Process {
                param($Id, $ErrorAction)
                [pscustomobject]@{
                    ProcessName = 'OtherProcess'
                    MainWindowTitle = 'Other recognizable title'
                }
            }
            (Get-WaitTimeoutElements $window).ObservedElements
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.DoesNotContain("Other recognizable title", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("OtherWindow", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WaitTimeoutObservationFailureDoesNotReplaceTheTimeout()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-observation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "observation-failure.json");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Wait-ForUi", "Write-LocalFailureRecord"], $$"""
                $phase = 'synthetic observation failure'
                $resolvedScenario = 'Startup'
                $TimeoutSeconds = 0
                $process = $null
                $window = [pscustomobject]@{}
                $FailureRecordPath = '{{recordPath}}'
                function Get-WaitTimeoutElements($Root) {
                    throw [System.InvalidOperationException]::new('synthetic walker failure')
                }
                try { Wait-ForUi { $false } 'synthetic wait' }
                catch {
                    if ($_.Exception.Message -cne 'Native UI assertion timed out.') {
                        throw "Wrong failure: $($_.Exception.Message)"
                    }
                    $failure = $_
                }
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Contains(
                "Timed out waiting for synthetic wait during synthetic observation failure.",
                run.Error,
                StringComparison.Ordinal);
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(recordPath));
            var wait = document.RootElement.GetProperty("LastWaitTimeout");
            Assert.Equal("synthetic wait", wait.GetProperty("Description").GetString());
            Assert.Empty(wait.GetProperty("ObservedElements").EnumerateArray());
            Assert.True(wait.GetProperty("ObservedElementsTruncated").GetBoolean());
            Assert.Equal(
                "observation unavailable",
                wait.GetProperty("ObservedElementsTruncationReason").GetString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordIncludesRedactedFailureTimeForegroundState()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-foreground-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "foreground.json");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Get-FailureForegroundDetails", "Write-LocalFailureRecord"], $$"""
                foreach ($name in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP', 'USERNAME', 'COMPUTERNAME',
                    'USERDOMAIN', 'USERDNSDOMAIN', 'LOGONSERVER') {
                    [Environment]::SetEnvironmentVariable($name, $null)
                }
                $env:COMPUTERNAME = 'PODBOX9'
                $phase = 'synthetic foreground'
                $resolvedScenario = 'Startup'
                $process = [pscustomobject]@{
                    HasExited = $false
                    MainWindowHandle = [IntPtr] 100
                    Id = 73
                }
                $window = [pscustomobject]@{}
                function Get-UiForegroundWindowHandle { [IntPtr] 200 }
                function Get-UiWindowClassName($Handle) { 'PODBOX9' }
                function Get-UiWindowProcessId($Handle) { 900 }
                function Get-Process { param($Id, $ErrorAction) [pscustomobject]@{ ProcessName = 'pwsh' } }
                function Get-WaitTimeoutElements($Root) {
                    [pscustomobject]@{
                        PopupPresent = $false
                        SessionFlyoutPresent = $true
                    }
                }
                $FailureRecordPath = '{{recordPath}}'
                try { throw 'synthetic foreground failure' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            var raw = await File.ReadAllTextAsync(recordPath);
            using var document = JsonDocument.Parse(raw);
            var foreground = document.RootElement.GetProperty("Foreground");
            Assert.Equal("<COMPUTERNAME>", foreground.GetProperty("WindowClass").GetString());
            Assert.Equal("pwsh", foreground.GetProperty("ProcessName").GetString());
            Assert.False(foreground.GetProperty("IsPodWinMainWindow").GetBoolean());
            Assert.False(foreground.GetProperty("PopupPresent").GetBoolean());
            Assert.True(foreground.GetProperty("SessionFlyoutPresent").GetBoolean());
            Assert.False(foreground.TryGetProperty("Title", out _));
            Assert.DoesNotContain("PODBOX9", raw, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ConsentUiWaitsRestoreForegroundBeforeEvaluatingUi()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Restore-PodWinForegroundForUiCheck", "Wait-ForUiOptional", "Assert-ConsentFocusedId"], """
            $script:events = [Collections.Generic.List[string]]::new()
            function Assert-Running { $script:events.Add('running') }
            function Assert-ForegroundWindow { $script:events.Add('foreground') }
            $genericResult = Wait-ForUiOptional {
                $script:events.Add('generic-condition')
                $true
            } 100
            $genericEvents = @($script:events)
            $script:events.Clear()
            function Assert-FocusedId([string] $Id, [string] $Description, [switch] $Prefix) {
                $script:events.Add("consent-condition:$Id")
            }
            Assert-ConsentFocusedId 'CloseButton' 'synthetic consent focus'
            [pscustomobject]@{
                GenericResult = [bool] $genericResult
                GenericEvents = $genericEvents
                ConsentEvents = @($script:events)
            } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("GenericResult").GetBoolean());
        Assert.Equal(
            ["running", "generic-condition"],
            document.RootElement.GetProperty("GenericEvents").EnumerateArray()
                .Select(item => item.GetString()));
        Assert.Equal(
            ["foreground", "consent-condition:CloseButton"],
            document.RootElement.GetProperty("ConsentEvents").EnumerateArray()
                .Select(item => item.GetString()));
        Assert.Contains("ForegroundRestore; Description=", run.Error, StringComparison.Ordinal);
        Assert.Contains("Restored=True", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsentForegroundRestoreLogsFailureWithoutThrowing()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Restore-PodWinForegroundForUiCheck"], """
            function Assert-ForegroundWindow { throw 'synthetic foreground decline' }
            Restore-PodWinForegroundForUiCheck 'synthetic consent focus'
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.Equal("False", run.Output.Trim());
        Assert.Contains(
            "ForegroundRestore; Description=synthetic consent focus; Restored=False",
            run.Error,
            StringComparison.Ordinal);
        Assert.Contains("synthetic foreground decline", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsentHarnessAstPinsForegroundRestoreBeforeBothUiWaitPredicates()
    {
        foreach (var host in new[] {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "pwsh.exe"
        })
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Restore-PodWinForegroundForUiCheck"], """
                $genericNames = @('Wait-ForUi', 'Wait-ForUiOptional')
                foreach ($name in $genericNames) {
                    $functionAst = $ast.Find(
                        { param($node)
                            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                            $node.Name -ceq $name }, $true)
                    if (-not $functionAst) { throw "Missing function $name." }
                    $restoreCalls = @($functionAst.FindAll(
                        { param($node)
                            $node -is [System.Management.Automation.Language.CommandAst] -and
                            $node.GetCommandName() -ceq 'Restore-PodWinForegroundForUiCheck' }, $true))
                    if ($restoreCalls.Count -ne 0) {
                        throw "$name has $($restoreCalls.Count) foreground restore calls."
                    }
                }
                $secondInstance = $ast.Find(
                    { param($node)
                        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq 'Assert-SecondInstance' }, $true)
                if (-not $secondInstance) { throw 'Missing Assert-SecondInstance.' }
                $secondInstanceRestores = @($secondInstance.FindAll(
                    { param($node)
                        $node -is [System.Management.Automation.Language.CommandAst] -and
                        $node.GetCommandName() -ceq 'Restore-PodWinForegroundForUiCheck' }, $true))
                if ($secondInstanceRestores.Count -ne 0) {
                    throw "Assert-SecondInstance has $($secondInstanceRestores.Count) foreground restore calls."
                }
                $consent = $ast.Find(
                    { param($node)
                        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq 'Assert-ConsentFocusedId' }, $true)
                if (-not $consent) { throw 'Missing Assert-ConsentFocusedId.' }
                $statements = @($consent.Body.EndBlock.Statements)
                $restoreCalls = @($consent.FindAll(
                    { param($node)
                        $node -is [System.Management.Automation.Language.CommandAst] -and
                        $node.GetCommandName() -ceq 'Restore-PodWinForegroundForUiCheck' }, $true))
                if ($restoreCalls.Count -ne 1 -or
                    $statements.Count -lt 2 -or
                    -not $statements[0].Extent.Text.Contains(
                        'Restore-PodWinForegroundForUiCheck')) {
                    throw 'Consent focus does not restore foreground before evaluating focus.'
                }
                $consentCallerNames = @(
                    'Assert-AgentSandboxesJourney',
                    'Assert-AgentOperationDialog',
                    'Assert-ConsentPreviewJourney',
                    'Assert-StoreConsentPreviewJourney',
                    'Assert-OwnedSessionJourney',
                    'Assert-ImagePullJourney')
                foreach ($name in $consentCallerNames) {
                    $caller = $ast.Find(
                        { param($node)
                            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                            $node.Name -ceq $name }, $true)
                    if (-not $caller) { throw "Missing consent caller $name." }
                    $consentCalls = @($caller.FindAll(
                        { param($node)
                            $node -is [System.Management.Automation.Language.CommandAst] -and
                            $node.GetCommandName() -ceq 'Assert-ConsentFocusedId' }, $true))
                    if ($consentCalls.Count -lt 1) {
                        throw "$name has no scoped consent focus restore."
                    }
                }
                'ok'
                """,
                hostExecutable: host);

            Assert.True(run.ExitCode == 0, $"{host}: {run.Output}\n{run.Error}");
            Assert.Equal("ok", run.Output.Trim());
        }
    }

    [Fact]
    public async Task CloseFocusFailureRecordLogsButtonAndFocusedElementDiagnostics()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-305-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "focus.json");
        try
        {
            const string username = "PodWinFocusUser";
            const string computerName = "PodWinFocusHost";
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Get-FailureForegroundDetails", "Write-LocalFailureRecord"], $$"""
                [Environment]::SetEnvironmentVariable('USERNAME', '{{username}}')
                [Environment]::SetEnvironmentVariable('COMPUTERNAME', '{{computerName}}')
                foreach ($name in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP',
                    'USERDOMAIN', 'USERDNSDOMAIN', 'LOGONSERVER') {
                    [Environment]::SetEnvironmentVariable($name, $null)
                }
                function Test-PodWinOwnedElement($Element) { $true }
                function Get-UiForegroundWindowHandle { [IntPtr] 100 }
                function Get-UiWindowClassName($Handle) { 'Synthetic' }
                function Get-UiWindowProcessId($Handle) { 0 }
                function By-Id([string] $Id) {
                    if ($Id -ceq 'CloseButton') {
                        [pscustomobject]@{
                            Current = [pscustomobject]@{
                                BoundingRectangle = '10,20,30,40; User={{username}}; Host={{computerName}}'
                                IsEnabled = $true
                                HasKeyboardFocus = $false
                            }
                        }
                    }
                }
                function Format-FocusedElementFailureDetails($Element) {
                    'AutomationId=PrimaryButton; Name=Confirm {{username}} at {{computerName}}; ControlType=Button'
                }
                $phase = 'synthetic consent focus'
                $resolvedScenario = 'Startup'
                $process = [pscustomobject]@{
                    HasExited = $false
                    MainWindowHandle = [IntPtr] 100
                    Id = 73
                }
                $window = [pscustomobject]@{}
                $FailureRecordPath = '{{recordPath}}'
                try { throw 'The focused UIA element did not match CloseButton.' }
                catch { Write-LocalFailureRecord $_ }
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(recordPath));
            var foreground = document.RootElement.GetProperty("Foreground");
            Assert.True(foreground.GetProperty("CloseButtonPresent").GetBoolean());
            Assert.True(foreground.GetProperty("CloseButtonIsEnabled").GetBoolean());
            Assert.False(foreground.GetProperty("CloseButtonHasKeyboardFocus").GetBoolean());
            Assert.Equal(
                "AutomationId=PrimaryButton; Name=Confirm <USERNAME> at <COMPUTERNAME>; ControlType=Button",
                foreground.GetProperty("FocusedElement").GetString());
            Assert.Equal(
                "10,20,30,40; User=<USERNAME>; Host=<COMPUTERNAME>",
                foreground.GetProperty("CloseButtonBounds").GetString());
            Assert.Contains(
                "CloseFocusFailure; CloseButtonPresent=True; " +
                "CloseButtonBounds=10,20,30,40; User=<USERNAME>; Host=<COMPUTERNAME>; " +
                "CloseButtonIsEnabled=True; CloseButtonHasKeyboardFocus=False; " +
                "FocusedElement=AutomationId=PrimaryButton; Name=Confirm <USERNAME> at <COMPUTERNAME>; ControlType=Button",
                run.Error,
                StringComparison.Ordinal);
            var raw = await File.ReadAllTextAsync(recordPath);
            Assert.DoesNotContain(username, raw, StringComparison.Ordinal);
            Assert.DoesNotContain(computerName, raw, StringComparison.Ordinal);
            Assert.DoesNotContain(username, run.Error, StringComparison.Ordinal);
            Assert.DoesNotContain(computerName, run.Error, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordHasNoTitlePropertyAtAnyDepth()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $process = $null
            $failure = New-SyntheticFailure 'synthetic title check'
            """);

        using var document = JsonDocument.Parse(raw);
        static void AssertNoTitleProperty(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    Assert.DoesNotContain("title", property.Name, StringComparison.OrdinalIgnoreCase);
                    AssertNoTitleProperty(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in element.EnumerateArray())
                    AssertNoTitleProperty(child);
            }
        }

        AssertNoTitleProperty(document.RootElement);
    }

    [Fact]
    public async Task ForegroundPresenceFailureKeepsAlreadyComputedIdentity()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-foreground-partial-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "foreground-partial.json");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Get-FailureForegroundDetails", "Write-LocalFailureRecord"], $$"""
                foreach ($name in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP', 'USERNAME', 'COMPUTERNAME',
                    'USERDOMAIN', 'USERDNSDOMAIN', 'LOGONSERVER') {
                    [Environment]::SetEnvironmentVariable($name, $null)
                }
                $phase = 'synthetic foreground partial'
                $resolvedScenario = 'Startup'
                $process = [pscustomobject]@{
                    HasExited = $false
                    MainWindowHandle = [IntPtr] 100
                    Id = 73
                }
                $window = [pscustomobject]@{}
                function Get-UiForegroundWindowHandle { [IntPtr] 200 }
                function Get-UiWindowClassName($Handle) { 'SyntheticForegroundClass' }
                function Get-UiWindowProcessId($Handle) { 900 }
                function Get-Process { param($Id, $ErrorAction) [pscustomobject]@{ ProcessName = 'pwsh' } }
                function Get-WaitTimeoutElements($Root) {
                    throw [System.InvalidOperationException]::new('synthetic presence failure')
                }
                $FailureRecordPath = '{{recordPath}}'
                try { throw 'synthetic foreground partial failure' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(recordPath));
            var foreground = document.RootElement.GetProperty("Foreground");
            Assert.Equal(
                "SyntheticForegroundClass",
                foreground.GetProperty("WindowClass").GetString());
            Assert.Equal("pwsh", foreground.GetProperty("ProcessName").GetString());
            Assert.False(foreground.GetProperty("IsPodWinMainWindow").GetBoolean());
            Assert.Equal(JsonValueKind.Null, foreground.GetProperty("PopupPresent").ValueKind);
            Assert.Equal(JsonValueKind.Null, foreground.GetProperty("SessionFlyoutPresent").ValueKind);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordCapturesCompletedPayloadStderrWithRedaction()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:COMPUTERNAME = 'PODBOX9'
            $completion = [System.Threading.Tasks.TaskCompletionSource[string]]::new()
            $completion.SetResult('payload exception from PODBOX9')
            $stderr = $completion.Task
            $process = [pscustomobject]@{ HasExited = $true; ExitCode = 23 }
            $failure = New-SyntheticFailure 'payload exited'
            """);

        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        Assert.Equal(23, root.GetProperty("PayloadExitCode").GetInt32());
        Assert.Equal(
            "payload exception from <COMPUTERNAME>",
            root.GetProperty("PayloadStandardError").GetString());
        Assert.DoesNotContain("PODBOX9", raw, StringComparison.Ordinal);
    }

    private static string FirstRecordedMessage(string raw)
    {
        using var document = JsonDocument.Parse(raw);
        return document.RootElement.GetProperty("Exceptions")[0].GetProperty("Message").GetString()!;
    }

    [Fact]
    public async Task LocalFailureRecordCollapsesOtherUsersCaseInsensitivelyWithAnySeparator()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $failure = New-SyntheticFailure ('c:\users\bob\x; D:\USERS\carol\y; E:/Users/dave/z; ' +
                'F:\\Users\\erin\\w; G:\Users\frank')
            """);

        Assert.Equal(
            @"<USERS>\<redacted>\x; <USERS>\<redacted>\y; <USERS>\<redacted>\z; <USERS>\<redacted>\w; <USERS>\<redacted>",
            FirstRecordedMessage(raw));
        foreach (var leak in new[] { "bob", "carol", "dave", "erin", "frank" })
            Assert.DoesNotContain(leak, raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LocalFailureRecordRedactsDoubledAndForwardSlashProfilePathsInTheSerializedText()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\Alice.Smith'
            $env:USERNAME = 'asmith'
            $failure = New-SyntheticFailure ('C:\\Users\\Alice.Smith\\x; C:/Users/Alice.Smith/y; ' +
                'C:\Users\Alice.Smith\z; asmith@host')
            """);

        Assert.Equal(
            @"<USERPROFILE>\\x; <USERPROFILE>/y; <USERPROFILE>\z; <USERNAME>@host", FirstRecordedMessage(raw));
        foreach (var leak in new[] { "alice", "smith", @":\\Users", @":\\\\Users" })
            Assert.DoesNotContain(leak, raw, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(raw);
        Assert.False(document.RootElement.GetProperty("Truncated").GetBoolean());
    }

    [Fact]
    public async Task LocalFailureRecordLeavesTextAloneForBlankShortAndUnsetVariables()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERNAME = 'a'
            $env:COMPUTERNAME = 'ab'
            $env:USERDOMAIN = '   '
            $env:USERDNSDOMAIN = ''
            $env:LOGONSERVER = '\\'
            $env:TEMP = ''
            $failure = New-SyntheticFailure 'a banana ab  0 ;   ; and   spaces'
            """);

        Assert.Equal("a banana ab  0 ;   ; and   spaces", FirstRecordedMessage(raw));
    }

    [Theory]
    [InlineData("USERPROFILE", @"Q:\Home\Zed", @"Q:\Home\Zed")]
    [InlineData("LOCALAPPDATA", @"Q:\Home\Zed\AppData\Local", @"Q:\Home\Zed\AppData\Local")]
    [InlineData("APPDATA", @"Q:\Home\Zed\Roaming", @"Q:\Home\Zed\Roaming")]
    [InlineData("TEMP", @"Q:\Scratch\Tmp", @"Q:\Scratch\Tmp")]
    [InlineData("USERNAME", "zeddy", "zeddy")]
    [InlineData("COMPUTERNAME", "PODBOX9", "PODBOX9")]
    [InlineData("USERDOMAIN", "FAKEDOM", "FAKEDOM")]
    [InlineData("USERDNSDOMAIN", "corp.example.net", "corp.example.net")]
    [InlineData("LOGONSERVER", @"\\DC01SRV", "DC01SRV")]
    public async Task LocalFailureRecordAnchorsEveryVariableAtBoundaries(string name, string value, string plain)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $env:{{name}} = '{{value}}'
            $failure = New-SyntheticFailure 'see {{plain}}\k end; {{plain}}x; pre{{plain}}; {{plain}}'
            """);

        // A profile-style value's longer sibling is redacted through the next path start, so the "pre" text is consumed with it.
        var expected = name == "USERPROFILE"
            ? $@"see <{name}>\k end; <PROFILE_ROOT>\<redacted>{plain}; <{name}>"
            : $@"see <{name}>\k end; {plain}x; pre{plain}; <{name}>";
        Assert.Equal(expected, FirstRecordedMessage(raw));
    }

    [Fact]
    public async Task LocalFailureRecordPartialProfilePathDoesNotTurnAnotherUsersFolderIntoAToken()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\Al'
            $failure = New-SyntheticFailure 'C:\Users\Alice\y; C:\Users\Al\z'
            """);

        Assert.Equal(@"<USERS>\<redacted>\y; <USERPROFILE>\z", FirstRecordedMessage(raw));
        Assert.DoesNotContain("ice", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LocalFailureRecordPlaceholdersKeepShortValuesOutOfEarlierTokens()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\Zed'
            $env:USERNAME = 'UserProfile'
            $env:COMPUTERNAME = 'LocalAppData'
            $failure = New-SyntheticFailure 'C:\Users\Zed\x UserProfile LocalAppData'
            """);

        Assert.Equal(@"<USERPROFILE>\x <USERNAME> <COMPUTERNAME>", FirstRecordedMessage(raw));
    }

    [Fact]
    public async Task LocalFailureRecordTruncatesMessagesAndStackTracesAndFlagsIt()
    {
        const string setup = """
            Add-Type -TypeDefinition 'public sealed class LongStackException : System.Exception { public LongStackException(string m) : base(m) {} public override string StackTrace { get { return new string((char)115, 100000); } } }'
            function Get-DeepFailure([int] $Depth, [int] $Length) {
                if ($Depth -eq 0) { throw (New-Object LongStackException ('m' * $Length)) }
                Get-DeepFailure ($Depth - 1) $Length
            }
            """;
        var big = await RunFailureRecordWriterAsync(setup + """

            try { Get-DeepFailure 800 8000000 } catch { $failure = $_ }
            """);
        Assert.True(big.Length < 100_000, $"The record was {big.Length} characters.");
        using (var document = JsonDocument.Parse(big))
        {
            var root = document.RootElement;
            Assert.Equal(8192, root.GetProperty("Exceptions")[0].GetProperty("Message").GetString()!.Length);
            Assert.Equal(8192, root.GetProperty("ScriptStackTrace").GetString()!.Length);
            Assert.Equal(8192, root.GetProperty("ExceptionStackTrace").GetString()!.Length);
            Assert.True(root.GetProperty("Truncated").GetBoolean());
        }

        var exact = await RunFailureRecordWriterAsync("""
            $failure = New-SyntheticFailure ('m' * 8192)
            """);
        using var exactDocument = JsonDocument.Parse(exact);
        Assert.Equal(
            8192, exactDocument.RootElement.GetProperty("Exceptions")[0].GetProperty("Message").GetString()!.Length);
        Assert.False(exactDocument.RootElement.GetProperty("Truncated").GetBoolean());

        var over = await RunFailureRecordWriterAsync("""
            $failure = New-SyntheticFailure ('m' * 8193)
            """);
        using var overDocument = JsonDocument.Parse(over);
        Assert.Equal(
            8192, overDocument.RootElement.GetProperty("Exceptions")[0].GetProperty("Message").GetString()!.Length);
        Assert.True(overDocument.RootElement.GetProperty("Truncated").GetBoolean());
    }

    [Fact]
    public async Task LocalFailureRecordPrintsTheBuiltDefaultLeafButRedactsASuppliedLeaf()
    {
        var root = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var defaultRun = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                $env:LOCALAPPDATA = '{{root}}'
                $env:USERNAME = 'Temp'
                $phase = 'synthetic phase'
                $resolvedScenario = 'Temp-Run'
                $process = $null
                $FailureRecordPath = $null
                try { throw 'synthetic' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);
            Assert.True(defaultRun.ExitCode == 0, $"{defaultRun.Output}\n{defaultRun.Error}");
            var file = Assert.Single(Directory.GetFiles(root, "*.json", SearchOption.AllDirectories));
            Assert.Matches(@"^\d{8}T\d{9}Z-Temp-Run\.json$", Path.GetFileName(file));
            Assert.StartsWith(
                $"FailureRecord={Path.GetFileName(file)}; Sha256=", defaultRun.Error.Trim(), StringComparison.Ordinal);

            var suppliedRun = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                $env:USERNAME = 'alice'
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                $process = $null
                $FailureRecordPath = '{{Path.Combine(root, "alice-record.json")}}'
                try { throw 'synthetic' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);
            Assert.True(suppliedRun.ExitCode == 0, $"{suppliedRun.Output}\n{suppliedRun.Error}");
            Assert.StartsWith(
                "FailureRecord=<USERNAME>-record.json; Sha256=", suppliedRun.Error.Trim(), StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(root, "alice-record.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("HKCU:\\Software\\PodWinSyntheticS1b.json")]
    [InlineData("{dir}\\sub\\")]
    [InlineData("{dir}\\existing")]
    [InlineData("{dir}\\newC\\rec.json:ads")]
    [InlineData("{dir}\\{pad248}\\x.json")]
    public async Task LocalFailureRecordRejectsUnsafeFailureRecordPathsBeforeCreatingDirectories(string template)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(directory, "existing"));
        try
        {
            var path = template.Replace("{dir}", directory)
                .Replace("{pad248}", new string('a', 248 - directory.Length - 8));
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                Set-Location -LiteralPath '{{directory}}'
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                $process = $null
                $FailureRecordPath = '{{path}}'
                try { throw 'synthetic' } catch { $failure = $_ }
                try { Write-LocalFailureRecord $failure; 'NO-THROW' }
                catch { 'THREW: ' + $_.Exception.Message }
                Get-ChildItem -LiteralPath '{{directory}}' -Force -Recurse | ForEach-Object { 'ENTRY: ' + $_.Name }
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal(
                ["THREW: FailureRecordPath must name a new file on the FileSystem provider.", "ENTRY: existing"],
                run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            Assert.DoesNotContain("FailureRecord=", run.Error, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LocalFailureRecordReportsPayloadExitCodeOnlyForAnExitedProcess()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                try { throw 'synthetic' } catch { $failure = $_ }
                for ($case = 0; $case -lt 5; $case++) {
                    if ($case -eq 0) { $process = $null }
                    elseif ($case -eq 1) { $process = [pscustomobject]@{ HasExited = $true; ExitCode = 7 } }
                    elseif ($case -eq 2) { $process = [pscustomobject]@{ HasExited = $false; ExitCode = 9 } }
                    elseif ($case -eq 3) {
                        $process = New-Object psobject
                        $process | Add-Member -MemberType ScriptProperty -Name HasExited -Value { throw 'gone' }
                    }
                    else { $process = [pscustomobject]@{ HasExited = $true; ExitCode = 0 } }
                    $FailureRecordPath = Join-Path '{{directory}}' "case$case.json"
                    Write-LocalFailureRecord $failure
                    "CASE$case=" + (ConvertFrom-Json ([IO.File]::ReadAllText($FailureRecordPath))).PayloadExitCode
                }
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal(
                ["CASE0=", "CASE1=7", "CASE2=", "CASE3=", "CASE4=0"],
                run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertNoStandaloneWord(string word, string text) =>
        Assert.DoesNotMatch($@"(?i)(?<![\p{{L}}\p{{N}}_]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}_])", text);

    [Theory]
    [InlineData("swige", @"C:\x\swigerb-laughing-potato\y", true)]
    [InlineData("swige", @"C:\x\Swige-marker\y", false)]
    [InlineData("swige", "a SWIGE.", false)]
    [InlineData("swige", "swige", false)]
    public void StandaloneWordAssertionRejectsOnlyTheWholeWord(string word, string text, bool passes)
    {
        var failure = Record.Exception(() => AssertNoStandaloneWord(word, text));
        Assert.Equal(passes, failure is null);
    }

    [Theory]
    [InlineData(@"C:\Users\alice.CORP\x", @"<USERPROFILE>\x")]
    [InlineData(@"C:\Users\alice-admin\x", @"<USERPROFILE>\x")]
    [InlineData(@"C:\Users\alice smith\x", @"<USERPROFILE>\x")]
    [InlineData("C:/Users/alice.CORP/x", @"<USERPROFILE>/x")]
    [InlineData(@"C:\Users\alice.CORP", @"<USERPROFILE>")]
    [InlineData(@"C:\Users\alice\x", @"<USERPROFILE>\x")]
    [InlineData(@"C:\Users\alice", "<USERPROFILE>")]
    [InlineData(@"'C:\Users\alice' missing", @"'<USERPROFILE>")]
    [InlineData(@"C:\Users\alice failed", @"<USERPROFILE>")]
    [InlineData(@"C:\Users\alice;Smith C:\Users\alice Smith\x", @"<USERPROFILE> <USERPROFILE>\x")]
    [InlineData(@"(C:\Users\alice\k), then C:\Users\alice\k; C:\Users\alice\k,", @"(<USERPROFILE>\k), then <USERPROFILE>\k; <USERPROFILE>\k,")]
    public async Task LocalFailureRecordRedactsOtherProfileFoldersSharingThePrefix(string message, string expected)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $env:USERPROFILE = 'C:\Users\alice'
            $failure = New-SyntheticFailure '{{message.Replace("'", "''")}}'
            """);

        Assert.Equal(expected, FirstRecordedMessage(raw));
    }

    [Fact]
    public async Task LocalFailureRecordUsersAsUserNameDoesNotDefeatTheCollapse()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\Zed'
            $env:USERNAME = 'Users'
            $failure = New-SyntheticFailure 'C:\Users\Zed\x; C:\Users\bob\y; Users'
            """);

        Assert.Equal(@"<USERPROFILE>\x; <USERS>\<redacted>\y; <USERNAME>", FirstRecordedMessage(raw));
        Assert.DoesNotContain("bob", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"\\podbox9\c$\Users\moe\x; ok", @"<USERS>\<redacted>\x; ok")]
    [InlineData("//host/C$/Users/moe/x; ok", @"<USERS>\<redacted>\x; ok")]
    [InlineData(@"\\host\d$\Users\moe", @"<USERS>\<redacted>")]
    [InlineData(@"\\?\C:\Users\moe\x", @"\\?\<USERS>\<redacted>\x")]
    [InlineData(@"\\podbox9\share\f", @"\\<COMPUTERNAME>\share\f")]
    public async Task LocalFailureRecordCollapsesUncAdminSharePaths(string message, string expected)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $env:COMPUTERNAME = 'PODBOX9'
            $failure = New-SyntheticFailure '{{message}}'
            """);

        Assert.Equal(expected, FirstRecordedMessage(raw));
    }

    [Fact]
    public async Task LocalFailureRecordCollapsesAForwardSlashOtherUserAtTheEndOfTheText()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $failure = New-SyntheticFailure 'x; G:/Users/frank'
            """);

        Assert.Equal(@"x; <USERS>\<redacted>", FirstRecordedMessage(raw));
    }

    [Theory]
    [InlineData("$env:USERNAME = 'zeddy'", "zeddy", "<U")]
    [InlineData(@"$env:USERPROFILE = 'Q:\Home\Zed'", @"Q:\Home\Zed", "<U")]
    [InlineData("$env:COMPUTERNAME = 'PODBOX9'", "podbox9", "<C")]
    [InlineData("", @"C:\Users\bob\x", "<U")]
    public async Task LocalFailureRecordRedactsBeforeCuttingAValueStartingAtIndex8190(
        string setup, string value, string tokenPrefix)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            {{setup}}
            $failure = New-SyntheticFailure (('m' * 8189) + ' {{value}} tail')
            """);

        var message = FirstRecordedMessage(raw);
        Assert.Equal(new string('m', 8189) + " " + tokenPrefix, message);
        using var document = JsonDocument.Parse(raw);
        Assert.True(document.RootElement.GetProperty("Truncated").GetBoolean());
    }

    [Theory]
    [InlineData(8191, 8191, true)]
    [InlineData(8190, 8192, false)]
    public async Task LocalFailureRecordNeverSplitsASurrogatePairAtTheCut(int prefix, int expectedLength, bool truncated)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $failure = New-SyntheticFailure (('m' * {{prefix}}) + [char]::ConvertFromUtf32(0x1F600))
            """);

        var message = FirstRecordedMessage(raw);
        Assert.Equal(expectedLength, message.Length);
        Assert.Equal(prefix, message.Count(character => character == 'm'));
        Assert.All(message.Where(char.IsSurrogate).Chunk(2), pair => Assert.True(pair is [var high, var low] &&
            char.IsHighSurrogate(high) && char.IsLowSurrogate(low)));
        using var document = JsonDocument.Parse(raw);
        Assert.Equal(truncated, document.RootElement.GetProperty("Truncated").GetBoolean());
    }

    [Fact]
    public async Task LocalFailureRecordFlagsTruncationWhenOnlyTheScriptStackTraceIsCut()
    {
        var raw = await RunFailureRecordWriterAsync("""
            function Get-DeepScriptFailure([int] $Depth) {
                if ($Depth -eq 0) { throw [System.InvalidOperationException]::new('short') }
                Get-DeepScriptFailure ($Depth - 1)
            }
            try { Get-DeepScriptFailure 800 } catch { $failure = $_ }
            """);

        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        Assert.Equal("short", root.GetProperty("Exceptions")[0].GetProperty("Message").GetString());
        Assert.Equal(8192, root.GetProperty("ScriptStackTrace").GetString()!.Length);
        Assert.True((root.GetProperty("ExceptionStackTrace").GetString() ?? "").Length < 8192);
        Assert.True(root.GetProperty("Truncated").GetBoolean());
    }

    [Fact]
    public async Task LocalFailureRecordFlagsTruncationWhenOnlyTheExceptionStackTraceIsCut()
    {
        var raw = await RunFailureRecordWriterAsync("""
            Add-Type -TypeDefinition 'public sealed class LongStackException : System.Exception { public LongStackException(string m) : base(m) {} public override string StackTrace { get { return new string((char)115, 100000); } } }'
            try { throw (New-Object LongStackException 'short') } catch { $failure = $_ }
            """);

        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        Assert.Equal("short", root.GetProperty("Exceptions")[0].GetProperty("Message").GetString());
        Assert.True(root.GetProperty("ScriptStackTrace").GetString()!.Length < 8192);
        Assert.Equal(8192, root.GetProperty("ExceptionStackTrace").GetString()!.Length);
        Assert.True(root.GetProperty("Truncated").GetBoolean());
    }

    [Fact]
    public async Task LocalFailureRecordAcceptsAPathOneCharacterBelowTheDirectoryLimit()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, new string('a', 247 - directory.Length - 8), "x.json");
        try
        {
            Assert.Equal(247, recordPath.Length);
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], $$"""
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                $process = $null
                $FailureRecordPath = '{{recordPath}}'
                try { throw 'synthetic' } catch { $failure = $_ }
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.True(File.Exists(recordPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectedFailureRecordPathThroughTheRealHarnessPrintsOnlyTheConstantLine()
    {
        var run = await RunFailingHarnessAsync(
            PlantedMissingExecutable(out _), @"HKCU:\Software\PodWinTestNever.json");

        Assert.Equal(1, run.ExitCode);
        var errorLines = run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToArray();
        Assert.Equal(3, errorLines.Length);
        Assert.Equal("Local failure record unavailable.", errorLines[2]);
        Assert.DoesNotContain("FailureRecord=", run.Output + run.Error, StringComparison.Ordinal);
        Assert.Contains("exception details were withheld", errorLines[0], StringComparison.Ordinal);
    }
}
