using PodWin.Core;
using PodWin.Presentation;
using Windows.System;

namespace PodWin.App;

internal sealed class PublishedPortLinkLauncher : IPortLinkLauncher
{
    public async Task<PortLinkLaunchResult> LaunchAsync(Uri uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!PublishedPortLinkBuilder.IsBrowserLaunchUri(uri))
            return PortLinkLaunchResult.Rejected;

        try
        {
            var operation = Launcher.LaunchUriAsync(uri);
            using var registration = cancellationToken.Register(operation.Cancel);
            var opened = await operation;
            cancellationToken.ThrowIfCancellationRequested();
            return opened ? PortLinkLaunchResult.Opened : PortLinkLaunchResult.Failed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return PortLinkLaunchResult.Failed;
        }
    }
}
