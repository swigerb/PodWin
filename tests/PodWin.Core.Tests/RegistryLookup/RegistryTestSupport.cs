using System.Net;
using System.Text;
using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

internal sealed record RecordedRequest(
    HttpMethod Method, Uri Uri, string? UserAgent, string? Accept, string? Authorization, bool HasCookie, string[] HeaderNames);

/// <summary>
/// Answers only the requests that a test scripted, by exact address. Any other request fails the test, so a test proves
/// that a lookup asked for nothing more.
/// </summary>
internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly List<(string Url, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer)> routes = [];

    public List<RecordedRequest> Requests { get; } = [];

    public int Count(string url) => Requests.Count(request => request.Uri.AbsoluteUri == url);

    public ScriptedHandler On(string url, Func<HttpResponseMessage> answer)
    {
        routes.Add((url, (_, _) => Task.FromResult(answer())));
        return this;
    }

    public ScriptedHandler On(string url, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer)
    {
        routes.Add((url, answer));
        return this;
    }

    public ScriptedHandler OnJson(string url, string json, params (string Name, string Value)[] headers) =>
        On(url, () => Replies.Json(json, HttpStatusCode.OK, headers));

    /// <summary>Waits for the test to cancel the request, as a registry that never answers.</summary>
    public ScriptedHandler OnSilence(string url, TaskCompletionSource? arrived = null) =>
        On(url, async (_, cancellationToken) =>
        {
            arrived?.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException();
        });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.UserAgent.ToString(),
            request.Headers.TryGetValues("Accept", out var accept) ? string.Join(", ", accept) : null,
            request.Headers.Authorization?.ToString(),
            request.Headers.Contains("Cookie"),
            [.. request.Headers.Select(header => header.Key)]));
        var route = routes.FirstOrDefault(candidate => candidate.Url == request.RequestUri!.AbsoluteUri);
        if (route.Answer is null)
            Assert.Fail($"Unexpected request: {request.Method} {request.RequestUri}");
        return await route.Answer(request, cancellationToken);
    }
}

internal static class Replies
{
    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        foreach (var (name, value) in headers)
            response.Headers.TryAddWithoutValidation(name, value);
        return response;
    }

    public static HttpResponseMessage Status(HttpStatusCode status, params (string Name, string Value)[] headers) =>
        Json("response text that must not reach an error message", status, headers);
}

/// <summary>A clock that moves only when the test says so. Its timers fire when the clock passes them.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly List<ManualTimer> timers = [];
    private DateTimeOffset now = start;

    public override DateTimeOffset GetUtcNow() => now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(callback, state, dueTime == Timeout.InfiniteTimeSpan ? null : now + dueTime);
        lock (timers)
            timers.Add(timer);
        return timer;
    }

    public void Advance(TimeSpan amount)
    {
        ManualTimer[] due;
        lock (timers)
        {
            now += amount;
            due = [.. timers.Where(timer => timer.Due <= now)];
            foreach (var timer in due)
                timers.Remove(timer);
        }
        foreach (var timer in due)
            timer.Fire();
    }

    private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset? due) : ITimer
    {
        public DateTimeOffset? Due { get; private set; } = due;

        public void Fire()
        {
            if (Due is not null)
                callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => Due = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>One set of lookups on a scripted transport and a manual clock.</summary>
internal sealed class LookupFixture : IDisposable
{
    public ScriptedHandler Handler { get; } = new();
    public ManualTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 23, 5, 0, 0, TimeSpan.Zero));
    public RegistryLookups Lookups { get; }

    public LookupFixture() => Lookups = new RegistryLookups(Handler, Clock);

    public void Dispose() => Lookups.Dispose();

    /// <summary>Waits until the silent registry has been asked, or shows why the action failed before that.</summary>
    public static async Task WaitUntilAskedAsync(TaskCompletionSource arrived, Task action)
    {
        if (await Task.WhenAny(arrived.Task, action) == action)
        {
            await action;
            Assert.Fail("The action ended before the registry was asked.");
        }
    }
}

/// <summary>A body that reports a length and fails the test when anyone reads it.</summary>
internal sealed class UnreadableContent : HttpContent
{
    public UnreadableContent(long length) => Headers.ContentLength = length;

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        Assert.Fail("The body must not be read.");
        return Task.CompletedTask;
    }

    protected override bool TryComputeLength(out long length)
    {
        length = Headers.ContentLength ?? 0;
        return true;
    }
}

/// <summary>A body without a length that is produced only as it is read.</summary>
internal sealed class StreamingContent(Stream stream) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream target, TransportContext? context)
    {
        Assert.Fail("The body must be read as a stream, not copied.");
        return Task.CompletedTask;
    }

    protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(stream);

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

/// <summary>Spaces without end, up to a hard stop, counting what was read.</summary>
internal sealed class EndlessStream : Stream
{
    private const long hardStop = 64L * 1024 * 1024;

    public long BytesRead { get; private set; }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var count = (int)Math.Min(buffer.Length, hardStop - BytesRead);
        buffer[..count].Fill((byte)' ');
        BytesRead += count;
        return count;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
