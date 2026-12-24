using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using PodWin.Presentation;

namespace PodWin.App;

public partial class App : Application
{
    private Window? window;
    private readonly IServiceProvider services;
    private readonly WindowActivation activation;

    internal App(IServiceProvider services, LocalDiagnostics diagnostics, WindowActivation activation)
    {
        this.services = services;
        this.activation = activation;
        UnhandledException += (_, args) =>
        {
#if PODWIN_UI_SMOKE
            NativeSmokeCrashRecord.NoteNativeMessage(args.Message);
#endif
            CrashReporter.Report(diagnostics, DiagnosticEvent.UiCrash, args.Exception);
        };
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var primaryWindow = services.GetRequiredService<MainWindow>();
        window = primaryWindow;
        primaryWindow.Closed += (_, _) => activation.Close();
        activation.Attach(action => primaryWindow.DispatcherQueue.TryEnqueue(() => action()), ActivateWindow);
        await primaryWindow.RestorePlacementAsync();
        activation.MarkReady();
    }

    private void ActivateWindow()
    {
        var primaryWindow = window ?? throw new InvalidOperationException("The activation window is not ready.");
        if (primaryWindow.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        primaryWindow.Activate();
        // Windows retains foreground arbitration; do not steal input with thread attachment.
        if (!SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(primaryWindow)))
            Console.Error.WriteLine("Windows declined PodWin's foreground request; select PodWin from the taskbar.");
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint windowHandle);
}
