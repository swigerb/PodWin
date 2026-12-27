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
        SdkRunCall.Invoke<IReadOnlyList<OrdinaryNativeImage>>(() =>
        [
            // The executor records ListImages failures as Refused/Unclassified.
            // Re-labeling that S2 result is outside this adapter slice.
            .. session.GetImages().Select(image =>
                new OrdinaryNativeImage(
                    image.Name,
                    Convert.ToHexString(image.Sha256.ToArray()).ToLowerInvariant()))
        ], OrdinaryRunFailureCodes.OnStart);

    /// <summary>Opens a container that the command line route created, so the SDK can start and watch it.</summary>
    public IOrdinaryRunNativeContainer Open(string containerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerId);

        // An opened container always has a first process, which the SDK attaches by itself.
        return SdkRunCall.Invoke(
            () => new SdkOrdinaryRunNativeContainer(
                session.OpenContainer(containerId, ProcessOutputMode.Discard), hasInitProcess: true),
            OrdinaryRunFailureCodes.OnStart);
    }

    public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        // The two steps fail apart: a failure to build the settings can't have created anything, and a failed create may have.
        var settings = SdkRunCall.Invoke(
            () => SdkOrdinaryContainerSettings.Build(spec), static _ => OrdinaryContainerRunFailure.SettingsRefused);
        // Settings without a first process make a container without one, and the SDK has no exit code to give for it.
        return SdkRunCall.Invoke(
            () => new SdkOrdinaryRunNativeContainer(
                session.CreateContainer(settings), hasInitProcess: settings.InitProcess is not null),
            OrdinaryRunFailureCodes.OnCreate);
    }
}

internal sealed class SdkOrdinaryRunNativeContainer : IOrdinaryRunNativeContainer
{
    private readonly Container container;
    private readonly bool hasInitProcess;

    public SdkOrdinaryRunNativeContainer(Container container, bool hasInitProcess)
    {
        this.container = container;
        this.hasInitProcess = hasInitProcess;
    }

    public string Id => SdkRunCall.Invoke(() => container.Id, OrdinaryRunFailureCodes.OnStart);

    public void Start() => SdkRunCall.Invoke(container.Start, OrdinaryRunFailureCodes.OnStart);

    public OrdinaryNativeObservation Observe() =>
        SdkRunCall.Invoke(() => SdkOrdinaryContainerObservation.From(
            container.State, hasInitProcess, () => container.InitProcess.ExitCode), OrdinaryRunFailureCodes.OnStart);

    public void Dispose() => SdkRunCall.Invoke(container.Dispose, OrdinaryRunFailureCodes.OnStart);
}

/// <summary>
/// Runs one SDK call. Its failure becomes a fixed reason and a number. The exception of the SDK stays its cause, and its text goes
/// on only through <see cref="WslcErrorText"/>.
/// </summary>
internal static class SdkRunCall
{
    public static T Invoke<T>(Func<T> operation, Func<int, OrdinaryContainerRunFailure> classify)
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
            throw new OrdinaryRunNativeException(classify(exception.HResult), exception.HResult, exception);
        }
    }

    public static void Invoke(Action operation, Func<int, OrdinaryContainerRunFailure> classify) =>
        Invoke<object?>(
            () =>
            {
                operation();
                return null;
            },
            classify);
}
