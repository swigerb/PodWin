using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

/// <summary>
/// What the Pull image dialog needs to choose an image: the starters of the catalog with a filter and category pills, the
/// recent and pinned images, this PC's architecture, the policy of the person's organization, and the line above the buttons
/// that says which image will be reviewed or why nothing can be. It only fills in <see cref="ImagePullViewModel.Reference"/>.
/// The exact-reference review that follows the dialog stays the only place where a pull is authorized.
/// Opening the dialog, changing a pill, filtering and pinning use no network and no runtime.
/// </summary>
public sealed partial class ImagePickerViewModel : ObservableObject, IDisposable
{
    internal const string AllPillId = "all";
    internal const string PinnedPillId = "pinned";
    internal const string RecentPillId = "recent";
    internal const string CategoryPillPrefix = "category:";

    private readonly IUiStrings strings;
    private readonly ImagePullViewModel pull;
    private readonly ImageShortListsKeeper lists;
    private readonly Func<CancellationToken, Task<CatalogLoadResult>> loadCatalog;
    private readonly Func<WslPolicySnapshot> readPolicy;
    private readonly RuntimeArchitecture host;
    private readonly ImagePickerTrial? trial;
    private readonly Action<Action> post;
    private readonly TimeProvider time;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, ImagePickerPill> pillCache = [];
    private readonly Dictionary<string, ImagePickerRow> starterRows = [];
    private readonly Dictionary<string, StarterImageItem> startersByReference = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> categoryLabels = new(StringComparer.Ordinal);
    private ImmutableArray<StarterImageItem> starters = [];
    private ImmutableArray<StarterCategory> categories = [];
    private SandboxTrialStarters trialStarters = SandboxTrialStarters.Empty;
    private WslPolicySnapshot? policy;
    private string selectedPillId = AllPillId;
    private bool loaded;
    private bool disposed;

    /// <param name="post">
    /// Runs an action on the thread of the dialog. The default posts to the context that created the view model, as the lists
    /// can change on the thread of a save.
    /// </param>
    /// <param name="registries">
    /// The registries of the live lookups. Without them the dialog offers only Safe starters and a typed reference, and
    /// nothing in it can use the network.
    /// </param>
    /// <param name="time">The clock that turns the time to try again, which a registry reports, into a time of day.</param>
    /// <param name="trial">
    /// The images of this PC and whether a trial is on for it. With it, a starter that the catalog marks for the sandbox trial and
    /// whose image is on this PC offers the trial. Without it the dialog offers none.
    /// </param>
    public ImagePickerViewModel(
        IUiStrings strings,
        ImagePullViewModel pull,
        ImageShortListsKeeper lists,
        Func<CancellationToken, Task<CatalogLoadResult>> loadCatalog,
        Func<WslPolicySnapshot> readPolicy,
        RuntimeArchitecture host,
        Action<Action>? post = null,
        ImageRegistries? registries = null,
        TimeProvider? time = null,
        ImagePickerTrial? trial = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(pull);
        ArgumentNullException.ThrowIfNull(lists);
        ArgumentNullException.ThrowIfNull(loadCatalog);
        ArgumentNullException.ThrowIfNull(readPolicy);
        this.strings = strings;
        this.pull = pull;
        this.lists = lists;
        this.loadCatalog = loadCatalog;
        this.readPolicy = readPolicy;
        this.host = host;
        this.trial = trial;
        this.time = time ?? TimeProvider.System;
        var context = SynchronizationContext.Current;
        this.post = post ?? (action =>
        {
            if (context is null || ReferenceEquals(SynchronizationContext.Current, context))
                action();
            else
                context.Post(_ => action(), null);
        });
        var options = new List<ImagePickerSourceOption>
        {
            new(ImagePickerSource.SafeStarters, strings.GetString("ImagePickerSourceStarters"))
        };
        if (registries is not null)
            options.AddRange(CreateLiveRegistries(registries));
        options.Add(new(ImagePickerSource.DirectReference, strings.GetString("ImagePickerSourceDirect")));
        SourceOptions = options;
        pull.PropertyChanged += Pull_PropertyChanged;
        lists.Changed += Lists_Changed;
        UpdateReview();
    }

    public IReadOnlyList<ImagePickerSourceOption> SourceOptions { get; }

    /// <summary>The position of the choice in <see cref="SourceOptions"/>. The dialog opens on Safe starters.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Source))]
    [NotifyPropertyChangedFor(nameof(IsStartersVisible))]
    [NotifyPropertyChangedFor(nameof(IsDirectVisible))]
    public partial int SourceIndex { get; set; }

    public ImagePickerSource Source => SourceOptions[Math.Clamp(SourceIndex, 0, SourceOptions.Count - 1)].Source;
    public bool IsStartersVisible => Source == ImagePickerSource.SafeStarters;
    public bool IsDirectVisible => Source == ImagePickerSource.DirectReference;

    // The pills and the rows of Safe starters.

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    public ObservableCollection<ImagePickerPill> Pills { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    public partial IReadOnlyList<ImagePickerRow> Rows { get; private set; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>The one plain message when the catalog can't be read. Typing a reference still works.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCatalogMessage))]
    public partial string CatalogMessage { get; private set; } = "";

    public bool HasCatalogMessage => CatalogMessage.Length > 0;

    /// <summary>Why the list is empty, or the empty text while it has rows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEmptyMessage))]
    public partial string EmptyMessage { get; private set; } = "";

    public bool HasEmptyMessage => EmptyMessage.Length > 0;

    /// <summary>
    /// How many images a pill or the filter shows, or that none match, after the person changed either. The dialog announces
    /// it once typing has settled. It stays as it was while the list is rebuilt for any other reason.
    /// </summary>
    [ObservableProperty]
    public partial string ResultAnnouncement { get; private set; } = "";

    // The recent and pinned lists.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasListsNotice))]
    public partial string ListsNotice { get; private set; } = "";

    public bool HasListsNotice => ListsNotice.Length > 0;

    /// <summary>Whether the notice offers Start a new list. That is the case while the file can't be read or written.</summary>
    [ObservableProperty]
    public partial bool CanStartNewList { get; private set; }

    // The line above the buttons.

    /// <summary>The exact reference that the review will show, or the empty text when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewReference))]
    public partial string ReviewReference { get; private set; } = "";

    public bool HasReviewReference => ReviewReference.Length > 0;

    /// <summary>The reason that Review pull… is off, or the empty text when it is on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewReason))]
    public partial string ReviewReason { get; private set; } = "";

    public bool HasReviewReason => ReviewReason.Length > 0;

    /// <summary>
    /// The one note about the chosen image that the line above the buttons carries: it has no build for this PC, in a few
    /// words. What the note means in full, and the digest that the registry reported, are in the review, which a person reads
    /// before anything happens. The line stays short, so the list keeps its room.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewNotice))]
    public partial string ReviewNotice { get; private set; } = "";

    public bool HasReviewNotice => ReviewNotice.Length > 0;

    /// <summary>The line above the buttons in one text, for the single announcement that a change of it gets.</summary>
    [ObservableProperty]
    public partial string ReviewAnnouncement { get; private set; } = "";

    /// <summary>Whether Review pull… is on: the environment is running and the reference is valid and not blocked.</summary>
    [ObservableProperty]
    public partial bool CanReview { get; private set; }

    /// <summary>
    /// Whether the window can run an image after the dialog pulled it. The page sets it from the channel. Without it the dialog
    /// offers Review pull… only.
    /// </summary>
    [ObservableProperty]
    public partial bool OffersRun { get; set; }

    /// <summary>
    /// The starter that Pull &amp; run… would pull and then run, or null. The chosen image has to be the exact pull reference of a
    /// starter that keeps running, the dialog has to show Safe starters, and the image has to have a build for this PC. A typed
    /// reference, a result of a registry search and a starter that nothing keeps running have no second step: PodWin can't know
    /// that they would keep running, so they have Review pull… only.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPullAndRun))]
    public partial StarterImageItem? ServiceStarter { get; private set; }

    /// <summary>True while the dialog offers Pull &amp; run… and Pull only… in place of Review pull….</summary>
    public bool CanPullAndRun => ServiceStarter is not null;

    public string PullAndRunText => strings.GetString("StarterLaunchPullAndRunText");
    public string PullOnlyText => strings.GetString("StarterLaunchPullOnlyText");
    public string PullAndRunHelp => strings.GetString("StarterLaunchPullAndRunHelp");
    public string PullOnlyHelp => strings.GetString("StarterLaunchPullOnlyHelp");

    partial void OnOffersRunChanged(bool value) => UpdateReview();

    /// <summary>
    /// Whether Review pull… may close the dialog as accepted right now. The draft must pass the validation that the shell applies
    /// as well, so a click that raced a change of the reference is refused, and the page never sees a reference that was not shown.
    /// </summary>
    public bool CanAccept(ImagePullDraftIssue draftIssue) => draftIssue == ImagePullDraftIssue.None && CanReview;

    /// <summary>The label before the reference in the line above the buttons: the text of the format up to its placeholder.</summary>
    public string ReviewReferencePrefix => ChosenLineParts().Prefix;

    public string ReviewReferenceSuffix => ChosenLineParts().Suffix;

    /// <summary>
    /// Whether the lookup that is on screen failed and the reference above the buttons is from before it. Review pull… still acts on
    /// exactly that reference, so the line keeps it and says that it is the earlier choice.
    /// </summary>
    public bool KeepsEarlierChoice { get; private set; }

    /// <summary>Raised when the state of a row that is shown changes, so the page can refresh the name it gave that row.</summary>
    public event EventHandler<ImagePickerRow>? RowChanged;

    /// <summary>
    /// Reads the catalog, the lists and the policy, so the dialog opens complete. The three are local reads: a file in the
    /// package, a file in the app's folder and a key of the registry. None of them uses the network or the runtime.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var catalogResult = await loadCatalog(cancellationToken);
        await lists.LoadAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        policy = ReadPolicy();
        ApplyCatalog(catalogResult);
        loaded = true;
        SyncPills();
        RefreshNotice();
        RebuildRows();
        SyncLive();
        UpdateReview();
    }

    public void SelectPill(ImagePickerPill pill)
    {
        ArgumentNullException.ThrowIfNull(pill);
        if (selectedPillId == pill.Id)
            return;
        selectedPillId = pill.Id;
        foreach (var each in Pills)
            each.IsSelected = each.Id == selectedPillId;
        RebuildRows(announce: true);
    }

    /// <summary>
    /// Fills in the reference of a row. It never starts the review: the person chooses Review pull… for that. A row that the
    /// policy blocks is not chosen, and the answer is false.
    /// </summary>
    public bool Choose(ImagePickerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanChoose)
            return false;
        pull.Reference = row.Reference;
        return true;
    }

    /// <summary>Why a blocked row can't be chosen, in a sentence for the person who tried to choose it.</summary>
    public string BlockedReason(ImagePickerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Format("ImagePickerBlockedReason", RegistryServer.FromReference(row.Reference));
    }

    public async Task TogglePinAsync(ImagePickerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanPin)
            return;
        try
        {
            if (row.IsPinned)
                await lists.UnpinAsync(row.Reference, lifetime.Token);
            else
                await lists.PinAsync(row.Reference, lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The dialog closed first.
            return;
        }
        ApplyListChanges();
    }

    /// <summary>
    /// The explicit request of the person to replace a file that could not be read. It forgets every list and every permission.
    /// Returns true when the new list is in place, so the dialog can say so once.
    /// </summary>
    public async Task<bool> StartNewListAsync()
    {
        try
        {
            await lists.StartNewListAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return false;
        }
        ApplyListChanges();
        return lists.Notice == ImageShortListsNotice.None;
    }

    /// <summary>What the dialog says once after a new list started: the notice that offered it is gone.</summary>
    public string ListsStartedText => strings.GetString("ImagePickerListsStarted");

    partial void OnFilterChanged(string value)
    {
        if (loaded)
            RebuildRows(announce: true);
    }

    partial void OnSourceIndexChanged(int value)
    {
        ChangeLiveSource();
        UpdateReview();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        pull.PropertyChanged -= Pull_PropertyChanged;
        lists.Changed -= Lists_Changed;
        StopRunning();
        lifetime.Cancel();
        lifetime.Dispose();
    }

    // The catalog.

    private void ApplyCatalog(CatalogLoadResult result)
    {
        starters = [];
        categories = [];
        trialStarters = SandboxTrialStarters.Empty;
        startersByReference.Clear();
        starterRows.Clear();
        categoryLabels.Clear();
        pillCache.Clear();
        Pills.Clear();
        if (result.Catalog is not { } catalog)
        {
            CatalogMessage = strings.GetString("ImagePickerCatalogUnavailable");
            return;
        }
        CatalogMessage = "";
        starters = catalog.Items;
        categories = catalog.Categories;
        trialStarters = new SandboxTrialStarters(catalog);
        foreach (var item in starters)
            startersByReference.TryAdd(item.PullReference, item);
        foreach (var category in categories)
            categoryLabels[category.Id] = CategoryLabel(category);
    }

    private string CategoryLabel(StarterCategory category)
    {
        try
        {
            return strings.GetString(category.LabelKey);
        }
        catch (InvalidOperationException)
        {
            // A category that a later catalog adds can come before its translation. Its own label is still honest.
            return category.DefaultLabel;
        }
    }

    // A policy that can't be read leaves nothing disabled, and WSLc decides. That is what an unreadable policy means.
    private WslPolicySnapshot? ReadPolicy()
    {
        try
        {
            return readPolicy();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    // Pills.

    private void SyncPills()
    {
        var wanted = new List<string> { AllPillId };
        if (lists.Lists.Pinned.Length > 0)
            wanted.Add(PinnedPillId);
        if (lists.Lists.Recent.Length > 0)
            wanted.Add(RecentPillId);
        wanted.AddRange(categories.Select(category => CategoryPillPrefix + category.Id));

        for (var index = 0; index < wanted.Count; index++)
        {
            var pill = PillFor(wanted[index]);
            if (index < Pills.Count && ReferenceEquals(Pills[index], pill))
                continue;
            var existing = Pills.IndexOf(pill);
            if (existing >= 0)
                Pills.Move(existing, index);
            else
                Pills.Insert(index, pill);
        }
        while (Pills.Count > wanted.Count)
            Pills.RemoveAt(Pills.Count - 1);
        if (!wanted.Contains(selectedPillId))
            selectedPillId = AllPillId;
        for (var index = 0; index < Pills.Count; index++)
        {
            var pill = Pills[index];
            pill.IsSelected = pill.Id == selectedPillId;
            pill.PositionInSet = index + 1;
            pill.SizeOfSet = Pills.Count;
        }
    }

    private ImagePickerPill PillFor(string id)
    {
        if (pillCache.TryGetValue(id, out var existing))
            return existing;
        var label = id switch
        {
            AllPillId => strings.GetString("ImagePickerPillAll"),
            PinnedPillId => strings.GetString("ImagePickerPillPinned"),
            RecentPillId => strings.GetString("ImagePickerPillRecent"),
            _ => categoryLabels.GetValueOrDefault(id[CategoryPillPrefix.Length..], "")
        };
        return pillCache[id] = new ImagePickerPill(id, label);
    }

    // Rows.

    private void RebuildRows(bool announce = false)
    {
        var rows = new List<ImagePickerRow>();
        switch (selectedPillId)
        {
            case PinnedPillId:
                rows.AddRange(lists.Lists.Pinned.Select(reference => RowForReference(reference, null)));
                break;
            case RecentPillId:
                rows.AddRange(lists.Lists.Recent.Select(recent => RowForReference(recent.Reference, recent.PulledAt)));
                break;
            case AllPillId:
                rows.AddRange(starters.Select(StarterRow));
                break;
            default:
                var category = selectedPillId[CategoryPillPrefix.Length..];
                rows.AddRange(starters.Where(item => item.CategoryId == category).Select(StarterRow));
                break;
        }

        var tokens = Filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length > 0)
        {
            rows = [.. rows.Where(row => tokens.All(token =>
                row.SearchText.Contains(token, StringComparison.CurrentCultureIgnoreCase)))];
        }

        foreach (var row in rows)
            RefreshRow(row);
        Rows = rows;
        EmptyMessage = rows.Count > 0 || HasCatalogMessage && selectedPillId == AllPillId
            ? ""
            : strings.GetString("ImagePickerEmptyFilter");
        if (announce)
            ResultAnnouncement = rows.Count > 0 ? Format("ImagePickerResultCount", rows.Count) : EmptyMessage;
    }

    private ImagePickerRow StarterRow(StarterImageItem item)
    {
        if (starterRows.TryGetValue(item.Id, out var existing))
            return existing;
        var badge = BadgeText(item);
        var architectures = ArchitecturesText(item.Architectures);
        var note = item.LaunchKind switch
        {
            StarterLaunchKind.Shell => strings.GetString("ImagePickerNoteShell"),
            StarterLaunchKind.PullOnly => strings.GetString("ImagePickerNotePullOnly"),
            _ => ""
        };
        return starterRows[item.Id] = new ImagePickerRow
        {
            Key = "starter:" + item.Id,
            Kind = ImagePickerRowKind.Starter,
            IdSuffix = item.Id,
            Name = item.DisplayName,
            BadgeText = badge,
            BadgeGlyph = item.TrustBadge == StarterTrustBadge.Publisher ? "\uE77B" : "\uE8EC",
            Summary = item.Summary,
            ArchitecturesText = architectures,
            Reference = item.PullReference,
            Note = note,
            BlockedText = strings.GetString("ImagePickerBlocked"),
            SearchText = string.Join(' ', item.DisplayName, badge, item.Publisher, item.Summary, item.PullReference)
        };
    }

    // A reference that the catalog lists is shown as its starter. Any other recent or pinned reference is only itself.
    private ImagePickerRow RowForReference(string reference, DateTimeOffset? pulledAt)
    {
        if (startersByReference.TryGetValue(reference, out var item))
            return StarterRow(item);
        var note = pulledAt is { } at
            ? Format("ImagePickerPulledOn", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : strings.GetString("ImagePickerPinnedReference");
        return new ImagePickerRow
        {
            Key = "reference:" + reference,
            Kind = ImagePickerRowKind.Reference,
            IdSuffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(reference)))[..16],
            Name = reference,
            Reference = reference,
            Note = note,
            BlockedText = strings.GetString("ImagePickerBlocked"),
            SearchText = reference
        };
    }

    private string BadgeText(StarterImageItem item) => item.TrustBadge switch
    {
        // Microsoft names itself, so the badge is the publisher and needs no translation.
        StarterTrustBadge.MicrosoftOfficial => item.Publisher,
        StarterTrustBadge.DockerOfficial => strings.GetString("ImagePickerBadgeDockerOfficial"),
        StarterTrustBadge.DockerSponsored => strings.GetString("ImagePickerBadgeDockerSponsored"),
        _ => Format("ImagePickerBadgePublisher", item.Publisher)
    };

    private string ArchitecturesText(ImmutableArray<string> architectures)
    {
        var x64 = architectures.Contains("linux/amd64", StringComparer.Ordinal);
        var arm64 = architectures.Contains("linux/arm64", StringComparer.Ordinal);
        var words = strings.GetString(x64 && arm64 ? "ImagePickerArchBoth" : arm64 ? "ImagePickerArchArm64Only" : "ImagePickerArchX64Only");
        return Format("ImagePickerArchitectures", words);
    }

    // Sets what is true of a row now: whether it is pinned, chosen or blocked, and the names that say so.
    private void RefreshRow(ImagePickerRow row)
    {
        RefreshTrial(row);
        var current = lists.Lists;
        row.IsBlocked = IsBlocked(row.Reference);
        row.IsPinned = current.Pinned.Contains(row.Reference, StringComparer.Ordinal);
        row.IsChosen = string.Equals(row.Reference, pull.Reference, StringComparison.Ordinal);
        var full = !row.IsPinned && !current.CanPin;
        row.CanPin = lists.CanSave && !full;
        row.PinName = Format(row.IsPinned ? "ImagePickerUnpinName" : "ImagePickerPinName", row.Name);
        row.PinHint = !lists.CanSave
            ? strings.GetString("ImagePickerPinNotSaved")
            : full ? strings.GetString("ImagePickerPinFull") : "";

        var parts = new List<string> { row.Name };
        if (row.BadgeText.Length > 0)
            parts.Add(row.BadgeText);
        if (row.ArchitecturesText.Length > 0)
            parts.Add(row.ArchitecturesText);
        if (row.ShowsReference)
            parts.Add(row.Reference);
        else if (row.Note.Length > 0)
            parts.Add(row.Note);
        if (row.IsBlocked)
            parts.Add(row.BlockedText);
        if (row.IsPinned)
            parts.Add(strings.GetString("ImagePickerRowPinned"));
        if (row.IsChosen)
            parts.Add(strings.GetString("ImagePickerRowChosen"));
        var name = string.Join(", ", parts);
        if (name != row.AccessibleName)
        {
            row.AccessibleName = name;
            RowChanged?.Invoke(this, row);
        }
    }

    private void RefreshShownRows()
    {
        foreach (var row in Rows)
            RefreshRow(row);
    }

    // The sandbox trial of a starter. The link needs a starter that the catalog marks for it, its image on this PC, and a trial that
    // is on for this PC: without the last, every such starter would offer something that can't start. A starter whose image has no
    // build for this PC shows the notice instead, and no trial.
    private void RefreshTrial(ImagePickerRow row)
    {
        var offer = SandboxTrialOffer.NotOffered;
        if (trial is not null && row.Kind == ImagePickerRowKind.Starter &&
            startersByReference.TryGetValue(row.Reference, out var starter) && starter.SandboxFriendly && trial.IsAvailable() &&
            LocalImageOf(starter) is not null)
            offer = SandboxTrialStarters.OfferFor(starter, imageIsPresent: true, host);
        row.TrialOffer = offer;
        row.TrialName = offer == SandboxTrialOffer.Offered ? Format("ImagePickerTrialName", row.Name) : "";
        row.TrialNotice = offer == SandboxTrialOffer.ArchitectureNotice && ArchitectureNoteFor(row.Reference) is { } note
            ? note.Short + " " + strings.GetString("ImagesTrialArchitectureNoTrial")
            : "";
    }

    // The image of this PC that is the starter's: its reference is the starter's, however Docker Hub is written.
    private ImageListItem? LocalImageOf(StarterImageItem starter) =>
        trial?.LocalImages().FirstOrDefault(image => trialStarters.Find(image.Reference)?.Id == starter.Id);

    /// <summary>
    /// The image of this PC that the sandbox trial of the row starts from, or null when the row offers none. The page starts the
    /// trial from this image, as it does from the menu of the same image.
    /// </summary>
    public ImageListItem? TrialImageFor(ImagePickerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.ShowsTrial && startersByReference.TryGetValue(row.Reference, out var starter) ? LocalImageOf(starter) : null;
    }

    // The lists and the policy.

    private bool IsBlocked(string reference) =>
        policy is not null && ImageReferenceValidator.IsValid(reference) &&
        policy.EvaluateRegistry(RegistryServer.FromReference(reference)) == RegistryAccess.Blocked;

    private void Lists_Changed(object? sender, EventArgs e) => post(ApplyListChanges);

    private void ApplyListChanges()
    {
        if (!loaded || disposed)
            return;
        var before = selectedPillId;
        SyncPills();
        RefreshNotice();
        if (selectedPillId != before || selectedPillId is PinnedPillId or RecentPillId)
            RebuildRows();
        else
            RefreshShownRows();
        // A new list forgets the registries that the person allowed, so a lookup that runs for one of them stops.
        if (lists.CanSave)
            allowedForNow.Clear();
        if (running is not null && current is { } registry && !IsAllowed(registry))
            StopRunning();
        SyncLive();
    }

    private void RefreshNotice()
    {
        var notice = lists.Notice;
        ListsNotice = notice switch
        {
            ImageShortListsNotice.Unreadable => strings.GetString("ImagePickerListsUnreadable"),
            ImageShortListsNotice.Damaged => strings.GetString("ImagePickerListsDamaged"),
            ImageShortListsNotice.NewerVersion => strings.GetString("ImagePickerListsNewerVersion"),
            ImageShortListsNotice.SaveFailed => strings.GetString("ImagePickerListsSaveFailed"),
            ImageShortListsNotice.StartNewListFailed => strings.GetString("ImagePickerListsStartFailed"),
            _ => ""
        };
        CanStartNewList = notice is ImageShortListsNotice.Unreadable or ImageShortListsNotice.Damaged
            or ImageShortListsNotice.NewerVersion or ImageShortListsNotice.StartNewListFailed;
    }

    // The line above the buttons.

    private void Pull_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ImagePullViewModel.Reference):
                // A choice made after a failure isn't the earlier one, also when it is the same image again.
                foreach (var registry in liveRegistries.Values)
                    registry.ReferenceAtError = "";
                RefreshShownRows();
                RefreshChosenTags();
                UpdateReview();
                break;
            case nameof(ImagePullViewModel.HasRunningOwner):
            case nameof(ImagePullViewModel.IsPulling):
                UpdateReview();
                break;
        }
    }

    private void UpdateReview()
    {
        var reference = pull.Reference;
        var reason = "";
        var chosen = "";
        ArchitectureNote? architecture = null;
        string? digest = null;
        var reviewable = false;
        if (reference.Length == 0)
        {
            reason = strings.GetString(Source == ImagePickerSource.DirectReference ? "ImagePickerReasonEnter" : "ImagePickerReasonChoose");
        }
        else if (!ImageReferenceValidator.IsValid(reference))
        {
            reason = strings.GetString("ImagePullDialogInvalidReference");
        }
        else if (policy is not null && policy.EvaluateRegistry(RegistryServer.FromReference(reference)) == RegistryAccess.Blocked)
        {
            reason = Format("ImagePickerBlockedReason", RegistryServer.FromReference(reference));
        }
        else
        {
            reviewable = true;
            chosen = reference;
            // What the registry reported about the tag that the person chose counts for that exact reference only.
            var picked = chosenTag is { } tag && string.Equals(tag.Reference, reference, StringComparison.Ordinal) ? tag.Tag : null;
            architecture = LiveArchitectureNote(picked) ?? ArchitectureNoteFor(reference);
            digest = picked?.Digest;
        }

        ReviewReason = reason;
        ReviewReference = chosen;
        ReviewNotice = architecture?.Short ?? "";
        pull.ChosenFacts = reviewable ? new ChosenImageFacts(reference, architecture?.Full, digest) : null;
        CanReview = reviewable && pull.CanPull;
        ServiceStarter = CanReview && OffersRun && IsStartersVisible && architecture is null &&
            startersByReference.TryGetValue(reference, out var starter) && starter.LaunchKind == StarterLaunchKind.Service
            ? starter
            : null;
        UpdateEarlierChoice();
        ReviewAnnouncement = reviewable ? string.Join(' ', Format("ImagePickerChosenLine", chosen), ReviewNotice).Trim() : reason;
        OnPropertyChanged(nameof(ReviewReferencePrefix));
        OnPropertyChanged(nameof(ReviewReferenceSuffix));
    }

    private void UpdateEarlierChoice()
    {
        var keeps = ReviewReference.Length > 0 && Live.IsError &&
            string.Equals(current?.ReferenceAtError, ReviewReference, StringComparison.Ordinal);
        if (keeps == KeepsEarlierChoice)
            return;
        KeepsEarlierChoice = keeps;
        OnPropertyChanged(nameof(KeepsEarlierChoice));
        OnPropertyChanged(nameof(ReviewReferencePrefix));
        OnPropertyChanged(nameof(ReviewReferenceSuffix));
    }

    // An image that the catalog describes has no build for this PC when its architectures lack the platform of this PC. A
    // typed reference is described by the catalog too, when it is exactly a starter's reference.
    private ArchitectureNote? ArchitectureNoteFor(string reference)
    {
        if (!startersByReference.TryGetValue(reference, out var item) ||
            StarterCompatibility.For(item, host) != ArchitectureSupport.NotSupported)
            return null;
        var supported = item.Architectures.Contains("linux/arm64", StringComparer.Ordinal) ? ArchitectureName(arm64: true) : ArchitectureName(arm64: false);
        return NoteFor(supported, ArchitectureName(host == RuntimeArchitecture.Arm64));
    }

    // The same two sentences everywhere an image has no build for this PC. The short one is for the line above the buttons, which
    // keeps its height for the list, and the full one is for the review, which people read before anything happens.
    private ArchitectureNote NoteFor(string? supported, string thisPc) => supported is null
        ? new(Format("ImagePickerNoticeShortNone", thisPc), Format("ImagePickerArchitectureNoticeNone", thisPc))
        : new(Format("ImagePickerNoticeShort", supported, thisPc), Format("ImagePickerArchitectureNotice", supported, thisPc));

    private readonly record struct ArchitectureNote(string Short, string Full);

    private string ArchitectureName(bool arm64) =>
        strings.GetString(arm64 ? "ImagePickerArchNameArm64" : "ImagePickerArchNameX64");

    private string ChosenLineKey => KeepsEarlierChoice ? "ImagePickerStillChosenLine" : "ImagePickerChosenLine";

    private string ChosenLine(string reference) => Format(ChosenLineKey, reference);

    private (string Prefix, string Suffix) ChosenLineParts()
    {
        var format = strings.GetString(ChosenLineKey);
        var at = format.IndexOf("{0}", StringComparison.Ordinal);
        return at < 0 ? (format, "") : (format[..at], format[(at + 3)..]);
    }

    private string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), arguments);
}
