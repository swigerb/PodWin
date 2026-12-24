using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

// Real picker owned by the main window. NativeSmoke builds exclude this file and use a fake that never shows a dialog.
internal sealed class WindowImageArchivePicker(Func<WindowId> windowId) : IImageArchivePicker
{
    public async Task<ImageArchivePick?> PickAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FileOpenPicker(windowId());
        // A tar archive, or one that gzip packed (.tar.gz ends in .gz). A file that is not an image archive is refused by the check.
        picker.FileTypeFilter.Add(".tar");
        picker.FileTypeFilter.Add(".gz");
        picker.FileTypeFilter.Add(".tgz");
        PickFileResult? result = await picker.PickSingleFileAsync();
        if (string.IsNullOrEmpty(result?.Path))
            return null;
        cancellationToken.ThrowIfCancellationRequested();
        // Reject shares before asking the file system for size. Only metadata is needed for consent.
        if (!StoreImageLoadStaging.IsLocalTarPath(result.Path))
            return new ImageArchivePick("", "", 0);
        var info = new FileInfo(result.Path);
        return new ImageArchivePick(result.Path, info.Name,
            info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) ? info.Length : 0);
    }
}
