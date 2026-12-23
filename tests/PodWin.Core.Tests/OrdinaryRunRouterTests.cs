using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class OrdinaryRunRouterTests
{
    // The route table of #337: the SDK is the default. Only a field that the SDK lacks moves the Run to the WSLc command line.
    [Theory]
    [InlineData(OrdinaryRestartPolicy.No, OrdinaryRunRoute.Sdk)]
    [InlineData(OrdinaryRestartPolicy.OnFailure, OrdinaryRunRoute.Cli)]
    [InlineData(OrdinaryRestartPolicy.Always, OrdinaryRunRoute.Cli)]
    [InlineData(OrdinaryRestartPolicy.UnlessStopped, OrdinaryRunRoute.Cli)]
    public void OnlyARestartPolicyMovesARunToTheCommandLine(OrdinaryRestartPolicy restart, OrdinaryRunRoute route) =>
        Assert.Equal(route, OrdinaryRunRouter.Choose(restart));

    [Fact]
    public void EveryRestartPolicyHasTheNameThatWslcAcceptsAndNothingElseParses()
    {
        foreach (var policy in Enum.GetValues<OrdinaryRestartPolicy>())
        {
            var name = OrdinaryRestartPolicyNames.ToName(policy);
            Assert.True(OrdinaryRestartPolicyNames.TryParse(name, out var parsed));
            Assert.Equal(policy, parsed);
        }

        Assert.Equal(["no", "on-failure", "always", "unless-stopped"],
            Enum.GetValues<OrdinaryRestartPolicy>().Select(OrdinaryRestartPolicyNames.ToName));
        foreach (var invalid in new[] { null, "", "No", "ALWAYS", "on-failure:3", "unless stopped", "never" })
            Assert.False(OrdinaryRestartPolicyNames.TryParse(invalid, out _), invalid);
    }

    [Theory]
    [InlineData("POSTGRES_PASSWORD", true)]
    [InlineData("db_secret", true)]
    [InlineData("GITHUB_TOKEN", true)]
    [InlineData("API_KEY", true)]
    [InlineData("monkey", true)]
    [InlineData("AWS_CREDENTIALS", true)]
    [InlineData("POSTGRES_USER", false)]
    [InlineData("TZ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void NamesThatSuggestASecretStartHidden(string? name, bool expected) =>
        Assert.Equal(expected, RunEnvironmentNames.SuggestsSecret(name));
}
