using System.Collections.Immutable;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

public sealed class SandboxDestinationRequestTests
{
    private static readonly SandboxLimits limits = new(600, 30, 1024, cumulativeOutputBudgetBytes: 2048);

    private static ConsentContent CreateDialog(
        string[] effective, string[]? requested = null, bool destinations = true)
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(effective), limits, 2, 1024);
        // An agent request always leaves its record. A dialog with destinations is not built for a config that has none.
        SandboxRequestedDestinations.Record(config, [.. requested ?? effective]);
        return AgentMcpText.Operation(
            LocalizationTests.English, SandboxOperation.Create, config, Guid.Empty, null, [],
            RuntimeChannel.Direct, destinations);
    }

    // What the request named, as the tools recorded it for the config that they built.
    private static string[] Requested(SandboxConfig config)
    {
        Assert.True(SandboxRequestedDestinations.TryGet(config, out var hosts),
            "The tools record what the agent asked for with every config that they build.");
        return [.. hosts];
    }

    [Fact]
    public void ARequestWithoutHostsSaysNoNetworkAndDoesNotKeepTheButtonOff()
    {
        var content = CreateDialog([]);

        Assert.Empty(content.HostList!.Hosts);
        Assert.Equal("Network destinations", content.HostList.Heading);
        Assert.Equal("No network", content.HostList.EmptyText);
        Assert.Equal("", content.HostList.Note);
        Assert.False(content.RequiresReadingToEnd);
        Assert.Contains("The container has no network of its own.", content.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("send data", content.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAllowedHostIsListedFirstWithWordsAndTheDataWarningAndTheButtonStaysOffUntilTheEnd()
    {
        var content = CreateDialog(["api.github.com"]);

        var host = Assert.Single(content.HostList!.Hosts);
        Assert.Equal(new ConsentHost("api.github.com", ConsentHostMark.Allowed, "Allowed by you",
            "api.github.com, Allowed by you"), host);
        Assert.Equal("", content.HostList.Note);
        Assert.True(content.RequiresReadingToEnd);
        Assert.Equal(
            "Scroll to the end of this text to turn on Create sandbox. With the keyboard, press Tab to reach the text, then End. Cancel is always available.",
            content.ReadToEndHint);
        Assert.Equal("You reached the end of the text. Create sandbox is now available.", content.ReadToEndDone);
        Assert.Contains(
            "PodWin lets programs in this sandbox send data to the allowed destinations above, over HTTPS on port 443. PodWin allows no other destination.",
            content.Explanation, StringComparison.Ordinal);
        Assert.Contains("This is an agent request, not user consent.", content.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void AHostThatIsNotAllowedIsShownAndTheDialogSaysTheSandboxStartsWithoutIt()
    {
        var content = CreateDialog([], ["internal.example.com"]);

        var host = Assert.Single(content.HostList!.Hosts);
        Assert.Equal(new ConsentHost("internal.example.com", ConsentHostMark.NotAllowed, "Not allowed",
            "internal.example.com, Not allowed"), host);
        Assert.Equal("Approving never adds hosts that are not allowed. The sandbox starts without them.",
            content.HostList.Note);
        Assert.True(content.RequiresReadingToEnd);
        Assert.DoesNotContain("send data", content.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void AMixedRequestListsEveryHostInTheOrderOfTheRequestEachWithItsOwnMark()
    {
        var content = CreateDialog(
            ["api.github.com", "pypi.org"],
            ["internal.example.com", "api.github.com", "pypi.org", "other.example.net"]);

        Assert.Equal(
            [
                ("internal.example.com", ConsentHostMark.NotAllowed),
                ("api.github.com", ConsentHostMark.Allowed),
                ("pypi.org", ConsentHostMark.Allowed),
                ("other.example.net", ConsentHostMark.NotAllowed),
            ],
            content.HostList!.Hosts.Select(host => (host.Host, host.Mark)).ToArray());
        Assert.EndsWith("The sandbox starts without them.", content.HostList.Note, StringComparison.Ordinal);
        Assert.Contains("send data to the allowed destinations above", content.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void WithDestinationsTheCreateDialogHasNoAllowedHostsFieldAndKeepsTheOtherFieldsInOrder()
    {
        var strings = LocalizationTests.English;
        var withDestinations = CreateDialog(["api.github.com"]);
        var legacy = CreateDialog(["api.github.com"], destinations: false);

        Assert.DoesNotContain(withDestinations.Fields,
            field => field.Label == strings.GetString("AgentSandboxFieldAllowedHosts"));
        Assert.Equal(
            legacy.Fields.Where(field => field.Label != strings.GetString("AgentSandboxFieldAllowedHosts")),
            withDestinations.Fields);
        Assert.Null(legacy.HostList);
        Assert.False(legacy.RequiresReadingToEnd);
        Assert.Contains("networking disabled", legacy.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SandboxOperation.Execute)]
    [InlineData(SandboxOperation.Destroy)]
    [InlineData(SandboxOperation.Kill)]
    public void OtherDialogsKeepTheirLayoutButStopSayingThatNetworkingIsDisabledWhenDestinationsAreAvailable(
        SandboxOperation operation)
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(["api.github.com"]), limits, 2, 1024);
        var id = Guid.NewGuid();

        var withDestinations = AgentMcpText.Operation(
            LocalizationTests.English, operation, config, id, "container", ["/bin/true"], RuntimeChannel.Direct, true);
        var without = AgentMcpText.Operation(
            LocalizationTests.English, operation, config, id, "container", ["/bin/true"], RuntimeChannel.Direct, false);

        Assert.Equal(without with { Explanation = withDestinations.Explanation }, withDestinations);
        Assert.Null(withDestinations.HostList);
        Assert.False(withDestinations.RequiresReadingToEnd);
        Assert.Contains("networking disabled", without.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("networking disabled", withDestinations.Explanation, StringComparison.Ordinal);
        Assert.Contains(LocalizationTests.English.GetString("AgentSandboxesCapabilityDestinations"),
            withDestinations.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEnableDialogStopsSayingThatNetworkingIsDisabledWhenDestinationsAreAvailable()
    {
        var legacy = AgentMcpText.Enable(LocalizationTests.English);
        var withDestinations = AgentMcpText.Enable(LocalizationTests.English, destinations: true);

        Assert.Contains("networking disabled", legacy.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("networking disabled", withDestinations.Explanation, StringComparison.Ordinal);
        Assert.Equal(legacy with { Explanation = withDestinations.Explanation }, withDestinations);
    }

    [Fact]
    public void ACreateConfigWithoutARecordOfTheRequestIsAskedAsBeforeAndNeverWithDestinations()
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(["pypi.org"]), limits);

        Assert.False(SandboxRequestedDestinations.TryGet(config, out var none));
        Assert.Empty(none);
        Assert.True(AgentMcpText.CanAsk(SandboxOperation.Create, config, destinationsLayout: false));
        Assert.False(AgentMcpText.CanAsk(SandboxOperation.Create, config, destinationsLayout: true));
        Assert.False(AgentMcpText.CanListRequestedHosts(config));
        Assert.Throws<InvalidOperationException>(() => AgentMcpText.Operation(
            LocalizationTests.English, SandboxOperation.Create, config, Guid.Empty, null, [], RuntimeChannel.Direct, true));
        foreach (var operation in new[] { SandboxOperation.Execute, SandboxOperation.Destroy, SandboxOperation.Kill })
            Assert.True(AgentMcpText.CanAsk(operation, config, destinationsLayout: true), operation.ToString());
    }

    [Fact]
    public void ACopyOfAConfigThatALaterWithMadeHasLostItsRecordAndIsRefused()
    {
        var recorded = new SandboxConfig("alpine:3.20", new NetworkPolicy(["pypi.org"]), limits);
        SandboxRequestedDestinations.Record(recorded, ["pypi.org", "evil.example.com"]);
        Assert.True(SandboxRequestedDestinations.TryGet(recorded, out var hosts));
        Assert.Equal(["pypi.org", "evil.example.com"], hosts.ToArray());
        Assert.True(AgentMcpText.CanAsk(SandboxOperation.Create, recorded, destinationsLayout: true));

        var copy = recorded with { };

        Assert.Equal(recorded, copy);
        Assert.NotSame(recorded, copy);
        Assert.False(SandboxRequestedDestinations.TryGet(copy, out _));
        Assert.False(AgentMcpText.CanAsk(SandboxOperation.Create, copy, destinationsLayout: true));
        var equalButOther = new SandboxConfig("alpine:3.20", new NetworkPolicy(["pypi.org"]), limits);
        Assert.False(SandboxRequestedDestinations.TryGet(equalButOther, out _));
    }

    [Fact]
    public void ACreateDialogIsRefusedWhenAnEnforcedHostIsOneThatTheRequestDidNotName()
    {
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(["api.github.com", "pypi.org"]), limits);
        SandboxRequestedDestinations.Record(config, ["pypi.org"]);

        Assert.False(AgentMcpText.CanListRequestedHosts(config));
        Assert.False(AgentMcpText.CanAsk(SandboxOperation.Create, config, destinationsLayout: true));
        Assert.Throws<InvalidOperationException>(() => AgentMcpText.Operation(
            LocalizationTests.English, SandboxOperation.Create, config, Guid.Empty, null, [], RuntimeChannel.Direct, true));

        var complete = new SandboxConfig("alpine:3.20", new NetworkPolicy(["api.github.com", "pypi.org"]), limits);
        SandboxRequestedDestinations.Record(complete, ["pypi.org", "api.github.com", "evil.example.com"]);
        Assert.True(AgentMcpText.CanAsk(SandboxOperation.Create, complete, destinationsLayout: true));
    }

    [Fact]
    public void ARequestThatNamedHostsIsAskedWithDestinationsWhateverTheAnswerOfTheSwitchIsNow()
    {
        var named = new SandboxConfig("alpine:3.20", new NetworkPolicy(["pypi.org"]), limits);
        SandboxRequestedDestinations.Record(named, ["pypi.org", "evil.example.com"]);
        var unnamed = new SandboxConfig("alpine:3.20", new NetworkPolicy(["pypi.org"]), limits);

        Assert.True(AgentMcpText.UsesDestinationsLayout(SandboxOperation.Create, named, destinationsAvailable: false));
        Assert.False(AgentMcpText.UsesDestinationsLayout(SandboxOperation.Create, unnamed, destinationsAvailable: false));
        Assert.True(AgentMcpText.UsesDestinationsLayout(SandboxOperation.Create, unnamed, destinationsAvailable: true));
        Assert.True(AgentMcpText.UsesDestinationsLayout(SandboxOperation.Execute, unnamed, destinationsAvailable: true));
        Assert.False(AgentMcpText.UsesDestinationsLayout(SandboxOperation.Execute, named, destinationsAvailable: false));
    }

    [Fact]
    public async Task TheDialogShowsTheNamesThatAreEnforcedAndNotTheWordsThatTheAgentTyped()
    {
        var (config, _) = await CreateAsync(
            ["pypi.org", "*.example.com"], """{"image":"nginx","allowed_hosts":["PyPI.ORG.","*.Sub.Example.com"]}""");

        var dialog = AgentMcpText.Operation(
            LocalizationTests.English, SandboxOperation.Create, config!, Guid.Empty, null, [], RuntimeChannel.Direct, true);

        Assert.Equal(["pypi.org", "*.sub.example.com"], config!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(["pypi.org", "*.sub.example.com"], dialog.HostList!.Hosts.Select(host => host.Host).ToArray());
        Assert.All(dialog.HostList.Hosts, host => Assert.Equal(ConsentHostMark.Allowed, host.Mark));
    }

    private static async Task<(SandboxConfig? Config, List<SandboxMcpDiagnosticEvent> Events)> CreateAsync(
        string[] allowed, string arguments, SandboxHostRequestMode mode = SandboxHostRequestMode.NarrowToAllowed)
    {
        var manager = new McpFakeManager();
        var events = new List<SandboxMcpDiagnosticEvent>();
        var tools = new SandboxMcpTools(manager, () => new SandboxServerDefaults(
            new NetworkPolicy(allowed), new SandboxLimits(), Diagnostic: events.Add, HostRequests: mode));
        using var document = JsonDocument.Parse(arguments);

        var result = await tools.CallAsync("create_sandbox", document.RootElement, CancellationToken.None);

        Assert.NotEqual(true, result.IsError);
        return (manager.Config, events);
    }

    [Fact]
    public async Task OmittedHostsMeanNoNetworkEvenWhenThePersonAllowedHosts()
    {
        var (config, events) = await CreateAsync(["pypi.org"], """{"image":"nginx"}""");

        Assert.Empty(config!.NetworkPolicy.AllowedHosts);
        Assert.Empty(Requested(config));
        Assert.Empty(events);
    }

    [Fact]
    public async Task AHostThatIsNotAllowedIsDroppedNotRejectedAndStillReachesTheDialog()
    {
        var (config, events) = await CreateAsync(
            ["pypi.org"], """{"image":"nginx","allowed_hosts":["pypi.org","evil.example.com"]}""");

        Assert.Equal(["pypi.org"], config!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(["pypi.org", "evil.example.com"], Requested(config));
        Assert.Equal([SandboxMcpDiagnosticEvent.NetworkPolicyRejected], events);
    }

    [Fact]
    public async Task ARequestOfOnlyHostsThatAreNotAllowedStartsWithoutNetworkAndRecordsBothFixedEvents()
    {
        var (config, events) = await CreateAsync(
            ["pypi.org", "crates.io"], """{"image":"nginx","allowed_hosts":["evil.example.com"]}""");

        Assert.Empty(config!.NetworkPolicy.AllowedHosts);
        Assert.Equal(["evil.example.com"], Requested(config));
        Assert.Equal(
            [SandboxMcpDiagnosticEvent.NetworkPolicyRejected, SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed], events);
    }

    [Fact]
    public async Task ANarrowerRequestKeepsOnlyWhatWasNamedAndRecordsOneFixedEvent()
    {
        var (config, events) = await CreateAsync(
            ["pypi.org", "crates.io"], """{"image":"nginx","allowed_hosts":["crates.io"]}""");

        Assert.Equal(["crates.io"], config!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(["crates.io"], Requested(config));
        Assert.Equal([SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed], events);
    }

    [Theory]
    [InlineData("api.example.com", "*.example.com")]
    [InlineData("*.example.com", "*.example.net")]
    [InlineData("*.sub.example.com", "*.example.com")]
    public async Task ARequestCanNeverWidenAnEntry(string allowed, string requested)
    {
        var (config, _) = await CreateAsync(
            [allowed], $$"""{"image":"nginx","allowed_hosts":["{{requested}}"]}""");

        Assert.Empty(config!.NetworkPolicy.AllowedHosts);
        Assert.Equal([requested], Requested(config));
    }

    [Fact]
    public async Task EveryHostOfEveryRequestThatReachesTheSandboxWasAllowedByThePerson()
    {
        string[] pool =
        [
            "pypi.org", "files.pythonhosted.org", "crates.io", "api.example.com", "cdn.example.com", "evil.example.net",
            "*.example.com", "*.example.net", "deep.sub.example.com", "*.sub.example.com"
        ];
        var random = new Random(344);
        for (var round = 0; round < 300; round++)
        {
            var person = pool.OrderBy(_ => random.Next()).Take(random.Next(0, 5)).ToArray();
            var asked = pool.OrderBy(_ => random.Next()).Take(random.Next(0, 7)).ToArray();
            var arguments = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["image"] = "nginx", ["allowed_hosts"] = asked
            });

            var (config, _) = await CreateAsync(person, arguments);

            var policy = new NetworkPolicy(person);
            Assert.All(config!.NetworkPolicy.AllowedHosts, host => Assert.True(policy.Covers(host),
                $"{host} reached the sandbox without being allowed by [{string.Join(", ", person)}]."));
            Assert.All(config.NetworkPolicy.AllowedHosts, host => Assert.Contains(host, asked));
            Assert.Equal(asked, Requested(config));
        }
    }

    [Theory]
    [InlineData("""{"image":"nginx","allowed_hosts":["pypi.org","PYPI.org"]}""")]
    [InlineData("""{"image":"nginx","allowed_hosts":["192.0.2.1"]}""")]
    [InlineData("""{"image":"nginx","allowed_hosts":["https://pypi.org"]}""")]
    [InlineData("""{"image":"nginx","allowed_hosts":["pypi.org",1]}""")]
    [InlineData("""{"image":"nginx","allowed_hosts":"pypi.org"}""")]
    public async Task AnInvalidHostStillRejectsTheWholeRequestWithoutEchoingIt(string arguments)
    {
        var manager = new McpFakeManager();
        var events = new List<SandboxMcpDiagnosticEvent>();
        var tools = new SandboxMcpTools(manager, () => new SandboxServerDefaults(
            new NetworkPolicy(["pypi.org"]), new SandboxLimits(), Diagnostic: events.Add,
            HostRequests: SandboxHostRequestMode.NarrowToAllowed));
        using var document = JsonDocument.Parse(arguments);

        var failure = await Assert.ThrowsAsync<McpProtocolException>(() =>
            tools.CallAsync("create_sandbox", document.RootElement, CancellationToken.None));

        Assert.Equal(McpErrorCode.InvalidParams, failure.ErrorCode);
        Assert.Contains("Invalid sandbox tool arguments.", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.1", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, manager.Dispatches);
        Assert.Equal([SandboxMcpDiagnosticEvent.NetworkPolicyRejected], events);
    }

    [Fact]
    public async Task TheDefaultStaysTheLegacyReadingThatInheritsAndRejects()
    {
        Assert.Equal(SandboxHostRequestMode.Legacy, new SandboxServerDefaults(new NetworkPolicy([]), new SandboxLimits()).HostRequests);

        var (inherited, _) = await CreateAsync(["pypi.org"], """{"image":"nginx"}""", SandboxHostRequestMode.Legacy);
        Assert.Equal(["pypi.org"], inherited!.NetworkPolicy.AllowedHosts.ToArray());

        var manager = new McpFakeManager();
        var tools = new SandboxMcpTools(manager, () => new SandboxServerDefaults(
            new NetworkPolicy(["pypi.org"]), new SandboxLimits()));
        using var document = JsonDocument.Parse("""{"image":"nginx","allowed_hosts":["evil.example.com"]}""");
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            tools.CallAsync("create_sandbox", document.RootElement, CancellationToken.None));
        Assert.Equal(0, manager.Dispatches);
    }

    [Fact]
    public async Task TheConfigThatIsApprovedIsTheConfigThatTheDialogShowsWithItsRequestedHosts()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        h.Dialogs.Accept = false;
        var tools = new SandboxMcpTools(h.Manager, () => new SandboxServerDefaults(
            new NetworkPolicy(["pypi.org"]), new SandboxLimits(), HostRequests: SandboxHostRequestMode.NarrowToAllowed));
        using var document = JsonDocument.Parse(
            """{"image":"nginx","allowed_hosts":["pypi.org","evil.example.com"]}""");

        var result = await tools.CallAsync("create_sandbox", document.RootElement, CancellationToken.None);

        Assert.True(result.IsError);
        var (operation, config, id, argv) = Assert.Single(h.Dialogs.Operations);
        Assert.Equal(SandboxOperation.Create, operation);
        var dialog = AgentMcpText.Operation(
            LocalizationTests.English, operation, config, id, null, argv, RuntimeChannel.Direct, destinations: true);
        Assert.Equal(
            [("pypi.org", ConsentHostMark.Allowed), ("evil.example.com", ConsentHostMark.NotAllowed)],
            dialog.HostList!.Hosts.Select(host => (host.Host, host.Mark)).ToArray());
        Assert.Equal(["pypi.org"], config.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(0, h.Scopes.Created);
    }
}
