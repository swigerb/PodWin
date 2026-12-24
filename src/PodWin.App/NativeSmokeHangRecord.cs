using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace PodWin.App;

// Says whether the UI thread of the NativeSmoke build still works, for a journey that failed. UI Automation only times out when
// it doesn't, and a picture of the window looks like any other. The harness asks with a file beside the one that it names in
// PODWIN_SMOKE_HANG_DUMP. Nothing is posted to the UI thread before that: a post wakes a thread that sleeps although it has
// work, so a watch that posts all the time hides what it looks for. A thread that doesn't answer leaves the stacks of all
// threads in a triage dump of .NET, which has no heap and no personal data.
internal static class NativeSmokeHangRecord
{
    internal const string PathVariable = "PODWIN_SMOKE_HANG_DUMP";
    internal const string AskSuffix = ".ask";
    internal const string AnswerSuffix = ".answer";
    private static readonly TimeSpan limit = TimeSpan.FromSeconds(20);

    internal static void Watch(DispatcherQueue queue)
    {
        if (Environment.GetEnvironmentVariable(PathVariable) is not { } path || !Path.IsPathFullyQualified(path))
            return;
        new Thread(() =>
        {
            while (!File.Exists(path + AskSuffix))
                Thread.Sleep(500);
            // Nobody disposes the event, because the UI thread can still set it after the watch gave up.
            var answered = new ManualResetEventSlim();
            var works = queue.TryEnqueue(answered.Set) && answered.Wait(limit);
            if (!works)
                Save(path);
            try { File.WriteAllText(path + AnswerSuffix, works ? "yes" : "no"); }
            catch { }
        })
        { IsBackground = true, Name = "NativeSmoke hang watch" }.Start();
    }

    // createdump comes with .NET and dumps the process that starts it.
    private static void Save(string path)
    {
        try
        {
            using var dump = Process.Start(new ProcessStartInfo(
                Path.Combine(AppContext.BaseDirectory, "createdump.exe"), ["--triage", "--name", path])
            { UseShellExecute = false, CreateNoWindow = true });
            dump?.WaitForExit(TimeSpan.FromMinutes(1));
        }
        catch
        {
        }
    }
}
