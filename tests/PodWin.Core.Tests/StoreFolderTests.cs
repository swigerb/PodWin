using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// The release check runs tools\New-StoreFolder.ps1 only after publication. These tests build the folder on every run, so a text
// that Partner Center would cut off or a missing picture fails here, not on the day of the release.
public sealed class StoreFolderTests : IDisposable
{
    private const string listingName = "PodWin-9.4.2-store-listing";
    private const string csvName = "PodWin-9.4.2-listing-import.csv";
    private const string lastPicture = "store-submission/screenshots/ja-JP/06-agentsandboxes-dark.png";
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private readonly string work = Directory.CreateTempSubdirectory("podwin-store-folder-").FullName;

    private string Folder => Path.Combine(work, "PodWin-9.4.2.0-store");

    private string Listing => Path.Combine(Folder, listingName);

    public void Dispose() => Directory.Delete(work, recursive: true);

    // The exact files that went to Partner Center, from versions whose tags can't build them.
    [Theory]
    [InlineData("1.5.0/PodWin-1.5.0-listing-en-us-import.csv", "60E9A7AD1CCEBA05DA506FBD60E9A1DA92DC4EFD861AAE0029A3F1ADD2290D0C")]
    [InlineData("2.0.1/PodWin-2.0.1-listing-import.csv", "9CC3E4C9501344676A42C97FD5CB158BFFD88D095619B9ACA5EA5C61A657BCAB")]
    public void ARecordedImportKeepsItsBytes(string file, string sha256) =>
        Assert.Equal(sha256, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Recorded(file)))));

    [Fact]
    public async Task TheFolderHasEverythingThatPartnerCenterTakesInTheRightLanguage()
    {
        // An earlier run and the release check left these. The script replaces its own files and keeps the package.
        Directory.CreateDirectory(Path.Combine(Listing, "screenshots"));
        File.WriteAllText(Path.Combine(Listing, csvName), "old");
        File.WriteAllText(Path.Combine(Listing, "screenshots", "en-US-01-containers-light.png"), "old");
        File.WriteAllText(Path.Combine(Folder, "PodWin.msixupload"), "package");

        var (exitCode, output) = await BuildAsync(SourceTree.Root());

        Assert.True(exitCode == 0, output);
        var csv = Path.Combine(Listing, csvName);
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(csv)[..3]);
        var rows = ReadRows(csv);
        Assert.Equal(["Field", "ID", "Type (Type)", "default", "en-us", "de-de", "es-es", "fr-fr", "ja-jp"], rows[0]);
        // The import of 1.5.0 was made from an export, so its first columns are those of Partner Center. It ends with empty rows.
        var exported = ReadRows(Recorded("1.5.0/PodWin-1.5.0-listing-en-us-import.csv")).Where(row => row[0].Length > 0)
            .ToDictionary(row => row[0], row => row[1..3]);
        var sources = locales.Select(locale => (SourceTree.Read($"store-submission/{locale}.md") +
            SourceTree.Read($"store-submission/screenshot-captions/{locale}.txt")).ReplaceLineEndings("\n")).ToArray();
        var files = new List<string> { csvName };
        foreach (var row in rows[1..])
        {
            Assert.Equal(exported[row[0]], row[1..3]);
            Assert.Equal("", row[3]);
            for (var language = 0; language < locales.Length; language++)
            {
                var value = row[4 + language];
                Assert.NotEqual("", value);
                var picture = Regex.Match(row[0], "^DesktopScreenshot([1-6])$");
                if (!picture.Success)
                {
                    Assert.Contains(value, sources[language], StringComparison.Ordinal);
                    continue;
                }

                var prefix = $"{listingName}/screenshots/{locales[language]}-";
                Assert.StartsWith($"{prefix}0{picture.Groups[1].Value}-", value, StringComparison.Ordinal);
                files.Add(value[(listingName.Length + 1)..]);
                Assert.Equal(
                    File.ReadAllBytes(InRoot($"store-submission/screenshots/{locales[language]}/{value[prefix.Length..]}")),
                    File.ReadAllBytes(Path.Combine(Folder, value)));
            }
        }

        // The four texts, six pictures, six captions and twenty features, and no other file in the folder that is uploaded.
        Assert.Equal(1 + 4 + 6 + 6 + 20, rows.Length);
        Assert.Equal(files.Order(), Directory.EnumerateFiles(Listing, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Listing, file).Replace('\\', '/')).Order());

        var guide = SourceTree.Read("docs/distribution/store-listing.md").ReplaceLineEndings("\n");
        foreach (var (file, limit) in new[] { ("runFullTrust.txt", 500), ("notes-for-certification.txt", 4000) })
        {
            var text = File.ReadAllText(Path.Combine(Folder, file));
            Assert.InRange(text.Length, 1, limit);
            Assert.Contains($"```text\n{text}\n```", guide, StringComparison.Ordinal);
        }

        var steps = File.ReadAllText(Path.Combine(Folder, "STEPS.txt")).Split("\r\n").Select(line => line.Trim()).ToArray();
        Assert.Contains(Listing, steps);
        Assert.Contains(Path.Combine(Folder, "PodWin.msixupload"), steps);
        Assert.Equal("package", File.ReadAllText(Path.Combine(Folder, "PodWin.msixupload")));
    }

    [Theory]
    [InlineData("a text that Partner Center cuts off", "has 501 characters")]
    [InlineData("a picture that is too small", "at least 1366 x 768")]
    [InlineData("a missing picture", "missing or out of order")]
    [InlineData("a file that isn't for Partner Center", "Move this file out of the listing folder")]
    public async Task AFaultStopsTheScriptBeforeItWritesAnything(string fault, string message)
    {
        // The script reads the files of the folder above its own, so a copy of it reads these copies.
        var source = Path.Combine(work, "source");
        foreach (var file in Directory.EnumerateFiles(InRoot("store-submission"), "*", SearchOption.AllDirectories)
                     .Append(InRoot("docs/distribution/store-listing.md")).Append(InRoot("tools/New-StoreFolder.ps1")))
        {
            var copy = Path.Combine(source, Path.GetRelativePath(SourceTree.Root(), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        Directory.CreateDirectory(Listing);
        File.WriteAllText(Path.Combine(Listing, csvName), "the last import");
        switch (fault)
        {
            case "a text that Partner Center cuts off":
                var guide = Path.Combine(source, "docs", "distribution", "store-listing.md");
                File.WriteAllText(guide, Regex.Replace(File.ReadAllText(guide), @"(?s)(\(runFullTrust\)\s+```text\r?\n).*?(\r?\n```)",
                    "${1}" + new string('x', 501) + "${2}"));
                break;
            case "a picture that is too small":
                File.WriteAllBytes(Path.Combine(source, lastPicture), Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
                break;
            case "a missing picture":
                File.Delete(Path.Combine(source, lastPicture));
                break;
            default:
                File.WriteAllText(Path.Combine(Listing, "notes.txt"), "private");
                break;
        }

        var before = Files();
        var (exitCode, output) = await BuildAsync(source);

        Assert.NotEqual(0, exitCode);
        // PowerShell colors an error and wraps it at the width of the window.
        Assert.Contains(message, Regex.Replace(Regex.Replace(output, @"\e\[[0-9;]*m", ""), @"[\s|]+", " "), StringComparison.Ordinal);
        Assert.Equal(before, Files());

        string[] Files() => [.. Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories).Order()
            .Select(file => file + "=" + File.ReadAllText(file))];
    }

    private static string InRoot(string file) => Path.Combine(SourceTree.Root(), file);

    private static string Recorded(string file) => InRoot("store-submission/listing-imports/" + file);

    // A row ends with CR LF. A line in a value ends with LF.
    private static string[][] ReadRows(string csv) =>
        [.. File.ReadAllText(csv).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(row => Regex
            .Matches(row, "(?:^|,)(?:\"(?<quoted>(?:[^\"]|\"\")*)\"|(?<plain>[^,\"]*))")
            .Select(cell => cell.Groups["quoted"].Success
                ? cell.Groups["quoted"].Value.Replace("\"\"", "\"", StringComparison.Ordinal)
                : cell.Groups["plain"].Value).ToArray())];

    private async Task<(int ExitCode, string Output)> BuildAsync(string source)
    {
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     "-NoLogo", "-NoProfile", "-NonInteractive", "-File", Path.Combine(source, "tools", "New-StoreFolder.ps1"),
                     "-Version", "9.4.2", "-Destination", Folder,
                 })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
