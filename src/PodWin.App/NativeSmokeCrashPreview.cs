using PodWin.Presentation;

namespace PodWin.App;

internal static class NativeSmokeCrashPreview
{
    internal static void ReportIfRequested(string[] args)
    {
        if (!NativeSmokeRuntime.TryGetCrashPreview(args, AppContext.BaseDirectory, out var diagnosticsDirectory))
            return;

        using var diagnostics = new LocalDiagnostics(diagnosticsDirectory);
        CrashReporter.Report(
            diagnostics,
            DiagnosticEvent.StartupCrash,
            new InvalidOperationException("Synthetic startup failure."),
            Path.Combine(AppContext.BaseDirectory, "NativeSmokeCrashPreview"));
    }
}
