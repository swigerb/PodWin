using PodWin.Core.Catalog;
using PodWin.Core.Policy;
using PodWin.Core.Tests.Catalog;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

internal sealed class FakePolicyRegistry(Func<string, IReadOnlyList<PolicyRegistryValue>?> read) : IWslPolicyRegistry
{
    public IReadOnlyList<PolicyRegistryValue>? ReadKey(string subKey) => read(subKey);

    /// <summary>A policy key that allows exactly the servers that are named, so every other registry is blocked.</summary>
    public static FakePolicyRegistry Allowing(params string[] servers) => new(subKey =>
        subKey == WslPolicyReader.RegistryAllowlistKeyName
            ? [.. servers.Select((server, index) => new PolicyRegistryValue($"AllowedRegistry{index + 1}", PolicyValueKind.Text, Text: server))]
            : null);
}

/// <summary>The dialog's view models as the app builds them: the pull model that owns the reference, the lists, the picker.</summary>
internal sealed class PickerFixture
{
    public FakeShortListsStore Store { get; } = new();
    public IUiStrings Strings { get; }
    public OutcomeBannerViewModel Outcome { get; }
    public ImageShortListsKeeper Keeper { get; }
    public ImagePullViewModel Pull { get; }
    public ImagePickerViewModel Picker { get; private set; } = null!;
    public int CatalogReads { get; private set; }
    public int PolicyReads { get; private set; }

    private PickerFixture(bool hasRunningOwner, IUiStrings strings)
    {
        Strings = strings;
        Outcome = new OutcomeBannerViewModel(strings);
        Keeper = new ImageShortListsKeeper(Store, new ManualClock());
        Pull = new ImagePullViewModel(strings, Outcome, Keeper) { HasRunningOwner = hasRunningOwner };
    }

    public static async Task<PickerFixture> OpenAsync(
        RuntimeArchitecture host = RuntimeArchitecture.X64,
        IWslPolicyRegistry? policyRegistry = null,
        ImageShortListsLoadResult? lists = null,
        bool catalogReadable = true,
        bool hasRunningOwner = true,
        Func<WslPolicySnapshot>? policy = null,
        ImageRegistries? registries = null,
        TimeProvider? time = null,
        IUiStrings? strings = null,
        ImagePickerTrial? trial = null,
        CatalogLoadResult? catalog = null)
    {
        var fixture = new PickerFixture(hasRunningOwner, strings ?? LocalizationTests.English);
        if (lists is not null)
            fixture.Store.LoadResult = lists;
        fixture.Picker = new ImagePickerViewModel(
            fixture.Strings,
            fixture.Pull,
            fixture.Keeper,
            _ =>
            {
                fixture.CatalogReads++;
                return Task.FromResult(catalogReadable
                    ? catalog ?? ShippedSafeStartersCatalogTests.Shipped()
                    : SafeStartersCatalogLoader.Load("{}"u8.ToArray()));
            },
            () =>
            {
                fixture.PolicyReads++;
                return policy is not null ? policy() : new WslPolicyReader(policyRegistry ?? new FakePolicyRegistry(_ => null)).Read();
            },
            host,
            static action => action(),
            registries,
            time,
            trial);
        await fixture.Picker.LoadAsync(CancellationToken.None);
        return fixture;
    }

    public ImagePickerRow Row(string starterId) => Picker.Rows.Single(row => row.Key == "starter:" + starterId);

    public ImagePickerPill Pill(string id) => Picker.Pills.Single(pill => pill.Id == id);

    public string[] PillIds => [.. Picker.Pills.Select(pill => pill.Id)];

    private sealed class ManualClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);
    }
}

public sealed class ImagePickerViewModelTests
{
    private const string nginx = "docker.io/library/nginx:alpine";
    private const string aspnet = "mcr.microsoft.com/dotnet/aspnet:10.0";
    private const string mssql = "mcr.microsoft.com/mssql/server:2022-latest";
    private const string prometheus = "quay.io/prometheus/prometheus:latest";

    [Fact]
    public async Task OpeningReadsTheThreeLocalSourcesOnceAndChangesNothing()
    {
        var fixture = await PickerFixture.OpenAsync();

        Assert.Equal((1, 1, 1), (fixture.CatalogReads, fixture.PolicyReads, fixture.Store.Loads));
        Assert.Empty(fixture.Store.Saved);
        Assert.Equal(ImagePickerSource.SafeStarters, fixture.Picker.Source);
        Assert.Equal("", fixture.Pull.Reference);
        Assert.False(fixture.Picker.CanReview);
        Assert.Equal("Choose an image to continue.", fixture.Picker.ReviewReason);
        Assert.Equal(31, fixture.Picker.Rows.Count);
        Assert.Equal(["Safe starters", "Type a reference"], fixture.Picker.SourceOptions.Select(option => option.Name));
    }

    [Fact]
    public async Task PillsAreAllThenTheCategoriesAndPinnedAndRecentComeOnlyWithEntries()
    {
        var fixture = await PickerFixture.OpenAsync();

        Assert.Equal(
            ["all", "category:microsoft-dotnet", "category:web-proxies", "category:databases-caches", "category:languages-tools", "category:sandboxes-os"],
            fixture.PillIds);
        Assert.Equal(["All", "Microsoft & .NET", "Web & proxies", "Databases & caches", "Languages & tools", "Base OS & agent sandboxes"],
            fixture.Picker.Pills.Select(pill => pill.Label));
        Assert.Equal(["all"], fixture.Picker.Pills.Where(pill => pill.IsSelected).Select(pill => pill.Id));

        var withLists = await PickerFixture.OpenAsync(lists: new(ImageShortLists.Empty
            .Pin(nginx).AddRecent("alpine:latest", new(2026, 12, 22, 1, 0, 0, TimeSpan.Zero))));

        Assert.Equal(["all", "pinned", "recent"], withLists.PillIds.Take(3));
    }

    [Fact]
    public async Task EachPillKnowsItsPlaceInTheGroupAndThePlacesFollowThePillsThatComeAndGo()
    {
        var fixture = await PickerFixture.OpenAsync();

        Assert.Equal([(1, 6), (2, 6), (3, 6), (4, 6), (5, 6), (6, 6)],
            fixture.Picker.Pills.Select(pill => (pill.PositionInSet, pill.SizeOfSet)));

        await fixture.Picker.TogglePinAsync(fixture.Row("nginx-alpine"));

        Assert.Equal(["all", "pinned"], fixture.PillIds.Take(2));
        Assert.Equal(Enumerable.Range(1, 7), fixture.Picker.Pills.Select(pill => pill.PositionInSet));
        Assert.All(fixture.Picker.Pills, pill => Assert.Equal(7, pill.SizeOfSet));
        Assert.Equal("ImagePickerPill_category_microsoft-dotnet", fixture.Pill("category:microsoft-dotnet").AutomationId);
    }

    [Fact]
    public async Task TheCountOfWhatIsShownIsAnnouncedOnlyAfterThePersonChangesThePillOrTheFilterAndOnlyWhenItChanges()
    {
        var fixture = await PickerFixture.OpenAsync();
        var announced = new List<string>();
        fixture.Picker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImagePickerViewModel.ResultAnnouncement))
                announced.Add(fixture.Picker.ResultAnnouncement);
        };
        Assert.Equal("", fixture.Picker.ResultAnnouncement);

        fixture.Picker.Filter = "post";
        fixture.Picker.Filter = "postg";
        fixture.Picker.Filter = "zzz";
        fixture.Picker.Filter = "zzzz";
        fixture.Picker.Filter = "";
        fixture.Picker.SelectPill(fixture.Pill("category:databases-caches"));
        await fixture.Picker.TogglePinAsync(fixture.Row("redis-7"));

        Assert.Equal(["Images shown: 1", "No images match your filter. Change or clear the filter.", "Images shown: 31", "Images shown: 8"], announced);
    }

    [Fact]
    public async Task ChoosingAPillShowsItsRowsAndTheFilterNarrowsThemWithoutAnyOtherEffect()
    {
        var fixture = await PickerFixture.OpenAsync();

        fixture.Picker.SelectPill(fixture.Pill("category:databases-caches"));
        Assert.Equal(["postgres-17", "redis-7", "valkey-8", "mariadb-11", "mysql-8-4", "mongo-8", "rabbitmq-4", "memcached-alpine"],
            fixture.Picker.Rows.Select(row => row.IdSuffix));
        Assert.Equal(["category:databases-caches"], fixture.Picker.Pills.Where(pill => pill.IsSelected).Select(pill => pill.Id));

        fixture.Picker.Filter = "  POST  17 ";
        Assert.Equal(["postgres-17"], fixture.Picker.Rows.Select(row => row.IdSuffix));

        fixture.Picker.Filter = "no such image";
        Assert.Empty(fixture.Picker.Rows);
        Assert.Equal("No images match your filter. Change or clear the filter.", fixture.Picker.EmptyMessage);

        fixture.Picker.Filter = "";
        fixture.Picker.SelectPill(fixture.Pill("all"));
        Assert.Equal(31, fixture.Picker.Rows.Count);
        Assert.Equal("", fixture.Picker.EmptyMessage);
        Assert.Equal("", fixture.Pull.Reference);
        Assert.Empty(fixture.Store.Saved);
    }

    [Fact]
    public async Task TheFilterFindsTheBadgeTheSummaryAndTheReference()
    {
        var fixture = await PickerFixture.OpenAsync();

        fixture.Picker.Filter = "docker-sponsored";
        Assert.Equal(["valkey-8"], fixture.Picker.Rows.Select(row => row.IdSuffix));

        fixture.Picker.Filter = "quay.io";
        Assert.Equal(["prometheus", "keycloak", "fedora-latest"], fixture.Picker.Rows.Select(row => row.IdSuffix));
    }

    [Fact]
    public async Task EachRowSaysItsBadgeInWordsItsArchitecturesAndWhatLaunchingItDoes()
    {
        var fixture = await PickerFixture.OpenAsync();

        var sdk = fixture.Row("dotnet-sdk-10");
        Assert.Equal(("Microsoft", "Architectures: x64 and ARM64", "mcr.microsoft.com/dotnet/sdk:10.0"),
            (sdk.BadgeText, sdk.ArchitecturesText, sdk.Reference));
        Assert.Contains("no terminal", sdk.Note, StringComparison.Ordinal);
        Assert.Contains("files or code", fixture.Row("dotnet-aspnet-10").Note, StringComparison.Ordinal);
        Assert.Equal("", fixture.Row("nginx-alpine").Note);
        Assert.Equal("Docker Official Image", fixture.Row("nginx-alpine").BadgeText);
        Assert.Equal("Docker-Sponsored Open Source", fixture.Row("valkey-8").BadgeText);
        Assert.Equal("Published by Prometheus", fixture.Row("prometheus").BadgeText);
        Assert.Equal("Architectures: x64 only", fixture.Row("mssql-server-2022").ArchitecturesText);
    }

    [Fact]
    public async Task TheAccessibleNameReadsNamePublisherArchitecturesAndReferenceInThatOrderThenTheState()
    {
        var fixture = await PickerFixture.OpenAsync();
        var row = fixture.Row("nginx-alpine");

        Assert.Equal($"NGINX (Alpine), Docker Official Image, Architectures: x64 and ARM64, {nginx}", row.AccessibleName);

        await fixture.Picker.TogglePinAsync(row);
        fixture.Picker.Choose(row);

        Assert.Equal($"NGINX (Alpine), Docker Official Image, Architectures: x64 and ARM64, {nginx}, pinned, chosen", row.AccessibleName);
    }

    [Fact]
    public async Task ChoosingARowOnlyFillsInTheReferenceAndTheLineAboveTheButtonsShowsIt()
    {
        var fixture = await PickerFixture.OpenAsync();
        var announced = new List<string>();
        fixture.Picker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImagePickerViewModel.ReviewAnnouncement))
                announced.Add(fixture.Picker.ReviewAnnouncement);
        };

        fixture.Picker.Choose(fixture.Row("nginx-alpine"));

        Assert.Equal(nginx, fixture.Pull.Reference);
        Assert.True(fixture.Row("nginx-alpine").IsChosen);
        Assert.False(fixture.Row("redis-7").IsChosen);
        Assert.Equal(nginx, fixture.Picker.ReviewReference);
        Assert.Equal("", fixture.Picker.ReviewReason);
        Assert.True(fixture.Picker.CanReview);
        Assert.Equal(("Image to pull: ", ""), (fixture.Picker.ReviewReferencePrefix, fixture.Picker.ReviewReferenceSuffix));
        Assert.Equal(["Image to pull: " + nginx], announced);
        // The review of the exact reference is still ahead: nothing was pulled or saved.
        Assert.False(fixture.Pull.IsPulling);
        Assert.Empty(fixture.Store.Saved);
        Assert.Equal(ImagePullDraftIssue.None, fixture.Pull.CheckDraft());
    }

    [Fact]
    public async Task TheLineAboveTheButtonsNamesTheReasonWhileReviewIsOff()
    {
        var fixture = await PickerFixture.OpenAsync();

        fixture.Picker.SourceIndex = 1;
        Assert.Equal("Enter an image reference to continue.", fixture.Picker.ReviewReason);

        fixture.Pull.Reference = "Not A Reference";
        Assert.Equal(fixture.Pull.DraftIssueMessage(ImagePullDraftIssue.InvalidReference), fixture.Picker.ReviewReason);
        Assert.False(fixture.Picker.CanReview);

        fixture.Pull.Reference = "alpine:latest";
        Assert.True(fixture.Picker.CanReview);
        Assert.Equal("", fixture.Picker.ReviewReason);
        Assert.Equal("alpine:latest", fixture.Picker.ReviewReference);

        fixture.Pull.HasRunningOwner = false;
        Assert.False(fixture.Picker.CanReview);
    }

    [Fact]
    public async Task ATypedReferenceKeepsWorkingLikeBeforeAndAChosenRowShowsInTheOtherChoice()
    {
        var fixture = await PickerFixture.OpenAsync();
        fixture.Picker.Choose(fixture.Row("redis-7"));
        fixture.Picker.SourceIndex = 1;

        Assert.True(fixture.Picker.IsDirectVisible);
        Assert.False(fixture.Picker.IsStartersVisible);
        Assert.Equal("docker.io/library/redis:7-alpine", fixture.Pull.Reference);

        fixture.Pull.Reference = "docker.io/library/nginx:alpine";
        fixture.Picker.SourceIndex = 0;

        Assert.True(fixture.Row("nginx-alpine").IsChosen);
        Assert.False(fixture.Row("redis-7").IsChosen);
        Assert.Equal(nginx, fixture.Picker.ReviewReference);
    }

    [Fact]
    public async Task AnImageWithoutThisPcsArchitectureShowsTheShortNoticeTheReviewKeepsTheSentenceAndReviewStaysOn()
    {
        var fixture = await PickerFixture.OpenAsync(RuntimeArchitecture.Arm64);

        fixture.Picker.Choose(fixture.Row("mssql-server-2022"));

        Assert.True(fixture.Picker.CanReview);
        const string shortNotice = "x64 only. This PC uses ARM64, so it may not run.";
        Assert.Equal(shortNotice, fixture.Picker.ReviewNotice);
        Assert.True(fixture.Picker.HasReviewNotice);
        Assert.Equal($"Image to pull: {mssql} {shortNotice}", fixture.Picker.ReviewAnnouncement);
        // The sentence in full goes to the review, which people read before anything happens.
        Assert.Equal(
            new ChosenImageFacts(mssql, "This image supports x64 only. This PC uses ARM64, so the image may not run."),
            fixture.Pull.ChosenFacts);

        fixture.Picker.Choose(fixture.Row("alpine-latest"));
        Assert.Equal("", fixture.Picker.ReviewNotice);
        Assert.False(fixture.Picker.HasReviewNotice);
        Assert.Null(fixture.Pull.ChosenFacts!.ArchitectureNotice);
    }

    [Theory]
    [InlineData(RuntimeArchitecture.X64)]
    [InlineData(RuntimeArchitecture.Unknown)]
    public async Task NoNoticeWhenThePcHasTheArchitectureOrItIsNotKnown(RuntimeArchitecture host)
    {
        var fixture = await PickerFixture.OpenAsync(host);

        fixture.Picker.Choose(fixture.Row("mssql-server-2022"));

        Assert.Equal("", fixture.Picker.ReviewNotice);
        Assert.Null(fixture.Pull.ChosenFacts!.ArchitectureNotice);
    }

    [Fact]
    public async Task ATypedReferenceThatIsAStartersExactReferenceGetsTheStartersNoticeAndNoOtherReferenceDoes()
    {
        var fixture = await PickerFixture.OpenAsync(RuntimeArchitecture.Arm64);
        fixture.Picker.SourceIndex = 1;

        fixture.Pull.Reference = mssql;
        Assert.True(fixture.Picker.HasReviewNotice);

        fixture.Pull.Reference = "mcr.microsoft.com/mssql/server:2019-latest";
        Assert.False(fixture.Picker.HasReviewNotice);
        Assert.Null(fixture.Pull.ChosenFacts!.ArchitectureNotice);
    }

    [Fact]
    public async Task TheReviewRepeatsTheNoticeOnlyForTheReferenceItWasMadeFor()
    {
        var fixture = await PickerFixture.OpenAsync(RuntimeArchitecture.Arm64);
        fixture.Picker.Choose(fixture.Row("mssql-server-2022"));
        var target = new RuntimeSession(70, "PodWin");
        const string sentence = "This image supports x64 only. This PC uses ARM64, so the image may not run.";

        var message = fixture.Pull.ConfirmationMessage(new ImagePullRequest(mssql), target);

        Assert.StartsWith($"Download {mssql} into PodWin?", message, StringComparison.Ordinal);
        Assert.EndsWith("\n\n" + sentence, message, StringComparison.Ordinal);
        Assert.DoesNotContain(sentence, fixture.Pull.ConfirmationMessage(new ImagePullRequest("alpine:latest"), target), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegistryThatPolicyBlocksShowsItsRowsBlockedAndTheyCannotBeChosen()
    {
        var fixture = await PickerFixture.OpenAsync(policyRegistry: FakePolicyRegistry.Allowing("mcr.microsoft.com", "docker.io"));

        var blocked = fixture.Row("prometheus");
        var allowed = fixture.Row("nginx-alpine");
        Assert.False(fixture.Picker.Choose(blocked));

        Assert.True(blocked.IsBlocked);
        Assert.False(blocked.CanChoose);
        Assert.Equal("Your organization blocks images from quay.io. Choose another image.", fixture.Picker.BlockedReason(blocked));
        Assert.Equal("Blocked by your organization", blocked.BlockedText);
        Assert.EndsWith("Blocked by your organization", blocked.AccessibleName, StringComparison.Ordinal);
        Assert.Equal("", fixture.Pull.Reference);
        Assert.False(allowed.IsBlocked);
        Assert.True(allowed.CanChoose);
        Assert.True(fixture.Picker.Choose(allowed));
        Assert.Equal(prometheus, blocked.Reference);
    }

    [Fact]
    public async Task ATypedReferenceOnABlockedRegistryCannotBeReviewedAndTheLineSaysWhy()
    {
        var fixture = await PickerFixture.OpenAsync(policyRegistry: FakePolicyRegistry.Allowing("mcr.microsoft.com"));
        fixture.Picker.SourceIndex = 1;

        fixture.Pull.Reference = "alpine:latest";

        Assert.False(fixture.Picker.CanReview);
        Assert.Equal("Your organization blocks images from docker.io. Choose another image.", fixture.Picker.ReviewReason);
        Assert.Equal("", fixture.Picker.ReviewReference);
        Assert.Null(fixture.Pull.ChosenFacts);

        fixture.Pull.Reference = aspnet;
        Assert.True(fixture.Picker.CanReview);
    }

    [Fact]
    public async Task ReviewAcceptsTheDialogOnlyForAShownValidUnblockedReferenceAndOnlyWhileNothingPulls()
    {
        var fixture = await PickerFixture.OpenAsync(policyRegistry: FakePolicyRegistry.Allowing("mcr.microsoft.com"));
        fixture.Picker.SourceIndex = 1;

        // Nothing is chosen yet.
        Assert.False(fixture.Picker.CanAccept(ImagePullDraftIssue.None));

        fixture.Pull.Reference = aspnet;
        Assert.True(fixture.Picker.CanAccept(fixture.Pull.CheckDraft()));
        // A draft that the shell refuses is refused here too, even when the dialog still shows Review as on.
        Assert.False(fixture.Picker.CanAccept(ImagePullDraftIssue.InvalidReference));

        fixture.Pull.Reference = "NOT A REFERENCE";
        Assert.False(fixture.Picker.CanAccept(fixture.Pull.CheckDraft()));
        Assert.False(fixture.Picker.CanAccept(ImagePullDraftIssue.None));

        fixture.Pull.Reference = "alpine:latest";
        Assert.False(fixture.Picker.CanAccept(fixture.Pull.CheckDraft()));
        Assert.False(fixture.Picker.CanAccept(ImagePullDraftIssue.None));

        fixture.Pull.Reference = aspnet;
        fixture.Pull.HasRunningOwner = false;
        Assert.False(fixture.Picker.CanAccept(ImagePullDraftIssue.None));
    }

    [Fact]
    public async Task AllowlistAnswersThatAreNotAFirmBlockDisableNothing()
    {
        var unreadable = await PickerFixture.OpenAsync(policyRegistry: new FakePolicyRegistry(_ => throw new UnauthorizedAccessException()));
        var expandable = await PickerFixture.OpenAsync(policyRegistry: new FakePolicyRegistry(subKey =>
            subKey == WslPolicyReader.RegistryAllowlistKeyName
                ? [new PolicyRegistryValue("AllowedRegistry1", PolicyValueKind.ExpandableText, Text: "%REGISTRY%")]
                : null));
        var failing = await PickerFixture.OpenAsync(policy: () => throw new InvalidOperationException());

        foreach (var fixture in new[] { unreadable, expandable, failing })
        {
            Assert.All(fixture.Picker.Rows, row => Assert.False(row.IsBlocked));
            fixture.Picker.SourceIndex = 1;
            fixture.Pull.Reference = prometheus;
            Assert.True(fixture.Picker.CanReview);
        }
    }

    [Fact]
    public async Task PinningKeepsTheRowInPlaceAddsThePillAndSavesAndUnpinningTheLastOneDropsThePill()
    {
        var fixture = await PickerFixture.OpenAsync();
        var row = fixture.Row("nginx-alpine");
        var rowsBefore = fixture.Picker.Rows;

        await fixture.Picker.TogglePinAsync(row);
        await fixture.Keeper.WhenSavedAsync();

        Assert.True(row.IsPinned);
        Assert.Same(rowsBefore, fixture.Picker.Rows);
        Assert.Equal("Unpin NGINX (Alpine)", row.PinName);
        Assert.Equal(["all", "pinned"], fixture.PillIds.Take(2));
        Assert.Equal<string>([nginx], Assert.Single(fixture.Store.Saved).Pinned);

        fixture.Picker.SelectPill(fixture.Pill("pinned"));
        Assert.Equal(["nginx-alpine"], fixture.Picker.Rows.Select(shown => shown.IdSuffix));

        await fixture.Picker.TogglePinAsync(fixture.Picker.Rows[0]);

        Assert.DoesNotContain("pinned", fixture.PillIds);
        Assert.Equal(["all"], fixture.Picker.Pills.Where(pill => pill.IsSelected).Select(pill => pill.Id));
        Assert.Equal(31, fixture.Picker.Rows.Count);
        Assert.False(row.IsPinned);
        Assert.Equal("Pin NGINX (Alpine)", row.PinName);
    }

    [Fact]
    public async Task RecentAndPinnedReferencesThatTheCatalogDoesNotListAreShownAsThemselves()
    {
        var pulled = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var fixture = await PickerFixture.OpenAsync(lists: new(ImageShortLists.Empty
            .Pin("example.invalid/team/app:1").Pin(nginx)
            .AddRecent("example.invalid/team/app:2", pulled)
            .AddRecent(aspnet, pulled.AddHours(1))));

        fixture.Picker.SelectPill(fixture.Pill("pinned"));
        var pinned = fixture.Picker.Rows;
        Assert.Equal(["example.invalid/team/app:1", nginx], pinned.Select(row => row.Reference));
        Assert.Equal(ImagePickerRowKind.Reference, pinned[0].Kind);
        Assert.Equal("Pinned image", pinned[0].Note);
        Assert.Equal(ImagePickerRowKind.Starter, pinned[1].Kind);

        fixture.Picker.SelectPill(fixture.Pill("recent"));
        var recent = fixture.Picker.Rows;
        Assert.Equal([aspnet, "example.invalid/team/app:2"], recent.Select(row => row.Reference));
        Assert.StartsWith("Pulled ", recent[1].Note, StringComparison.Ordinal);
        Assert.Contains("example.invalid/team/app:2", recent[1].AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecentReferenceOnABlockedRegistryCannotBeChosenEither()
    {
        var fixture = await PickerFixture.OpenAsync(
            policyRegistry: FakePolicyRegistry.Allowing("docker.io"),
            lists: new(ImageShortLists.Empty.AddRecent("example.invalid/team/app:2", new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero))));
        fixture.Picker.SelectPill(fixture.Pill("recent"));

        fixture.Picker.Choose(fixture.Picker.Rows.Single());

        Assert.True(fixture.Picker.Rows.Single().IsBlocked);
        Assert.Equal("", fixture.Pull.Reference);
    }

    [Fact]
    public async Task APinWaitsForNothingAndIsOffWhileTheFileCannotBeUsedOrTheLimitIsReached()
    {
        var damaged = await PickerFixture.OpenAsync(lists: new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false));
        var row = damaged.Row("nginx-alpine");

        Assert.False(row.CanPin);
        Assert.Equal("PodWin saves nothing until you start a new list.", row.PinHint);
        await damaged.Picker.TogglePinAsync(row);
        Assert.False(row.IsPinned);
        Assert.Empty(damaged.Store.Saved);

        var references = Enumerable.Range(1, ImageShortLists.MaximumPinned).Select(number => $"example.invalid/team/app:{number}");
        var full = await PickerFixture.OpenAsync(lists: new(references.Aggregate(ImageShortLists.Empty, (current, reference) => current.Pin(reference))));
        Assert.False(full.Row("nginx-alpine").CanPin);
        Assert.Equal("You can pin 50 images. Unpin one to pin another.", full.Row("nginx-alpine").PinHint);
    }

    [Theory]
    [InlineData(ImageShortListsLoadNotice.Damaged, "PodWin can't read your recent and pinned images, because the file is damaged.")]
    [InlineData(ImageShortListsLoadNotice.NewerVersion, "A newer version of PodWin saved your recent and pinned images.")]
    [InlineData(ImageShortListsLoadNotice.Unreadable, "PodWin couldn't read your recent and pinned images.")]
    public async Task AFileThatCannotBeUsedShowsOneNoticeWithStartANewListUntilThePersonStartsOne(ImageShortListsLoadNotice loaded, string start)
    {
        var fixture = await PickerFixture.OpenAsync(lists: new(ImageShortLists.Empty, loaded, CanSave: false));

        Assert.StartsWith(start, fixture.Picker.ListsNotice, StringComparison.Ordinal);
        Assert.True(fixture.Picker.CanStartNewList);
        Assert.True(fixture.Picker.HasListsNotice);
        Assert.Empty(fixture.Store.Saved);

        Assert.True(await fixture.Picker.StartNewListAsync());

        Assert.Equal("", fixture.Picker.ListsNotice);
        Assert.False(fixture.Picker.CanStartNewList);
        Assert.Equal(1, fixture.Store.NewLists);
        Assert.True(fixture.Row("nginx-alpine").CanPin);
    }

    [Fact]
    public async Task AFailedStartOfANewListSaysSoKeepsTheButtonAndTheDialogDoesNotSayThatItStarted()
    {
        var fixture = await PickerFixture.OpenAsync(lists: new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false));
        fixture.Store.NewListFailure = new IOException();

        Assert.False(await fixture.Picker.StartNewListAsync());

        Assert.Equal("PodWin couldn't start a new list. Try again.", fixture.Picker.ListsNotice);
        Assert.True(fixture.Picker.CanStartNewList);
        Assert.False(fixture.Row("nginx-alpine").CanPin);

        // Trying again, with a file that can be replaced now, works.
        fixture.Store.NewListFailure = null;
        Assert.True(await fixture.Picker.StartNewListAsync());
        Assert.Equal("", fixture.Picker.ListsNotice);
    }

    [Fact]
    public async Task AFailedSaveSaysSoWithoutAButtonAndFilesThatWorkShowNoNotice()
    {
        var fixture = await PickerFixture.OpenAsync();
        Assert.Equal("", fixture.Picker.ListsNotice);
        fixture.Store.OnSave = _ => throw new IOException();

        await fixture.Picker.TogglePinAsync(fixture.Row("nginx-alpine"));
        await fixture.Keeper.WhenSavedAsync();

        Assert.Equal("PodWin couldn't save your recent and pinned images or the registries that you allowed. They stay until you close PodWin.", fixture.Picker.ListsNotice);
        Assert.False(fixture.Picker.CanStartNewList);
        Assert.True(fixture.Row("nginx-alpine").IsPinned);
    }

    [Fact]
    public async Task ACatalogThatCannotBeReadShowsOnePlainMessageAndDirectReferenceStillWorks()
    {
        var fixture = await PickerFixture.OpenAsync(catalogReadable: false);

        Assert.Empty(fixture.Picker.Rows);
        Assert.Equal(["all"], fixture.PillIds);
        Assert.Equal("PodWin can't read its list of starter images. You can still enter an image reference: choose Type a reference in From.", fixture.Picker.CatalogMessage);
        Assert.Equal("", fixture.Picker.EmptyMessage);

        fixture.Picker.SourceIndex = 1;
        fixture.Pull.Reference = "alpine:latest";

        Assert.True(fixture.Picker.CanReview);
    }

    [Fact]
    public async Task AChoiceIsNotDisturbedByPinningFilteringOrChangingThePill()
    {
        var fixture = await PickerFixture.OpenAsync();
        fixture.Picker.Choose(fixture.Row("nginx-alpine"));

        await fixture.Picker.TogglePinAsync(fixture.Row("redis-7"));
        fixture.Picker.Filter = "redis";
        fixture.Picker.SelectPill(fixture.Pill("pinned"));
        fixture.Picker.Filter = "";
        fixture.Picker.SelectPill(fixture.Pill("all"));

        Assert.Equal(nginx, fixture.Pull.Reference);
        Assert.True(fixture.Picker.CanReview);
        Assert.True(fixture.Row("nginx-alpine").IsChosen);
    }

    [Fact]
    public async Task APullAndRunIsOfferedOnlyForAChosenStarterThatKeepsRunningAndOnlyWhenTheWindowCanRunIt()
    {
        var fixture = await PickerFixture.OpenAsync();
        fixture.Picker.Choose(fixture.Row("nginx-alpine"));

        // The window has not said that it can run an image, so a service starter is offered Review pull… like any other image.
        Assert.Null(fixture.Picker.ServiceStarter);
        Assert.False(fixture.Picker.CanPullAndRun);

        fixture.Picker.OffersRun = true;
        Assert.Equal("nginx-alpine", fixture.Picker.ServiceStarter!.Id);
        Assert.True(fixture.Picker.CanPullAndRun);

        // A starter that exits at once, and one that has nothing to run until the person brings files, have only the pull.
        fixture.Picker.Choose(fixture.Row("alpine-latest"));
        Assert.False(fixture.Picker.CanPullAndRun);
        fixture.Picker.Choose(fixture.Row("dotnet-runtime-10"));
        Assert.False(fixture.Picker.CanPullAndRun);
        Assert.True(fixture.Picker.CanReview);

        fixture.Picker.Choose(fixture.Row("redis-7"));
        Assert.Equal("redis-7", fixture.Picker.ServiceStarter!.Id);
        fixture.Picker.OffersRun = false;
        Assert.Null(fixture.Picker.ServiceStarter);
    }

    [Fact]
    public async Task EveryStarterThatKeepsRunningHasAPullAndRunAndNoOtherStarterHas()
    {
        var fixture = await PickerFixture.OpenAsync();
        fixture.Picker.OffersRun = true;

        foreach (var row in fixture.Picker.Rows)
        {
            fixture.Picker.Choose(row);
            var starter = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.PullReference == row.Reference);
            Assert.Equal(starter.LaunchKind == StarterLaunchKind.Service, fixture.Picker.CanPullAndRun);
        }
    }

    [Fact]
    public async Task ATypedReferenceOrAReferenceFromAnotherSourceHasNoPullAndRunEvenWhenItIsAStartersReference()
    {
        var fixture = await PickerFixture.OpenAsync();
        fixture.Picker.OffersRun = true;
        fixture.Picker.Choose(fixture.Row("nginx-alpine"));
        Assert.True(fixture.Picker.CanPullAndRun);

        // The same reference, typed in the box of a direct reference: PodWin can't know where it came from.
        fixture.Picker.SourceIndex = fixture.Picker.SourceOptions.Count - 1;
        Assert.Equal(nginx, fixture.Pull.Reference);
        Assert.True(fixture.Picker.CanReview);
        Assert.False(fixture.Picker.CanPullAndRun);

        // Back at the starters, the row that the reference belongs to is chosen again.
        fixture.Picker.SourceIndex = 0;
        Assert.True(fixture.Picker.CanPullAndRun);
        fixture.Picker.SourceIndex = fixture.Picker.SourceOptions.Count - 1;
        fixture.Pull.Reference = "docker.io/library/nginx:1.27";
        Assert.False(fixture.Picker.CanPullAndRun);
    }

    [Fact]
    public async Task AStarterWithoutABuildForThisPcOrWithoutARunningEnvironmentHasNoPullAndRun()
    {
        var arm = await PickerFixture.OpenAsync(RuntimeArchitecture.Arm64);
        arm.Picker.OffersRun = true;
        arm.Picker.Choose(arm.Row("mssql-server-2022"));
        Assert.True(arm.Picker.CanReview);
        Assert.False(arm.Picker.CanPullAndRun);
        arm.Picker.Choose(arm.Row("nginx-alpine"));
        Assert.True(arm.Picker.CanPullAndRun);

        var idle = await PickerFixture.OpenAsync(hasRunningOwner: false);
        idle.Picker.OffersRun = true;
        idle.Picker.Choose(idle.Row("nginx-alpine"));
        Assert.False(idle.Picker.CanReview);
        Assert.False(idle.Picker.CanPullAndRun);
        idle.Pull.HasRunningOwner = true;
        Assert.True(idle.Picker.CanPullAndRun);
    }

    [Fact]
    public async Task ABlockedStarterCannotBeChosenAndSoHasNoPullAndRun()
    {
        var fixture = await PickerFixture.OpenAsync(policyRegistry: FakePolicyRegistry.Allowing("mcr.microsoft.com", "docker.io"));
        fixture.Picker.OffersRun = true;

        Assert.False(fixture.Picker.Choose(fixture.Row("prometheus")));

        Assert.False(fixture.Picker.CanPullAndRun);
    }

    [Fact]
    public async Task ThePullAndRunButtonsAreNamedInWordsThatSayWhatEachDoes()
    {
        var fixture = await PickerFixture.OpenAsync();

        Assert.Equal("Pull & run…", fixture.Picker.PullAndRunText);
        Assert.Equal("Pull only…", fixture.Picker.PullOnlyText);
        Assert.Equal(
            "Reviews the pull first. After the image is pulled, PodWin asks you again before it starts a container.",
            fixture.Picker.PullAndRunHelp);
        Assert.Equal("Reviews the pull. No container is started.", fixture.Picker.PullOnlyHelp);
    }

    [Fact]
    public async Task DisposingStopsTheViewModelFromFollowingTheListsAndThePullModel()
    {
        var fixture = await PickerFixture.OpenAsync();
        var row = fixture.Row("nginx-alpine");

        fixture.Picker.Dispose();
        fixture.Pull.Reference = nginx;
        await fixture.Keeper.PinAsync(nginx, CancellationToken.None);

        Assert.False(row.IsChosen);
        Assert.False(row.IsPinned);
        Assert.Equal("", fixture.Picker.ReviewReference);
    }
}
