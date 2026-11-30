using System.Text.Json;

namespace PodWin.Core;

public static partial class WslcJson
{
    public static IReadOnlyList<ContainerStatsSample> ParseStats(string output)
    {
        try
        {
            return ReadLines(output, ParseStatsElement);
        }
        catch (JsonException)
        {
            throw new FormatException("WSLc returned an invalid stats contract.");
        }
    }

    public static ContainerStatsSample ParseStatsLine(string line) =>
        ValidateStats(ParseTelemetry<ContainerStatsSample>(line));

    private static ContainerStatsSample ParseStatsElement(JsonElement row) =>
        ValidateStats(ParseTelemetry<ContainerStatsSample>(row));

    private static ContainerStatsSample ValidateStats(ContainerStatsSample sample)
    {
        if (string.IsNullOrWhiteSpace(sample.ID) || string.IsNullOrWhiteSpace(sample.Name))
            throw new FormatException("WSLc returned invalid stats identity fields.");
        return sample;
    }

    public static RuntimeEvent ParseEvent(string line)
    {
        var value = ParseTelemetry<RuntimeEvent>(line);
        if (string.IsNullOrWhiteSpace(value.Type) || string.IsNullOrWhiteSpace(value.Action) ||
            string.IsNullOrWhiteSpace(value.Scope) || HasNullValues(value.Actor.Attributes))
            throw new FormatException("WSLc returned invalid event fields.");
        return value;
    }

    private static T ParseTelemetry<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, inspectOptions) ??
                throw new FormatException("WSLc returned a null telemetry record.");
        }
        catch (JsonException)
        {
            throw new FormatException("WSLc returned an invalid telemetry contract.");
        }
    }

    private static T ParseTelemetry<T>(JsonElement element) where T : class
    {
        try
        {
            return element.Deserialize<T>(inspectOptions) ??
                throw new FormatException("WSLc returned a null telemetry record.");
        }
        catch (JsonException)
        {
            throw new FormatException("WSLc returned an invalid telemetry contract.");
        }
    }
}
