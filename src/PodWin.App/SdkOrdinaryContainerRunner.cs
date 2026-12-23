using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

internal sealed class SdkOrdinaryRunNativeSession : IOrdinaryRunNativeSession
{
    private readonly Session session;
    private readonly Func<bool> isCapabilityAvailable;

    public SdkOrdinaryRunNativeSession(
        Session session,
        Func<bool> isCapabilityAvailable)
    {
        this.session = session;
        this.isCapabilityAvailable = isCapabilityAvailable;
    }

    public bool IsCapabilityAvailable()
    {
        try
        {
            return isCapabilityAvailable();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    public IReadOnlyList<OrdinaryNativeImage> ListImages() =>
        InvokeNative<IReadOnlyList<OrdinaryNativeImage>>(() =>
        [
            // The executor records ListImages failures as Refused/Unclassified.
            // Re-labeling that S2 result is outside this adapter slice.
            .. session.GetImages().Select(image =>
                new OrdinaryNativeImage(
                    image.Name,
                    Convert.ToHexString(image.Sha256.ToArray()).ToLowerInvariant()))
        ]);

    /// <summary>Opens a container that the command line route created, so the SDK can start and watch it.</summary>
    public IOrdinaryRunNativeContainer Open(string containerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerId);

        return InvokeNative<IOrdinaryRunNativeContainer>(() =>
            new SdkOrdinaryRunNativeContainer(session.OpenContainer(containerId, ProcessOutputMode.Discard)));
    }

    public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        return InvokeNative(() =>
        {
            var settings = SdkOrdinaryContainerSettings.Build(spec);
            return new SdkOrdinaryRunNativeContainer(session.CreateContainer(settings));
        });
    }

    private static T InvokeNative<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (OrdinaryRunNativeException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw NativeException(exception);
        }
    }

    private static OrdinaryRunNativeException NativeException(Exception exception) =>
        new(OrdinaryContainerRunFailure.Unclassified, exception.HResult);
}

internal sealed class SdkOrdinaryRunNativeContainer : IOrdinaryRunNativeContainer
{
    private readonly Container container;

    public SdkOrdinaryRunNativeContainer(Container container) =>
        this.container = container;

    public string Id => InvokeNative(() => container.Id);

    public void Start() => InvokeNative(container.Start);

    public OrdinaryNativeObservation Observe() =>
        InvokeNative(() =>
        {
            var state = container.State;
            return state switch
            {
                ContainerState.Created =>
                    new OrdinaryNativeObservation(OrdinaryNativeState.Created, null),
                ContainerState.Running =>
                    new OrdinaryNativeObservation(OrdinaryNativeState.Running, null),
                ContainerState.Exited =>
                    new OrdinaryNativeObservation(
                        OrdinaryNativeState.Exited,
                        container.InitProcess.ExitCode),
                ContainerState.Deleted =>
                    new OrdinaryNativeObservation(OrdinaryNativeState.Deleted, null),
                _ => new OrdinaryNativeObservation(OrdinaryNativeState.Unknown, null)
            };
        });

    public void Dispose() => InvokeNative(container.Dispose);

    private static void InvokeNative(Action operation)
    {
        try
        {
            operation();
        }
        catch (OrdinaryRunNativeException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw NativeException(exception);
        }
    }

    private static T InvokeNative<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (OrdinaryRunNativeException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw NativeException(exception);
        }
    }

    private static OrdinaryRunNativeException NativeException(Exception exception) =>
        new(OrdinaryContainerRunFailure.Unclassified, exception.HResult);
}
