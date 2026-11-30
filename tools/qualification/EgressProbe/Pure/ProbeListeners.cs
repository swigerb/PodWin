namespace PodWin.Qualification.EgressProbe;

internal sealed record ProbeListenerEndpoint(string AddressClass, int Port)
{
    public string Key => $"{AddressClass}:{Port}";
}

internal sealed record ProbeListenerSnapshot(bool Acquired, IReadOnlyList<ProbeListenerEndpoint> Endpoints)
{
    public bool IsValid => Acquired && Endpoints.Count != 0;
}

internal sealed record ProbeListenerDiff(
    bool Measured, int EndpointCountDelta, int AddedEndpointCount, IReadOnlyList<int> NewPorts);

internal static class ProbeListeners
{
    public static ProbeListenerDiff Diff(
        ProbeListenerSnapshot before, ProbeListenerSnapshot after)
    {
        HashSet<string> oldKeys = before.Endpoints.Select(item => item.Key).ToHashSet(
            StringComparer.Ordinal);
        HashSet<int> oldPorts = before.Endpoints.Select(item => item.Port).ToHashSet();
        return new(
            before.IsValid && after.IsValid && !ReferenceEquals(before, after),
            after.Endpoints.Count - before.Endpoints.Count,
            after.Endpoints.Count(item => !oldKeys.Contains(item.Key)),
            after.Endpoints.Where(item => !oldPorts.Contains(item.Port))
                .Select(item => item.Port)
                .Distinct()
                .Order()
                .ToArray());
    }
}
