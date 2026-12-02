using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ImagesViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly ContainersViewModel? inventory;
    private ImageListItem[]? images;
    private IReadOnlyList<ImageSummary>? imageSnapshot;
    private IReadOnlyList<ContainerSummary>? containerSnapshot;
    private DateTimeOffset? capturedAt;

    public ImagesViewModel(IUiStrings strings, ContainersViewModel? inventory = null)
    {
        this.strings = strings;
        Pull = new ImagePullViewModel(strings);
        this.inventory = inventory;
        if (inventory is not null)
        {
            inventory.PropertyChanged += OnInventoryPropertyChanged;
            InventoryState = inventory.InventoryState;
        }
        UpdateStatus();
        Filter();
    }

    public ImagePullViewModel Pull { get; }
    public IReadOnlyList<ImageListItem>? InventoryItems => images;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial bool DanglingOnly { get; set; }

    [ObservableProperty]
    public partial int SortIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ImageListItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInspectSelected))]
    public partial ImageListItem? SelectedImage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseRows))]
    public partial bool CanRefresh { get; set; }

    [ObservableProperty]
    public partial ContainerInventoryState InventoryState { get; private set; }

    [ObservableProperty]
    public partial string InventoryStatus { get; private set; } = "";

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
    public partial RuntimeAvailability RuntimeAvailability { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsInventoryToolbarVisible))]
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
        RuntimeAvailability == RuntimeAvailability.Available &&
        EmptyStateKind != InventoryEmptyKind.NotConnected;
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsEmptyStateVisible =>
        Items.Count == 0 && RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
    public bool IsListVisible => Items.Count > 0;
    public bool IsStatusVisible =>
        EmptyStateKind is not (InventoryEmptyKind.NotConnected or InventoryEmptyKind.Loading
            or InventoryEmptyKind.NoItems or InventoryEmptyKind.NoMatches);
    public bool IsConnectActionVisible => EmptyStateAction == EmptyStateActionKind.Connect;

    // Shared by the Usage header tooltip and its keyboard-accessible information flyout.
    public string UsageNote => strings.GetString("ImagesUsageNote");

    public bool IsEmpty => Items.Count == 0;
    public bool IsCountVisible => images is not null;
    public bool CanUseRows => CanRefresh && InventoryState == ContainerInventoryState.Ready;
    public bool CanInspectSelected => SelectedImage is { } row && CanUseIdentity(row);

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        DanglingOnly = false;
    }

    partial void OnSearchTextChanged(string value) => Filter();
    partial void OnDanglingOnlyChanged(bool value) => Filter();
    partial void OnSortIndexChanged(int value) => Filter();
    partial void OnRuntimeAvailabilityChanged(RuntimeAvailability value) => Filter();

    public void SearchForPaletteResult(ImageListItem image)
    {
        DanglingOnly = false;
        SearchText = image.Id;
    }

    // capturedAt is when the runtime inventory was read. It is shown only when the caller has one;
    // the view model never substitutes the time of this call.
    public void Apply(IReadOnlyList<ImageSummary>? rows, IReadOnlyList<ContainerSummary>? containers = null,
        DateTimeOffset? capturedAt = null)
    {
        rows = ReuseUnchangedImages(rows);
        imageSnapshot = rows;
        containerSnapshot = containers;
        this.capturedAt = rows is null ? null : capturedAt;
        if (rows is null)
            Pull.ResetIfIdle();
        var counts = rows is null ? null : ImageUsage.CountContainers(rows, containers);
        var keys = rows is null ? null : ImageRowKeys.Assign(rows);
        var previousItems = new Dictionary<ImageSummary, ImageListItem>(ReferenceEqualityComparer.Instance);
        foreach (var item in images ?? [])
            previousItems.TryAdd(item.Image, item);
        images = rows?.Select((row, index) =>
        {
            int? count = counts?.TryGetValue(row.Id, out var value) == true ? value : null;
            var candidate = new ImageListItem(
                row, count, CreatedText(row.CreatedAt), UsageText(count), keys![index], UsageHelp(count));
            return previousItems.TryGetValue(row, out var previous) && previous == candidate ? previous : candidate;
        }).ToArray();
        OnPropertyChanged(nameof(InventoryItems));

        if (inventory is null)
            SetState(rows is null ? ContainerInventoryState.Unknown : ContainerInventoryState.Ready);
        else
            Filter();
    }

    private IReadOnlyList<ImageSummary>? ReuseUnchangedImages(IReadOnlyList<ImageSummary>? rows)
    {
        if (rows is null || imageSnapshot is null || rows.Count == 0 || imageSnapshot.Count == 0)
            return rows;
        Dictionary<ImageSummary, Queue<ImageSummary>> previous = new(imageSnapshot.Count);
        foreach (var row in imageSnapshot)
        {
            if (row.Id is not { Length: > 0 })
                continue;
            if (!previous.TryGetValue(row, out var queue))
                previous[row] = queue = new Queue<ImageSummary>();
            queue.Enqueue(row);
        }
        var reused = new ImageSummary[rows.Count];
        var identical = rows.Count == imageSnapshot.Count;
        for (var index = 0; index < reused.Length; index++)
        {
            var row = rows[index];
            reused[index] = row.Id is { Length: > 0 } && previous.TryGetValue(row, out var queue) && queue.TryDequeue(out var old)
                ? old
                : row;
            identical = identical && ReferenceEquals(reused[index], imageSnapshot[index]);
        }
        return identical ? imageSnapshot : reused;
    }

    public bool CanUseIdentity(ImageListItem row) =>
        CanUseRows && Items.Any(item => ReferenceEquals(item, row)) && CanUseIdentity(row.Image);

    public bool CanUseIdentity(ImageSummary image) =>
        CanUseRows && ImageUsage.IsFullDigest(image.Id) &&
        imageSnapshot?.Any(candidate => ReferenceEquals(candidate, image)) == true;

    public IReadOnlyList<ContainerSummary>? FindContainersUsing(ImageInspect inspect) =>
        imageSnapshot is null || containerSnapshot is null
            ? null
            : ImageUsage.FindContainersUsing(new(inspect.Id, "", "", ""), imageSnapshot, containerSnapshot);

    private void OnInventoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ContainersViewModel.InventoryState) or nameof(ContainersViewModel.StaleReason))
            SetState(inventory!.InventoryState);
    }

    private void SetState(ContainerInventoryState state)
    {
        if (state is not (ContainerInventoryState.Ready or ContainerInventoryState.Loading))
            SelectedImage = null;
        InventoryState = state;
        UpdateStatus();
        Filter();
    }

    private void UpdateStatus() => InventoryStatus = InventoryState switch
    {
        ContainerInventoryState.Loading => strings.GetString(images is null
            ? "ImagesLoadingInitial" : "ImagesLoadingRefresh"),
        ContainerInventoryState.Failed or ContainerInventoryState.Stale
            when inventory?.StaleReason == InventoryStaleReason.ImagePull =>
            strings.GetString("ImagesStaleAfterPull"),
        ContainerInventoryState.Failed => strings.GetString("ImagesReadFailed"),
        ContainerInventoryState.Stale => strings.GetString("ImagesReadStale"),
        ContainerInventoryState.Ready => images is null
            ? strings.GetString("ImagesLoadingInitial") : SnapshotCaption(images.Length),
        _ => strings.GetString("ImagesNotConnected")
    };

    // "Snapshot · 6 images", optionally followed by the read time. The count is the last observed
    // inventory, never the filtered rows, and a missing read time is omitted rather than invented.
    private string SnapshotCaption(int count)
    {
        var caption = count == 1
            ? strings.GetString("ImagesSnapshotCaptionSingular")
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesSnapshotCaption"), count);
        return capturedAt is { } time
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesSnapshotCaptionTimed"),
                caption, time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : caption;
    }

    private string CreatedText(DateTimeOffset? createdAt) =>
        createdAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ??
        strings.GetString("ImagesNotReported");

    public static string RowActionName(string? repository, string? tag, string? id, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRowActionName"),
            ContainersViewModel.Display(repository, strings), ContainersViewModel.Display(tag, strings),
            ContainersViewModel.Display(id, strings));

    public static string RowAccessibleName(ImageListItem item, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRowAccessibleName"),
            ContainersViewModel.Display(item.Repository, strings), ContainersViewModel.Display(item.Tag, strings),
            ContainersViewModel.Display(item.Size, strings), item.Usage);

    private string UsageText(int? count) => count switch
    {
        null => strings.GetString("ImagesUsageUnknown"),
        0 => strings.GetString("ImagesUsageUnused"),
        1 => strings.GetString("ImagesUsageSingular"),
        _ => string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesUsagePlural"), count)
    };

    private string UsageHelp(int? count) =>
        count is null ? strings.GetString("ImagesUsageUnknownHelp") : "";

    private void Filter()
    {
        var query = SearchText.Trim();
        var matches = (images ?? []).Where(row => (!DanglingOnly || row.IsDangling) &&
            (row.Repository.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.Tag.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.Id.Contains(query, StringComparison.OrdinalIgnoreCase)));

        IOrderedEnumerable<ImageListItem> ordered = SortIndex switch
        {
            1 => matches.OrderByDescending(row => row.Repository, StringComparer.OrdinalIgnoreCase),
            2 => matches.OrderBy(row => row.Tag, StringComparer.OrdinalIgnoreCase),
            3 => matches.OrderByDescending(row => row.Tag, StringComparer.OrdinalIgnoreCase),
            4 => matches.OrderBy(row => row.Id, StringComparer.OrdinalIgnoreCase),
            5 => matches.OrderByDescending(row => row.Id, StringComparer.OrdinalIgnoreCase),
            6 => matches.OrderBy(row => row.CreatedAt is null).ThenByDescending(row => row.CreatedAt),
            7 => matches.OrderBy(row => row.CreatedAt is null).ThenBy(row => row.CreatedAt),
            8 => matches.OrderBy(row => SizeValue(row.Size) is null).ThenBy(row => SizeValue(row.Size)),
            9 => matches.OrderBy(row => SizeValue(row.Size) is null).ThenByDescending(row => SizeValue(row.Size)),
            10 => matches.OrderBy(row => row.ContainerCount is null).ThenBy(row => row.ContainerCount),
            11 => matches.OrderBy(row => row.ContainerCount is null).ThenByDescending(row => row.ContainerCount),
            _ => matches.OrderBy(row => row.Repository, StringComparer.OrdinalIgnoreCase)
        };
        var sortedItems = ordered.ThenBy(row => row.Repository, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Tag, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
        if (!sortedItems.SequenceEqual(Items, ReferenceEqualityComparer.Instance))
            Items = sortedItems;
        if (SelectedImage is not null && !Items.Any(row => ReferenceEquals(row, SelectedImage)))
            SelectedImage = null;

        var kind = InventoryEmptyKinds.Resolve(InventoryState, images?.Length, Items.Count);
        EmptyStateKind = kind;
        EmptyStateTitle = RuntimeAvailability != RuntimeAvailability.Available && Items.Count == 0
            ? RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability)
            : kind == InventoryEmptyKind.None ? "" :
                strings.GetString(InventoryEmptyKinds.TitleKey("Images", kind));
        EmptyStateSubtitle = RuntimeAvailability != RuntimeAvailability.Available && Items.Count == 0
            ? RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability)
            : kind == InventoryEmptyKind.None ? "" :
                strings.GetString(InventoryEmptyKinds.SubtitleKey("Images", kind, images?.Length > 0));
        UpdateStatus();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsCountVisible));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(IsListVisible));
        OnPropertyChanged(nameof(IsStatusVisible));
        OnPropertyChanged(nameof(CanUseRows));
        OnPropertyChanged(nameof(CanInspectSelected));
    }

    private static decimal? SizeValue(string size)
    {
        var parts = size.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 2 ||
            !decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            return null;
        if (parts.Length == 1)
            return value;

        var unit = parts[1];
        var (baseValue, exponent) = unit.ToUpperInvariant() switch
        {
            "KB" => (1000m, 1),
            "MB" => (1000m, 2),
            "GB" => (1000m, 3),
            "TB" => (1000m, 4),
            "PB" => (1000m, 5),
            "KIB" => (1024m, 1),
            "MIB" => (1024m, 2),
            "GIB" => (1024m, 3),
            "TIB" => (1024m, 4),
            "PIB" => (1024m, 5),
            "B" => (1m, 0),
            _ => (0m, -1)
        };
        if (exponent < 0)
            return null;
        for (var index = 0; index < exponent; index++)
            value *= baseValue;
        return value;
    }
}
