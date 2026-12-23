using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace PodWin.Core;

/// <summary>
/// One network to create. The service accepts only the bridge driver
/// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCSession.cpp#L3369-L3374">WSLCSession.cpp</see>),
/// so PodWin never sends <c>--driver</c> and the default is the bridge. Empty text for a subnet or a gateway means
/// that the option isn't sent. Labels and the IP range aren't part of this request.
/// </summary>
public sealed record NetworkCreateRequest(
    string Name, string Subnet = "", string Gateway = "", bool Internal = false, bool IPv6 = false,
    IReadOnlyList<string>? DriverOptions = null)
{
    public const string Driver = "bridge";

    /// <summary>Every driver option as <c>key=value</c>, in the order that PodWin sends them.</summary>
    public IReadOnlyList<string> Options => DriverOptions ?? [];

    public bool Equals(NetworkCreateRequest? other) =>
        other is not null && Name == other.Name && Subnet == other.Subnet && Gateway == other.Gateway &&
        Internal == other.Internal && IPv6 == other.IPv6 && Options.SequenceEqual(other.Options, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Name, Subnet, Gateway, Internal, IPv6, Options.Count);
}

public static class NetworkCreateValidator
{
    public const int MaximumDriverOptions = 10;
    public const int MaximumOptionKeyLength = 128;
    public const int MaximumOptionValueLength = 256;

    public static IReadOnlyList<ResourceCreateError> Validate(NetworkCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        List<ResourceCreateError> errors = [];
        if (ResourceNames.Check(request.Name, isNetwork: true) is { } name)
            errors.Add(new(name));
        ValidateAddresses(request, errors);
        ValidateOptions(request.Options, errors);
        return errors.AsReadOnly();
    }

    private static void ValidateAddresses(NetworkCreateRequest request, List<ResourceCreateError> errors)
    {
        IpSubnet subnet = default;
        var hasSubnet = false;
        if (request.Subnet.Length > 0)
        {
            switch (IpSubnet.Parse(request.Subnet, out subnet))
            {
                case IpSubnetProblem.None:
                    hasSubnet = true;
                    break;
                case IpSubnetProblem.HostBits:
                    errors.Add(new(ResourceCreateErrorCode.SubnetHostBits));
                    hasSubnet = true;
                    break;
                default:
                    errors.Add(new(ResourceCreateErrorCode.SubnetInvalid));
                    break;
            }
        }

        if (request.Gateway.Length > 0)
        {
            if (!IpText.TryParseAddress(request.Gateway, out var gateway))
                errors.Add(new(ResourceCreateErrorCode.GatewayInvalid));
            else if (request.Subnet.Length == 0)
                errors.Add(new(ResourceCreateErrorCode.GatewayNeedsSubnet));
            else if (hasSubnet && !subnet.Contains(gateway))
                errors.Add(new(ResourceCreateErrorCode.GatewayOutsideSubnet));
        }

        if (!request.IPv6 && hasSubnet && subnet.Family == AddressFamily.InterNetworkV6)
            errors.Add(new(ResourceCreateErrorCode.Ipv6Required));
    }

    private static void ValidateOptions(IReadOnlyList<string> options, List<ResourceCreateError> errors)
    {
        if (options.Count > MaximumDriverOptions)
            errors.Add(new(ResourceCreateErrorCode.TooManyOptions));
        HashSet<string> keys = new(StringComparer.Ordinal);
        for (var index = 0; index < options.Count; index++)
        {
            // WSLc splits at the first equals sign and takes a missing one or an empty key without a word, so
            // PodWin refuses both (SpecParsing.cpp#L41-L50, #L443-L447). A repeated key is an error in WSLc, too
            // (wslutil.cpp#L1829), and its error code is the one of a name that exists.
            var option = options[index];
            var equals = option is null ? -1 : option.IndexOf('=');
            if (option is null || equals <= 0 || equals > MaximumOptionKeyLength ||
                option.Length - equals - 1 > MaximumOptionValueLength || !char.IsAsciiLetterOrDigit(option[0]) ||
                option.AsSpan(0, equals).ContainsAnyExcept(keyCharacters) || option.Any(char.IsControl))
            {
                errors.Add(new(ResourceCreateErrorCode.OptionInvalid, index));
                continue;
            }

            if (!keys.Add(option[..equals]))
                errors.Add(new(ResourceCreateErrorCode.OptionDuplicate, index));
        }
    }

    private static readonly System.Buffers.SearchValues<char> keyCharacters = System.Buffers.SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._:-");
}

internal enum IpSubnetProblem { None, Invalid, HostBits }

internal static class IpText
{
    /// <summary>
    /// A plain address: four decimal numbers for IPv4 without leading zeros, or the usual IPv6 forms. No prefix, no
    /// brackets, no zone and no space.
    /// </summary>
    public static bool TryParseAddress(string text, out IPAddress address)
    {
        address = IPAddress.None;
        if (text.Length is 0 or > 45 || text.Any(character => character is not
                ((>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F') or '.' or ':')))
            return false;

        if (text.Contains(':', StringComparison.Ordinal))
        {
            if (!IPAddress.TryParse(text, out var version6) || version6.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            address = version6;
            return true;
        }

        var parts = text.Split('.');
        if (parts.Length != 4)
            return false;
        var bytes = new byte[4];
        for (var index = 0; index < 4; index++)
        {
            var part = parts[index];
            if (part.Length is 0 or > 3 || !part.All(char.IsAsciiDigit) || (part.Length > 1 && part[0] == '0') ||
                !byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out bytes[index]))
                return false;
        }

        address = new IPAddress(bytes);
        return true;
    }
}

/// <summary>A subnet in CIDR form: the network address and the number of bits that name the network.</summary>
internal readonly struct IpSubnet
{
    private IpSubnet(AddressFamily family, byte[] network, int prefixLength)
    {
        Family = family;
        Network = network;
        PrefixLength = prefixLength;
    }

    public AddressFamily Family { get; }
    public byte[] Network { get; }
    public int PrefixLength { get; }

    public static IpSubnetProblem Parse(string text, out IpSubnet subnet)
    {
        subnet = default;
        var slash = text.IndexOf('/');
        if (slash <= 0 || slash != text.LastIndexOf('/') || slash == text.Length - 1)
            return IpSubnetProblem.Invalid;
        var prefixText = text[(slash + 1)..];
        if (prefixText.Length > 3 || !prefixText.All(char.IsAsciiDigit) || (prefixText.Length > 1 && prefixText[0] == '0') ||
            !IpText.TryParseAddress(text[..slash], out var address))
            return IpSubnetProblem.Invalid;

        var prefix = int.Parse(prefixText, CultureInfo.InvariantCulture);
        var bits = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefix < 1 || prefix > bits)
            return IpSubnetProblem.Invalid;

        var bytes = address.GetAddressBytes();
        var network = (byte[])bytes.Clone();
        for (var bit = prefix; bit < bits; bit++)
            network[bit / 8] &= (byte)~(0x80 >> (bit % 8));
        subnet = new(address.AddressFamily, network, prefix);
        return bytes.AsSpan().SequenceEqual(network) ? IpSubnetProblem.None : IpSubnetProblem.HostBits;
    }

    public bool Contains(IPAddress address)
    {
        if (address.AddressFamily != Family)
            return false;
        var bytes = address.GetAddressBytes();
        for (var bit = 0; bit < PrefixLength; bit++)
        {
            var mask = 0x80 >> (bit % 8);
            if ((bytes[bit / 8] & mask) != (Network[bit / 8] & mask))
                return false;
        }

        return true;
    }
}

public sealed class NetworkCreatePlan
{
    internal NetworkCreatePlan(
        RuntimeSession session, NetworkCreateRequest request,
        IReadOnlyList<ResourceCreateError> errors, ResourceCreationCapability capability)
    {
        Session = session;
        // A copy, so that a list that the caller changes later can't change what was checked.
        Request = request with { DriverOptions = request.Options.ToArray() };
        Errors = Array.AsReadOnly(errors.ToArray());
        Capability = capability;
    }

    public RuntimeSession Session { get; }
    public NetworkCreateRequest Request { get; }

    /// <summary>Invalid input, and a name that the fresh list already holds.</summary>
    public IReadOnlyList<ResourceCreateError> Errors { get; }

    public ResourceCreationCapability Capability { get; }
    public bool IsExecutable => Errors.Count == 0 && Capability.IsAvailable;
}

/// <summary>Consent names the exact session and every option that is sent.</summary>
public sealed class NetworkCreateConsent
{
    public NetworkCreateConsent(RuntimeSession session, NetworkCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        NetworkMutationCommandBuilder.ValidateSession(session);
        if (NetworkCreateValidator.Validate(request).Count != 0)
            throw new ArgumentException("Consent must name one valid network.", nameof(request));

        Session = session;
        Request = request with { DriverOptions = request.Options.ToArray() };
    }

    public RuntimeSession Session { get; }
    public NetworkCreateRequest Request { get; }
}
