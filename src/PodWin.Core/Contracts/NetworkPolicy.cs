using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace PodWin.Core.Contracts;

// Immutable network allowlist. An empty list is deny-all; the initial rules
// allow only TCP 443. Hosts are normalized to a canonical, lower-case, ASCII
// DNS form and snapshotted so a caller cannot mutate a validated policy.
public sealed record NetworkPolicy
{
    public const int MaxAllowedHosts = 64;
    public const int MaxCanonicalHostLength = 253;
    public const int MaxLabelLength = 63;
    public const string WildcardPrefix = "*.";

    public NetworkPolicy(IReadOnlyList<string> allowedHosts)
    {
        ArgumentNullException.ThrowIfNull(allowedHosts);
        if (allowedHosts.Count > MaxAllowedHosts)
            throw new ArgumentOutOfRangeException(nameof(allowedHosts), $"An allowlist holds at most {MaxAllowedHosts} hosts.");

        var normalized = new string[allowedHosts.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < allowedHosts.Count; i++)
        {
            var host = Normalize(allowedHosts[i]);
            if (!seen.Add(host))
                throw new ArgumentException("The allowlist contains duplicate hosts after normalization.", nameof(allowedHosts));
            normalized[i] = host;
        }
        AllowedHosts = ImmutableArray.Create(normalized);
    }

    public ImmutableArray<string> AllowedHosts { get; }

    public static bool IsWildcard(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.StartsWith(WildcardPrefix, StringComparison.Ordinal);
    }

    public static bool TryNormalizeEntry(string? raw, [NotNullWhen(true)] out string? entry)
    {
        try
        {
            entry = Normalize(raw);
            return true;
        }
        catch (ArgumentException)
        {
            entry = null;
            return false;
        }
    }

    public bool Allows(string host)
    {
        if (!TryNormalizeEntry(host, out var normalizedHost) || IsWildcard(normalizedHost))
            return false;

        foreach (var allowedHost in AllowedHosts)
        {
            if (string.Equals(allowedHost, normalizedHost, StringComparison.Ordinal))
                return true;
            if (IsWildcard(allowedHost) &&
                normalizedHost.EndsWith("." + allowedHost[WildcardPrefix.Length..], StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public bool Covers(string entry)
    {
        if (!TryNormalizeEntry(entry, out var normalizedEntry))
            return false;
        if (!IsWildcard(normalizedEntry))
            return Allows(normalizedEntry);

        var requestedBase = normalizedEntry[WildcardPrefix.Length..];
        foreach (var allowedHost in AllowedHosts)
        {
            if (!IsWildcard(allowedHost))
                continue;

            var allowedBase = allowedHost[WildcardPrefix.Length..];
            if (string.Equals(allowedBase, requestedBase, StringComparison.Ordinal) ||
                requestedBase.EndsWith("." + allowedBase, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string Normalize(string? raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("Allowlist hosts must not be blank.", nameof(raw));
        foreach (var c in raw)
            if (c > 127)
                throw new ArgumentException("Allowlist hosts must be ASCII.", nameof(raw));

        var host = raw.ToLowerInvariant();
        if (host.EndsWith('.'))
            host = host[..^1];

        if (host.Contains('*'))
        {
            if (!host.StartsWith(WildcardPrefix, StringComparison.Ordinal) ||
                host[WildcardPrefix.Length..].Contains('*'))
                throw new ArgumentException("Allowlist hosts may use * only as a leading *. wildcard.", nameof(raw));
            ValidateLength(host);
            ValidateCanonical(host[WildcardPrefix.Length..]);
        }
        else
        {
            ValidateCanonical(host);
        }

        return host;
    }

    private static void ValidateLength(string host)
    {
        if (host.Length is 0 or > MaxCanonicalHostLength)
            throw new ArgumentException("Allowlist hosts must be 1 to 253 characters.", nameof(host));
    }

    private static void ValidateCanonical(string host)
    {
        ValidateLength(host);

        var labels = host.Split('.');
        if (labels.Length < 2)
            throw new ArgumentException("Allowlist hosts require a multi-label DNS name.", nameof(host));

        foreach (var label in labels)
        {
            if (label.Length is 0 or > MaxLabelLength)
                throw new ArgumentException("Allowlist host labels must be 1 to 63 characters.", nameof(host));
            if (!char.IsAsciiLetterOrDigit(label[0]) || !char.IsAsciiLetterOrDigit(label[^1]))
                throw new ArgumentException("Allowlist host labels must begin and end with an alphanumeric character.", nameof(host));
            foreach (var c in label)
                if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                    throw new ArgumentException("Allowlist host labels may contain only alphanumerics and hyphens.", nameof(host));
        }

        // The platform IP parser recognizes every IP literal form (decimal, short,
        // hex, IPv6) without any network or DNS access, so a host it accepts is an
        // IP address, not a DNS name. Real domains never parse as IP addresses.
        if (IPAddress.TryParse(host, out _))
            throw new ArgumentException("Allowlist hosts must not be IP literals.", nameof(host));
    }
}
