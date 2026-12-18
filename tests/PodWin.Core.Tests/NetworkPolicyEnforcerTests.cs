using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests;

public sealed class NetworkPolicyEnforcerTests
{
    [Fact]
    public async Task ParameterlessConstructorKeepsNonEmptyPolicyUnavailable()
    {
        var enforcer = new NetworkPolicyEnforcer();
        var policy = new NetworkPolicy(["example.test"]);

        Assert.True(enforcer.CanEnforce(new NetworkPolicy([])));
        Assert.False(enforcer.CanEnforce(policy));
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(
            () => enforcer.EnforceAsync(policy, CancellationToken.None));
    }

    [Fact]
    public void CanEnforceUsesOnlyTheInjectedAvailabilityPredicateForNonEmptyPolicies()
    {
        bool available = false;
        var enforcer = new NetworkPolicyEnforcer(() => available);

        Assert.True(enforcer.CanEnforce(new NetworkPolicy([])));
        Assert.False(enforcer.CanEnforce(new NetworkPolicy(["example.test"])));

        available = true;
        Assert.True(enforcer.CanEnforce(new NetworkPolicy(["example.test"])));
    }

    [Fact]
    public async Task UnavailableNonEmptyPolicyIsRefusedBeforeLeaseAcquisition()
    {
        int acquired = 0;
        var enforcer = new NetworkPolicyEnforcer(
            static () => false,
            _ =>
            {
                acquired++;
                return new RecordingLease();
            });

        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(
            () => enforcer.EnforceAsync(
                new NetworkPolicy(["example.test"]),
                CancellationToken.None));
        Assert.Equal(0, acquired);
    }

    [Fact]
    public async Task EmptyPolicyRemainsDenyAllWithoutAcquiringAnAllowlistLease()
    {
        int acquired = 0;
        var enforcer = new NetworkPolicyEnforcer(
            static () => true,
            _ =>
            {
                acquired++;
                return new RecordingLease();
            });

        ISandboxNetworkEnforcementLease? lease = await enforcer.EnforceAsync(
            new NetworkPolicy([]),
            CancellationToken.None);

        Assert.NotNull(lease);
        Assert.Equal(0, acquired);
        Assert.IsNotType<SandboxEgressLease>(lease);
        await lease.DisposeAsync();
    }

    [Fact]
    public async Task AvailableNonEmptyPolicyAcquiresLeaseForExactlyTheRequestedEntries()
    {
        var policy = new NetworkPolicy(["api.example.test", "*.cdn.example.test"]);
        var enforcer = new NetworkPolicyEnforcer(
            static () => true,
            CreateEgressLease);

        ISandboxNetworkEnforcementLease? lease = await enforcer.EnforceAsync(
            policy,
            CancellationToken.None);

        var egress = Assert.IsType<SandboxEgressLease>(lease);
        Assert.Equal(policy, egress.EffectivePolicy);
        Assert.Equal(policy.AllowedHosts, egress.EffectivePolicy.AllowedHosts);
        await egress.DisposeAsync();
    }

    [Fact]
    public void ProductionCompositionBindsAvailabilityToTheEgressFeatureGate()
    {
        string path = RepositoryFile(
            "src", "PodWin.App", "AppServices.Sandboxes.cs");
        string composition = File.ReadAllText(path).ReplaceLineEndings("\n");

        var services = new ServiceCollection();
        services.AddSandboxNetworkPolicyEnforcer(_ => new RecordingLease());
        using var provider = services.BuildServiceProvider();
        var enforcer = provider.GetRequiredService<ISandboxNetworkEnforcer>();

        Assert.False(enforcer.CanEnforce(new NetworkPolicy(["example.test"])));
        Assert.Equal(1, composition.Split(
            "services.AddSandboxNetworkPolicyEnforcer(",
            StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain(
            "AddSingleton<ISandboxNetworkEnforcer",
            composition,
            StringComparison.Ordinal);
    }

    private static SandboxEgressLease CreateEgressLease(NetworkPolicy policy) =>
        new(policy, new EgressServices(
            new RecordingResolver(),
            new RecordingConnector(),
            new RecordingLocalAddresses(),
            TimeProvider.System));

    private static string RepositoryFile(params string[] relative)
    {
        string suffix = Path.Combine(relative);
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            string path = Path.GetFullPath(Path.Combine(directory.FullName, suffix));
            if (File.Exists(path))
                return path;
        }

        throw new FileNotFoundException(
            $"Could not locate {suffix} under {AppContext.BaseDirectory}.");
    }

    private sealed class RecordingLease : ISandboxNetworkEnforcementLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingResolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingConnector : IEgressConnector
    {
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingLocalAddresses : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() =>
            throw new NotSupportedException();
    }
}
