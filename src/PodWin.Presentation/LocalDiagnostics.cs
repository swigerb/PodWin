using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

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
    ContainerCopyFromCompleted = 33,
    ContainerCopyFromRefused = 34,
    ContainerCopyFromFailed = 35,
    ContainerCopyFromCanceled = 36,
    ContainerCopyToCompleted = 37,
    ContainerCopyToRefused = 38,
    ContainerCopyToFailed = 39,
    ContainerCopyToCanceled = 40
}

// Redaction by construction: only fixed event names, numeric HRESULTs and counts reach disk.
public sealed class LocalDiagnostics(string? directoryPath) : ILoggerProvider
{
    public const int MaxFileBytes = 256 * 1024;
    public string DirectoryPath { get; } = directoryPath ?? string.Empty;
    private readonly bool isAvailable = !string.IsNullOrWhiteSpace(directoryPath);
    private readonly object gate = new();

    /// <param name="files">A number of files, for a copy. Never a name.</param>
    /// <param name="bytes">A number of bytes, for a copy. Never a path.</param>
    public bool Record(DiagnosticEvent operation, int? hresult = null, long? files = null, long? bytes = null)
    {
        if (!Enum.IsDefined(operation))
            return false;
        if (!isAvailable)
            return false;
        var counts = (files is { } fileCount ? $" Files={fileCount.ToString(CultureInfo.InvariantCulture)}" : "") +
            (bytes is { } byteCount ? $" Bytes={byteCount.ToString(CultureInfo.InvariantCulture)}" : "");
        var line = $"{DateTimeOffset.UtcNow:O} {operation} HResult={hresult?.ToString(CultureInfo.InvariantCulture) ?? "none"}{counts}\n";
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
            owner.Record(operation.Value, hresult);
        }
    }
}
