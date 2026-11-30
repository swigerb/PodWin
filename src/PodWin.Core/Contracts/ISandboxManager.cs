using System.Collections.Immutable;

namespace PodWin.Core.Contracts;

// Owns the App-held sandbox registry. Wired only after exact API, ownership,
// enforcement, and specific-consent gates are verified; production admission
// denies create/exec/destroy until the Task 4 UI supplies fresh consent.
public interface ISandboxManager : IAsyncDisposable
{
    event EventHandler? Changed;
    Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token);
    Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token);
    Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token);
    Task KillAsync(Guid id, CancellationToken token); // UI only; no disk deletion.
    Task DestroyAsync(Guid id, CancellationToken token);
}
