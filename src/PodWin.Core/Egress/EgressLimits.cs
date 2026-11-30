namespace PodWin.Core.Egress;

internal static class EgressLimits
{
    public const int MaxConcurrentStreams = 64;
    public const int MaxConcurrentDnsLookups = 8;
    public const int OpenRatePerSecond = 20;
    public const int OpenRateBurst = 64;
    public const int MaxEffectiveEntries = 64;
    public const int MaxDestinationRequests = 20;
    public const int MaximumClientHelloBytes = 16_389;
    public const long ByteBudget = 8_589_934_592;
    public static readonly TimeSpan DnsTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ConnectTotalTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ClientHelloTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RelayHelloTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan PipeStallTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan ExitConfirmationTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan LoopDrainTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DestinationDeclineSuppression = TimeSpan.FromSeconds(600);
    public static readonly TimeSpan LocalAddressRefresh = TimeSpan.FromSeconds(30);
}
