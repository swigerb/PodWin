using System.Diagnostics;

namespace PodWin.Presentation;

public sealed record CrashGuidance(
    string MainInstruction,
    string Content,
    string Footer,
    bool OffersFolder,
    string? FolderToOpen,
    string MessageBoxText,
    uint MessageBoxStyle)
{
    public const int OpenFolderButtonId = 100;
    public const int IdOk = 1;

    public static CrashGuidance Create(bool saved, string? directoryPath, Func<string, bool> directoryExists)
    {
        const string mainInstruction = "PodWin ran into an unexpected error and must close.";
        if (saved && !string.IsNullOrWhiteSpace(directoryPath) &&
            Path.IsPathFullyQualified(directoryPath) && directoryExists(directoryPath))
        {
            const string footer =
                "Press Ctrl+C to copy this message, including the path. Later, choose " +
                "Settings > Privacy and diagnostics > Open logs folder.";
            var content = "A redacted diagnostic entry was saved to:\n" + directoryPath;
            return new(
                mainInstruction,
                content,
                footer,
                true,
                directoryPath,
                mainInstruction + "\n\n" + content +
                "\n\nSelect OK to open this folder. Select Cancel to close. PodWin closes either way.\n\n" +
                footer,
                0x111);
        }

        var fallbackContent = saved
            ? "A redacted diagnostic entry was saved. Reopen PodWin and choose " +
              "Settings > Privacy and diagnostics > Open logs folder."
            : "A diagnostic entry could not be saved. Check disk space and folder permissions for local app data, " +
              "then restart PodWin.";
        return new(
            mainInstruction,
            fallbackContent,
            string.Empty,
            false,
            null,
            mainInstruction + "\n\n" + fallbackContent,
            0x10);
    }

    public static ProcessStartInfo? OpenFolderCommand(string? folder, string windowsDirectory)
    {
        if (folder is null)
            return null;

        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(windowsDirectory, "explorer.exe"),
            UseShellExecute = false
        };
        start.ArgumentList.Add(folder);
        return start;
    }
}
