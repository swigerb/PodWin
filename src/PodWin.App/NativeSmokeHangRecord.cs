using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace PodWin.App;

// What the NativeSmoke build leaves behind when its window stops answering: the stacks of all threads in a triage dump of
// .NET, which has no heap and no personal data. UI Automation only times out then, and a picture of the window looks like
// any other. The harness names the file in PODWIN_SMOKE_HANG_DUMP. A window that nobody asked about is not watched.
internal static class NativeSmokeHangRecord
{
    internal const string PathVariable = "PODWIN_SMOKE_HANG_DUMP";
    private static readonly TimeSpan limit = TimeSpan.FromSeconds(20);

    internal static void Watch(DispatcherQueue queue)
    {
        if (Environment.GetEnvironmentVariable(PathVariable) is not { } path || !Path.IsPathFullyQualified(path))
            return;
        new Thread(() =>
        {
            // Nobody disposes the event, because the UI thread can still set it after the watch gave up.
            for (var answered = new ManualResetEventSlim(); queue.TryEnqueue(answered.Set); answered = new())
            {
                if (!answered.Wait(limit))
                {
                    Save(path);
                    return;
                }
                Thread.Sleep(1000);
            }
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
