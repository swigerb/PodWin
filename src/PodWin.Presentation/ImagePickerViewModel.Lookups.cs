using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;

namespace PodWin.Presentation;

// The live part of the dialog: Microsoft Artifact Registry, Docker Hub and Quay.io. This file is the one place of the
// dialog that calls a registry lookup, and every call starts in LookupAsync. That method runs only for a registry that the person
// allowed, and only after an explicit action of the person: Search, Look up, opening a repository, Show more, a tag filter or
// an exact tag. Opening the dialog, choosing a registry, typing, a pill, a filter or a pin never reach it.
public sealed partial class ImagePickerViewModel
{
    private const int maximumNameRunes = 255;
    private const int maximumDescriptionRunes = 200;
    private const int searchTextLength = 100;
    private const int repositoryNameLength = 255;
    private const int tagsInTheLastPage = 1000;
    private static readonly TimeSpan maximumAllowanceWindow = TimeSpan.FromDays(7);

    private readonly Dictionary<ImagePickerSource, LiveRegistry> liveRegistries = [];
    private readonly HashSet<string> allowedForNow = new(StringComparer.Ordinal);
    private LiveRegistry? current;
    private CancellationTokenSource? running;
    private int lookupVersion;
    private bool syncing;
    private (string Reference, RegistryTagResult Tag)? chosenTag;

    /// <summary>
    /// What the live part of the dialog shows for the registry that From has chosen, or nothing for the other choices. It is
    /// replaced as a whole whenever any of it changes.
    /// </summary>
    [ObservableProperty]
    public partial ImagePickerLiveView Live { get; private set; } = ImagePickerLiveView.None;

    /// <summary>The search text, or the exact repository name where the registry has no search. Typing sends nothing.</summary>
    [ObservableProperty]
    public partial string LiveQuery { get; set; } = "";

    /// <summary>The text that a tag name must contain. It is applied only when the person asks.</summary>
    [ObservableProperty]
    public partial string TagFilter { get; set; } = "";

    /// <summary>The exact name of a tag to look up. It is looked up only when the person asks.</summary>
    [ObservableProperty]
    public partial string ExactTag { get; set; } = "";

    /// <summary>
    /// What a screen reader hears once: that a lookup started, what it found, why it failed, or the first-use notice. The dialog
    /// announces each change as it is set.
    /// </summary>
    [ObservableProperty]
    public partial string LiveAnnouncement { get; private set; } = "";

    public bool IsLiveVisible => current is not null;

    /// <summary>Raised when the name that a tag row gives to assistive technology changes, so the page can refresh it.</summary>
    public event EventHandler<ImagePickerTagRow>? TagRowChanged;

    partial void OnLiveQueryChanged(string value)
    {
        if (!syncing && current is { } registry)
            registry.Query = value;
    }

    partial void OnTagFilterChanged(string value)
    {
        if (!syncing && current is { } registry)
            registry.TagFilter = value;
    }

    partial void OnExactTagChanged(string value)
    {
        if (!syncing && current is { } registry)
            registry.ExactTag = value;
    }

    // The options of From for the three registries. Their texts are the names that people know.
    private IEnumerable<ImagePickerSourceOption> CreateLiveRegistries(ImageRegistries registries)
    {
        var all = new (ImagePickerSource Source, string Host, string Server, string NameKey, IRegistryLookup Lookup, IDockerHubRegistry? Hub)[]
        {
            (ImagePickerSource.MicrosoftArtifactRegistry, LookupHosts.MicrosoftArtifactRegistry, "mcr.microsoft.com",
                "ImagePickerSourceMcr", registries.Mcr, null),
            (ImagePickerSource.DockerHub, LookupHosts.DockerHub, RegistryServer.DockerHub,
                "ImagePickerSourceDockerHub", registries.DockerHub, registries.DockerHub),
            (ImagePickerSource.Quay, LookupHosts.Quay, "quay.io", "ImagePickerSourceQuay", registries.Quay, null)
        };
        foreach (var (source, host, server, nameKey, lookup, hub) in all)
        {
            var name = strings.GetString(nameKey);
            liveRegistries[source] = new LiveRegistry(source, host, server, name, lookup, hub);
            yield return new ImagePickerSourceOption(source, name);
        }
    }

    private static bool IsLive(ImagePickerSource source) =>
        source is ImagePickerSource.MicrosoftArtifactRegistry or ImagePickerSource.DockerHub or ImagePickerSource.Quay;

    // Leaving the choice cancels the running lookup. The notice is about one visit, so it is not there when the person returns.
    private void ChangeLiveSource()
    {
        StopRunning();
        foreach (var registry in liveRegistries.Values)
            registry.AskingFirstUse = false;
        current = liveRegistries.GetValueOrDefault(Source);
        OnPropertyChanged(nameof(IsLiveVisible));
        SyncLive();
        // The reason that a blocked registry can't be searched is said once, as the person arrives.
        if (Live.IsBlocked)
            Announce(Live.BlockedText);
    }

    // Actions of the person.

    /// <summary>
    /// Search, or Look up where the registry has no search. It sends nothing before the person allowed the registry: the
    /// first time, it shows the notice that names what the registry receives, and the person chooses.
    /// </summary>
    public async Task SearchAsync()
    {
        if (current is not { } registry || IsBlockedServer(registry.Server))
            return;
        var text = registry.Query.Trim();
        if (text.Length == 0)
        {
            Say(registry, strings.GetString(registry.CanSearch ? "ImagePickerEnterSearch" : "ImagePickerEnterRepository"), error: true);
            return;
        }
        if (!IsAllowed(registry))
        {
            registry.AskingFirstUse = true;
            registry.Status = "";
            registry.IsError = false;
            SyncLive();
            Announce(string.Join(' ', Live.FirstUseTitle, Live.FirstUseBody, Live.FirstUseSaveNote).Trim());
            return;
        }
        await FindAsync(registry, text);
    }

    /// <summary>The person allowed the registry that the notice names. The choice is kept, and the lookup that was asked for runs.</summary>
    public async Task AllowAndSearchAsync()
    {
        if (current is not { } registry || !registry.AskingFirstUse)
            return;
        try
        {
            await lists.AllowLookupAsync(registry.Host, lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        // A list file that can't be written can't keep the choice, so it holds until this dialog closes.
        if (!lists.Lists.IsLookupAllowed(registry.Host))
            allowedForNow.Add(registry.Host);
        registry.AskingFirstUse = false;
        SyncLive();
        var text = registry.Query.Trim();
        if (text.Length == 0)
            Say(registry, strings.GetString(registry.CanSearch ? "ImagePickerEnterSearch" : "ImagePickerEnterRepository"), error: true);
        else
            await FindAsync(registry, text);
    }

    /// <summary>Not now: nothing was sent, and nothing is allowed.</summary>
    public void DeclineFirstUse()
    {
        if (current is not { } registry || !registry.AskingFirstUse)
            return;
        registry.AskingFirstUse = false;
        SyncLive();
    }

    /// <summary>
    /// The person takes the permission back. What the registry showed is forgotten, and the next lookup asks again, in any case.
    /// A save that runs is waited for, this take-back's or an earlier one's, so that what PodWin says is how it ended. When the file
    /// can't be saved, it still allows the registry, so PodWin would search without asking after a restart: the row beside Take
    /// back says so and stays until a save succeeds, and choosing Take back again tries the save again.
    /// </summary>
    public async Task TakeBackAsync()
    {
        if (current is not { } registry)
            return;
        try
        {
            await lists.RevokeLookupAsync(registry.Host, lifetime.Token);
            await lists.WhenSavedAsync();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        allowedForNow.Remove(registry.Host);
        StopRunning();
        registry.Clear();
        if (IsTakeBackUnsaved(registry))
        {
            SyncLive();
            Announce(strings.GetString("ImagePickerTakeBackNotSaved"));
        }
        else
            Say(registry, Format("ImagePickerTakenBack", registry.Name), error: false);
    }

    /// <summary>Cancel: stops waiting for the running lookup. It never starts another, and nothing is repeated.</summary>
    public void CancelLookup()
    {
        if (current is not { } registry || registry.Working.Length == 0)
            return;
        StopRunning();
        Say(registry, Format("ImagePickerLookupCanceled", registry.Name), error: false);
    }

    /// <summary>Opens a repository that a search found, which lists its tags. The person chose it, so this is an explicit action.</summary>
    public async Task OpenRepositoryAsync(ImagePickerRepositoryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (current is { } registry && registry.Mode == LiveMode.Repositories)
            await OpenRepositoryAsync(registry, row.Repository, "", "ImagePickerInvalidRepository");
    }

    /// <summary>Applies the tag filter of the box, for a registry that can filter tags. It is never applied while the person types.</summary>
    public async Task ApplyTagFilterAsync()
    {
        if (current is { Mode: LiveMode.Tags, CanFilterTags: true } registry)
            await OpenRepositoryAsync(registry, registry.Repository, registry.TagFilter.Trim(), "ImagePickerInvalidFilter");
    }

    /// <summary>Looks up one tag by its exact name, which also reports its architectures and its digest where the registry has them.</summary>
    public async Task LookUpTagAsync()
    {
        if (current is not { Mode: LiveMode.Tags } registry)
            return;
        var tag = registry.ExactTag.Trim();
        if (tag.Length == 0)
        {
            Say(registry, strings.GetString("ImagePickerInvalidTag"), error: true);
            return;
        }
        var repository = registry.Repository;
        var outcome = await LookupAsync(registry, Format("ImagePickerWorkingTag", registry.Name),
            (lookups, token) => lookups.Registry.GetTagAsync(repository, tag, token));
        if (!TryTake(registry, outcome, "ImagePickerInvalidTag", "ImagePickerFailNotFoundTag", clearOnFailure: false, out var found))
            return;
        var row = TagRow(registry, repository, found);
        registry.Tags = [row, .. registry.Tags.Where(existing => existing.Name != row.Name)];
        Say(registry, Format("ImagePickerTagFound", row.Name), error: false);
    }

    /// <summary>Shows the next 100 repositories or tags.</summary>
    public async Task ShowMoreAsync()
    {
        if (current is not { } registry)
            return;
        if (registry is { Mode: LiveMode.Repositories, RepositoriesHaveMore: true })
            await SearchRepositoriesAsync(registry, registry.SearchedText, registry.RepositoryPage + 1);
        else if (registry is { Mode: LiveMode.Tags, TagsHaveMore: true })
            await MoreTagsAsync(registry);
    }

    /// <summary>Back to the repositories that the search found. It makes no request.</summary>
    public void BackToResults()
    {
        if (current is not { Mode: LiveMode.Tags, CanSearch: true } registry)
            return;
        StopRunning();
        registry.Mode = LiveMode.Repositories;
        registry.Tags = [];
        registry.Repository = "";
        registry.Allowance = "";
        registry.Status = RepositoriesStatus(registry);
        registry.IsError = false;
        SyncLive();
        Announce(registry.Status);
    }

    /// <summary>Fills in the reference of a tag. It never starts the review: the person chooses Review pull… for that.</summary>
    public bool ChooseTag(ImagePickerTagRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanChoose || row.Tag is not { } tag)
            return false;
        chosenTag = (row.Reference, tag);
        pull.Reference = row.Reference;
        UpdateReview();
        RefreshChosenTags();
        return true;
    }

    // Lookups.

    private Task FindAsync(LiveRegistry registry, string text) =>
        registry.CanSearch
            ? SearchRepositoriesAsync(registry, text, page: 1)
            : OpenRepositoryAsync(registry, text, "", "ImagePickerInvalidRepository");

    private async Task SearchRepositoriesAsync(LiveRegistry registry, string text, int page)
    {
        var first = page == 1;
        var outcome = await LookupAsync(registry,
            Format(first ? "ImagePickerWorkingSearch" : "ImagePickerWorkingMore", registry.Name),
            (lookups, token) => lookups.Registry.SearchAsync(text, page, token));
        if (!TryTake(registry, outcome, "ImagePickerInvalidSearch", "ImagePickerFailUnexpected", clearOnFailure: first, out var found))
            return;
        var rows = found.Items.Select(RepositoryRow).ToList();
        if (!first)
        {
            var known = registry.Repositories.Select(row => row.Repository).ToHashSet(StringComparer.Ordinal);
            rows = [.. registry.Repositories, .. rows.Where(row => !known.Contains(row.Repository))];
        }
        registry.Mode = LiveMode.Repositories;
        registry.SearchedText = text;
        registry.Repositories = rows;
        registry.RepositoryPage = page;
        registry.RepositoriesHaveMore = found.HasMore;
        Say(registry, RepositoriesStatus(registry), error: false);
    }

    // The tags of one repository. Where the registry has no search, this is the lookup that the person types, so it also reads the
    // anonymous pull limit that Docker Hub reports, which uses up no pull.
    private async Task OpenRepositoryAsync(LiveRegistry registry, string repository, string filter, string invalidKey)
    {
        var outcome = await LookupAsync(registry, Format("ImagePickerWorkingTags", registry.Name), async (lookups, token) =>
        {
            var page = await lookups.Registry.ListTagsAsync(repository, filter.Length == 0 ? null : filter, 1, token);
            DockerHubPullAllowance? allowance = null;
            if (lookups.DockerHub is { } hub)
            {
                try
                {
                    allowance = await hub.GetPullAllowanceAsync(token);
                }
                catch (RegistryLookupException)
                {
                    // The tags are what the person asked for. Without the limit, the line says that it is not reported.
                }
            }
            return (Page: page, Allowance: allowance);
        });
        if (!TryTake(registry, outcome, invalidKey, "ImagePickerFailNotFoundRepository", clearOnFailure: !registry.CanSearch, out var found))
            return;
        registry.Mode = LiveMode.Tags;
        registry.Repository = repository;
        registry.AppliedTagFilter = filter;
        registry.Tags = found.Page.Items.Select(tag => TagRow(registry, repository, tag)).ToList();
        registry.TagPage = 1;
        registry.TagsHaveMore = found.Page.HasMore;
        registry.ExactTag = "";
        registry.Allowance = registry.DockerHub is null ? "" : AllowanceText(found.Allowance);
        SyncExactTag(registry);
        Say(registry, TagsStatus(registry), error: false);
    }

    private async Task MoreTagsAsync(LiveRegistry registry)
    {
        var repository = registry.Repository;
        var filter = registry.AppliedTagFilter;
        var page = registry.TagPage + 1;
        var outcome = await LookupAsync(registry, Format("ImagePickerWorkingMore", registry.Name),
            (lookups, token) => lookups.Registry.ListTagsAsync(repository, filter.Length == 0 ? null : filter, page, token));
        if (!TryTake(registry, outcome, "ImagePickerInvalidTag", "ImagePickerFailNotFoundRepository", clearOnFailure: false, out var found))
            return;
        var known = registry.Tags.Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        registry.Tags = [.. registry.Tags, .. found.Items.Select(tag => TagRow(registry, repository, tag)).Where(row => !known.Contains(row.Name))];
        registry.TagPage = page;
        registry.TagsHaveMore = found.HasMore;
        Say(registry, TagsStatus(registry), error: false);
    }

    // The one gate. Every request of this dialog starts here, and only for a registry that the person allowed and that the
    // policy of the person's organization does not block. A lookup that starts cancels the running one, and its own answer
    // counts only while no newer lookup, cancel, change of the choice or close came after it.
    private async Task<LookupOutcome<T>> LookupAsync<T>(
        LiveRegistry registry, string working, Func<Lookups, CancellationToken, Task<T>> call)
    {
        if (disposed || !IsAllowed(registry) || IsBlockedServer(registry.Server))
            return new(LookupEnd.NotAllowed);
        StopRunning();
        var version = lookupVersion;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        running = cancellation;
        registry.Working = working;
        SyncLive();
        Announce(working);
        try
        {
            var value = await call(new Lookups(registry.Lookup, registry.DockerHub), cancellation.Token);
            return version == lookupVersion ? new(LookupEnd.Done, value) : new(LookupEnd.Stale);
        }
        catch (OperationCanceledException)
        {
            return new(LookupEnd.Stale);
        }
        catch (RegistryLookupException failure)
        {
            return version == lookupVersion ? new(LookupEnd.Failed, Failure: failure) : new(LookupEnd.Stale);
        }
        catch (ArgumentException)
        {
            return version == lookupVersion ? new(LookupEnd.Invalid) : new(LookupEnd.Stale);
        }
        catch (Exception)
        {
            // Whatever else goes wrong, a registry never takes the dialog down, and nothing of it is shown.
            return version == lookupVersion ? new(LookupEnd.Unexpected) : new(LookupEnd.Stale);
        }
        finally
        {
            if (ReferenceEquals(running, cancellation))
            {
                running = null;
                registry.Working = "";
            }
            cancellation.Dispose();
        }
    }

    // Stops waiting for whatever runs and makes sure that its answer is never used.
    private void StopRunning()
    {
        lookupVersion++;
        var source = running;
        running = null;
        try
        {
            source?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The lookup ended first.
        }
        foreach (var registry in liveRegistries.Values)
            registry.Working = "";
    }

    // The value of a finished lookup, or false after the lookup said why it has none. A stale answer says nothing at all.
    private bool TryTake<T>(
        LiveRegistry registry, LookupOutcome<T> outcome, string invalidKey, string notFoundKey, bool clearOnFailure,
        [NotNullWhen(true)] out T? value)
    {
        value = outcome.Value;
        switch (outcome.End)
        {
            case LookupEnd.Done:
                return value is not null;
            case LookupEnd.Stale:
                return false;
            case LookupEnd.NotAllowed:
                Say(registry, Format("ImagePickerNotAllowed", registry.Name, ActionName(registry)), error: true);
                return false;
            case LookupEnd.Invalid:
                Say(registry, strings.GetString(invalidKey), error: true);
                return false;
            case LookupEnd.Failed:
                if (clearOnFailure)
                    ForgetResults(registry);
                Say(registry, FailureText(registry, outcome.Failure!, notFoundKey), error: true);
                return false;
            default:
                if (clearOnFailure)
                    ForgetResults(registry);
                Say(registry, Format("ImagePickerFailUnexpected", registry.Name, DirectName), error: true);
                return false;
        }
    }

    private static void ForgetResults(LiveRegistry registry)
    {
        registry.Mode = LiveMode.None;
        registry.Repositories = [];
        registry.Tags = [];
        registry.Repository = "";
        registry.Allowance = "";
    }

    // Each failure has its own plain message, and each says what to do next. The name is the registry's name from this app, never a
    // word of the response. A failure that trying again may not fix points to Type a reference, which needs no lookup.
    private string FailureText(LiveRegistry registry, RegistryLookupException failure, string notFoundKey) => failure.Failure switch
    {
        RegistryFailure.Offline => Format("ImagePickerFailOffline", registry.Name),
        RegistryFailure.TimedOut => Format("ImagePickerFailTimedOut", registry.Name),
        RegistryFailure.RateLimited when failure.RetryAfter is { } wait =>
            Format("ImagePickerFailRateLimitedAt", registry.Name, RetryTime(wait)),
        RegistryFailure.RateLimited => Format("ImagePickerFailRateLimited", registry.Name),
        RegistryFailure.NotFound => Format(notFoundKey, registry.Name, DirectName),
        RegistryFailure.Refused => Format("ImagePickerFailRefused", registry.Name, DirectName),
        RegistryFailure.Redirected => Format("ImagePickerFailRedirected", registry.Name, DirectName),
        _ => Format("ImagePickerFailUnexpected", registry.Name, DirectName)
    };

    // The names of two choices of From, so that a message that points to one says it the way the choice does.
    private string DirectName => strings.GetString("ImagePickerSourceDirect");

    private string ActionName(LiveRegistry registry) =>
        strings.GetString(registry.CanSearch ? "ImagePickerActionSearch" : "ImagePickerActionLookUp");

    // The clock time to try again, so no plural form and no unit has to be translated. A later day names its date too.
    private string RetryTime(TimeSpan wait)
    {
        var now = time.GetLocalNow();
        var at = now + wait;
        return at.ToString(at.Date == now.Date ? "t" : "g", CultureInfo.CurrentCulture);
    }

    // What is on screen.

    private void Say(LiveRegistry registry, string text, bool error)
    {
        registry.Status = text;
        registry.IsError = error;
        registry.ReferenceAtError = error ? pull.Reference : "";
        SyncLive();
        // One announcement for both: a second one could cut off the advice in the first.
        Announce(KeepsEarlierChoice ? text + " " + ChosenLine(ReviewReference) : text);
    }

    // Said once per event. The person pressing the button again is a new event, so the same words are said again.
    private void Announce(string text)
    {
        if (string.Equals(LiveAnnouncement, text, StringComparison.Ordinal))
            OnPropertyChanged(nameof(LiveAnnouncement));
        else
            LiveAnnouncement = text;
    }

    private string RepositoriesStatus(LiveRegistry registry) => registry.Repositories.Count == 0
        ? strings.GetString("ImagePickerNoRepositories")
        : WithMore(Format("ImagePickerRepositoriesFound", registry.Repositories.Count), registry.RepositoriesHaveMore);

    private string TagsStatus(LiveRegistry registry) => registry.Tags.Count == 0
        ? strings.GetString("ImagePickerNoTags")
        : WithMore(Format("ImagePickerTagsFound", registry.Tags.Count), registry.TagsHaveMore);

    private string WithMore(string text, bool hasMore) =>
        hasMore ? text + " " + strings.GetString("ImagePickerMoreAvailable") : text;

    // What Docker Hub reports, and what it counts: the pulls that are left for this PC's address, in the window that Docker Hub
    // sends. Other PCs behind the same address share them. A window that Docker Hub does not send is left out of the sentence.
    private string AllowanceText(DockerHubPullAllowance? allowance)
    {
        if (allowance is not { Limit: { } limit, Remaining: { } remaining })
            return strings.GetString("ImagePickerAllowanceUnknown");
        return WindowText(allowance.Window) is { } window
            ? Format("ImagePickerAllowanceLeftIn", remaining, limit, window)
            : Format("ImagePickerAllowanceLeft", remaining, limit);
    }

    // The window in hours, or in minutes when it is not a whole number of hours. A window in any other shape, or one that is not
    // a plain length of time, is left out: it can't be said in a unit that a person reads at a glance.
    private string? WindowText(TimeSpan? window)
    {
        if (window is not { } span || span <= TimeSpan.Zero || span > maximumAllowanceWindow || span.Ticks % TimeSpan.TicksPerMinute != 0)
            return null;
        var minutes = (long)span.TotalMinutes;
        return minutes % 60 == 0
            ? Format(minutes == 60 ? "ImagePickerWindowHour" : "ImagePickerWindowHours", minutes / 60)
            : Format(minutes == 1 ? "ImagePickerWindowMinute" : "ImagePickerWindowMinutes", minutes);
    }

    // A list file that can't be written can't keep the choice, so the choice holds in memory for this dialog only. Once the file
    // can be written again, the lists are the only record, and what they forgot is forgotten.
    private bool IsAllowed(LiveRegistry registry) =>
        lists.Lists.IsLookupAllowed(registry.Host) || !lists.CanSave && allowedForNow.Contains(registry.Host);

    // The person took the permission back, so PodWin asks again in this run, but the file still allows the registry and the last
    // save failed: a restart would search without asking. A save that runs has not failed, however the lists in memory differ from
    // the file while it does, so only the keeper's report of a failed save counts.
    private bool IsTakeBackUnsaved(LiveRegistry registry) =>
        lists.Notice == ImageShortListsNotice.SaveFailed &&
        !lists.Lists.IsLookupAllowed(registry.Host) && lists.OnDisk.IsLookupAllowed(registry.Host);

    // What the row beside Take back says. The file is what makes a choice last, so the row says when a save failed and the file does
    // not hold the last choice: a permission that is not saved and a take-back that is not saved. What can't be saved at all holds
    // for this dialog. While a save runs, the row says what the person did.
    private string PermissionTextFor(LiveRegistry registry, bool allowed, bool takeBackUnsaved)
    {
        if (takeBackUnsaved)
            return strings.GetString("ImagePickerTakeBackNotSaved");
        if (!allowed)
            return "";
        var key = !lists.Lists.IsLookupAllowed(registry.Host) ? "ImagePickerAllowedForNow"
            : lists.Notice == ImageShortListsNotice.SaveFailed && !lists.OnDisk.IsLookupAllowed(registry.Host) ? "ImagePickerAllowedNotSaved"
            : "ImagePickerAllowedStatus";
        return Format(key, registry.Name);
    }

    private bool IsBlockedServer(string server) =>
        policy is not null && policy.EvaluateRegistry(server) == RegistryAccess.Blocked;

    private void SyncExactTag(LiveRegistry registry)
    {
        if (!ReferenceEquals(registry, current))
            return;
        syncing = true;
        try
        {
            ExactTag = registry.ExactTag;
        }
        finally
        {
            syncing = false;
        }
    }

    // Puts what the dialog remembers about the chosen registry on the screen.
    private void SyncLive()
    {
        if (current is not { } registry)
        {
            Live = ImagePickerLiveView.None;
            UpdateEarlierChoice();
            return;
        }
        var blocked = IsBlockedServer(registry.Server);
        var allowed = IsAllowed(registry);
        var takeBackUnsaved = IsTakeBackUnsaved(registry);
        var firstUse = registry.AskingFirstUse && !blocked && !allowed;
        var search = registry.CanSearch;
        var working = registry.Working.Length > 0;
        var repositories = registry.Mode == LiveMode.Repositories && !firstUse;
        var tags = registry.Mode == LiveMode.Tags && !firstUse;
        Live = new ImagePickerLiveView
        {
            Intro = Format(search ? "ImagePickerLiveIntroSearch" : "ImagePickerLiveIntroLookUp", registry.Name),
            QueryName = strings.GetString(search ? "ImagePickerQuerySearchName" : "ImagePickerQueryLookUpName"),
            QueryPlaceholder = strings.GetString(search ? "ImagePickerQuerySearchPlaceholder" : "ImagePickerQueryLookUpPlaceholder"),
            QueryMaxLength = search ? searchTextLength : repositoryNameLength,
            ActionText = strings.GetString(search ? "ImagePickerActionSearch" : "ImagePickerActionLookUp"),
            CanSearch = !blocked,
            IsBlocked = blocked,
            BlockedText = blocked ? Format("ImagePickerLiveBlockedReason", registry.Server) : "",
            IsAllowed = allowed && !blocked,
            CanTakeBack = (allowed || takeBackUnsaved) && !blocked,
            PermissionText = blocked ? "" : PermissionTextFor(registry, allowed, takeBackUnsaved),
            TakeBackText = strings.GetString("ImagePickerTakeBackText"),
            TakeBackName = Format("ImagePickerTakeBackName", registry.Name),
            IsFirstUseVisible = firstUse,
            FirstUseTitle = Format("ImagePickerFirstUseTitle", registry.Name),
            FirstUseBody = strings.GetString(FirstUseKey(registry.Source)),
            FirstUseSaveNote = lists.CanSave ? "" : strings.GetString("ImagePickerFirstUseNotSaved"),
            AllowText = strings.GetString(search ? "ImagePickerAllowSearch" : "ImagePickerAllowLookUp"),
            IsWorking = working,
            Status = firstUse ? "" : working ? registry.Working : registry.Status,
            IsError = !firstUse && !working && registry.IsError,
            AllowanceText = tags ? registry.Allowance : "",
            ShowRepositories = repositories,
            Repositories = registry.Repositories,
            CanShowMoreRepositories = repositories && registry.RepositoriesHaveMore,
            ShowTags = tags,
            TagsHeading = tags ? Format("ImagePickerTagsHeading", Display(registry.Repository, maximumNameRunes)) : "",
            CanGoBack = tags && search,
            CanFilterTags = registry.CanFilterTags,
            Tags = registry.Tags,
            CanShowMoreTags = tags && registry.TagsHaveMore,
            TagsNote = tags && !registry.CanFilterTags && !registry.TagsHaveMore && registry.Tags.Count >= tagsInTheLastPage
                ? strings.GetString("ImagePickerTagsEnd")
                : ""
        };
        UpdateEarlierChoice();
        syncing = true;
        try
        {
            LiveQuery = registry.Query;
            TagFilter = registry.TagFilter;
            ExactTag = registry.ExactTag;
        }
        finally
        {
            syncing = false;
        }
    }

    private static string FirstUseKey(ImagePickerSource source) => source switch
    {
        ImagePickerSource.MicrosoftArtifactRegistry => "ImagePickerFirstUseMcr",
        ImagePickerSource.DockerHub => "ImagePickerFirstUseDockerHub",
        _ => "ImagePickerFirstUseQuay"
    };

    // Rows. Registry text is untrusted: it is limited, kept to one line, and hidden characters show as codes.

    private ImagePickerRepositoryRow RepositoryRow(RegistryRepositoryResult result) => new()
    {
        Name = Display(result.Name, maximumNameRunes),
        Repository = result.Name,
        Description = Display(result.Description, maximumDescriptionRunes),
        IdSuffix = HashOf(result.Name)
    };

    private ImagePickerTagRow TagRow(LiveRegistry registry, string repository, RegistryTagResult tag)
    {
        var reference = registry.ReferenceFor(repository, tag.Name);
        var notReported = strings.GetString("ImagePickerNotReported");
        var row = new ImagePickerTagRow
        {
            Name = Display(tag.Name, maximumNameRunes),
            Reference = reference,
            ArchitecturesText = Format("ImagePickerArchitectures", TagArchitectures(tag, notReported)),
            SizeText = Format("ImagePickerTagSize", tag.CompressedSize is { } size and >= 0
                ? BinarySizeFormatter.Format(size, CultureInfo.CurrentCulture)
                : notReported),
            UpdatedText = Format("ImagePickerTagUpdated", tag.LastUpdated is { } updated
                ? updated.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)
                : notReported),
            IdSuffix = HashOf(reference),
            CanChoose = ImageReferenceValidator.IsValid(reference),
            Tag = tag
        };
        NameTagRow(row);
        return row;
    }

    private string TagArchitectures(RegistryTagResult tag, string notReported)
    {
        if (tag.Platforms.IsDefaultOrEmpty)
            return notReported;
        var x64 = tag.Platforms.Any(platform => platform is { Os: "linux", Architecture: "amd64" });
        var arm64 = tag.Platforms.Any(platform => platform is { Os: "linux", Architecture: "arm64" });
        return strings.GetString(x64 && arm64 ? "ImagePickerArchBoth"
            : arm64 ? "ImagePickerArchArm64Only"
            : x64 ? "ImagePickerArchX64Only"
            : "ImagePickerArchNeither");
    }

    // The architectures of the tag that the person chose, when the registry reported them and none is this PC's.
    private ArchitectureNote? LiveArchitectureNote(RegistryTagResult? tag)
    {
        if (tag is null || tag.SupportFor(host) != ArchitectureSupport.NotSupported)
            return null;
        var x64 = tag.Platforms.Any(platform => platform is { Os: "linux", Architecture: "amd64" });
        var arm64 = tag.Platforms.Any(platform => platform is { Os: "linux", Architecture: "arm64" });
        var thisPc = ArchitectureName(host == RuntimeArchitecture.Arm64);
        return x64 == arm64 ? NoteFor(null, thisPc) : NoteFor(ArchitectureName(arm64), thisPc);
    }

    private void RefreshChosenTags()
    {
        foreach (var registry in liveRegistries.Values)
        {
            foreach (var row in registry.Tags)
                NameTagRow(row);
        }
    }

    // The accessible name reads the tag, its architectures, its size and its date, in that order, then whether it is chosen.
    private void NameTagRow(ImagePickerTagRow row)
    {
        var chosen = string.Equals(row.Reference, pull.Reference, StringComparison.Ordinal);
        row.IsChosen = chosen;
        var name = string.Join(", ", chosen
            ? [row.Name, row.ArchitecturesText, row.SizeText, row.UpdatedText, strings.GetString("ImagePickerRowChosen")]
            : [row.Name, row.ArchitecturesText, row.SizeText, row.UpdatedText]);
        if (name == row.AccessibleName)
            return;
        row.AccessibleName = name;
        TagRowChanged?.Invoke(this, row);
    }

    private static string Display(string? text, int maximumRunes) =>
        text is null ? "" : UntrustedText.ShowHiddenCharacters(Truncate(text.Trim(), maximumRunes));

    // The first runes of a text, so that a surrogate pair is never cut in two.
    private static string Truncate(string text, int maximumRunes)
    {
        var length = 0;
        var runes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (runes++ == maximumRunes)
                break;
            length += rune.Utf16SequenceLength;
        }
        return length >= text.Length ? text : text[..length];
    }

    private static string HashOf(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];

    private readonly record struct Lookups(IRegistryLookup Registry, IDockerHubRegistry? DockerHub);

    private enum LookupEnd
    {
        Done,
        Stale,
        NotAllowed,
        Failed,
        Invalid,
        Unexpected
    }

    private readonly record struct LookupOutcome<T>(LookupEnd End, T? Value = default, RegistryLookupException? Failure = null);
}
