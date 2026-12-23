using System.Net.NetworkInformation;
using PodWin.Core;

namespace PodWin.App;

// Asks Windows which TCP ports are in use. It reads the system's own table and never opens a listener to find out. A failed
// read is an unknown list, never an empty one. NativeSmoke builds exclude this file and use a fake.
internal sealed class WindowsHostPortReader : IHostPortReader
{
    public HostPortSnapshot Read()
    {
        try
        {
            var properties = IPGlobalProperties.GetIPGlobalProperties();
            return HostPortSnapshot.FromEndpoints(
                properties.GetActiveTcpListeners(),
                properties.GetActiveTcpConnections().Select(connection => connection.LocalEndPoint));
        }
        catch (Exception exception) when (
            exception is NetworkInformationException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            return HostPortSnapshot.Unknown;
        }
    }
}
