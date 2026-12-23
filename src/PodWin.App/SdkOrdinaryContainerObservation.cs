using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

/// <summary>
/// What the Run reports about a container that it started. A test feeds it every state of the SDK with stand-ins for the SDK
/// types, because the SDK throws when it is asked for something that a container does not have.
/// </summary>
internal static class SdkOrdinaryContainerObservation
{
    public static OrdinaryNativeObservation From(ContainerState state, bool hasInitProcess, Func<int> readExitCode)
    {
        ArgumentNullException.ThrowIfNull(readExitCode);

        return state switch
        {
            ContainerState.Created => new OrdinaryNativeObservation(OrdinaryNativeState.Created, null),
            ContainerState.Running => new OrdinaryNativeObservation(OrdinaryNativeState.Running, null),
            // A container that was created without a first process, such as an image that has its own command and gets no
            // arguments, values or working directory, has no exit code to read, and the SDK throws if it is asked for it. The
            // state is known and the code is not, so the Run reports an exit without a code and not an unknown state.
            ContainerState.Exited => new OrdinaryNativeObservation(
                OrdinaryNativeState.Exited, hasInitProcess ? readExitCode() : null),
            ContainerState.Deleted => new OrdinaryNativeObservation(OrdinaryNativeState.Deleted, null),
            _ => new OrdinaryNativeObservation(OrdinaryNativeState.Unknown, null)
        };
    }
}
