using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

internal sealed class SdkPrerequisiteProbe : ISdkPrerequisiteProbe
{
    public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The SDK returns a list of components. Microsoft's sample shows ComponentFlags, which it does not have.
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
