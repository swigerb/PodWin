using Microsoft.Win32.SafeHandles;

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
/// <param name="InputEndedEarly">WSLc took a part of the TAR and not the end of it: it stopped reading after the start of the file and before its end.</param>
public sealed record ContainerCopyProcessResult(
    int ExitCode, ContainerCopyProcessFailure Failure = ContainerCopyProcessFailure.None, bool InputEndedEarly = false);

/// <summary>
/// The TAR that a copy sends: a file that is complete, opened for reading only and standing at its start. WSLc gets it as
/// its standard input, and it has to be a file, so that a pipe is impossible by type. At tag 3.1.0 WSLc asks Windows for the
/// size of its standard input with <c>GetFileSizeEx</c> and sends that number to the engine as the <c>Content-Length</c> of
/// the upload (<c>CopyStdinToContainer</c> in src/windows/wslc/services/ContainerService.cpp, <c>UploadArchive</c> in
/// src/windows/wslcsession/WSLCContainer.cpp, <c>PutArchive</c> in src/windows/wslcsession/DockerHTTPClient.cpp). For a pipe
/// Windows answers with the bytes that happen to wait in the pipe at that moment, and WSLc cuts the copy off there: a 5 MB
/// file arrived with 81,920 bytes and WSLc failed with "unexpected EOF". When the pipe is still empty, WSLc sends no body and
/// exits with 0 although nothing was copied. For a file the size is right.
/// </summary>
/// <param name="File">
/// The handle of the file. It has to be a synchronous one, because the child and WSLc's service hold duplicates of one
/// file object and share its read position only then. The position tells how much of the file WSLc has taken.
/// </param>
/// <param name="Length">The length of the file in bytes.</param>
/// <param name="Taken">
/// Told how many bytes of the file WSLc has taken: 0 as soon as the process has started (from then on files may be in the
/// container), then while it runs, and once more after the process has ended or was stopped, so that the caller knows closely
/// where a canceled or failed copy ended. The service of WSLc can read a little more before it notices that the process is gone.
/// </param>
public sealed record ContainerCopyInput(SafeFileHandle File, long Length, Action<long> Taken);

/// <summary>
/// What a copy does with the binary streams of the process. For a copy from a container only <see cref="ReadOutput"/>
/// is set, for a copy to a container only <see cref="Input"/>. A callback that throws stops the process.
/// </summary>
public sealed record ContainerCopyStreams(
    ContainerCopyInput? Input = null,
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
