using System.Text.Json;
using System.Globalization;

namespace PodWin.Core;

public static partial class WslcJson
{
    public static RuntimeEnvironment ParseEnvironment(string json)
    {
        using var document = JsonDocument.Parse(json);
        var client = Required(document.RootElement, "Client", JsonValueKind.Object);
        var server = Required(document.RootElement, "Server", JsonValueKind.Object);
        var array = Required(server, "Sessions", JsonValueKind.Array);
        List<RuntimeSession> sessions = [];
        HashSet<long> ids = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var row in array.EnumerateArray())
        {
            var idValue = Required(row, "ID", JsonValueKind.Number);
            if (!idValue.TryGetInt64(out var id) || id < 0)
                throw new FormatException("WSLc returned an invalid session ID.");
            var name = Text(row, "Name", allowEmpty: false);
            if (!ids.Add(id) || !names.Add(name))
                throw new FormatException("WSLc returned ambiguous session identities.");
            sessions.Add(new RuntimeSession(id, name));
        }

        return new RuntimeEnvironment(
            Text(client, "Version", allowEmpty: false),
            Text(server, "SessionManagerVersion", allowEmpty: false),
            sessions);
    }

    public static IReadOnlyList<ContainerSummary> ParseContainers(string output) =>
        ReadLines(output, row => new ContainerSummary(
            Text(row, "ID", false), Text(row, "Names", false), Text(row, "Image", false),
            Text(row, "State", false), Text(row, "Status"), Text(row, "Ports")));

    public static IReadOnlyList<ImageSummary> ParseImages(string output) =>
        ReadLines(output, row => new ImageSummary(
            Text(row, "ID", false), Text(row, "Repository", false),
            Text(row, "Tag", false), Text(row, "Size", false), OptionalTimestamp(row, "CreatedAt", "Created")));

    private static List<T> ReadLines<T>(string output, Func<JsonElement, T> convert)
    {
        List<T> rows = [];
        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException("WSLc inventory must contain one JSON object per line.");
            rows.Add(convert(document.RootElement));
        }
        return rows;
    }

    private static JsonElement Required(JsonElement parent, string name, JsonValueKind kind)
    {
        if (parent.ValueKind != JsonValueKind.Object ||
            !parent.TryGetProperty(name, out var value) || value.ValueKind != kind)
            throw new FormatException($"WSLc returned a missing or invalid '{name}' field.");
        return value;
    }

    private static string Text(JsonElement parent, string name, bool allowEmpty = true)
    {
        var text = Required(parent, name, JsonValueKind.String).GetString()!;
        if (!allowEmpty && string.IsNullOrWhiteSpace(text))
            throw new FormatException($"WSLc returned an empty '{name}' field.");
        return text;
    }

    private static DateTimeOffset? OptionalTimestamp(JsonElement parent, params string[] names)
    {
        foreach (var name in names)
        {
            if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
                continue;

            var text = value.GetString();
            if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp))
                return timestamp;

            return null;
        }

        return null;
    }
}
