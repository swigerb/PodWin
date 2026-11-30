using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PodWin.Qualification.EgressProbe;

internal static partial class EvidenceSanitizer
{
    public static string SanitizeCurrent(string? value)
    {
        string? profile = Environment.GetEnvironmentVariable("USERPROFILE");
        return Sanitize(value, Environment.UserName, Environment.MachineName, profile);
    }

    public static string Sanitize(string? value, string? userName, string? machineName, string? profilePath)
    {
        string input = value ?? string.Empty;
        try
        {
            JsonNode? node = JsonNode.Parse(input);
            JsonNode? sanitized = SanitizeNode(node, userName, machineName, profilePath);
            return sanitized?.ToJsonString(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? "null";
        }
        catch (JsonException)
        {
            return SanitizeText(input, userName, machineName, profilePath);
        }
    }

    private static JsonNode? SanitizeNode(
        JsonNode? node, string? userName, string? machineName, string? profilePath)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out string? text))
            return JsonValue.Create(SanitizeText(text, userName, machineName, profilePath));
        if (node is JsonArray array)
        {
            var sanitized = new JsonArray();
            foreach (JsonNode? item in array)
                sanitized.Add(SanitizeNode(item, userName, machineName, profilePath));
            return sanitized;
        }
        if (node is JsonObject obj)
        {
            var sanitized = new JsonObject();
            foreach ((string key, JsonNode? child) in obj)
            {
                string baseKey = SanitizeText(key, userName, machineName, profilePath);
                string uniqueKey = baseKey;
                int suffix = 2;
                while (sanitized.ContainsKey(uniqueKey))
                    uniqueKey = $"{baseKey}-{suffix++}";
                sanitized[uniqueKey] = SanitizeNode(child, userName, machineName, profilePath);
            }
            return sanitized;
        }
        return node?.DeepClone();
    }

    private static string SanitizeText(
        string value, string? userName, string? machineName, string? profilePath)
    {
        string result = value;
        if (!string.IsNullOrWhiteSpace(profilePath))
        {
            result = result.Replace(profilePath.TrimEnd('\\', '/'), "<profile>", StringComparison.OrdinalIgnoreCase);
            result = result.Replace(
                profilePath.TrimEnd('\\', '/').Replace("\\", "\\\\", StringComparison.Ordinal),
                "<profile>", StringComparison.OrdinalIgnoreCase);
        }
        if (!string.IsNullOrWhiteSpace(userName))
            result = result.Replace(userName, "<user>", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(machineName))
            result = result.Replace(machineName, "<machine>", StringComparison.OrdinalIgnoreCase);
        result = ProfilePathJson().Replace(result, @"C:\\" + @"Users\\<user>");
        result = ProfilePath().Replace(result, @"C:\" + @"Users\<user>");
        result = ListenerIpv4().Replace(result, match =>
        {
            return IPAddress.TryParse(match.Groups["address"].Value, out IPAddress? address) &&
                address.AddressFamily == AddressFamily.InterNetwork
                ? "<listener>"
                : match.Value;
        });
        result = Ipv4Candidate().Replace(result, match =>
        {
            return IPAddress.TryParse(match.Value, out IPAddress? address) && IsSensitiveIpv4(address)
                ? "<private-address>"
                : match.Value;
        });
        result = Ipv6Candidate().Replace(result, match =>
        {
            return IPAddress.TryParse(match.Value, out IPAddress? address) && IsSensitiveIpv6(address)
                ? "<private-address>"
                : match.Value;
        });
        return result;
    }

    private static bool IsSensitiveIpv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] is 0 or 10 or 127 ||
            (bytes[0] == 100 && bytes[1] is >= 64 and <= 127) ||
            (bytes[0] == 169 && bytes[1] == 254) ||
            (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168) ||
            bytes[0] >= 224;
    }

    private static bool IsSensitiveIpv6(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return false;
        byte[] bytes = address.GetAddressBytes();
        return IPAddress.IsLoopback(address) ||
            address.Equals(IPAddress.IPv6None) ||
            address.IsIPv6LinkLocal ||
            address.IsIPv6SiteLocal ||
            address.IsIPv6Multicast ||
            (bytes[0] & 0xfe) == 0xfc;
    }

    [GeneratedRegex(
        @"(?<![0-9.])(?<address>(?:\d{1,3}\.){3}\d{1,3}):(?<port>\d{1,5}):(?<pid>\d+)(?![0-9])",
        RegexOptions.CultureInvariant)]
    private static partial Regex ListenerIpv4();

    [GeneratedRegex(@"(?<![0-9.])(?:\d{1,3}\.){3}\d{1,3}(?![0-9.])",
        RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4Candidate();

    [GeneratedRegex(
        @"(?<![0-9A-Fa-f:])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?![0-9A-Fa-f:])",
        RegexOptions.CultureInvariant)]
    private static partial Regex Ipv6Candidate();

    [GeneratedRegex(@"(?i)C:\\" + @"Users\\[^\\\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePath();

    [GeneratedRegex(@"(?i)C:\\\\" + @"Users\\\\[^\\\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePathJson();
}
