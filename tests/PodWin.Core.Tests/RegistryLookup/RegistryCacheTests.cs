using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

public sealed class RegistryCacheTests
{
    private static readonly DateTimeOffset start = new(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AValueIsKeptForFiveMinutesAndNotOneTickLonger()
    {
        var clock = new ManualTimeProvider(start);
        var cache = new RegistryCache(clock);
        var calls = 0;
        Task<string> Create() => Task.FromResult($"value {++calls}");

        Assert.Equal("value 1", await cache.GetOrAddAsync("key", Create));
        clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.Equal("value 1", await cache.GetOrAddAsync("key", Create));
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal("value 2", await cache.GetOrAddAsync("key", Create));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task AFailureIsNeverKeptSoTheNextCallAsksAgain()
    {
        var cache = new RegistryCache(new ManualTimeProvider(start));
        var calls = 0;
        Task<string> Fails()
        {
            calls++;
            return Task.FromException<string>(new RegistryLookupException(RegistryFailure.Offline));
        }

        await Assert.ThrowsAsync<RegistryLookupException>(() => cache.GetOrAddAsync("key", Fails));
        await Assert.ThrowsAsync<RegistryLookupException>(() => cache.GetOrAddAsync("key", Fails));

        Assert.Equal(2, calls);
        Assert.Equal("fine", await cache.GetOrAddAsync("key", () => Task.FromResult("fine")));
    }

    [Fact]
    public async Task NeverMoreThanSixtyFourValuesAreKeptAndTheOldestGoesFirst()
    {
        var clock = new ManualTimeProvider(start);
        var cache = new RegistryCache(clock);
        var calls = 0;
        Task<string> Create() => Task.FromResult($"value {++calls}");
        for (var i = 0; i < RegistryCache.Capacity; i++)
        {
            await cache.GetOrAddAsync($"key {i}", Create);
            clock.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(64, calls);

        await cache.GetOrAddAsync("one more", Create);
        Assert.Equal(65, calls);
        await cache.GetOrAddAsync("key 1", Create);
        Assert.Equal(65, calls);
        await cache.GetOrAddAsync("key 0", Create);
        Assert.Equal(66, calls);
    }

    [Fact]
    public async Task ALookupThatWasAskedTwiceReachedTheRegistryOnceUntilTheCacheExpired()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/repository/prometheus/prometheus/tag/?limit=100&page=1&onlyActiveTags=true", """{"tags":[{"name":"latest"}]}""");

        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromMinutes(4));
        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None);
        Assert.Single(fixture.Handler.Requests);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None);
        Assert.Equal(2, fixture.Handler.Requests.Count);
    }

    // The page and the filter text are part of what was asked, so another page or another text is another lookup.
    [Fact]
    public async Task AnotherPageOrAnotherFilterTextIsAnotherLookup()
    {
        using var fixture = new LookupFixture();
        const string tagsUrl = "https://quay.io/api/v1/repository/prometheus/prometheus/tag/?limit=100&page=";
        fixture.Handler.OnJson(tagsUrl + "1&onlyActiveTags=true", """{"tags":[{"name":"latest"}]}""");
        fixture.Handler.OnJson(tagsUrl + "2&onlyActiveTags=true", """{"tags":[{"name":"v1"}]}""");
        fixture.Handler.OnJson(tagsUrl + "1&onlyActiveTags=true&filter_tag_name=like%3Av", """{"tags":[{"name":"v2"}]}""");

        var first = await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None);
        var second = await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 2, CancellationToken.None);
        var filtered = await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", "v", 1, CancellationToken.None);
        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", " v ", 1, CancellationToken.None);
        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", "", 1, CancellationToken.None);

        Assert.Equal(["latest"], first.Items.Select(tag => tag.Name));
        Assert.Equal(["v1"], second.Items.Select(tag => tag.Name));
        Assert.Equal(["v2"], filtered.Items.Select(tag => tag.Name));
        Assert.Equal(3, fixture.Handler.Requests.Count);
    }
}
