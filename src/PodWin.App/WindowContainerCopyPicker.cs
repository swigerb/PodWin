using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using PodWin.Presentation;

namespace PodWin.App;

// Real pickers owned by the main window. NativeSmoke builds exclude this file and use a fake that never shows a dialog.
// A picker that can't open is the same as nothing chosen: the dialog still says what is missing, and nothing crashes in
// the click handler that asked.
internal sealed class WindowContainerCopyPicker(Func<WindowId> windowId) : IContainerCopyPicker
{
    public Task<string?> PickTargetFolderAsync(CancellationToken cancellationToken) => PickFolderAsync(cancellationToken);

    public Task<string?> PickSourceFolderAsync(CancellationToken cancellationToken) => PickFolderAsync(cancellationToken);

    public async Task<string?> PickSourceFileAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var picker = new FileOpenPicker(windowId());
            picker.FileTypeFilter.Add("*");
            PickFileResult? result = await picker.PickSingleFileAsync();
            return string.IsNullOrEmpty(result?.Path) ? null : result.Path;
        }
        catch (Exception exception) when (IsPickerFailure(exception))
        {
            return null;
        }
    }

    private async Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var picker = new FolderPicker(windowId());
            PickFolderResult? result = await picker.PickSingleFolderAsync();
            return string.IsNullOrEmpty(result?.Path) ? null : result.Path;
        }
        catch (Exception exception) when (IsPickerFailure(exception))
        {
            return null;
        }
    }

    private static bool IsPickerFailure(Exception exception) =>
        exception is COMException or InvalidOperationException or UnauthorizedAccessException or IOException or ArgumentException;
}
