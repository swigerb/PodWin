using System.Net;
using System.Net.Sockets;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

// The reader of the app binds a port on 127.0.0.1 and closes the socket at once. These tests bind port 0, so the system gives
// a port that only the test uses, and they check that port. They never bind, listen on or ask about a port that another program
// might hold, and the reserved answer is tested through the mapping of the error, not by binding a reserved port.
public sealed class WindowsHostPortReaderTests
{
    private static int Hold(out Socket socket)
    {
        socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    [Fact]
    public void APortThatOurOwnSocketHoldsIsInUseAndIsFreeAgainWhenTheSocketIsClosed()
    {
        // Another program could take the closed port in the instant between the two calls, which is rare, so a few tries.
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var port = Hold(out var held);
            HostPortState whileHeld;
            using (held)
                whileHeld = WindowsHostPortReader.Probe(port);

            Assert.Equal(HostPortState.InUse, whileHeld);
            if (WindowsHostPortReader.Probe(port) == HostPortState.Free)
                return;
        }

        Assert.Fail("The port was not free after the socket that held it was closed.");
    }

    [Fact]
    public void ProbingAHeldPortNeverDisturbsItsHolder()
    {
        var port = Hold(out var held);
        using (held)
        {
            Assert.Equal(HostPortState.InUse, WindowsHostPortReader.Probe(port));
            Assert.Equal(HostPortState.InUse, WindowsHostPortReader.Probe(port));

            Assert.True(held.IsBound);
            Assert.Equal(port, ((IPEndPoint)held.LocalEndPoint!).Port);
        }
    }

    [Fact]
    public void TheSnapshotOfTheRealReaderAnswersForThePortThatOnlyOurSocketHoldsThroughTheProbe()
    {
        var snapshot = new WindowsHostPortReader().Read();
        Assert.True(snapshot.IsKnown, "Windows did not list its TCP ports on this PC.");

        var port = Hold(out var held);
        using (held)
            Assert.Equal(HostPortState.InUse, snapshot.StateOf(port));
    }

    [Theory]
    [InlineData(SocketError.AddressAlreadyInUse, HostPortState.InUse)]
    [InlineData(SocketError.AccessDenied, HostPortState.Reserved)]
    [InlineData(SocketError.AddressNotAvailable, HostPortState.Unknown)]
    [InlineData(SocketError.NetworkDown, HostPortState.Unknown)]
    [InlineData(SocketError.SocketError, HostPortState.Unknown)]
    [InlineData(SocketError.Success, HostPortState.Unknown)]
    public void ABindThatFailsIsToldApartByItsErrorAndNeverGuessedFree(SocketError error, HostPortState expected) =>
        Assert.Equal(expected, WindowsHostPortReader.Classify(error));

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(65536)]
    [InlineData(70000)]
    public void APortThatIsNoPortIsUnknownAndNothingIsBound(int port) =>
        Assert.Equal(HostPortState.Unknown, WindowsHostPortReader.Probe(port));
}
