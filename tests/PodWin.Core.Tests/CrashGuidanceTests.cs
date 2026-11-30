using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class CrashGuidanceTests
{
    [Fact]
    public void SavedExistingDirectoryOffersTheFolderAndCloseByDefault()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWin", "logs");
        var guidance = CrashGuidance.Create(true, directory, candidate =>
        {
            Assert.Equal(directory, candidate);
            return true;
        });

        Assert.Equal(directory, guidance.FolderToOpen);
        Assert.Equal("PodWin ran into an unexpected error and must close.", guidance.MainInstruction);
        Assert.Equal("A redacted diagnostic entry was saved to:\n" + directory, guidance.Content);
        Assert.Equal(
            "Press Ctrl+C to copy this message, including the path. Later, choose " +
            "Settings > Privacy and diagnostics > Open logs folder.",
            guidance.Footer);
        Assert.True(guidance.OffersFolder);
        Assert.Contains(directory, guidance.MessageBoxText, StringComparison.Ordinal);
        Assert.Contains("Settings > Privacy and diagnostics > Open logs folder",
            guidance.MessageBoxText, StringComparison.Ordinal);
        Assert.Contains("Select OK to open this folder", guidance.MessageBoxText, StringComparison.Ordinal);
        Assert.Equal(0x111u, guidance.MessageBoxStyle);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("relative", true)]
    [InlineData("C:\\PodWin\\missing", false)]
    public void SavedUnusableDirectoryDoesNotOfferTheFolder(string? directory, bool exists)
    {
        var guidance = CrashGuidance.Create(true, directory, _ => exists);

        Assert.Null(guidance.FolderToOpen);
        Assert.Equal("PodWin ran into an unexpected error and must close.", guidance.MainInstruction);
        Assert.Equal(
            "A redacted diagnostic entry was saved. Reopen PodWin and choose " +
            "Settings > Privacy and diagnostics > Open logs folder.",
            guidance.Content);
        Assert.Empty(guidance.Footer);
        Assert.False(guidance.OffersFolder);
        Assert.DoesNotContain("saved to:", guidance.Content, StringComparison.Ordinal);
        Assert.Contains("A redacted diagnostic entry was saved.", guidance.MessageBoxText, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(directory))
            Assert.DoesNotContain(directory, guidance.MessageBoxText, StringComparison.Ordinal);
        Assert.Equal(0x10u, guidance.MessageBoxStyle);
    }

    [Fact]
    public void UnsavedDoesNotInspectTheDirectory()
    {
        var inspected = false;
        var guidance = CrashGuidance.Create(false, Path.GetTempPath(), _ =>
        {
            inspected = true;
            return true;
        });

        Assert.Equal("PodWin ran into an unexpected error and must close.", guidance.MainInstruction);
        Assert.Equal(
            "A diagnostic entry could not be saved. Check disk space and folder permissions for local app data, " +
            "then restart PodWin.",
            guidance.Content);
        Assert.Empty(guidance.Footer);
        Assert.False(guidance.OffersFolder);
        Assert.Contains("could not be saved", guidance.MessageBoxText, StringComparison.Ordinal);
        Assert.DoesNotContain("was saved", guidance.MessageBoxText, StringComparison.Ordinal);
        Assert.Null(guidance.FolderToOpen);
        Assert.False(inspected);
        Assert.Equal(0x10u, guidance.MessageBoxStyle);
    }

    [Fact]
    public void OpenFolderCommandUsesExplorerWithOneArgument()
    {
        var windows = Path.Combine("C:\\", "Windows");
        var folder = Path.Combine(Path.GetTempPath(), "PodWin", "logs");
        var command = CrashGuidance.OpenFolderCommand(folder, windows);

        Assert.NotNull(command);
        Assert.Equal(Path.Combine(windows, "explorer.exe"), command.FileName);
        Assert.Equal(folder, Assert.Single(command.ArgumentList));
        Assert.False(command.UseShellExecute);
        Assert.Null(CrashGuidance.OpenFolderCommand(null, windows));
    }
}
