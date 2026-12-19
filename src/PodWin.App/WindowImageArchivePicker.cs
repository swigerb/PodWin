using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using PodWin.Presentation;

namespace PodWin.App;

// Real picker owned by the main window. NativeSmoke builds exclude this file and use a fake that never shows a dialog.
internal sealed class WindowImageArchivePicker(Func<WindowId> windowId) : IImageArchivePicker
{
    public async Task<ImageArchivePick?> PickAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FileOpenPicker(windowId());
        picker.FileTypeFilter.Add(".tar");
        PickFileResult? result = await picker.PickSingleFileAsync();
        if (string.IsNullOrEmpty(result?.Path))
            return null;
        // Only the name and size reach the UI; the file is not opened here.
        var info = new FileInfo(result.Path);
        return new ImageArchivePick(result.Path, info.Name, info.Exists ? info.Length : 0);
    }
}
