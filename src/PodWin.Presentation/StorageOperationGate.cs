namespace PodWin.Presentation;

/// <summary>
/// One storage operation at a time. Measuring sizes, selecting retained data, removing it and compacting a disk all work
/// on the same folders, so while one of them runs on any page, the controls of the others are off. The gate is shared by
/// the view models of those pages and is entered only by code that runs on the UI thread.
/// </summary>
public sealed class StorageOperationGate
{
    private int active;

    public bool IsBusy => Volatile.Read(ref active) != 0;

    /// <summary>Raised when the gate is entered or left, so that every page can update its commands.</summary>
    public event EventHandler? Changed;

    /// <summary>Takes the gate, or returns null while another operation holds it. Disposing the result frees the gate.</summary>
    public IDisposable? TryEnter()
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            return null;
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
            Volatile.Write(ref gate.active, 0);
            gate.Changed?.Invoke(gate, EventArgs.Empty);
        }
    }
}
