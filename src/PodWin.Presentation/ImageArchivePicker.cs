namespace PodWin.Presentation;

// A user-picked archive. Only the picker implementation ever sees a real file dialog.
public sealed record ImageArchivePick(string Path, string FileName, long Length);

public interface IImageArchivePicker
{
    // Returns null when the user dismisses the picker.
    Task<ImageArchivePick?> PickAsync(CancellationToken cancellationToken);
}
