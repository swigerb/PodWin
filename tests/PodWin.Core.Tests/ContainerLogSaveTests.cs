using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerLogSaveTests
{
    [Fact]
    public void ProductionUsesTheElevationSafePickerWithoutLegacyInterop()
    {
        string root = SourceTree.Root();
        string sourceRoot = Path.Combine(root, "src");
        var files = Directory.GetFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToArray();
        var violations = files
            .SelectMany(path => FindLegacyPickerUsage(
                Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllText(path)))
            .ToArray();

        Assert.True(violations.Length == 0,
            "Legacy picker usage remains:" + Environment.NewLine + string.Join(Environment.NewLine, violations));

        string logs = StripComments(File.ReadAllText(
            Path.Combine(sourceRoot, "PodWin.App", "ContainerLogsView.xaml.cs")));
        Assert.Contains("using Microsoft.Windows.Storage.Pickers;", logs);
        Assert.Matches(@"new\s+FileSavePicker\s*\(\s*ownerWindowId\s*\)", logs);
        Assert.Contains(
            "picker.FileTypeChoices.Add(Strings.GetString(\"ContainerLogsTextFileType\"), [\".txt\"]);",
            logs);
        Assert.Contains("picker.SuggestedFileName = \"container-logs\";", logs);
        AssertSaveHandlerContracts(logs);
    }

    [Fact]
    public void LegacyPickerScannerHandlesNamespaceImportsCommentsAndStrings()
    {
        Assert.Empty(FindLegacyPickerUsage("src/ignored.cs",
            "/* Windows.Storage.Pickers */ // InitializeWithWindow"));
        Assert.Empty(FindLegacyPickerUsage("src/string.cs",
            """var text = "Windows.Storage.Pickers InitializeWithWindow";"""));
        Assert.NotEmpty(FindLegacyPickerUsage("src/qualified.cs",
            "new Windows.Storage.Pickers.FileSavePicker();"));
        Assert.NotEmpty(FindLegacyPickerUsage("src/relative.cs",
            "using Windows.Storage; var picker = new Pickers.FileOpenPicker();"));
        Assert.NotEmpty(FindLegacyPickerUsage("src/after-string.cs",
            """using Windows.Storage; var help = "https://example.test/a"; new Pickers.FileOpenPicker();"""));
        Assert.Empty(FindLegacyPickerUsage("src/qualified-member.cs",
            "using Windows.Storage; var picker = new Other.Pickers.FileOpenPicker();"));

        string violation = Assert.Single(FindLegacyPickerUsage("src/PodWin.App/Relative.cs",
            "using Windows.Storage; new Pickers.FileOpenPicker();"));
        Assert.StartsWith("src/PodWin.App/Relative.cs:", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpectedPickerAndPathFailuresAreClassifiedWithoutHidingUnexpectedFailures()
    {
#pragma warning disable CA2201 // Windows Runtime picker failures can surface as COMException.
        Exception[] failures =
        [
            new COMException("picker failed"),
            new ArgumentException("location has no file-system path"),
            new IOException("write failed"),
            new UnauthorizedAccessException("access denied")
        ];
#pragma warning restore CA2201

        Assert.All(failures, failure => Assert.True(ContainerLogSave.IsExpectedFailure(failure)));
        Assert.False(ContainerLogSave.IsExpectedFailure(new InvalidOperationException("unexpected")));
    }

    private static void AssertSaveHandlerContracts(string source)
    {
        string save = source.Split("private async void Save_Click", 2)[1]
            .Split("private bool RequireSecretsAcknowledgment", 2)[0];
        AssertBefore(save, "if (!RequireSecretsAcknowledgment())", "new FileSavePicker");
        Assert.Contains("string.IsNullOrEmpty(path)", save);
        Assert.Contains(
            "ContainerLogSaveOutcome outcome = await ContainerLogSave.TrySaveAsync(path, text);",
            save);
        Assert.Contains(
            "SetActionStatus(Strings.GetString(ContainerLogSave.StatusResourceName(outcome)));",
            save);
        Assert.DoesNotContain("SetActionStatus(Strings.GetString(\"ContainerLogsSaved\"));", save);
        Assert.Contains("picker.ShowOverwritePrompt = true;", save);
        Assert.Contains("catch (Exception ex) when (ContainerLogSave.IsExpectedFailure(ex))", save);
        string beforeStatus = save[..save.IndexOf("SetActionStatus(", StringComparison.Ordinal)];
        Assert.DoesNotContain("ConfigureAwait(false)", beforeStatus);
    }

    [Fact]
    public async Task SaveWritesExactUtf8WithBomAndOverwritesOnlyTheChosenFile()
    {
        string directory = Path.Combine(
            Path.GetTempPath(), $"container-log-save-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string chosen = Path.Combine(directory, "chosen.txt");
            string sibling = Path.Combine(directory, "unrelated.txt");
            const string text = "first line\n[stdout] μ and 🔒\nlast line";
            await File.WriteAllTextAsync(chosen, "a longer previous value that must not remain",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(sibling, "leave unchanged",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            ContainerLogSaveOutcome outcome = await ContainerLogSave.TrySaveAsync(chosen, text);

            Assert.Equal(ContainerLogSaveOutcome.Saved, outcome);
            Assert.Equal("ContainerLogsSaved", ContainerLogSave.StatusResourceName(outcome));
            byte[] expected =
            [
                0xEF, 0xBB, 0xBF,
                .. new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text)
            ];
            Assert.Equal(expected, await File.ReadAllBytesAsync(chosen));
            Assert.Equal("leave unchanged", await File.ReadAllTextAsync(sibling));
            Assert.Equal(2, Directory.GetFiles(directory).Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public Task IoFailureYieldsTheSaveFailedStatus() =>
        AssertSaveFailure(new IOException("write failed"));

    [Fact]
    public Task UnauthorizedFailureYieldsTheSaveFailedStatus() =>
        AssertSaveFailure(new UnauthorizedAccessException("access denied"));

    private static async Task AssertSaveFailure(Exception failure)
    {
        ContainerLogSaveOutcome outcome = await ContainerLogSave.TrySaveAsync(
            "chosen.txt", "logs", (_, _, _, _) => Task.FromException(failure));

        Assert.Equal(ContainerLogSaveOutcome.Failed, outcome);
        Assert.Equal("ContainerLogsSaveFailed", ContainerLogSave.StatusResourceName(outcome));
    }

    private static string[] FindLegacyPickerUsage(string path, string source)
    {
        string code = StripCommentsAndStrings(source);
        var failures = new List<string>();
        if (Regex.IsMatch(code, @"(?<![A-Za-z0-9_.])Windows\.Storage\.Pickers\b"))
            failures.Add($"{path}: Windows.Storage.Pickers remains in code.");
        if (code.Contains("InitializeWithWindow", StringComparison.Ordinal))
            failures.Add($"{path}: InitializeWithWindow remains in code.");
        bool importsWindowsStorage = Regex.IsMatch(code,
            @"\b(?:global\s+)?using\s+(?:global\s*::\s*)?Windows\s*\.\s*Storage\s*;");
        if (importsWindowsStorage && Regex.IsMatch(code, @"(?<![A-Za-z0-9_.])Pickers\s*\.",
                RegexOptions.CultureInvariant))
            failures.Add($"{path}: Windows.Storage picker is used through a namespace-relative Pickers qualifier.");
        return failures.ToArray();
    }

    private static string StripComments(string source) => SanitizeSource(source, stripStrings: false);

    private static string StripCommentsAndStrings(string source) => SanitizeSource(source, stripStrings: true);

    private static string SanitizeSource(string source, bool stripStrings)
    {
        var result = new StringBuilder(source.Length);
        for (int index = 0; index < source.Length;)
        {
            if (source.AsSpan(index).StartsWith("//"))
            {
                index += 2;
                while (index < source.Length && source[index] is not '\r' and not '\n')
                    index++;
                continue;
            }
            if (source.AsSpan(index).StartsWith("/*"))
            {
                index += 2;
                while (index < source.Length - 1 &&
                       !source.AsSpan(index).StartsWith("*/"))
                {
                    AppendStrippedCharacter(result, source[index++]);
                }
                if (index < source.Length - 1)
                    index += 2;
                else
                    index = source.Length;
                continue;
            }
            if (TryReadStringOrCharacter(source, index, out int end))
            {
                if (stripStrings)
                    AppendStrippedRange(result, source, index, end);
                else
                    result.Append(source, index, end - index);
                index = end;
                continue;
            }
            result.Append(source[index++]);
        }
        return result.ToString();
    }

    private static bool TryReadStringOrCharacter(string source, int start, out int end)
    {
        end = start;
        int openingQuote = start;
        bool verbatim = false;
        int rawQuoteCount = 0;
        if (source[start] == '@' && start + 1 < source.Length &&
            source[start + 1] is '"' or '\'')
        {
            openingQuote = start + 1;
            verbatim = true;
        }
        else if (source[start] == '$' && start + 1 < source.Length)
        {
            openingQuote = start + 1;
            if (source[openingQuote] == '@' && openingQuote + 1 < source.Length)
            {
                openingQuote++;
                verbatim = true;
            }
        }
        else if (source[start] == '@' && start + 2 < source.Length &&
                 source[start + 1] == '$')
        {
            openingQuote = start + 2;
            verbatim = true;
        }

        if (source[start] != '"' && source[start] != '\'' &&
            openingQuote == start)
            return false;

        char quote = source[openingQuote];
        if (quote is not '"' and not '\'')
            return false;

        if (quote == '"')
        {
            rawQuoteCount = CountCharacter(source, openingQuote, '"');
            if (rawQuoteCount >= 3)
            {
                end = source.IndexOf(new string('"', rawQuoteCount),
                    openingQuote + rawQuoteCount, StringComparison.Ordinal);
                end = end < 0 ? source.Length : end + rawQuoteCount;
                return true;
            }
        }

        for (int index = openingQuote + 1; index < source.Length; index++)
        {
            if (!verbatim && source[index] == '\\')
            {
                index++;
                continue;
            }
            if (source[index] != quote)
                continue;
            if (verbatim && index + 1 < source.Length && source[index + 1] == quote)
            {
                index++;
                continue;
            }
            end = index + 1;
            return true;
        }
        end = source.Length;
        return true;
    }

    private static int CountCharacter(string source, int start, char character)
    {
        int end = start;
        while (end < source.Length && source[end] == character)
            end++;
        return end - start;
    }

    private static void AppendStrippedRange(
        StringBuilder result, string source, int start, int end)
    {
        for (int index = start; index < end; index++)
            AppendStrippedCharacter(result, source[index]);
    }

    private static void AppendStrippedCharacter(StringBuilder result, char character)
    {
        result.Append(character is '\r' or '\n' ? character : ' ');
    }

    private static void AssertBefore(string source, string required, string later)
    {
        int requiredIndex = source.IndexOf(required, StringComparison.Ordinal);
        int laterIndex = source.IndexOf(later, StringComparison.Ordinal);
        Assert.True(requiredIndex >= 0 && laterIndex > requiredIndex,
            $"Expected {required} before {later}.");
    }
}
