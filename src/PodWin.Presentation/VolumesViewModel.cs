using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

public enum VolumeInventoryState
{
    NotConnected,
    NotRead,
    Loading,
    Ready,
    Failed,
    Stale
}

public sealed partial class VolumesViewModel(IUiStrings strings, Func<DateTimeOffset>? utcNow = null)
    : ObservableObject, IPageVoices
{
    private IReadOnlyList<VolumeSummary>? volumes;
    private VolumeInventory? mutationInventory;
    private RuntimeCapabilityContext? mutationCapabilities;
    private DateTimeOffset? capturedAt;
    private (VolumeInventoryState State, DateTimeOffset? Snapshot)? filteredAt;
    private RuntimeSession? connectedSession;
    private HashSet<VolumeListItem> visibleRows = new(ReferenceEqualityComparer.Instance);
    private HashSet<string> uniqueNames = new(StringComparer.Ordinal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
    public partial bool IsSessionConnected { get; private set; }

    /// <summary>
    /// The connected session is the one that PodWin created, and it runs now. PodWin creates a volume only there, like a
    /// network. The window sets it from the owner's state. It is off until it is set, and for every other session.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    [NotifyPropertyChangedFor(nameof(CreateUnavailableReason))]
    [NotifyPropertyChangedFor(nameof(CreateNotice))]
    [NotifyPropertyChangedFor(nameof(IsCreateNoticeVisible))]
    public partial bool IsOwnedSession { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateLinkText))]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
    public partial RuntimeAvailability RuntimeAvailability { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseRows))]
    [NotifyPropertyChangedFor(nameof(CanInspectSelected))]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    [NotifyPropertyChangedFor(nameof(CreateUnavailableReason))]
    [NotifyPropertyChangedFor(nameof(CreateNotice))]
    [NotifyPropertyChangedFor(nameof(IsCreateNoticeVisible))]
    public partial bool CanRefresh { get; set; }

    [ObservableProperty]
    public partial VolumeInventoryState InventoryState { get; private set; } =
        VolumeInventoryState.NotConnected;

    [ObservableProperty]
    public partial string InventoryStatus { get; private set; } =
        strings.GetString("VolumesNotConnected");

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial int SortIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<VolumeListItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInspectSelected))]
    [NotifyPropertyChangedFor(nameof(CanDeleteSelected))]
    public partial VolumeListItem? SelectedVolume { get; set; }

    [ObservableProperty]
    public partial string EmptyStateTitle { get; private set; } =
        strings.GetString("VolumesEmptyTitleNotConnected");

    [ObservableProperty]
    public partial string EmptyStateSubtitle { get; private set; } =
        strings.GetString("VolumesEmptySubtitleNotConnected");

    /// <summary>Why a deletion could not start. What a deletion did is in <see cref="Outcome"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeleteStatusVisible))]
    public partial string DeleteStatus { get; private set; } = "";

    public bool IsDeleteStatusVisible => DeleteStatus.Length > 0;

    /// <summary>The latest deletion and the list read that followed it.</summary>
    public OutcomeBannerViewModel Outcome { get; } = new(strings, utcNow);

    public string ConnectActionText => strings.GetString("EmptyStateConnectActionText");
    public EmptyStateActionKind EmptyStateAction => RuntimeAvailability != RuntimeAvailability.Available
        ? EmptyStateActionKind.Unavailable
        : InventoryState switch
        {
            VolumeInventoryState.NotConnected => EmptyStateActionKind.Connect,
            VolumeInventoryState.NotRead => EmptyStateActionKind.Read,
            VolumeInventoryState.Ready when volumes is { Count: > 0 } && Items.Count == 0
                => EmptyStateActionKind.ClearFilters,
            _ => EmptyStateActionKind.None
        };
    public string EmptyStateActionText => EmptyStateAction switch
    {
        EmptyStateActionKind.Connect => ConnectActionText,
        EmptyStateActionKind.Read => strings.GetString("VolumesReadInventoryAction"),
        EmptyStateActionKind.ClearFilters => strings.GetString("EmptyStateClearFiltersActionText"),
        _ => ""
    };
    public bool IsEmptyStateActionVisible => EmptyStateAction is
        EmptyStateActionKind.Connect or EmptyStateActionKind.Read or EmptyStateActionKind.OpenSessionControls
            or EmptyStateActionKind.ClearFilters;
    public bool IsConnectActionVisible => EmptyStateAction == EmptyStateActionKind.Connect;
    public bool IsInventoryToolbarVisible =>
        RuntimeAvailability == RuntimeAvailability.Available && IsSessionConnected;
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsEmptyStateVisible =>
        Items.Count == 0 && RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
    public bool IsListVisible => Items.Count > 0;
    public bool IsLoading => InventoryState == VolumeInventoryState.Loading;
    public bool IsStatusVisible => HasInventory ||
        InventoryState is VolumeInventoryState.Failed or VolumeInventoryState.Stale;
    public bool IsInventoryStatusVisible => InventoryState != VolumeInventoryState.Ready &&
        IsStatusVisible;
    public bool IsCountVisible => HasInventory;
    public bool IsStale => InventoryState == VolumeInventoryState.Stale;
    public bool HasInventory => volumes is not null;

    // What VoiceOrder needs to know about this page.
    public bool IsTransferRunning => false;
    public bool IsListCurrent => IsSessionConnected && InventoryState == VolumeInventoryState.Ready;
    public bool IsListOutOfDate => InventoryState is VolumeInventoryState.Failed or VolumeInventoryState.Stale;
    public bool IsReadLineShown => IsStatusVisible;

    // The count line shows the count of the filtered list. The person's filter changes it without a read, and only a read
    // moves the state or the snapshot, so these two tell the two causes apart.
    public bool CountFollowsFilter => filteredAt is { } basis && basis.State == InventoryState && basis.Snapshot == capturedAt;

    /// <summary>
    /// The names in the list of this session's volumes, or null when that list isn't current. The Run form chooses a volume
    /// from it, and a list that isn't current says nothing about any volume.
    /// </summary>
    public IReadOnlyList<string>? CurrentVolumeNames(RuntimeSession session) =>
        IsListCurrent && volumes is not null && Equals(connectedSession, session)
            ? [.. volumes.Select(volume => volume.Name)]
            : null;
    public bool CanUseRows => CanRefresh && IsListCurrent;
    public bool CanInspectSelected => SelectedVolume is { } row && CanUseIdentity(row);
    public bool CanDeleteSelected => SelectedVolume is { } row && CanDelete(row);
    public bool IsEmpty => Items.Count == 0;
    public int FilteredCount => Items.Count;
    public int TotalCount => volumes?.Count ?? 0;
    public string ItemCountText => volumes is null
        ? strings.GetString("VolumesCountUnknown")
        : Format(
            InventoryState is VolumeInventoryState.Stale or VolumeInventoryState.Loading
                ? TotalCount == 1 ? "VolumesCountSingularLastKnown" : "VolumesCountLastKnown"
                : TotalCount == 1 ? "VolumesCountSingular" : "VolumesCount",
            FilteredCount, TotalCount);
    public string InventoryCaption
    {
        get
        {
            var caption = Format("VolumesSnapshotCaption", ItemCountText);
            return capturedAt is { } time
                ? Format("VolumesSnapshotCaptionTimed",
                    caption, time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
                : caption;
        }
    }

    public static string RowAccessibleName(VolumeListItem item, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("VolumesRowAccessibleName"),
            Display(item.Name, strings), Display(item.Driver, strings), Display(item.Scope, strings),
            Display(item.Mountpoint, strings), Display(item.Size, strings));

    public static string RowDetailsName(VolumeListItem item, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("VolumesRowDetailsName"),
            Display(item.Name, strings));

    public static string Display(string? value, IUiStrings strings) =>
        string.IsNullOrWhiteSpace(value) ? strings.GetString("VolumesNotReported") : value;

    [RelayCommand]
    private void ClearFilters() => SearchText = "";

    partial void OnSearchTextChanged(string value) => FilterByPerson();
    partial void OnSortIndexChanged(int value) => FilterByPerson();
    partial void OnRuntimeAvailabilityChanged(RuntimeAvailability value) => Filter();

    private void FilterByPerson()
    {
        // What the person types or chooses is theirs: the read that settles a create does not clear it afterwards.
        revealUnconfirmedCreate = false;
        Filter();
        filteredAt = (InventoryState, capturedAt);
    }

    public bool CanUseIdentity(VolumeListItem row) =>
        CanUseRows && visibleRows.Contains(row) &&
        !string.IsNullOrWhiteSpace(row.Name) && !row.Name.StartsWith('-') &&
        !row.Name.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) &&
        uniqueNames.Contains(row.Name);

    // A row says what the list knows about its volume. Only this check also asks whether PodWin is busy, because rows
    // are built during a read and aren't rebuilt when it ends.
    public bool CanDelete(VolumeListItem row) =>
        CanUseIdentity(row) && row.CanDelete;

    public void SetSelection(IEnumerable<VolumeListItem> rows)
    {
        var requested = rows.ToHashSet(ReferenceEqualityComparer.Instance);
        var selected = Items.FirstOrDefault(requested.Contains);
        if (ReferenceEquals(SelectedVolume, selected))
            return;
        // The page passes only what the person chose. A read that settles a create later does not take that choice from them.
        revealUnconfirmedCreate = false;
        SelectedVolume = selected;
    }

    public void SetSessionConnected(bool connected, RuntimeSession? session = null)
    {
        DeleteStatus = "";
        var next = connected ? session : null;
        // The window says again which session is the one that PodWin created; any other session starts as not owned.
        if (next != connectedSession)
            IsOwnedSession = false;
        connectedSession = next;
        Outcome.SetConnectedSession(connectedSession);
        if (IsSessionConnected == connected)
            return;
        IsSessionConnected = connected;
        volumes = null;
        mutationInventory = null;
        mutationCapabilities = null;
        capturedAt = null;
        visibleRows = new(ReferenceEqualityComparer.Instance);
        uniqueNames = new(StringComparer.Ordinal);
        SelectedVolume = null;
        Items = [];
        SetState(connected ? VolumeInventoryState.NotRead : VolumeInventoryState.NotConnected);
        OnPropertyChanged(nameof(CanUseRows));
        OnPropertyChanged(nameof(CanInspectSelected));
        OnPropertyChanged(nameof(CanDeleteSelected));
    }

    public async Task<IReadOnlyList<VolumeSummary>> ReadInventoryAsync(
        Func<CancellationToken, Task<IReadOnlyList<VolumeSummary>>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (!IsSessionConnected)
            throw new InvalidOperationException("Connect to an exact session before reading volume inventory.");
        SetState(VolumeInventoryState.Loading);
        try
        {
            var rows = await read(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Apply(rows);
            return rows;
        }
        catch
        {
            SetState(volumes is null ? VolumeInventoryState.Failed : VolumeInventoryState.Stale);
            throw;
        }
    }

    public async Task<VolumeInventory> ReadMutationInventoryAsync(
        Func<CancellationToken, Task<VolumeInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (!IsSessionConnected)
            throw new InvalidOperationException("Connect to an exact session before reading volume inventory.");
        SetState(VolumeInventoryState.Loading);
        VolumeInventory snapshot;
        string? settledCreate = null;
        try
        {
            snapshot = await read(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Apply(snapshot, capabilities);
            if (Outcome.NoteRefreshed(snapshot.Session, snapshot.CapturedAt, ObservedCreate(snapshot)))
                settledCreate = SettledCreate(snapshot);
        }
        catch
        {
            SetState(volumes is null ? VolumeInventoryState.Failed : VolumeInventoryState.Stale);
            Outcome.NoteRefreshFailed(connectedSession);
            throw;
        }

        // The list is current, so the row that it shows is selected and brought into view, as when the list was read at once.
        if (settledCreate is not null)
            SelectCreated(settledCreate);
        return snapshot;
    }

    public async Task<bool> DeleteAsync(
        VolumeListItem row,
        Func<ConsentContent, CancellationToken, Task<bool>> confirm,
        Func<VolumeMutationPlan, VolumeMutationConsent, CancellationToken,
            Task<VolumeMutationExecutionResult>> execute,
        Func<CancellationToken, Task<VolumeInventory>> read,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        DeleteStatus = "";
        Outcome.Dismiss();
        unconfirmedCreate = null;
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        var target = Items.SingleOrDefault(item =>
            string.Equals(item.Name, row.Name, StringComparison.Ordinal));
        if (target is null || !target.CanDelete || mutationInventory is null || !IsSessionConnected)
        {
            DeleteStatus = target is null || string.IsNullOrWhiteSpace(target.DeleteUnavailableReason)
                ? strings.GetString("VolumesDeleteUnavailable")
                : target.DeleteUnavailableReason;
            return false;
        }

        var plan = VolumeMutationPlanner.CreateRemovePlan(mutationInventory, [target.Name], capabilities);
        if (!await confirm(VolumeConsentText.Remove(strings, target.Volume, plan), cancellationToken))
            return false;

        VolumeMutationExecutionResult result;
        try
        {
            result = await execute(
                plan, new(plan.Session, [target.Name]), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CommandNotStartedException stopped)
        {
            // A check ended it before the command, so nothing was changed and there is no list to read again.
            Outcome.Show(new OperationReport(OperationResult.NotStarted, strings.GetString("VolumesDeleteFailed"),
                CommandNotStartedText.For(strings, stopped.Reason)), connectedSession);
            return false;
        }
        catch
        {
            result = new([new(target.Name, VolumeMutationItemStatus.Unknown,
                string.Empty)], WasCanceled: false);
        }

        var refresh = InventoryRefresh.Succeeded;
        try
        {
            await ReadMutationInventoryAsync(read, capabilities, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            refresh = InventoryRefresh.Failed;
        }

        var status = result.Items.Single().Status;
        Outcome.Show(status switch
        {
            VolumeMutationItemStatus.Succeeded =>
                new(OperationResult.Succeeded, strings.GetString("VolumesDeleteSucceeded")),
            VolumeMutationItemStatus.Unknown => OperationReport.Unknown(strings, target.Name),
            VolumeMutationItemStatus.NotAttempted => new(OperationResult.NotStarted,
                strings.GetString("VolumesDeleteFailed"), strings.GetString("OutcomeNothingChanged")),
            _ => OperationReport.Failed(strings, "VolumesDeleteFailed", target.Name)
        }, plan.Session, refresh);
        return status == VolumeMutationItemStatus.Succeeded && refresh == InventoryRefresh.Succeeded;
    }

    public void Apply(VolumeInventory snapshot, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(capabilities);
        Apply(snapshot.Items.Select(item => item.Volume).ToArray(), snapshot.CapturedAt);
        mutationInventory = snapshot;
        mutationCapabilities = capabilities;
        Filter();
    }

    public void Apply(IReadOnlyList<VolumeSummary> rows, DateTimeOffset? capturedAt = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        mutationInventory = null;
        mutationCapabilities = null;
        rows = ReuseUnchangedRows(rows);
        volumes = rows;
        this.capturedAt = capturedAt;
        uniqueNames = rows.GroupBy(row => row.Name, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);
        SetState(VolumeInventoryState.Ready);
    }

    private IReadOnlyList<VolumeSummary> ReuseUnchangedRows(IReadOnlyList<VolumeSummary> rows)
    {
        if (volumes is null || rows.Count == 0 || volumes.Count == 0)
            return rows;
        var previous = new Dictionary<string, Queue<VolumeSummary>>(StringComparer.Ordinal);
        foreach (var row in volumes)
        {
            if (!previous.TryGetValue(row.Name, out var queue))
                previous[row.Name] = queue = new();
            queue.Enqueue(row);
        }
        var reused = new VolumeSummary[rows.Count];
        var identical = rows.Count == volumes.Count;
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (previous.TryGetValue(row.Name, out var queue) &&
                queue.FirstOrDefault(candidate => Equivalent(candidate, row)) is { } match)
            {
                var remaining = queue.ToArray().Where(candidate => !ReferenceEquals(candidate, match)).ToArray();
                queue.Clear();
                foreach (var candidate in remaining)
                    queue.Enqueue(candidate);
                reused[index] = match;
            }
            else
            {
                reused[index] = row;
            }
            identical = identical && ReferenceEquals(reused[index], volumes[index]);
        }
        return identical ? volumes : reused;
    }

    private static bool Equivalent(VolumeSummary left, VolumeSummary right) =>
        left.Name == right.Name && left.Driver == right.Driver && left.Scope == right.Scope &&
        left.Mountpoint == right.Mountpoint && left.Size == right.Size &&
        left.Availability == right.Availability && left.Group == right.Group &&
        left.Labels == right.Labels && left.Links == right.Links && left.Status == right.Status;

    private void SetState(VolumeInventoryState state)
    {
        InventoryState = state;
        InventoryStatus = state switch
        {
            VolumeInventoryState.Loading => strings.GetString(volumes is null
                ? "VolumesLoadingInitial" : "VolumesLoadingRefresh"),
            VolumeInventoryState.Failed => strings.GetString("VolumesReadFailed"),
            VolumeInventoryState.Stale => strings.GetString("VolumesReadStale"),
            VolumeInventoryState.Ready => strings.GetString("VolumesSnapshot"),
            VolumeInventoryState.NotRead => strings.GetString("VolumesNotRead"),
            _ => strings.GetString("VolumesNotConnected")
        };
        Filter();
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(CanUseRows));
        OnPropertyChanged(nameof(CanInspectSelected));
        OnPropertyChanged(nameof(CanDeleteSelected));
        NotifyCreateChanged();
    }

    private void Filter()
    {
        var query = SearchText.Trim();
        var snapshotItems = (volumes ?? []).Select((row, index) => (Row: row, Index: index)).ToArray();
        var keys = volumes is null ? [] : VolumeRowKeys.Assign(volumes);
        var candidates = snapshotItems.Select(entry =>
        {
            var detail = mutationInventory?.Items.FirstOrDefault(item =>
                string.Equals(item.Volume.Name, entry.Row.Name, StringComparison.Ordinal));
            VolumeMutationPlan? plan = detail is not null && mutationCapabilities is not null
                ? TryCreateRemovePlan(detail.Volume.Name)
                : null;
            var hasSafeIdentity = !string.IsNullOrWhiteSpace(entry.Row.Name) &&
                !entry.Row.Name.StartsWith('-') &&
                !entry.Row.Name.Any(character =>
                    char.IsWhiteSpace(character) || char.IsControl(character)) &&
                uniqueNames.Contains(entry.Row.Name);
            var canDelete = IsListCurrent && hasSafeIdentity && plan?.IsExecutable == true;
            var item = new VolumeListItem(entry.Row, keys[entry.Index])
            {
                ReferencingContainerCount = detail?.ReferencingContainerCount,
                CanDelete = canDelete,
                DeleteUnavailableReason = DeleteUnavailableReason(
                    plan, detail, IsListCurrent, hasSafeIdentity)
            };
            return item with { DetailsAccessibleName = RowDetailsName(item, strings) };
        });
        var matches = candidates.Where(row =>
            query.Length == 0 ||
            row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Driver.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Scope.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Mountpoint.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Size.Contains(query, StringComparison.OrdinalIgnoreCase));
        var ordered = SortIndex switch
        {
            1 => matches.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase),
            2 => matches.OrderBy(row => row.Driver, StringComparer.OrdinalIgnoreCase),
            3 => matches.OrderBy(row => row.Scope, StringComparer.OrdinalIgnoreCase),
            4 => matches.OrderBy(row => row.Mountpoint, StringComparer.OrdinalIgnoreCase),
            5 => matches.OrderBy(row => SizeValue(row.Size) is null)
                .ThenByDescending(row => SizeValue(row.Size)),
            6 => matches.OrderBy(row => SizeValue(row.Size) is null)
                .ThenBy(row => SizeValue(row.Size)),
            _ => matches.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
        };
        var previousItems = Items.ToDictionary(row => (row.Volume, row.RowAutomationId), row => row,
            comparer: null);
        var sorted = ordered
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Driver, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Mountpoint, StringComparer.OrdinalIgnoreCase)
            .Select(row => previousItems.TryGetValue((row.Volume, row.RowAutomationId), out var previous)
                ? previous.ReferencingContainerCount == row.ReferencingContainerCount &&
                    previous.CanDelete == row.CanDelete &&
                    previous.DeleteUnavailableReason == row.DeleteUnavailableReason
                    ? previous
                    : previous with
                    {
                        ReferencingContainerCount = row.ReferencingContainerCount,
                        CanDelete = row.CanDelete,
                        DeleteUnavailableReason = row.DeleteUnavailableReason,
                        DetailsAccessibleName = row.DetailsAccessibleName
                    }
                : row)
            .ToArray();
        if (sorted.Length != Items.Count ||
            sorted.Where((row, index) =>
                row.Volume != Items[index].Volume ||
                row.RowAutomationId != Items[index].RowAutomationId ||
                row.CanDelete != Items[index].CanDelete ||
                row.ReferencingContainerCount != Items[index].ReferencingContainerCount ||
                row.DeleteUnavailableReason != Items[index].DeleteUnavailableReason).Any())
            Items = sorted;
        visibleRows = new HashSet<VolumeListItem>(Items, ReferenceEqualityComparer.Instance);
        if (SelectedVolume is not null && !Items.Any(row => ReferenceEquals(row, SelectedVolume)))
            SelectedVolume = null;
        UpdateEmptyState();
        OnPropertyChanged(nameof(IsConnectActionVisible));
        OnPropertyChanged(nameof(EmptyStateAction));
        OnPropertyChanged(nameof(EmptyStateActionText));
        OnPropertyChanged(nameof(IsEmptyStateActionVisible));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(IsListVisible));
        OnPropertyChanged(nameof(IsStatusVisible));
        OnPropertyChanged(nameof(IsInventoryStatusVisible));
        OnPropertyChanged(nameof(IsCountVisible));
        OnPropertyChanged(nameof(IsStale));
        OnPropertyChanged(nameof(HasInventory));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(FilteredCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(ItemCountText));
        OnPropertyChanged(nameof(InventoryCaption));
        OnPropertyChanged(nameof(CanInspectSelected));
        OnPropertyChanged(nameof(CanDeleteSelected));
        NotifyCreateChanged();
    }

    private void UpdateEmptyState()
    {
        if (Items.Count > 0)
        {
            EmptyStateTitle = "";
            EmptyStateSubtitle = "";
            return;
        }

        if (RuntimeAvailability != RuntimeAvailability.Available)
        {
            EmptyStateTitle = RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability);
            EmptyStateSubtitle = RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability);
            return;
        }

        var suffix = InventoryState switch
        {
            VolumeInventoryState.NotConnected => "NotConnected",
            VolumeInventoryState.NotRead => "NotRead",
            VolumeInventoryState.Loading => "Loading",
            VolumeInventoryState.Failed => "Unavailable",
            VolumeInventoryState.Stale => volumes?.Count > 0 ? "StaleFiltered" : "Stale",
            _ => volumes?.Count > 0 ? "NoMatches" : "NoItems"
        };
        EmptyStateTitle = strings.GetString("VolumesEmptyTitle" + suffix);
        EmptyStateSubtitle = strings.GetString("VolumesEmptySubtitle" + suffix);
    }

    private string DeleteUnavailableReason(
        VolumeMutationPlan? plan, VolumeInventoryItem? item, bool isListCurrent, bool hasSafeIdentity)
    {
        if (isListCurrent && hasSafeIdentity && plan?.IsExecutable == true)
            return "";
        if (!hasSafeIdentity)
            return strings.GetString("VolumesDeleteUnavailableUsage");
        if (!isListCurrent && plan?.IsExecutable == true)
            return strings.GetString("VolumesDeleteUnavailable");
        if (plan?.BlockedReasons.Any(reason =>
                reason.Code == VolumeMutationBlockCode.InUse) == true)
            return Format("VolumesDeleteUnavailableInUse",
                item?.ReferencingContainerCount ?? 0);
        return strings.GetString(plan is null
            ? "VolumesDeleteUnavailableUsage"
            : plan.BlockedReasons.Any(reason =>
                reason.Code is VolumeMutationBlockCode.UsageUnknown or
                    VolumeMutationBlockCode.UsageUnavailable)
                ? "VolumesDeleteUnavailableUsage"
                : "VolumesDeleteUnavailableCapability");
    }

    private VolumeMutationPlan? TryCreateRemovePlan(string name)
    {
        try
        {
            return VolumeMutationPlanner.CreateRemovePlan(
                mutationInventory!, [name], mutationCapabilities!);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private string Format(string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);

    private static decimal? SizeValue(string size)
    {
        var parts = size.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 2 ||
            !decimal.TryParse(parts[0], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value) ||
            value < 0)
            return null;
        if (parts.Length == 1)
            return value;

        var unit = parts[1].ToUpperInvariant();
        var exponent = -1;
        var baseValue = 1000m;
        if (unit.Length == 1 && unit[0] == 'B')
        {
            baseValue = 1;
            exponent = 0;
        }
        else if (unit.Length is 2 or 3 &&
            unit[^1] == 'B' &&
            (unit.Length == 2 || unit[1] == 'I'))
        {
            baseValue = unit.Length == 2 ? 1000m : 1024m;
            exponent = unit[0] switch
            {
                'K' => 1,
                'M' => 2,
                'G' => 3,
                'T' => 4,
                'P' => 5,
                _ => -1
            };
        }
        if (exponent < 0)
            return null;
        try
        {
            for (var index = 0; index < exponent; index++)
                value = checked(value * baseValue);
            return value;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
