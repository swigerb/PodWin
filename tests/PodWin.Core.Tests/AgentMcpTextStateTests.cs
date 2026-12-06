using System.Globalization;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AgentMcpTextStateTests
{
    [Fact]
    public void FailureOutranksEnabled()
    {
        Assert.Equal(AgentMcpState.Unavailable, AgentMcpText.State(true, "E_PIPE"));
        Assert.Equal(AgentMcpState.Serving, AgentMcpText.State(true, null));
        Assert.Equal(AgentMcpState.Disabled, AgentMcpText.State(false, null));
        Assert.Equal(AgentMcpState.Unavailable, AgentMcpText.State(false, "E_PIPE"));
    }

    [Fact]
    public void NoAllowedHostsExplainsDenyAllWithoutJson()
    {
        var value = AllowedHostsValue([]);

        Assert.Equal("None (deny-all)", value);
        AssertNoJsonPunctuation(value);
    }

    [Fact]
    public void OneAllowedHostIsDescribedAsRequestedButNotEnforced()
    {
        var value = AllowedHostsValue(["api.github.com"]);

        Assert.Equal("api.github.com (requested; runs deny-all)", value);
        AssertNoJsonPunctuation(value);
    }

    [Fact]
    public void SeveralAllowedHostsAreSeparatedWithoutJson()
    {
        var value = AllowedHostsValue(["api.github.com", "packages.contoso.com"]);

        Assert.Equal(
            "api.github.com (requested; runs deny-all); packages.contoso.com (requested; runs deny-all)",
            value);
        AssertNoJsonPunctuation(value);
    }

    [Fact]
    public void OperationCombinesRelatedValuesIntoLocalizedRows()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var content = AgentMcpText.Operation(
                LocalizationTests.English,
                SandboxOperation.Create,
                new SandboxConfig(
                    "alpine:3.20",
                    new NetworkPolicy([]),
                    new SandboxLimits(600, 30, 1024, 5000, 2048),
                    2,
                    1024),
                Guid.Empty,
                null,
                [],
                RuntimeChannel.Direct);

            Assert.Equal(
                [
                    new ConsentField("Resources", "2 CPUs · 1024 MiB"),
                    new ConsentField("Timeouts", "600 seconds TTL · 30 seconds per command"),
                    new ConsentField("Output", "1024 bytes per command · 2 KB total"),
                ],
                [.. content.Fields.Where(field => field.Label is "Resources" or "Timeouts" or "Output")]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static string AllowedHostsValue(string[] hosts)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var content = AgentMcpText.Operation(
                LocalizationTests.English,
                SandboxOperation.Create,
                new SandboxConfig(
                    "alpine:3.20", new NetworkPolicy(hosts), new SandboxLimits(), 1, 512),
                Guid.Empty,
                null,
                [],
                RuntimeChannel.Direct);

            return content.Fields.Single(field =>
                field.Label == LocalizationTests.English.GetString("AgentSandboxFieldAllowedHosts")).Value;
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void AssertNoJsonPunctuation(string value)
    {
        Assert.DoesNotContain('[', value);
        Assert.DoesNotContain('"', value);
    }
}
