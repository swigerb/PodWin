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

    // ---- the answer of a probe: a port that Windows reserves is not a port that a program uses -------------------------------

    private static Func<int, HostPortState> Probe(params (int Port, HostPortState State)[] answers) =>
        port => answers.Where(answer => answer.Port == port).Select(answer => answer.State).FirstOrDefault();

    [Fact]
    public void ThePortsOfTheTableAreInUseAndTheProbeDecidesTheRestWithReservedAsItsOwnAnswer()
    {
        var snapshot = new HostPortSnapshot(
            [8080], Probe((50001, HostPortState.Reserved), (8081, HostPortState.InUse), (9000, HostPortState.Unknown)));

        Assert.Equal(HostPortState.InUse, snapshot.StateOf(8080));
        Assert.Equal(HostPortState.Reserved, snapshot.StateOf(50001));
        Assert.Equal(HostPortState.InUse, snapshot.StateOf(8081));
        Assert.Equal(HostPortState.Unknown, snapshot.StateOf(9000));
        Assert.Equal(HostPortState.Free, snapshot.StateOf(7000));
        Assert.True(snapshot.IsInUse(8081));
        Assert.False(snapshot.IsInUse(50001));
        Assert.False(snapshot.IsInUse(9000));
    }

    [Fact]
    public void ThePortsOfTheTableAreNotProbedAndWithoutAProbeTheTableAloneDecides()
    {
        var probed = new List<int>();
        var snapshot = new HostPortSnapshot([8080], port =>
        {
            probed.Add(port);
            return HostPortState.Free;
        });

        Assert.Equal(HostPortState.InUse, snapshot.StateOf(8080));
        Assert.Empty(probed);
        Assert.Equal(HostPortState.Free, snapshot.StateOf(8081));
        Assert.Equal([8081], probed);
        Assert.Equal(HostPortState.Free, new HostPortSnapshot([8080]).StateOf(8081));
    }

    [Fact]
    public void AnUnreadableTableStaysUnknownWhateverTheProbeWouldSay()
    {
        var snapshot = new HostPortSnapshot(null, _ => HostPortState.Free);

        Assert.False(snapshot.IsKnown);
        Assert.Equal(HostPortState.Unknown, snapshot.StateOf(8080));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Unknown, 8080), snapshot.Choose(8080));
    }

    [Fact]
    public void AProbeThatFailsLeavesThePortUnknownAndNeverCrashes()
    {
        var snapshot = new HostPortSnapshot([], _ => throw new InvalidOperationException("the probe broke"));

        Assert.Equal(HostPortState.Unknown, snapshot.StateOf(8080));
        Assert.False(snapshot.IsInUse(8080));
    }

    [Fact]
    public void TheSearchForTheNextFreePortUsesTheSameAnswerAndSkipsReservedAndUnknownPorts()
    {
        var snapshot = new HostPortSnapshot(
            [50000],
            Probe(
                (50001, HostPortState.Reserved), (50002, HostPortState.Reserved), (50003, HostPortState.Unknown),
                (50004, HostPortState.InUse)));

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 50005), snapshot.Choose(50000));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 50006), snapshot.Choose(50000, alsoTaken: new HashSet<int> { 50005 }));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 50005), snapshot.Choose(50001));
    }

    [Fact]
    public void AReservedRangeWithNothingFreeAboveItIsNoneFree()
    {
        var snapshot = new HostPortSnapshot([], port => port is >= 50000 and <= 50020 ? HostPortState.Reserved : HostPortState.Free);

        Assert.Equal(new HostPortChoice(HostPortChoiceKind.NoneFree, 50000), snapshot.Choose(50000));
        Assert.Equal(new HostPortChoice(HostPortChoiceKind.Moved, 50021), snapshot.Choose(50000, span: 21));
    }

    [Fact]
    public void FromEndpointsKeepsTheProbeForThePortsThatTheTableDoesNotList()
    {
        var snapshot = HostPortSnapshot.FromEndpoints(
            [new IPEndPoint(IPAddress.Loopback, 1002)], [], Probe((1003, HostPortState.Reserved)));

        Assert.Equal(HostPortState.InUse, snapshot.StateOf(1002));
        Assert.Equal(HostPortState.Reserved, snapshot.StateOf(1003));
        Assert.Equal(HostPortState.Free, snapshot.StateOf(1004));
    }

    [Fact]
    public void TheWindowsReaderLivesInTheAppReadsTheTableAndOnlyBindsWithoutEverListening()
    {
        var reader = SourceTree.Read(@"src\PodWin.App\WindowsHostPortReader.cs");

        Assert.Contains("properties.GetActiveTcpListeners()", reader, StringComparison.Ordinal);
        Assert.Contains("HostPortSnapshot.Unknown", reader, StringComparison.Ordinal);
        Assert.Contains("socket.Bind(new IPEndPoint(IPAddress.Loopback, port))", reader, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "new TcpListener", ".Listen(", ".Accept", ".Connect", "IPAddress.Any" })
            Assert.DoesNotContain(forbidden, reader, StringComparison.Ordinal);
        Assert.Matches(@"<Compile Remove=""WindowsHostPortReader\.cs"" />", SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"));
    }
}
