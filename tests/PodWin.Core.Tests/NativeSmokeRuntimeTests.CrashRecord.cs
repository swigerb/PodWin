using System.Text.Json;

namespace PodWin.Core.Tests;

// A crash of the NativeSmoke build leaves a record, and the crash dialog keeps the process alive, so the harness reads the record
// in every wait and fails at once with what crashed it. These tests run the real harness functions against fakes: the record
// is written here, and the VM run shows the app.
public sealed partial class NativeSmokeRuntimeTests
{
    private const string syntheticCrashRecord =
        "NativeSmokeCrash; Event=UiCrash; Type=System.Runtime.InteropServices.COMException; HResult=0x802B0014; " +
        "Message=Layout cycle detected.; Stack=at A | at B | at C | at D | at E | at F";

    private static readonly string[] crashRecordFunctions =
        ["Get-PodWinCrashRecord", "Get-PodWinCrashRecordPath", "Get-PodWinCrashSummary"];

    [Fact]
    public async Task EveryWaitFailsAtOnceWithTheRecordOfACrashAndNotWithALaterSymptom()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "crash.txt");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Assert-Running", .. crashRecordFunctions],
                $$"""
                $phase = 'synthetic phase'
                $process = [pscustomobject]@{ HasExited = $false; ExitCode = 0 }
                $process | Add-Member -MemberType ScriptMethod -Name Refresh -Value { }
                function Try-Assert { try { Assert-Running; 'ran' } catch { $_.Exception.Message } }
                $path = '{{recordPath}}'

                # A run that named no file has nothing to read.
                $unnamed = Try-Assert
                $script:PodWinCrashRecordPath = $path
                # The file is named and does not exist yet: the app did not crash.
                $noFile = Try-Assert
                # A file that is not complete is not a record.
                [IO.File]::WriteAllText($path, 'NativeSmoke')
                $partial = Try-Assert
                [IO.File]::WriteAllText($path, '{{syntheticCrashRecord}}')
                $crashed = Try-Assert
                # The process that exits after its crash dialog crashed first.
                $process.HasExited = $true
                $process.ExitCode = 1
                $exitedAfterCrash = Try-Assert
                [IO.File]::Delete($path)
                $exited = Try-Assert
                [pscustomobject]@{
                    Unnamed = $unnamed; NoFile = $noFile; Partial = $partial; Crashed = $crashed
                    ExitedAfterCrash = $exitedAfterCrash; Exited = $exited
                } | ConvertTo-Json -Compress
                """);

            Assert.True(run.ExitCode == 0, $"The wait check failed: {run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(run.Output.Trim());
            var root = document.RootElement;
            Assert.Equal("ran", root.GetProperty("Unnamed").GetString());
            Assert.Equal("ran", root.GetProperty("NoFile").GetString());
            Assert.Equal("ran", root.GetProperty("Partial").GetString());
            // The message names the phase, the exception and the first frames of the stack, not all of them.
            var crashed = root.GetProperty("Crashed").GetString()!;
            Assert.Equal(
                "PodWin crashed during synthetic phase. NativeSmokeCrash; Event=UiCrash; " +
                "Type=System.Runtime.InteropServices.COMException; HResult=0x802B0014; Message=Layout cycle detected.; " +
                "Stack=at A | at B | at C | at D",
                crashed);
            Assert.Equal(crashed, root.GetProperty("ExitedAfterCrash").GetString());
            Assert.Equal("PodWin exited during synthetic phase (exit code 1).", root.GetProperty("Exited").GetString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TheSummaryKeepsTheFirstFramesOfBothStacks()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            crashRecordFunctions,
            $$"""
            $nested = 'NativeSmokeCrash; Event=ProcessCrash; Type=T; HResult=0x80004005; Inner=I/0x80004005; Message=m; ' +
                'Stack=at 1 | at 2 | at 3 | at 4 | at 5; InnerStack=at a | at b | at c | at d | at e'
            [pscustomobject]@{
                Nested = Get-PodWinCrashSummary $nested
                Short = Get-PodWinCrashSummary 'NativeSmokeCrash; Event=E; Type=T; HResult=0x00000000; Message=; Stack=none'
                NoStack = Get-PodWinCrashSummary 'NativeSmokeCrash; Event=E'
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The summary check failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
            "NativeSmokeCrash; Event=ProcessCrash; Type=T; HResult=0x80004005; Inner=I/0x80004005; Message=m; " +
            "Stack=at 1 | at 2 | at 3 | at 4; InnerStack=at a | at b | at c | at d",
            document.RootElement.GetProperty("Nested").GetString());
        Assert.Equal(
            "NativeSmokeCrash; Event=E; Type=T; HResult=0x00000000; Message=; Stack=none",
            document.RootElement.GetProperty("Short").GetString());
        Assert.Equal("NativeSmokeCrash; Event=E", document.RootElement.GetProperty("NoStack").GetString());
    }

    [Fact]
    public async Task TheFailureRecordOfAnyRunCarriesTheRedactedCrashRecordAndTheLogNamesIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var crashPath = Path.Combine(directory, "crash.txt");
        var missingPath = Path.Combine(directory, "missing.txt");
        var failurePath = Path.Combine(directory, "failure.json");
        var withoutPath = Path.Combine(directory, "without.json");
        await File.WriteAllTextAsync(
            crashPath,
            "NativeSmokeCrash; Event=UiCrash; Type=System.InvalidOperationException; HResult=0x80131509; " +
            "Message=failed for Alice; Stack=at PodWin.X in C:\\Users\\Alice\\source\\x.cs:line 7 | at PodWin.Y");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(
                ["Write-LocalFailureRecord", .. crashRecordFunctions],
                $$"""
                $env:USERPROFILE = 'C:\Users\Alice'
                $env:USERNAME = 'Alice'
                $phase = 'synthetic phase'
                $resolvedScenario = 'Volumes'
                $process = $null
                try { throw 'synthetic' } catch { $failure = $_ }

                $script:PodWinCrashRecordPath = '{{crashPath}}'
                $FailureRecordPath = '{{failurePath}}'
                Write-LocalFailureRecord $failure
                # A run whose app did not crash has the field and nothing in it.
                $script:PodWinCrashRecordPath = '{{missingPath}}'
                $FailureRecordPath = '{{withoutPath}}'
                Write-LocalFailureRecord $failure
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            using var crashed = JsonDocument.Parse(await File.ReadAllTextAsync(failurePath));
            var record = crashed.RootElement.GetProperty("PodWinCrash").GetString()!;
            Assert.StartsWith("NativeSmokeCrash; Event=UiCrash; Type=System.InvalidOperationException; HResult=0x80131509; ", record,
                StringComparison.Ordinal);
            Assert.Contains("Message=failed for <USERNAME>;", record, StringComparison.Ordinal);
            Assert.Contains("<USERPROFILE>\\source\\x.cs:line 7 | at PodWin.Y", record, StringComparison.Ordinal);
            Assert.DoesNotContain("Alice", await File.ReadAllTextAsync(failurePath), StringComparison.OrdinalIgnoreCase);
            // The log has the summary, redacted as well.
            Assert.Contains("PodWinCrash=NativeSmokeCrash; Event=UiCrash; Type=System.InvalidOperationException;", run.Error,
                StringComparison.Ordinal);
            Assert.DoesNotContain("Alice", run.Error, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, run.Error.Split("PodWinCrash=").Length - 1);

            using var without = JsonDocument.Parse(await File.ReadAllTextAsync(withoutPath));
            Assert.Equal(JsonValueKind.Null, without.RootElement.GetProperty("PodWinCrash").ValueKind);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Only the runs that do not crash on purpose ask for a record. The record is read before the exit is, because the crash is
    // the cause, and the file goes when the run ends.
    [Fact]
    public void TheRunNamesTheRecordBeforeItLaunchesPodWinExceptForTheCrashPreviewAndRemovesItAtTheEnd()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");

        var launch = System.Text.RegularExpressions.Regex.Match(
            source, @"\$phase = 'launch'\s*\n\s*if \(-not \$CrashPreview\) \{ Enable-PodWinCrashRecord \}\s*\n\s*\$startInfo = ");
        Assert.True(launch.Success, "the record is named right before the launch, and not for the crash preview");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(source, @"Enable-PodWinCrashRecord\b(?!\s*\{)"));

        var running = FunctionBody(source, "function Assert-Running {");
        Assert.True(
            running.IndexOf("Get-PodWinCrashRecord", StringComparison.Ordinal) is var read && read > 0 &&
            running.IndexOf("$process.HasExited", StringComparison.Ordinal) > read,
            "Assert-Running reads the record before it asks whether the process exited");

        var finalizer = source[source.LastIndexOf("finally {\n    if (Get-Variable closeWithDialogWatchdog", StringComparison.Ordinal)..];
        var remove = finalizer.IndexOf("Remove-PodWinCrashRecord", StringComparison.Ordinal);
        Assert.True(remove > 0 && remove < finalizer.IndexOf("if ($crashPreviewOwned)", StringComparison.Ordinal),
            "the file is removed in the last finally, whether the run passed or not");
        Assert.True(
            finalizer.IndexOf("Stop-Process -Id $process.Id -Force", StringComparison.Ordinal) < remove,
            "the file is removed after the cleanup that reads the failure");
    }
}
