using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

internal sealed class SdkPrerequisiteProbe : ISdkPrerequisiteProbe
{
    public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Pinned 3.0.3 returns IVectorView<Component>, not newer documentation's ComponentFlags.
        var missing = WslcService.GetMissingComponents().Select(component => component switch
        {
            Component.VirtualMachinePlatform => RuntimeComponent.VirtualMachinePlatform,
            Component.WslPackage => RuntimeComponent.WslPackage,
            Component.SdkNeedsUpdate => RuntimeComponent.SdkNeedsUpdate,
            _ => RuntimeComponent.Unknown
        }).ToArray();
        if (missing.Length != 0)
            return new SdkPrerequisiteSnapshot("", Array.AsReadOnly(missing));
        var version = WslcService.GetVersion();
        return new SdkPrerequisiteSnapshot($"{version.Major}.{version.Minor}.{version.Revision}", Array.AsReadOnly(missing));
    }, cancellationToken);
}
