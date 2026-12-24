namespace PodWin.Presentation;

/// <summary>
/// Which keys end the reveal of a message or a result in a form. A message appears because a person typed, so the keys of
/// typing do not end it: not a letter, a digit, Space, Enter, Backspace or Delete, and not Shift, Ctrl or Alt alone. The next
/// key of a person who types may be the one that makes the message appear again, and a reveal that every key ended could end
/// before its message was in view. A key that moves the focus or the view does end it, because WinUI scrolls the view to what
/// the key moves to, and the reveal must not scroll it away again. Those keys are Tab and Shift+Tab, the four arrows (they
/// move through a list or a group of radio buttons, and through a text), Page Up and Page Down, Home and End, and Escape,
/// which closes a list or the dialog.
/// </summary>
/// <remarks>The codes are the Windows virtual-key codes, which are the values of <c>Windows.System.VirtualKey</c>.</remarks>
public static class RevealKeys
{
    public const int Tab = 0x09;
    public const int Escape = 0x1B;
    public const int PageUp = 0x21;
    public const int PageDown = 0x22;
    public const int End = 0x23;
    public const int Home = 0x24;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;

    /// <param name="virtualKey">The Windows virtual-key code of the key that went down.</param>
    public static bool EndsReveal(int virtualKey) =>
        virtualKey is Tab or Escape or PageUp or PageDown or End or Home or Left or Up or Right or Down;
}
