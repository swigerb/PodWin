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
    private int sessionDiskUnknown;

    public bool IsBusy => Volatile.Read(ref active) != 0;

    /// <summary>
    /// True from the first check of a compaction of the PodWin session's disk until it ends, on any page. PodWin has no
    /// session of its own then, and starting one would open the disk that Windows is compacting, so Create session,
    /// Reconnect and Switch to PodWin session wait for the end. A running measurement or a removal doesn't count. When that
    /// compaction ends in a way that PodWin can't tell (<see cref="MarkSessionDiskUnknown"/>), this stays true until
    /// PodWin closes, because nothing proves that Windows has let go of the disk.
    /// </summary>
    public bool IsSessionDiskBeingCompacted =>
        IsSessionDiskUnknown ||
        (Volatile.Read(ref active) != 0 &&
         Volatile.Read(ref kind) == (int)StorageOperationKind.SessionDiskCompaction);

    /// <summary>
    /// True from the moment that a compaction of the PodWin session's disk ended in a way that PodWin couldn't tell, until
    /// PodWin closes. Windows may still work on the disk, so the text says that instead of saying that PodWin compacts it.
    /// </summary>
    public bool IsSessionDiskUnknown => Volatile.Read(ref sessionDiskUnknown) != 0;

    /// <summary>
    /// Keeps <see cref="IsSessionDiskBeingCompacted"/> true until PodWin closes. Nothing lifts it before that, because
    /// nothing in PodWin can find out whether Windows has let go of the disk.
    /// </summary>
    public void MarkSessionDiskUnknown()
    {
        if (Interlocked.Exchange(ref sessionDiskUnknown, 1) == 0)
            Changed?.Invoke(this, EventArgs.Empty);
    }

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
