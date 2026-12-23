using System.Net;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class HostPortTests
{
    private static readonly IPAddress other = IPAddress.Parse("192.168.1.5");

    [Fact]
    public void AFreePortStaysAsAskedFor()
    {
        var snapshot = new HostPortSnapshot([80, 443]);

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.AsRequested, 8080), snapshot.Choose(8080));
    }

    [Fact]
    public void APortInUseMovesToTheNextFreeOneAbove()
    {
        var snapshot = new HostPortSnapshot([8080, 8081, 8083]);

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 8082), snapshot.Choose(8080));
    }

    [Fact]
    public void PortsThatTheSameFormAlreadyUsesCountAsTaken()
    {
        var snapshot = new HostPortSnapshot([8080]);

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 8082), snapshot.Choose(8080, alsoTaken: new HashSet<int> { 8081 }));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 8081),
            new HostPortSnapshot([]).Choose(8080, alsoTaken: new HashSet<int> { 8080 }));
    }

    [Fact]
    public void TheSearchStopsTwentyPortsAboveAndSaysWhenNoneIsFree()
    {
        var snapshot = new HostPortSnapshot(Enumerable.Range(8080, 21));

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.NoneFree, 8080), snapshot.Choose(8080));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 8100),
            new HostPortSnapshot(Enumerable.Range(8080, 20)).Choose(8080));
    }

    [Fact]
    public void TheSearchNeverGoesPastTheLastPort()
    {
        var snapshot = new HostPortSnapshot([65534, 65535]);

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.NoneFree, 65534), snapshot.Choose(65534));
    }

    [Fact]
    public void APortListThatWindowsCouldNotReadIsUnknownNeverEmpty()
    {
        var unknown = HostPortSnapshot.Unknown;

        Assert.False(unknown.IsKnown);
        Assert.False(unknown.IsInUse(8080));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Unknown, 8080), unknown.Choose(8080));
        Assert.True(new HostPortSnapshot([]).IsKnown);
    }

    [Fact]
    public void OnlyListenersThatCollideWithLoopbackCountAsInUse()
    {
        var snapshot = HostPortSnapshot.FromEndpoints(
            [
                new IPEndPoint(IPAddress.Any, 1001), new IPEndPoint(IPAddress.Loopback, 1002),
                new IPEndPoint(IPAddress.IPv6Any, 1003), new IPEndPoint(other, 1004), new IPEndPoint(IPAddress.IPv6Loopback, 1005)
            ],
            [new IPEndPoint(IPAddress.Loopback, 2001), new IPEndPoint(other, 2002)]);

        foreach (var port in new[] { 1001, 1002, 1003, 2001 })
            Assert.True(snapshot.IsInUse(port));
        foreach (var port in new[] { 1004, 1005, 2002, 3000 })
            Assert.False(snapshot.IsInUse(port));
    }

    [Fact]
    public void TheWindowsReaderLivesInTheAppAndOnlyReadsTheTableOfWindows()
    {
        var reader = SourceTree.Read(@"src\PodWin.App\WindowsHostPortReader.cs");

        Assert.Contains("properties.GetActiveTcpListeners()", reader, StringComparison.Ordinal);
        Assert.Contains("HostPortSnapshot.Unknown", reader, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "new TcpListener", ".Listen(", ".Bind(", "new Socket" })
            Assert.DoesNotContain(forbidden, reader, StringComparison.Ordinal);
        Assert.Matches(@"<Compile Remove=""WindowsHostPortReader\.cs"" />", SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"));
    }
}
