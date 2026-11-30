namespace PodWin.Core;

public sealed record ImagePullRequest(string Reference, bool AllTags = false)
{
    public void Validate()
    {
        if (!ImageReferenceValidator.IsValid(Reference))
            throw new ArgumentException("Enter a repository with an optional tag or sha256 digest, without a URL scheme or credentials.");
        if (AllTags)
            throw new ImagePullRefusedException("Pulling all tags is not supported by the qualified SDK. Pull a specific tag instead.");
    }
}

public sealed class ImagePullRefusedException(string message) : InvalidOperationException(message);

public enum ImagePullStage { Unknown, Pulling, Waiting, Downloading, Verifying, Extracting, Complete }

public sealed record ImagePullProgress(ImagePullStage Stage, ulong CurrentBytes, ulong? TotalBytes)
{
    // Unknown stages and estimated totals must never become fabricated percentages.
    public static ImagePullProgress FromNative(int status, ulong current, ulong total) =>
        new(Enum.IsDefined((ImagePullStage)status) ? (ImagePullStage)status : ImagePullStage.Unknown,
            current, total == 0 || current > total ? null : total);
}

public interface IImagePullOwner
{
    /// <summary>Retain the native operation until it settles, including after cancellation.</summary>
    Task PullImageAsync(ImagePullRequest request, IProgress<ImagePullProgress> progress, CancellationToken cancellationToken);
}

public sealed class ImagePullException(int nativeHResult)
    : IOException($"Image pull failed (0x{nativeHResult:X8}). Check the repository/tag, registry access, network connection, and available disk space. Private registry sign-in is not available in PodWin yet. Refresh inventory before retrying; partial layers may remain.")
{
    public int NativeHResult { get; } = nativeHResult;
}

/// <summary>Cancellation is a request, not proof that native registry work was interrupted.</summary>
public static class ImagePullCompletion
{
    public static async Task WaitAsync(Task completion, Action cancel, CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(cancel);
        await completion.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
