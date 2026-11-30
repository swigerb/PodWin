namespace PodWin.Core.Contracts;

// Immutable runtime and command limits. A null token budget means disabled; the
// contract makes no token measurement or enforcement claim. Output budgets are exact
// UTF-8 byte counts of returned stream text; they are not token counts.
public sealed record SandboxLimits
{
    public const int DefaultRuntimeTtlSeconds = 1800;
    public const int DefaultCommandTimeoutSeconds = 120;
    public const int DefaultOutputLimitBytes = 65536;
    public const int MinRuntimeTtlSeconds = 1;
    public const int MaxRuntimeTtlSeconds = 86400;
    public const int MinCommandTimeoutSeconds = 1;
    public const int MaxCommandTimeoutSeconds = 300;
    public const int MinOutputLimitBytes = 1;
    public const int MaxOutputLimitBytes = 1048576;
    public const int MinTokenBudget = 1;
    public const int MaxTokenBudget = 1000000;
    public const int DefaultCumulativeOutputBudgetBytes = 4194304;
    public const int MinCumulativeOutputBudgetBytes = 1;
    public const int MaxCumulativeOutputBudgetBytes = 67108864;

    public SandboxLimits(int runtimeTtlSeconds = DefaultRuntimeTtlSeconds,
        int commandTimeoutSeconds = DefaultCommandTimeoutSeconds,
        int outputLimitBytes = DefaultOutputLimitBytes,         int? tokenBudget = null,
                int cumulativeOutputBudgetBytes = DefaultCumulativeOutputBudgetBytes)
    {
        if (runtimeTtlSeconds is < MinRuntimeTtlSeconds or > MaxRuntimeTtlSeconds)
            throw new ArgumentOutOfRangeException(nameof(runtimeTtlSeconds), $"Runtime TTL must be {MinRuntimeTtlSeconds} to {MaxRuntimeTtlSeconds} seconds.");
        if (commandTimeoutSeconds is < MinCommandTimeoutSeconds or > MaxCommandTimeoutSeconds)
            throw new ArgumentOutOfRangeException(nameof(commandTimeoutSeconds), $"Command timeout must be {MinCommandTimeoutSeconds} to {MaxCommandTimeoutSeconds} seconds.");
        if (commandTimeoutSeconds > runtimeTtlSeconds)
            throw new ArgumentOutOfRangeException(nameof(commandTimeoutSeconds), "Command timeout must not exceed the runtime TTL.");
        if (outputLimitBytes is < MinOutputLimitBytes or > MaxOutputLimitBytes)
            throw new ArgumentOutOfRangeException(nameof(outputLimitBytes), $"Output budget must be {MinOutputLimitBytes} to {MaxOutputLimitBytes} bytes.");
        if (tokenBudget is not null && (tokenBudget.Value < MinTokenBudget || tokenBudget.Value > MaxTokenBudget))
            throw new ArgumentOutOfRangeException(nameof(tokenBudget), $"Token budget must be null or {MinTokenBudget} to {MaxTokenBudget}.");

        if (cumulativeOutputBudgetBytes is < MinCumulativeOutputBudgetBytes or > MaxCumulativeOutputBudgetBytes)
            throw new ArgumentOutOfRangeException(nameof(cumulativeOutputBudgetBytes), "Cumulative output budget must be 1 to 67108864 bytes.");

        CumulativeOutputBudgetBytes = cumulativeOutputBudgetBytes;
        RuntimeTtlSeconds = runtimeTtlSeconds;
        CommandTimeoutSeconds = commandTimeoutSeconds;
        OutputLimitBytes = outputLimitBytes;
        TokenBudget = tokenBudget;
    }

    public int RuntimeTtlSeconds { get; }
    public int CommandTimeoutSeconds { get; }
    public int OutputLimitBytes { get; }
    public int? TokenBudget { get; }
    public int CumulativeOutputBudgetBytes { get; }
}
