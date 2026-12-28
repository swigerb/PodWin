using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using PodWin.Presentation.Logging;

namespace PodWin.Presentation;

public enum DiagnosticEvent
{
    DiscoveryCompleted = 0,
    DiscoveryFailed = 1,
    UiCrash = 2,
    ProcessCrash = 3,
    StartupCrash = 4,
    ShutdownFailed = 5,
    SandboxNotificationFailed = 6,
    SandboxExpiryFailed = 7,
    SandboxExecutionFailed = 8,
    PlacementSaveFailed = 9,
    SettingsMigrationFailed = 10,
    SettingsMigrationSkipped = 11,
    ShutdownRequested = 12,
    ShutdownDeferredBusy = 13,
    ShutdownResumed = 14,
    ShutdownDeclined = 15,
    ShutdownConsentUnavailable = 16,
    ShutdownTeardownStarted = 17,
    ShutdownSandboxesClosed = 18,
    ShutdownOwnerPhaseCompleted = 19,
    ShutdownServicesDisposed = 20,
    ShutdownServicesTimedOut = 21,
    ShutdownWindowClosed = 22,
    ShutdownExitCompleted = 23,
    SandboxStorageInventoryFailed = 24,
    SandboxStorageRemoved = 25,
    SandboxStorageRemovalIncomplete = 26,
    SandboxStorageRemovalFailed = 27,
    SessionCreateRefused = 28,
    SessionVmUnavailable = 29,
    AgentSandboxCreateFailed = 30,
    AgentSandboxNetworkPolicyNarrowed = 31,
    AgentSandboxNetworkPolicyRejected = 32,
    // Open shell (#338): one event per state of a shell launch. The number is the reason of the state, never a name or a path.
    ShellOpened = 33,
    ShellEnded = 34,
    ShellNotFound = 35,
    ShellStartFailed = 36,
    ShellConnectionLost = 37,
    ShellNoBroker = 38,
    ShellTerminalNotStarted = 39,
    ShellElevationDiffers = 40,
    ShellRefused = 41,
    ShellDeclined = 42,
    ShellCancelled = 43,
    ShellAbandoned = 44,
    ShellUnavailable = 45,
    ContainerCopyFromCompleted = 46,
    ContainerCopyFromRefused = 47,
    ContainerCopyFromFailed = 48,
    ContainerCopyFromCanceled = 49,
    ContainerCopyToCompleted = 50,
    ContainerCopyToRefused = 51,
    ContainerCopyToFailed = 52,
    ContainerCopyToCanceled = 53,
    // Run (#357): one event per step that a Run can fail at. See ContainerRunDiagnostics.
    ContainerRunRefused = 54,
    ContainerRunImageCheckFailed = 55,
    ContainerRunSettingsRefused = 56,
    ContainerRunCreateFailed = 57,
    ContainerRunCreateUnknown = 58,
    ContainerRunStartFailed = 59,
    ContainerRunStateUnknown = 60,
    ContainerRunExitedQuickly = 61
}

// Redaction by construction: only fixed event names and numeric HRESULTs reach disk.
public sealed class LocalDiagnostics(string? directoryPath) : ILoggerProvider
{
    public const int MaxFileBytes = 256 * 1024;
    public string DirectoryPath { get; } = directoryPath ?? string.Empty;
    private readonly bool isAvailable = !string.IsNullOrWhiteSpace(directoryPath);
    private readonly object gate = new();

    /// <summary>The fuller local log. Every event that is recorded here also goes there, even when this file can't be written.</summary>
    public PodWinLog? Log { get; init; }

    public bool Record(DiagnosticEvent operation, int? hresult = null)
    {
        if (!Enum.IsDefined(operation))
            return false;
        Log?.Operations.Mirror(operation, hresult);
        return Write(operation, hresult);
    }

    private bool Write(DiagnosticEvent operation, int? hresult)
    {
        if (!isAvailable)
            return false;
        var line = $"{DateTimeOffset.UtcNow:O} {operation} HResult={hresult?.ToString(CultureInfo.InvariantCulture) ?? "none"}\n";
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                using var lease = new FileStream(Path.Combine(DirectoryPath, ".writer.lock"),
                    FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var path = Path.Combine(DirectoryPath, "diagnostics.log");
                if (File.Exists(path) && new FileInfo(path).Length + Encoding.UTF8.GetByteCount(line) > MaxFileBytes)
                {
                    if (File.Exists(path + ".1"))
                        File.Move(path + ".1", path + ".2", true);
                    File.Move(path, path + ".1", true);
                }
                File.AppendAllText(path, line);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Diagnostics must not turn a storage failure into an application failure.
                return false;
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new SafeLogger(this, categoryName);
    public void Dispose() { }

    private sealed class SafeLogger(LocalDiagnostics owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) =>
            category == typeof(MainViewModel).FullName && logLevel is LogLevel.Information or LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            DiagnosticEvent? operation = (eventId.Id, logLevel) switch
            {
                (1001, LogLevel.Information) => DiagnosticEvent.DiscoveryCompleted,
                (1002, LogLevel.Warning) => DiagnosticEvent.DiscoveryFailed,
                _ => null
            };
            if (operation is null)
                return;
            int? hresult = null;
            if (state is IEnumerable<KeyValuePair<string, object?>> fields)
                foreach (var field in fields)
                    if (field.Key == "HResult" && field.Value is int value)
                        hresult = value;
            // The same ILogger event reaches the fuller log by itself.
            owner.Write(operation.Value, hresult);
        }
    }
}
