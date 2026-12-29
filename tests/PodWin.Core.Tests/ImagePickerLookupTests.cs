using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;
using PodWin.Core.Tests.RegistryLookup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>One fake for any of the three registries. It records each call, and a test scripts only what it expects.</summary>
internal sealed class FakeRegistry(RegistryCapabilities capabilities) : IMcrRegistry, IQuayRegistry, IDockerHubRegistry
{
    public List<string> Calls { get; } = [];
    public Func<string, int, CancellationToken, Task<RegistryPage<RegistryRepositoryResult>>>? OnSearch { get; set; }
    public Func<string, string?, int, CancellationToken, Task<RegistryPage<RegistryTagResult>>>? OnTags { get; set; }
    public Func<string, string, CancellationToken, Task<RegistryTagResult>>? OnTag { get; set; }
    public Func<CancellationToken, Task<DockerHubPullAllowance>>? OnAllowance { get; set; }

    public RegistryCapabilities Capabilities { get; } = capabilities;

    public Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken)
    {
        Calls.Add($"search:{query}:{page}");
        return (OnSearch ?? throw new InvalidOperationException("The search was not scripted."))(query, page, cancellationToken);
    }

    public Task<RegistryPage<RegistryTagResult>> ListTagsAsync(string repository, string? filter, int page, CancellationToken cancellationToken)
    {
        Calls.Add($"tags:{repository}:{filter}:{page}");
        return (OnTags ?? throw new InvalidOperationException("The tag list was not scripted."))(repository, filter, page, cancellationToken);
    }

    public Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken)
    {
        Calls.Add($"tag:{repository}:{tag}");
        return (OnTag ?? throw new InvalidOperationException("The tag lookup was not scripted."))(repository, tag, cancellationToken);
    }

    public Func<string, string, CancellationToken, Task<ImmutableArray<RegistryPlatform>>>? OnPlatforms { get; set; }

    public Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(string repository, string digest, CancellationToken cancellationToken)
    {
        Calls.Add($"platforms:{repository}:{digest}");
        return (OnPlatforms ?? throw new InvalidOperationException("The digest was not scripted."))(repository, digest, cancellationToken);
    }

    public Task<DockerHubPullAllowance> GetPullAllowanceAsync(CancellationToken cancellationToken)
    {
        Calls.Add("allowance");
        return (OnAllowance ?? throw new InvalidOperationException("The pull allowance was not scripted."))(cancellationToken);
    }
}

/// <summary>The dialog's view models with the three registries replaced by fakes that record what they are asked.</summary>
internal sealed class LiveFixture
{
    public static readonly string Digest = "sha256:" + new string('a', 64);

    public FakeRegistry Mcr { get; } = new(new(CanSearch: true, CanFilterTags: true));
    public FakeRegistry Hub { get; } = new(new(CanSearch: false, CanFilterTags: false));
    public FakeRegistry Quay { get; } = new(new(CanSearch: true, CanFilterTags: true));
    public PickerFixture Fixture { get; private set; } = null!;
    public ImagePickerViewModel Picker => Fixture.Picker;
    public ImagePullViewModel Pull => Fixture.Pull;

    public static async Task<LiveFixture> OpenAsync(
        RuntimeArchitecture host = RuntimeArchitecture.X64,
        IWslPolicyRegistry? policyRegistry = null,
        ImageShortListsLoadResult? lists = null,
        TimeProvider? time = null,
        Func<WslPolicySnapshot>? policy = null)
    {
        var live = new LiveFixture();
        live.Fixture = await PickerFixture.OpenAsync(
            host, policyRegistry, lists, policy: policy, registries: new(live.Mcr, live.Hub, live.Quay), time: time);
        return live;
    }

    public void Select(ImagePickerSource source) =>
        Picker.SourceIndex = Picker.SourceOptions.ToList().FindIndex(option => option.Source == source);

    /// <summary>Allows a registry as the notice of its first use does, so the choice is in the lists.</summary>
    public async Task AllowAsync(string host)
    {
        await Fixture.Keeper.AllowLookupAsync(host, CancellationToken.None);
        await Fixture.Keeper.WhenSavedAsync();
    }

    public static RegistryPage<RegistryRepositoryResult> Repositories(bool more, params string[] names) =>
        new([.. names.Select(name => new RegistryRepositoryResult(name, null))], more);

    public static RegistryPage<RegistryTagResult> Tags(bool more, params RegistryTagResult[] tags) => new([.. tags], more);

    public static RegistryTagResult NotReported(string name) => new(name, null, [], null, null);

    public static RegistryTagResult Tag(string name, string? digest, params string[] platforms) => new(
        name,
        digest,
        [.. platforms.Select(platform => platform.Split('/')).Select(parts => new RegistryPlatform(parts[0], parts[1], null, 1_000))],
        28_311_552,
        new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
}

// What the Pull image dialog does with the live registries, in the order that the app calls it: the person chooses a registry,
// types, presses Search or Look up, reads the first-use notice and answers it, opens a repository, filters or looks up a tag
// and chooses one. Every request starts from one of those actions, and only for a registry that the person allowed.
public sealed class ImagePickerLookupTests
{
    private const string mcrHost = LookupHosts.MicrosoftArtifactRegistry;
    private const string quayHost = LookupHosts.Quay;
    private const string hubHost = LookupHosts.DockerHub;

    private static string Digest => LiveFixture.Digest;

    // The digest is what the registry reported at the time of the lookup. The pull is by tag, and the line says both.
    private static string DigestNotice =>
        $"The registry reported {Digest} for this tag when you looked it up. A tag can move, and PodWin pulls the tag, not this digest.";

    [Fact]
    public async Task FromListsTheThreeRegistriesBetweenTheStartersAndTheTypedReferenceAndOnlyWhenThereAreRegistries()
    {
        var live = await LiveFixture.OpenAsync();
        var without = await PickerFixture.OpenAsync();

        Assert.Equal(
            ["Safe starters", "Microsoft Artifact Registry", "Docker Hub", "Quay.io", "Type a reference"],
            live.Picker.SourceOptions.Select(option => option.Name));
        Assert.Equal(["Safe starters", "Type a reference"], without.Picker.SourceOptions.Select(option => option.Name));
        Assert.False(live.Picker.IsLiveVisible);
    }

    [Fact]
    public async Task OpeningChoosingTypingFilteringAndPinningSendNoRequestAtAll()
    {
        using var lookups = new LookupFixture();
        var fixture = await PickerFixture.OpenAsync(
            registries: new(lookups.Lookups.Mcr, lookups.Lookups.DockerHub, lookups.Lookups.Quay), time: lookups.Clock);
        var picker = fixture.Picker;

        picker.Filter = "nginx";
        picker.SelectPill(picker.Pills.Last());
        picker.Filter = "";
        picker.SelectPill(picker.Pills[0]);
        await picker.TogglePinAsync(picker.Rows[0]);
        for (var index = 0; index < picker.SourceOptions.Count; index++)
        {
            picker.SourceIndex = index;
            if (picker.IsLiveVisible)
            {
                picker.LiveQuery = "nginx";
                picker.TagFilter = "alp";
                picker.ExactTag = "alpine";
            }
            else if (picker.IsDirectVisible)
                fixture.Pull.Reference = "alpine:latest";
        }

        Assert.Empty(lookups.Handler.Requests);
        Assert.All(fixture.Store.Saved, lists => Assert.Empty(lists.AllowedLookups));
    }

    [Theory]
    [InlineData(ImagePickerSource.MicrosoftArtifactRegistry, "Microsoft Artifact Registry", "Allow and search", "mcr.microsoft.com")]
    [InlineData(ImagePickerSource.Quay, "Quay.io", "Allow and search", "quay.io")]
    [InlineData(ImagePickerSource.DockerHub, "Docker Hub", "Allow and look up", "hub.docker.com")]
    public async Task TheFirstSearchOrLookUpShowsTheNoticeInsteadOfSendingAndNotNowSendsAndAllowsNothing(
        ImagePickerSource source, string name, string allow, string host)
    {
        using var lookups = new LookupFixture();
        var fixture = await PickerFixture.OpenAsync(
            registries: new(lookups.Lookups.Mcr, lookups.Lookups.DockerHub, lookups.Lookups.Quay), time: lookups.Clock);
        var picker = fixture.Picker;
        picker.SourceIndex = picker.SourceOptions.ToList().FindIndex(option => option.Source == source);
        picker.LiveQuery = "nginx";

        await picker.SearchAsync();

        Assert.True(picker.Live.IsFirstUseVisible);
        Assert.False(picker.Live.IsQueryVisible);
        Assert.Equal($"Contact {name}?", picker.Live.FirstUseTitle);
        Assert.Equal(allow, picker.Live.AllowText);
        Assert.Contains(host, picker.Live.FirstUseBody, StringComparison.Ordinal);
        Assert.Empty(lookups.Handler.Requests);

        picker.DeclineFirstUse();
        await fixture.Keeper.WhenSavedAsync();

        Assert.False(picker.Live.IsFirstUseVisible);
        Assert.True(picker.Live.IsQueryVisible);
        Assert.False(fixture.Keeper.Lists.IsLookupAllowed(host));
        Assert.Empty(fixture.Store.Saved);
        Assert.Empty(lookups.Handler.Requests);

        await picker.SearchAsync();

        Assert.True(picker.Live.IsFirstUseVisible);
        Assert.Empty(lookups.Handler.Requests);
    }

    [Fact]
    public async Task AllowingRemembersTheChoiceInTheListsFileForThatRegistryOnlyAndRunsTheSearchOnce()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus", "prometheus/alertmanager"));
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";

        await live.Picker.SearchAsync();
        Assert.Empty(live.Quay.Calls);
        await live.Picker.AllowAndSearchAsync();
        await live.Fixture.Keeper.WhenSavedAsync();

        Assert.Equal(["search:prom:1"], live.Quay.Calls);
        Assert.Equal([quayHost], live.Fixture.Store.Saved.Last().AllowedLookups.ToArray());
        Assert.False(live.Picker.Live.IsFirstUseVisible);
        Assert.Equal("Repositories found: 2.", live.Picker.Live.Status);
        Assert.Equal(["prometheus/prometheus", "prometheus/alertmanager"], live.Picker.Live.Repositories.Select(row => row.Name));
        Assert.True(live.Picker.Live.IsAllowed);
        Assert.Equal("You allowed PodWin to contact Quay.io.", live.Picker.Live.PermissionText);

        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        await live.Picker.SearchAsync();

        Assert.True(live.Picker.Live.IsFirstUseVisible);
        Assert.Empty(live.Mcr.Calls);
    }

    [Fact]
    public async Task TypingFilteringAndPillsAfterAllowingStillStartNothing()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        live.Quay.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        await live.Picker.SearchAsync();
        await live.Picker.OpenRepositoryAsync(live.Picker.Live.Repositories[0]);
        var calls = live.Quay.Calls.ToArray();

        live.Picker.LiveQuery = "something else";
        live.Picker.TagFilter = "lat";
        live.Picker.ExactTag = "latest";
        live.Select(ImagePickerSource.SafeStarters);
        live.Picker.SelectPill(live.Picker.Pills.Last());
        live.Picker.SelectPill(live.Picker.Pills[0]);
        live.Picker.Filter = "nginx";
        await live.Picker.TogglePinAsync(live.Picker.Rows[0]);
        live.Select(ImagePickerSource.Quay);

        Assert.Equal(calls, live.Quay.Calls);
    }

    [Fact]
    public async Task MicrosoftArtifactRegistryFromSearchToAChosenTagFillsInOnlyTheReferenceAndTheReviewKeepsTheFacts()
    {
        var live = await LiveFixture.OpenAsync(RuntimeArchitecture.Arm64);
        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "dotnet/aspnet", "dotnet/sdk"));
        live.Mcr.OnTags = (_, filter, _, _) => Task.FromResult(LiveFixture.Tags(
            false,
            filter is null ? [LiveFixture.NotReported("latest"), LiveFixture.NotReported("10.0")] : [LiveFixture.NotReported("10.0")]));
        live.Mcr.OnTag = (_, tag, _) => Task.FromResult(LiveFixture.Tag(tag, Digest, "linux/amd64"));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        var picker = live.Picker;
        picker.LiveQuery = "dotnet";

        await picker.SearchAsync();
        await picker.AllowAndSearchAsync();
        await picker.OpenRepositoryAsync(picker.Live.Repositories[0]);

        Assert.True(picker.Live.ShowTags);
        Assert.Equal("Tags of dotnet/aspnet", picker.Live.TagsHeading);
        Assert.True(picker.Live.CanGoBack);
        Assert.True(picker.Live.CanFilterTags);
        Assert.Equal(["latest", "10.0"], picker.Live.Tags.Select(row => row.Name));
        var first = picker.Live.Tags[0];
        Assert.Equal(
            ("Architectures: Not reported", "Compressed size: Not reported", "Updated: Not reported"),
            (first.ArchitecturesText, first.SizeText, first.UpdatedText));
        Assert.Equal("latest, Architectures: Not reported, Compressed size: Not reported, Updated: Not reported", first.AccessibleName);

        picker.TagFilter = "10";
        await picker.ApplyTagFilterAsync();

        Assert.Equal(["10.0"], picker.Live.Tags.Select(row => row.Name));
        Assert.Equal("tags:dotnet/aspnet:10:1", live.Mcr.Calls.Last());

        picker.ExactTag = "10.0";
        await picker.LookUpTagAsync();

        Assert.Equal("tag:dotnet/aspnet:10.0", live.Mcr.Calls.Last());
        Assert.Equal("Found the tag 10.0.", picker.Live.Status);
        var found = picker.Live.Tags[0];
        Assert.Equal("Architectures: x64 only", found.ArchitecturesText);
        Assert.Equal("Compressed size: 27 MB", found.SizeText);
        Assert.StartsWith("Updated: ", found.UpdatedText, StringComparison.Ordinal);
        Assert.False(live.Pull.IsPulling);
        Assert.Equal("", live.Pull.Reference);

        Assert.True(picker.ChooseTag(found));

        Assert.Equal("mcr.microsoft.com/dotnet/aspnet:10.0", live.Pull.Reference);
        Assert.True(picker.CanReview);
        Assert.False(live.Pull.IsPulling);
        Assert.Equal(
            "x64 only. This PC uses ARM64, so it may not run.",
            picker.ReviewNotice);
        // The line above the buttons stays short. The digest and the sentence in full are in the review.
        Assert.DoesNotContain(Digest, picker.ReviewAnnouncement, StringComparison.Ordinal);
        Assert.Equal("mcr.microsoft.com/dotnet/aspnet:10.0", picker.ReviewReference);
        Assert.Equal(Digest, live.Pull.ChosenFacts?.Digest);
        var message = live.Pull.ConfirmationMessage(new ImagePullRequest(live.Pull.Reference, AllTags: false), new RuntimeSession(70, "PodWin"));
        Assert.Contains("This image supports x64 only. This PC uses ARM64, so the image may not run.", message, StringComparison.Ordinal);
        Assert.Contains(DigestNotice, message, StringComparison.Ordinal);

        var callsBefore = live.Mcr.Calls.Count;
        picker.BackToResults();

        Assert.Equal(callsBefore, live.Mcr.Calls.Count);
        Assert.True(picker.Live.ShowRepositories);
        Assert.False(picker.Live.ShowTags);
        Assert.Equal("Repositories found: 2.", picker.Live.Status);

        live.Pull.Reference = "alpine:latest";

        Assert.Null(live.Pull.ChosenFacts?.Digest);
        Assert.Equal("", picker.ReviewNotice);
    }

    [Fact]
    public async Task DockerHubHasNoSearchTakesAnExactRepositoryReadsThePullLimitAndNamesOfficialImagesInTheLibraryNamespace()
    {
        var live = await LiveFixture.OpenAsync(RuntimeArchitecture.Arm64);
        live.Hub.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(
            false,
            LiveFixture.Tag("alpine", Digest, "linux/amd64", "linux/arm64"),
            LiveFixture.Tag("legacy-amd64", Digest, "linux/amd64")));
        live.Hub.OnAllowance = _ => Task.FromResult(new DockerHubPullAllowance(100, 87, TimeSpan.FromHours(6)));
        live.Select(ImagePickerSource.DockerHub);
        var picker = live.Picker;
        picker.LiveQuery = "nginx";

        Assert.Equal("Look up", picker.Live.ActionText);
        Assert.Equal("Repository name", picker.Live.QueryName);
        Assert.False(picker.Live.CanFilterTags);
        Assert.Contains("Docker Hub publishes no search for apps.", picker.Live.Intro, StringComparison.Ordinal);

        await picker.SearchAsync();
        Assert.Empty(live.Hub.Calls);
        await picker.AllowAndSearchAsync();

        Assert.Equal(["tags:nginx::1", "allowance"], live.Hub.Calls);
        Assert.True(picker.Live.ShowTags);
        Assert.False(picker.Live.CanGoBack);
        Assert.Equal(
            "Docker Hub reports 87 of 100 anonymous pulls left for your internet address per 6 hours. Others on your network share them.",
            picker.Live.AllowanceText);
        Assert.Equal("Tags shown: 2.", picker.Live.Status);
        Assert.Equal(
            ["Architectures: x64 and ARM64", "Architectures: x64 only"], picker.Live.Tags.Select(row => row.ArchitecturesText));
        Assert.Equal("Compressed size: 27 MB", picker.Live.Tags[0].SizeText);

        Assert.True(picker.ChooseTag(picker.Live.Tags[0]));

        Assert.Equal("docker.io/library/nginx:alpine", live.Pull.Reference);
        Assert.Equal("", picker.ReviewNotice);

        Assert.True(picker.ChooseTag(picker.Live.Tags[1]));

        Assert.Equal("docker.io/library/nginx:legacy-amd64", live.Pull.Reference);
        Assert.Equal("x64 only. This PC uses ARM64, so it may not run.", picker.ReviewNotice);

        picker.LiveQuery = "bitnami/redis";
        await picker.SearchAsync();
        Assert.True(picker.ChooseTag(picker.Live.Tags[0]));

        Assert.Equal("docker.io/bitnami/redis:alpine", live.Pull.Reference);
    }

    [Fact]
    public async Task AnAllowanceThatDockerHubDoesNotReportIsCalledNotReportedAndNeverSpoilsTheTagList()
    {
        var live = await LiveFixture.OpenAsync();
        live.Hub.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        live.Hub.OnAllowance = _ => throw new RegistryLookupException(RegistryFailure.RateLimited);
        await live.AllowAsync(hubHost);
        live.Select(ImagePickerSource.DockerHub);
        live.Picker.LiveQuery = "nginx";

        await live.Picker.SearchAsync();

        Assert.Equal("Anonymous pulls left: Not reported", live.Picker.Live.AllowanceText);
        Assert.Equal(["latest"], live.Picker.Live.Tags.Select(row => row.Name));
        Assert.False(live.Picker.Live.IsError);
    }

    private static async Task<string> AllowanceTextAsync(DockerHubPullAllowance allowance)
    {
        var live = await LiveFixture.OpenAsync();
        live.Hub.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        live.Hub.OnAllowance = _ => Task.FromResult(allowance);
        await live.AllowAsync(hubHost);
        live.Select(ImagePickerSource.DockerHub);
        live.Picker.LiveQuery = "nginx";
        await live.Picker.SearchAsync();
        return live.Picker.Live.AllowanceText;
    }

    // The number says what it counts: the pulls that are left for this PC's address, per the window that Docker Hub sends, and that
    // others on the network share them. The window is said in hours, or in minutes when it is not a whole number of hours.
    [Theory]
    [InlineData(21600, "6 hours")]
    [InlineData(7200, "2 hours")]
    [InlineData(3600, "1 hour")]
    [InlineData(86400, "24 hours")]
    [InlineData(604800, "168 hours")]
    [InlineData(5400, "90 minutes")]
    [InlineData(1800, "30 minutes")]
    [InlineData(60, "1 minute")]
    public async Task TheNumberOfPullsLeftSaysWhatItCountsAndTheWindowThatDockerHubSent(int seconds, string window)
    {
        var text = await AllowanceTextAsync(new DockerHubPullAllowance(100, 87, TimeSpan.FromSeconds(seconds)));

        Assert.Equal(
            $"Docker Hub reports 87 of 100 anonymous pulls left for your internet address per {window}. Others on your network share them.",
            text);
    }

    // No window, or one that can't be said in a plain unit: the sentence stays true without it.
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-3600)]
    [InlineData(1)]
    [InlineData(90)]
    [InlineData(604801)]
    [InlineData(2_000_000_000)]
    public async Task WithoutAWindowThatCanBeSaidInHoursOrMinutesTheSentenceLeavesThePartOut(int? seconds)
    {
        var text = await AllowanceTextAsync(new DockerHubPullAllowance(100, 87, seconds is { } value ? TimeSpan.FromSeconds(value) : null));

        Assert.Equal(
            "Docker Hub reports 87 of 100 anonymous pulls left for your internet address. Others on your network share them.",
            text);
    }

    // The sentence, and the unit of its window, exist in every language, and each carries all of its values.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void TheDockerHubNumberAndItsWindowReadInEveryLanguageWithAllOfTheirValues(string locale)
    {
        var table = OperationOutcomeTests.Resources(locale);
        var english = OperationOutcomeTests.Resources("en-US");
        var withoutWindow = string.Format(CultureInfo.InvariantCulture, table["ImagePickerAllowanceLeft"], 87, 100);
        var withWindow = string.Format(CultureInfo.InvariantCulture, table["ImagePickerAllowanceLeftIn"], 87, 100, "WINDOW");

        foreach (var value in new[] { "87", "100" })
        {
            Assert.Contains(value, withoutWindow, StringComparison.Ordinal);
            Assert.Contains(value, withWindow, StringComparison.Ordinal);
        }
        Assert.Contains("WINDOW", withWindow, StringComparison.Ordinal);
        // The window is a rate: "per 6 hours" is how many pulls Docker Hub allows. "In 6 hours" reads as the time to wait.
        var rate = locale switch
        {
            "en-US" => "per WINDOW",
            "de-DE" => "pro WINDOW",
            "es-ES" => "cada WINDOW",
            "fr-FR" => "par période de WINDOW",
            _ => "WINDOWあたり"
        };
        Assert.Contains(rate, withWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("WINDOW", withoutWindow, StringComparison.Ordinal);
        Assert.DoesNotContain('{', withoutWindow + withWindow);
        foreach (var key in new[] { "ImagePickerWindowHour", "ImagePickerWindowHours", "ImagePickerWindowMinute", "ImagePickerWindowMinutes" })
        {
            var unit = string.Format(CultureInfo.InvariantCulture, table[key], 6);
            Assert.Contains("6", unit, StringComparison.Ordinal);
            Assert.DoesNotContain('{', unit);
        }
        if (locale != "en-US")
        {
            Assert.NotEqual(english["ImagePickerAllowanceLeft"], table["ImagePickerAllowanceLeft"]);
            Assert.NotEqual(english["ImagePickerAllowanceLeftIn"], table["ImagePickerAllowanceLeftIn"]);
        }
    }

    // Docker Hub can send one of the two numbers, or none. Then PodWin says that the number is not reported, and it never makes
    // one up from the other.
    [Theory]
    [InlineData(100, null)]
    [InlineData(null, 87)]
    [InlineData(null, null)]
    public async Task ANumberThatDockerHubDidNotSendIsNeverMadeUpFromTheOther(int? limit, int? remaining)
    {
        var text = await AllowanceTextAsync(new DockerHubPullAllowance(limit, remaining, TimeSpan.FromHours(6)));

        Assert.Equal("Anonymous pulls left: Not reported", text);
    }

    [Theory]
    [InlineData(RegistryFailure.Offline, "PodWin couldn't reach Quay.io. Check your network connection, then try again.")]
    [InlineData(RegistryFailure.TimedOut, "Quay.io didn't answer in time. Try again in a moment.")]
    [InlineData(RegistryFailure.RateLimited, "Quay.io is limiting requests. Try again later.")]
    [InlineData(RegistryFailure.NotFound, "Quay.io sent an answer that PodWin can't use. Try again later, or choose Type a reference in From.")]
    [InlineData(RegistryFailure.Refused, "Quay.io refused the request. Try again later, or choose Type a reference in From.")]
    [InlineData(RegistryFailure.Redirected, "Quay.io sent PodWin to another address. PodWin doesn't follow redirects. Try again later, or choose Type a reference in From.")]
    [InlineData(RegistryFailure.TooLarge, "Quay.io sent an answer that PodWin can't use. Try again later, or choose Type a reference in From.")]
    [InlineData(RegistryFailure.Malformed, "Quay.io sent an answer that PodWin can't use. Try again later, or choose Type a reference in From.")]
    public async Task EachFailureOfASearchHasItsOwnPlainMessageShowsNoRowsAndIsNeverRetried(RegistryFailure failure, string expected)
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => throw new RegistryLookupException(failure);
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        var announcements = new List<string>();
        live.Picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImagePickerViewModel.LiveAnnouncement))
                announcements.Add(live.Picker.LiveAnnouncement);
        };

        await live.Picker.SearchAsync();

        Assert.Equal(expected, live.Picker.Live.Status);
        Assert.True(live.Picker.Live.IsError);
        Assert.False(live.Picker.Live.IsWorking);
        Assert.Empty(live.Picker.Live.Repositories);
        Assert.False(live.Picker.Live.ShowRepositories);
        Assert.Equal(["search:prom:1"], live.Quay.Calls);
        Assert.Equal(["Searching Quay.io…", expected], announcements);
    }

    [Fact]
    public async Task AFailedSearchKeepsTheEarlierChoiceSaysSoAndReviewStaysOnForExactlyThatReference()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (query, _, _) => query == "offline"
            ? throw new RegistryLookupException(RegistryFailure.Offline)
            : Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        await live.AllowAsync(quayHost);
        const string nginx = "docker.io/library/nginx:alpine";
        live.Picker.Choose(live.Fixture.Row("nginx-alpine"));
        live.Select(ImagePickerSource.Quay);
        var spoken = new List<string>();
        var review = new List<string>();
        var prefixes = new List<string>();
        live.Picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImagePickerViewModel.LiveAnnouncement))
                spoken.Add(live.Picker.LiveAnnouncement);
            else if (args.PropertyName == nameof(ImagePickerViewModel.ReviewAnnouncement))
                review.Add(live.Picker.ReviewAnnouncement);
            else if (args.PropertyName == nameof(ImagePickerViewModel.ReviewReferencePrefix))
                prefixes.Add(live.Picker.ReviewReferencePrefix);
        };
        Assert.Equal("Image to pull: ", live.Picker.ReviewReferencePrefix);

        live.Picker.LiveQuery = "offline";
        await live.Picker.SearchAsync();

        const string offline = "PodWin couldn't reach Quay.io. Check your network connection, then try again.";
        Assert.Equal(offline, live.Picker.Live.Status);
        Assert.Equal(("Still chosen: ", nginx), (live.Picker.ReviewReferencePrefix, live.Picker.ReviewReference));
        Assert.Equal(["Still chosen: "], prefixes);
        Assert.True(live.Picker.CanReview);
        Assert.Equal(nginx, live.Pull.Reference);
        Assert.Equal(nginx, live.Pull.ChosenFacts!.Reference);
        // The advice and the earlier choice are one announcement, so neither cuts the other off. The search is not retried.
        Assert.Equal(["Searching Quay.io…", $"{offline} Still chosen: {nginx}"], spoken);
        Assert.Empty(review);
        Assert.Equal(["search:offline:1"], live.Quay.Calls);

        // The failure belongs to that registry: another choice of From shows none.
        live.Select(ImagePickerSource.SafeStarters);
        Assert.Equal("Image to pull: ", live.Picker.ReviewReferencePrefix);
        live.Select(ImagePickerSource.Quay);
        Assert.Equal("Still chosen: ", live.Picker.ReviewReferencePrefix);

        // Another choice and then the same image again is a new choice, although the failure is still shown.
        live.Pull.Reference = "quay.io/prometheus/prometheus:latest";
        live.Pull.Reference = nginx;
        Assert.True(live.Picker.Live.IsError);
        Assert.Equal("Image to pull: ", live.Picker.ReviewReferencePrefix);

        live.Picker.LiveQuery = "prom";
        await live.Picker.SearchAsync();
        Assert.Equal("Image to pull: ", live.Picker.ReviewReferencePrefix);
    }

    [Fact]
    public async Task AChoiceMadeAfterTheFailureIsNotCalledTheEarlierOneAndWithoutAChoiceTheLineAsksForOne()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => throw new RegistryLookupException(RegistryFailure.Offline);
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "offline";
        await live.Picker.SearchAsync();

        Assert.Equal("Choose an image to continue.", live.Picker.ReviewReason);
        Assert.False(live.Picker.CanReview);
        Assert.False(live.Picker.KeepsEarlierChoice);
        Assert.DoesNotContain("Still chosen", live.Picker.LiveAnnouncement, StringComparison.Ordinal);

        live.Pull.Reference = "quay.io/prometheus/prometheus:latest";

        Assert.True(live.Picker.CanReview);
        Assert.Equal("Image to pull: ", live.Picker.ReviewReferencePrefix);
    }

    [Fact]
    public void TheStatusOfARegistryWrapsBecauseItsColumnTakesTheWidthThatIsLeft()
    {
        var dialog = System.Xml.Linq.XDocument.Load(
            Path.Combine(AppContext.BaseDirectory, "AppSource", "ImagePullDialog.xaml"));
        var status = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagePickerLiveStatus");

        Assert.Equal("Wrap", (string?)status.Attribute("TextWrapping"));
        Assert.Null(status.Attribute("MaxLines"));
        Assert.Null(status.Attribute("TextTrimming"));
        // A horizontal panel gives its children unlimited width, and then a text never wraps.
        Assert.DoesNotContain(status.Ancestors(), element => (string?)element.Attribute("Orientation") == "Horizontal");
        var row = status.Parent!;
        Assert.Equal("Grid", row.Name.LocalName);
        Assert.Equal(["Auto", "*"], row.Descendants().Where(element => element.Name.LocalName == "ColumnDefinition")
            .Select(element => (string?)element.Attribute("Width")));
        Assert.Equal("1", (string?)status.Attribute("Grid.Column"));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryLanguageSaysThatTheChoiceIsTheEarlierOneInItsOwnWords(string locale)
    {
        var table = OperationOutcomeTests.Resources(locale);

        Assert.EndsWith("{0}", table["ImagePickerStillChosenLine"], StringComparison.Ordinal);
        Assert.NotEqual(table["ImagePickerChosenLine"], table["ImagePickerStillChosenLine"]);
    }

    [Fact]
    public async Task ARateLimitedAnswerSaysWhenToTryAgainAsATimeOfDayAndRetriesNothing()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var live = await LiveFixture.OpenAsync(time: clock);
        live.Mcr.OnSearch = (_, _, _) => throw new RegistryLookupException(RegistryFailure.RateLimited, TimeSpan.FromSeconds(90));
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";

        await live.Picker.SearchAsync();

        var at = clock.GetLocalNow().AddSeconds(90).ToString("t", CultureInfo.CurrentCulture);
        Assert.Equal($"Microsoft Artifact Registry is limiting requests. Try again after {at}.", live.Picker.Live.Status);
        Assert.Equal(["search:dotnet:1"], live.Mcr.Calls);
    }

    [Fact]
    public async Task AnUnknownTagAndAnUnknownRepositoryAreNamedAndANameThatFailsTheGrammarIsRefusedBeforeAnAnswer()
    {
        var live = await LiveFixture.OpenAsync();
        live.Hub.OnTags = (repository, _, _, _) => repository == "nothing"
            ? throw new RegistryLookupException(RegistryFailure.NotFound)
            : repository == "BAD NAME" ? throw new ArgumentException("not a repository") : Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        live.Hub.OnTag = (_, _, _) => throw new RegistryLookupException(RegistryFailure.NotFound);
        await live.AllowAsync(hubHost);
        live.Select(ImagePickerSource.DockerHub);
        live.Hub.OnAllowance = _ => Task.FromResult(new DockerHubPullAllowance(100, 87, null));
        var picker = live.Picker;

        picker.LiveQuery = "nothing";
        await picker.SearchAsync();
        Assert.Equal("Docker Hub has no repository with that name. Check the name and try again.", picker.Live.Status);
        Assert.False(picker.Live.ShowTags);

        picker.LiveQuery = "BAD NAME";
        await picker.SearchAsync();
        Assert.Equal("Enter a repository name in lower case, such as nginx or bitnami/redis.", picker.Live.Status);

        picker.LiveQuery = "   ";
        await picker.SearchAsync();
        Assert.Equal("Enter the name of a repository.", picker.Live.Status);

        picker.LiveQuery = "nginx";
        await picker.SearchAsync();
        picker.ExactTag = "missing";
        await picker.LookUpTagAsync();

        Assert.Equal("This repository has no tag with that name. Check the name and try again.", picker.Live.Status);
        Assert.Equal(["latest"], picker.Live.Tags.Select(row => row.Name));
        Assert.Equal(["tags:nothing::1", "tags:BAD NAME::1", "tags:nginx::1", "allowance", "tag:nginx:missing"], live.Hub.Calls);
    }

    [Fact]
    public async Task CancelStopsWaitingAtOnceAndNeverStartsAnotherAndTheLateAnswerIsIgnored()
    {
        var live = await LiveFixture.OpenAsync();
        var token = CancellationToken.None;
        var answer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Mcr.OnSearch = (_, _, cancellationToken) =>
        {
            token = cancellationToken;
            return answer.Task;
        };
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";

        var running = live.Picker.SearchAsync();

        Assert.True(live.Picker.Live.IsWorking);
        Assert.Equal("Searching Microsoft Artifact Registry…", live.Picker.Live.Status);

        live.Picker.CancelLookup();

        Assert.True(token.IsCancellationRequested);
        Assert.False(live.Picker.Live.IsWorking);
        Assert.Equal("Canceled. PodWin stopped waiting for Microsoft Artifact Registry.", live.Picker.Live.Status);
        Assert.False(live.Picker.Live.IsError);

        answer.SetResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        await running;

        Assert.Empty(live.Picker.Live.Repositories);
        Assert.Equal("Canceled. PodWin stopped waiting for Microsoft Artifact Registry.", live.Picker.Live.Status);
        Assert.Equal(["search:dotnet:1"], live.Mcr.Calls);
    }

    [Fact]
    public async Task AnOldAnswerNeverReplacesANewerOneEvenWhenTheFirstLookupFinishesLast()
    {
        var live = await LiveFixture.OpenAsync();
        var older = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        var newer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        var tokens = new List<CancellationToken>();
        live.Mcr.OnSearch = (query, _, cancellationToken) =>
        {
            tokens.Add(cancellationToken);
            return query == "old" ? older.Task : newer.Task;
        };
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);

        live.Picker.LiveQuery = "old";
        var first = live.Picker.SearchAsync();
        live.Picker.LiveQuery = "new";
        var second = live.Picker.SearchAsync();

        Assert.True(tokens[0].IsCancellationRequested);
        Assert.False(tokens[1].IsCancellationRequested);

        newer.SetResult(LiveFixture.Repositories(false, "new/repo"));
        await second;
        older.SetResult(LiveFixture.Repositories(false, "old/repo", "old/other"));
        await first;

        Assert.Equal(["new/repo"], live.Picker.Live.Repositories.Select(row => row.Name));
        Assert.Equal("Repositories found: 1.", live.Picker.Live.Status);
        Assert.False(live.Picker.Live.IsWorking);
        Assert.Equal(["search:old:1", "search:new:1"], live.Mcr.Calls);
    }

    [Fact]
    public async Task AnOldFailureNeverReplacesANewerAnswerEither()
    {
        var live = await LiveFixture.OpenAsync();
        var older = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Mcr.OnSearch = (query, _, _) => query == "old" ? older.Task : Task.FromResult(LiveFixture.Repositories(false, "new/repo"));
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);

        live.Picker.LiveQuery = "old";
        var first = live.Picker.SearchAsync();
        live.Picker.LiveQuery = "new";
        await live.Picker.SearchAsync();
        older.SetException(new RegistryLookupException(RegistryFailure.Offline));
        await first;

        Assert.Equal(["new/repo"], live.Picker.Live.Repositories.Select(row => row.Name));
        Assert.False(live.Picker.Live.IsError);
    }

    [Fact]
    public async Task LeavingTheChoiceCancelsTheRunningLookupAndTheAnswerNeverShowsWhenThePersonComesBack()
    {
        var live = await LiveFixture.OpenAsync();
        var token = CancellationToken.None;
        var answer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Quay.OnSearch = (_, _, cancellationToken) =>
        {
            token = cancellationToken;
            return answer.Task;
        };
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        var running = live.Picker.SearchAsync();

        live.Select(ImagePickerSource.SafeStarters);

        Assert.True(token.IsCancellationRequested);
        Assert.False(live.Picker.IsLiveVisible);

        answer.SetResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        await running;
        live.Select(ImagePickerSource.Quay);

        Assert.Empty(live.Picker.Live.Repositories);
        Assert.False(live.Picker.Live.IsWorking);
        Assert.Equal("", live.Picker.Live.Status);
    }

    [Fact]
    public async Task ClosingTheDialogCancelsTheRunningLookup()
    {
        var live = await LiveFixture.OpenAsync();
        var token = CancellationToken.None;
        var answer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Mcr.OnSearch = (_, _, cancellationToken) =>
        {
            token = cancellationToken;
            return answer.Task;
        };
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        var running = live.Picker.SearchAsync();

        live.Picker.Dispose();

        Assert.True(token.IsCancellationRequested);
        answer.SetResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        await running;
        Assert.Empty(live.Picker.Live.Repositories);
    }

    [Fact]
    public async Task ASecondLookupCancelsTheFirstAndTheChoiceOfAnotherRegistryDoesNotLeaveItRunning()
    {
        var live = await LiveFixture.OpenAsync();
        var tokens = new List<CancellationToken>();
        var pending = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Mcr.OnSearch = (_, _, cancellationToken) =>
        {
            tokens.Add(cancellationToken);
            return pending.Task;
        };
        live.Quay.OnSearch = (_, _, cancellationToken) =>
        {
            tokens.Add(cancellationToken);
            return Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        };
        await live.AllowAsync(mcrHost);
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        var running = live.Picker.SearchAsync();

        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        await live.Picker.SearchAsync();
        pending.SetResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        await running;

        Assert.True(tokens[0].IsCancellationRequested);
        Assert.Equal(["prometheus/prometheus"], live.Picker.Live.Repositories.Select(row => row.Name));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        Assert.Empty(live.Picker.Live.Repositories);
    }

    [Fact]
    public async Task TakingThePermissionBackForgetsWhatTheRegistryShowedAndTheNextSearchAsksAgain()
    {
        var live = await LiveFixture.OpenAsync();
        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        await live.Picker.SearchAsync();
        await live.Picker.AllowAndSearchAsync();
        await live.Fixture.Keeper.WhenSavedAsync();
        Assert.True(live.Fixture.Keeper.Lists.IsLookupAllowed(mcrHost));

        await live.Picker.TakeBackAsync();
        await live.Fixture.Keeper.WhenSavedAsync();

        Assert.False(live.Picker.Live.IsAllowed);
        Assert.Empty(live.Picker.Live.Repositories);
        Assert.Equal("PodWin will ask before it contacts Microsoft Artifact Registry again.", live.Picker.Live.Status);
        Assert.Empty(live.Fixture.Store.Saved.Last().AllowedLookups.ToArray());

        await live.Picker.SearchAsync();

        Assert.True(live.Picker.Live.IsFirstUseVisible);
        Assert.Equal(["search:dotnet:1"], live.Mcr.Calls);
    }

    [Fact]
    public async Task AFollowUpToAnAnswerThatWasShownBeforeTheRegistryWasForgottenIsRefusedAndAsksNothing()
    {
        var live = await LiveFixture.OpenAsync(lists: new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false));
        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(true, "dotnet/aspnet"));
        live.Mcr.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        await live.Picker.SearchAsync();
        await live.Picker.AllowAndSearchAsync();
        Assert.True(live.Picker.Live.CanShowMoreRepositories);
        var row = live.Picker.Live.Repositories[0];

        await live.Picker.StartNewListAsync();
        var calls = live.Mcr.Calls.ToArray();
        await live.Picker.ShowMoreAsync();

        Assert.Equal(calls, live.Mcr.Calls);
        Assert.Equal("You haven't allowed PodWin to contact Microsoft Artifact Registry. Choose Search, and PodWin will ask.", live.Picker.Live.Status);
        Assert.True(live.Picker.Live.IsError);

        await live.Picker.OpenRepositoryAsync(row);

        Assert.Equal(calls, live.Mcr.Calls);
        Assert.False(live.Picker.Live.ShowTags);
    }

    [Fact]
    public async Task TakingThePermissionBackWhileALookupRunsCancelsItAndItsAnswerNeverShows()
    {
        var live = await LiveFixture.OpenAsync();
        var token = CancellationToken.None;
        var answer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Mcr.OnSearch = (_, _, cancellationToken) =>
        {
            token = cancellationToken;
            return answer.Task;
        };
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        var running = live.Picker.SearchAsync();

        await live.Picker.TakeBackAsync();

        Assert.True(token.IsCancellationRequested);
        Assert.False(live.Picker.Live.IsWorking);
        answer.SetResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        await running;
        Assert.Empty(live.Picker.Live.Repositories);
        Assert.Equal("PodWin will ask before it contacts Microsoft Artifact Registry again.", live.Picker.Live.Status);
    }

    private const string takeBackNotSaved = "PodWin couldn't save this. It will ask again until you close PodWin. Choose Take back again to save it.";

    // A save that the test holds open until it lets it end, and that then succeeds, or fails as the file does when another PodWin
    // holds its lock.
    private sealed class HeldSave
    {
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HeldSave(FakeShortListsStore store, bool fails) => store.OnSave = async _ =>
        {
            started.TrySetResult();
            await release.Task;
            if (fails)
                throw new IOException("Another PodWin holds the lock.");
        };

        public Task Started => started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        public void End() => release.TrySetResult();
    }

    // What the registry view said, and what the dialog announced, each time it changed. The keeper changes them on the thread of its save.
    private sealed class WatchedView
    {
        private readonly Lock gate = new();
        private readonly List<string> texts = [];
        private readonly List<string> announcements = [];

        public WatchedView(ImagePickerViewModel picker) => picker.PropertyChanged += (_, args) =>
        {
            lock (gate)
            {
                if (args.PropertyName == nameof(ImagePickerViewModel.Live))
                    texts.Add(picker.Live.PermissionText);
                else if (args.PropertyName == nameof(ImagePickerViewModel.LiveAnnouncement))
                    announcements.Add(picker.LiveAnnouncement);
            }
        };

        public string[] Texts
        {
            get { lock (gate) return [.. texts]; }
        }

        public string[] Announcements
        {
            get { lock (gate) return [.. announcements]; }
        }
    }

    // A save that runs has not failed. The lists in memory differ from the file until it ends, and that is no failure: while Allow or
    // Take back is being saved, the view does not say that PodWin couldn't save, and nothing says it out loud.
    [Fact]
    public async Task AllowingAndTakingBackWhileTheSaveRunsNeverSaysThatPodWinCouldntSaveAndNeverAnnouncesIt()
    {
        var live = await LiveFixture.OpenAsync();
        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        await live.Picker.SearchAsync();
        var watched = new WatchedView(live.Picker);

        var allowSave = new HeldSave(live.Fixture.Store, fails: false);
        var allowing = live.Picker.AllowAndSearchAsync();
        await allowSave.Started;

        // The choice is in memory, and the file does not hold it yet.
        Assert.True(live.Picker.Live.IsAllowed);
        Assert.Equal("You allowed PodWin to contact Microsoft Artifact Registry.", live.Picker.Live.PermissionText);
        allowSave.End();
        await allowing.WaitAsync(TimeSpan.FromSeconds(10));
        await live.Fixture.Keeper.WhenSavedAsync();
        Assert.Equal("You allowed PodWin to contact Microsoft Artifact Registry.", live.Picker.Live.PermissionText);

        var takeBackSave = new HeldSave(live.Fixture.Store, fails: false);
        var first = live.Picker.TakeBackAsync();
        await takeBackSave.Started;

        // The take-back is in memory, and the file allows the registry until the save ends. A second Take back waits for that save.
        Assert.Equal("", live.Picker.Live.PermissionText);
        var second = live.Picker.TakeBackAsync();
        Assert.False(second.IsCompleted);
        takeBackSave.End();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("", live.Picker.Live.PermissionText);
        Assert.False(live.Picker.Live.CanTakeBack);
        Assert.Equal("PodWin will ask before it contacts Microsoft Artifact Registry again.", live.Picker.Live.Status);
        Assert.Equal(ImageShortListsNotice.None, live.Fixture.Keeper.Notice);
        Assert.DoesNotContain(watched.Texts, text => text.Contains("couldn't save", StringComparison.Ordinal));
        Assert.DoesNotContain(watched.Announcements, text => text.Contains("couldn't save", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ATakeBackThatCannotBeSavedSaysSoAfterTheSaveFailedAndAnnouncesItOnce()
    {
        var live = await LiveFixture.OpenAsync();
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        Assert.Equal("You allowed PodWin to contact Microsoft Artifact Registry.", live.Picker.Live.PermissionText);
        var watched = new WatchedView(live.Picker);
        var save = new HeldSave(live.Fixture.Store, fails: true);

        var takingBack = live.Picker.TakeBackAsync();
        await save.Started;

        // The save has not failed yet: the view does not say that it did, and nothing is announced.
        Assert.Equal("", live.Picker.Live.PermissionText);
        Assert.Empty(watched.Announcements);
        save.End();
        await takingBack.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(ImageShortListsNotice.SaveFailed, live.Fixture.Keeper.Notice);
        Assert.True(live.Picker.Live.CanTakeBack);
        Assert.Equal(takeBackNotSaved, live.Picker.Live.PermissionText);
        Assert.Equal("", live.Picker.Live.Status);
        Assert.Equal([takeBackNotSaved], watched.Announcements);
        Assert.Contains(takeBackNotSaved, watched.Texts);
        Assert.All(watched.Texts.TakeWhile(text => text != takeBackNotSaved), text => Assert.Equal("", text));
    }

    // As in the app, everything comes back to one thread. On two threads, both calls could find that nothing was announced yet, and
    // then the second announcement of the same text was no change.
    [Fact]
    public Task ASecondTakeBackWhileTheSaveRunsSaysHowTheSaveEndedAndNotBefore() => SingleThread.RunAsync(async _ =>
    {
        var live = await LiveFixture.OpenAsync();
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        var watched = new WatchedView(live.Picker);
        var save = new HeldSave(live.Fixture.Store, fails: true);

        var first = live.Picker.TakeBackAsync();
        await save.Started;
        var second = live.Picker.TakeBackAsync();

        Assert.False(second.IsCompleted);
        Assert.Empty(watched.Announcements);
        save.End();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal([takeBackNotSaved, takeBackNotSaved], watched.Announcements);
        Assert.Equal(takeBackNotSaved, live.Picker.Live.PermissionText);
    });

    [Fact]
    public async Task AnAllowThatCannotBeSavedIsCalledNotSavedAfterTheSaveFailedAndNotWhileItRuns()
    {
        const string notSaved =
            "PodWin may contact Microsoft Artifact Registry until you close PodWin. It couldn't save your choice, so it will ask again next time.";
        var live = await LiveFixture.OpenAsync();
        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        await live.Picker.SearchAsync();
        var watched = new WatchedView(live.Picker);
        var save = new HeldSave(live.Fixture.Store, fails: true);

        var allowing = live.Picker.AllowAndSearchAsync();
        await save.Started;

        Assert.Equal("You allowed PodWin to contact Microsoft Artifact Registry.", live.Picker.Live.PermissionText);
        save.End();
        await allowing.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(notSaved, live.Picker.Live.PermissionText);
        Assert.True(live.Picker.Live.IsAllowed);
        Assert.All(
            watched.Texts.TakeWhile(text => text != notSaved),
            text => Assert.DoesNotContain("couldn't save", text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistryThatPolicyBlocksCannotBeSearchedShowsTheReasonAndSendsNothingEvenIfItWasAllowedBefore()
    {
        var live = await LiveFixture.OpenAsync(policyRegistry: FakePolicyRegistry.Allowing("mcr.microsoft.com", "docker.io"));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";

        await live.Picker.SearchAsync();

        Assert.True(live.Picker.Live.IsBlocked);
        Assert.False(live.Picker.Live.CanSearch);
        Assert.False(live.Picker.Live.IsAllowed);
        Assert.False(live.Picker.Live.IsFirstUseVisible);
        Assert.False(live.Picker.Live.IsQueryVisible);
        Assert.Equal("Your organization blocks images from quay.io. Choose another option in From.", live.Picker.Live.BlockedText);
        Assert.Empty(live.Quay.Calls);

        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";
        await live.Picker.SearchAsync();

        Assert.False(live.Picker.Live.IsBlocked);
        Assert.Equal(["search:dotnet:1"], live.Mcr.Calls);
    }

    [Fact]
    public async Task APolicyThatCantBeReadBlocksNothingAndWslcDecides()
    {
        var live = await LiveFixture.OpenAsync(policy: () => throw new IOException("registry"));
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";

        await live.Picker.SearchAsync();

        Assert.False(live.Picker.Live.IsBlocked);
        Assert.Equal(["search:prom:1"], live.Quay.Calls);
    }

    [Fact]
    public async Task AListsFileThatCantBeSavedKeepsTheChoiceForThisDialogOnlyAndStartingANewListForgetsIt()
    {
        var live = await LiveFixture.OpenAsync(lists: new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false));
        live.Mcr.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "dotnet/aspnet"));
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "dotnet";

        await live.Picker.SearchAsync();

        Assert.True(live.Picker.Live.IsFirstUseVisible);
        Assert.Equal("PodWin can't save your choice, because it can't use its list file. It will ask again next time.", live.Picker.Live.FirstUseSaveNote);

        await live.Picker.AllowAndSearchAsync();
        await live.Fixture.Keeper.WhenSavedAsync();
        await live.Picker.SearchAsync();

        Assert.Equal(["search:dotnet:1", "search:dotnet:1"], live.Mcr.Calls);
        Assert.Empty(live.Fixture.Store.Saved);
        Assert.Equal(
            "PodWin may contact Microsoft Artifact Registry until you close this dialog. It can't save your choice.",
            live.Picker.Live.PermissionText);

        await live.Picker.StartNewListAsync();
        await live.Picker.SearchAsync();

        Assert.False(live.Picker.Live.IsAllowed);
        Assert.True(live.Picker.Live.IsFirstUseVisible);
        Assert.Equal(2, live.Mcr.Calls.Count);
    }

    [Fact]
    public async Task StartingANewListForgetsTheRegistriesThatWereAllowedAndStopsALookupThatWasRunningForOne()
    {
        var live = await LiveFixture.OpenAsync();
        var token = CancellationToken.None;
        var answer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>();
        live.Quay.OnSearch = (_, _, cancellationToken) =>
        {
            token = cancellationToken;
            return answer.Task;
        };
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        var running = live.Picker.SearchAsync();

        await live.Picker.StartNewListAsync();

        Assert.True(token.IsCancellationRequested);
        Assert.False(live.Picker.Live.IsAllowed);
        Assert.False(live.Picker.Live.IsWorking);
        answer.SetResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        await running;
        Assert.Empty(live.Picker.Live.Repositories);
        Assert.Contains("A new list also forgets the registries that you allowed.", LocalizationTests.English.GetString("ImagePickerListsDamaged"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowMoreAddsThePageThatFollowsWithoutRepeatsAndGoesWhenTheRegistryHasNoMore()
    {
        var live = await LiveFixture.OpenAsync();
        live.Mcr.OnSearch = (_, page, _) => Task.FromResult(page == 1
            ? LiveFixture.Repositories(true, [.. Enumerable.Range(1, 100).Select(number => $"many/repo-{number:000}")])
            : LiveFixture.Repositories(false, [.. Enumerable.Range(96, 25).Select(number => $"many/repo-{number:000}")]));
        await live.AllowAsync(mcrHost);
        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Picker.LiveQuery = "many";

        await live.Picker.SearchAsync();

        Assert.True(live.Picker.Live.CanShowMoreRepositories);
        Assert.Equal("Repositories found: 100. More are available.", live.Picker.Live.Status);

        live.Picker.LiveQuery = "edited after the search";
        await live.Picker.ShowMoreAsync();

        Assert.Equal(["search:many:1", "search:many:2"], live.Mcr.Calls);
        Assert.Equal(120, live.Picker.Live.Repositories.Count);
        Assert.Equal(120, live.Picker.Live.Repositories.Select(row => row.Name).Distinct().Count());
        Assert.False(live.Picker.Live.CanShowMoreRepositories);
        Assert.Equal("Repositories found: 120.", live.Picker.Live.Status);
    }

    [Fact]
    public async Task AFailedShowMoreKeepsWhatIsShownAndSaysWhyAndTheListOfDockerHubEndsAtTheThousandthTagWithTheExactTagAsTheWayOn()
    {
        var live = await LiveFixture.OpenAsync();
        live.Hub.OnAllowance = _ => Task.FromResult(new DockerHubPullAllowance(100, 87, null));
        live.Hub.OnTags = (_, _, page, _) => page switch
        {
            11 => throw new RegistryLookupException(RegistryFailure.Offline),
            _ => Task.FromResult(LiveFixture.Tags(
                page < 10,
                [.. Enumerable.Range((page - 1) * 100, 100).Select(number => LiveFixture.NotReported($"v{number}"))]))
        };
        await live.AllowAsync(hubHost);
        live.Select(ImagePickerSource.DockerHub);
        live.Picker.LiveQuery = "nginx";
        await live.Picker.SearchAsync();

        for (var page = 2; page <= 10; page++)
            await live.Picker.ShowMoreAsync();

        Assert.Equal(1000, live.Picker.Live.Tags.Count);
        Assert.False(live.Picker.Live.CanShowMoreTags);
        Assert.Equal("This list ends here. To use another tag, look it up by its exact name.", live.Picker.Live.TagsNote);

        var failing = await LiveFixture.OpenAsync();
        failing.Mcr.OnSearch = (_, page, _) => page == 1
            ? Task.FromResult(LiveFixture.Repositories(true, "dotnet/aspnet"))
            : throw new RegistryLookupException(RegistryFailure.Offline);
        await failing.AllowAsync(mcrHost);
        failing.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        failing.Picker.LiveQuery = "dotnet";
        await failing.Picker.SearchAsync();

        await failing.Picker.ShowMoreAsync();

        Assert.Equal(["dotnet/aspnet"], failing.Picker.Live.Repositories.Select(row => row.Name));
        Assert.True(failing.Picker.Live.IsError);
        Assert.True(failing.Picker.Live.CanShowMoreRepositories);
        Assert.Equal("PodWin couldn't reach Microsoft Artifact Registry. Check your network connection, then try again.", failing.Picker.Live.Status);
    }

    [Fact]
    public async Task WhatARegistrySaysIsOneShortLineWithHiddenCharactersShownAsCodesAndNeverUsedAsAFormat()
    {
        var live = await LiveFixture.OpenAsync();
        var emoji = char.ConvertFromUtf32(0x1F600);
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(new RegistryPage<RegistryRepositoryResult>(
        [
            new("prometheus/one", "first line\nsecond line\u202Eevil {0} {99999} {"),
            new("prometheus/two", new string('a', 199) + emoji + emoji),
            new("prometheus/three", "   ")
        ], false));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";

        await live.Picker.SearchAsync();

        var rows = live.Picker.Live.Repositories;
        Assert.Equal("first line\\u000asecond line\\u202eevil {0} {99999} {", rows[0].Description);
        Assert.DoesNotContain('\n', rows[0].AccessibleName);
        Assert.Equal(200, rows[1].Description.EnumerateRunes().Count());
        Assert.False(char.IsHighSurrogate(rows[1].Description[^1]));
        Assert.Equal("", rows[2].Description);
        Assert.Equal("prometheus/three", rows[2].AccessibleName);
        Assert.Equal("Repositories found: 3.", live.Picker.Live.Status);
    }

    // One hidden character, with no space beside it, in each place where a registry's words are shown: a name, a description and
    // the accessible name that joins them. None of these may reach the screen as itself, and none may break the line.
    [Theory]
    [InlineData('\u0000')]
    [InlineData('\u0007')]
    [InlineData('\u001B')]
    [InlineData('\u007F')]
    [InlineData('\u0085')]
    [InlineData('\u2028')]
    [InlineData('\u2029')]
    [InlineData('\u200B')]
    [InlineData('\u200E')]
    [InlineData('\u202E')]
    [InlineData('\u2066')]
    [InlineData('\uFEFF')]
    [InlineData('\r')]
    [InlineData('\n')]
    [InlineData('\t')]
    [InlineData('\uD800')]
    public async Task AHiddenCharacterWithNoSpaceBesideItIsShownAsACodeInEveryTextOfARow(char hidden)
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(new RegistryPage<RegistryRepositoryResult>(
            [new($"prom{hidden}etheus/prometheus", $"a{hidden}b")], false));
        live.Quay.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported($"v{hidden}1")));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";

        await live.Picker.SearchAsync();
        var row = Assert.Single(live.Picker.Live.Repositories);
        await live.Picker.OpenRepositoryAsync(row);
        var tag = Assert.Single(live.Picker.Live.Tags);

        // A lone surrogate is not a character at all, so it shows as the replacement character. The others show as their codes.
        var shown = char.IsSurrogate(hidden) ? "\uFFFD" : $"\\u{(int)hidden:x4}";
        Assert.Equal($"a{shown}b", row.Description);
        Assert.Equal($"prom{shown}etheus/prometheus", row.Name);
        Assert.Equal($"prom{shown}etheus/prometheus, a{shown}b", row.AccessibleName);
        Assert.Equal($"v{shown}1", tag.Name);
        Assert.StartsWith($"v{shown}1, ", tag.AccessibleName, StringComparison.Ordinal);
        Assert.All(new[] { row.Name, row.Description, row.AccessibleName, tag.Name, tag.AccessibleName, live.Picker.Live.TagsHeading },
            text => Assert.DoesNotContain(text, character => char.IsControl(character) || char.IsSurrogate(character) ||
                character is '\u200B' or '\u200E' or '\u202E' or '\u2066' or '\uFEFF' or '\u2028' or '\u2029'));
    }

    [Fact]
    public async Task AnnouncementsComeOncePerEventAndNeverFromTypingOrSwitching()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus", "prometheus/alertmanager"));
        var announcements = new List<string>();
        live.Picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImagePickerViewModel.LiveAnnouncement))
                announcements.Add(live.Picker.LiveAnnouncement);
        };

        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        await live.Picker.SearchAsync();
        live.Picker.DeclineFirstUse();
        await live.Picker.SearchAsync();
        await live.Picker.AllowAndSearchAsync();

        // Asking again after Not now is a new event, so the notice is said again. Typing and switching say nothing.
        Assert.Equal(4, announcements.Count);
        Assert.All(announcements.Take(2), text =>
            Assert.StartsWith("Contact Quay.io? Quay.io (quay.io) receives the text that you search for", text, StringComparison.Ordinal));
        Assert.Equal(["Searching Quay.io…", "Repositories found: 2."], announcements.Skip(2));
    }

    [Fact]
    public async Task ThePersonPressingTheSameButtonAgainHearsTheSameWordsAgain()
    {
        var live = await LiveFixture.OpenAsync();
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        var announcements = new List<string>();
        live.Picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImagePickerViewModel.LiveAnnouncement))
                announcements.Add(live.Picker.LiveAnnouncement);
        };

        await live.Picker.SearchAsync();
        await live.Picker.SearchAsync();
        live.Picker.LiveQuery = "x";
        live.Picker.LiveQuery = "";

        Assert.Equal(["Enter the text to search for.", "Enter the text to search for."], announcements);
        Assert.Empty(live.Quay.Calls);
    }

    [Fact]
    public async Task ChoosingARegistryThatPolicyBlocksSaysWhyOnceEachTimeAndTheOtherChoicesSayNothing()
    {
        var live = await LiveFixture.OpenAsync(policyRegistry: FakePolicyRegistry.Allowing("mcr.microsoft.com", "docker.io"));
        var announcements = new List<string>();
        live.Picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImagePickerViewModel.LiveAnnouncement))
                announcements.Add(live.Picker.LiveAnnouncement);
        };

        live.Select(ImagePickerSource.MicrosoftArtifactRegistry);
        live.Select(ImagePickerSource.Quay);
        live.Select(ImagePickerSource.DirectReference);
        live.Select(ImagePickerSource.Quay);

        var reason = "Your organization blocks images from quay.io. Choose another option in From.";
        Assert.Equal([reason, reason], announcements);
        Assert.Empty(live.Quay.Calls);
    }

    // A registry's text is untrusted. A tag whose reference PodWin's own validator refuses is listed, and it can't be chosen: the
    // reference of the pull stays as it was, empty or typed, and the review stays as it was.
    public static TheoryData<string> TagsThatPodWinRefuses() =>
        new() { new string('t', 129), "-leading-dash", ".leading-dot", "plus+sign", "with space", "Ünïcode" };

    [Theory]
    [MemberData(nameof(TagsThatPodWinRefuses))]
    public async Task ATagThatThePullValidatorRefusesIsListedButNeverChosenAndTheReferenceStaysAsItWas(string tag)
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        live.Quay.OnTags = (_, _, _, _) => Task.FromResult(
            LiveFixture.Tags(false, LiveFixture.NotReported(tag), LiveFixture.NotReported("latest")));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        await live.Picker.SearchAsync();
        await live.Picker.OpenRepositoryAsync(live.Picker.Live.Repositories[0]);
        var refused = live.Picker.Live.Tags[0];
        var fine = live.Picker.Live.Tags[1];
        Assert.False(ImageReferenceValidator.IsValid(refused.Reference), "The tag of this test must be one that the validator refuses.");

        Assert.False(refused.CanChoose);
        Assert.False(live.Picker.ChooseTag(refused));

        Assert.Equal("", live.Pull.Reference);
        Assert.False(live.Picker.CanReview);
        Assert.Equal("Choose an image to continue.", live.Picker.ReviewReason);
        Assert.False(refused.IsChosen);
        Assert.Null(live.Pull.ChosenFacts);

        // A reference that the person typed before stays as it is as well.
        live.Pull.Reference = "alpine:latest";

        Assert.False(live.Picker.ChooseTag(refused));

        Assert.Equal("alpine:latest", live.Pull.Reference);
        Assert.Equal("alpine:latest", live.Picker.ReviewReference);
        Assert.True(live.Picker.CanReview);
        Assert.False(refused.IsChosen);

        // The row beside it is not affected: a refused tag is the only thing that can't be chosen.
        Assert.True(fine.CanChoose);
        Assert.True(live.Picker.ChooseTag(fine));
        Assert.Equal("quay.io/prometheus/prometheus:latest", live.Pull.Reference);
    }

    // The longest tag that the validator accepts is 128 characters, so the same row is chosen with it.
    [Fact]
    public async Task TheLongestTagThatThePullValidatorAcceptsIsChosen()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        live.Quay.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported(new string('t', 128))));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";
        await live.Picker.SearchAsync();
        await live.Picker.OpenRepositoryAsync(live.Picker.Live.Repositories[0]);
        var row = live.Picker.Live.Tags[0];

        Assert.True(ImageReferenceValidator.IsValid(row.Reference));
        Assert.True(row.CanChoose);
        Assert.True(live.Picker.ChooseTag(row));

        Assert.Equal($"quay.io/prometheus/prometheus:{new string('t', 128)}", live.Pull.Reference);
        Assert.True(row.IsChosen);
    }

    // What the window does for a key: it asks ImagePickerKeyboard, and carries out the answer. A key that is held down comes first
    // as a press and then as repeats, and the window passes that on.
    private static async Task PressEnterAsync(ImagePickerViewModel picker, ImagePickerKeyTarget target, bool isRepeat, ImagePickerRepositoryRow? row = null)
    {
        switch (ImagePickerKeyboard.Decide(target, ImagePickerKey.Enter, picker.Live.IsWorking, isRepeat: isRepeat))
        {
            case ImagePickerKeyAction.Search:
                await picker.SearchAsync();
                break;
            case ImagePickerKeyAction.OpenRepository:
                await picker.OpenRepositoryAsync(row!);
                break;
            case ImagePickerKeyAction.ApplyTagFilter:
                await picker.ApplyTagFilterAsync();
                break;
            case ImagePickerKeyAction.LookUpTag:
                await picker.LookUpTagAsync();
                break;
        }
    }

    private static async Task HoldEnterAsync(ImagePickerViewModel picker, ImagePickerKeyTarget target, ImagePickerRepositoryRow? row = null)
    {
        // About a second of a held key: the press, then the repeats.
        for (var keyEvent = 0; keyEvent < 30; keyEvent++)
            await PressEnterAsync(picker, target, isRepeat: keyEvent > 0, row);
    }

    [Fact]
    public async Task HoldingEnterInTheLookUpBoxOfDockerHubSendsTheRequestsOfOneLookUpAndNotOfEveryRepeat()
    {
        var live = await LiveFixture.OpenAsync();
        live.Hub.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        live.Hub.OnAllowance = _ => Task.FromResult(new DockerHubPullAllowance(100, 87, null));
        await live.AllowAsync(hubHost);
        live.Select(ImagePickerSource.DockerHub);
        live.Picker.LiveQuery = "nginx";

        await HoldEnterAsync(live.Picker, ImagePickerKeyTarget.LiveQuery);

        // One Look up reads the tags and the pull limit. A repeat would have cancelled it and sent both again.
        Assert.Equal(["tags:nginx::1", "allowance"], live.Hub.Calls);
        Assert.True(live.Picker.Live.ShowTags);
    }

    [Fact]
    public async Task HoldingEnterInEveryFieldAndRowOfTheRegistriesStartsEachLookupOnce()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        live.Quay.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(false, LiveFixture.NotReported("latest")));
        live.Quay.OnTag = (_, tag, _) => Task.FromResult(LiveFixture.NotReported(tag));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        var picker = live.Picker;
        picker.LiveQuery = "prom";

        await HoldEnterAsync(picker, ImagePickerKeyTarget.LiveQuery);
        Assert.Equal(["search:prom:1"], live.Quay.Calls);

        await HoldEnterAsync(picker, ImagePickerKeyTarget.RepositoryRow, picker.Live.Repositories[0]);
        Assert.Equal(["search:prom:1", "tags:prometheus/prometheus::1"], live.Quay.Calls);

        picker.TagFilter = "lat";
        await HoldEnterAsync(picker, ImagePickerKeyTarget.TagFilter);
        Assert.Equal("tags:prometheus/prometheus:lat:1", live.Quay.Calls[^1]);
        Assert.Equal(3, live.Quay.Calls.Count);

        picker.ExactTag = "latest";
        await HoldEnterAsync(picker, ImagePickerKeyTarget.ExactTag);
        Assert.Equal("tag:prometheus/prometheus:latest", live.Quay.Calls[^1]);
        Assert.Equal(4, live.Quay.Calls.Count);
    }

    // A person's second press is another action: after a held key is let go, the next press does its thing again.
    [Fact]
    public async Task APressAfterTheKeyWasLetGoIsAnotherActionAndSendsAnotherLookUp()
    {
        var live = await LiveFixture.OpenAsync();
        live.Quay.OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"));
        await live.AllowAsync(quayHost);
        live.Select(ImagePickerSource.Quay);
        live.Picker.LiveQuery = "prom";

        await HoldEnterAsync(live.Picker, ImagePickerKeyTarget.LiveQuery);
        await HoldEnterAsync(live.Picker, ImagePickerKeyTarget.LiveQuery);

        Assert.Equal(["search:prom:1", "search:prom:1"], live.Quay.Calls);
    }

    // The window asks the decision for Escape, wherever the focus is, and carries out the answer. The dialog closes when the answer
    // is that nothing was stopped, and a repeat of a held key is taken.
    [Fact]
    public async Task TheFirstEscapeStopsARunningLookupFromAnyPartOfTheDialogAndOnlyTheNextOneClosesTheDialog()
    {
        foreach (var target in Enum.GetValues<ImagePickerKeyTarget>())
        {
            var live = await LiveFixture.OpenAsync();
            var answer = new TaskCompletionSource<RegistryPage<RegistryRepositoryResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
            live.Quay.OnSearch = (_, _, token) => answer.Task.WaitAsync(token);
            await live.AllowAsync(quayHost);
            live.Select(ImagePickerSource.Quay);
            live.Picker.LiveQuery = "prom";
            var running = live.Picker.SearchAsync();
            Assert.True(live.Picker.Live.IsWorking, target.ToString());
            var closed = 0;

            void PressEscape(bool isRepeat)
            {
                switch (ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, live.Picker.Live.IsWorking, isRepeat: isRepeat))
                {
                    case ImagePickerKeyAction.CancelLookup:
                        live.Picker.CancelLookup();
                        break;
                    case ImagePickerKeyAction.Swallow:
                        break;
                    default:
                        closed++;
                        break;
                }
            }

            PressEscape(isRepeat: false);

            Assert.False(live.Picker.Live.IsWorking, target.ToString());
            Assert.Equal(0, closed);
            Assert.Equal("Canceled. PodWin stopped waiting for Quay.io.", live.Picker.Live.Status);

            // The key is still down: its repeats close nothing.
            for (var repeat = 0; repeat < 10; repeat++)
                PressEscape(isRepeat: true);
            Assert.Equal(0, closed);

            // The key went up, and the person pressed it again: this Escape is the dialog's, and the dialog closes.
            PressEscape(isRepeat: false);
            Assert.Equal(1, closed);
            await running;
            Assert.Equal(["search:prom:1"], live.Quay.Calls);
        }
    }
}
