using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core.Contracts;

// NetworkPolicy pairs an IReadOnlyList<string> constructor with an
// ImmutableArray<string> property. System.Text.Json requires a deserialization
// constructor parameter to bind to a same-typed member, so the default
// serializer cannot construct it. This converter round-trips the allowlist
// explicitly, keeping the validated, immutable contract intact.
public sealed class NetworkPolicyJsonConverter : JsonConverter<NetworkPolicy>
{
    public override NetworkPolicy? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.Null)
            return null;
        if (reader.TokenType is not JsonTokenType.StartObject)
            throw new JsonException($"Expected a NetworkPolicy object, got {reader.TokenType}.");

        var hosts = new List<string>();
        var hasHosts = false;
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.EndObject)
            {
                // A missing AllowedHosts property is invalid required input, like null or a
                // wrong type; only an explicit array (including an empty deny-all) is valid.
                if (!hasHosts)
                    throw new JsonException("NetworkPolicy is missing the required AllowedHosts property.");
                return new NetworkPolicy(hosts);
            }
            if (reader.TokenType is not JsonTokenType.PropertyName)
                throw new JsonException($"Expected a property name, got {reader.TokenType}.");

            var name = reader.GetString();
            reader.Read();
            if (name == "AllowedHosts")
            {
                if (hasHosts)
                    throw new JsonException("NetworkPolicy has a duplicate AllowedHosts property.");
                ReadHosts(ref reader, hosts);
                hasHosts = true;
            }
            else
            {
                reader.Skip();
            }
        }
        throw new JsonException("Unexpected end of NetworkPolicy object.");
    }

    private static void ReadHosts(ref Utf8JsonReader reader, List<string> hosts)
    {
        // A null AllowedHosts is an invalid nested network setting, not a deny-all;
        // throw so the caller falls back to disabled defaults with a visible notice.
        if (reader.TokenType is JsonTokenType.Null)
            throw new JsonException("AllowedHosts must be an array, not null.");
        if (reader.TokenType is not JsonTokenType.StartArray)
            throw new JsonException($"Expected an AllowedHosts array, got {reader.TokenType}.");
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.EndArray)
                return;
            if (reader.TokenType is not JsonTokenType.String)
                throw new JsonException($"Expected a host string, got {reader.TokenType}.");
            hosts.Add(reader.GetString()!);
        }
    }

    public override void Write(Utf8JsonWriter writer, NetworkPolicy value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("AllowedHosts");
        writer.WriteStartArray();
        foreach (var host in value.AllowedHosts)
            writer.WriteStringValue(host);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
