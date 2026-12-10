using PodWin.App;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class WindowActivationTests
{
    [Fact]
    public void InitialActivationRunsInlineAndLaterRedirectsCoalesceOnDispatcher()
    {
        var activation = new WindowActivation();
        var queued = new Queue<Action>();
        var calls = 0;
        Assert.True(activation.Request());
        Assert.True(activation.Request());
        activation.Attach(action => { queued.Enqueue(action); return true; }, () => calls++);
        Assert.Empty(queued);
        Assert.True(activation.MarkReady());
        Assert.Equal(1, calls);
        Assert.Empty(queued);
        Assert.True(activation.Request());
        Assert.True(activation.Request());
        Assert.Single(queued);
        queued.Dequeue()();
        Assert.Equal(2, calls);
        Assert.True(activation.Request());
        Assert.Single(queued);
        queued.Dequeue()();
        Assert.Equal(3, calls);
    }

    [Fact]
    public void ActivationDuringPendingPlacementRunsInlineAtReadinessExactlyOnce()
    {
        var activation = new WindowActivation();
        var queued = new Queue<Action>();
        var order = new List<string>();
        activation.Attach(action =>
        {
            order.Add("queue activation");
            queued.Enqueue(action);
            return true;
        }, () => order.Add("activate window"));

        order.Add("restore placement started");
        Assert.True(activation.Request());
        Assert.True(activation.Request());
        Assert.Empty(queued);

        order.Add("restore placement completed");
        Assert.True(activation.MarkReady());
        Assert.Equal(["restore placement started", "restore placement completed",
            "activate window"], order);
        Assert.Empty(queued);
    }

    [Fact]
    public void ClosingDropsQueuedAndFutureActivations()
    {
        var activation = new WindowActivation();
        Action? queued = null;
        var calls = 0;
        activation.Attach(action => { queued = action; return true; }, () => calls++);
        Assert.True(activation.MarkReady());
        Assert.Equal(1, calls);
        Assert.True(activation.Request());
        activation.Close();
        queued!();
        Assert.False(activation.Request());
        Assert.False(activation.MarkReady());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void DispatcherRejectionIsNotSuccessfulActivation()
    {
        var activation = new WindowActivation();
        var calls = 0;
        var dispatches = 0;
        activation.Attach(_ => { dispatches++; return false; }, () => calls++);
        Assert.True(activation.MarkReady());
        Assert.Equal(1, calls);
        Assert.Equal(0, dispatches);
        Assert.False(activation.Request());
        Assert.Equal(1, dispatches);
    }

    [Fact]
    public void ClosedOrAlreadyAttachedWindowCannotBeAttached()
    {
        var activation = new WindowActivation();
        Assert.Throws<InvalidOperationException>(() => activation.MarkReady());
        activation.Close();
        Assert.Throws<InvalidOperationException>(() => activation.Attach(_ => true, () => { }));
        Assert.False(activation.MarkReady());
        var attached = new WindowActivation();
        attached.Attach(_ => true, () => { });
        Assert.Throws<InvalidOperationException>(() => attached.Attach(_ => true, () => { }));
        Assert.True(attached.MarkReady());
        Assert.Throws<InvalidOperationException>(() => attached.MarkReady());
    }

    [Fact]
    public void StartupSourcePreservesHookAndSecondaryIsolationContracts()
    {
        var source = Source("Program.cs");
        Before(source, "Velopack.VelopackApp.Build()", "StartApplication();");
        Assert.Contains("[MethodImpl(MethodImplOptions.NoInlining)]", source);
        Before(source, "current.Activated += OnActivated;", "AppInstance.FindOrRegisterForKey(");
        Before(source, "AppInstance.FindOrRegisterForKey(", "AppServices.Create(diagnostics, storagePaths)");
        Assert.Contains("RedirectActivation(instance, current.GetActivatedEventArgs());\n                return;",
            source.Replace("\r\n", "\n"));
        Before(source, "if (!instance.IsCurrent)", "Application.Start(");
        Before(source, "SynchronizationContext.SetSynchronizationContext(", "new App(services, diagnostics, activation)");
        Before(source, "StartApplication()", "new LocalDiagnostics(");
        Assert.Contains("DiagnosticEvent.ProcessCrash", source);
        Assert.Contains("DiagnosticEvent.StartupCrash", source);
        Assert.Contains("new Thread(", source);
        Assert.Contains("IsBackground = false", source);
        Assert.Contains("redirect.SetApartmentState(ApartmentState.MTA);", source);
        Assert.Contains(".WaitAsync(TimeSpan.FromSeconds(15))", source);
        Before(source, "AllowSetForegroundWindow(instance.ProcessId)", "instance.RedirectActivationToAsync(arguments)");
        Assert.Contains("Environment.ExitCode = 1;", source);
        Assert.Contains("current.Activated -= OnActivated;", source);
        Assert.Contains("instance.UnregisterKey();", source);
        Before(source, "storagePaths = AppServices.ResolveStoragePaths();",
            "new LocalDiagnostics(storagePaths.DiagnosticsDirectory)");
        Assert.Contains("new LocalDiagnostics(null)", source);
        Before(source, "AppServices.Create(diagnostics, storagePaths)", "Application.Start(");
    }

    [Fact]
    public void StartupInitializesComWrappersBeforeResolvingStoragePaths()
    {
        var source = Source("Program.cs");
        Before(source, "WinRT.ComWrappersSupport.InitializeComWrappers();",
            "storagePaths = AppServices.ResolveStoragePaths();");
        Before(source, "storagePaths = AppServices.ResolveStoragePaths();",
            "using var unavailableDiagnostics = new LocalDiagnostics(null);");
        Before(source, "CrashReporter.Report(unavailableDiagnostics, DiagnosticEvent.StartupCrash, ex);",
            "return;");
        Before(source, "storagePaths = AppServices.ResolveStoragePaths();",
            "new LocalDiagnostics(storagePaths.DiagnosticsDirectory)");
        Assert.Contains("new LocalDiagnostics(null)", source);
    }

    [Fact]
    public void WindowSourceMarshalsRestoresOnlyMinimizedAndReportsFocusDenial()
    {
        var source = Source("App.xaml.cs");
        Assert.Contains("primaryWindow.Closed += (_, _) => activation.Close();", source);
        Assert.Contains("primaryWindow.DispatcherQueue.TryEnqueue(() => action())", source);
        Assert.Contains("State: OverlappedPresenterState.Minimized", source);
        Before(source, "presenter.Restore();", "primaryWindow.Activate();");
        Assert.Contains("if (!SetForegroundWindow(", source);
        Assert.Contains("Windows declined PodWin's foreground request", source);
        Assert.Contains("DiagnosticEvent.UiCrash", source);
    }

    [Fact]
    public void LaunchRestoresSavedPlacementBeforeTheFirstActivation()
    {
        var app = Source("App.xaml.cs");
        Assert.Contains("protected override async void OnLaunched", app);
        Before(app, "activation.Attach(", "await primaryWindow.RestorePlacementAsync();");
        Before(app, "await primaryWindow.RestorePlacementAsync();", "activation.MarkReady();");
        Assert.DoesNotContain("await primaryWindow.RestorePlacementAsync();\n        ActivateWindow();",
            app.Replace("\r\n", "\n"));
        var window = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        Assert.Contains("new WindowPlacementCoordinator(settings, new AppWindowFrame(AppWindow,", window);
        Assert.Contains("new Win32MonitorProvider()", window);
        Before(window, "public async Task RestorePlacementAsync()", "await settings.LoadAsync(lifetime.Token);");
        Before(window, "await settings.LoadAsync(lifetime.Token);", "windowPlacement.Restore();");
    }

    [Fact]
    public void ClosingSavesPlacementBestEffortBeforeTeardownOnEveryPath()
    {
        var window = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        var teardown = window[window.IndexOf(
            "async Task IWindowCloseHost.BeginTeardownAsync()", StringComparison.Ordinal)..];
        Before(teardown, "closing = true;", "await CapturePlacementAsync();");
        Before(teardown, "await CapturePlacementAsync();", "lifetime.Cancel();");
        var restart = window[window.IndexOf("private async Task PrepareUpdateRestartAsync", StringComparison.Ordinal)..];
        Before(restart, "await CapturePlacementAsync();",
            "await serviceLifetime.ShutdownAsync(updateConfirmedTarget, CancellationToken.None);");
        Assert.Contains("new CancellationTokenSource(TimeSpan.FromSeconds(2))", window);
        Assert.Contains("diagnostics.Record(DiagnosticEvent.PlacementSaveFailed, ex.HResult);", window);
    }

    [Fact]
    public void OpenLogsFolderUsesTheDiagnosticsProviderDirectory()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        Assert.Contains("Directory.CreateDirectory(diagnostics.DirectoryPath)", source);
        Assert.Contains("GetFolderFromPathAsync(diagnostics.DirectoryPath)", source);
    }

    [Fact]
    public void NativeSmokeSingleInstanceKeyIsOptInAndProductionKeysAreUnchanged()
    {
        Assert.Equal("--native-smoke-single-instance", NativeSmokeRuntime.SingleInstanceArgument);
        var program = Source("Program.cs");
        var keyCall = program.IndexOf("FindOrRegisterForKey(", StringComparison.Ordinal);
        Assert.True(keyCall >= 0 && program.IndexOf("FindOrRegisterForKey(", keyCall + 1, StringComparison.Ordinal) < 0);
        var smokeStart = program.IndexOf("#if PODWIN_UI_SMOKE", keyCall, StringComparison.Ordinal);
        var qualificationStart = program.IndexOf("#elif PODWIN_QUAL_IMAGE305", smokeStart, StringComparison.Ordinal);
        var directStart = program.IndexOf("#elif PODWIN_DIRECT", qualificationStart, StringComparison.Ordinal);
        var storeStart = program.IndexOf("#else", directStart, StringComparison.Ordinal);
        var endIf = program.IndexOf("#endif", storeStart, StringComparison.Ordinal);
        Assert.True(smokeStart > keyCall && qualificationStart > smokeStart &&
            directStart > qualificationStart && storeStart > directStart && endIf > storeStart);

        // The opt-in argument and both smoke keys live only in the bounded smoke segment.
        var smoke = program[smokeStart..directStart];
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(program, "PodWin\\.NativeSmoke\\.SingleInstance"));
        Assert.Contains("Environment.GetCommandLineArgs().Contains(NativeSmokeRuntime.SingleInstanceArgument, StringComparer.Ordinal)", smoke);
        Assert.Contains("\"PodWin.NativeSmoke.SingleInstance\"", smoke);
        Assert.Contains("$\"PodWin.NativeSmoke.{Environment.ProcessId}\"", smoke);
        Assert.True(smoke.IndexOf("SingleInstanceArgument", StringComparison.Ordinal)
            < smoke.IndexOf("\"PodWin.NativeSmoke.SingleInstance\"", StringComparison.Ordinal));
        Assert.True(smoke.IndexOf("\"PodWin.NativeSmoke.SingleInstance\"", StringComparison.Ordinal)
            < smoke.IndexOf("$\"PodWin.NativeSmoke.{Environment.ProcessId}\"", StringComparison.Ordinal));

        var qualificationBody = program[(qualificationStart + "#elif PODWIN_QUAL_IMAGE305".Length)..directStart].Trim();
        Assert.Equal("Qualification92SessionAdmission.SingleInstanceKey", qualificationBody);

        // Production branches keep their fixed keys and never reference the smoke argument.
        var directBody = program[(directStart + "#elif PODWIN_DIRECT".Length)..storeStart].Trim();
        var storeBody = program[(storeStart + "#else".Length)..endIf].Trim();
        Assert.Equal("\"PodWin.Direct\"", directBody);
        Assert.Equal("\"PodWin.Store\"", storeBody);
        Assert.DoesNotContain("SingleInstance", directBody);
        Assert.DoesNotContain("SingleInstance", storeBody);
        Assert.DoesNotContain("SingleInstance", program.Remove(smokeStart, directStart - smokeStart));
    }

    [Fact]
    public void MainRunsOnlyVelopackHooksBeforeStartApplication()
    {
        var source = Source("Program.cs");
        var main = source.IndexOf("private static void Main()", StringComparison.Ordinal);
        Assert.True(main >= 0, "Program.Main() was not found.");
        var open = source.IndexOf('{', main);
        var depth = 0;
        var close = -1;
        for (var i = open; i < source.Length && close < 0; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) close = i;
        }
        Assert.True(close > open, "Program.Main() has no matching closing brace.");
        var lines = source[(open + 1)..close].Replace("\r\n", "\n")
            .Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
        var fluentCalls = lines.Length >= 5 ? lines[2..^2] : [];
        var valid = lines.Length >= 5
            && lines[0] == "#if PODWIN_DIRECT && !PODWIN_UI_SMOKE && !PODWIN_QUAL_IMAGE305"
            && lines[1].StartsWith("Velopack.VelopackApp.Build()", StringComparison.Ordinal)
            && fluentCalls.All(line => line.StartsWith('.'))
            && lines[^3] == ".Run();"
            && lines[^2] == "#endif"
            && lines[^1] == "StartApplication();";
        Assert.True(valid,
            "Main() must contain only the Velopack #if block (Build ... .Run();), #endif, then StartApplication(); " +
            $"found: {string.Join(" | ", lines)}");
        Assert.Matches(@"\[MethodImpl\(MethodImplOptions\.NoInlining\)\]\s*private static void StartApplication\(\)", source);
    }

    private static string Source(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", name));

    [Fact]
    public void NormalCloseAndRestartAwaitProductionLifetimeAndContainerOwnsDisposables()
    {
        var program = Source("Program.cs");
        Assert.DoesNotContain("using var services", program);
        Assert.Contains("services.GetRequiredService<AppServiceLifetime>()", program);
        Assert.Contains("serviceLifetime.DisposeAfterExitAsync()", program);
        var window = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        var lifecycle = SourceTree.Read(@"src\PodWin.App\MainWindow.Lifecycle.cs");
        Assert.Contains("AppWindow.Closing += Window_Closing;", window);
        Assert.Contains("args.Cancel = close.RequestCloseFromWindow();", lifecycle);
        Assert.Contains("ContentDialogPresenter.IsShowing(root)", lifecycle);
        Assert.Contains("ContentDialogPresenter.HideActiveAndWaitAsync(Root.XamlRoot)", lifecycle);
        Assert.DoesNotContain("private void Window_Closing", window);
        Assert.Contains("internal bool RequestCloseFromWindow()", SourceTree.Read(
            @"src\PodWin.App\WindowCloseCoordinator.cs"));
        Assert.Contains("close.MarkClosed();", window);
        Assert.Contains("await serviceLifetime.ShutdownAsync(updateConfirmedTarget, CancellationToken.None);", window);
        Assert.DoesNotContain("navigation.Dispose();", window);
        Assert.DoesNotContain("\n                Dispose();", window);
    }

    [Fact]
    public void MainWindowCloseBusyClearPointsNotifyIdleInEveryTransition()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var presenter = SourceTree.Read(
            @"src\PodWin.App\Shell\SessionFlyoutPresenter.cs").ReplaceLineEndings("\n");

        Assert.Equal(2, Regex.Count(window, @"close\.NotifyIdle\(\);"));
        var updateCall =
            "            if (args.PropertyName == nameof(DirectUpdates.UpdateViewModel.IsBusy) && !closing)\n" +
            "            {\n" +
            "                UpdateControls();\n" +
            "                close.NotifyIdle();\n" +
            "            }";
        var inventoryCall =
            "        finally\n" +
            "        {\n" +
            "            busy = false;\n" +
            "            if (!closing)\n" +
            "                UpdateControls();\n" +
            "            close.NotifyIdle();\n" +
            "        }";
        var sessionCall =
            "        if (args.PropertyName == nameof(SessionLaunchFlowViewModel.IsBusy) && !sessionFlow.IsBusy)\n" +
            "        {\n" +
            "            _ = RefreshRetainedSessionAsync(callbacks.LifetimeToken);\n" +
            "            callbacks.NotifyCloseIdle();\n" +
            "        }";

        Assert.Contains(updateCall, window);
        Assert.Contains(inventoryCall, window);
        Assert.Contains(sessionCall, presenter);
        Assert.Contains("close.NotifyIdle", window);
        var updateIndex = window.IndexOf(updateCall, StringComparison.Ordinal);
        var inventoryIndex = window.IndexOf(inventoryCall, StringComparison.Ordinal);
        Assert.True(updateIndex >= 0 && inventoryIndex > updateIndex,
            "MainWindow must resume close state after every update and inventory busy-to-idle transition.");
    }

    [Fact]
    public void MainWindowDisposesItsWindowBoundSessionFlyoutPresenter()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var closed = window[(window.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal))..];
        var dispose = closed.IndexOf("sessionFlyout.Dispose();", StringComparison.Ordinal);
        var cancel = closed.IndexOf("lifetime.Cancel();", StringComparison.Ordinal);

        Assert.True(dispose >= 0 && cancel > dispose,
            "The presenter must detach window event handlers before the window lifetime is canceled.");
    }

    [Fact]
    public void MainWindowCloseConfirmationUnavailableGuardAndNoticeArePinned()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "var root = Root.XamlRoot;\n        if (root is null || ContentDialogPresenter.IsShowing(root))\n            return null;",
            window);
        Assert.Contains(
            "WindowCloseNotice.ConsentUnavailable => (InfoBarSeverity.Error,\n                strings.GetString(\"OwnedSessionExitFailedTitle\"),\n                strings.GetString(\"OwnedSessionExitConsentFailed\")),",
            window);

        var coordinator = SourceTree.Read(@"src\PodWin.App\WindowCloseCoordinator.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "host.ShowNotice(tearingDown\n" +
            "                    ? WindowCloseNotice.Failed\n" +
            "                    : WindowCloseNotice.ConsentUnavailable);",
            coordinator);
        Assert.Contains(
            "host.ShowNotice(accepted is null\n            ? WindowCloseNotice.ConsentUnavailable\n            : WindowCloseNotice.Cleared);",
            coordinator);
        Assert.Contains("DialogClosePending={dialogClosePending}", coordinator);
    }

    [Fact]
    public void DialogHideCallbacksRequireAnAttachedXamlRoot()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs")
            .ReplaceLineEndings("\n");
        var tracker = SourceTree.Read(@"src\PodWin.Presentation\DialogPresentationTracker.cs")
            .ReplaceLineEndings("\n");
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");

        Assert.Contains(
            "post(() =>\n" +
            "            {\n" +
            "                if (isAttached())\n" +
            "                    hide();\n" +
            "            });",
            tracker);
        Assert.Contains(
            "dialog.XamlRoot == xamlRoot &&\n" +
            "        xamlRoot.Content is FrameworkElement content &&\n" +
            "        content.XamlRoot == xamlRoot;",
            presenter);
        Assert.DoesNotContain("dialog.Hide()));", window);
        Assert.Contains(
            "ContentDialogPresenter.RegisterWindowLifecycle(root, () =>\n" +
            "                Root.XamlRoot == root &&\n" +
            "                root.Content is FrameworkElement content &&\n" +
            "                content.XamlRoot == root);",
            window);
        Assert.True(
            presenter.IndexOf("active?.Dispose();", StringComparison.Ordinal) <
            presenter.IndexOf("gate.Exit();", StringComparison.Ordinal));
    }

    [Fact]
    public void AbnormalExitCleanupPinsFailureAndSuccessExitCodeHandling()
    {
        var program = Source("Program.cs").ReplaceLineEndings("\n");

        Assert.Contains(
            "if (!serviceLifetime.DisposeAfterExitAsync().GetAwaiter().GetResult())\n                            Environment.ExitCode = 1;",
            program);
        Assert.Contains("diagnostics.Record(DiagnosticEvent.ShutdownExitCompleted);", program);
        Assert.Contains("diagnostics.Record(DiagnosticEvent.ShutdownFailed, ex.HResult);", program);
        Assert.Contains(
            "Console.Error.WriteLine($\"PodWin shutdown failed (0x{ex.HResult:X8}).\");\n                        Environment.ExitCode = 1;",
            program);
    }

    private static void Before(string source, string first, string second)
    {
        var firstIndex = source.IndexOf(first, StringComparison.Ordinal);
        var secondIndex = source.IndexOf(second, StringComparison.Ordinal);
        Assert.True(firstIndex >= 0 && secondIndex > firstIndex, $"{first} must precede {second}.");
    }
}
