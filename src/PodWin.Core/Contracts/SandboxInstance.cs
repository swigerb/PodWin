namespace PodWin.Core.Contracts;

public enum SandboxState { Unknown, Running, Stopping, Stopped, Destroyed }

// Observed state of one sandbox. TokensUsed null means usage is unavailable,
// not zero.
public sealed record SandboxInstance(Guid Id, string ContainerId, SandboxState State,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, long? TokensUsed);
