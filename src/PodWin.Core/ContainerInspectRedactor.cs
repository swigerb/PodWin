using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PodWin.Core;

// Inspect data is sensitive, in-memory-only data. Reveal state is never persisted or logged.
public sealed class ContainerInspectRedactor
{
    internal const string RedactedValue = "<redacted>";
    private const string invalidJsonMessage = "Container inspect JSON is invalid; no data was projected.";
    private static readonly JsonWriterOptions indentedWriterOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string rawJson;
    private readonly string redactedJson;
    private readonly EnvironmentEntry[] environment;
    private readonly bool environmentValuesRevealed;

    public ContainerInspectRedactor(string rawInspectJson)
        : this(rawInspectJson, RedactedValue)
    {
    }

    public ContainerInspectRedactor(string rawInspectJson, string redactedValue)
    {
        ArgumentNullException.ThrowIfNull(rawInspectJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(redactedValue);
        var projection = CreateProjection(rawInspectJson, redactedValue);
        rawJson = projection.RawJson;
        redactedJson = projection.RedactedJson;
        environment = projection.Environment;
    }

    private ContainerInspectRedactor(
        string rawJson,
        string redactedJson,
        EnvironmentEntry[] environment,
        bool environmentValuesRevealed)
    {
        this.rawJson = rawJson;
        this.redactedJson = redactedJson;
        this.environment = environment;
        this.environmentValuesRevealed = environmentValuesRevealed;
    }

    public bool EnvironmentValuesRevealed => environmentValuesRevealed;

    public string Json => environmentValuesRevealed ? rawJson : redactedJson;

    public string CopyJson() => Json;

    public IReadOnlyList<string> EnvironmentEntries =>
        environment
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Name))
            .DistinctBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(ProjectEnvironmentEntry)
            .ToArray();

    public string CopyEnvironmentVariable(string? selectedEntry)
    {
        if (string.IsNullOrEmpty(selectedEntry))
            return "";
        var separator = selectedEntry.IndexOf('=');
        var name = separator < 0 ? selectedEntry : selectedEntry[..separator];
        return string.Join(
            Environment.NewLine,
            environment
                .Where(entry => string.Equals(entry.Name, name, StringComparison.Ordinal))
                .Select(ProjectEnvironmentEntry));
    }

    public string CopyAllEnvironmentVariables() =>
        string.Join(Environment.NewLine, environment.Select(ProjectEnvironmentEntry));

    public ContainerInspectRedactor RevealEnvironmentValues() =>
        environmentValuesRevealed
            ? this
            : new ContainerInspectRedactor(rawJson, redactedJson, environment, environmentValuesRevealed: true);

    public override string ToString() => nameof(ContainerInspectRedactor);

    private string ProjectEnvironmentEntry(EnvironmentEntry entry) =>
        environmentValuesRevealed ? entry.RevealedValue : entry.RedactedValue;

    private static Projection CreateProjection(string rawInspectJson, string redactedValue)
    {
        try
        {
            using var document = JsonDocument.Parse(rawInspectJson);
            var environment = new List<EnvironmentEntry>();
            using var rawStream = new MemoryStream();
            using (var rawWriter = new Utf8JsonWriter(rawStream, indentedWriterOptions))
            {
                document.RootElement.WriteTo(rawWriter);
            }
            using var redactedStream = new MemoryStream();
            using (var redactedWriter = new Utf8JsonWriter(redactedStream, indentedWriterOptions))
            {
                WriteRoot(document.RootElement, redactedWriter, environment, redactedValue);
            }

            return new Projection(
                Encoding.UTF8.GetString(rawStream.ToArray()),
                Encoding.UTF8.GetString(redactedStream.ToArray()),
                environment.ToArray());
        }
        catch (JsonException)
        {
            // JsonException may include untrusted fragments of the inspect payload.
            throw new FormatException(invalidJsonMessage);
        }
    }

    private static void WriteRoot(
        JsonElement element,
        Utf8JsonWriter redactedWriter,
        List<EnvironmentEntry> environment,
        string redactedValue)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            redactedWriter.WriteStartArray();
            foreach (var item in element.EnumerateArray())
                WriteContainer(item, redactedWriter, environment, redactedValue);
            redactedWriter.WriteEndArray();
            return;
        }

        WriteContainer(element, redactedWriter, environment, redactedValue);
    }

    private static void WriteContainer(
        JsonElement element,
        Utf8JsonWriter redactedWriter,
        List<EnvironmentEntry> environment,
        string redactedValue)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            element.WriteTo(redactedWriter);
            return;
        }

        redactedWriter.WriteStartObject();
        foreach (var property in element.EnumerateObject())
        {
            redactedWriter.WritePropertyName(property.Name);
            if (property.NameEquals("Config"))
                WriteConfig(property.Value, redactedWriter, environment, redactedValue);
            else
                property.Value.WriteTo(redactedWriter);
        }
        redactedWriter.WriteEndObject();
    }

    private static void WriteConfig(
        JsonElement element,
        Utf8JsonWriter redactedWriter,
        List<EnvironmentEntry> environment,
        string redactedValue)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            redactedWriter.WriteStringValue(redactedValue);
            return;
        }

        redactedWriter.WriteStartObject();
        foreach (var property in element.EnumerateObject())
        {
            redactedWriter.WritePropertyName(property.Name);
            if (property.NameEquals("Env"))
                WriteEnvironment(property.Value, redactedWriter, environment, redactedValue);
            else
                property.Value.WriteTo(redactedWriter);
        }
        redactedWriter.WriteEndObject();
    }

    private static void WriteEnvironment(
        JsonElement element,
        Utf8JsonWriter redactedWriter,
        List<EnvironmentEntry> environment,
        string redactedValue)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            element.WriteTo(redactedWriter);
            return;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            var entry = CreateEnvironmentEntry(element, redactedValue);
            environment.Add(entry);
            redactedWriter.WriteStringValue(entry.RedactedValue);
            return;
        }

        redactedWriter.WriteStartArray();
        foreach (var item in element.EnumerateArray())
        {
            var entry = CreateEnvironmentEntry(item, redactedValue);
            environment.Add(entry);
            redactedWriter.WriteStringValue(entry.RedactedValue);
        }
        redactedWriter.WriteEndArray();
    }

    private static EnvironmentEntry CreateEnvironmentEntry(JsonElement element, string redactedValue)
    {
        if (element.ValueKind != JsonValueKind.String)
            return new EnvironmentEntry(null, redactedValue, element.GetRawText());

        var value = element.GetString()!;
        var separator = value.IndexOf('=');
        if (separator < 0)
            return new EnvironmentEntry(value, value, value);

        var name = value[..separator];
        return new EnvironmentEntry(name, $"{name}={redactedValue}", value);
    }

    private sealed record Projection(
        string RawJson,
        string RedactedJson,
        EnvironmentEntry[] Environment);

    private sealed record EnvironmentEntry(string? Name, string RedactedValue, string RevealedValue);
}
