using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using PodWin.Presentation;

namespace PodWin.App;

// Real picker owned by the main window. NativeSmoke builds exclude this file and use a fake that never shows a dialog. The
// picker only returns a path: the Run form checks the folder like any path that a person types.
internal sealed class WindowRunFolderPicker(Func<WindowId> windowId) : IRunFolderPicker
{
    public async Task<string?> PickAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FolderPicker(windowId());
        PickFolderResult? result = await picker.PickSingleFolderAsync();
        cancellationToken.ThrowIfCancellationRequested();
        return string.IsNullOrEmpty(result?.Path) ? null : result.Path;
    }
}
