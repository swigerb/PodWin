using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core.Contracts;
namespace PodWin.Core;

public enum SandboxNetworkState
{
    Disabled,
    Starting,
    Active,
    Stopped,
    Failed
}

public enum SandboxEgressFailure
{
    None,
    CapabilityUnavailable,
    NoInterpreter,
    StartTimeout,
    ListenFailed,
    ProtocolViolation,
    RelayExited,
    StreamFault,
    RelayStalled
}

public sealed record SandboxNetworkCounts(long Connections, long NotAllowed, long NotHttps, long NonPublicAddress,
    long OverLimit, long ConnectFailed)
{
    public static SandboxNetworkCounts Zero { get; } =
        new(0, 0, 0, 0, 0, 0);

    public long Blocked => Add(Add(Add(NotAllowed, NotHttps), NonPublicAddress), OverLimit);

    private static long Add(long left, long right) =>
        left > long.MaxValue - right
            ? long.MaxValue
            : left + right;
}

public sealed record SandboxNetworkStatus(SandboxNetworkState State, ImmutableArray<string> Destinations,
    int? ProxyPort, SandboxNetworkCounts Counts, SandboxEgressFailure Failure, bool ByteBudgetExhausted)
{
    public string? ProxyUrl =>
        ProxyPort is { } port
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"http://127.0.0.1:{port}")
            : null;

    public static SandboxNetworkStatus Disabled(NetworkPolicy policy) =>
        new(
            SandboxNetworkState.Disabled,
            [.. policy.AllowedHosts.OrderBy(
                static value => value,
                StringComparer.Ordinal)],
            null,
            SandboxNetworkCounts.Zero,
            SandboxEgressFailure.None,
            false);
}
