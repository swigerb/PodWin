namespace PodWin.Core.ContainerCopy;

/// <summary>What WSLc said went wrong, read from the fixed error names at the end of its error text. The text is never shown.</summary>
public enum ContainerCopyProcessFailure
{
    None,
    PathNotFound,
    ContainerNotFound,
    Other
}

/// <param name="ExitCode">The exit code of <c>wslc</c>. A copy is only complete when it is 0.</param>
/// <param name="InputEndedEarly">WSLc stopped reading the TAR before PodWin had written all of it.</param>
public sealed record ContainerCopyProcessResult(
    int ExitCode, ContainerCopyProcessFailure Failure = ContainerCopyProcessFailure.None, bool InputEndedEarly = false);

/// <summary>
/// What a copy does with the binary streams of the process. For a copy from a container only <see cref="ReadOutput"/>
/// is set, for a copy to a container only <see cref="WriteInput"/>. A callback that throws stops the process.
/// </summary>
public sealed record ContainerCopyStreams(
    Func<Stream, CancellationToken, Task>? WriteInput = null,
    Func<Stream, CancellationToken, Task>? ReadOutput = null);

/// <summary>
/// Runs one <c>wslc</c> process with binary streams. <see cref="CommandRunner"/> stays the way it is, for text and
/// small output. The arguments are the complete list, session first.
/// </summary>
public interface IContainerCopyProcess
{
    Task<ContainerCopyProcessResult> RunAsync(
        IReadOnlyList<string> arguments, ContainerCopyStreams streams, CancellationToken cancellationToken);
}
