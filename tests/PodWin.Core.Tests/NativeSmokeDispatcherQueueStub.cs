namespace Microsoft.UI.Dispatching;

internal sealed class DispatcherQueue
{
    private readonly bool available;
    private DispatcherQueue() => available = false;
    internal static DispatcherQueue? GetForCurrentThread() => null;
    internal bool TryEnqueue(Action action)
    {
        _ = action;
        return available;
    }
}
