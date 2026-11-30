using PodWin.Presentation;
using Windows.ApplicationModel.DataTransfer;

namespace PodWin.App;

internal sealed class WindowsClipboardWriter : IClipboardTextWriter
{
    private WindowsClipboardWriter()
    {
    }

    public static WindowsClipboardWriter Instance { get; } = new();

    public bool TrySetText(string text, ClipboardWriteOptions options)
    {
        var data = new DataPackage();
        data.SetText(text);
        return Clipboard.SetContentWithOptions(data, new ClipboardContentOptions
        {
            IsAllowedInHistory = options.IsAllowedInHistory,
            IsRoamable = options.IsRoamable,
        });
    }
}
