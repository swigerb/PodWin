using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum PortLinkLaunchResult
{
    Opened,
    Rejected,
    Failed
}

public interface IPortLinkLauncher
{
    Task<PortLinkLaunchResult> LaunchAsync(Uri uri, CancellationToken cancellationToken);
}

public sealed partial class PublishedPortLinksViewModel(
    IUiStrings strings,
    IPortLinkLauncher launcher) : ObservableObject
{
    private ContainerInspect? inspect;
    private IReadOnlyList<PublishedPortLink> candidates = [];
    private PublishedPortLink? selectedCandidate;
    private PortLinkScheme? selectedScheme;
    private bool isLaunching;
    private string status = "";

    public static string RowPrimaryText(PublishedPortLink item, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(strings);
        return string.IsNullOrWhiteSpace(item.ContainerPort)
            ? strings.GetString(GetReasonResourceKey(
                item.DisabledReason ?? PortLinkDisabledReason.InvalidPort))
            : item.ContainerPort;
    }

    public static string RowHostText(PublishedPortLink item, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(strings);
        var hasHostAddress = !string.IsNullOrWhiteSpace(item.HostAddress);
        if (hasHostAddress && item.HostPort is { } hostPort)
            return string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("PublishedPortHostBinding"),
                FormatHostAddress(item.HostAddress!),
                hostPort);

        if (hasHostAddress)
            return FormatHostAddress(item.HostAddress!);
        if (item.HostPort is { } portOnly)
            return portOnly.ToString(CultureInfo.CurrentCulture);
        return item.DisabledReason == PortLinkDisabledReason.Unbound
            ? strings.GetString("PublishedPortUnbound")
            : "";
    }

    public static string RowAccessibleName(PublishedPortLink item, IUiStrings strings)
    {
        var primary = RowPrimaryText(item, strings);
        var host = RowHostText(item, strings);
        if (host.Length > 0)
            return string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("PublishedPortRowAccessibleNameSingleHostPart"),
                primary,
                host);

        return primary;
    }

    public IReadOnlyList<PublishedPortLink> Candidates
    {
        get => candidates;
        private set
        {
            if (SetProperty(ref candidates, value))
                OnPropertyChanged(nameof(CanChooseScheme));
        }
    }

    public PublishedPortLink? SelectedCandidate
    {
        get => selectedCandidate;
        set
        {
            if (value is not null && !Candidates.Any(candidate => ReferenceEquals(candidate, value)))
                value = null;
            if (SetProperty(ref selectedCandidate, value))
                NotifySelectionChanged();
        }
    }

    public PortLinkScheme? SelectedScheme
    {
        get => selectedScheme;
        set
        {
            if (!SetProperty(ref selectedScheme, value))
                return;
            OnPropertyChanged(nameof(SelectedSchemeIndex));
            RebuildCandidates();
        }
    }

    public int SelectedSchemeIndex
    {
        get => SelectedScheme switch
        {
            null => -1,
            PortLinkScheme.Http => 0,
            PortLinkScheme.Https => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(SelectedScheme))
        };
        set => SelectedScheme = value switch
        {
            -1 => null,
            0 => PortLinkScheme.Http,
            1 => PortLinkScheme.Https,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown browser-link scheme selection.")
        };
    }

    public bool IsLaunching
    {
        get => isLaunching;
        private set
        {
            if (SetProperty(ref isLaunching, value))
                OnPropertyChanged(nameof(CanOpenInBrowser));
        }
    }

    public string Status
    {
        get => status;
        private set
        {
            if (SetProperty(ref status, value))
                OnPropertyChanged(nameof(HasStatus));
        }
    }

    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);
    public bool HasSelectedUrl => !string.IsNullOrWhiteSpace(SelectedUrl);
    public bool CanChooseScheme => Candidates.Any(candidate =>
        candidate.CanOpen || candidate.DisabledReason == PortLinkDisabledReason.SchemeRequired);
    public bool CanOpenInBrowser =>
        !IsLaunching && SelectedCandidate is { CanOpen: true, Url: not null };

    public string SelectedUrl => SelectedCandidate?.Url?.OriginalString ?? "";

    public string SelectedMessage => SelectedCandidate?.DisabledReason is { } reason
        ? strings.GetString(GetReasonResourceKey(reason))
        : "";

    public void Load(ContainerInspect container)
    {
        ArgumentNullException.ThrowIfNull(container);
        inspect = container;
        SelectedScheme = container.Ports.Count > 0 ? PortLinkScheme.Http : null;
        RebuildCandidates();
    }

    public void Discard()
    {
        inspect = null;
        Candidates = [];
        SelectedCandidate = null;
        SelectedScheme = null;
        Status = "";
    }

    public async Task OpenInBrowserAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanOpenInBrowser || SelectedCandidate?.Url is not { } uri)
            throw new InvalidOperationException("Select an enabled published TCP port and HTTP or HTTPS first.");

        try
        {
            IsLaunching = true;
            Status = strings.GetString("PublishedPortLaunching");
            var result = await launcher.LaunchAsync(uri, cancellationToken);
            Status = result switch
            {
                PortLinkLaunchResult.Opened => strings.GetString("PublishedPortLaunchRequested"),
                PortLinkLaunchResult.Rejected => strings.GetString("PublishedPortLaunchRejected"),
                _ => strings.GetString("PublishedPortLaunchFailed")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or InvalidOperationException or COMException)
        {
            Status = strings.GetString("PublishedPortLaunchFailed");
        }
        finally
        {
            IsLaunching = false;
        }
    }

    private void RebuildCandidates()
    {
        if (inspect is null)
            return;

        var previousIndex = -1;
        for (var index = 0; index < Candidates.Count; index++)
        {
            if (ReferenceEquals(Candidates[index], SelectedCandidate))
            {
                previousIndex = index;
                break;
            }
        }
        Candidates = PublishedPortLinkBuilder.Build(inspect, SelectedScheme);
        SelectedCandidate = previousIndex >= 0 && previousIndex < Candidates.Count
            ? Candidates[previousIndex]
            : Candidates.Count > 0 ? Candidates[0] : null;
        Status = Candidates.Count == 0
            ? strings.GetString("PublishedPortNoMappings")
            : "";
        NotifySelectionChanged();
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(CanOpenInBrowser));
        OnPropertyChanged(nameof(SelectedUrl));
        OnPropertyChanged(nameof(HasSelectedUrl));
        OnPropertyChanged(nameof(SelectedMessage));
    }

    private static string GetReasonResourceKey(PortLinkDisabledReason reason) => reason switch
    {
        PortLinkDisabledReason.SchemeRequired => "PublishedPortChooseScheme",
        PortLinkDisabledReason.UnsupportedScheme => "PublishedPortUnsupportedScheme",
        PortLinkDisabledReason.UnsupportedProtocol => "PublishedPortUnsupportedProtocol",
        PortLinkDisabledReason.Unbound => "PublishedPortUnbound",
        PortLinkDisabledReason.InvalidPort => "PublishedPortInvalidPort",
        PortLinkDisabledReason.InvalidAddress => "PublishedPortInvalidAddress",
        PortLinkDisabledReason.RuntimeNotRunning => "PublishedPortRuntimeNotRunning",
        PortLinkDisabledReason.RuntimeStateUnknown => "PublishedPortRuntimeStateUnknown",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown published port state.")
    };

    private static string FormatHostAddress(string address) =>
        IPAddress.TryParse(address, out var parsed)
        && parsed.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{address}]"
            : address;
}
