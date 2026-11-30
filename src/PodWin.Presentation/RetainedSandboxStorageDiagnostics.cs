using PodWin.Core;

namespace PodWin.Presentation;

public sealed class RetainedSandboxStorageDiagnostics(LocalDiagnostics diagnostics)
    : IRetainedSandboxStorageReporter
{
    public void Report(RetainedSandboxStorageEvent storageEvent, int? errorCode) =>
        diagnostics.Record(storageEvent switch
        {
            RetainedSandboxStorageEvent.InventoryFailed => DiagnosticEvent.SandboxStorageInventoryFailed,
            RetainedSandboxStorageEvent.Removed => DiagnosticEvent.SandboxStorageRemoved,
            RetainedSandboxStorageEvent.RemovalIncomplete => DiagnosticEvent.SandboxStorageRemovalIncomplete,
            RetainedSandboxStorageEvent.RemovalFailed => DiagnosticEvent.SandboxStorageRemovalFailed,
            _ => throw new ArgumentOutOfRangeException(nameof(storageEvent), storageEvent, null)
        }, errorCode);
}
