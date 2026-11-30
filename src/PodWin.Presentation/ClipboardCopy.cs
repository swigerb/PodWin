using System.Runtime.InteropServices;

namespace PodWin.Presentation;

/// <summary>Clipboard write settings that the Windows adapter maps to ClipboardContentOptions.</summary>
public readonly record struct ClipboardWriteOptions(bool IsAllowedInHistory, bool IsRoamable)
{
    /// <summary>Kept out of Windows clipboard history and Cloud Clipboard sync.</summary>
    public static ClipboardWriteOptions Private { get; } = new(IsAllowedInHistory: false, IsRoamable: false);
}

public interface IClipboardTextWriter
{
    /// <summary>Returns false when Windows rejects the clipboard write.</summary>
    bool TrySetText(string text, ClipboardWriteOptions options);
}

public static class ClipboardCopy
{
    // Redacted inspect data still carries labels, mounts, and commands, so every details copy stays private.
    public static ClipboardWriteOptions ForInspect() => ClipboardWriteOptions.Private;

    public static ClipboardWriteOptions ForLogs() => ClipboardWriteOptions.Private;

    /// <summary>Evaluates <paramref name="getText"/> once and never surfaces the text or exception details.</summary>
    public static bool TryCopy(IClipboardTextWriter writer, Func<string> getText, ClipboardWriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(getText);
        try
        {
            return writer.TrySetText(getText(), options);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
