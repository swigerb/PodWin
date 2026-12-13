using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

public sealed class SandboxUserApproval
{
    private readonly object consumeLock = new();
    private bool consumed;
    private Guid? id;

    private SandboxUserApproval(
        SandboxOperation operation, SandboxConfig config, Guid? id, ImmutableArray<string> argv)
    {
        Operation = operation;
        Config = config;
        this.id = id;
        Argv = argv;
    }

    public static SandboxUserApproval ForCreate(SandboxConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new(SandboxOperation.Create, config, null, []);
    }

    public static SandboxUserApproval ForExecute(
        SandboxConfig config, Guid id, ImmutableArray<string> argv)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (id == Guid.Empty)
            throw new ArgumentException("A nonempty sandbox identifier is required.", nameof(id));
        if (argv.IsDefault)
            throw new ArgumentException("Command arguments are required.", nameof(argv));
        return new(SandboxOperation.Execute, config, id, argv);
    }

    public static SandboxUserApproval ForDestroy(SandboxConfig config, Guid id)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (id == Guid.Empty)
            throw new ArgumentException("A nonempty sandbox identifier is required.", nameof(id));
        return new(SandboxOperation.Destroy, config, id, []);
    }

    public SandboxOperation Operation { get; }
    public SandboxConfig Config { get; }
    public Guid? Id
    {
        get
        {
            lock (consumeLock)
                return id;
        }
    }

    public ImmutableArray<string> Argv { get; }
    public bool IsConsumed
    {
        get
        {
            lock (consumeLock)
                return consumed;
        }
    }

    public ISandboxAuthorizationLease Consume(
        SandboxOperation operation, SandboxConfig config, Guid id, ImmutableArray<string> argv,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(config);
        lock (consumeLock)
        {
            if (consumed
                || Operation != operation
                || !ReferenceEquals(Config, config)
                || id == Guid.Empty
                || (Operation != SandboxOperation.Create && this.id != id)
                || argv.IsDefault
                || !Argv.SequenceEqual(argv, StringComparer.Ordinal))
            {
                throw new SandboxConsentRequiredException("The human sandbox approval does not match this operation.");
            }
            if (Operation == SandboxOperation.Create)
                this.id = id;
            consumed = true;
            return NoopLease.Instance;
        }
    }

    private sealed class NoopLease : ISandboxAuthorizationLease
    {
        public static NoopLease Instance { get; } = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public interface ISandboxUserOperations
{
    Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token);
    Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token);
    Task DestroyAsync(SandboxUserApproval approval, CancellationToken token);
}
