using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PodWin.Core;

namespace PodWin.App.AgentSandboxes;

internal sealed class SystemEgressResolver : IEgressResolver
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(
        string host,
        CancellationToken token) =>
        await Dns
            .GetHostAddressesAsync(
                host,
                AddressFamily.Unspecified,
                token)
            .ConfigureAwait(false);
}

internal sealed class SocketEgressConnector : IEgressConnector
{
    public async Task<Stream> ConnectAsync(
        IPEndPoint endpoint,
        CancellationToken token)
    {
        var socket = new Socket(
            endpoint.AddressFamily,
            SocketType.Stream,
            ProtocolType.Tcp)
        {
            NoDelay = true
        };
        try
        {
            await socket
                .ConnectAsync(endpoint, token)
                .ConfigureAwait(false);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

internal sealed class SystemLocalAddressSource :
    ILocalAddressSource
{
    public IReadOnlyCollection<IPAddress> GetLocalAddresses() =>
        NetworkInterface
            .GetAllNetworkInterfaces()
            .SelectMany(
                item => item
                    .GetIPProperties()
                    .UnicastAddresses)
            .Select(item => item.Address)
            .ToArray();
}
