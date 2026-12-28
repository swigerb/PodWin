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

    private static RuntimeCapabilityContext Context(string? client, string? runtime) =>
        new(client, runtime, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    // The command line route needs WSLc 3.1.0 on the client and on the installed runtime, and each axis is judged alone.
    [Theory]
    [InlineData("3.1.0", "3.1.0", true)]
    [InlineData("3.1.0.0", "3.1.0.0", true)]
    [InlineData("3.1.1", "3.1.1", true)]
    [InlineData("3.2.0", "4.0.0", true)]
    [InlineData("3.0.5", "3.1.0", false)]
    [InlineData("3.1.0", "3.0.5", false)]
    [InlineData("3.0.5", "3.0.5", false)]
    [InlineData("3.0.4", "3.0.4", false)]
    [InlineData(null, "3.1.0", false)]
    [InlineData("3.1.0", null, false)]
    [InlineData("3.1", "3.1.0", false)]
    [InlineData("3.1.0", "latest", false)]
    [InlineData("3.1.0-preview", "3.1.0", false)]
    public void TheCommandLineRouteNeedsWslc310OnTheClientAndOnTheRuntime(string? client, string? runtime, bool expected)
    {
        var context = Context(client, runtime);

        Assert.Equal(expected, OrdinaryRunRouter.IsCliRouteAvailable(context));
        Assert.Equal(expected, OrdinaryRunRouter.CliRouteUnavailableReasons(context).Count == 0);
    }

    [Fact]
    public void TheReasonsNameTheAxisThatIsTooOldAndBothWhenBothAre()
    {
        var client = OrdinaryRunRouter.CliRouteUnavailableReasons(Context("3.0.5", "3.1.0"));
        var runtime = OrdinaryRunRouter.CliRouteUnavailableReasons(Context("3.1.0", "3.0.5"));
        var both = OrdinaryRunRouter.CliRouteUnavailableReasons(Context("3.0.5", "3.0.5"));

        Assert.Equal(["The WSLc client must be version 3.1.0 or later."], client);
        Assert.Equal(["The installed WSLc runtime must be version 3.1.0 or later."], runtime);
        Assert.Equal(client.Concat(runtime), both);
    }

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
    [InlineData("RABBITMQ_DEFAULT_PASS", true)]
    [InlineData("NEO4J_AUTH", true)]
    [InlineData("Pass", true)]
    [InlineData("MYSQL_PWD", true)]
    [InlineData("PWD", false)]
    [InlineData("COMPASS", false)]
    [InlineData("AUTHOR", false)]
    [InlineData("POSTGRES_USER", false)]
    [InlineData("TZ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void NamesThatSuggestASecretStartHidden(string? name, bool expected) =>
        Assert.Equal(expected, RunEnvironmentNames.SuggestsSecret(name));
}
