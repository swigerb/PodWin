using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PodWin.Core.Tests;

public sealed class StoreListingImportTests
{
    private static readonly string[] featureBullets =
    [
        "Feature 1",
        "Feature 2",
        "Feature 3",
        "Feature 4",
        "Feature 5",
        "Feature 6",
        "Feature 7",
        "Feature 8",
        "Feature 9",
        "Feature 10",
        "Feature 11",
        "Feature 12",
        "Feature 13",
        "Feature 14",
        "Feature 15",
        "Feature 16",
        "Feature 17",
        "Feature 18",
        "Feature 19",
        "Feature 20",
    ];

    [Fact]
    public void Recorded150ListingImportHasExpectedBytes()
    {
        string path = Path.Combine(
            SourceTree.Root(),
            "store-submission",
            "listing-imports",
            "1.5.0",
            "PodWin-1.5.0-listing-en-us-import.csv");

        byte[] bytes = File.ReadAllBytes(path);

        Assert.Equal(33_054, bytes.Length);
        Assert.Equal(
            "60E9A7AD1CCEBA05DA506FBD60E9A1DA92DC4EFD861AAE0029A3F1ADD2290D0C",
            Convert.ToHexString(SHA256.HashData(bytes)));
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.NotEqual((byte)'\n', bytes[^1]);
    }

    [Fact]
    public async Task UnchangedExportRoundTripsByteForByte()
    {
        using var fixture = new Fixture();
        fixture.WriteEnglishSubmission();
        byte[] expected = fixture.WriteExport(
            description: fixture.Description,
            releaseNotes: fixture.ReleaseNotes,
            features: featureBullets,
            forceQuoteFeature1: true);

        PowerShellResult result = await fixture.RunAsync();

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(expected, File.ReadAllBytes(fixture.OutputPath));
    }

    [Fact]
    public async Task GeneratorChangesOnlyMappedLocalizedCells()
    {
        using var fixture = new Fixture(languageColumns: ["en-us", "de"]);
        fixture.Description = "New description, with a comma\nand a second line.";
        fixture.ReleaseNotes = "New release notes.";
        string[] features = featureBullets.Select((value, index) =>
            index == 6 ? "Changed feature, with a comma" : value).ToArray();
        fixture.WriteEnglishSubmission(features: features);
        fixture.WriteSubmission(
            "de-DE",
            "Neue Beschreibung",
            "Neue Versionshinweise",
            features.Select(value => "DE " + value).ToArray());
        fixture.WriteExport(
            languageValues: new Dictionary<string, (string Description, string ReleaseNotes, string[] Features)>
            {
                ["en-us"] = ("Old description", "Old release notes", featureBullets),
                ["de"] = ("Alte Beschreibung", "Alte Versionshinweise", featureBullets),
            });

        PowerShellResult result = await fixture.RunAsync();

        Assert.True(result.ExitCode == 0, result.Output);
        byte[] expected = fixture.BuildExport(
            languageValues: new Dictionary<string, (string Description, string ReleaseNotes, string[] Features)>
            {
                ["en-us"] = (fixture.Description, fixture.ReleaseNotes, features),
                ["de"] = (
                    "Neue Beschreibung",
                    "Neue Versionshinweise",
                    features.Select(value => "DE " + value).ToArray()),
            });
        Assert.Equal(expected, File.ReadAllBytes(fixture.OutputPath));
    }

    [Theory]
    [InlineData("header", "Unexpected Store listing CSV header")]
    [InlineData("missing", "Missing Store listing row")]
    [InlineData("duplicate", "Duplicate Store listing row")]
    [InlineData("carriage-return", "carriage return inside a CSV value")]
    public async Task GeneratorRefusesInvalidExport(string mutation, string expectedError)
    {
        using var fixture = new Fixture();
        fixture.WriteEnglishSubmission();
        fixture.WriteExport(
            description: fixture.Description,
            releaseNotes: fixture.ReleaseNotes,
            features: featureBullets);

        fixture.MutateExport(mutation);

        PowerShellResult result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expectedError, result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    [Theory]
    [InlineData("description", 10_001, "Description exceeds the 10000-character limit")]
    [InlineData("release-notes", 1_501, "ReleaseNotes exceeds the 1500-character limit")]
    [InlineData("feature", 201, "Feature 1 exceeds the 200-character limit")]
    public async Task GeneratorRefusesOverLimitLocalizedValues(
        string section,
        int length,
        string expectedError)
    {
        using var fixture = new Fixture();
        string description = section == "description" ? new string('d', length) : fixture.Description;
        string releaseNotes = section == "release-notes" ? new string('r', length) : fixture.ReleaseNotes;
        string[] features = featureBullets.ToArray();
        if (section == "feature")
            features[0] = new string('f', length);
        fixture.WriteEnglishSubmission(description, releaseNotes, features);
        fixture.WriteExport(
            description: fixture.Description,
            releaseNotes: fixture.ReleaseNotes,
            features: featureBullets);

        PowerShellResult result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expectedError, result.Output, StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.OutputPath));
    }

    private sealed class Fixture : IDisposable
    {
        private static readonly Encoding utf8 = new UTF8Encoding(false);
        private readonly string[] languageColumns;

        public Fixture(params string[] languageColumns)
        {
            this.languageColumns = languageColumns is { Length: > 0 }
                ? languageColumns
                : ["en-us"];
            Root = Path.Combine(
                Path.GetTempPath(),
                "podwin-store-listing-import-tests",
                Guid.NewGuid().ToString("N"));
            SubmissionDirectory = Path.Combine(Root, "store-submission");
            ExportPath = Path.Combine(Root, "export.csv");
            OutputPath = Path.Combine(Root, "output", "import.csv");
            System.IO.Directory.CreateDirectory(SubmissionDirectory);
        }

        public string Root { get; }
        public string SubmissionDirectory { get; }
        public string ExportPath { get; }
        public string OutputPath { get; }
        public string Description { get; set; } = "Description\nwith a second line.";
        public string ReleaseNotes { get; set; } = "Release notes.";

        public void WriteEnglishSubmission(
            string? description = null,
            string? releaseNotes = null,
            string[]? features = null) =>
            WriteSubmission(
                "en-US",
                description ?? Description,
                releaseNotes ?? ReleaseNotes,
                features ?? featureBullets);

        public void WriteSubmission(
            string locale,
            string description,
            string releaseNotes,
            string[] features)
        {
            string content =
                $"# {locale}\r\n\r\n" +
                $"## Description\r\n\r\n```text\r\n{description}\r\n```\r\n\r\n" +
                $"## Feature bullets\r\n\r\n```text\r\n{string.Join("\r\n", features)}\r\n```\r\n\r\n" +
                $"## What's new\r\n\r\n```text\r\n{releaseNotes}\r\n```\r\n";
            File.WriteAllText(Path.Combine(SubmissionDirectory, locale + ".md"), content, utf8);
        }

        public byte[] WriteExport(
            string? description = null,
            string? releaseNotes = null,
            string[]? features = null,
            bool forceQuoteFeature1 = false,
            Dictionary<string, (string Description, string ReleaseNotes, string[] Features)>?
                languageValues = null)
        {
            byte[] bytes = BuildExport(
                description,
                releaseNotes,
                features,
                forceQuoteFeature1,
                languageValues);
            File.WriteAllBytes(ExportPath, bytes);
            return bytes;
        }

        public byte[] BuildExport(
            string? description = null,
            string? releaseNotes = null,
            string[]? features = null,
            bool forceQuoteFeature1 = false,
            Dictionary<string, (string Description, string ReleaseNotes, string[] Features)>?
                languageValues = null)
        {
            var values = languageValues ??
                new Dictionary<string, (string Description, string ReleaseNotes, string[] Features)>
                {
                    ["en-us"] = (
                        description ?? "Old description",
                        releaseNotes ?? "Old release notes",
                        features ?? featureBullets),
                };
            var rows = new List<string>
            {
                string.Join(",", ["Field", "ID", "Type (Type)", "default", .. languageColumns]),
            };
            AddRow(
                rows,
                "Description",
                "2",
                column => values[column].Description,
                forceQuoteFeature1: false);
            AddRow(
                rows,
                "ReleaseNotes",
                "3",
                column => values[column].ReleaseNotes,
                forceQuoteFeature1: false);
            for (int index = 0; index < featureBullets.Length; index++)
            {
                int featureIndex = index;
                AddRow(
                    rows,
                    $"Feature{index + 1}",
                    (700 + index).ToString(CultureInfo.InvariantCulture),
                    column => values[column].Features[featureIndex],
                    forceQuoteFeature1 && index == 0);
            }
            rows.Add(string.Join(",", ["Trailer", "900", "Url", .. Enumerable.Repeat(
                string.Empty,
                languageColumns.Length + 1)]));
            string text = string.Join("\r\n", rows);
            return [.. Encoding.UTF8.GetPreamble(), .. utf8.GetBytes(text)];
        }

        public void MutateExport(string mutation)
        {
            string text = utf8.GetString(File.ReadAllBytes(ExportPath)[3..]);
            text = mutation switch
            {
                "header" => text.Replace(
                    "Field,ID,Type (Type),default",
                    "Field,Unexpected,Type (Type),default",
                    StringComparison.Ordinal),
                "missing" => RemoveRow(text, "Feature20"),
                "duplicate" => text + "\r\n" + FindRow(text, "Feature20"),
                "carriage-return" => text.Replace(
                    CsvField(Description),
                    "\"carriage\rreturn\"",
                    StringComparison.Ordinal),
                _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
            };
            File.WriteAllBytes(ExportPath, [.. Encoding.UTF8.GetPreamble(), .. utf8.GetBytes(text)]);
        }

        public async Task<PowerShellResult> RunAsync()
        {
            string script = Path.Combine(SourceTree.Root(), "tools", "New-StoreListingImport.ps1");
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in new[]
                     {
                         "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script,
                         "-ExportPath", ExportPath,
                         "-SubmissionDirectory", SubmissionDirectory,
                         "-OutputPath", OutputPath,
                     })
            {
                start.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(start) ??
                throw new InvalidOperationException("pwsh did not start.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return new PowerShellResult(process.ExitCode, (await stdout) + await stderr);
        }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Root, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        private void AddRow(
            List<string> rows,
            string field,
            string id,
            Func<string, string> localizedValue,
            bool forceQuoteFeature1)
        {
            var cells = new List<string>
            {
                field,
                id,
                "Text",
                string.Empty,
            };
            foreach (string column in languageColumns)
                cells.Add(CsvField(localizedValue(column), forceQuoteFeature1));
            rows.Add(string.Join(",", cells));
        }

        private static string FindRow(string text, string field) =>
            text.Split("\r\n").Single(line => line.StartsWith(field + ",", StringComparison.Ordinal));

        private static string RemoveRow(string text, string field)
        {
            string row = FindRow(text, field);
            return text.Replace(row + "\r\n", "", StringComparison.Ordinal);
        }
    }

    private static string CsvField(string value, bool forceQuote = false)
    {
        bool quote = forceQuote || value.Contains(',')
            || value.Contains('"')
            || value.Contains('\r')
            || value.Contains('\n');
        return quote ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private sealed record PowerShellResult(int ExitCode, string Output);
}
