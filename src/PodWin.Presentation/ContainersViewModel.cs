using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ContainersViewModel : ObservableObject, IPageVoices
{
    private readonly IUiStrings strings;
    private IReadOnlyList<ContainerSummary>? containers;
    private HashSet<ContainerSummary> visibleRows = new(ReferenceEqualityComparer.Instance);
    private HashSet<string> uniqueContainerIds = new(StringComparer.Ordinal);
    private ContainerInventoryState inventoryState;
    private InventoryStaleReason? staleReason;
    private DateTimeOffset? capturedAt;
    private DateTimeOffset? sessionStoppedAt;

    public ContainersViewModel(IUiStrings strings, TimeProvider? timeProvider = null)
    {
        this.strings = strings;
        Outcome = new(strings, timeProvider is null ? null : timeProvider.GetUtcNow);
        Outcome.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(OutcomeBannerViewModel.OffersRefresh))
                OnPropertyChanged(nameof(IsStaleNoticeVisible));
        };
        InventoryStatus = strings.GetString("ContainersNotConnected");
        UpdateEmptyState();
    }

    /// <summary>The latest container action and the list read that followed it.</summary>
    public OutcomeBannerViewModel Outcome { get; }

    /// <summary>
    /// A read of the shared inventory failed. Unlike a state change, it's raised for every failure, so a second
    /// failed refresh is still reported. The argument is the session that was read.
    /// </summary>
    public event EventHandler<RuntimeSession?>? ReadFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsDisconnectedEmptyStateVisible))]
    public partial bool SuppressDisconnectedEmptyState { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDisconnectedEmptyStateVisible))]
    public partial bool SuppressPrerequisiteBlockedEmptyState { get; set; }

    public ContainerInventoryState InventoryState
    {
        get => inventoryState;
        private set
        {
            if (inventoryState == value)
                return;
            inventoryState = value;
            OnPropertyChanged(nameof(StaleSnapshotMessage));
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsStale));
            OnPropertyChanged(nameof(IsSnapshotStale));
            OnPropertyChanged(nameof(IsStaleNoticeVisible));
            OnPropertyChanged(nameof(IsStatusVisible));
        }
    }

    public InventoryStaleReason? StaleReason
    {
        get => staleReason;
        private set
        {
            if (staleReason == value)
                return;
            staleReason = value;
            OnPropertyChanged(nameof(StaleSnapshotMessage));
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    public partial string InventoryStatus { get; private set; } = "";

    public DateTimeOffset? CapturedAt
    {
        get => capturedAt;
        private set
        {
            if (Nullable.Equals(capturedAt, value))
                return;
            capturedAt = value;
            OnPropertyChanged(nameof(StaleSnapshotMessage));
            OnPropertyChanged();
        }
    }

    public DateTimeOffset? SessionStoppedAt
    {
        get => sessionStoppedAt;
        private set
        {
            if (Nullable.Equals(sessionStoppedAt, value))
                return;
            sessionStoppedAt = value;
            if (IsSnapshotStale && containers is { Count: > 0 })
                InventoryStatus = "";
            OnPropertyChanged(nameof(StaleSnapshotMessage));
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSessionStopped));
            OnPropertyChanged(nameof(IsSnapshotStale));
            OnPropertyChanged(nameof(IsStaleNoticeVisible));
            OnPropertyChanged(nameof(CanReadLogs));
            OnPropertyChanged(nameof(CanCopyIds));
            OnPropertyChanged(nameof(CanUseRows));
        }
    }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial bool OnlyRunning { get; set; }

    [ObservableProperty]
    public partial int SortIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ContainerSummary> Items { get; private set; } = [];

    public IReadOnlyList<ContainerSummary>? InventoryItems => containers;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedContainer))]
    [NotifyPropertyChangedFor(nameof(CanReadLogs))]
    [NotifyPropertyChangedFor(nameof(CanCopyIds))]
    [NotifyPropertyChangedFor(nameof(SelectedDetails))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(SelectionCountText))]
    [NotifyPropertyChangedFor(nameof(SelectionPaneText))]
    [NotifyPropertyChangedFor(nameof(SelectionTargetText))]
    [NotifyPropertyChangedFor(nameof(HasSingleSelection))]
    public partial IReadOnlyList<ContainerSummary> SelectedContainers { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReadLogs))]
    [NotifyPropertyChangedFor(nameof(CanCopyIds))]
    [NotifyPropertyChangedFor(nameof(CanUseRows))]
    public partial bool CanRefresh { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateSubtitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateLinkText))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsDisconnectedEmptyStateVisible))]
    public partial RuntimeAvailability RuntimeAvailability { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
    [NotifyPropertyChangedFor(nameof(IsDisconnectedEmptyStateVisible))]
    public partial InventoryEmptyKind EmptyStateKind { get; private set; }

    [ObservableProperty]
    public partial string EmptyStateTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string EmptyStateSubtitle { get; private set; } = "";

    public EmptyStateActionKind EmptyStateAction =>
        RuntimeAvailability != RuntimeAvailability.Available
            ? EmptyStateActionKind.Unavailable
            : EmptyStateKind == InventoryEmptyKind.NotConnected
                ? EmptyStateActionKind.Connect
                : EmptyStateKind == InventoryEmptyKind.NoMatches
                    ? EmptyStateActionKind.ClearFilters
                    : EmptyStateActionKind.None;
    public string EmptyStateActionText => EmptyStateAction switch
    {
        EmptyStateActionKind.Connect => strings.GetString("EmptyStateConnectActionText"),
        EmptyStateActionKind.ClearFilters => strings.GetString("EmptyStateClearFiltersActionText"),
        _ => ""
    };
    public bool IsEmptyStateActionVisible => EmptyStateAction is
        EmptyStateActionKind.Connect or EmptyStateActionKind.ClearFilters;
    public bool IsInventoryToolbarVisible =>
        !SuppressDisconnectedEmptyState &&
        RuntimeAvailability == RuntimeAvailability.Available &&
        EmptyStateKind is not (InventoryEmptyKind.NotConnected or InventoryEmptyKind.Unavailable);
    public bool IsDisconnectedEmptyStateVisible =>
        IsEmptyStateVisible &&
        !(SuppressDisconnectedEmptyState && IsConnectActionVisible) &&
        !(SuppressPrerequisiteBlockedEmptyState &&
          RuntimeAvailability == RuntimeAvailability.PrerequisitesBlocked);
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsEmptyStateVisible =>
        Items.Count == 0 && RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
    public bool IsListVisible => Items.Count > 0;
    public bool IsStatusVisible =>
        !string.IsNullOrEmpty(InventoryStatus) &&
        (InventoryState == ContainerInventoryState.Failed ||
            InventoryState == ContainerInventoryState.Loading && containers is not null);
    public bool IsCountVisible => containers is not null;

    // What VoiceOrder needs to know about this page. Its count caption is not a live line: the footer says a read, and the
    // page says only what filtering did to the count (VoiceOrder.PageSpeaksForCount). So the footer has this page's read
    // to itself, except while the page shows its status line.
    public bool IsTransferRunning => false;
    public bool IsListCurrent => InventoryState == ContainerInventoryState.Ready;
    public bool IsListOutOfDate => InventoryState is ContainerInventoryState.Stale or ContainerInventoryState.Failed;
    public bool IsReadLineShown => IsStatusVisible;
    public bool IsConnectActionVisible => EmptyStateAction == EmptyStateActionKind.Connect;
    public bool IsStale => InventoryState == ContainerInventoryState.Stale;
    public bool IsSessionStopped => SessionStoppedAt is not null;
    public bool IsSnapshotStale => IsSessionStopped || IsStale;
    // A result banner that offers the refresh already says that the list is out of date.
    public bool IsStaleNoticeVisible => IsSnapshotStale && (IsSessionStopped || !Outcome.OffersRefresh);
    public string StaleSnapshotMessage
    {
        get
        {
            if (!IsSnapshotStale)
                return "";
            if (IsSessionStopped && containers is null or { Count: 0 })
                return strings.GetString("ContainersSessionStoppedNoRows");
            var warningKey = IsSessionStopped
                ? "ContainersStaleSnapshotWarning"
                : StaleReason switch
                {
                    InventoryStaleReason.ImagePull => "ContainersStaleSnapshotAfterPull",
                    InventoryStaleReason.ImageLoad => "ContainersStaleSnapshotAfterLoad",
                    _ => "ContainersStaleSnapshotNotice"
                };
            return CapturedAt is { } time
                ? Format(warningKey,
                    time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
                : Format(warningKey,
                    strings.GetString("ContainersSnapshotTimeUnknown"));
        }
    }

    public ContainerSummary? SelectedContainer
    {
        get => SelectedContainers.Count == 1 ? SelectedContainers[0] : null;
        set => SetSelection(value is null ? [] : [value]);
    }

    public bool CanUseRows => CanRefresh && InventoryState == ContainerInventoryState.Ready && !IsSessionStopped;
    public bool CanReadLogs => SelectedContainer is { } row && CanUseIdentity(row);
    public bool CanCopyIds => HasSelection && SelectedContainers.All(CanUseIdentity);
    public bool IsLoading => InventoryState == ContainerInventoryState.Loading;
    public bool HasSelection => SelectedContainers.Count > 0;
    public string SelectionCountText => IsMultiSelection
        ? Format("ContainersSelectionCount", SelectedContainers.Count)
        : "";
    public bool HasSingleSelection => SelectedContainers.Count == 1;
    public string SelectionTargetText => SelectedContainer is not { } target ? "" :
        Format("ContainersSelectionTarget",
            Display(string.IsNullOrWhiteSpace(target.Name) ? target.Id : target.Name, strings));
    public string SelectedDetails => SelectedContainer is not { } row ? "" :
        SummaryDetails(row);
    public string SelectionPaneText => SelectedContainers.Count switch
    {
        0 => strings.GetString("ContainersSelectionHint"),
        1 => SelectedDetails,
        _ => strings.GetString("ContainersSelectionMultiple"),
    };
    public bool IsEmpty => Items.Count == 0;
    public bool HasRows => Items.Count > 0;
    public int FilteredCount => Items.Count;
    public int TotalCount => containers?.Count ?? 0;
    public string ItemCountText => SnapshotCaption();

    public static string Display(string? value, IUiStrings strings) =>
        string.IsNullOrWhiteSpace(value) ? strings.GetString("ContainersNotReported") : value;
    public static string RowActionName(string? name, string? id, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainersRowActionName"),
            Display(name, strings), Display(id, strings));
    public static string RowAccessibleName(
        ContainerSummary item, IUiStrings strings, bool isSnapshotStale = false)
    {
        // The row shows the health word as an icon and a localized word, so the name carries that word once.
        var health = ContainerHealth.FromListStatus(item.State, item.Status);
        var status = health is { } word
            ? Display(ContainerHealthText.WithoutHealthWord(item.State, item.Status), strings) + ", " +
                ContainerHealthText.Name(word, strings)
            : Display(item.Status, strings);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString(isSnapshotStale
                ? "ContainersRowAccessibleNameStale"
                : "ContainersRowAccessibleName"),
            Display(item.Name, strings), StateLabel(item.State, strings), status,
            Display(item.Image, strings));
    }
    public static string RowDetailsName(string? name, string? id, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainersRowDetailsName"),
            Display(name, strings), Display(id, strings));
    // Runtime Status text usually repeats the State word ("Exited (0) 2 hours ago" for "exited"); show it alone then.
    public static string RowSummary(string? state, string? status, IUiStrings strings) =>
        StatusRepeatsState(state, status) ? status!.Trim() :
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainersRowSummary"),
            StateLabel(state, strings), Display(status, strings));

    public static string StateLabel(string? state, IUiStrings strings) =>
        ContainerStateText.Display(state, strings);
    public static bool IsContainerStatePillTag(string? tag) =>
        string.Equals(tag, "ContainerStatePill", StringComparison.Ordinal);

    public static bool StatusRepeatsState(string? state, string? status) =>
        !string.IsNullOrWhiteSpace(state) && !string.IsNullOrWhiteSpace(status) &&
        status.Contains(state.Trim(), StringComparison.OrdinalIgnoreCase);
    public static bool IsSecondaryStatusDistinct(string? stateLabel, string? statusText) =>
        !string.Equals(statusText, stateLabel, StringComparison.OrdinalIgnoreCase);
    public static string RowFacts(string? image, string? ports, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainersRowFacts"),
            Display(image, strings), Display(ports, strings));

    public static ContainerStateTone StateTone(string? state) => state?.Trim().ToLowerInvariant() switch
    {
        "running" => ContainerStateTone.Running,
        "paused" or "restarting" => ContainerStateTone.Attention,
        _ => ContainerStateTone.Neutral
    };

    public bool CanUseRow(ContainerSummary row) => CanUseRows && visibleRows.Contains(row);

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        OnlyRunning = false;
    }

    public bool CanUseIdentity(ContainerSummary row) => CanUseRow(row) &&
        !string.IsNullOrWhiteSpace(row.Id) && !row.Id.StartsWith('-') &&
        !row.Id.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) &&
        uniqueContainerIds.Contains(row.Id);

    public string GetSelectedIds() => CanCopyIds
        ? string.Join(Environment.NewLine, SelectedContainers.Select(row => row.Id)) : "";

    public void SetSelection(IEnumerable<ContainerSummary> rows)
    {
        var requested = rows.ToHashSet(ReferenceEqualityComparer.Instance);
        var selected = Items.Where(requested.Contains).ToArray();
        if (!SelectedContainers.SequenceEqual(selected, ReferenceEqualityComparer.Instance))
            SelectedContainers = selected;
    }

    partial void OnSearchTextChanged(string value) => Filter();
    partial void OnOnlyRunningChanged(bool value) => Filter();
    partial void OnSortIndexChanged(int value) => Filter();
    partial void OnRuntimeAvailabilityChanged(RuntimeAvailability value) => UpdateEmptyState();

    public async Task<Inventory> ReadInventoryAsync(
        Func<CancellationToken, Task<Inventory>> read, CancellationToken cancellationToken)
    {
        SetState(ContainerInventoryState.Loading);
        try
        {
            var snapshot = await read(cancellationToken);
            Apply(snapshot.Containers, snapshot.CapturedAt);
            return snapshot;
        }
        catch
        {
            // Do not display exception content: runtime output is untrusted.
            StaleReason = InventoryStaleReason.ReadFailed;
            SetState(containers is null ? ContainerInventoryState.Failed : ContainerInventoryState.Stale);
            NoteReadFailed(inventorySession);
            throw;
        }
    }

    public void Apply(IReadOnlyList<ContainerSummary>? rows, DateTimeOffset? capturedAt = null)
    {
        rows = ReuseUnchangedRows(rows);
        containers = rows;
        OnPropertyChanged(nameof(InventoryItems));
        uniqueContainerIds = GetUniqueContainerIds(rows);
        CapturedAt = rows is null ? null : capturedAt;
        SessionStoppedAt = null;
        StaleReason = null;
        SetState(rows is null ? ContainerInventoryState.Unknown : ContainerInventoryState.Ready);
        if (rows is not null)
            Outcome.NoteRefreshed(
                inventorySession, capturedAt, unconfirmedStart is { } start ? StartReport(start, rows) : null);
    }

    public void MarkSessionStopped(DateTimeOffset stoppedAt)
    {
        SessionStoppedAt = stoppedAt;
    }

    private IReadOnlyList<ContainerSummary>? ReuseUnchangedRows(IReadOnlyList<ContainerSummary>? rows)
    {
        if (rows is null || containers is null || rows.Count == 0 || containers.Count == 0)
            return rows;
        Dictionary<string, ContainerSummary> previous = new(containers.Count, StringComparer.Ordinal);
        foreach (var row in containers)
            if (row.Id is { Length: > 0 })
                previous[row.Id] = row;
        HashSet<ContainerSummary> used = new(ReferenceEqualityComparer.Instance);
        var reused = new ContainerSummary[rows.Count];
        var identical = rows.Count == containers.Count;
        for (var index = 0; index < reused.Length; index++)
        {
            var row = rows[index];
            reused[index] = row.Id is { Length: > 0 } && previous.TryGetValue(row.Id, out var old) && old == row && used.Add(old)
                ? old
                : row;
            identical = identical && ReferenceEquals(reused[index], containers[index]);
        }
        return identical ? containers : reused;
    }

    /// <param name="read">
    /// The session whose read failed, when it isn't the one that this list belongs to, as in a failed connect.
    /// </param>
    public void Invalidate(InventoryStaleReason reason = InventoryStaleReason.ReadFailed, RuntimeSession? read = null)
    {
        StaleReason = reason;
        SetState(containers is null ? ContainerInventoryState.Failed : ContainerInventoryState.Stale);
        if (reason == InventoryStaleReason.ReadFailed)
            NoteReadFailed(read ?? inventorySession);
    }

    private void NoteReadFailed(RuntimeSession? read)
    {
        Outcome.NoteRefreshFailed(read);
        ReadFailed?.Invoke(this, read);
    }

    private void SetState(ContainerInventoryState state)
    {
        // A new snapshot or session invalidates anything read for the previous one.
        ClearInspectorDetails();
        // Filter keeps only rows reused by reference, so a refresh retains unchanged selections.
        if (state is not (ContainerInventoryState.Ready or ContainerInventoryState.Loading))
            SetSelection([]);
        InventoryState = state;
        InventoryStatus = state switch
        {
            ContainerInventoryState.Stale => "",
            ContainerInventoryState.Loading => containers is null ? strings.GetString("ContainersLoadingInitial") :
                strings.GetString("ContainersLoadingRefresh"),
            ContainerInventoryState.Failed => strings.GetString("ContainersReadFailed"),
            ContainerInventoryState.Ready => "",
            _ => strings.GetString("ContainersNotConnected")
        };
        Filter();
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(CanReadLogs));
        OnPropertyChanged(nameof(CanCopyIds));
        OnPropertyChanged(nameof(CanUseRows));
    }

    private void Filter()
    {
        var query = SearchText.Trim();
        var matches = (containers ?? []).Where(row =>
            (!OnlyRunning || string.Equals(row.State, "running", StringComparison.OrdinalIgnoreCase)) &&
            (query.Length == 0 || (row.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
             (row.Image?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
             (row.Id?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)));
        var ordered = SortIndex switch
        {
            1 => matches.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase),
            2 => matches.OrderBy(row => row.Image, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase),
            3 => matches.OrderBy(row => row.State, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase),
            _ => matches.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
        };
        var sortedItems = ordered.ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
        if (!sortedItems.SequenceEqual(Items, ReferenceEqualityComparer.Instance))
        {
            visibleRows = new HashSet<ContainerSummary>(sortedItems, ReferenceEqualityComparer.Instance);
            Items = sortedItems;
        }
        SetSelection(SelectedContainers);
        UpdateEmptyState();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(IsListVisible));
        OnPropertyChanged(nameof(IsStatusVisible));
        OnPropertyChanged(nameof(IsCountVisible));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(FilteredCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(ItemCountText));
        if (InventoryState == ContainerInventoryState.Ready)
            InventoryStatus = ItemCountText;
    }

    private void UpdateEmptyState()
    {
        if (RuntimeAvailability != RuntimeAvailability.Available && Items.Count == 0)
        {
            EmptyStateTitle = RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability);
            EmptyStateSubtitle = RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability);
            return;
        }
        var kind = InventoryEmptyKinds.Resolve(InventoryState, containers?.Count, Items.Count);
        EmptyStateKind = kind;
        EmptyStateTitle = kind == InventoryEmptyKind.None ? "" :
            strings.GetString(InventoryEmptyKinds.TitleKey("Containers", kind));
        EmptyStateSubtitle = kind == InventoryEmptyKind.None ? "" :
            strings.GetString(InventoryEmptyKinds.SubtitleKey("Containers", kind, containers?.Count > 0));
    }

    private string SummaryDetails(ContainerSummary row) =>
        Format("ContainersSummaryFormat", Display(row.Id, strings), Display(row.Name, strings),
            Display(row.Image, strings), StateLabel(row.State, strings), Display(row.Status, strings),
            Display(row.Ports, strings));

    private string SnapshotCaption()
    {
        if (containers is null)
            return strings.GetString("ContainersCountUnknown");
        var count = Format(TotalCount == 1 ? "ContainersCountSingular" : "ContainersCount",
            FilteredCount, TotalCount);
        if (InventoryState is ContainerInventoryState.Stale or ContainerInventoryState.Loading)
            count = Format("ContainersCountLastKnown", count);
        var caption = Format("ContainersSnapshotCaption", count);
        return CapturedAt is { } time
            ? Format("ContainersSnapshotCaptionTimed",
                caption, time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : caption;
    }

    private string Format(string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);

    private static HashSet<string> GetUniqueContainerIds(IReadOnlyList<ContainerSummary>? rows)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows ?? [])
        {
            if (!string.IsNullOrEmpty(row.Id))
                counts[row.Id] = counts.GetValueOrDefault(row.Id) + 1;
        }

        return counts.Where(entry => entry.Value == 1)
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.Ordinal);
    }
}
