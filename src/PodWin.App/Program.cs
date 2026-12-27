using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using PodWin.Core;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

#if PODWIN_DIRECT && PODWIN_STORE
#error PodWin distribution channels must be mutually exclusive.
#elif !PODWIN_DIRECT && !PODWIN_STORE
#error A PodWin distribution channel must be selected.
#endif

namespace PodWin.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
#if PODWIN_DIRECT && !PODWIN_UI_SMOKE
        Velopack.VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(static _ => RemoveOwnedStartupValue())
            .Run();
#endif
        StartApplication();
    }

#if PODWIN_DIRECT && !PODWIN_UI_SMOKE
    // Velopack runs this in a short-lived, windowless uninstall process and exits right after it.
    private static void RemoveOwnedStartupValue() =>
        _ = new DirectStartup.DirectStartupUninstallCleanup(
            new DirectStartup.WindowsDirectStartupStore(), new DirectStartup.DirectStartupCommandLocator()).Run();
#endif

#if PODWIN_UI_SMOKE
    private static void WriteNativeSmokeStartupFailure(Exception ex)
    {
        const int MaximumMessageLength = 512;
        var characters = ex.Message.ToCharArray();
        var length = Math.Min(characters.Length, MaximumMessageLength);
        for (var index = 0; index < length; index++)
        {
            if (characters[index] is '\r' or '\n')
                characters[index] = ' ';
        }
        var message = new string(characters, 0, length);
        Console.Error.WriteLine(
            "NativeSmokeStartupFailure; Type={0}; HResult=0x{1}; Message={2}",
            ex.GetType().FullName ?? ex.GetType().Name,
            ex.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
            message);
    }
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartApplication()
    {
        ChannelStoragePaths storagePaths;
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
#if PODWIN_UI_SMOKE
            NativeSmokePseudoLocale.ApplyFromArguments(Environment.GetCommandLineArgs());
#endif
            storagePaths = AppServices.ResolveStoragePaths();
            CrashReporter.ConfigureSettingsDirectory(storagePaths.SettingsDirectory);
        }
        catch (Exception ex)
        {
            using var unavailableDiagnostics = new LocalDiagnostics(null);
#if PODWIN_UI_SMOKE
            WriteNativeSmokeStartupFailure(ex);
#endif
            CrashReporter.Report(unavailableDiagnostics, DiagnosticEvent.StartupCrash, ex);
            return;
        }
#if PODWIN_UI_SMOKE
        NativeSmokeCrashPreview.ReportIfRequested(Environment.GetCommandLineArgs());
#endif
        var log = CreateLog(storagePaths.DiagnosticsDirectory);
        using var diagnostics = new LocalDiagnostics(storagePaths.DiagnosticsDirectory) { Log = log };
        TaskScheduler.UnobservedTaskException += (_, args) => log.Operations.UnobservedTask(args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            CrashReporter.Report(diagnostics, DiagnosticEvent.ProcessCrash, args.ExceptionObject as Exception);
        var activation = new WindowActivation();
        AppInstance? current = null;
        AppInstance? instance = null;
        AppServiceLifetime? serviceLifetime = null;
        try
        {
            current = AppInstance.GetCurrent();
            // Subscribe before claiming the key: a second launch can arrive immediately.
            current.Activated += OnActivated;
            instance = AppInstance.FindOrRegisterForKey(
#if PODWIN_UI_SMOKE
                Environment.GetCommandLineArgs().Contains(NativeSmokeRuntime.SingleInstanceArgument, StringComparer.Ordinal)
                    ? "PodWin.NativeSmoke.SingleInstance"
                    : $"PodWin.NativeSmoke.{Environment.ProcessId}"
#elif PODWIN_DIRECT
                "PodWin.Direct"
#else
                "PodWin.Store"
#endif
            );
            if (!instance.IsCurrent)
            {
                RedirectActivation(instance, current.GetActivatedEventArgs());
                return;
            }
            var services = AppServices.Create(diagnostics, storagePaths);
            // Only one PodWin of this channel runs, so a file of the command line route that is still here is a leftover.
            services.GetService<IRunEnvironmentFileStore>()?.DeleteLeftovers();
            serviceLifetime = services.GetRequiredService<AppServiceLifetime>();
            Application.Start(initialization =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new UiThreadSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App(services, diagnostics, activation);
            });
        }
        catch (Exception ex)
        {
#if PODWIN_UI_SMOKE
            WriteNativeSmokeStartupFailure(ex);
#endif
            CrashReporter.Report(diagnostics, DiagnosticEvent.StartupCrash, ex);
        }
        finally
        {
            activation.Close();
            if (current is not null)
                current.Activated -= OnActivated;
            if (instance?.IsCurrent == true)
                instance.UnregisterKey();
            if (serviceLifetime is not null)
            {
                // The dispatcher has stopped. A foreground MTA keeps abnormal-exit cleanup alive.
                // Provider disposal after a completed owner phase is bounded; abnormal-exit owner release isn't.
                var cleanup = new Thread(() =>
                {
                    try
                    {
                        if (!serviceLifetime.DisposeAfterExitAsync().GetAwaiter().GetResult())
                            Environment.ExitCode = 1;
                        diagnostics.Record(DiagnosticEvent.ShutdownExitCompleted);
                    }
                    catch (Exception ex)
                    {
                        diagnostics.Record(DiagnosticEvent.ShutdownFailed, ex.HResult);
                        Console.Error.WriteLine($"PodWin shutdown failed (0x{ex.HResult:X8}).");
                        Environment.ExitCode = 1;
                    }
                }) { IsBackground = false };
                cleanup.SetApartmentState(ApartmentState.MTA);
                cleanup.Start();
            }
        }

        void OnActivated(object? sender, AppActivationArguments args)
        {
            if (!activation.Request())
                Console.Error.WriteLine("PodWin could not queue activation; the window is closing or its dispatcher is unavailable.");
        }
    }

    // Main returns before the cleanup thread is done, and a crash ends the process from any thread, so the log closes with the
    // process and not with a scope.
    private static PodWinLog CreateLog(string directory)
    {
        var version = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Program).Assembly)?.InformationalVersion;
        var log = PodWinLog.Create(directory, new PodWinLogHost(
            version?.Split('+')[0] ?? "unknown",
            RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.OSVersion.Version.Build));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            log.Operations.Stopping(Environment.ExitCode);
            log.Dispose();
        };
        log.Operations.Started();
        return log;
    }

    private static void RedirectActivation(AppInstance instance, AppActivationArguments arguments)
    {
        // The secondary STA returns without a UI or a wait. This foreground MTA owns
        // redirection until completion (or timeout), keeping only the secondary alive.
        var redirect = new Thread(() =>
        {
            try
            {
                if (!AllowSetForegroundWindow(instance.ProcessId))
                    Console.Error.WriteLine("Windows declined foreground permission transfer to the existing PodWin instance.");
                instance.RedirectActivationToAsync(arguments).AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            }
            catch (Exception exception) when (exception is COMException or TimeoutException)
            {
                Console.Error.WriteLine($"PodWin activation redirection failed (0x{exception.HResult:X8}); the existing instance may still be running.");
                Environment.ExitCode = 1;
            }
        }) { IsBackground = false };
        redirect.SetApartmentState(ApartmentState.MTA);
        redirect.Start();
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
