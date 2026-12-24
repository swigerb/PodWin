using System.Net;
using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

public sealed class RegistryHttpPolicyTests
{
    private const string catalogUrl = "https://mcr.microsoft.com/v2/_catalog";
    private const string catalog = """{"repositories":["dotnet/aspnet","dotnet/sdk"]}""";
    private const string limit = "response text that must not reach an error message";
    private const string tokenUrl = "https://auth.docker.io/token?service=registry.docker.io&scope=repository:ratelimitpreview/test:pull";
    private const string previewUrl = "https://registry-1.docker.io/v2/ratelimitpreview/test/manifests/latest";

    private static readonly HttpMethod[] unsafeMethods =
        [HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch, HttpMethod.Options, HttpMethod.Trace];

    [Fact]
    public async Task EveryRequestIsAGetOverHttpsWithTheFixedUserAgentAndNothingElseThatIdentifiesThePc()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => Replies.Json(catalog, HttpStatusCode.OK, ("Set-Cookie", "session=abc")));

        await fixture.Lookups.Mcr.SearchAsync("dotnet", 1, CancellationToken.None);

        var request = Assert.Single(fixture.Handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https", request.Uri.Scheme);
        Assert.Equal("PodWin", request.UserAgent);
        Assert.False(request.HasCookie);
        Assert.Null(request.Authorization);
        Assert.Equal(["Accept", "User-Agent"], request.HeaderNames.Order());
    }

    [Theory]
    [InlineData("http://mcr.microsoft.com/v2/_catalog")]
    [InlineData("https://example.com/v2/_catalog")]
    [InlineData("https://mcr.microsoft.com.example.com/v2/_catalog")]
    [InlineData("https://mcr.microsoft.com:8443/v2/_catalog")]
    [InlineData("https://user@mcr.microsoft.com/v2/_catalog")]
    [InlineData("https://mcr.microsoft.com/v2/_catalog#fragment")]
    [InlineData("ftp://mcr.microsoft.com/v2/_catalog")]
    public async Task ARequestOutsideThePolicyIsNeverSent(string url)
    {
        var handler = new ScriptedHandler();
        using var http = new RegistryHttp(handler, TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            http.RunAsync(scope => scope.GetAsync(new Uri(url), "application/json"), CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("https://quay.io/api/v1/")]
    [InlineData("https://hub.docker.com/v2/")]
    [InlineData("https://auth.docker.io/token")]
    public async Task ACredentialGoesOnlyToTheDockerRegistryHost(string url)
    {
        var handler = new ScriptedHandler();
        using var http = new RegistryHttp(handler, TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            http.RunAsync(scope => scope.HeadAsync(new Uri(url), "token"), CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task OnlyGetAndHeadAreSent()
    {
        var inner = new ScriptedHandler();
        using var invoker = new HttpMessageInvoker(new RegistryHttp.PolicyHandler(inner));

        foreach (var method in unsafeMethods)
        {
            using var request = new HttpRequestMessage(method, catalogUrl);
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, CancellationToken.None));
        }

        Assert.Empty(inner.Requests);
    }

    [Fact]
    public async Task NoRequestIsSentWithACookie()
    {
        var inner = new ScriptedHandler();
        using var invoker = new HttpMessageInvoker(new RegistryHttp.PolicyHandler(inner));
        using var request = new HttpRequestMessage(HttpMethod.Get, catalogUrl);
        request.Headers.TryAddWithoutValidation("Cookie", "session=abc");

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, CancellationToken.None));

        Assert.Empty(inner.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.SeeOther)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public async Task ARedirectIsNotFollowed(HttpStatusCode status)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => Replies.Status(status, ("Location", "https://mcr.microsoft.com/elsewhere")));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.Redirected, failure.Failure);
        Assert.Single(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, RegistryFailure.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, RegistryFailure.Refused)]
    [InlineData(HttpStatusCode.Forbidden, RegistryFailure.Refused)]
    [InlineData(HttpStatusCode.BadRequest, RegistryFailure.Refused)]
    [InlineData(HttpStatusCode.InternalServerError, RegistryFailure.Refused)]
    [InlineData(HttpStatusCode.ServiceUnavailable, RegistryFailure.Refused)]
    [InlineData(HttpStatusCode.TooManyRequests, RegistryFailure.RateLimited)]
    public async Task EachStatusIsATypedFailureAndNeverAnEmptyResult(HttpStatusCode status, RegistryFailure expected)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => Replies.Status(status));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(expected, failure.Failure);
    }

    [Theory]
    [InlineData("120", 120.0)]
    [InlineData("0", 0.0)]
    [InlineData("Wed, 23 Dec 2026 05:01:30 GMT", 90.0)]
    [InlineData("Wed, 23 Dec 2026 04:00:00 GMT", 0.0)]
    [InlineData("soon", null)]
    [InlineData(null, null)]
    // A wait of up to 24 hours is given. Anything above counts as unknown, and so does a value that would be years.
    [InlineData("86400", 86400.0)]
    [InlineData("86401", null)]
    [InlineData("2147483647", null)]
    [InlineData("Thu, 24 Dec 2026 05:00:00 GMT", 86400.0)]
    [InlineData("Thu, 24 Dec 2026 05:00:01 GMT", null)]
    [InlineData("Fri, 31 Dec 9999 23:59:59 GMT", null)]
    public async Task ARateLimitedReplyCarriesTheTimeToTryAgainWhenItIsGiven(string? header, double? seconds)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => header is null
            ? Replies.Status(HttpStatusCode.TooManyRequests)
            : Replies.Status(HttpStatusCode.TooManyRequests, ("Retry-After", header)));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.RateLimited, failure.Failure);
        Assert.Equal(seconds is { } value ? TimeSpan.FromSeconds(value) : (TimeSpan?)null, failure.RetryAfter);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task NothingIsRetriedAutomatically(HttpStatusCode status)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => Replies.Status(status, ("Retry-After", "1")));

        await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Single(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, RegistryFailure.Offline)]
    [InlineData(HttpRequestError.NameResolutionError, RegistryFailure.Offline)]
    [InlineData(HttpRequestError.Unknown, RegistryFailure.Offline)]
    [InlineData(HttpRequestError.SecureConnectionError, RegistryFailure.Refused)]
    [InlineData(HttpRequestError.ProxyTunnelError, RegistryFailure.Refused)]
    [InlineData(HttpRequestError.InvalidResponse, RegistryFailure.Malformed)]
    [InlineData(HttpRequestError.ResponseEnded, RegistryFailure.Malformed)]
    public async Task ATransportFailureIsTypedAndNotRetried(HttpRequestError error, RegistryFailure expected)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException(error, "no way")));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(expected, failure.Failure);
        Assert.Single(fixture.Handler.Requests);
    }

    [Fact]
    public async Task AResponseWhoseLengthIsOverTheLimitIsRefusedBeforeItIsRead()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnreadableContent(RegistryHttp.MaximumResponseBytes + 1) });

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.TooLarge, failure.Failure);
    }

    [Fact]
    public async Task AResponseWithoutALengthIsReadAsAStreamAndStopsAtTheLimit()
    {
        using var fixture = new LookupFixture();
        var stream = new EndlessStream();
        fixture.Handler.On(catalogUrl, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamingContent(stream) });

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.TooLarge, failure.Failure);
        Assert.InRange(stream.BytesRead, RegistryHttp.MaximumResponseBytes + 1, RegistryHttp.MaximumResponseBytes + 64 * 1024);
    }

    [Fact]
    public async Task AResponseOfExactlyTheLimitIsAcceptedAsASize()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(catalogUrl, () => Replies.Json(new string(' ', RegistryHttp.MaximumResponseBytes)));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        // It is a valid size and no valid JSON.
        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Theory]
    [InlineData(15, true)]
    [InlineData(16, false)]
    public async Task JsonNestedDeeperThanTheBoundIsMalformed(int extraDepth, bool accepted)
    {
        using var fixture = new LookupFixture();
        var nested = new string('[', extraDepth) + new string(']', extraDepth);
        fixture.Handler.OnJson(catalogUrl, $$"""{"repositories":["dotnet/sdk"],"deep":{{nested}}}""");

        var search = fixture.Lookups.Mcr.SearchAsync("dotnet", 1, CancellationToken.None);

        if (accepted)
            Assert.Single((await search).Items);
        else
            Assert.Equal(RegistryFailure.Malformed, (await Assert.ThrowsAsync<RegistryLookupException>(() => search)).Failure);
    }

    [Fact]
    public async Task AnActionHasFifteenSecondsInTotalAndTimesOutAtThatTime()
    {
        using var fixture = new LookupFixture();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Handler.OnSilence(catalogUrl, arrived);

        var search = fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None);
        await LookupFixture.WaitUntilAskedAsync(arrived, search);
        fixture.Clock.Advance(TimeSpan.FromSeconds(14.9));
        await Task.Delay(50);
        Assert.False(search.IsCompleted);
        fixture.Clock.Advance(TimeSpan.FromSeconds(0.1));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => search.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(RegistryFailure.TimedOut, failure.Failure);
    }

    [Fact]
    public async Task TheRequestsOfOneActionShareTheFifteenSeconds()
    {
        using var fixture = new LookupFixture();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Handler.On(tokenUrl, () =>
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(10));
            return Replies.Json("""{"token":"abc.def"}""");
        });
        fixture.Handler.OnSilence(previewUrl, arrived);

        var allowance = fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None);
        await LookupFixture.WaitUntilAskedAsync(arrived, allowance);
        fixture.Clock.Advance(TimeSpan.FromSeconds(4.9));
        await Task.Delay(50);
        Assert.False(allowance.IsCompleted);
        fixture.Clock.Advance(TimeSpan.FromSeconds(0.1));

        Assert.Equal(
            RegistryFailure.TimedOut,
            (await Assert.ThrowsAsync<RegistryLookupException>(() => allowance.WaitAsync(TimeSpan.FromSeconds(10)))).Failure);
    }

    [Fact]
    public async Task CancellationStaysAnOperationCanceledExceptionAndSendsNothingWhenItCameFirst()
    {
        using var fixture = new LookupFixture();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Lookups.Mcr.SearchAsync("a", 1, new CancellationToken(true)));

        Assert.IsNotType<RegistryLookupException>(failure);
        Assert.Empty(fixture.Handler.Requests);
    }

    [Fact]
    public async Task CancelingARunningLookupIsCancellationAndNotATimeout()
    {
        using var fixture = new LookupFixture();
        using var cancellation = new CancellationTokenSource();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Handler.OnSilence(catalogUrl, arrived);

        var search = fixture.Lookups.Mcr.SearchAsync("a", 1, cancellation.Token);
        await LookupFixture.WaitUntilAskedAsync(arrived, search);
        await cancellation.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsNotType<RegistryLookupException>(failure);
    }

    [Fact]
    public void TheRealTransportDoesNotFollowRedirectsStoreCookiesOrUseCredentials()
    {
        using var handler = RegistryHttp.CreateHandler();

        Assert.Multiple(
            () => Assert.False(handler.AllowAutoRedirect),
            () => Assert.False(handler.UseCookies),
            () => Assert.Null(handler.Credentials),
            () => Assert.Null(handler.DefaultProxyCredentials),
            () => Assert.False(handler.PreAuthenticate));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "ignored")]
    [InlineData(HttpStatusCode.OK, "not json, with a secret body")]
    public async Task NoMessageHoldsAWordOfTheResponseOrOfWhatThePersonTyped(HttpStatusCode status, string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On("https://quay.io/api/v1/find/repositories?query=my-private-query&page=1", () => Replies.Json(body + limit, status));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.SearchAsync("my-private-query", 1, CancellationToken.None));

        foreach (var text in new[] { failure.Message, failure.ToString() })
        {
            Assert.DoesNotContain("secret body", text, StringComparison.Ordinal);
            Assert.DoesNotContain(limit, text, StringComparison.Ordinal);
            Assert.DoesNotContain("my-private-query", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task InputThatCannotBeSentIsRefusedWithoutAMessageThatRepeatsIt()
    {
        using var fixture = new LookupFixture();

        var failure = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Quay.SearchAsync("bad\u0001text", 1, CancellationToken.None));

        Assert.DoesNotContain("bad", failure.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.Handler.Requests);
    }
}
