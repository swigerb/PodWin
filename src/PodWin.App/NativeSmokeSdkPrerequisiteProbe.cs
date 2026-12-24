using PodWin.Core;

namespace PodWin.App;

// Explicit fake used only by the PODWIN_UI_SMOKE composition. It reads nothing from the host or the SDK and
// proves UI wiring only; it is never evidence of real-host or native-runtime qualification.
internal sealed class NativeSmokeSdkPrerequisiteProbe : ISdkPrerequisiteProbe
{
    // Equals the smoke "wslc info" client version in NativeSmokeRuntime.
    internal const string RuntimeVersion = "3.0.4";
    internal const string SdkPackageVersion = WslcSdk.PackageVersion;
    internal const int QualifiedWindowsBuild = 26300;
    internal const RuntimeArchitecture QualifiedArchitecture = RuntimeArchitecture.X64;

    public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new SdkPrerequisiteSnapshot(
            NativeSmokeRuntime.Instance.IsListing ? NativeSmokeRuntime.ListingWslcVersion : RuntimeVersion, []));
}
