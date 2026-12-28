using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SettingsRetentionWiringTests
{
    private static string Source(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", name));

    [Fact]
    public void MigratingStoreIsOnlyCreatedInTheNonSmokeBranchFromTheLegacyDirectory()
    {
        var source = Source("AppServices.cs").Replace("\r\n", "\n");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"new MigratingSettingsStore\("));
        var create = source.IndexOf("internal static ServiceProvider Create(", StringComparison.Ordinal);
        var smoke = source.IndexOf("#if PODWIN_UI_SMOKE", create, StringComparison.Ordinal);
        var otherwise = source.IndexOf("#else", smoke, StringComparison.Ordinal);
        var end = source.IndexOf("#endif", otherwise, StringComparison.Ordinal);
        var wrap = source.IndexOf("new MigratingSettingsStore(", StringComparison.Ordinal);
        Assert.True(otherwise < wrap && wrap < end, "The migrating store must live in the non-smoke branch.");
        Assert.Contains("storagePaths.LegacySettingsDirectory is { } legacy", source);
        Assert.Contains("LegacySettingsMigration.RunAsync(legacy, storagePaths.SettingsDirectory, ct)", source);
        Assert.Contains("new JsonSettingsStore(storagePaths.SettingsDirectory)", source);
    }

    [Fact]
    public async Task MigrationRunsBeforeTheFirstLoadAndSave()
    {
        var events = new List<string>();
        var store = new MigratingSettingsStore(new RecordingStore(events), _ =>
        {
            events.Add("migrate");
            return Task.FromResult(new SettingsMigrationResult(SettingsMigrationOutcome.NoLegacy));
        });

        await store.LoadAsync(CancellationToken.None);
        await store.SaveAsync(new AppSettings(), CancellationToken.None);

        Assert.Equal(["migrate", "load", "save"], events);
    }

    [Fact]
    public void UninstallChainKeepsExactlyOneCallback()
    {
        var program = Source("Program.cs");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(program, @"\.On\w+\("));
        Assert.Contains(".OnBeforeUninstallFastCallback(static _ => RemoveOwnedStartupValue())", program);
        Assert.DoesNotContain("LegacySettingsMigration", program);
        Assert.DoesNotContain("PodWin.Settings.Direct", program);
    }

    [Fact]
    public void DiagnosticEventOrdinalsAreAppendOnly()
    {
        Assert.Equal(
            [
                "DiscoveryCompleted", "DiscoveryFailed", "UiCrash", "ProcessCrash", "StartupCrash", "ShutdownFailed",
                "SandboxNotificationFailed", "SandboxExpiryFailed", "SandboxExecutionFailed", "PlacementSaveFailed",
                "SettingsMigrationFailed", "SettingsMigrationSkipped",
                "ShutdownRequested", "ShutdownDeferredBusy", "ShutdownResumed", "ShutdownDeclined",
                "ShutdownConsentUnavailable", "ShutdownTeardownStarted", "ShutdownSandboxesClosed",
                "ShutdownOwnerPhaseCompleted", "ShutdownServicesDisposed", "ShutdownServicesTimedOut",
                "ShutdownWindowClosed", "ShutdownExitCompleted",
                "SandboxStorageInventoryFailed", "SandboxStorageRemoved",
                "SandboxStorageRemovalIncomplete", "SandboxStorageRemovalFailed",
                "SessionCreateRefused", "SessionVmUnavailable", "AgentSandboxCreateFailed",
                "AgentSandboxNetworkPolicyNarrowed", "AgentSandboxNetworkPolicyRejected",
                "ShellOpened", "ShellEnded", "ShellNotFound", "ShellStartFailed", "ShellConnectionLost", "ShellNoBroker",
                "ShellTerminalNotStarted", "ShellElevationDiffers", "ShellRefused", "ShellDeclined", "ShellCancelled",
                "ShellAbandoned", "ShellUnavailable",
                "ContainerCopyFromCompleted", "ContainerCopyFromRefused", "ContainerCopyFromFailed",
                "ContainerCopyFromCanceled", "ContainerCopyToCompleted", "ContainerCopyToRefused",
                "ContainerCopyToFailed", "ContainerCopyToCanceled",
                "ContainerRunRefused", "ContainerRunImageCheckFailed", "ContainerRunSettingsRefused", "ContainerRunCreateFailed",
                "ContainerRunCreateUnknown", "ContainerRunStartFailed", "ContainerRunStateUnknown", "ContainerRunExitedQuickly"
            ],
            Enum.GetNames<DiagnosticEvent>());
        Assert.Equal(9, (int)DiagnosticEvent.PlacementSaveFailed);
        Assert.Equal(10, (int)DiagnosticEvent.SettingsMigrationFailed);
        Assert.Equal(11, (int)DiagnosticEvent.SettingsMigrationSkipped);
        Assert.Equal(12, (int)DiagnosticEvent.ShutdownRequested);
        Assert.Equal(23, (int)DiagnosticEvent.ShutdownExitCompleted);
        Assert.Equal(24, (int)DiagnosticEvent.SandboxStorageInventoryFailed);
        Assert.Equal(27, (int)DiagnosticEvent.SandboxStorageRemovalFailed);
        Assert.Equal(28, (int)DiagnosticEvent.SessionCreateRefused);
        Assert.Equal(29, (int)DiagnosticEvent.SessionVmUnavailable);
        Assert.Equal(30, (int)DiagnosticEvent.AgentSandboxCreateFailed);
        Assert.Equal(31, (int)DiagnosticEvent.AgentSandboxNetworkPolicyNarrowed);
        Assert.Equal(32, (int)DiagnosticEvent.AgentSandboxNetworkPolicyRejected);
        Assert.Equal(33, (int)DiagnosticEvent.ShellOpened);
        Assert.Equal(45, (int)DiagnosticEvent.ShellUnavailable);
        Assert.Equal(46, (int)DiagnosticEvent.ContainerCopyFromCompleted);
        Assert.Equal(53, (int)DiagnosticEvent.ContainerCopyToCanceled);
        Assert.Equal(54, (int)DiagnosticEvent.ContainerRunRefused);
        Assert.Equal(61, (int)DiagnosticEvent.ContainerRunExitedQuickly);
    }

    [Theory]
    [InlineData(DiagnosticEvent.SettingsMigrationFailed)]
    [InlineData(DiagnosticEvent.SettingsMigrationSkipped)]
    public void MigrationDiagnosticsRecordOnlyEventNameAndCode(DiagnosticEvent operation)
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWin-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var diagnostics = new LocalDiagnostics(directory);
            Assert.True(diagnostics.Record(operation, -5));
            var line = File.ReadAllText(Path.Combine(directory, "diagnostics.log"));
            Assert.EndsWith($" {operation} HResult=-5\n", line);
            Assert.DoesNotContain("PodWin", line.Replace("PodWin-diag-", ""));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    private sealed class RecordingStore(List<string> events) : ISettingsStore
    {
        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
        {
            events.Add("load");
            return Task.FromResult(new SettingsLoadResult(new AppSettings()));
        }

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        {
            events.Add("save");
            return Task.CompletedTask;
        }
    }
}
