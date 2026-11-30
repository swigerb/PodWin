using System.Runtime.InteropServices;
using System.Text;

namespace PodWin.Presentation;

internal enum ContainerLogSaveOutcome
{
    Saved,
    Failed
}

internal delegate Task ContainerLogFileWriteAsync(
    string path, string text, Encoding encoding, CancellationToken cancellationToken);

internal static class ContainerLogSave
{
    private static readonly UTF8Encoding utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    internal static bool IsExpectedFailure(Exception exception) =>
        exception is COMException or ArgumentException or UnauthorizedAccessException or IOException;

    internal static Task<ContainerLogSaveOutcome> TrySaveAsync(
        string path, string text, CancellationToken cancellationToken = default) =>
        TrySaveAsync(path, text,
            static (selectedPath, selectedText, encoding, token) =>
                File.WriteAllTextAsync(selectedPath, selectedText, encoding, token),
            cancellationToken);

    internal static async Task<ContainerLogSaveOutcome> TrySaveAsync(
        string path, string text, ContainerLogFileWriteAsync writeAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(writeAsync);
        try
        {
            await writeAsync(path, text, utf8WithBom, cancellationToken).ConfigureAwait(false);
            return ContainerLogSaveOutcome.Saved;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ContainerLogSaveOutcome.Failed;
        }
    }

    internal static string StatusResourceName(ContainerLogSaveOutcome outcome) => outcome switch
    {
        ContainerLogSaveOutcome.Saved => "ContainerLogsSaved",
        ContainerLogSaveOutcome.Failed => "ContainerLogsSaveFailed",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };
}
