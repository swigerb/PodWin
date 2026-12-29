using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ImagesViewModel : ObservableObject, IPageVoices
{
    private readonly IUiStrings strings;
    private readonly ContainersViewModel? inventory;
    private readonly ImagePickerServices? picker;
    private ImageListItem[]? images;
    private IReadOnlyList<ImageSummary>? imageSnapshot;
    private IReadOnlyList<ContainerSummary>? containerSnapshot;
    private Inventory? mutationInventory;
    private RuntimeCapabilityContext? mutationCapabilities;
    private RuntimeSession? mutationSession;
    private DateTimeOffset? capturedAt;

    public ImagesViewModel(IUiStrings strings, ContainersViewModel? inventory = null, TimeProvider? timeProvider = null,
        ImagePickerServices? picker = null)
    {
        this.strings = strings;
        this.picker = picker;
        Outcome = new(strings, timeProvider is null ? null : timeProvider.GetUtcNow);
        Outcome.PropertyChanged += OnOutcomePropertyChanged;
        Pull = new ImagePullViewModel(strings, Outcome, picker?.Lists);
        Pull.PropertyChanged += OnPullPropertyChanged;
        Load = new ImageLoadViewModel(strings, Outcome);
        Load.PropertyChanged += OnLoadPropertyChanged;
        this.inventory = inventory;
        if (inventory is not null)
        {
            inventory.PropertyChanged += OnInventoryPropertyChanged;
            inventory.ReadFailed += (_, read) => Outcome.NoteRefreshFailed(read);
            InventoryState = inventory.InventoryState;
        }
        UpdateStatus();
        Filter();
    }

    /// <summary>The latest pull, load or removal and the list read that followed it.</summary>
    public OutcomeBannerViewModel Outcome { get; }
    public ImagePullViewModel Pull { get; }
    public ImageLoadViewModel Load { get; }

    /// <summary>
    /// The chooser of one opening of the Pull image dialog. It fills in <see cref="Pull"/>'s reference and nothing else, and
    /// the page disposes it when the dialog closes. The app always gives the page its services. With <paramref name="trialAvailable"/>
    /// the dialog also offers the sandbox trial of a starter whose image is already on this PC.
    /// </summary>
    public ImagePickerViewModel CreatePicker(Func<bool>? trialAvailable = null) => picker is null
        ? throw new InvalidOperationException("The images page has no picker services.")
        : new ImagePickerViewModel(
            strings, Pull, picker.Lists,
            async cancellationToken => StarterCatalogText.Localize(await picker.LoadCatalog(cancellationToken), strings),
            picker.ReadPolicy, picker.Host, registries: picker.Registries?.Invoke(),
            trial: trialAvailable is null ? null : new ImagePickerTrial(TrialCandidates, trialAvailable));

    /// <summary>
    /// Whether Check for updates can open: the list is current, holds an image, and there are registries to ask. Nothing is asked here.
    /// </summary>
    public bool CanCheckForUpdates => CanRefresh && picker?.Registries is not null && UpdateCandidates().Length > 0;

    /// <summary>
    /// One opening of Check for updates, for every image of the list, whatever its search hides. It reads the policy of the PC and
    /// sends nothing: a registry is asked only when the person chooses Check in the dialog.
    /// </summary>
    public ImageUpdatesViewModel CreateUpdateCheck(
        Func<ImageSummary, CancellationToken, Task<ImageInspect>> inspect, bool canPull, TimeProvider? timeProvider = null) =>
        picker?.Registries is not { } registries
            ? throw new InvalidOperationException("The images page has no registries.")
            : new(strings, UpdateCandidates(), registries(), picker.ReadPolicy(), inspect, canPull, timeProvider);

    private ImageListItem[] UpdateCandidates() => CanUseRows && images is { } rows ? rows : [];

    // The images that the page itself starts a trial from, whatever its search hides: the list is current and the identity is full.
    private IReadOnlyList<ImageListItem> TrialCandidates() =>
        images is { } rows ? [.. rows.Where(row => CanUseIdentity(row.Image))] : [];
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
    [NotifyPropertyChangedFor(nameof(CanCheckForUpdates))]
    [NotifyPropertyChangedFor(nameof(EmptyStateAction))]
    [NotifyPropertyChangedFor(nameof(EmptyStateActionText))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateActionVisible))]
    public partial bool CanRefresh { get; set; }

    [ObservableProperty]
    public partial bool IsImageLoadAvailable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsToolbarStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsPullInventoryStatusVisible))]
    public partial ContainerInventoryState InventoryState { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsToolbarStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsPullInventoryStatusVisible))]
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
    [NotifyPropertyChangedFor(nameof(IsToolbarStatusVisible))]
    [NotifyPropertyChangedFor(nameof(IsPullInventoryStatusVisible))]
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
                    // The result above offers the same refresh, so the empty state offers it only once that result is closed.
                    : IsUnlistedPull && Items.Count == 0 && CanRefresh && !Outcome.OffersRefresh
                        ? EmptyStateActionKind.Refresh
                        : EmptyStateActionKind.None;
    public string EmptyStateActionText => EmptyStateAction switch
    {
        EmptyStateActionKind.Connect => strings.GetString("EmptyStateConnectActionText"),
        EmptyStateActionKind.ClearFilters => strings.GetString("EmptyStateClearFiltersActionText"),
        EmptyStateActionKind.Refresh => strings.GetString("ImagesEmptyStateRefreshActionText"),
        _ => ""
    };
    public bool IsEmptyStateActionVisible => EmptyStateAction is
        EmptyStateActionKind.Connect or EmptyStateActionKind.ClearFilters or EmptyStateActionKind.Refresh;
    public bool IsInventoryToolbarVisible =>
        RuntimeAvailability == RuntimeAvailability.Available &&
        EmptyStateKind != InventoryEmptyKind.NotConnected;
    public string EmptyStateLinkText => RuntimeAvailabilityText.GuideLink(strings, RuntimeAvailability);
    public bool IsEmptyStateVisible =>
        Items.Count == 0 && RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc;
    public bool IsListVisible => Items.Count > 0;
    // A result that offers the refresh already says that the list is out of date, and any other result takes the place
    // of the caption. When a read fails after a read confirmed the result, only this notice says that the list is old.
    public bool IsStatusVisible =>
        !Outcome.OffersRefresh &&
        (!Outcome.IsOpen || InventoryState is ContainerInventoryState.Stale or ContainerInventoryState.Failed) &&
        EmptyStateKind is not (InventoryEmptyKind.NotConnected or InventoryEmptyKind.Loading
            or InventoryEmptyKind.NoItems or InventoryEmptyKind.NoMatches);
    public bool IsToolbarStatusVisible => IsStatusVisible && !Pull.IsPulling && !Load.IsLoading;
    public bool IsPullInventoryStatusVisible => IsStatusVisible && Pull.IsPulling;
    public bool IsConnectActionVisible => EmptyStateAction == EmptyStateActionKind.Connect;

    // The pull succeeded and is the only reason that the list is out of date: no read has failed, and none has run since.
    private bool IsUnlistedPull => Pull.HasSucceeded &&
        inventory?.StaleReason == InventoryStaleReason.ImagePull &&
        InventoryState is ContainerInventoryState.Stale or ContainerInventoryState.Failed;

    // What VoiceOrder needs to know about this page.
    public bool IsTransferRunning => Pull.IsPulling || Load.IsLoading;
    public bool IsListCurrent => InventoryState == ContainerInventoryState.Ready;
    public bool IsListOutOfDate => InventoryState is ContainerInventoryState.Stale or ContainerInventoryState.Failed;
    public bool IsReadLineShown => IsToolbarStatusVisible;

    // Shared by the Usage header tooltip and its keyboard-accessible information flyout.
    public string UsageNote => strings.GetString("ImagesUsageNote");

    public bool IsEmpty => Items.Count == 0;
    public bool IsCountVisible => images is not null;
    public bool CanUseRows => CanRefresh && InventoryState == ContainerInventoryState.Ready;
    public bool CanInspectSelected => SelectedImage is { } row && CanUseIdentity(row);
    public bool CanPruneImages => InventoryState == ContainerInventoryState.Ready &&
        CurrentMutationInventory() is not null &&
        mutationCapabilities is not null &&
        RuntimeCapabilities.Evaluate(mutationCapabilities, RuntimeOperation.ImageRemove).IsAvailable &&
        TryCreatePrunePlan() is not null;
    public string PruneUnavailableReason => MutationUnavailableReason() ??
        (TryCreatePrunePlan() is null
            ? strings.GetString("ImagesPruneUnavailableUnknownUsage")
            : "");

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
    public void SetMutationContext(
        Inventory snapshot,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities)
    {
        mutationInventory = snapshot;
        mutationSession = session;
        mutationCapabilities = capabilities;
        Outcome.SetConnectedSession(session);
    }

    public void Apply(IReadOnlyList<ImageSummary>? rows, IReadOnlyList<ContainerSummary>? containers = null,
        DateTimeOffset? capturedAt = null)
    {
        if (rows is null)
        {
            mutationInventory = null;
            mutationSession = null;
            mutationCapabilities = null;
        }
        rows = ReuseUnchangedImages(rows);
        imageSnapshot = rows;
        containerSnapshot = containers;
        this.capturedAt = rows is null ? null : capturedAt;
        if (rows is null)
        {
            Pull.ResetIfIdle();
            Load.DismissCleanupWarning();
            Outcome.SetConnectedSession(null);
        }
        else
            Outcome.NoteRefreshed(mutationSession, capturedAt);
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

    public bool CanRemove(ImageListItem row) =>
        CanUseIdentity(row) &&
        CurrentMutationInventory() is not null &&
        mutationCapabilities is not null &&
        RuntimeCapabilities.Evaluate(mutationCapabilities, RuntimeOperation.ImageRemove).IsAvailable;

    public string RemoveUnavailableReason(ImageListItem row)
    {
        if (!CanUseIdentity(row))
            return strings.GetString("ImagesRemoveUnavailableInventory");
        return MutationUnavailableReason() ?? "";
    }

    public async Task MutateAsync(
        ImageListItem? row,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities,
        Func<ImageMutationPrompt, CancellationToken, Task<ImageMutationConsent>> confirm,
        Func<ImageMutationPlan, CancellationToken, Task<ImageMutationExecutionResult>> execute,
        Func<CancellationToken, Task<Inventory>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(read);
        if (InventoryState != ContainerInventoryState.Ready)
            throw new InvalidOperationException("Image mutations require current Ready inventory.");
        if (row is not null && !IsCurrentIdentity(row))
            throw new InvalidOperationException("Select a current image from the Ready inventory.");
        if (mutationSession != session || mutationCapabilities != capabilities)
            throw new InvalidOperationException("Reconnect before changing images.");
        var currentInventory = CurrentMutationInventory();
        if (currentInventory is null)
            throw new InvalidOperationException("Read current image inventory before changing images.");
        var plan = row is null
            ? TryCreatePrunePlan() ?? throw new InvalidOperationException("Prune preview is unavailable.")
            : ImageMutationPlanner.CreateRemovePlan(
                currentInventory, [row.Id]);
        // WSLc removes an image that has several tags only with --force. The confirmation names every tag and says so. An image
        // that a container uses keeps its own protection: there the person has to choose force.
        var offersForce = plan.Kind == ImageMutationKind.Remove &&
            plan.Targets.Any(target => target.IsInUse || target.IsUsageUnknown);
        if (row is not null && !offersForce && currentInventory.Images.Count(image => image.Id == row.Id) > 1)
            plan = ImageMutationPlanner.CreateRemovePlan(currentInventory, [row.Id], force: true);
        Outcome.Dismiss();
        if (plan.Targets.Count == 0)
        {
            Outcome.Show(new(OperationResult.NotStarted, strings.GetString("ImagesPruneNothingTitle"),
                strings.GetString("ImagesPruneNothingToRemove")), session);
            return;
        }
        if (!PlanMatchesCurrentInventory(plan, row, currentInventory))
        {
            await RefreshAfterPreDispatchRefusalAsync(
                plan, ImageMutationErrorCodes.InventoryChanged, session, capabilities, read, cancellationToken);
            return;
        }
        var consent = await confirm(new(
            ImageConsentText.Mutation(strings, session, currentInventory, plan),
            offersForce,
            plan.Targets.Count), cancellationToken);
        if (!consent.Confirmed)
            return;
        if (consent.Force)
        {
            if (!offersForce)
                throw new InvalidOperationException("Force was not offered for this image mutation.");
            plan = ImageMutationPlanner.CreateRemovePlan(currentInventory, [row!.Id], force: true);
        }
        if (!PlanMatchesCurrentInventory(plan, row, CurrentMutationInventory()))
        {
            await RefreshAfterPreDispatchRefusalAsync(
                plan, ImageMutationErrorCodes.InventoryChanged, session, capabilities, read, cancellationToken);
            return;
        }
        var statusInventory = currentInventory;

        ImageMutationExecutionResult result;
        try
        {
            result = await execute(plan, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ImageMutationPlanStaleException)
        {
            result = new(plan.Targets.Select(target =>
                new ImageMutationItemResult(
                    target.ImageId, ImageMutationItemStatus.NotAttempted,
                    ImageMutationErrorCodes.InventoryChanged)).ToArray(),
                false);
        }
        catch (ImageMutationInUseException)
        {
            result = new(plan.Targets.Select(target =>
                new ImageMutationItemResult(
                    target.ImageId, ImageMutationItemStatus.NotAttempted,
                    ImageMutationErrorCodes.InUse)).ToArray(),
                false);
        }
        catch (ImageMutationConfirmationRequiredException)
        {
            result = new(plan.Targets.Select(target =>
                new ImageMutationItemResult(
                    target.ImageId, ImageMutationItemStatus.NotAttempted,
                    ImageMutationErrorCodes.ConfirmationRequired)).ToArray(),
                false);
        }
        catch (Exception exception) when (PolicyRefusal.Report(
            strings, plan.Targets.Count == 1 ? "ImagesRemoveFailedOne" : "ImagesRemoveFailed", exception) is { } refusal)
        {
            // WSLc refused at its first call, before it ran anything, and it says why. Like a check that ends a command
            // first, this changed nothing, and WSLc would refuse the read too, so no list is read again.
            Outcome.Show(refusal, session);
            return;
        }
        catch (Exception)
        {
            result = new(plan.Targets.Select(target =>
                new ImageMutationItemResult(
                    target.ImageId, ImageMutationItemStatus.Unknown,
                    ImageMutationErrorCodes.UnknownRuntimeOutcome)).ToArray(),
                false);
        }

        await RefreshAndShowAsync(result, statusInventory, session, capabilities, read, cancellationToken);
    }

    private async Task RefreshAndShowAsync(
        ImageMutationExecutionResult result,
        Inventory? statusInventory,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities,
        Func<CancellationToken, Task<Inventory>> read,
        CancellationToken cancellationToken)
    {
        var refresh = InventoryRefresh.Succeeded;
        try
        {
            var fresh = await read(cancellationToken);
            SetMutationContext(fresh, session, capabilities);
            Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            SetState(ContainerInventoryState.Stale);
            refresh = InventoryRefresh.Failed;
        }
        Outcome.Show(RemovalReport(result.Items, statusInventory), session, refresh);
    }

    private OperationReport RemovalReport(IReadOnlyList<ImageMutationItemResult> items, Inventory? statusInventory)
    {
        var removed = items.Count(item => item.Status == ImageMutationItemStatus.Succeeded);
        // One image gets its line. In a group, the title counts the removals and the lines explain the rest.
        var detail = string.Join(Environment.NewLine, items
            .Where(item => items.Count == 1 || item.Status != ImageMutationItemStatus.Succeeded)
            .Select(item => MutationItemStatus(item, statusInventory)));
        if (items.Any(item => item.Status == ImageMutationItemStatus.Unknown))
            return new(OperationResult.Unknown, strings.GetString("OutcomeUnknownTitle"), detail);
        if (removed == items.Count)
            return new(OperationResult.Succeeded, removed == 1
                ? strings.GetString("ImagesRemoveSucceededOne")
                : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRemoveSucceeded"), removed), detail);
        if (removed > 0)
            return new(OperationResult.NeedsAttention, string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ImagesRemovePartial"), removed, items.Count), detail);
        return new(
            items.All(item => item.Status == ImageMutationItemStatus.NotAttempted)
                ? OperationResult.NotStarted : OperationResult.Failed,
            strings.GetString(items.Count == 1 ? "ImagesRemoveFailedOne" : "ImagesRemoveFailed"), detail);
    }

    private static bool PlanMatchesCurrentInventory(
        ImageMutationPlan plan, ImageListItem? row, Inventory? inventory)
    {
        if (inventory is null)
            return false;
        try
        {
            var current = plan.Kind == ImageMutationKind.Prune
                ? ImageMutationPlanner.CreatePrunePreview(inventory)
                : ImageMutationPlanner.CreateRemovePlan(
                    inventory, [row!.Id], force: plan.Force);
            return string.Equals(
                current.InventoryFingerprint, plan.InventoryFingerprint, StringComparison.Ordinal) &&
                current.Targets.Select(target => target.ImageId)
                    .SequenceEqual(plan.Targets.Select(target => target.ImageId), StringComparer.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private async Task RefreshAfterPreDispatchRefusalAsync(
        ImageMutationPlan plan,
        string errorCode,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities,
        Func<CancellationToken, Task<Inventory>> read,
        CancellationToken cancellationToken)
    {
        var result = new ImageMutationExecutionResult(plan.Targets.Select(target =>
            new ImageMutationItemResult(
                target.ImageId, ImageMutationItemStatus.NotAttempted, errorCode)).ToArray(), false);
        await RefreshAndShowAsync(result, null, session, capabilities, read, cancellationToken);
    }

    private string? MutationUnavailableReason()
    {
        if (InventoryState != ContainerInventoryState.Ready)
            return InventoryState switch
            {
                ContainerInventoryState.Loading => strings.GetString("ImagesRemoveUnavailableLoading"),
                ContainerInventoryState.Stale or ContainerInventoryState.Failed =>
                    strings.GetString("ImagesRemoveUnavailableStale"),
                _ => strings.GetString("ImagesRemoveUnavailableDisconnected")
            };
        if (mutationInventory is null || mutationCapabilities is null)
            return strings.GetString("ImagesRemoveUnavailableInventory");
        var capability = RuntimeCapabilities.Evaluate(
            mutationCapabilities, RuntimeOperation.ImageRemove);
        return capability.IsAvailable
            ? null
            : string.Join(" ", capability.UnavailableReasons);
    }

    private ImageMutationPlan? TryCreatePrunePlan()
    {
        var inventory = CurrentMutationInventory();
        try { return inventory is null
            ? null
            : ImageMutationPlanner.CreatePrunePreview(inventory); }
        catch { return null; }
    }

    // Consent and dispatch always use the exact inventory that the shell registered through
    // SetMutationContext; row rendering snapshots are never promoted into mutation authority.
    private Inventory? CurrentMutationInventory() => mutationInventory;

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
        CanUseRows && IsCurrentIdentity(row);

    public bool CanUseIdentity(ImageSummary image) =>
        CanUseRows && ImageUsage.IsFullDigest(image.Id) &&
        imageSnapshot?.Any(candidate => ReferenceEquals(candidate, image)) == true;

    private bool IsCurrentIdentity(ImageListItem row) =>
        InventoryState == ContainerInventoryState.Ready &&
        Items.Any(item => ReferenceEquals(item, row)) &&
        ImageUsage.IsFullDigest(row.Image.Id) &&
        imageSnapshot?.Any(candidate => ReferenceEquals(candidate, row.Image)) == true;

    public IReadOnlyList<ContainerSummary>? FindContainersUsing(ImageInspect inspect) =>
        imageSnapshot is null || containerSnapshot is null
            ? null
            : ImageUsage.FindContainersUsing(new(inspect.Id, "", "", ""), imageSnapshot, containerSnapshot);

    private void OnPullPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImagePullViewModel.IsPulling))
            NotifyStatusVisibility();
        else if (e.PropertyName == nameof(ImagePullViewModel.HasSucceeded))
            Filter();
    }

    private void OnLoadPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageLoadViewModel.IsLoading))
            NotifyStatusVisibility();
    }

    private void OnOutcomePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(OutcomeBannerViewModel.IsOpen) or nameof(OutcomeBannerViewModel.OffersRefresh)))
            return;
        NotifyStatusVisibility();
        NotifyEmptyStateAction();
    }

    private void NotifyEmptyStateAction()
    {
        OnPropertyChanged(nameof(EmptyStateAction));
        OnPropertyChanged(nameof(EmptyStateActionText));
        OnPropertyChanged(nameof(IsEmptyStateActionVisible));
    }

    private void NotifyStatusVisibility()
    {
        OnPropertyChanged(nameof(IsStatusVisible));
        OnPropertyChanged(nameof(IsToolbarStatusVisible));
        OnPropertyChanged(nameof(IsPullInventoryStatusVisible));
    }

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
        ContainerInventoryState.Failed or ContainerInventoryState.Stale
            when inventory?.StaleReason == InventoryStaleReason.ImageLoad =>
            strings.GetString("ImagesStaleAfterLoad"),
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
            ContainersViewModel.Display(ImageIdText.Shorten(id), strings));

    public static string RowActionTooltip(string? repository, string? tag, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRowActionTooltip"),
            ContainersViewModel.Display(repository, strings), ContainersViewModel.Display(tag, strings));

    public static string RowAccessibleName(ImageListItem item, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRowAccessibleName"),
            ContainersViewModel.Display(item.Repository, strings), ContainersViewModel.Display(item.Tag, strings),
            ContainersViewModel.Display(FormatSize(item.Size), strings), item.Usage);

    private string UsageText(int? count) => ImageUsageText.Format(count, strings);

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
        // A list that is out of date only because a pull succeeded isn't a failure, so it doesn't read like one.
        var pulled = IsUnlistedPull && Items.Count == 0;
        EmptyStateTitle = RuntimeAvailability != RuntimeAvailability.Available && Items.Count == 0
            ? RuntimeAvailabilityText.EmptyTitle(strings, RuntimeAvailability)
            : kind == InventoryEmptyKind.None ? "" :
                pulled ? strings.GetString("ImagesEmptyTitlePulled") :
                strings.GetString(InventoryEmptyKinds.TitleKey("Images", kind));
        EmptyStateSubtitle = RuntimeAvailability != RuntimeAvailability.Available && Items.Count == 0
            ? RuntimeAvailabilityText.EmptySubtitle(strings, RuntimeAvailability)
            : kind == InventoryEmptyKind.None ? "" :
                pulled && images is not { Length: > 0 } ? strings.GetString("ImagesEmptySubtitlePulled") :
                strings.GetString(InventoryEmptyKinds.SubtitleKey("Images", kind, images?.Length > 0));
        UpdateStatus();
        NotifyEmptyStateAction();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsCountVisible));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(IsListVisible));
        OnPropertyChanged(nameof(IsStatusVisible));
        OnPropertyChanged(nameof(IsToolbarStatusVisible));
        OnPropertyChanged(nameof(IsPullInventoryStatusVisible));
        OnPropertyChanged(nameof(CanUseRows));
        OnPropertyChanged(nameof(CanInspectSelected));
        OnPropertyChanged(nameof(CanPruneImages));
        OnPropertyChanged(nameof(CanCheckForUpdates));
        OnPropertyChanged(nameof(PruneUnavailableReason));
    }

    private string MutationItemStatus(ImageMutationItemResult result, Inventory? inventory)
    {
        var references = inventory?.Images
            .Where(image => image.Id == result.ImageId)
            .Select(image => $"{image.Repository}:{image.Tag}");
        var name = $"{ImageIdText.Shorten(result.ImageId)} {string.Join(", ", references ?? [])}";
        var key = result.Status switch
        {
            ImageMutationItemStatus.Succeeded => "ImagesMutationItemSucceeded",
            ImageMutationItemStatus.NotAttempted => "ImagesMutationItemNotAttempted",
            ImageMutationItemStatus.Unknown => "ImagesMutationItemUnknown",
            _ => result.ErrorCode switch
            {
                ImageMutationErrorCodes.MultipleReferences => "ImagesMutationItemMultipleReferences",
                ImageMutationErrorCodes.InUse => "ImagesMutationItemInUse",
                ImageMutationErrorCodes.SessionNotFound => "ImagesMutationItemSessionMissing",
                ImageMutationErrorCodes.ImageNotFound => "ImagesMutationItemMissing",
                _ => "ImagesMutationItemFailed"
            }
        };
        return string.Format(CultureInfo.CurrentCulture, strings.GetString(key), name);
    }

    public static string FormatSize(string size) =>
        BinarySizeFormatter.Format(size, CultureInfo.CurrentCulture);

    private static long? SizeValue(string size) =>
        BinarySizeFormatter.TryParse(size, out var bytes) ? bytes : null;
}
