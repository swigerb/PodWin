using System.Text.Json;

namespace PodWin.Core;

public static partial class WslcJson
{
    private static readonly JsonSerializerOptions inspectOptions = new()
    {
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    public static IReadOnlyList<VolumeSummary> ParseVolumes(string output)
    {
        const string failure = "WSLc returned an invalid volume list contract; no partial result was applied.";
        try
        {
            return ReadLines(output, row =>
            {
                var volume = row.Deserialize<VolumeSummary>(inspectOptions)!;
                if (!ValidVolumeIdentity(volume.Name, volume.Driver, volume.Scope))
                    throw new FormatException(failure);
                return volume;
            });
        }
        catch (JsonException)
        {
            throw new FormatException(failure);
        }
    }

    public static VolumeInspect ParseVolumeInspect(string output)
    {
        const string failure = "WSLc returned an invalid volume inspect contract; exactly one target is required.";
        var volume = ParseSingleInspect<VolumeInspect>(output, failure);
        if (!ValidVolumeIdentity(volume.Name, volume.Driver, volume.Scope) ||
            HasNullValues(volume.Options) || HasNullValues(volume.Labels) || HasNullValues(volume.Status))
            throw new FormatException(failure);
        return volume;
    }

    private static bool ValidVolumeIdentity(string name, string driver, string scope) =>
        !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(driver) && !string.IsNullOrWhiteSpace(scope);

    public static ImageInspect ParseImageInspect(string output)
    {
        const string failure = "WSLc returned an invalid image inspect contract; exactly one target is required.";
        var image = ParseSingleInspect<ImageInspect>(output, failure);
        if (string.IsNullOrWhiteSpace(image.Id) || image.Size < 0 ||
            HasNull(image.RepoTags) || HasNull(image.RepoDigests) || HasNullValues(image.Metadata) ||
            HasNull(image.RootFS?.Layers))
            throw new FormatException(failure);
        if (image.Config is { } config &&
            (HasNull(config.Cmd) || HasNull(config.Entrypoint) || HasNull(config.Env) ||
             HasNullValues(config.Labels) || InvalidObjects(config.ExposedPorts) || InvalidObjects(config.Volumes)))
            throw new FormatException(failure);
        return image;
    }

    public static ContainerInspect ParseContainerInspect(string output)
    {
        const string failure = "WSLc returned an invalid container inspect contract; exactly one target is required.";
        return ValidateContainerInspect(ParseSingleInspect<ContainerInspect>(output, failure), failure);
    }

    public static IReadOnlyList<ContainerInspect> ParseContainerInspectBatch(string output, IReadOnlyList<string> requestedIds) =>
        ParseInspectBatch<ContainerInspect>(output, requestedIds, static container => container.Id,
            ValidateContainerInspect,
            "WSLc returned an invalid container inspect contract; every requested target must be returned exactly once.");

    private static ContainerInspect ValidateContainerInspect(ContainerInspect container, string failure)
    {
        if (string.IsNullOrWhiteSpace(container.Id) || string.IsNullOrWhiteSpace(container.Name) ||
            container.SizeRw < 0 || container.SizeRootFs < 0 ||
            HasNullValues(container.Labels) || HasNull(container.Mounts) ||
            container.Ports.Values.Any(bindings => bindings is null || HasNull(bindings)) ||
            HasNull(container.HostConfig.Ulimits) ||
            HasNull(container.HostConfig.CapAdd) || HasNull(container.HostConfig.CapDrop) ||
            HasNull(container.Config.Env) || HasNull(container.Config.Cmd) || HasNull(container.Config.Entrypoint) ||
            HasNullValues(container.Config.Labels) || HasNull(container.Config.Healthcheck?.Test) ||
            HasNull(container.State.Health?.Log) ||
            container.NetworkSettings.Networks.Values.Any(endpoint =>
                endpoint is null || HasNull(endpoint.Aliases) || HasNull(endpoint.Links) ||
                HasNullValues(endpoint.DriverOpts) || HasNull(endpoint.IPAMConfig?.LinkLocalIPs)))
            throw new FormatException(failure);
        return container;
    }

    private static T ParseSingleInspect<T>(string output, string failure) where T : class
    {
        try
        {
            var results = JsonSerializer.Deserialize<T[]>(output, inspectOptions);
            if (results is not { Length: 1 } || results[0] is not { } result)
                throw new FormatException(failure);
            return result;
        }
        catch (JsonException)
        {
            // Serializer diagnostics can contain untrusted property names or payload fragments.
            throw new FormatException(failure);
        }
    }

    private static T[] ParseInspectBatch<T>(
        string output, IReadOnlyList<string> requestedIds, Func<T, string> idOf,
        Func<T, string, T> validate, string failure) where T : class
    {
        T[]? results;
        try
        {
            results = JsonSerializer.Deserialize<T[]>(output, inspectOptions);
        }
        catch (JsonException)
        {
            // Serializer diagnostics can contain untrusted property names or payload fragments.
            throw new FormatException(failure);
        }
        if (results is null || results.Length != requestedIds.Count || Array.Exists(results, static item => item is null))
            throw new FormatException(failure);
        Dictionary<string, T> byId = new(results.Length, StringComparer.Ordinal);
        foreach (var item in results)
        {
            var validated = validate(item, failure);
            if (!byId.TryAdd(idOf(validated), validated))
                throw new FormatException(failure);
        }
        var ordered = new T[requestedIds.Count];
        for (var index = 0; index < ordered.Length; index++)
        {
            if (!byId.Remove(requestedIds[index], out var item))
                throw new FormatException(failure);
            ordered[index] = item;
        }
        return ordered;
    }

    private static bool HasNull<T>(T[]? values) => values?.Any(value => value is null) == true;
    private static bool HasNullValues<T>(Dictionary<string, T>? values) =>
        values?.Values.Any(value => value is null) == true;
    private static bool InvalidObjects(Dictionary<string, JsonElement>? values) =>
        values?.Values.Any(value => value.ValueKind != JsonValueKind.Object) == true;
}
