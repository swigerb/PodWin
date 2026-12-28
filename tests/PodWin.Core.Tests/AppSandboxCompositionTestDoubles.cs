global using EgressAlias = PodWin.Core.ISandboxNetworkEnforcer;
using System.Net;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.App
{
    [SupportedOSPlatform("windows")]
    internal static partial class AppServices
    {
        private static RuntimeChannel DistributionChannel => RuntimeChannel.Store;
        internal static void AddPartialNetworkRegistration(IServiceCollection services) { }
    }
}

namespace PodWin.App.AgentSandboxes
{
    internal sealed class SdkSandboxOwnerFactory
    {
        public SdkSandboxOwnerFactory(PodWinChannelCapabilities capabilities, SandboxPrivileges privileges) =>
            _ = (capabilities, privileges);
    }

    internal sealed class SandboxOwnerScopeFactory(
        string sandboxDirectory,
        string? privateStoreDirectory,
        string? storageUnavailableMessage,
        Func<string, string?>? privatePathUnavailableMessage,
        SdkSandboxOwnerFactory ownerFactory,
        WslcClient discovery) : ISandboxOwnerScopeFactory
    {
        private readonly string sandboxDirectory =
            sandboxDirectory ?? throw new ArgumentNullException(nameof(sandboxDirectory));

        private readonly string? privateStoreDirectory = privateStoreDirectory;
        private readonly string? storageUnavailableMessage = storageUnavailableMessage;
        private readonly Func<string, string?>? privatePathUnavailableMessage = privatePathUnavailableMessage;
        private readonly SdkSandboxOwnerFactory ownerFactory =
            ownerFactory ?? throw new ArgumentNullException(nameof(ownerFactory));
        private readonly WslcClient discovery =
            discovery ?? throw new ArgumentNullException(nameof(discovery));

        public OwnedSessionService CreateScope(Guid sandboxId) =>
            throw new InvalidOperationException("The composition guard must not create a sandbox scope.");
    }

    internal sealed class WinUiSandboxDispatcher : IAgentSandboxDispatcher
    {
        public bool TryEnqueue(Action action) => false;
    }

    internal sealed class WinUiSandboxConsent(
        Func<ISandboxManager> getManager,
        IUiStrings strings,
        PodWinChannelCapabilities capabilities) : IAgentSandboxDialogs, IHumanSandboxTrialConfirmation
    {
        public SandboxDestinationsAvailability? DestinationsAvailable { get; init; }
        public SandboxPrivileges? Privileges { get; init; }

        private readonly Func<ISandboxManager> getManager =
            getManager ?? throw new ArgumentNullException(nameof(getManager));
        private readonly IUiStrings strings =
            strings ?? throw new ArgumentNullException(nameof(strings));
        private readonly PodWinChannelCapabilities capabilities =
            capabilities ?? throw new ArgumentNullException(nameof(capabilities));

        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);

        public Task<bool> ConfirmOperationAsync(
            SandboxOperation operation,
            SandboxConfig config,
            Guid id,
            System.Collections.Immutable.ImmutableArray<string> argv,
            CancellationToken token) => Task.FromResult(false);

        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal,
            CancellationToken token) => Task.FromResult<HumanSandboxTrialProposal?>(null);
    }

    internal sealed class SystemEgressResolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken token) =>
            Task.FromException<IReadOnlyList<IPAddress>>(
                new InvalidOperationException("The composition guard must not resolve egress."));
    }

    internal sealed class SocketEgressConnector : IEgressConnector
    {
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token) =>
            Task.FromException<Stream>(
                new InvalidOperationException("The composition guard must not connect egress."));
    }

    internal sealed class SystemLocalAddressSource : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() => [];
    }

    internal sealed class VhdxReclaimer : ISandboxReclaimer
    {
        public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token) =>
            Task.FromResult(new ReclamationOutcome(
                false, null, ReclamationOutcome.CapabilityUnavailable));
    }
}

namespace PodWin.App.Security
{
    internal static class NetworkExtensionRegistration
    {
        internal static IServiceCollection AddUnsafeNetwork(this IServiceCollection services) => services;
    }
}
