using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class PublishedPortLinkBuilderTests
{
    private static string Fixture =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));

    [Fact]
    public void ObservedExplicitLoopbackRequiresTheExactRawBinding()
    {
        var requested = new OrdinaryRunPort("127.0.0.1", 8080, 80);
        var inspect = ParseRunInspect("127.0.0.1", "8080", 80);

        var link = PublishedPortLinkBuilder.BuildObservedExplicitLoopback(inspect, requested);

        Assert.NotNull(link);
        Assert.True(link.CanOpen);
        Assert.Equal("http://127.0.0.1:8080", link.Url!.OriginalString);
        Assert.True(link.Url.Equals(new Uri("http://127.0.0.1:8080/")));
    }

    [Theory]
    [InlineData("0.0.0.0", "8080")]
    [InlineData("", "8080")]
    [InlineData("::", "8080")]
    [InlineData("127.0.0.1", "8081")]
    public void ObservedExplicitLoopbackRejectsWildcardsAndDifferentPorts(
        string hostIp,
        string hostPort)
    {
        var inspect = ParseRunInspect(hostIp, hostPort, 80);

        Assert.Null(PublishedPortLinkBuilder.BuildObservedExplicitLoopback(
            inspect, new("127.0.0.1", 8080, 80)));
    }

    [Fact]
    public void ObservedExplicitLoopbackRejectsExitedContainers()
    {
        var inspect = ParseRunInspect("127.0.0.1", "8080", 80, "exited", false);

        Assert.Null(PublishedPortLinkBuilder.BuildObservedExplicitLoopback(
            inspect, new("127.0.0.1", 8080, 80)));
    }

    [Fact]
    public void MissingMappingsProduceNoCandidates()
    {
        var inspect = ParseInspect(container => container["Ports"] = new JsonObject());

        Assert.Empty(PublishedPortLinkBuilder.Build(inspect, PortLinkScheme.Http));
    }

    [Theory]
    [InlineData(PortLinkScheme.Http, "0.0.0.0", "http://127.0.0.1:8080")]
    [InlineData(PortLinkScheme.Https, "127.0.0.1", "https://127.0.0.1:8080")]
    [InlineData(PortLinkScheme.Http, "::", "http://[::1]:8080")]
    [InlineData(PortLinkScheme.Https, "::1", "https://[::1]:8080")]
    public void BuildsSafeUrisFromExplicitHttpOrHttpsAndTypedTcpBindings(
        PortLinkScheme scheme,
        string hostIp,
        string expected)
    {
        var inspect = ParseInspect(container =>
        {
            container["Ports"]!["8080/tcp"]![0]!["HostIp"] = hostIp;
            container["Ports"]!["8080/tcp"]![0]!["HostPort"] = "8080";
        });

        var candidate = Assert.Single(PublishedPortLinkBuilder.Build(inspect, scheme));

        Assert.True(candidate.CanOpen);
        Assert.Equal("8080", candidate.ContainerPort);
        Assert.Equal(8080, candidate.HostPort);
        Assert.Equal(expected, candidate.Url!.OriginalString);
        Assert.Empty(candidate.Url.UserInfo);
        Assert.Empty(candidate.Url.Query);
        Assert.Empty(candidate.Url.Fragment);
        Assert.Equal("", candidate.Url.GetComponents(UriComponents.Path, UriFormat.UriEscaped));
    }

    [Fact]
    public void EmptyAndWildcardBindingsMapToLoopback()
    {
        var inspect = ParseInspect(container => container["Ports"]!["8080/tcp"]![0]!["HostIp"] = "");

        Assert.Equal("127.0.0.1",
            Assert.Single(PublishedPortLinkBuilder.Build(inspect, PortLinkScheme.Http)).HostAddress);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData(" 80")]
    [InlineData("80x")]
    public void InvalidHostPortsAreDisabled(string hostPort)
    {
        var inspect = ParseInspect(container =>
            container["Ports"]!["8080/tcp"]![0]!["HostPort"] = hostPort);

        AssertDisabled(inspect, PortLinkDisabledReason.InvalidPort);
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("[::1]")]
    [InlineData("fe80::1%12")]
    [InlineData("127.0.0.1 ")]
    [InlineData("2001:db8::1")]
    [InlineData("192.168.1.10")]
    public void InvalidHostAddressesAreDisabled(string hostIp)
    {
        var inspect = ParseInspect(container =>
            container["Ports"]!["8080/tcp"]![0]!["HostIp"] = hostIp);

        AssertDisabled(inspect, PortLinkDisabledReason.InvalidAddress);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080", true)]
    [InlineData("https://[::1]:8080", true)]
    [InlineData("http://192.168.1.10:8080", false)]
    [InlineData("http://localhost:8080", false)]
    [InlineData("file:///C:/Windows", false)]
    [InlineData("http://user@127.0.0.1:8080", false)]
    [InlineData("http://127.0.0.1:8080/path", false)]
    [InlineData("http://127.0.0.1:8080?query", false)]
    [InlineData("http://127.0.0.1:8080#fragment", false)]
    public void BrowserLaunchGateAllowsOnlyExactHttpLoopbackLinks(string value, bool expected)
    {
        Assert.Equal(expected, PublishedPortLinkBuilder.IsBrowserLaunchUri(new Uri(value)));
    }

    [Fact]
    public void InvalidContainerPortIsDisabled()
    {
        var inspect = ParseInspect(container =>
        {
            container["Ports"] = new JsonObject
            {
                ["65536/tcp"] = new JsonArray
                {
                    new JsonObject { ["HostIp"] = "127.0.0.1", ["HostPort"] = "8080" }
                }
            };
        });

        AssertDisabled(inspect, PortLinkDisabledReason.InvalidPort);
    }

    [Fact]
    public void UnboundAndNonTcpMappingsAreDisabled()
    {
        var inspect = ParseInspect(container =>
        {
            container["Ports"] = new JsonObject
            {
                ["80/tcp"] = new JsonArray(),
                ["53/udp"] = new JsonArray
                {
                    new JsonObject { ["HostIp"] = "0.0.0.0", ["HostPort"] = "5353" }
                }
            };
        });

        var candidates = PublishedPortLinkBuilder.Build(inspect, PortLinkScheme.Http);

        Assert.Equal(2, candidates.Count);
        Assert.Equal(PortLinkDisabledReason.Unbound,
            Assert.Single(candidates, candidate => candidate.ContainerPort == "80").DisabledReason);
        Assert.Equal(PortLinkDisabledReason.UnsupportedProtocol,
            Assert.Single(candidates, candidate => candidate.ContainerPort == "53").DisabledReason);
        Assert.All(candidates, candidate => Assert.Null(candidate.Url));
    }

    [Fact]
    public void MultipleBindingsProduceSeparateCandidatesAndOnlyUseHostPorts()
    {
        var inspect = ParseInspect(container =>
        {
            container["Ports"] = new JsonObject
            {
                ["80/tcp"] = new JsonArray
                {
                    new JsonObject { ["HostIp"] = "127.0.0.1", ["HostPort"] = "8081" },
                    new JsonObject { ["HostIp"] = "::1", ["HostPort"] = "8082" }
                }
            };
        });

        var candidates = PublishedPortLinkBuilder.Build(inspect, PortLinkScheme.Http);

        Assert.Equal(["http://127.0.0.1:8081", "http://[::1]:8082"],
            candidates.Select(candidate => candidate.Url!.OriginalString));
        Assert.All(candidates, candidate => Assert.Equal("80", candidate.ContainerPort));
    }

    [Theory]
    [InlineData("exited", false, PortLinkDisabledReason.RuntimeNotRunning)]
    [InlineData("unknown", false, PortLinkDisabledReason.RuntimeStateUnknown)]
    [InlineData("running", false, PortLinkDisabledReason.RuntimeStateUnknown)]
    [InlineData("created", true, PortLinkDisabledReason.RuntimeStateUnknown)]
    public void NonRunningOrUnknownRuntimeStateDisablesLaunch(
        string state,
        bool running,
        PortLinkDisabledReason expected)
    {
        var inspect = ParseInspect(container =>
        {
            container["State"]!["Running"] = running;
            container["State"]!["Status"] = state;
        });

        AssertDisabled(inspect, expected);
    }

    [Fact]
    public void MissingOrUnsupportedSchemeIsDisabled()
    {
        var inspect = ParseInspect(_ => { });

        Assert.Equal(PortLinkDisabledReason.SchemeRequired,
            Assert.Single(PublishedPortLinkBuilder.Build(inspect, null)).DisabledReason);
        Assert.Equal(PortLinkDisabledReason.UnsupportedScheme,
            Assert.Single(PublishedPortLinkBuilder.Build(inspect, (PortLinkScheme)99)).DisabledReason);
    }

    [Fact]
    public void EmptyHostPortIsUnbound()
    {
        var inspect = ParseInspect(container =>
            container["Ports"]!["8080/tcp"]![0]!["HostPort"] = "");

        AssertDisabled(inspect, PortLinkDisabledReason.Unbound);
    }

    private static void AssertDisabled(ContainerInspect inspect, PortLinkDisabledReason reason)
    {
        var candidate = Assert.Single(PublishedPortLinkBuilder.Build(inspect, PortLinkScheme.Http));

        Assert.False(candidate.CanOpen);
        Assert.Equal(reason, candidate.DisabledReason);
        Assert.Null(candidate.Url);
    }

    private static ContainerInspect ParseInspect(Action<JsonObject> update)
    {
        var root = JsonNode.Parse(Fixture)!.AsArray();
        var container = root[0]!.AsObject();
        container["State"]!["Running"] = true;
        container["State"]!["Status"] = "running";
        container["Ports"]!["8080/tcp"]![0]!["HostIp"] = "127.0.0.1";
        update(container);
        return WslcJson.ParseContainerInspect(root.ToJsonString());
    }

    private static ContainerInspect ParseRunInspect(
        string hostIp,
        string hostPort,
        int containerPort,
        string state = "running",
        bool running = true)
    {
        var root = JsonNode.Parse(Fixture)!.AsArray();
        var container = root[0]!.AsObject();
        container["State"]!["Running"] = running;
        container["State"]!["Status"] = state;
        container["Ports"] = new JsonObject
        {
            [$"{containerPort}/tcp"] = new JsonArray
            {
                new JsonObject { ["HostIp"] = hostIp, ["HostPort"] = hostPort }
            }
        };
        return WslcJson.ParseContainerInspect(root.ToJsonString());
    }
}
