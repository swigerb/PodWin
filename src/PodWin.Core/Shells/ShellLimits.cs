namespace PodWin.Core.Shells;

/// <summary>
/// Sizes and times of the "Open shell" handshake. The design (#338) fixes them: a message is at most 16 KB,
/// a text at most 1 KB, a token ends after 30 seconds, and the first 10 seconds decide whether a shell started.
/// </summary>
public static class ShellLimits
{
    public const int ProtocolVersion = 1;
    public const int MaxMessageBytes = 16 * 1024;
    public const int MaxTextBytes = 1024;
    public const int MaxSessionNameLength = 128;
    public const int ContainerIdLength = 64;
    public const int MaxShellPathLength = 255;

    public static readonly TimeSpan TokenLifetime = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan EarlyExitWindow = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan GuardTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan StartReportTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan BrokerConnectTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan BrokerRequestTimeout = TimeSpan.FromSeconds(30);
}

/// <summary>Timings that tests shorten. Production code uses the defaults.</summary>
public sealed record ShellLaunchOptions
{
    public TimeSpan TokenLifetime { get; init; } = ShellLimits.TokenLifetime;
    public TimeSpan EarlyExitWindow { get; init; } = ShellLimits.EarlyExitWindow;
    public TimeSpan HelloTimeout { get; init; } = ShellLimits.HelloTimeout;
    public TimeSpan GuardTimeout { get; init; } = ShellLimits.GuardTimeout;
    public TimeSpan StartReportTimeout { get; init; } = ShellLimits.StartReportTimeout;
    public TimeSpan BrokerConnectTimeout { get; init; } = ShellLimits.BrokerConnectTimeout;
    public TimeSpan BrokerRequestTimeout { get; init; } = ShellLimits.BrokerRequestTimeout;
}
