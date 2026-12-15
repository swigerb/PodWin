using Microsoft.UI.Dispatching;
using PodWin.Presentation;

namespace PodWin.App;

internal sealed class DispatcherRunUiThread(DispatcherQueue queue) : IRunUiThread
{
    public Task<T> InvokeAsync<T>(Func<Task<T>> work)
    {
        if (queue.HasThreadAccess)
            return work();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.TryEnqueue(async () =>
            {
                try
                {
                    completion.TrySetResult(await work());
                }
                catch (OperationCanceledException)
                {
                    completion.TrySetCanceled();
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }))
            completion.TrySetException(new InvalidOperationException("The UI thread is unavailable."));
        return completion.Task;
    }
}
