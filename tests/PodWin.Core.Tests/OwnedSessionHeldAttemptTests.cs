using PodWin.Core;

namespace PodWin.Core.Tests;

// OwnedSessionService.HoldsUnfinishedAttempt (#336): PodWin holds the storage lease and the owner of an attempt that
// produced no session until it closes. The flow and the card rely on this answer, so it is exact: true only after a
// failure that came after PodWin took its storage.
public sealed class OwnedSessionHeldAttemptTests
{
    private static readonly SessionCreationRequest request = new("PodWin", 2, 2048);

    public enum Failure
    {
        None,
        NameCollisionBeforeStorage,
        CapabilityRefusedBeforeStorage,
        StorageFailsToCreate,
        OwnerCreationFails,
        StartFails,
        CanceledAfterTheOwnerWasCreated
    }

    [Theory]
    [InlineData(Failure.NameCollisionBeforeStorage, false)]
    [InlineData(Failure.CapabilityRefusedBeforeStorage, false)]
    [InlineData(Failure.StorageFailsToCreate, false)]
    [InlineData(Failure.OwnerCreationFails, true)]
    [InlineData(Failure.StartFails, true)]
    [InlineData(Failure.CanceledAfterTheOwnerWasCreated, true)]
    public async Task ACreateHoldsTheAttemptOnlyWhenItFailedAfterPodWinTookItsStorage(Failure failure, bool held)
    {
        var rig = new Rig(failure);
        await using var service = rig.Service;
        Assert.False(service.HoldsUnfinishedAttempt);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            service.CreateAsync(request, request, rig.Cancellation.Token));

        Assert.Equal(held, service.HoldsUnfinishedAttempt);
    }

    [Fact]
    public async Task ASuccessfulCreateHoldsASessionNotAnUnfinishedAttemptAndClosingLetsGoOfAnAttempt()
    {
        var success = new Rig(Failure.None);
        await using (var service = success.Service)
        {
            await service.CreateAsync(request, request, CancellationToken.None);
            Assert.False(service.HoldsUnfinishedAttempt);
        }

        var failed = new Rig(Failure.StartFails);
        var held = failed.Service;
        await Assert.ThrowsAnyAsync<Exception>(() => held.CreateAsync(request, request, CancellationToken.None));
        Assert.True(held.HoldsUnfinishedAttempt);

        await held.DisposeAsync();

        Assert.False(held.HoldsUnfinishedAttempt);
        Assert.True(failed.Storage.Disposed);
    }

    [Fact]
    public async Task AReopenHoldsTheAttemptWhenItFailsAfterTheStorageWasOpenedAndNotBefore()
    {
        var missing = new Rig(Failure.None) { Storage = { OpenFails = true } };
        await using (var service = missing.Service)
        {
            await Assert.ThrowsAnyAsync<Exception>(() => service.ReconnectAsync(request, request, CancellationToken.None));
            Assert.False(service.HoldsUnfinishedAttempt);
        }

        var broken = new Rig(Failure.OwnerCreationFails);
        broken.Storage.Retain(new RuntimeSession(29, request.Name));
        await using var reopening = broken.Service;
        await Assert.ThrowsAnyAsync<Exception>(() => reopening.ReconnectAsync(request, request, CancellationToken.None));
        Assert.True(reopening.HoldsUnfinishedAttempt);
    }

    private sealed class Rig
    {
        public Rig(Failure failure)
        {
            Cancellation = new CancellationTokenSource();
            Storage = new FakeStorage { CreateFails = failure == Failure.StorageFailsToCreate };
            Runner = new FakeRunner { Collision = failure == Failure.NameCollisionBeforeStorage };
            var factory = new FakeFactory(failure, Cancellation);
            Runner.Owner = factory;
            Service = new OwnedSessionService(Storage, factory, new WslcClient(Runner));
        }

        public CancellationTokenSource Cancellation { get; }
        public FakeStorage Storage { get; }
        public FakeRunner Runner { get; }
        public OwnedSessionService Service { get; }
    }

    private sealed class FakeStorage : ISessionStorage, ISessionStorageLease
    {
        private RuntimeSession? retained;

        public bool CreateFails { get; init; }
        public bool OpenFails { get; set; }
        public bool Disposed { get; private set; }
        public string StoragePath => "private-storage";
        public RuntimeSession? ExpectedSession => retained;

        public void Retain(RuntimeSession session) => retained = session;

        public ISessionStorageLease CreateNew(SessionCreationRequest creation) =>
            CreateFails ? throw new IOException("storage failed") : this;

        public ISessionStorageLease OpenExisting(SessionCreationRequest creation) =>
            OpenFails || retained is null ? throw new IOException("nothing is retained") : this;

        public void MarkReady(RuntimeSession session) => retained = session;
        public void Rebind(RuntimeSession session) => retained = session;
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeFactory(Failure failure, CancellationTokenSource cancellation) : ISessionOwnerFactory
    {
        public bool Registered { get; private set; }

        public void EnsureCreateCapability()
        {
            if (failure == Failure.CapabilityRefusedBeforeStorage)
                throw new SessionCapabilityUnavailableException(["not qualified"]);
        }

        public ISessionOwner Create(SessionCreationRequest creation, string storagePath)
        {
            if (failure == Failure.OwnerCreationFails)
                throw new IOException("no owner");
            if (failure == Failure.CanceledAfterTheOwnerWasCreated)
                cancellation.Cancel();
            return new FakeOwner(this, failure == Failure.StartFails);
        }

        public void Register() => Registered = true;
    }

    private sealed class FakeOwner(FakeFactory factory, bool failStart) : ISessionOwner
    {
        public event Action? Terminated
        {
            add { }
            remove { }
        }

        public void Start()
        {
            if (failStart)
                throw new IOException("start failed");
            factory.Register();
        }

        public void Terminate() { }
        public void Dispose() { }
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public bool Collision { get; init; }
        public FakeFactory? Owner { get; set; }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            if (!arguments.SequenceEqual(["info", "--format", "json"]))
                return Task.FromResult(new CommandResult(1, "", "not allowed in a test"));
            var sessions = Collision || Owner?.Registered == true
                ? "[{\"ID\":29,\"Name\":\"PodWin\"}]"
                : "[]";
            return Task.FromResult(new CommandResult(0,
                "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" +
                sessions + "}}", ""));
        }
    }
}
