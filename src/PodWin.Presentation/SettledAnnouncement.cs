namespace PodWin.Presentation;

/// <summary>
/// Decides whether a message is worth announcing after the user pauses. The same message is announced once, and again
/// only after it was cleared or replaced.
/// </summary>
public sealed class SettledAnnouncement(string alreadyKnown = "")
{
    private string last = alreadyKnown;

    public bool IsNew(string message)
    {
        var isNew = message.Length > 0 && message != last;
        last = message;
        return isNew;
    }
}
