namespace PodWin.Core.RegistryLookup;

/// <summary>
/// The three registry lookups with one HTTP policy and one in-memory cache between them. Creating this makes no request.
/// PodWin may call a lookup only after the person chose a live search or lookup and saw the first-use notice.
/// </summary>
public sealed class RegistryLookups : IDisposable
{
    /// <summary>The most items that any lookup returns.</summary>
    public const int MaximumResults = 100;

    private readonly RegistryHttp http;

    public RegistryLookups(TimeProvider? timeProvider = null) : this(null, timeProvider)
    {
    }

    // Tests replace the transport. The policy still applies to every request.
    internal RegistryLookups(HttpMessageHandler? handler, TimeProvider? timeProvider)
    {
        var time = timeProvider ?? TimeProvider.System;
        http = new RegistryHttp(handler, time);
        var cache = new RegistryCache(time);
        Mcr = new McrRegistry(http, cache);
        DockerHub = new DockerHubRegistry(http, cache);
        Quay = new QuayRegistry(http, cache);
    }

    public IMcrRegistry Mcr { get; }
    public IDockerHubRegistry DockerHub { get; }
    public IQuayRegistry Quay { get; }

    public void Dispose() => http.Dispose();
}
