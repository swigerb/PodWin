using System.Text.Json;

namespace PodWin.Qualification.EgressProbe;

internal static class ProbeSdkVersion
{
    private const string packageId = "Microsoft.WSL.Containers/";

    public static string FromDependenciesJson(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("libraries", out JsonElement libraries) ||
                libraries.ValueKind != JsonValueKind.Object)
                return "unavailable";

            var versions = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty library in libraries.EnumerateObject())
            {
                if (library.Name.StartsWith(packageId, StringComparison.Ordinal))
                {
                    string version = library.Name[packageId.Length..];
                    if (!string.IsNullOrWhiteSpace(version) && !version.Contains('/'))
                        versions.Add(version);
                }
            }
            return versions.Count == 1 ? versions.Single() : "unavailable";
        }
        catch (JsonException)
        {
            return "unavailable";
        }
    }
}
