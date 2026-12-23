#if PODWIN_STORE
using System.Runtime.InteropServices;
using PodWin.Presentation;

namespace PodWin.App;

// What the Store build asks Windows about its package. The UI smoke build runs unpackaged and has no package identity,
// so it never calls Package.Current: it reports its assembly version in the same four-part form and its own folder.
internal static class StorePackage
{
    // Major.Minor.Build.Revision, or null when Windows does not report the package.
    internal static string? Version()
    {
#if PODWIN_UI_SMOKE
        return typeof(StorePackage).Assembly.GetName().Version?.ToString();
#else
        try
        {
            var version = Windows.ApplicationModel.Package.Current.Id.Version;
            return AboutVersionFormatter.FromPackageVersion(
                version.Major, version.Minor, version.Build, version.Revision);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (COMException)
        {
            return null;
        }
#endif
    }

    internal static string InstallationDirectory() =>
#if PODWIN_UI_SMOKE
        AppContext.BaseDirectory;
#else
        Windows.ApplicationModel.Package.Current.InstalledLocation.Path;
#endif
}
#endif
