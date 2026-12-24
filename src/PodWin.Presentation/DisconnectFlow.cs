namespace PodWin.Presentation;

/// <summary>
/// The one decision of Disconnect. Without a question it disconnects at once. With one, only a yes disconnects: Cancel, Esc and
/// a window that closes while the question is open leave PodWin connected.
/// </summary>
public static class DisconnectFlow
{
    /// <param name="question">The question, or null when there is nothing to ask. It ends with true for the primary button.</param>
    /// <param name="disconnect">Closes PodWin's connection. It runs on the caller's context, at most once, and never before a yes.</param>
    /// <returns>
    /// A task that ends after the answer and the disconnection. It is complete at once when there was no question, and a
    /// question that fails or is canceled ends it the same way, with nothing disconnected.
    /// </returns>
    public static Task RunAsync(Task<bool>? question, Action disconnect)
    {
        ArgumentNullException.ThrowIfNull(disconnect);
        if (question is null)
        {
            disconnect();
            return Task.CompletedTask;
        }
        return DisconnectAfterAnswerAsync(question, disconnect);
    }

    // No ConfigureAwait: disconnecting changes what the window shows, so it continues where the question was asked.
    private static async Task DisconnectAfterAnswerAsync(Task<bool> question, Action disconnect)
    {
        if (await question)
            disconnect();
    }
}
