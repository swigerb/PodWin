using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PodWin.Core;

namespace PodWin.App;

// Asks Windows which TCP ports are in use. The table of the system comes first. For a port that it doesn't list, a probe binds
// the port on 127.0.0.1 and closes the socket at once. The probe never listens, so no program can connect to it and Windows
// asks no firewall question. The refusal of the bind tells a port that a program uses from one that Windows doesn't let PodWin
// use: a range that Windows reserves, as Hyper-V and WSL do, or a port that a program holds for itself. A failed read is an
// unknown list, never an empty one. NativeSmoke builds exclude this file and use a fake.
internal sealed class WindowsHostPortReader : IHostPortReader
{
    public HostPortSnapshot Read()
    {
        try
        {
            var properties = IPGlobalProperties.GetIPGlobalProperties();
            return HostPortSnapshot.FromEndpoints(
                properties.GetActiveTcpListeners(),
                properties.GetActiveTcpConnections().Select(connection => connection.LocalEndPoint),
                Probe);
        }
        catch (Exception exception) when (
            exception is NetworkInformationException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            return HostPortSnapshot.Unknown;
        }
    }

    internal static HostPortState Probe(int port)
    {
        if (port is < 1 or > IPEndPoint.MaxPort)
            return HostPortState.Unknown;

        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return HostPortState.Free;
        }
        catch (SocketException exception)
        {
            return Classify(exception.SocketErrorCode);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or PlatformNotSupportedException)
        {
            return HostPortState.Unknown;
        }
    }

    // Access denied is how Windows refuses a bind to a port in a range that it reserves, and to a port that another program or
    // account holds exclusively. The state is called Reserved, and the text says "reserved or held by another program", because
    // the bind can't tell the two apart. Any other failure says nothing about the port, so it is never read as free.
    internal static HostPortState Classify(SocketError error) => error switch
    {
        SocketError.AddressAlreadyInUse => HostPortState.InUse,
        SocketError.AccessDenied => HostPortState.Reserved,
        _ => HostPortState.Unknown
    };
}
