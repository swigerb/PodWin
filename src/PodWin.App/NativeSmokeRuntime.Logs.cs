using System.Text;
using PodWin.Core;
using PodWin.Presentation.Logging;

namespace PodWin.App;

// The log of the Run scenario. The files are in memory. Each reading finds the next state of them: none, a folder that can't be
// opened, a file with a damaged line beside a file that can't be opened, and then a normal file. What the scenario itself logs
// comes from the real log of the process. It also says what WSLc could say, with a value that must never be shown.
internal sealed partial class NativeSmokeRuntime
{
    internal const string LogOldMessage = "Synthetic old failure of the log scenario.";
    internal const string LogSecretCanary = "smoke-log-canary-7f3a";
    private const string runWslcRawMessage = RunWslcText + " password=" + LogSecretCanary;

    /// <summary>What the result of this Run may say of it: the same words, with the value taken out.</summary>
    internal static string ShownRunWslcText(string reference) =>
        reference == RunCreateFailureReference ? RunWslcText + " password=[hidden]" : RunWslcText;

    private const string oldLine =
        """{"Timestamp":"2026-01-02T03:04:05.0000000Z","Level":"Error","MessageTemplate":"WSLc operation {Work} failed. HResult={HResult:l}. WSLc said: {WslcMessage}","RenderedMessage":"","Properties":{"Work":"PullImage","HResult":"0x80004005","WslcMessage":"Synthetic old failure of the log scenario.","ProcessId":1,"Sequence":1}}""";
    private readonly SmokeLogFiles logFiles = new();
    private OperationLog runLog = OperationLog.None;

    internal ILogFiles LogFiles => logFiles;

    /// <summary>The fake Run writes its steps to the log of the process, as the real one does.</summary>
    internal void UseLog(OperationLog log) => runLog = log;

    /// <summary>One failed Run of the scenario links to an entry that is no longer in the log.</summary>
    internal static LogEntryKey? LogTarget(LogEntryKey? entry, OrdinaryContainerRunFailure failure) =>
        entry is not null && failure == OrdinaryContainerRunFailure.PortConflict ? entry with { Sequence = -1 } : entry;

    private sealed class SmokeLogFiles : ILogFiles
    {
        private int readings;

        public IReadOnlyList<string> List() => Interlocked.Increment(ref readings) switch
        {
            1 => [],
            2 => throw new UnauthorizedAccessException("Synthetic log folder without access."),
            3 => ["podwin-20260102.log", "podwin-20260103.log"],
            _ => ["podwin-20260102.log"]
        };

        public Stream OpenRead(string name) => name == "podwin-20260103.log"
            ? throw new IOException("Synthetic log file that can't be opened.")
            : new MemoryStream(Encoding.UTF8.GetBytes(
                Volatile.Read(ref readings) == 3 ? "{\"Timestamp\": damaged\n" + oldLine + "\n" : oldLine + "\n"));
    }
}
