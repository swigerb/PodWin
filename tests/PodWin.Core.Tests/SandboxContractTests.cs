using System.Text.Json;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public sealed class SandboxContractTests
{
    private static readonly string[] exampleHosts = ["example.com"];
    private static readonly string[] normalizedHosts = ["example.com", "api.example.com"];
    private static readonly string[] numericLabeledHosts = ["1.2.example.com"];

    // --- NetworkPolicy: snapshot, normalization, boundaries, rejection ---
    public static TheoryData<string, bool> InvalidWildcardEntries
    {
        get
        {
            var oversizedBase = new string('a', 63) + "." + new string('b', 63) + "." +
                new string('c', 63) + "." + new string('d', 60);
            return new TheoryData<string, bool>
            {
                { "*", true },
                { "*.com", false },
                { "*example.com", true },
                { "a.*.example.com", true },
                { "**.example.com", true },
                { "*.*.example.com", true },
                { "*.1.2.3.4", false },
                { "*." + oversizedBase, false },
            };
        }
    }

    [Fact]
    public void NetworkPolicySnapshotsHostsSoCallerCannotMutateThem()
    {
        var hosts = new List<string> { "example.com" };
        var policy = new NetworkPolicy(hosts);
        hosts.Add("evil.com");
        hosts[0] = "evil.com";
        Assert.Equal(exampleHosts, policy.AllowedHosts);
    }

    [Fact]
    public void NetworkPolicyEmptyListIsDenyAll()
    {
        var policy = new NetworkPolicy(Array.Empty<string>());
        Assert.Empty(policy.AllowedHosts);
    }

    [Fact]
    public void NetworkPolicyNormalizesToLowerCaseAndStripsOneTrailingDot()
    {
        var policy = new NetworkPolicy(["Example.COM.", "API.Example.com"]);
        Assert.Equal(normalizedHosts, policy.AllowedHosts);
    }

    [Fact]
    public void NetworkPolicyRejectsNullList()
    {
        Assert.Throws<ArgumentNullException>(() => new NetworkPolicy(null!));
    }

    [Fact]
    public void NetworkPolicyRejectsMoreThanSixtyFourHosts()
    {
        var hosts = new List<string>();
        for (var i = 0; i < 65; i++)
            hosts.Add($"host{i}.example.com");
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkPolicy(hosts));
    }

    [Fact]
    public void NetworkPolicyAcceptsExactlySixtyFourHosts()
    {
        var hosts = new List<string>();
        for (var i = 0; i < 64; i++)
            hosts.Add($"host{i}.example.com");
        var policy = new NetworkPolicy(hosts);
        Assert.Equal(64, policy.AllowedHosts.Length);
    }

    [Fact]
    public void NetworkPolicyRejectsNullHost()
    {
        string[] hosts = [null!];
        Assert.Throws<ArgumentNullException>(() => new NetworkPolicy(hosts));
    }

    [Fact]
    public void NetworkPolicyRejectsBlankHost()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["   "]));
    }

    [Fact]
    public void NetworkPolicyRejectsNonAsciiHost()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["ex\u00E4mple.com"]));
    }

    [Fact]
    public void NetworkPolicyRejectsSingleLabelHost()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["localhost"]));
    }

    [Fact]
    public void NetworkPolicyRejectsOversizedLabel()
    {
        var host = new string('a', 64) + ".com";
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(new[] { host }));
    }

    [Fact]
    public void NetworkPolicyRejectsLabelStartingWithHyphen()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["-example.com"]));
    }

    [Fact]
    public void NetworkPolicyRejectsLabelEndingWithHyphen()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["example-.com"]));
    }

    [Fact]
    public void NetworkPolicyRejectsLabelWithUnderscore()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["ex_ample.com"]));
    }

    [Fact]
    public void NetworkPolicyRejectsIpv4Literal()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["192.168.1.1"]));
    }

    [Fact]
    public void NetworkPolicyRejectsShortIpv4Form()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["127.1"]));
    }

    [Fact]
    public void NetworkPolicyRejectsHexIpv4Form()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["0x7f.0.0.1"]));
    }

    [Fact]
    public void NetworkPolicyPreservesNumericLabeledDomain()
    {
        var policy = new NetworkPolicy(["1.2.example.com"]);
        Assert.Equal(numericLabeledHosts, policy.AllowedHosts);
    }

    [Fact]
    public void NetworkPolicyRejectsDuplicatesAfterNormalization()
    {
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(["example.com", "EXAMPLE.COM."]));
    }

    [Fact]
    public void NetworkPolicyAcceptsHostAtCanonicalLengthBoundary()
    {
        var host = new string('a', 63) + "." + new string('b', 63) + "." + new string('c', 63) + "." + new string('d', 61);
        Assert.Equal(253, host.Length);
        var policy = new NetworkPolicy(new[] { host });
        Assert.Equal(host, policy.AllowedHosts[0]);
    }

    [Fact]
    public void NetworkPolicyRejectsHostOverCanonicalLength()
    {
        var host = new string('a', 63) + "." + new string('b', 63) + "." + new string('c', 63) + "." + new string('d', 62);
        Assert.Equal(254, host.Length);
        Assert.Throws<ArgumentException>(() => new NetworkPolicy(new[] { host }));
    }

    [Theory]
    [InlineData("*.example.com", "*.example.com")]
    [InlineData("*.a.b.example.com", "*.a.b.example.com")]
    [InlineData("*.EXAMPLE.com.", "*.example.com")]
    public void NetworkPolicyAcceptsLeadingWildcardWithTwoLabelBase(string raw, string expected)
    {
        var policy = new NetworkPolicy([raw]);

        Assert.Equal("*.", NetworkPolicy.WildcardPrefix);
        Assert.Equal(expected, policy.AllowedHosts[0]);
        Assert.True(NetworkPolicy.IsWildcard(policy.AllowedHosts[0]));
        Assert.False(NetworkPolicy.IsWildcard("api.example.com"));
        Assert.True(NetworkPolicy.TryNormalizeEntry(raw, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [MemberData(nameof(InvalidWildcardEntries))]
    public void NetworkPolicyRejectsMisplacedOrShallowWildcards(string entry, bool misplaced)
    {
        var exception = Assert.Throws<ArgumentException>(() => new NetworkPolicy([entry]));
        if (misplaced)
            Assert.StartsWith("Allowlist hosts may use * only as a leading *. wildcard.", exception.Message);
        Assert.False(NetworkPolicy.TryNormalizeEntry(entry, out var normalized));
        Assert.Null(normalized);
    }

    [Theory]
    [InlineData("*.example.com", "a.example.com", true)]
    [InlineData("*.example.com", "a.b.example.com", true)]
    [InlineData("*.example.com", "example.com", false)]
    [InlineData("*.example.com", "badexample.com", false)]
    [InlineData("*.example.com", "a.example.com.evil.net", false)]
    [InlineData("*.example.com", "*.example.com", false)]
    [InlineData("*.example.com", "192.0.2.1", false)]
    [InlineData("*.example.com", "A.Example.COM.", true)]
    [InlineData("pypi.org", "PYPI.ORG.", true)]
    [InlineData("pypi.org", "files.pypi.org", false)]
    public void AllowsIsExactOrStrictSubdomainOfWildcard(string allowedEntry, string host, bool expected)
    {
        var policy = new NetworkPolicy([allowedEntry]);

        Assert.Equal(expected, policy.Allows(host));
    }

    [Theory]
    [InlineData("*.example.com", "*.cdn.example.com", true)]
    [InlineData("*.example.com", "api.example.com", true)]
    [InlineData("*.example.com", "*.example.com", true)]
    [InlineData("*.example.com", "*.badexample.com", false)]
    [InlineData("*.example.com", "example.com", false)]
    [InlineData("*.example.com", "*.com", false)]
    [InlineData("pypi.org", "pypi.org", true)]
    [InlineData("pypi.org", "*.pypi.org", false)]
    public void CoversIsNarrowingOnly(string allowedEntry, string requestedEntry, bool expected)
    {
        var policy = new NetworkPolicy([allowedEntry]);

        Assert.Equal(expected, policy.Covers(requestedEntry));
    }

    [Fact]
    public void WildcardRoundTripsThroughJsonConverter()
    {
        var options = new JsonSerializerOptions { Converters = { new NetworkPolicyJsonConverter() } };
        var original = new NetworkPolicy(["*.example.com", "pypi.org"]);

        var json = JsonSerializer.Serialize(original, options);
        var roundTrip = JsonSerializer.Deserialize<NetworkPolicy>(json, options);

        Assert.Equal("""{"AllowedHosts":["*.example.com","pypi.org"]}""", json);
        Assert.NotNull(roundTrip);
        Assert.Equal(original.AllowedHosts.ToArray(), roundTrip.AllowedHosts.ToArray());
    }

    [Theory]
    [InlineData("""{"AllowedHosts":["a.example.com"],"AllowedHosts":[]}""")]
    [InlineData("""{"AllowedHosts":[],"AllowedHosts":["a.example.com"]}""")]
    [InlineData("""{"AllowedHosts":["a.example.com"],"AllowedHosts":["a.example.com"]}""")]
    public void NetworkPolicyJsonRejectsDuplicateAllowedHosts(string json)
    {
        // Same converter registration as JsonSettingsStore.
        var options = new JsonSerializerOptions { Converters = { new NetworkPolicyJsonConverter() } };
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NetworkPolicy>(json, options));
    }

    // --- SandboxLimits: defaults and boundaries ---

    [Fact]
    public void SandboxLimitsUsesDocumentedDefaults()
    {
        var limits = new SandboxLimits();
        Assert.Equal(1800, limits.RuntimeTtlSeconds);
        Assert.Equal(120, limits.CommandTimeoutSeconds);
        Assert.Equal(65536, limits.OutputLimitBytes);
        Assert.Null(limits.TokenBudget);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(86401)]
    public void SandboxLimitsRejectsOutOfRangeTtl(int ttl)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(runtimeTtlSeconds: ttl));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(86400)]
    public void SandboxLimitsAcceptsBoundaryTtl(int ttl)
    {
        var timeout = Math.Min(120, ttl);
        Assert.Equal(ttl, new SandboxLimits(runtimeTtlSeconds: ttl, commandTimeoutSeconds: timeout).RuntimeTtlSeconds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void SandboxLimitsRejectsOutOfRangeCommandTimeout(int timeout)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(commandTimeoutSeconds: timeout));
    }

    [Fact]
    public void SandboxLimitsRejectsCommandTimeoutExceedingTtl()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(runtimeTtlSeconds: 100, commandTimeoutSeconds: 120));
    }

    [Fact]
    public void SandboxLimitsAcceptsCommandTimeoutEqualToTtl()
    {
        var limits = new SandboxLimits(runtimeTtlSeconds: 120, commandTimeoutSeconds: 120);
        Assert.Equal(120, limits.CommandTimeoutSeconds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1048577)]
    public void SandboxLimitsRejectsOutOfRangeOutput(int output)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(outputLimitBytes: output));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1048576)]
    public void SandboxLimitsAcceptsBoundaryOutput(int output)
    {
        Assert.Equal(output, new SandboxLimits(outputLimitBytes: output).OutputLimitBytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000001)]
    public void SandboxLimitsRejectsOutOfRangeTokenBudget(int budget)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(tokenBudget: budget));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000000)]
    public void SandboxLimitsAcceptsBoundaryTokenBudget(int budget)
    {
        Assert.Equal(budget, new SandboxLimits(tokenBudget: budget).TokenBudget);
    }

    [Fact]
    public void CumulativeBudgetDefaultsAndBoundaries()
    {
        Assert.Equal(4194304, new SandboxLimits().CumulativeOutputBudgetBytes);
        Assert.Equal(1, new SandboxLimits(cumulativeOutputBudgetBytes: 1).CumulativeOutputBudgetBytes);
        Assert.Equal(67108864, new SandboxLimits(cumulativeOutputBudgetBytes: 67108864).CumulativeOutputBudgetBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(cumulativeOutputBudgetBytes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxLimits(cumulativeOutputBudgetBytes: 67108865));
    }

    [Fact]
    public void ExecOutputBudgetRejectsInvalidValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecOutputBudget(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecOutputBudget(10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecOutputBudget(10, 11));
        var budget = new ExecOutputBudget(10, 4);
        Assert.Equal(6, budget.RemainingBytes);
    }

    // --- SandboxConfig: identity and resource boundaries ---

    [Fact]
    public void SandboxConfigAcceptsValidValues()
    {
        var config = new SandboxConfig("mcr.microsoft.com/cbl-mariner/base-core:2.0",
            new NetworkPolicy(["example.com"]), new SandboxLimits());
        Assert.Equal("mcr.microsoft.com/cbl-mariner/base-core:2.0", config.Image);
        Assert.Equal(2u, config.CpuCount);
        Assert.Equal(2048u, config.MemorySizeInMB);
    }

    [Theory]
    [InlineData("")]
    [InlineData("UPPERCASE/image")]
    [InlineData("image with space")]
    public void SandboxConfigRejectsInvalidImage(string image)
    {
        Assert.Throws<ArgumentException>(() => new SandboxConfig(image,
            new NetworkPolicy(Array.Empty<string>()), new SandboxLimits()));
    }

    [Fact]
    public void SandboxConfigRejectsNullPolicy()
    {
        Assert.Throws<ArgumentNullException>(() => new SandboxConfig("nginx", null!, new SandboxLimits()));
    }

    [Fact]
    public void SandboxConfigRejectsNullLimits()
    {
        Assert.Throws<ArgumentNullException>(() => new SandboxConfig("nginx", new NetworkPolicy(Array.Empty<string>()), null!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    public void SandboxConfigRejectsOutOfRangeCpu(uint cpu)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxConfig("nginx",
            new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), cpuCount: cpu));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void SandboxConfigAcceptsBoundaryCpu(uint cpu)
    {
        Assert.Equal(cpu, new SandboxConfig("nginx", new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), cpuCount: cpu).CpuCount);
    }

    [Theory]
    [InlineData(255)]
    [InlineData(65537)]
    public void SandboxConfigRejectsOutOfRangeMemory(uint memory)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SandboxConfig("nginx",
            new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), memorySizeInMB: memory));
    }

    [Theory]
    [InlineData(256)]
    [InlineData(65536)]
    public void SandboxConfigAcceptsBoundaryMemory(uint memory)
    {
        Assert.Equal(memory, new SandboxConfig("nginx", new NetworkPolicy(Array.Empty<string>()), new SandboxLimits(), memorySizeInMB: memory).MemorySizeInMB);
    }
}
