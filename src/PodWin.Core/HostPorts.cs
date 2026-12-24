using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;

namespace PodWin.Core;

public enum HostPortChoiceKind
{
    /// <summary>The port is free, so it stays as it was asked for.</summary>
    AsRequested,
    /// <summary>The port is in use, and <see cref="HostPortChoice.Port"/> is the next free one above it.</summary>
    Moved,
    /// <summary>The port and every one that was tried above it are in use.</summary>
    NoneFree,
    /// <summary>Windows could not say which ports are in use, so nothing is known.</summary>
    Unknown
}

public readonly record struct HostPortChoice(HostPortChoiceKind Kind, int Port);

/// <summary>What is known about one host port on 127.0.0.1.</summary>
public enum HostPortState
{
    /// <summary>Nothing uses the port, and a socket can bind it.</summary>
    Free,
    /// <summary>A program uses the port: Windows lists it, or a bind finds it taken.</summary>
    InUse,
    /// <summary>
    /// Windows doesn't let PodWin bind the port: it is in a range that Windows reserves, as Hyper-V and WSL do, or another
    /// program holds it for itself. The bind is refused with "access denied".
    /// </summary>
    Reserved,
    /// <summary>Nothing could be learned about this port.</summary>
    Unknown
}

/// <summary>
/// The TCP ports that Windows reports as in use on this PC, or nothing when it couldn't report them. A failed read is
/// never an empty list. The table of Windows comes first. For a port that it doesn't list, a probe may answer by trying to
/// bind the port on 127.0.0.1 without listening, which tells a port that is in use from one that Windows doesn't let PodWin
/// use. A probe answers once for each port: the snapshot remembers the answer, so the form can validate as often as it
/// likes without binding the port each time. A new read asks again.
/// </summary>
public sealed class HostPortSnapshot
{
    public const int DefaultSearchSpan = 20;

    private readonly ImmutableHashSet<int>? inUse;
    private readonly Func<int, HostPortState>? probe;
    private readonly Dictionary<int, HostPortState> answers = [];

    public HostPortSnapshot(IEnumerable<int>? inUse, Func<int, HostPortState>? probe = null)
    {
        this.inUse = inUse?.ToImmutableHashSet();
        this.probe = probe;
    }

    public static HostPortSnapshot Unknown { get; } = new(null);

    /// <summary>True when Windows listed its ports. Without that list, no port is known to be free.</summary>
    public bool IsKnown => inUse is not null;

    /// <summary>True when a program uses the port. A port that Windows doesn't let PodWin use is not in use: see <see cref="StateOf"/>.</summary>
    public bool IsInUse(int port) => StateOf(port) == HostPortState.InUse;

    /// <summary>
    /// Unknown when Windows couldn't list its ports, whatever a probe could say. In use when the table lists the port.
    /// Otherwise the answer of the probe, or free when there is none. A probe that fails leaves the port unknown. The
    /// probe is asked once for each port, and its answer, a failure too, is kept for the life of the snapshot.
    /// </summary>
    public HostPortState StateOf(int port)
    {
        if (inUse is null)
            return HostPortState.Unknown;
        if (inUse.Contains(port))
            return HostPortState.InUse;
        if (probe is null)
            return HostPortState.Free;

        lock (answers)
        {
            if (!answers.TryGetValue(port, out var state))
                answers[port] = state = Ask(probe, port);
            return state;
        }
    }

    private static HostPortState Ask(Func<int, HostPortState> probe, int port)
    {
        try
        {
            return probe(port);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return HostPortState.Unknown;
        }
    }

    /// <summary>
    /// The ports from the table of Windows: the listeners, and the local ports of connections that a new listener would
    /// collide with. A listener on another address of this PC doesn't stop PodWin from using the same port on 127.0.0.1.
    /// </summary>
    public static HostPortSnapshot FromEndpoints(
        IEnumerable<IPEndPoint> listeners, IEnumerable<IPEndPoint> connections, Func<int, HostPortState>? probe = null)
    {
        ArgumentNullException.ThrowIfNull(listeners);
        ArgumentNullException.ThrowIfNull(connections);

        return new(listeners.Concat(connections).Where(Collides).Select(endpoint => endpoint.Port), probe);
    }

    /// <summary>
    /// Keeps <paramref name="preferred"/> when it is free; otherwise takes the next free port, up to
    /// <paramref name="span"/> above it. <paramref name="alsoTaken"/> holds ports that the same form already uses.
    /// </summary>
    public HostPortChoice Choose(int preferred, int span = DefaultSearchSpan, IReadOnlySet<int>? alsoTaken = null)
    {
        if (!IsKnown)
            return new(HostPortChoiceKind.Unknown, preferred);

        bool Free(int port) => StateOf(port) == HostPortState.Free && alsoTaken?.Contains(port) != true;
        if (Free(preferred))
            return new(HostPortChoiceKind.AsRequested, preferred);
        for (var port = preferred + 1; port <= Math.Min(preferred + span, 65535); port++)
            if (Free(port))
                return new(HostPortChoiceKind.Moved, port);
        return new(HostPortChoiceKind.NoneFree, preferred);
    }

    private static bool Collides(IPEndPoint endpoint) =>
        endpoint.Address.Equals(IPAddress.Any) ||
        endpoint.Address.Equals(IPAddress.Loopback) ||
        (endpoint.Address.AddressFamily == AddressFamily.InterNetworkV6 && endpoint.Address.Equals(IPAddress.IPv6Any));
}

/// <summary>Reads which TCP ports are in use. The Windows reader lives in the app; tests use a fake.</summary>
public interface IHostPortReader
{
    HostPortSnapshot Read();
}
