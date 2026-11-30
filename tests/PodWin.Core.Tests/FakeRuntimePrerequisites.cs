using PodWin.Core;

namespace PodWin.Core.Tests;

internal sealed class FakeRuntimePrerequisites : IRuntimePrerequisites
{
    public RuntimePrerequisiteReport Report { get; set; } = new(Array.Empty<RuntimePrerequisiteIssue>());
    public List<RuntimeOperation> Calls { get; } = [];

    public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add(operation);
        return Task.FromResult(Report);
    }
}
