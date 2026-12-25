using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed partial class AgentSandboxItemViewModel : ObservableObject
{
    // The visible short IDs are 8 (sandbox) and 12 (container) characters; machine AutomationIds use the full GUID.
    internal const int ShortIdLength = 8;
    internal const int ShortContainerIdLength = 12;

    private readonly AgentSandboxesViewModel parent;
    private DateTimeOffset expiresAt;
    private IReadOnlyList<string> captionFacts = [];

    public AgentSandboxItemViewModel(SandboxInstance instance, bool? isExecuting, SandboxConfig? config,
        AgentSandboxesViewModel parent, long? outputBytesUsed = null,
        SandboxNetworkStatus? networkStatus = null)
    {
        this.parent = parent;
        Id = instance.Id;
        ContainerId = instance.ContainerId;
        Update(instance, isExecuting, config, outputBytesUsed, networkStatus);
    }

    internal void Update(SandboxInstance instance, bool? isExecuting, SandboxConfig? config,
        long? outputBytesUsed = null, SandboxNetworkStatus? networkStatus = null)
    {
        var strings = parent.Strings;
        var showsNetwork = parent.ShowsNetworkRow;
        expiresAt = instance.ExpiresAt;
        State = instance.State.ToString();
        StateText = strings.GetString(instance.State switch
        {
            SandboxState.Running => "AgentSandboxStateRunning",
            SandboxState.Stopping => "AgentSandboxStateStopping",
            SandboxState.Stopped => "AgentSandboxStateStopped",
            SandboxState.Destroyed => "AgentSandboxStateDestroyed",
            _ => "AgentSandboxStateUnknown"
        });
        StateTone = instance.State switch
        {
            SandboxState.Running => ContainerStateTone.Running,
            SandboxState.Stopping => ContainerStateTone.Attention,
            _ => ContainerStateTone.Neutral
        };
        StateName = string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxStateName"), StateText);
        Tokens = instance.TokensUsed?.ToString("N0", CultureInfo.CurrentCulture)
            ?? strings.GetString("AgentSandboxTokensUnavailable");
        Busy = strings.GetString(isExecuting is null ? "AgentSandboxActivityUnavailable" :
            isExecuting.Value ? "AgentSandboxExecuting" : "AgentSandboxIdle");
        if (config is null)
        {
            Policy = strings.GetString("AgentSandboxPolicyUnavailable");
            CaptionToolTip = showsNetwork ? "" : QualifierHelp;
        }
        else
        {
            Policy = FormatPolicy(strings, config.NetworkPolicy.AllowedHosts, truncateHosts: false);
            CaptionToolTip = showsNetwork ? "" : Policy;
        }
        NetworkStatus = networkStatus;

        var facts = new List<string>(4);
        if (isExecuting == true)
            facts.Add(strings.GetString("AgentSandboxExecuting"));
        // The network row says what the sandbox can reach, so the caption does not repeat it as a request.
        if (config is not null && !showsNetwork)
            facts.Add(FormatPolicy(strings, config.NetworkPolicy.AllowedHosts));
        facts.Add(FormatOutput(strings, outputBytesUsed, config?.Limits.CumulativeOutputBudgetBytes));
        if (instance.TokensUsed is { } tokens)
            facts.Add(string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxCaptionTokens"),
                tokens.ToString("N0", CultureInfo.CurrentCulture)));
        captionFacts = facts;
        HasCaption = true;
        HasNetworkRow = showsNetwork;
        if (showsNetwork)
        {
            var hosts = config?.NetworkPolicy.AllowedHosts ?? [];
            DestinationHosts = hosts.IsDefault ? [] : [.. hosts];
            HasDestinations = DestinationHosts.Count > 0;
            NetworkText = FormatNetwork(strings, config, networkStatus);
        }

        UpdateRemaining(parent.Now);
    }

    /// <summary>
    /// The one network row of a card: "Network: off", or the name of the preset (or Custom Approved Hosts) with the number of
    /// destinations, the state if the network is not simply active, and how many connections were refused. A sandbox that
    /// has only some of the hosts of one listed preset is named for that preset with the part: "2 of 7 destinations". Only
    /// counts and fixed words are shown here. An unknown fact says so instead of reading as zero.
    /// </summary>
    public static string FormatNetwork(IUiStrings strings, SandboxConfig? config, SandboxNetworkStatus? status)
    {
        if (config is null)
            return strings.GetString("AgentSandboxNetworkUnknown");
        var hosts = config.NetworkPolicy.AllowedHosts;
        if (hosts.IsDefaultOrEmpty)
            return strings.GetString("AgentSandboxNetworkOff");

        var exact = SandboxDestinationPresets.Match(hosts);
        var preset = exact ?? SandboxDestinationPresets.Containing(hosts);
        var name = strings.GetString(SandboxDestinationText.PresetNameKey(preset?.Name ?? SandboxDestinationText.CustomKey));
        var destinations = preset is not null && exact is null
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxNetworkHostsSubset"),
                name, hosts.Length, preset.Hosts.Length)
            : hosts.Length == 1
                ? string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxNetworkHostsSingular"), name)
                : string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxNetworkHostsPlural"), name, hosts.Length);
        var stateKey = status?.State switch
        {
            SandboxNetworkState.Starting => "AgentSandboxNetworkStarting",
            SandboxNetworkState.Stopped => "AgentSandboxNetworkStopped",
            SandboxNetworkState.Failed => "AgentSandboxNetworkFailed",
            _ => null
        };
        if (stateKey is not null)
            destinations = string.Format(CultureInfo.CurrentCulture, strings.GetString(stateKey), destinations);

        var refused = status is null
            ? strings.GetString("AgentSandboxNetworkRefusedUnknown")
            : status.Counts.Blocked == 1
                ? strings.GetString("AgentSandboxNetworkRefusedSingular")
                : string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxNetworkRefusedPlural"),
                    status.Counts.Blocked.ToString("N0", CultureInfo.CurrentCulture));
        return destinations + strings.GetString("AgentSandboxCaptionSeparator") + refused;
    }

    // Recomputes the TTL badge from the stored deadline on every snapshot, activation, and tick.
    internal void UpdateRemaining(DateTimeOffset now)
    {
        var remaining = expiresAt - now;
        IsExpired = remaining <= TimeSpan.Zero;
        IsTtlUrgent = remaining <= TimeSpan.FromMinutes(5);
        TtlText = FormatRemaining(parent.Strings, remaining);
        var deadline = FormatDeadline(parent.Strings, expiresAt, now, parent.LocalTimeZone);
        Caption = string.Join(parent.Strings.GetString("AgentSandboxCaptionSeparator"),
            new[] { deadline }.Concat(captionFacts));
    }

    public static string FormatDeadline(IUiStrings strings, DateTimeOffset expiresAt, DateTimeOffset now,
        TimeZoneInfo localTimeZone)
    {
        var deadline = TimeZoneInfo.ConvertTime(expiresAt, localTimeZone);
        var today = TimeZoneInfo.ConvertTime(now, localTimeZone);
        var value = deadline.ToString(deadline.Date == today.Date ? "t" : "g", CultureInfo.CurrentCulture);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxCaptionDeadline"), value);
    }

    public static string FormatAllowlist(IUiStrings strings, IReadOnlyList<string> hosts, bool truncate = true)
    {
        if (hosts.Count == 0)
            return strings.GetString("AgentSandboxCaptionAllowlistEmpty");
        var visible = truncate ? Math.Min(hosts.Count, 3) : hosts.Count;
        var text = string.Join(strings.GetString("AgentSandboxCaptionAllowlistSeparator"),
            hosts.Take(visible).Select(AgentMcpText.DisplayText));
        if (truncate && hosts.Count > visible)
        {
            text += string.Format(CultureInfo.CurrentCulture,
                strings.GetString("AgentSandboxCaptionAllowlistMore"), hosts.Count - visible);
        }
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxCaptionAllowlist"), text);
    }

    public static string FormatPolicy(IUiStrings strings, IReadOnlyList<string> hosts, bool truncateHosts = true) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxCaptionPolicy"),
            FormatAllowlist(strings, hosts, truncateHosts));

    // Minute granularity, rounded up so a live sandbox never reads "0 min left".
    public static string FormatRemaining(IUiStrings strings, TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
            return strings.GetString("AgentSandboxTtlExpired");
        var minutes = (long)Math.Ceiling(remaining.TotalMinutes);
        return minutes < 60
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxTtlMinutes"), minutes)
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxTtlHoursMinutes"),
                minutes / 60, minutes % 60);
    }

    public static string FormatOutput(IUiStrings strings, long? usedBytes, int? limitBytes)
    {
        if (usedBytes is { } used && limitBytes is { } limit)
            return string.Format(CultureInfo.CurrentCulture, strings.GetString("AgentSandboxCaptionOutput"),
                BinarySizeFormatter.Format(used, CultureInfo.CurrentCulture),
                BinarySizeFormatter.Format(limit, CultureInfo.CurrentCulture));
        if (limitBytes is { } knownLimit)
            return string.Format(CultureInfo.CurrentCulture,
                strings.GetString("AgentSandboxCaptionOutputUsageUnavailable"),
                BinarySizeFormatter.Format(knownLimit, CultureInfo.CurrentCulture));
        if (usedBytes is { } knownUsage)
            return string.Format(CultureInfo.CurrentCulture,
                strings.GetString("AgentSandboxCaptionOutputLimitUnavailable"),
                BinarySizeFormatter.Format(knownUsage, CultureInfo.CurrentCulture));
        return strings.GetString("AgentSandboxCaptionOutputUnavailable");
    }

    public Guid Id { get; }
    public string IdText => Id.ToString("D");
    public string ShortIdText => ShortId(Id);
    public string ContainerId { get; }
    public string ContainerShortId => ContainerId.Length > ShortContainerIdLength
        ? ContainerId[..ShortContainerIdLength] : ContainerId;
    public bool HasContainerId => ContainerId.Length > 0;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopPending))]
    [NotifyPropertyChangedFor(nameof(IsKillOff))]
    [NotifyPropertyChangedFor(nameof(KillHelp))]
    public partial string State { get; private set; } = "";

    /// <summary>
    /// The last Kill Switch of this sandbox ended without a stop. The registry says Stopping from the moment of the request, also
    /// when the request failed, but the sandbox may still run then, so the person has to be able to ask again.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopPending))]
    [NotifyPropertyChangedFor(nameof(IsKillOff))]
    [NotifyPropertyChangedFor(nameof(KillHelp))]
    public partial bool StopFailed { get; internal set; }

    /// <summary>A stop was requested, and nothing says that it failed. Kill Switch says Stopping… only then.</summary>
    public bool IsStopPending =>
        !StopFailed && string.Equals(State, SandboxState.Stopping.ToString(), StringComparison.Ordinal);

    /// <summary>Kill Switch has nothing to do: a stop is pending, or the sandbox stopped.</summary>
    public bool IsKillOff =>
        IsStopPending || string.Equals(State, SandboxState.Stopped.ToString(), StringComparison.Ordinal);
    [ObservableProperty]
    public partial string StateText { get; private set; } = "";
    [ObservableProperty]
    public partial string StateName { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunningState))]
    [NotifyPropertyChangedFor(nameof(IsAttentionState))]
    [NotifyPropertyChangedFor(nameof(IsNeutralState))]
    public partial ContainerStateTone StateTone { get; private set; }
    public bool IsRunningState => StateTone == ContainerStateTone.Running;
    public bool IsAttentionState => StateTone == ContainerStateTone.Attention;
    public bool IsNeutralState => StateTone == ContainerStateTone.Neutral;
    [ObservableProperty]
    public partial string TtlText { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTtlNeutral))]
    public partial bool IsTtlUrgent { get; private set; }
    public bool IsTtlNeutral => !IsTtlUrgent;
    [ObservableProperty]
    public partial bool IsExpired { get; private set; }
    [ObservableProperty]
    public partial string Tokens { get; private set; } = "";
    [ObservableProperty]
    public partial string Busy { get; private set; } = "";
    [ObservableProperty]
    public partial SandboxNetworkStatus? NetworkStatus { get; private set; }
    // The network row and the list behind it exist only where destinations are available. They keep the card of 1.6.0 as it was.
    [ObservableProperty]
    public partial bool HasNetworkRow { get; private set; }
    [ObservableProperty]
    public partial string NetworkText { get; private set; } = "";
    [ObservableProperty]
    public partial bool HasDestinations { get; private set; }
    [ObservableProperty]
    public partial IReadOnlyList<string> DestinationHosts { get; private set; } = [];
    public string ShowDestinationsName => string.Format(
        CultureInfo.CurrentCulture, parent.Strings.GetString("AgentSandboxNetworkShowName"), ShortIdText);
    public string DestinationsTitle => parent.Strings.GetString("AgentSandboxNetworkListTitle");
    public string DestinationsNote => parent.Strings.GetString("AgentSandboxNetworkListNote");
    [ObservableProperty]
    public partial string Policy { get; private set; } = "";
    [ObservableProperty]
    public partial string Caption { get; private set; } = "";
    [ObservableProperty]
    public partial bool HasCaption { get; private set; }
    [ObservableProperty]
    public partial string CaptionToolTip { get; private set; } = "";
    public string KillName => string.Format(CultureInfo.CurrentCulture, parent.Strings.GetString("AgentSandboxKillName"), Id);
    // The tag is the one visible sentence about what Kill Switch does; the help text repeats it so that it is read with the action.
    public string KillTag => parent.Strings.GetString("AgentSandboxKillTag");
    public string KillHelp => string.Format(CultureInfo.CurrentCulture, parent.Strings.GetString(
        IsKillOff ? "AgentSandboxKillRetryHelp" : "AgentSandboxKillHelp"), KillTag);
    public string KillProgressName => parent.Strings.GetString("AgentSandboxKillProgressName");
    public string IdName => string.Format(CultureInfo.CurrentCulture, parent.Strings.GetString("AgentSandboxIdName"), IdText);
    public string ContainerIdName =>
        string.Format(CultureInfo.CurrentCulture, parent.Strings.GetString("AgentSandboxContainerIdName"), ContainerId);
    public string CopyIdName => string.Format(CultureInfo.CurrentCulture, parent.Strings.GetString("AgentSandboxCopyIdName"), IdText);
    public string CopyContainerIdName => string.Format(
        CultureInfo.CurrentCulture, parent.Strings.GetString("AgentSandboxCopyContainerIdName"), ContainerId);
    // The page's own qualifier, so that an item never says anything else than the page does about what a sandbox can reach.
    public string QualifierHelp => parent.PolicyQualifier;

    [RelayCommand]
    private Task KillAsync(CancellationToken token) => parent.KillAsync(Id, token);
}
