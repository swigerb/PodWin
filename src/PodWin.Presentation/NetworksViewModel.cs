using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

/// <summary>One endpoint observed on a network row.</summary>
public sealed record NetworkEndpointListItem(string Name, string Id)
{
    private const int shortIdLength = 12;

    public string ShortId => Id.Length <= shortIdLength ? Id :
        Id[..(char.IsHighSurrogate(Id[shortIdLength - 1]) ? shortIdLength - 1 : shortIdLength)];
    public string FullIdAccessibleName { get; init; } = "";
    public string CopyAutomationId { get; init; } = "";
    public string CopyAccessibleName { get; init; } = "";
    public string ViewContainerAutomationId { get; init; } = "";
    public string ViewContainerAccessibleName { get; init; } = "";
    public bool CanViewContainer { get; init; }
    public string ViewContainerToolTip { get; init; } = "";

    /// <summary>Whether Disconnect is open for this endpoint, and the reason when it isn't.</summary>
    public bool CanDisconnect { get; init; }
    public string DisconnectUnavailableReason { get; init; } = "";
    public string DisconnectAutomationId { get; init; } = "";
    public string DisconnectReasonAutomationId { get; init; } = "";
    public string DisconnectAccessibleName { get; init; } = "";

    /// <summary>
    /// Off while another operation of the window runs. A flyout stays open while that starts, so its button has to follow
    /// the window and not only the list that it was made from.
    /// </summary>
    public NetworkOperationGate Gate { get; init; } = new();
}

/// <summary>Whether the window is free for an action of the Networks page. It tells open flyouts when that changes.</summary>
public sealed partial class NetworkOperationGate : ObservableObject
{
    [ObservableProperty]
    public partial bool IsClear { get; set; } = true;
}

/// <summary>
/// One observed network row. <see cref="Endpoints"/> contains the attached endpoints from this read; text is localized
/// when the read completes and stays in memory only.
/// </summary>
public sealed record NetworkListItem(string Name, string Id, string Kind,
    IReadOnlyList<NetworkEndpointListItem> Endpoints)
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
    public string Driver { get; init; } = "";
    public bool CanDelete { get; init; }
    public string DeleteUnavailableReason { get; init; } = "";
    public bool CanConnect { get; init; }
    public string ConnectUnavailableReason { get; init; } = "";
    public bool CanDisconnect { get; init; }
    public string DisconnectUnavailableReason { get; init; } = "";
    public string ActionsAutomationId { get; init; } = "";
    public string MoreAutomationId { get; init; } = "";
    public string DeleteAutomationId { get; init; } = "";
    public string DeleteReasonAutomationId { get; init; } = "";
    public string ConnectAutomationId { get; init; } = "";
    public string ConnectReasonAutomationId { get; init; } = "";
    public string DisconnectAutomationId { get; init; } = "";
    public string DisconnectReasonAutomationId { get; init; } = "";
    public int EndpointCount { get; init; }
    public bool HasEndpoints => Endpoints.Count > 0;
    public bool HasNoEndpoints => !HasEndpoints;

    /// <summary>The first 12 characters of <see cref="Id"/>; the full ID is only shown in tooltips and copied.</summary>
    public string ShortId => Id.Length <= shortIdLength ? Id :
        Id[..(char.IsHighSurrogate(Id[shortIdLength - 1]) ? shortIdLength - 1 : shortIdLength)];
}

public sealed partial class NetworksViewModel(
    IUiStrings strings, INetworkReader? reader = null, Func<bool>? isSessionConnected = null,
    Func<DateTimeOffset>? utcNow = null) : ObservableObject, IPageVoices
{
    private const string copyAutomationIdPrefix = "NetworkCopyId_";
    private const string endpointCopyAutomationIdPrefix = "NetworkEndpointCopyId_";
    private const string endpointViewContainerAutomationIdPrefix = "NetworkEndpointViewContainer_";
    private const string endpointsAutomationIdPrefix = "NetworkEndpoints_";
    private const string actionsAutomationIdPrefix = "NetworkActions_";
    private const string moreAutomationIdPrefix = "NetworkMore_";
    private const string deleteAutomationIdPrefix = "NetworkDelete_";
    private const string connectAutomationIdPrefix = "NetworkConnect_";
    private const string disconnectAutomationIdPrefix = "NetworkDisconnect_";
    private const string endpointDisconnectAutomationIdPrefix = "NetworkEndpointDisconnect_";
    private readonly Func<DateTimeOffset> now = utcNow ?? (() => DateTimeOffset.UtcNow);
    private NetworkListItem[]? observedItems;
    private IReadOnlyList<ContainerSummary>? containerInventory;
    private DateTimeOffset? capturedAt;
    private (NetworkInventoryState State, DateTimeOffset? Snapshot)? filteredAt;
    private NetworkMutationInventory? mutationInventory;
    private RuntimeCapabilityContext? mutationCapabilities;
    private RuntimeSession? connectedSession;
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
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    public partial IReadOnlyList<NetworkListItem> Items { get; private set; } = [];

    // Copy feedback describes the rows that were on screen, so any new or cleared list resets it.
    partial void OnItemsChanged(IReadOnlyList<NetworkListItem> value)
    {
        CopyStatus = "";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCopyStatusVisible))]
    public partial string CopyStatus { get; private set; } = "";

    /// <summary>Why a deletion could not start. What a deletion did is in <see cref="Outcome"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeleteStatusVisible))]
    public partial string DeleteStatus { get; private set; } = "";

    public bool IsDeleteStatusVisible => DeleteStatus.Length > 0;

    /// <summary>The latest deletion and the list read that followed it.</summary>
    public OutcomeBannerViewModel Outcome { get; } = new(strings, utcNow);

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
        // Every press is confirmed, so the same result is new again after it is cleared.
        CopyStatus = "";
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
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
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
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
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
            : WaitsForSwitch
                ? strings.GetString("NetworksEmptySubtitleSwitching")
                // Only the switch keeps the connection running. The session controls make no such promise.
                : State == NetworkInventoryState.ExternalSession && !IsSwitchOffered
                    ? strings.GetString("NetworksEmptySubtitleExternalSessionControls")
                    : strings.GetString("NetworksEmptySubtitle" + State);
    public EmptyStateActionKind EmptyStateAction => RuntimeAvailability != RuntimeAvailability.Available
        ? EmptyStateActionKind.Unavailable
        : HasNoMatches
            ? EmptyStateActionKind.ClearFilters
            : WaitsForSwitch
                ? EmptyStateActionKind.None
                : State == NetworkInventoryState.ExternalSession && IsSwitchOffered
                    ? EmptyStateActionKind.SwitchToPodWinSession
                    : ResolveEmptyStateAction(State, observedItems is null || observedItems.Length == 0, CanRead);
    public bool IsEmptyStateActionVisible => EmptyStateAction is
        EmptyStateActionKind.Connect or EmptyStateActionKind.Read or EmptyStateActionKind.OpenSessionControls
            or EmptyStateActionKind.ClearFilters or EmptyStateActionKind.SwitchToPodWinSession;
    public string EmptyStateActionText => EmptyStateAction switch
    {
        EmptyStateActionKind.Connect => strings.GetString("EmptyStateConnectActionText"),
        EmptyStateActionKind.Read => strings.GetString("NetworksReadActionText"),
        EmptyStateActionKind.OpenSessionControls => strings.GetString("NetworksOpenSessionControlsActionText"),
        EmptyStateActionKind.SwitchToPodWinSession => strings.GetString("SessionSwitchActionText"),
        EmptyStateActionKind.ClearFilters => strings.GetString("EmptyStateClearFiltersActionText"),
        _ => ""
    };
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsEmptyStateVisible =>
        IsEmpty && RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
    public bool IsInventoryToolbarVisible =>
        RuntimeAvailability == RuntimeAvailability.Available &&
        State != NetworkInventoryState.NotConnected;
    public bool IsConnectActionVisible => EmptyStateAction == EmptyStateActionKind.Connect;
    public bool IsOpenSessionControlsVisible => State == NetworkInventoryState.ExternalSession;
    private bool HasNoMatches => State == NetworkInventoryState.Ready &&
        observedItems is { Length: > 0 } && Items.Count == 0;
    // While the switch runs, the connection is closed and opened again. An action here would start a second operation.
    private bool WaitsForSwitch =>
        IsSwitching && State is NetworkInventoryState.NotConnected or NetworkInventoryState.ExternalSession;
    // The empty state already carries the message for these states; the status line keeps results and errors.
    public bool IsStatusVisible => !(IsEmpty && State is NetworkInventoryState.NotConnected
        or NetworkInventoryState.ExternalSession or NetworkInventoryState.NotRead);

    // What VoiceOrder needs to know about this page.
    public bool IsTransferRunning => false;
    public bool IsListCurrent => State == NetworkInventoryState.Ready;
    public bool IsListOutOfDate => State == NetworkInventoryState.Failed;
    public bool IsReadLineShown => IsStatusVisible;

    // The status line shows the count of the filtered list. The person's filter changes it without a read, and only a read
    // moves the state or the snapshot, so these two tell the two causes apart.
    public bool CountFollowsFilter => filteredAt is { } basis && basis.State == State && basis.Snapshot == capturedAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRead))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    public partial bool IsBusy { get; private set; }

    /// <summary>
    /// True while the shell offers <b>Switch to PodWin session</b>. An external connection then gets that action in
    /// place of Open session controls; the shell sets it from the same plan that the flyout uses.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    public partial bool IsSwitchOffered { get; set; }

    /// <summary>
    /// True while the switch to the PodWin session runs. The empty state then names the wait and offers no action, so
    /// a click can't start a second operation while the first one closes and opens the connection.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    public partial bool IsSwitching { get; set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = strings.GetString("NetworksOwnerRequired");

    public string ReadActionText => observedItems is { Length: > 0 }
        ? strings.GetString("NetworksRefreshActionText")
        : strings.GetString("NetworksReadActionText");

    public string ReadActionName => observedItems is { Length: > 0 }
        ? strings.GetString("NetworksRefreshActionName")
        : strings.GetString("NetworksReadActionName");

    public bool CanRead => !IsBusy && !IsOperationRunning && reader?.Target is not null;
    public string ReadActionAccessKey => strings.GetString("NetworksReadActionAccessKey");

    [RelayCommand]
    private void ClearFilters() => SearchText = "";

    public bool IsReadVisible => reader?.Target is not null;
    public void CopyEndpointId(NetworkEndpointListItem endpoint, IClipboardTextWriter clipboard)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(clipboard);
        CopyStatus = "";
        if (!Items.SelectMany(row => row.Endpoints).Any(item => ReferenceEquals(item, endpoint)))
        {
            CopyStatus = strings.GetString("NetworksEndpointCopyIdStale");
            return;
        }
        CopyStatus = ClipboardCopy.TryCopy(clipboard, () => endpoint.Id, ClipboardWriteOptions.Private)
            ? string.Format(CultureInfo.CurrentCulture,
                strings.GetString("NetworksEndpointCopyIdCopied"), endpoint.Name)
            : strings.GetString("NetworksEndpointCopyIdFailed");
    }

    public bool CanDelete(NetworkListItem row) =>
        Items.Contains(row, ReferenceEqualityComparer.Instance) && row.CanDelete;

    public void UpdateContainerInventory(IReadOnlyList<ContainerSummary>? rows)
    {
        containerInventory = rows;
        Filter();
    }

    public ContainerSummary? ResolveEndpointContainer(NetworkEndpointListItem endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!Items.SelectMany(row => row.Endpoints).Any(item => ReferenceEquals(item, endpoint)))
            return null;
        return ResolveContainerById(endpoint.Id);
    }

    public bool ViewEndpointInContainers(
        NetworkEndpointListItem endpoint, Action<ContainerSummary> showContainer)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(showContainer);
        var container = ResolveEndpointContainer(endpoint);
        if (container is null)
            return false;
        showContainer(container);
        return true;
    }

    public void SetSessionConnected(RuntimeSession? session)
    {
        connectedSession = session;
        DeleteStatus = "";
        Outcome.SetConnectedSession(session);
        if (mutationInventory is not null && (session is null || mutationInventory.Session != session))
        {
            mutationInventory = null;
            mutationCapabilities = null;
            Filter();
        }
        NotifyCreateChanged();
    }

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
        NotifyCreateChanged();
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

    public Task RefreshAsync(
        RuntimeCapabilityContext context, INetworkReadConsent consent, CancellationToken cancellationToken) =>
        RefreshAsync(context, consent, null, cancellationToken);

    public async Task RefreshAsync(
        RuntimeCapabilityContext context,
        INetworkReadConsent consent,
        Func<RuntimeSession, RuntimeCapabilityContext, CancellationToken,
            Task<NetworkMutationInventory>>? readMutation,
        CancellationToken cancellationToken)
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
        string? settledCreate = null;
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
            IReadOnlyList<NetworkInspect> networks;
            if (readMutation is not null && connectedSession == target)
            {
                var snapshot = await readMutation(target, context, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (snapshot.Session != target || reader.Target != target)
                    throw new InvalidOperationException("The connected session changed during reading.");
                ApplyMutation(snapshot, context);
                networks = snapshot.Items.Select(item => item.Network).ToArray();
            }
            else
            {
                networks = await reader.ReadAsync(target, context, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.Target != target)
                    throw new InvalidOperationException("The owned session changed during reading.");
                mutationInventory = null;
                mutationCapabilities = null;
                availableTarget = target;
                observedItems = ToItems(networks);
                NotifyReadActionChanged();
                Filter();
            }
            OnPropertyChanged(nameof(HasInventory));
            capturedAt = now();
            State = NetworkInventoryState.Ready;
            Status = SnapshotCaption();
            if (Outcome.NoteRefreshed(target, capturedAt, ObservedResult(target)))
                settledCreate = SettledCreate(target);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            State = NetworkInventoryState.Canceled;
            Status = strings.GetString("NetworksCanceled");
        }
        catch (Exception exception)
        {
            // Runtime payloads and endpoint metadata must not escape through diagnostics. A refusal of WSLc is the exception:
            // it is one plain sentence, and it says why the read failed.
            ClearInventory();
            State = NetworkInventoryState.Failed;
            Status = PolicyRefusal.Message(strings, exception) ?? strings.GetString("NetworksReadFailed");
            Outcome.NoteRefreshFailed(target);
        }
        finally
        {
            IsBusy = false;
            Filter();
        }

        // The list is final now, so the row that it shows is the one that the page brings into view, as when the list was
        // read at once.
        if (settledCreate is not null)
            ShowCreated(settledCreate);
    }

    public void Apply(NetworkMutationInventory snapshot, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(capabilities);
        ApplyMutation(snapshot, capabilities);
    }

    partial void OnSearchTextChanged(string value) => FilterByPerson();
    partial void OnSortIndexChanged(int value) => FilterByPerson();

    private void FilterByPerson()
    {
        // What the person types or chooses is theirs: the read that settles a create does not clear it afterwards.
        revealUnconfirmedCreate = false;
        Filter();
        filteredAt = (State, capturedAt);
    }

    public async Task<bool> DeleteAsync(
        NetworkListItem row,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<NetworkMutationPlan, NetworkMutationConsent, CancellationToken,
            Task<NetworkMutationExecutionResult>> execute,
        Func<CancellationToken, Task<NetworkMutationInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        DeleteStatus = "";
        Outcome.Dismiss();
        unconfirmedCreate = null;
        unconfirmedAttachment = null;
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        var target = Items.SingleOrDefault(item =>
            string.Equals(item.Id, row.Id, StringComparison.Ordinal));
        if (target is null || !CanDelete(row) ||
            mutationInventory is null || connectedSession != mutationInventory.Session ||
            reader?.Target != mutationInventory.Session)
        {
            DeleteStatus = target is null || string.IsNullOrWhiteSpace(target.DeleteUnavailableReason)
                ? strings.GetString("NetworksDeleteUnavailable")
                : target.DeleteUnavailableReason;
            return false;
        }

        var plan = NetworkMutationPlanner.CreateRemovePlan(
            mutationInventory, target.Id, capabilities);
        if (!await confirm(NetworkConsentText.Remove(strings, target, plan), cancellationToken))
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (connectedSession != plan.Session || reader?.Target != plan.Session)
        {
            DeleteStatus = strings.GetString("NetworksDeleteUnavailableDisconnected");
            return false;
        }

        NetworkMutationExecutionResult result;
        try
        {
            result = await execute(
                plan, new(plan.Session, plan.Target), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CommandNotStartedException stopped)
        {
            // A check ended it before the command, so nothing was changed and there is no list to read again. A refusal
            // of WSLc because of policy says so in its own words.
            Outcome.Show(CommandNotStartedText.Report(strings, "NetworksDeleteFailed", stopped), connectedSession);
            return false;
        }
        catch
        {
            result = new(NetworkMutationStatus.Unknown, false, "");
        }

        var refresh = InventoryRefresh.Succeeded;
        try
        {
            State = NetworkInventoryState.Reading;
            Status = strings.GetString("NetworksLoading");
            var refreshed = await read(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (refreshed.Session != plan.Session ||
                connectedSession != plan.Session || reader?.Target != plan.Session)
                throw new InvalidOperationException("The connected session changed during refresh.");
            ApplyMutation(refreshed, capabilities);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            ClearInventory();
            State = NetworkInventoryState.Failed;
            Status = strings.GetString("NetworksReadFailed");
            refresh = InventoryRefresh.Failed;
        }

        Outcome.Show(result.Status switch
        {
            NetworkMutationStatus.Succeeded =>
                new(OperationResult.Succeeded, strings.GetString("NetworksDeleteSucceeded")),
            NetworkMutationStatus.Unknown => OperationReport.Unknown(strings, target.Name),
            NetworkMutationStatus.NotAttempted => new(OperationResult.NotStarted,
                strings.GetString("NetworksDeleteFailed"), strings.GetString("OutcomeNothingChanged")),
            _ => OperationReport.Failed(strings, "NetworksDeleteFailed", target.Name)
        }, plan.Session, refresh);
        return result.Status == NetworkMutationStatus.Succeeded && refresh == InventoryRefresh.Succeeded;
    }

    private void ClearInventory()
    {
        observedItems = null;
        capturedAt = null;
        mutationInventory = null;
        mutationCapabilities = null;
        OnPropertyChanged(nameof(HasInventory));
        Items = [];
        NotifyReadActionChanged();
        NotifyCreateChanged();
    }

    private void Filter()
    {
        var query = SearchText.Trim();
        var prepared = (observedItems ?? []).Select(row =>
        {
            var plan = TryCreateRemovePlan(row.Id);
            var canUseIdentity = !string.IsNullOrWhiteSpace(row.Id) &&
                !row.Id.StartsWith('-') &&
                !row.Id.Any(character => char.IsWhiteSpace(character) || char.IsControl(character));
            var executable = !IsBusy && State == NetworkInventoryState.Ready &&
                canUseIdentity && connectedSession is not null &&
                mutationInventory?.Session == connectedSession &&
                plan?.IsExecutable == true;
            var connect = AttachmentAvailability(row.Id, NetworkAttachmentAction.Connect);
            var disconnect = AttachmentAvailability(row.Id, NetworkAttachmentAction.Disconnect);
            return row with
            {
                CanDelete = executable,
                DeleteUnavailableReason = DeleteUnavailableReason(
                    plan, row, canUseIdentity, executable),
                CanConnect = connect.Can,
                ConnectUnavailableReason = connect.Reason,
                CanDisconnect = disconnect.Can,
                DisconnectUnavailableReason = disconnect.Reason,
                Endpoints = row.Endpoints.Select(endpoint =>
                {
                    var endpointDisconnect = AttachmentAvailability(
                        row.Id, NetworkAttachmentAction.Disconnect, endpoint.Id);
                    return endpoint with
                    {
                        CanViewContainer = ResolveContainerById(endpoint.Id) is not null,
                        ViewContainerToolTip = ResolveContainerById(endpoint.Id) is null
                            ? strings.GetString("NetworksEndpointViewContainerUnavailable")
                            : strings.GetString("NetworksEndpointViewContainerTooltip"),
                        CanDisconnect = endpointDisconnect.Can,
                        DisconnectUnavailableReason = endpointDisconnect.Reason
                    };
                }).ToArray()
            };
        }).ToArray();
        var matches = prepared.Where(row =>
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
        if (State == NetworkInventoryState.Ready && observedItems is not null)
            Status = SnapshotCaption();
        NotifyCreateChanged();
    }

    private void NotifyReadActionChanged()
    {
        OnPropertyChanged(nameof(ReadActionText));
        OnPropertyChanged(nameof(ReadActionName));
    }

    private void ApplyMutation(
        NetworkMutationInventory snapshot, RuntimeCapabilityContext capabilities)
    {
        mutationInventory = snapshot;
        mutationCapabilities = capabilities;
        availableTarget = snapshot.Session;
        capturedAt = now();
        observedItems = ToItems(snapshot.Items);
        NotifyReadActionChanged();
        OnPropertyChanged(nameof(HasInventory));
        State = NetworkInventoryState.Ready;
        Status = SnapshotCaption();
        Filter();
    }

    private NetworkListItem[] ToItems(IReadOnlyList<NetworkInspect> networks)
        => ToItems(networks.Select(network => new NetworkMutationInventoryItem(network, null)).ToArray());

    private NetworkListItem[] ToItems(IReadOnlyList<NetworkMutationInventoryItem> items)
    {
        // Distinct IDs can share their first 12 characters, so a later row takes a numeric suffix to stay unique.
        var automationIds = new HashSet<string>(StringComparer.Ordinal);
        var help = strings.GetString("NetworksEndpointsHelp");
        return items.Select(item =>
        {
            var network = item.Network;
            var row = new NetworkListItem(
                network.Name, network.Id, $"{network.Driver} / {network.Scope}", []);
            var idSuffix = row.ShortId;
            for (var suffix = 2; !automationIds.Add(idSuffix); suffix++)
                idSuffix = $"{row.ShortId}_{suffix}";
            var endpointAutomationIds = new HashSet<string>(StringComparer.Ordinal);
            var endpoints = network.Containers.Select(container =>
            {
                var endpoint = new NetworkEndpointListItem(container.Value.Name, container.Key);
                var endpointSuffix = endpoint.ShortId;
                for (var suffix = 2; !endpointAutomationIds.Add(endpointSuffix); suffix++)
                    endpointSuffix = $"{endpoint.ShortId}_{suffix}";
                var canView = ResolveContainerById(endpoint.Id) is not null;
                return endpoint with
                {
                    FullIdAccessibleName = string.Format(CultureInfo.CurrentCulture,
                        strings.GetString("NetworksEndpointIdName"), endpoint.Id),
                    CopyAutomationId = endpointCopyAutomationIdPrefix + idSuffix + "_" + endpointSuffix,
                    CopyAccessibleName = string.Format(CultureInfo.CurrentCulture,
                        strings.GetString("NetworksEndpointCopyIdName"), endpoint.Name, endpoint.Id),
                    ViewContainerAutomationId =
                        endpointViewContainerAutomationIdPrefix + idSuffix + "_" + endpointSuffix,
                    ViewContainerAccessibleName = string.Format(CultureInfo.CurrentCulture,
                        strings.GetString("NetworksEndpointViewContainerName"), endpoint.Name, endpoint.Id),
                    DisconnectAutomationId =
                        endpointDisconnectAutomationIdPrefix + idSuffix + "_" + endpointSuffix,
                    DisconnectReasonAutomationId =
                        endpointDisconnectAutomationIdPrefix + idSuffix + "_" + endpointSuffix + "_Reason",
                    Gate = operationGate,
                    DisconnectAccessibleName = string.Format(CultureInfo.CurrentCulture,
                        strings.GetString("NetworksEndpointDisconnectName"), endpoint.Name, network.Name, endpoint.Id),
                    CanViewContainer = canView,
                    ViewContainerToolTip = canView
                        ? strings.GetString("NetworksEndpointViewContainerTooltip")
                        : strings.GetString("NetworksEndpointViewContainerUnavailable")
                };
            }).ToArray();
            var badge = EndpointCountText(network.Containers.Count);
            return row with
            {
                Driver = network.Driver,
                Endpoints = endpoints,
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
                ActionsAutomationId = actionsAutomationIdPrefix + idSuffix,
                MoreAutomationId = moreAutomationIdPrefix + idSuffix,
                DeleteAutomationId = deleteAutomationIdPrefix + idSuffix,
                DeleteReasonAutomationId = deleteAutomationIdPrefix + idSuffix + "_Reason",
                ConnectAutomationId = connectAutomationIdPrefix + idSuffix,
                ConnectReasonAutomationId = connectAutomationIdPrefix + idSuffix + "_Reason",
                DisconnectAutomationId = disconnectAutomationIdPrefix + idSuffix,
                DisconnectReasonAutomationId = disconnectAutomationIdPrefix + idSuffix + "_Reason",
            };
        }).ToArray();
    }

    private ContainerSummary? ResolveContainerById(string id)
    {
        ContainerSummary? result = null;
        foreach (var container in containerInventory ?? [])
        {
            if (!string.Equals(container.Id, id, StringComparison.Ordinal))
                continue;
            if (result is not null)
                return null;
            result = container;
        }
        return result;
    }

    private string SnapshotCaption()
    {
        var total = observedItems?.Length ?? 0;
        var count = string.Format(CultureInfo.CurrentCulture,
            strings.GetString(total == 1 ? "NetworksCountSingular" : "NetworksCount"), Items.Count, total);
        var caption = string.Format(CultureInfo.CurrentCulture,
            strings.GetString("NetworksSnapshotCaption"), count);
        return capturedAt is { } time
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksSnapshotCaptionTimed"),
                caption, time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture))
            : caption;
    }

    private NetworkMutationPlan? TryCreateRemovePlan(string id)
    {
        if (mutationInventory is null || mutationCapabilities is null)
            return null;
        try
        {
            return NetworkMutationPlanner.CreateRemovePlan(
                mutationInventory, id, mutationCapabilities);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private string DeleteUnavailableReason(
        NetworkMutationPlan? plan,
        NetworkListItem row,
        bool canUseIdentity,
        bool executable)
    {
        if (executable)
            return "";
        if (!canUseIdentity)
            return strings.GetString("NetworksDeleteUnavailableIdentity");
        if (plan is not null && plan.BlockedReasons.Any(
                reason => reason.Code == NetworkMutationBlockCode.BuiltIn))
            return strings.GetString("NetworksDeleteUnavailableBuiltIn");
        if (plan is not null && plan.BlockedReasons.Any(
                reason => reason.Code == NetworkMutationBlockCode.Attached))
            return string.Format(CultureInfo.CurrentCulture,
                strings.GetString("NetworksDeleteUnavailableAttached"),
                plan.AttachedContainerCount ?? 0);
        if (plan is not null && plan.BlockedReasons.Any(
                reason => reason.Code == NetworkMutationBlockCode.AttachmentUnknown))
            return strings.GetString("NetworksDeleteUnavailableUnknown");
        if (plan is not null && plan.BlockedReasons.Any(
                reason => reason.Code == NetworkMutationBlockCode.CapabilityUnavailable))
            return strings.GetString("NetworksDeleteUnavailableCapability");
        if (connectedSession is null || connectedSession != reader?.Target)
            return strings.GetString("NetworksDeleteUnavailableDisconnected");
        return strings.GetString("NetworksDeleteUnavailable");
    }

    private string EndpointCountText(int count) => count switch
    {
        0 => strings.GetString("NetworksEndpointCountZero"),
        1 => strings.GetString("NetworksEndpointCountSingular"),
        _ => string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksEndpointCountPlural"), count)
    };
}
