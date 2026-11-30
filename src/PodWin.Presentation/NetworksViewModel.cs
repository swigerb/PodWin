using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public interface INetworkReadConsent
{
    Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken);
}

public enum NetworkInventoryState
{
    NotConnected,
    NotRead,
    Confirming,
    Reading,
    Ready,
    Canceled,
    Failed,
    ExternalSession
}

/// <summary>
/// One observed network row. <see cref="Endpoints"/> lists the observed attached endpoints and is empty when none were
/// observed; the remaining text is localized when the read completes and stays in memory only.
/// </summary>
public sealed record NetworkListItem(string Name, string Id, string Kind, string Endpoints)
{
    private const int shortIdLength = 12;

    /// <summary>Unique per row, so rows that share a short ID prefix still expose distinct automation IDs.</summary>
    public string CopyAutomationId { get; init; } = "";
    public string CopyAccessibleName { get; init; } = "";
    public string EndpointsAutomationId { get; init; } = "";
    public string EndpointsAccessibleName { get; init; } = "";
    public string EndpointsBadge { get; init; } = "";
    public string EndpointsTitle { get; init; } = "";
    public string EndpointsNone { get; init; } = "";
    public string EndpointsHelp { get; init; } = "";
    public int EndpointCount { get; init; }
    public bool HasEndpoints => Endpoints.Length > 0;
    public bool HasNoEndpoints => !HasEndpoints;

    /// <summary>The first 12 characters of <see cref="Id"/>; the full ID is only shown in tooltips and copied.</summary>
    public string ShortId => Id.Length <= shortIdLength ? Id :
        Id[..(char.IsHighSurrogate(Id[shortIdLength - 1]) ? shortIdLength - 1 : shortIdLength)];
}

public sealed partial class NetworksViewModel(
    IUiStrings strings, INetworkReader? reader = null, Func<bool>? isSessionConnected = null) : ObservableObject
{
    private const string copyAutomationIdPrefix = "NetworkCopyId_";
    private const string endpointsAutomationIdPrefix = "NetworkEndpoints_";
    private NetworkListItem[]? observedItems;
    private RuntimeSession? availableTarget;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    public partial IReadOnlyList<NetworkListItem> Items { get; private set; } = [];

    // Copy feedback describes the rows that were on screen, so any new or cleared list resets it.
    partial void OnItemsChanged(IReadOnlyList<NetworkListItem> value) => CopyStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCopyStatusVisible))]
    public partial string CopyStatus { get; private set; } = "";

    public bool IsCopyStatusVisible => CopyStatus.Length > 0;

    public static string RowAccessibleName(NetworkListItem item, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksRowAccessibleName"), item.Name, item.Kind);

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial int SortIndex { get; set; }

    public bool HasInventory => observedItems is not null;

    /// <summary>
    /// Copies the full ID of a row that is still in the current list. This only writes the clipboard: it never reads
    /// the runtime or changes a network, and a stale row or a clipboard failure is reported instead of success.
    /// </summary>
    public void CopyId(NetworkListItem row, IClipboardTextWriter clipboard)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(clipboard);
        if (!Items.Any(item => ReferenceEquals(item, row)))
        {
            CopyStatus = strings.GetString("NetworksCopyIdStale");
            return;
        }
        CopyStatus = ClipboardCopy.TryCopy(clipboard, () => row.Id, ClipboardWriteOptions.Private)
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksCopyIdCopied"), row.Name)
            : strings.GetString("NetworksCopyIdFailed");
    }

    public bool IsEmpty => Items.Count == 0;
    public bool IsListVisible => Items.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(EmptyStateLinkText))]
    public partial RuntimeAvailability RuntimeAvailability { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    [NotifyPropertyChangedFor(nameof(IsOpenSessionControlsVisible))]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    public partial NetworkInventoryState State { get; private set; } = NetworkInventoryState.NotConnected;

    public string EmptyStateTitle => RuntimeAvailability != RuntimeAvailability.Available
        ? RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability)
        : HasNoMatches
            ? strings.GetString("NetworksEmptyTitleNoMatches")
            : strings.GetString("NetworksEmptyTitle" + (State == NetworkInventoryState.Reading
                ? NetworkInventoryState.Confirming : State));
    public string EmptyStateSubtitle => RuntimeAvailability != RuntimeAvailability.Available
        ? RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability)
        : HasNoMatches
            ? strings.GetString("NetworksEmptySubtitleNoMatches")
            : strings.GetString("NetworksEmptySubtitle" + State);
    public EmptyStateActionKind EmptyStateAction => RuntimeAvailability != RuntimeAvailability.Available
        ? EmptyStateActionKind.Unavailable
        : ResolveEmptyStateAction(State, observedItems is null || observedItems.Length == 0, CanRead);
    public bool IsEmptyStateActionVisible => EmptyStateAction is
        EmptyStateActionKind.Connect or EmptyStateActionKind.Read or EmptyStateActionKind.OpenSessionControls;
    public string EmptyStateActionText => EmptyStateAction switch
    {
        EmptyStateActionKind.Connect => strings.GetString("EmptyStateConnectActionText"),
        EmptyStateActionKind.Read => strings.GetString("NetworksReadActionText"),
        EmptyStateActionKind.OpenSessionControls => strings.GetString("NetworksOpenSessionControlsActionText"),
        _ => ""
    };
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsConnectActionVisible => EmptyStateAction == EmptyStateActionKind.Connect;
    public bool IsOpenSessionControlsVisible => State == NetworkInventoryState.ExternalSession;
    private bool HasNoMatches => State == NetworkInventoryState.Ready &&
        observedItems is { Length: > 0 } && Items.Count == 0;
    // The empty state already carries the message for these states; the status line keeps results and errors.
    public bool IsStatusVisible => !(IsEmpty && State is NetworkInventoryState.NotConnected
        or NetworkInventoryState.ExternalSession or NetworkInventoryState.NotRead);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRead))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = strings.GetString("NetworksOwnerRequired");

    public bool CanRead => !IsBusy && reader?.Target is not null;
    public bool IsReadVisible => reader?.Target is not null;

    public void UpdateAvailability()
    {
        if (reader?.Target is null)
        {
            availableTarget = null;
            ClearInventory();
            State = isSessionConnected?.Invoke() == true
                ? NetworkInventoryState.ExternalSession : NetworkInventoryState.NotConnected;
            Status = strings.GetString("NetworksOwnerRequired");
        }
        else if (availableTarget is not null && availableTarget != reader.Target)
        {
            availableTarget = reader.Target;
            ClearInventory();
            State = NetworkInventoryState.NotRead;
            Status = strings.GetString("NetworksNotRead");
        }
        else if (State is NetworkInventoryState.NotConnected or NetworkInventoryState.ExternalSession)
        {
            availableTarget = reader.Target;
            State = NetworkInventoryState.NotRead;
            Status = strings.GetString("NetworksNotRead");
        }
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(IsReadVisible));
    }

    internal static EmptyStateActionKind ResolveEmptyStateAction(
        NetworkInventoryState state, bool isEmpty, bool canRead) =>
        state switch
        {
            NetworkInventoryState.NotConnected => EmptyStateActionKind.Connect,
            NetworkInventoryState.ExternalSession => EmptyStateActionKind.OpenSessionControls,
            NetworkInventoryState.NotRead or NetworkInventoryState.Canceled or NetworkInventoryState.Failed
                or NetworkInventoryState.Ready when isEmpty && canRead => EmptyStateActionKind.Read,
            _ => EmptyStateActionKind.None
        };

    public async Task RefreshAsync(
        RuntimeCapabilityContext context, INetworkReadConsent consent, CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;
        // Clear previous observations before confirmation; never show a previous owner's data as current.
        ClearInventory();
        if (reader?.Target is not { } target)
        {
            UpdateAvailability();
            return;
        }
        IsBusy = true;
        State = NetworkInventoryState.Confirming;
        Status = strings.GetString("NetworksConfirming");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var operation in new[] { RuntimeOperation.NetworkInventory, RuntimeOperation.NetworkInspect })
                if (!RuntimeCapabilities.Evaluate(context, operation).IsAvailable)
                    throw new NotSupportedException("Network reads are unavailable for this runtime.");
            if (!await consent.ConfirmAsync(target, cancellationToken))
            {
                State = NetworkInventoryState.Canceled;
                Status = strings.GetString("NetworksCanceled");
                return;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Target != target)
                throw new InvalidOperationException("The owned session changed before reading.");
            State = NetworkInventoryState.Reading;
            Status = strings.GetString("NetworksLoading");
            var networks = await reader.ReadAsync(target, context, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Target != target)
                throw new InvalidOperationException("The owned session changed during reading.");
            availableTarget = target;
            observedItems = ToItems(networks);
            OnPropertyChanged(nameof(HasInventory));
            Filter();
            State = NetworkInventoryState.Ready;
            Status = string.Format(CultureInfo.CurrentCulture, strings.GetString(
                networks.Count == 0 ? "NetworksEmpty" : "NetworksObserved"), target.Name);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            State = NetworkInventoryState.Canceled;
            Status = strings.GetString("NetworksCanceled");
        }
        catch (Exception)
        {
            // Runtime payloads and endpoint metadata must not escape through diagnostics.
            ClearInventory();
            State = NetworkInventoryState.Failed;
            Status = strings.GetString("NetworksReadFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSearchTextChanged(string value) => Filter();
    partial void OnSortIndexChanged(int value) => Filter();

    private void ClearInventory()
    {
        observedItems = null;
        OnPropertyChanged(nameof(HasInventory));
        Items = [];
    }

    private void Filter()
    {
        var query = SearchText.Trim();
        var matches = (observedItems ?? []).Where(row =>
            query.Length == 0 ||
            row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Kind.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Id.Contains(query, StringComparison.OrdinalIgnoreCase));
        var ordered = SortIndex switch
        {
            1 => matches.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase),
            2 => matches.OrderBy(row => row.Kind, StringComparer.OrdinalIgnoreCase),
            3 => matches.OrderByDescending(row => row.EndpointCount),
            _ => matches.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
        };
        var sorted = ordered
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Id, StringComparer.Ordinal)
            .ToArray();
        if (!sorted.SequenceEqual(Items, ReferenceEqualityComparer.Instance))
            Items = sorted;
    }

    private NetworkListItem[] ToItems(IReadOnlyList<NetworkInspect> networks)
    {
        // Distinct IDs can share their first 12 characters, so a later row takes a numeric suffix to stay unique.
        var automationIds = new HashSet<string>(StringComparer.Ordinal);
        var help = strings.GetString("NetworksEndpointsHelp");
        return networks.Select(network =>
        {
            var endpoints = string.Join(Environment.NewLine,
                network.Containers.Select(endpoint => $"{endpoint.Value.Name} ({endpoint.Key})"));
            var row = new NetworkListItem(network.Name, network.Id, $"{network.Driver} / {network.Scope}", endpoints);
            var idSuffix = row.ShortId;
            for (var suffix = 2; !automationIds.Add(idSuffix); suffix++)
                idSuffix = $"{row.ShortId}_{suffix}";
            var badge = EndpointCountText(network.Containers.Count);
            return row with
            {
                CopyAutomationId = copyAutomationIdPrefix + idSuffix,
                CopyAccessibleName = string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("NetworksCopyIdName"), network.Name),
                EndpointsAutomationId = endpointsAutomationIdPrefix + idSuffix,
                EndpointsAccessibleName = string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("NetworksEndpointsName"), badge, network.Name),
                EndpointsBadge = badge,
                EndpointCount = network.Containers.Count,
                EndpointsTitle = string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("NetworksEndpointsTitle"), network.Name),
                EndpointsNone = strings.GetString("NetworksEndpointsNone"),
                EndpointsHelp = help,
            };
        }).ToArray();
    }

    private string EndpointCountText(int count) => count switch
    {
        0 => strings.GetString("NetworksEndpointCountZero"),
        1 => strings.GetString("NetworksEndpointCountSingular"),
        _ => string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksEndpointCountPlural"), count)
    };
}
