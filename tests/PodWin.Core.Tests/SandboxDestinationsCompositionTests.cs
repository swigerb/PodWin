using System.Collections.Immutable;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using PodWin.App;
using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.McpServer;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

// The shipped composition has one answer to "are approved destinations available?". The dialogs, the reading of an agent
// request and the check of the hosts that the person allows all ask it. These tests build the real registrations of
// AppServices.Sandboxes.cs with inert doubles, so that a consumer that stops asking it is noticed.
[SupportedOSPlatform("windows")]
public sealed class SandboxDestinationsCompositionTests
{
    private static readonly ChannelStoragePaths paths = new(
        @"C:\fake\settings", @"C:\fake\diagnostics", @"C:\fake\sessions", @"C:\fake\cache", @"C:\fake\export")
    {
        SandboxDirectory = @"C:\fake\sandboxes",
        PrivateStoreDirectory = @"C:\fake\private"
    };

    // Hosts that no saved choice explains: they stay saved, and none of them is in force.
    private static AgentSandboxSettings Unexplained() =>
        new(true, new NetworkPolicy(["pypi.org"]), new SandboxLimits(), 2, 2048);

    // Hosts that the person typed: they are in force.
    private static AgentSandboxSettings Typed() =>
        new(true, new NetworkPolicy(["pypi.org"]), new SandboxLimits(), 2, 2048, SandboxDestinationSelection.Custom);

    private sealed record Built(ServiceProvider Provider, SettingsViewModel Settings) : IAsyncDisposable
    {
        public SandboxDestinationsAvailability Availability => Provider.GetRequiredService<SandboxDestinationsAvailability>();
        public WinUiSandboxConsent Dialogs => Provider.GetRequiredService<WinUiSandboxConsent>();
        public AgentMcpController Controller => Assert.IsType<AgentMcpController>(
            Provider.GetRequiredService<IAgentMcpController>());
        public SandboxServerDefaults Defaults() => Controller.ReadDefaults(() => Settings.CurrentAgentSandboxes);
        public ValueTask DisposeAsync() => Provider.DisposeAsync();
    }

    private static async Task<Built> BuildAsync(
        SandboxDestinationsAvailability? destinations, AgentSandboxSettings saved, IAgentSandboxDialogs? dialogs = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<IUiStrings>(LocalizationTests.English)
            .AddSingleton(PodWinChannelCapabilities.Store);
        services.AddSandboxServices(paths, destinations);
        services.AddSingleton<ISandboxTokenMeter>(new AbsentTokenMeter());
        services.AddSingleton<ISandboxReclaimer>(new UnavailableReclaimer());
        services.AddSingleton<LocalDiagnostics>(new LocalDiagnostics(null));
        services.AddSingleton<WslcClient>(new WslcClient(new RefusingRunner()));
        services.AddSingleton<IAgentSandboxDispatcher>(new InlineDispatcher());
        if (dialogs is not null)
            services.AddSingleton(dialogs);
        var store = new RecordingSettingsStore(new(new AppSettings(Appearance.Light, null, saved)));
        var settings = new SettingsViewModel(store, LocalizationTests.English);
        await settings.LoadAsync(CancellationToken.None);
        services.AddSingleton(settings);
        return new Built(services.BuildServiceProvider(), settings);
    }

    [Fact]
    public async Task WhileTheSwitchIsOffTheSharedAnswerIsOff()
    {
        Assert.False(SandboxEgressFeature.IsEnabled);
        await using var built = await BuildAsync(null, Unexplained());

        Assert.False(built.Availability.IsAvailable);
    }

    [Fact]
    public async Task WhileTheSwitchIsOffTheDialogsAskTheSharedAnswer()
    {
        await using var built = await BuildAsync(null, Unexplained());

        Assert.Same(built.Availability, built.Dialogs.DestinationsAvailable);
    }

    [Fact]
    public async Task WhileTheSwitchIsOffARequestIsReadAsIn160AndTheSavedHostsReachIt()
    {
        await using var built = await BuildAsync(null, Unexplained());

        var defaults = built.Defaults();
        Assert.Equal(SandboxHostRequestMode.Legacy, defaults.HostRequests);
        Assert.Equal(["pypi.org"], defaults.NetworkPolicy.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task WhileTheSwitchIsOffNoCardForDestinationsIsRegistered()
    {
        await using var built = await BuildAsync(null, Unexplained());

        Assert.Null(built.Provider.GetService<SandboxDestinationsViewModel>());
    }

    [Fact]
    public async Task WhenTheAnswerIsOnTheDialogsAskTheSharedAnswer()
    {
        var on = new SandboxDestinationsAvailability(static () => true);
        await using var built = await BuildAsync(on, Unexplained());

        Assert.Same(on, built.Availability);
        Assert.Same(on, built.Dialogs.DestinationsAvailable);
    }

    [Fact]
    public async Task WhenTheAnswerIsOnARequestIsReadAsWhatTheAgentNamedAndSavedHostsReachItOnlyWhenAChoiceExplainsThem()
    {
        await using var built = await BuildAsync(new SandboxDestinationsAvailability(static () => true), Unexplained());

        var defaults = built.Defaults();
        Assert.Equal(SandboxHostRequestMode.NarrowToAllowed, defaults.HostRequests);
        Assert.Empty(defaults.NetworkPolicy.AllowedHosts);
    }

    [Fact]
    public async Task WhenTheAnswerIsOnTheCardForDestinationsIsRegistered()
    {
        await using var built = await BuildAsync(new SandboxDestinationsAvailability(static () => true), Unexplained());

        Assert.NotNull(built.Provider.GetService<SandboxDestinationsViewModel>());
    }

    [Fact]
    public async Task HostsThatThePersonTypedAreWhatARequestIsReadAgainstWhenTheAnswerIsOn()
    {
        await using var built = await BuildAsync(new SandboxDestinationsAvailability(static () => true), Typed());

        Assert.Equal(["pypi.org"], built.Defaults().NetworkPolicy.AllowedHosts.ToArray());
    }

    [Fact]
    public async Task TheAnswerIsAskedAgainForEveryRequestAndEveryDialogAndNotOnce()
    {
        var on = false;
        await using var built = await BuildAsync(new SandboxDestinationsAvailability(() => on), Unexplained());

        Assert.Equal(SandboxHostRequestMode.Legacy, built.Defaults().HostRequests);
        Assert.False(built.Dialogs.DestinationsAvailable!.IsAvailable);
        on = true;
        Assert.Equal(SandboxHostRequestMode.NarrowToAllowed, built.Defaults().HostRequests);
        Assert.True(built.Dialogs.DestinationsAvailable.IsAvailable);
    }

    [Fact]
    public void ExactlyOneAnswerIsRegisteredForEveryConsumer()
    {
        var services = new ServiceCollection();
        services.AddSandboxServices(paths);

        var descriptor = Assert.Single(services, service => service.ServiceType == typeof(SandboxDestinationsAvailability));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.NotNull(descriptor.ImplementationInstance);
    }

    private static SandboxConfig CreateConfig(string host) =>
        new("alpine:3.20", new NetworkPolicy([host]), new SandboxLimits());

    private static Task<ISandboxAuthorizationLease?> AskToCreate(AgentSandboxConsent consent, SandboxConfig config) =>
        consent.AuthorizeAsync(SandboxOperation.Create, config, Guid.NewGuid(), [], CancellationToken.None);

    [Fact]
    public async Task ACreateThatNamesAHostThatIsNotAllowedIsRefusedBeforeItsDialogIsShown()
    {
        var dialogs = new RecordingDialogs();
        await using var built = await BuildAsync(new SandboxDestinationsAvailability(static () => true), Typed(), dialogs);
        built.Provider.GetRequiredService<AgentSandboxSession>().SetEnabled(true);
        var consent = built.Provider.GetRequiredService<AgentSandboxConsent>();

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => AskToCreate(consent, CreateConfig("evil.example.com")));
        Assert.Equal(0, dialogs.Asked);

        Assert.NotNull(await AskToCreate(consent, CreateConfig("pypi.org")));
        Assert.Equal(1, dialogs.Asked);
    }

    [Fact]
    public async Task AHostThatThePersonRemovedWhileTheDialogWasOpenIsRefusedAfterTheApproval()
    {
        var dialogs = new RecordingDialogs();
        await using var built = await BuildAsync(new SandboxDestinationsAvailability(static () => true), Typed(), dialogs);
        built.Provider.GetRequiredService<AgentSandboxSession>().SetEnabled(true);
        var consent = built.Provider.GetRequiredService<AgentSandboxConsent>();
        dialogs.WhileOpen = () => built.Settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy([]), CancellationToken.None);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => AskToCreate(consent, CreateConfig("pypi.org")));

        Assert.Equal(1, dialogs.Asked);
        Assert.Empty(built.Settings.CurrentAgentSandboxes.InForce.AllowedHosts);
    }

    [Fact]
    public async Task WithoutDestinationsACreateIsNotComparedWithSettingsAsIn160()
    {
        var dialogs = new RecordingDialogs();
        await using var built = await BuildAsync(null, Unexplained(), dialogs);
        built.Provider.GetRequiredService<AgentSandboxSession>().SetEnabled(true);
        var consent = built.Provider.GetRequiredService<AgentSandboxConsent>();

        var lease = await consent.AuthorizeAsync(
            SandboxOperation.Create, new SandboxConfig("alpine:3.20", new NetworkPolicy(["evil.example.com"]), new SandboxLimits()),
            Guid.NewGuid(), [], CancellationToken.None);

        Assert.NotNull(lease);
        Assert.Equal(1, dialogs.Asked);
    }

    private sealed class RecordingDialogs : IAgentSandboxDialogs
    {
        public int Asked { get; private set; }
        public Func<Task>? WhileOpen { get; set; }

        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);

        public async Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token)
        {
            Asked++;
            if (WhileOpen is not null)
                await WhileOpen();
            return true;
        }
    }

    private sealed class InlineDispatcher : IAgentSandboxDispatcher
    {
        public bool TryEnqueue(Action action)
        {
            action();
            return true;
        }
    }

    private sealed class AbsentTokenMeter : ISandboxTokenMeter
    {
        public Task<long?> MeasureAsync(Guid id, CancellationToken token) => Task.FromResult<long?>(null);
    }

    private sealed class UnavailableReclaimer : ISandboxReclaimer
    {
        public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token) =>
            Task.FromResult(new ReclamationOutcome(false, null, ReclamationOutcome.CapabilityUnavailable));
    }

    private sealed class RefusingRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token) =>
            Task.FromException<CommandResult>(
                new InvalidOperationException("The composition guard must not run a command."));
    }
}
