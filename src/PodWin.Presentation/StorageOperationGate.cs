namespace PodWin.Presentation;

/// <summary>What the operation that holds the storage gate works on.</summary>
public enum StorageOperationKind
{
    /// <summary>Measuring sizes, selecting or removing retained data, or compacting the disk of a retained sandbox.</summary>
    General,

    /// <summary>Compacting the disk of the PodWin session. Nothing may start that session until it ends.</summary>
    SessionDiskCompaction
}

/// <summary>
/// One storage operation at a time. Measuring sizes, selecting retained data, removing it and compacting a disk all work
/// on the same folders, so while one of them runs on any page, the controls of the others are off. The gate is shared by
/// the view models of those pages and is entered only by code that runs on the UI thread.
/// </summary>
public sealed class StorageOperationGate
{
    private int active;
    private int kind;

    public bool IsBusy => Volatile.Read(ref active) != 0;

    /// <summary>
    /// True from the first check of a compaction of the PodWin session's disk until it ends, on any page. PodWin has no
    /// session of its own then, and starting one would open the disk that Windows is compacting, so Create session,
    /// Reconnect and Switch to PodWin session wait for the end. A running measurement or a removal doesn't count.
    /// </summary>
    public bool IsSessionDiskBeingCompacted =>
        Volatile.Read(ref active) != 0 &&
        Volatile.Read(ref kind) == (int)StorageOperationKind.SessionDiskCompaction;

    /// <summary>Raised when the gate is entered or left, so that every page can update its commands.</summary>
    public event EventHandler? Changed;

    /// <summary>Takes the gate, or returns null while another operation holds it. Disposing the result frees the gate.</summary>
    public IDisposable? TryEnter(StorageOperationKind operation = StorageOperationKind.General)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            return null;
        Volatile.Write(ref kind, (int)operation);
        Changed?.Invoke(this, EventArgs.Empty);
        return new Holder(this);
    }

    private sealed class Holder(StorageOperationGate gate) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) != 0)
                return;
            Volatile.Write(ref gate.kind, (int)StorageOperationKind.General);
            Volatile.Write(ref gate.active, 0);
            gate.Changed?.Invoke(gate, EventArgs.Empty);
        }
    }
}
