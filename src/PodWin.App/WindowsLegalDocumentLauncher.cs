using System.Runtime.InteropServices;
using PodWin.Presentation;

namespace PodWin.App;

internal sealed class WindowsLegalDocumentLauncher : ILegalDocumentLauncher
{
    public async Task<LegalDocumentLaunchResult> LaunchAsync(
        LegalDocument document,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
#if PODWIN_STORE
            var installationDirectory = Windows.ApplicationModel.Package.Current.InstalledLocation.Path;
#else
            var installationDirectory = AppContext.BaseDirectory;
#endif
            if (!LegalDocumentPathResolver.TryResolve(installationDirectory, document, out var path) ||
                path is null || !File.Exists(path))
                return LegalDocumentLaunchResult.Missing;

            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            cancellationToken.ThrowIfCancellationRequested();
            var launched = await Windows.System.Launcher.LaunchFileAsync(file);
            cancellationToken.ThrowIfCancellationRequested();
            return launched ? LegalDocumentLaunchResult.Opened : LegalDocumentLaunchResult.Failed;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or InvalidOperationException or COMException)
        {
            return LegalDocumentLaunchResult.Failed;
        }
    }
}
