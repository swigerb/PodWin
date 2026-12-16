using System.Reflection;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class OwnedSessionInventoryFailureFixtureTests
{
    [Theory]
    [InlineData(PodWinInventoryFailureRoute.ContainerList)]
    [InlineData(PodWinInventoryFailureRoute.ImageList)]
    public async Task PodWinOwnedReadSurfacesClassifiedFailureThroughRealWslcClient(
        PodWinInventoryFailureRoute route)
    {
        await using var fixture = new PodWinInventoryFailureFixture(route);

        var outcome = await fixture.Launch.CreateAsync(
            fixture.Request, fixture.Request, CancellationToken.None);
        var failure = await Assert.ThrowsAsync<WslcCommandException>(() =>
            fixture.Launch.ObserveAsync(outcome.Target, CancellationToken.None));

        Assert.True(outcome.Succeeded);
        Assert.Equal(PodWinInventoryFailureFixture.ExitCode, failure.ExitCode);
        Assert.Equal(WslcCommandFailureKind.SessionVirtualMachineUnavailable, failure.FailureKind);
        Assert.Contains(PodWinInventoryFailureFixture.PrivateSentinel, failure.Message, StringComparison.Ordinal);
        Assert.Equal(
            fixture.ExpectedArguments.Select(arguments => string.Join('\0', arguments)),
            fixture.Arguments.Select(arguments => string.Join('\0', arguments)));

        var declaredFields = typeof(WslcCommandException).GetFields(
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(declaredFields, field => field.FieldType == typeof(string));
        Assert.Equal(
            [nameof(WslcCommandException.ExitCode), nameof(WslcCommandException.FailureKind)],
            typeof(WslcCommandException).GetProperties(BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.DeclaredOnly).Select(property => property.Name).Order(StringComparer.Ordinal));
    }
}

public enum PodWinInventoryFailureRoute
{
    ContainerList,
    ImageList
}

internal sealed class PodWinInventoryFailureFixture : IAsyncDisposable
{
    internal const int ExitCode = 31;
    internal const string PrivateSentinel = "PRIVATE_SYNTHETIC_STDERR_SENTINEL";
    private static readonly RuntimeSession target = new(29, "PodWin Exact & owned 300-A");
    private readonly FakeOwner owner = new();
    private readonly FakeRunner runner;
    private readonly PodWinInventoryFailureRoute route;

    public PodWinInventoryFailureFixture(
        PodWinInventoryFailureRoute route, bool reconnect = false, string? failureStderr = null)
    {
        this.route = route;
        Request = new SessionCreationRequest(target.Name, 4, 4096);
        runner = new FakeRunner(owner, Request.Name, route,
            failureStderr ?? $"0x80370102 HCS_E_SERVICE_NOT_AVAILABLE. {PrivateSentinel}");
        Service = new OwnedSessionService(
            new FakeStorage(reconnect ? target : null), new FakeFactory(owner), new WslcClient(runner));
        Launch = new SessionLaunchCoordinator(Service);
    }

    public SessionCreationRequest Request { get; }
    public OwnedSessionService Service { get; }
    public SessionLaunchCoordinator Launch { get; }
    public IReadOnlyList<IReadOnlyList<string>> Arguments => runner.Arguments;
    public IReadOnlyList<IReadOnlyList<string>> ExpectedArguments
    {
        get
        {
            IReadOnlyList<IReadOnlyList<string>> all =
            [
            ["info", "--format", "json"],
            ["info", "--format", "json"],
            ["info", "--format", "json"],
            ["--session", target.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            ["--session", target.Name, "image", "list", "--all", "--no-trunc", "--format", "json"]
            ];
            return route == PodWinInventoryFailureRoute.ContainerList ? all.Take(4).ToArray() : all;
        }
    }

    public ValueTask DisposeAsync() => Service.DisposeAsync();

    private sealed class FakeFactory(FakeOwner owner) : ISessionOwnerFactory
    {
        public ISessionOwner Create(SessionCreationRequest request, string storagePath) => owner;
    }

    private sealed class FakeStorage(RuntimeSession? expectedSession = null) : ISessionStorage, ISessionStorageLease
    {
        public string StoragePath => "private-storage";
        public RuntimeSession? ExpectedSession { get; private set; } = expectedSession;
        public ISessionStorageLease CreateNew(SessionCreationRequest request) => this;
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) =>
            ExpectedSession is not null ? this : throw new IOException("No retained session.");
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        public void Dispose() { }
    }

    private sealed class FakeOwner : ISessionOwner
    {
        public event Action? Terminated;
        public bool Registered { get; private set; }
        public void Start() => Registered = true;
        public void Terminate() => Terminated?.Invoke();
        public void Dispose() { }
    }

    private sealed class FakeRunner(
        FakeOwner owner, string sessionName, PodWinInventoryFailureRoute route, string failureStderr) : ICommandRunner
    {
        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Arguments.Add(arguments.ToArray());
            if (arguments.SequenceEqual(["info", "--format", "json"]))
            {
                var sessions = owner.Registered
                    ? $"[{{\"ID\":{target.Id},\"Name\":\"{sessionName}\"}}]"
                    : "[]";
                return Task.FromResult(new CommandResult(0,
                    "{\"Client\":{\"Version\":\"3.0.4\"}," +
                    "\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}", ""));
            }

            var failingRoute = arguments.Contains("container")
                ? PodWinInventoryFailureRoute.ContainerList
                : PodWinInventoryFailureRoute.ImageList;
            return Task.FromResult(failingRoute == route
                ? new CommandResult(ExitCode, "", failureStderr)
                : new CommandResult(0, "", ""));
        }
    }
}
