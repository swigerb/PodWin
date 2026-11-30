namespace PodWin.Core.Contracts;

// Result of a sandboxed command. Standard output and error are sensitive,
// memory-only text bounded by the request's output budget.
public sealed record ExecResult(int ExitCode, string StandardOutput,
    string StandardError, bool OutputTruncated)
{
    // Null means the producer supplied no accounting (for example a test fake).
    public ExecStreamAccounting? StandardOutputAccounting { get; init; }

    public ExecStreamAccounting? StandardErrorAccounting { get; init; }

    // Null when no cumulative budget was applied (for example a test fake).
    public ExecOutputBudget? OutputBudget { get; init; }
}
