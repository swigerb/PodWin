namespace PodWin.Presentation;

/// <summary>
/// The sentence that says why Create session, Reconnect and Switch to PodWin session are off, and what to do. There are
/// two reasons, and every place that shows the block (the session controls, the setup card, and the notice of a request
/// that still gets through) takes its sentence from here: PodWin compacts the disk of its session, or a compaction of that
/// disk ended in a way that PodWin couldn't tell, so it doesn't know whether Windows still works on the disk.
/// </summary>
public static class SessionStartBlockText
{
    public static string Key(bool diskStateUnknown) =>
        diskStateUnknown ? "SessionLaunchDiskUnknown" : "SessionLaunchDiskCompacting";

    public static string For(IUiStrings strings, bool diskStateUnknown)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return strings.GetString(Key(diskStateUnknown));
    }
}
