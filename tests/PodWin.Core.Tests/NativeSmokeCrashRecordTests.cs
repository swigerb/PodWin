using System.Runtime.InteropServices;
using PodWin.App;

namespace PodWin.Core.Tests;

// The NativeSmoke build says what crashed it, in a file that the harness names. These tests run the real formatter and writer
// on synthetic exceptions: nothing here crashes anything.
public sealed class NativeSmokeCrashRecordTests
{
    [Fact]
    public void TheRecordNamesTheTypeTheHResultTheChainTheMessageAndTheStack()
    {
#pragma warning disable CA2201 // Windows Runtime calls raise COMException for a failed HRESULT, which is what the record names.
        var thrown = Throw(new COMException(
            "Layout cycle detected.", unchecked((int)0x802B0014)));
#pragma warning restore CA2201

        var record = NativeSmokeCrashRecord.Format("UiCrash", thrown, nativeText: null);

        Assert.StartsWith("NativeSmokeCrash; Event=UiCrash; Type=System.Runtime.InteropServices.COMException; HResult=0x802B0014; ",
            record, StringComparison.Ordinal);
        Assert.Contains("; Message=Layout cycle detected.; Stack=", record, StringComparison.Ordinal);
        Assert.Contains("NativeSmokeCrashRecordTests.Throw(", record, StringComparison.Ordinal);
        Assert.DoesNotContain("; Inner=", record, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", record, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExceptionThatWrapsAnotherNamesTheChainAndTheStackOfTheOneThatWasThrownFirst()
    {
        var inner = Throw(new ArgumentOutOfRangeException("index", "inner failure"));
        var outer = Throw(new InvalidOperationException("outer failure", inner));

        var record = NativeSmokeCrashRecord.Format("ProcessCrash", outer, nativeText: null);

        Assert.Contains("; Type=System.InvalidOperationException; HResult=0x80131509; ", record, StringComparison.Ordinal);
        Assert.Contains("; Inner=System.ArgumentOutOfRangeException/0x80131502; ", record, StringComparison.Ordinal);
        Assert.Contains("; Message=outer failure; ", record, StringComparison.Ordinal);
        Assert.Contains("; InnerStack=", record, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRecordIsOneBoundedLineWhateverTheMessageAndTheStackAre()
    {
        var message = "first line\r\nsecond line\tand a tab " + new string('x', 2000);
        var thrown = Throw(new InvalidOperationException(message));

        var record = NativeSmokeCrashRecord.Format("UiCrash", thrown, new string('n', 2000) + "\nnative");

        Assert.DoesNotContain('\r', record);
        Assert.DoesNotContain('\n', record);
        Assert.DoesNotContain('\t', record);
        Assert.Contains("; Message=first line  second line and a tab xxx", record, StringComparison.Ordinal);
        var messageStart = record.IndexOf("; Message=", StringComparison.Ordinal);
        var messageEnd = record.IndexOf("; Native=", StringComparison.Ordinal);
        Assert.True(messageEnd - messageStart <= "; Message=".Length + 512, "The message is cut at 512 characters.");
        var nativeEnd = record.IndexOf("; Stack=", StringComparison.Ordinal);
        Assert.True(nativeEnd - messageEnd <= "; Native=".Length + 512, "The native message is cut at 512 characters.");
        Assert.True(record.Length < 4500, record.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TheNativeMessageIsKeptOnlyWhenItSaysSomethingElse()
    {
        var thrown = Throw(new InvalidOperationException("same text"));

        var same = NativeSmokeCrashRecord.Format("UiCrash", thrown, "same text");
        var other = NativeSmokeCrashRecord.Format("UiCrash", thrown, "The application called an interface that was marshalled");

        Assert.DoesNotContain("; Native=", same, StringComparison.Ordinal);
        Assert.Contains("; Native=The application called an interface that was marshalled; ", other, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnhandledErrorWithoutAnExceptionStillLeavesARecord()
    {
        var record = NativeSmokeCrashRecord.Format("ProcessCrash", exception: null, nativeText: null);

        Assert.Equal("NativeSmokeCrash; Event=ProcessCrash; Type=none; HResult=0x00000000; Message=; Stack=none", record);
    }

    [Fact]
    public void WriteLeavesTheRecordInTheFileThatTheHarnessNamedAndNowhereElse()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-crash-record-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "crash.txt");
        using var log = new StringWriter();
        try
        {
            NativeSmokeCrashRecord.Write("UiCrash", Throw(new InvalidOperationException("boom")), path, log);
            NativeSmokeCrashRecord.Write("UiCrash", Throw(new InvalidOperationException("no file")), path: null, log);
            NativeSmokeCrashRecord.Write("UiCrash", Throw(new InvalidOperationException("relative")), "relative.txt", log);
            NativeSmokeCrashRecord.Write("UiCrash", Throw(new InvalidOperationException("folder")), directory, log);

            // The first record is in the file, and only the file that was named exists.
            var written = File.ReadAllText(path);
            Assert.StartsWith("NativeSmokeCrash; Event=UiCrash; Type=System.InvalidOperationException; ", written, StringComparison.Ordinal);
            Assert.Contains("; Message=boom; ", written, StringComparison.Ordinal);
            Assert.Equal([path], Directory.GetFiles(directory));
            Assert.False(File.Exists("relative.txt"), "A path that is not rooted is not written.");
            // Every call says it to the log as well.
            Assert.Equal(4, log.ToString().Split("NativeSmokeCrash; ").Length - 1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WriteNeverThrowsWhileTheProcessIsCrashing()
    {
        // A path whose folder does not exist cannot be written, and the crash must go on to its dialog.
        var path = Path.Combine(Path.GetTempPath(), $"podwin-missing-{Guid.NewGuid():N}", "folder", "crash.txt");

        NativeSmokeCrashRecord.Write("UiCrash", Throw(new InvalidOperationException("boom")), path, TextWriter.Null);
        NativeSmokeCrashRecord.Write("UiCrash", exception: null, path: path, log: TextWriter.Null);
        NativeSmokeCrashRecord.Write("UiCrash", Throw(new InvalidOperationException("closed log")), path: null, new ClosedWriter());

        Assert.False(File.Exists(path));
    }

    private sealed class ClosedWriter : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void WriteLine(string? value) => throw new ObjectDisposedException(nameof(ClosedWriter));
    }

    // The record is the first thing that a crash does, before the diagnostics file and the dialog, because both can fail and the
    // dialog never returns until someone closes it. It exists only in the smoke build: the file is not compiled anywhere else,
    // the calls are inside the smoke region, and the gate rejects the type from a production assembly.
    [Fact]
    public void TheReporterWritesTheRecordFirstAndOnlyTheSmokeBuildHasIt()
    {
        var reporter = SourceTree.Read("src/PodWin.App/CrashReporter.cs").ReplaceLineEndings("\n");
        var report = reporter[reporter.IndexOf("internal static void Report(", StringComparison.Ordinal)..];
        Assert.Contains(
            "        try\n        {\n#if PODWIN_UI_SMOKE\n            NativeSmokeCrashRecord.Write(operation.ToString(), exception);\n#endif\n" +
            "            var saved = diagnostics.Record(operation, exception?.HResult);",
            report, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(reporter, @"NativeSmokeCrashRecord"));

        var app = SourceTree.Read("src/PodWin.App/App.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "        UnhandledException += (_, args) =>\n        {\n#if PODWIN_UI_SMOKE\n            NativeSmokeCrashRecord.NoteNativeMessage(args.Message);\n#endif\n" +
            "            CrashReporter.Report(diagnostics, DiagnosticEvent.UiCrash, args.Exception);\n        };",
            app, StringComparison.Ordinal);

        var project = SourceTree.Read("src/PodWin.App/PodWin.App.csproj");
        var start = project.IndexOf("<ItemGroup Condition=\"'$(Configuration)' != 'NativeSmoke'\">", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var notSmoke = project[start..project.IndexOf("</ItemGroup>", start, StringComparison.Ordinal)];
        Assert.Contains("<Compile Remove=\"NativeSmokeCrashRecord.cs\" />", notSmoke, StringComparison.Ordinal);
        Assert.Contains("'NativeSmokeCrashRecord'", SourceTree.Read(@"tools\Test-UiSmokePayload.ps1"), StringComparison.Ordinal);
    }

    private static Exception Throw(Exception exception)
    {
        try { throw exception; }
        catch (Exception thrown) { return thrown; }
    }
}
