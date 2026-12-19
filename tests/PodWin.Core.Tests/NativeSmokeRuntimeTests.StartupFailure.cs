using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task LocalFailureRecordParsesRedactedPayloadStartupException()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\Alice'
            $env:USERNAME = 'Alice'
            $env:COMPUTERNAME = 'PODBOX9'
            $completion = [System.Threading.Tasks.TaskCompletionSource[string]]::new()
            $completion.SetResult(
                "earlier output`r`nNativeSmokeStartupFailure; Type=System.InvalidOperationException; " +
                "HResult=0xDEADBEEF; Message=failed at C:\Users\Alice\source for ALICE on PODBOX9`r`ntrailer")
            $stderr = $completion.Task
            $process = [pscustomobject]@{ HasExited = $true; ExitCode = 31 }
            $failure = New-SyntheticFailure 'payload startup exited'
            """);

        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        Assert.Equal(31, root.GetProperty("PayloadExitCode").GetInt32());
        Assert.Equal(
            "NativeSmokeStartupFailure; Type=System.InvalidOperationException; " +
            "HResult=0xDEADBEEF; Message=failed at <USERPROFILE>\\source for <USERNAME> on <COMPUTERNAME>",
            root.GetProperty("PayloadStartupException").GetString());
        Assert.Contains("earlier output", root.GetProperty("PayloadStandardError").GetString());
        Assert.DoesNotContain("C:\\Users\\Alice", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("PODBOX9", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("ALICE", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalFailureRecordLeavesPayloadStartupExceptionNullForMalformedStderr()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $completion = [System.Threading.Tasks.TaskCompletionSource[string]]::new()
            $completion.SetResult(
                'NativeSmokeStartupFailure; Type=System.InvalidOperationException; Message=missing HResult')
            $stderr = $completion.Task
            $process = [pscustomobject]@{ HasExited = $true; ExitCode = 32 }
            $failure = New-SyntheticFailure 'payload startup exited'
            """);

        using var document = JsonDocument.Parse(raw);
        Assert.Equal(
            JsonValueKind.Null,
            document.RootElement.GetProperty("PayloadStartupException").ValueKind);
    }

    [Fact]
    public void NativeSmokeProgramEmitsBoundedStartupFailureBeforeReporting()
    {
        var program = File.ReadAllText(RepoFile("src", "PodWin.App", "Program.cs"))
            .ReplaceLineEndings("\n");
        var reportBlocks = Regex.Matches(
            program,
            @"#if PODWIN_UI_SMOKE\s+WriteNativeSmokeStartupFailure\(ex\);\s+#endif\s+" +
            @"CrashReporter\.Report\([^\r\n]+DiagnosticEvent\.StartupCrash, ex\);",
            RegexOptions.CultureInvariant);

        Assert.Equal(2, reportBlocks.Count);
        var helper = CSharpMemberBody(
            program,
            "private static void WriteNativeSmokeStartupFailure(Exception ex)");
        Assert.Contains("#if PODWIN_UI_SMOKE", program[..program.IndexOf(helper, StringComparison.Ordinal)],
            StringComparison.Ordinal);
        Assert.Contains("const int MaximumMessageLength = 512;", helper, StringComparison.Ordinal);
        Assert.Contains("var characters = ex.Message.ToCharArray();", helper, StringComparison.Ordinal);
        Assert.Contains("var length = Math.Min(characters.Length, MaximumMessageLength);", helper, StringComparison.Ordinal);
        Assert.Contains("characters[index] is '\\r' or '\\n'", helper, StringComparison.Ordinal);
        Assert.Contains("var message = new string(characters, 0, length);", helper, StringComparison.Ordinal);
        Assert.Contains(
            "Console.Error.WriteLine(",
            helper,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"NativeSmokeStartupFailure; Type={0}; HResult=0x{1}; Message={2}\"",
            helper,
            StringComparison.Ordinal);

        var smokeRegion = program.IndexOf(helper, StringComparison.Ordinal);
        Assert.True(
            program.LastIndexOf("#if PODWIN_UI_SMOKE", smokeRegion, StringComparison.Ordinal) >= 0 &&
            program.IndexOf("#endif", smokeRegion, StringComparison.Ordinal) > smokeRegion,
            "The startup failure marker must remain inside a NativeSmoke-only compilation region.");
    }
}
