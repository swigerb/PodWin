using System.Text.Json;
using System.Text.Json.Serialization;
using System.Reflection;

namespace PodWin.Qualification.EgressProbe;

internal sealed record ProbeEvidence(
    [property: JsonPropertyName("step")] string Step,
    [property: JsonPropertyName("result")] string Result,
    [property: JsonPropertyName("measurements")] IReadOnlyDictionary<string, object?> Measurements,
    [property: JsonPropertyName("sdk")] string Sdk,
    [property: JsonPropertyName("sdk-assembly")] string SdkAssembly,
    [property: JsonPropertyName("runtime")] string Runtime,
    [property: JsonPropertyName("os")] IReadOnlyDictionary<string, object?> Os,
    [property: JsonPropertyName("image-digest")] object? ImageDigest);

internal static class ProbeEvidenceWriter
{
    public const string Root = @"C:\podwin-q550";
    public static readonly string Path = System.IO.Path.Combine(Root, "evidence.jsonl");
    private static readonly SemaphoreSlim writeGate = new(1, 1);

    public static async Task<string> AppendAsync(
        string step, string result, IReadOnlyDictionary<string, object?> measurements,
        object? imageDigest, CancellationToken token)
    {
        string runtime = "unavailable";
        string version = SdkVersion();
        string assemblyVersion = SdkAssemblyVersion();
        try
        {
            var service = Microsoft.WSL.Containers.WslcService.GetVersion();
            runtime = $"{service.Major}.{service.Minor}.{service.Revision}";
        }
        catch
        {
        }

        var os = new Dictionary<string, object?>
        {
            ["build"] = Environment.OSVersion.Version.Build,
            ["architecture"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString()
        };
        var evidence = new ProbeEvidence(
            step, result, measurements, version, assemblyVersion, runtime, os, imageDigest);
        string json = JsonSerializer.Serialize(evidence, ProbeJson.Options);
        json = EvidenceSanitizer.SanitizeCurrent(json);

        ProbeStorage.EnsureProtectedDirectory(Root);
        await writeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await File.AppendAllTextAsync(Path, json + Environment.NewLine, token).ConfigureAwait(false);
        }
        finally
        {
            writeGate.Release();
        }
        return json;
    }

    public static string SdkVersion()
    {
        string dependenciesPath = System.IO.Path.Combine(
            AppContext.BaseDirectory, "EgressProbe.deps.json");
        try
        {
            return ProbeSdkVersion.FromDependenciesJson(File.ReadAllText(dependenciesPath));
        }
        catch (IOException)
        {
            return "unavailable";
        }
        catch (UnauthorizedAccessException)
        {
            return "unavailable";
        }
    }

    public static string SdkAssemblyVersion()
    {
        System.Reflection.Assembly assembly = typeof(Microsoft.WSL.Containers.WslcService).Assembly;
        string? informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        return informational ?? assembly.GetName().Version?.ToString() ?? "unavailable";
    }
}
