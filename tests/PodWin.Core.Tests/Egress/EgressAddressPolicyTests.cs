using System.Net;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class EgressAddressPolicyTests
{
    public static TheoryData<string, string, string> RefusedRanges => new()
    {
        { "IPv4 0/8", "0.0.0.0", "0.255.255.255" },
        { "IPv4 10/8", "10.0.0.0", "10.255.255.255" },
        { "IPv4 100.64/10", "100.64.0.0", "100.127.255.255" },
        { "IPv4 127/8", "127.0.0.0", "127.255.255.255" },
        { "IPv4 169.254/16", "169.254.0.0", "169.254.255.255" },
        { "IPv4 172.16/12", "172.16.0.0", "172.31.255.255" },
        { "IPv4 192.0.0/24", "192.0.0.0", "192.0.0.255" },
        { "IPv4 192.0.2/24", "192.0.2.0", "192.0.2.255" },
        { "IPv4 192.88.99/24", "192.88.99.0", "192.88.99.255" },
        { "IPv4 192.168/16", "192.168.0.0", "192.168.255.255" },
        { "IPv4 198.18/15", "198.18.0.0", "198.19.255.255" },
        { "IPv4 198.51.100/24", "198.51.100.0", "198.51.100.255" },
        { "IPv4 203.0.113/24", "203.0.113.0", "203.0.113.255" },
        { "IPv4 224/4", "224.0.0.0", "239.255.255.255" },
        { "IPv4 240/4", "240.0.0.0", "255.255.255.255" },
        { "Azure endpoint", "168.63.129.16", "168.63.129.16" },
        { "IPv6 unspecified", "::", "::" },
        { "IPv6 loopback", "::1", "::1" },
        { "IPv6 compatible /96", "::", "::ffff:ffff" },
        { "IPv6 NAT64 64:ff9b /96", "64:ff9b::", "64:ff9b::ffff:ffff" },
        { "IPv6 local-use translation", "64:ff9b:1::", "64:ff9b:1:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 discard 100/64", "100::", "100:0:0:0:ffff:ffff:ffff:ffff" },
        { "IPv6 2001/23", "2001::", "2001:1ff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 documentation 2001:db8/32", "2001:db8::", "2001:db8:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 6to4", "2002::", "2002:ffff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 documentation 3fff/20", "3fff::", "3fff:fff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 5f00/16", "5f00::", "5f00:ffff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 unique local", "fc00::", "fdff:ffff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 link local", "fe80::", "febf:ffff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 site local", "fec0::", "feff:ffff:ffff:ffff:ffff:ffff:ffff:ffff" },
        { "IPv6 multicast", "ff00::", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff" }
    };

    [Theory]
    [MemberData(nameof(RefusedRanges))]
    public void EveryRefusedRangeBoundaryIsRefused(
        string range, string first, string last)
    {
        Assert.False(EgressAddressPolicy.IsPublic(IPAddress.Parse(first)), $"{range}: first");
        Assert.False(EgressAddressPolicy.IsPublic(IPAddress.Parse(last)), $"{range}: last");

        var outside = range switch
        {
            "IPv4 0/8" => "1.1.1.1",
            "IPv4 10/8" => "11.1.1.1",
            "IPv4 100.64/10" => "100.128.0.0",
            "IPv4 127/8" => "126.255.255.255",
            "IPv4 169.254/16" => "169.253.255.255",
            "IPv4 172.16/12" => "172.32.0.0",
            "IPv4 192.0.0/24" => "192.0.1.0",
            "IPv4 192.0.2/24" => "192.0.3.0",
            "IPv4 192.88.99/24" => "192.88.100.0",
            "IPv4 192.168/16" => "192.169.0.0",
            "IPv4 198.18/15" => "198.20.0.0",
            "IPv4 198.51.100/24" => "198.51.101.0",
            "IPv4 203.0.113/24" => "203.0.114.0",
            "IPv4 224/4" => "223.255.255.255",
            "IPv4 240/4" => "223.255.255.255",
            "Azure endpoint" => "168.63.129.17",
            "IPv6 2001/23" => "2001:200::",
            "IPv6 documentation 2001:db8/32" => "2001:db9::",
            "IPv6 6to4" => "2003::",
            "IPv6 documentation 3fff/20" => "3fff:1000::",
            _ => "2606:4700:4700::1111"
        };
        Assert.True(EgressAddressPolicy.IsPublic(IPAddress.Parse(outside)), $"{range}: outside");
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2001:4860:4860::8888")]
    public void PublicAddressesPass(string address) =>
        Assert.True(EgressAddressPolicy.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("64:ff9b::8.8.8.8", true)]
    [InlineData("64:ff9b::10.0.0.1", false)]
    public void EmbeddedIpv4UsesIpv4Policy(string address, bool expected) =>
        Assert.Equal(expected, EgressAddressPolicy.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public void NonzeroScopeIdIsRefused() =>
        Assert.False(EgressAddressPolicy.IsPublic(IPAddress.Parse("2606:4700:4700::1111%7")));

    private static readonly (string First, string Last)[] refusedIpv4Ranges =
    [
        ("0.0.0.0", "0.255.255.255"), ("10.0.0.0", "10.255.255.255"), ("100.64.0.0", "100.127.255.255"),
        ("127.0.0.0", "127.255.255.255"), ("169.254.0.0", "169.254.255.255"), ("172.16.0.0", "172.31.255.255"),
        ("192.0.0.0", "192.0.0.255"), ("192.0.2.0", "192.0.2.255"), ("192.88.99.0", "192.88.99.255"),
        ("192.168.0.0", "192.168.255.255"), ("198.18.0.0", "198.19.255.255"), ("198.51.100.0", "198.51.100.255"),
        ("203.0.113.0", "203.0.113.255"), ("224.0.0.0", "239.255.255.255"), ("240.0.0.0", "255.255.255.255"),
        // Cloud metadata and management addresses, one by one: the issue names the first two.
        ("169.254.169.254", "169.254.169.254"), ("168.63.129.16", "168.63.129.16"),
        ("169.254.170.2", "169.254.170.2"), ("100.100.100.200", "100.100.100.200"), ("192.0.0.192", "192.0.0.192")
    ];

    // Every way that IPv6 carries an IPv4 address. A mapped or NAT64 address reaches the IPv4 address that it names, so
    // it follows the IPv4 answer. The other forms are refused as a whole.
    private static IEnumerable<(string Form, bool FollowsIpv4, IPAddress Address)> Ipv6FormsOf(IPAddress ipv4)
    {
        var b = ipv4.GetAddressBytes();
        var dotted = ipv4.ToString();
        yield return ("mapped", true, IPAddress.Parse($"::ffff:{dotted}"));
        yield return ("nat64", true, IPAddress.Parse($"64:ff9b::{dotted}"));
        yield return ("compatible", false, IPAddress.Parse($"::{dotted}"));
        yield return ("translated", false, IPAddress.Parse($"::ffff:0:{dotted}"));
        yield return ("6to4", false, new IPAddress([0x20, 0x02, b[0], b[1], b[2], b[3], 0, 0, 0, 0, 0, 0, 0, 0, 0, 1]));
        yield return ("teredo", false, new IPAddress(
            [0x20, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)~b[0], (byte)~b[1], (byte)~b[2], (byte)~b[3]]));
    }

    private static IEnumerable<IPAddress> Ends(string first, string last)
    {
        var low = IPAddress.Parse(first);
        var high = IPAddress.Parse(last);
        yield return low;
        yield return high;
        var middle = low.GetAddressBytes();
        var highBytes = high.GetAddressBytes();
        for (var index = 0; index < 4; index++)
            middle[index] = (byte)((middle[index] + highBytes[index]) / 2);
        yield return new IPAddress(middle);
    }

    [Fact]
    public void EveryRefusedIpv4AddressIsRefusedInEveryIpv6FormThatCarriesIt()
    {
        foreach (var (first, last) in refusedIpv4Ranges)
            foreach (var ipv4 in Ends(first, last))
            {
                Assert.False(EgressAddressPolicy.IsPublic(ipv4), $"{ipv4} as IPv4");
                foreach (var (form, _, address) in Ipv6FormsOf(ipv4))
                    Assert.False(EgressAddressPolicy.IsPublic(address), $"{ipv4} as {form}: {address}");
            }
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("140.82.112.3")]
    [InlineData("151.101.1.69")]
    [InlineData("168.63.129.15")]
    [InlineData("168.63.129.17")]
    [InlineData("169.253.255.255")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.0")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.0")]
    [InlineData("223.255.255.255")]
    public void APublicIpv4AddressIsPublicOnlyInTheIpv6FormsThatNameIt(string text)
    {
        var ipv4 = IPAddress.Parse(text);

        Assert.True(EgressAddressPolicy.IsPublic(ipv4));
        foreach (var (form, followsIpv4, address) in Ipv6FormsOf(ipv4))
            Assert.Equal(followsIpv4, EgressAddressPolicy.IsPublic(address));
    }

    [Theory]
    [InlineData("fd00:ec2::254")]
    [InlineData("fd20:ce::254")]
    [InlineData("fe80::a9fe:a9fe")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("::ffff:a9fe:a9fe")]
    [InlineData("64:ff9b::a9fe:a9fe")]
    [InlineData("::ffff:168.63.129.16")]
    [InlineData("64:ff9b::a83f:8110")]
    [InlineData("0:0:0:0:0:ffff:a83f:8110")]
    public void MetadataEndpointsAreRefusedInEveryTextForm(string text) =>
        Assert.False(EgressAddressPolicy.IsPublic(IPAddress.Parse(text)));

    [Theory]
    [InlineData("2001:4860:4860::8888", true)]
    [InlineData("2606:50c0:8000::153", true)]
    [InlineData("2a00:1450:4001:81b::200e", true)]
    [InlineData("2001:1ff::1", false)]
    [InlineData("2001:200::1", true)]
    [InlineData("1fff:ffff::1", false)]
    [InlineData("4000::1", false)]
    public void GlobalIpv6AddressesPassAndTheEdgesOfTheGlobalRangeDoNot(string text, bool expected) =>
        Assert.Equal(expected, EgressAddressPolicy.IsPublic(IPAddress.Parse(text)));
}
