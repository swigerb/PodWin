using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxServiceForwardingTests
{
    [Fact]
    public void ProductionCompositionForwardsHumanRoutesToOneManagerLifetime()
    {
        var production = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains("services.ForwardSandboxUserOperations();", production, StringComparison.Ordinal);
        Assert.Contains("services.ForwardHumanSandboxTrialConfirmation<WinUiSandboxConsent>();",
            production, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(production,
            @"(?m)services\.AddSingleton<ISandboxManager>\s*\(", RegexOptions.CultureInvariant));
        Assert.Equal(1, Regex.Count(production,
            @"new WslcSandboxManager\(", RegexOptions.CultureInvariant));
    }

    [Fact]
    public async Task ManagerAndHumanOperationsResolveAsTheSameProductionSingleton()
    {
        var manager = new AliasManager();
        var services = new ServiceCollection()
            .AddSingleton<ISandboxManager>(manager);
        services.ForwardSandboxUserOperations();
        await using var provider = services.BuildServiceProvider();

        Assert.Same(manager, provider.GetRequiredService<ISandboxManager>());
        Assert.Same(provider.GetRequiredService<ISandboxManager>(),
            provider.GetRequiredService<ISandboxUserOperations>());
    }

    [Fact]
    public void ConfirmationAliasResolvesTheRegisteredUiSingleton()
    {
        var confirmation = new AliasConfirmation();
        var services = new ServiceCollection()
            .AddSingleton<AliasConfirmation>(confirmation);
        services.ForwardHumanSandboxTrialConfirmation<AliasConfirmation>();
        using var provider = services.BuildServiceProvider();

        Assert.Same(confirmation, provider.GetRequiredService<IHumanSandboxTrialConfirmation>());
    }

    private sealed class AliasConfirmation : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(proposal);
    }

    private sealed class AliasManager : ISandboxManager, ISandboxUserOperations
    {
        public event EventHandler? Changed { add { } remove { } }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromResult<ImmutableArray<SandboxInstance>>([]);
        public Task KillAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
