using System.Buffers;
using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Headers;

namespace PodWin.Core.RegistryLookup;

internal sealed record RegistryResponse(ReadOnlyMemory<byte> Body, ImmutableDictionary<string, string> Headers);

/// <summary>
/// The one HTTP policy of every registry lookup: HTTPS to a fixed list of exact hosts, no redirects, no cookies, no saved
/// credentials, the fixed user agent <c>PodWin</c>, 15 seconds in total for one action, at most 4 MB per response read as a
/// stream, and no automatic retry. Failures are typed and never carry response text.
/// </summary>
internal sealed class RegistryHttp : IDisposable
{
    public const string UserAgent = "PodWin";
    public const int MaximumResponseBytes = 4 * 1024 * 1024;
    public const int MaximumJsonDepth = 16;
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(15);

    // A registry that asks for more than a day is not giving a time to try again that anyone can plan on, so the time is
    // unknown. A bound also keeps a huge value from becoming a date that no calendar shows.
    public static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromHours(24);

    public static readonly ImmutableArray<string> Hosts =
        ["mcr.microsoft.com", "hub.docker.com", "auth.docker.io", "registry-1.docker.io", "quay.io"];

    // Only the anonymous Docker Hub pull-limit check carries a bearer token, and only to this host.
    private const string bearerHost = "registry-1.docker.io";

    private readonly HttpClient client;

    public RegistryHttp(HttpMessageHandler? handler, TimeProvider time)
    {
        Time = time;
        client = new HttpClient(new PolicyHandler(handler ?? CreateHandler()), disposeHandler: true)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan
        };
    }

    public TimeProvider Time { get; }

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        MaxResponseHeadersLength = 16
    };

    /// <summary>Runs one action of the person. All requests of the action share the 15 seconds.</summary>
    public async Task<T> RunAsync<T>(Func<RegistryRequestScope, Task<T>> action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(Deadline, Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            return await action(new RegistryRequestScope(this, linked.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new RegistryLookupException(RegistryFailure.TimedOut);
        }
    }

    internal async Task<RegistryResponse> SendAsync(
        HttpMethod method, Uri uri, string? accept, string? bearerToken, string[] headerNames, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, uri);
        if (accept is not null)
            request.Headers.TryAddWithoutValidation("Accept", accept);
        if (bearerToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw Map(exception);
        }

        using (response)
        {
            ThrowForStatus(response);
            var body = await ReadBodyAsync(response.Content, cancellationToken).ConfigureAwait(false);
            var headers = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in headerNames)
            {
                if (response.Headers.TryGetValues(name, out var values) && values.FirstOrDefault() is { } value)
                    headers[name] = value;
            }
            return new RegistryResponse(body, headers.ToImmutable());
        }
    }

    public void Dispose() => client.Dispose();

    private void ThrowForStatus(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        if (status is >= 200 and < 300)
            return;
        throw status switch
        {
            >= 300 and < 400 => new RegistryLookupException(RegistryFailure.Redirected),
            429 => new RegistryLookupException(RegistryFailure.RateLimited, RetryAfter(response)),
            404 => new RegistryLookupException(RegistryFailure.NotFound),
            _ => new RegistryLookupException(RegistryFailure.Refused)
        };
    }

    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? wait = header?.Delta;
        if (wait is null && header?.Date is { } date)
            wait = date - Time.GetUtcNow();
        if (wait is not { } value || value > MaximumRetryAfter)
            return null;
        return value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    private static async Task<byte[]> ReadBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is > MaximumResponseBytes)
            throw new RegistryLookupException(RegistryFailure.TooLarge);
        var chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var body = new MemoryStream();
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (body.Length + read > MaximumResponseBytes)
                    throw new RegistryLookupException(RegistryFailure.TooLarge);
                body.Write(chunk, 0, read);
            }
            return body.ToArray();
        }
        catch (HttpRequestException exception)
        {
            throw Map(exception);
        }
        catch (HttpIOException exception)
        {
            throw new RegistryLookupException(exception.HttpRequestError is HttpRequestError.ResponseEnded
                or HttpRequestError.InvalidResponse or HttpRequestError.HttpProtocolError
                ? RegistryFailure.Malformed
                : RegistryFailure.Offline);
        }
        catch (IOException)
        {
            throw new RegistryLookupException(RegistryFailure.Offline);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static RegistryLookupException Map(HttpRequestException exception) => new(exception.HttpRequestError switch
    {
        HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.Unknown => RegistryFailure.Offline,
        HttpRequestError.InvalidResponse or HttpRequestError.ResponseEnded or HttpRequestError.HttpProtocolError => RegistryFailure.Malformed,
        _ => RegistryFailure.Refused
    });

    internal sealed class PolicyHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Verify(request);
            request.Headers.UserAgent.Clear();
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, null));
            return base.SendAsync(request, cancellationToken);
        }

        private static void Verify(HttpRequestMessage request)
        {
            var uri = request.RequestUri;
            var allowed =
                uri is { IsAbsoluteUri: true } &&
                uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
                Hosts.Contains(uri.Host, StringComparer.Ordinal) &&
                (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head) &&
                (request.Headers.Authorization is null || uri.Host == bearerHost) &&
                !request.Headers.Contains("Cookie");
            if (!allowed)
                throw new InvalidOperationException("The request is outside the registry request policy.");
        }
    }
}

/// <summary>The requests of one action, sharing its deadline and cancellation.</summary>
internal sealed class RegistryRequestScope
{
    private readonly RegistryHttp http;
    private readonly CancellationToken cancellationToken;

    internal RegistryRequestScope(RegistryHttp http, CancellationToken cancellationToken)
    {
        this.http = http;
        this.cancellationToken = cancellationToken;
    }

    public TimeProvider Time => http.Time;

    /// <summary>Reads only the named response headers; any other header is never looked at.</summary>
    public Task<RegistryResponse> GetAsync(Uri uri, string accept, params string[] headerNames) =>
        http.SendAsync(HttpMethod.Get, uri, accept, null, headerNames, cancellationToken);

    public Task<RegistryResponse> HeadAsync(Uri uri, string bearerToken, params string[] headerNames) =>
        http.SendAsync(HttpMethod.Head, uri, null, bearerToken, headerNames, cancellationToken);
}
