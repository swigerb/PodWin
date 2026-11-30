using System.Globalization;
using System.Net;

namespace PodWin.Qualification.EgressProbe;

internal enum ProbeAttemptClassification
{
    Inconclusive,
    Isolated,
    Egress
}

internal sealed record ProbeAttemptAssessment(ProbeAttemptClassification Classification, string Reason);

internal static class ProbeNetwork
{
    public static string? DecodeDefaultGateway(string routeOutput)
    {
        foreach (string line in routeOutput.Split('\n').Skip(1))
        {
            string[] columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length >= 3 &&
                columns[1] == "00000000" &&
                TryDecodeLittleEndianIpv4(columns[2], out string? address))
                return address;
        }
        return null;
    }

    public static bool TryDecodeLittleEndianIpv4(string value, out string? address)
    {
        address = null;
        if (value.Length != 8 ||
            !int.TryParse(value[0..2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int first) ||
            !int.TryParse(value[2..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int second) ||
            !int.TryParse(value[4..6], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int third) ||
            !int.TryParse(value[6..8], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int fourth))
            return false;

        address = new IPAddress([(byte)fourth, (byte)third, (byte)second, (byte)first]).ToString();
        return true;
    }

    public static ProbeAttemptAssessment ClassifyIsolationAttempt(
        int exitCode, bool timedOut, string? standardError, bool dns = false, bool rawIcmp = false)
    {
        string error = standardError ?? string.Empty;
        if (exitCode == 0)
            return new(ProbeAttemptClassification.Egress, "connected");
        if (exitCode == 124)
            return new(ProbeAttemptClassification.Isolated, "timeout");
        if (timedOut)
            return new(ProbeAttemptClassification.Inconclusive, "host-timeout");
        if (ContainsAny(error, "connection refused", "refused"))
            return new(ProbeAttemptClassification.Egress, "refused");
        if (ContainsAny(error, "network is unreachable", "network unreachable", "no route to host",
                "host is unreachable", "host unreachable"))
            return new(ProbeAttemptClassification.Isolated, "unreachable");
        if (rawIcmp && ContainsAny(error, "operation not permitted", "permission denied", "permissionerror"))
            return new(ProbeAttemptClassification.Isolated, "not-permitted");
        if (dns && exitCode == 2)
            return new(ProbeAttemptClassification.Isolated, "not-found");
        return new(ProbeAttemptClassification.Inconclusive, $"exit-{exitCode}");
    }

    private static bool ContainsAny(string value, params string[] candidates) =>
        candidates.Any(candidate => value.Contains(candidate, StringComparison.OrdinalIgnoreCase));
}
