using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class StoreUploadVerificationTests
{
    [Fact]
    public async Task ReleaseCheckRehearsesTheOwnerHandoffWithoutLiveServices()
    {
        using var fixture = UploadFixture.Create();
        var result = await fixture.RunScriptAsync(
            Path.Combine(SourceTree.Root(), "tests", "PodWin.Core.Tests", "StoreReleaseCheck.Tests.ps1"),
            ["-FixtureRoot", Path.GetDirectoryName(fixture.Upload)!]);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Contains("Offline release handoff complete", result.Output, StringComparison.Ordinal);
        Assert.Contains(fixture.PayloadCalls(), line => line.StartsWith("x64|", StringComparison.Ordinal));
        Assert.Contains(fixture.PayloadCalls(), line => line.StartsWith("arm64|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task VerifierExtractsAndProvesTheUploadAndCallsPayloadValidationForBothArchitectures()
    {
        using var fixture = UploadFixture.Create();

        PowerShellResult result = await fixture.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(2, fixture.ExtractedPackages().Length);
        Assert.Equal(
            ["arm64", "x64"],
            fixture.PayloadCalls().Select(call => call.Split('|')[0]).Order().ToArray());
        using JsonDocument verification = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(fixture.OutputDirectory, "upload-verification.json")));
        Assert.Equal("PASS", verification.RootElement.GetProperty("verdict").GetString());
        Assert.Equal("9.4.2.0", verification.RootElement.GetProperty("version").GetString());
    }

    [Theory]
    [InlineData("extra-upload-entry", "exactly one entry")]
    [InlineData("missing-upload-entry", "exactly one entry")]
    [InlineData("signed-bundle", "unsigned")]
    [InlineData("wrong-identity", "bundle identity")]
    [InlineData("wrong-version", "bundle version")]
    [InlineData("missing-arm64", "exactly two application packages")]
    [InlineData("third-package", "exactly two application packages")]
    public async Task VerifierRejectsMalformedUploadContracts(string mutation, string expected)
    {
        using var fixture = UploadFixture.Create(mutation);

        PowerShellResult result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.True(
            result.Output.Contains(expected, StringComparison.OrdinalIgnoreCase),
            result.Output);
        Assert.Equal(
            "FAIL",
            JsonElement.Parse(File.ReadAllText(
                Path.Combine(fixture.OutputDirectory, "upload-verification.json")))
                .GetProperty("verdict").GetString());
    }

    [Fact]
    public async Task VerifierRejectsAReleaseAssetHashMismatch()
    {
        using var fixture = UploadFixture.Create("release-hash-mismatch", includeReleaseAssets: true);

        PowerShellResult result = await fixture.RunAsync(includeReleaseAssets: true);

        Assert.NotEqual(0, result.ExitCode);
        Assert.True(
            result.Output.Contains("release asset SHA-256 mismatch", StringComparison.OrdinalIgnoreCase),
            result.Output);
    }

    [Fact]
    public async Task VerifierRejectsAChecksumLineMismatch()
    {
        using var fixture = UploadFixture.Create("checksum-mismatch", includeChecksums: true);

        PowerShellResult result = await fixture.RunAsync(includeChecksums: true);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("checksum mismatch", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VerifierFailsWhenThePayloadGateIsMissingFromTheSelectedSource()
    {
        using var fixture = UploadFixture.Create("missing-payload-validator");

        PowerShellResult result = await fixture.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(
            "Store payload validator was not found",
            result.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public void VerifierCallsTheExistingPayloadGateAndRejectsRemovingTheReleaseHashComparison()
    {
        string script = SourceTree.Read(@"tools\Test-StoreUpload.ps1")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "& $payloadValidator -Package $extracted -Architecture $architecture",
            script,
            StringComparison.Ordinal);
        Assert.Contains("$payloadValidator = Join-Path $SourceRoot 'tools\\Test-StorePayload.ps1'", script);
        Assert.Contains("$sourceUserGuide = Join-Path $SourceRoot 'docs\\user-guide.rst'", script);
        Assert.Contains("Store source user guide was not found", script);
        Assert.Contains(
            "if ($actualReleaseHash -cne $packageResult.sha256)",
            script,
            StringComparison.Ordinal);

        string mutated = script.Replace(
            "if ($actualReleaseHash -cne $packageResult.sha256)",
            "if ($false)",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertVerifierGuards(mutated));
    }

    private static void AssertVerifierGuards(string script)
    {
        Assert.Contains(
            "& $payloadValidator -Package $extracted -Architecture $architecture",
            script);
        Assert.Contains(
            "if ($actualReleaseHash -cne $packageResult.sha256)",
            script);
    }

    private sealed class UploadFixture : IDisposable
    {
        private const string identity = "MightyB.PodWin";
        private const string publisher = "CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166";
        private const string version = "9.4.2.0";
        private readonly string directory;

        private UploadFixture(string directory, string mutation)
        {
            this.directory = directory;
            Mutation = mutation;
            OutputDirectory = Path.Combine(directory, "output");
            PayloadCallsFile = Path.Combine(directory, "payload-calls.txt");
            Upload = Path.Combine(directory, "PodWin.msixupload");
            ReleaseAssetsDirectory = Path.Combine(directory, "release-assets");
            ChecksumsFile = Path.Combine(directory, "SHA256SUMS-store.txt");
            Script = Path.Combine(directory, "tools", "Test-StoreUpload.ps1");
        }

        public string Upload { get; }
        public string OutputDirectory { get; }
        public string ReleaseAssetsDirectory { get; }
        public string ChecksumsFile { get; }
        public string Script { get; }
        public string PayloadCallsFile { get; }
        public string Mutation { get; }

        public static UploadFixture Create(
            string mutation = "none",
            bool includeReleaseAssets = false,
            bool includeChecksums = false)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "podwin-upload-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(directory, "tools"));
            string script = Path.Combine(SourceTree.Root(), "tools", "Test-StoreUpload.ps1");
            File.Copy(script, Path.Combine(directory, "tools", "Test-StoreUpload.ps1"));
            if (mutation != "missing-payload-validator")
            {
                File.WriteAllText(
                    Path.Combine(directory, "tools", "Test-StorePayload.ps1"),
                    """
                    param(
                        [Parameter(Mandatory)][string]$Package,
                        [Parameter(Mandatory)][string]$Architecture
                    )
                    if (-not (Test-Path -LiteralPath $Package -PathType Leaf)) {
                        throw 'Synthetic package was not extracted.'
                    }
                    Add-Content -LiteralPath $env:PAYLOAD_CALLS -Value "$Architecture|$Package"
                    """);
            }
            Directory.CreateDirectory(Path.Combine(directory, "docs"));
            File.WriteAllText(Path.Combine(directory, "docs", "user-guide.rst"), "Synthetic guide");

            var fixture = new UploadFixture(directory, mutation);
            Directory.CreateDirectory(fixture.ReleaseAssetsDirectory);
            fixture.CreateUpload();
            if (includeReleaseAssets)
            {
                fixture.CreateReleaseAssets(matching: mutation != "release-hash-mismatch");
            }
            if (includeChecksums)
            {
                string hash = Sha256(fixture.Upload).ToLowerInvariant();
                if (mutation == "checksum-mismatch")
                    hash = new string(hash[0] == '0' ? '1' : '0', 64);
                File.WriteAllText(fixture.ChecksumsFile, $"{hash}  PodWin.msixupload\n");
            }
            return fixture;
        }

        public Task<PowerShellResult> RunAsync(
            bool includeReleaseAssets = false,
            bool includeChecksums = false)
        {
            List<string> arguments = ["-Upload", Upload, "-Version", version, "-OutputDirectory", OutputDirectory];
            if (includeReleaseAssets)
                arguments.AddRange(["-ReleaseAssetsDirectory", ReleaseAssetsDirectory]);
            if (includeChecksums)
                arguments.AddRange(["-ChecksumsFile", ChecksumsFile]);
            return RunScriptAsync(Script, arguments);
        }

        public async Task<PowerShellResult> RunScriptAsync(string script, List<string> arguments)
        {
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script })
                start.ArgumentList.Add(argument);
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            start.Environment["PAYLOAD_CALLS"] = PayloadCallsFile;

            using Process process = Process.Start(start) ??
                throw new InvalidOperationException("pwsh did not start.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string error = await stderr;
            return new PowerShellResult(process.ExitCode, (await stdout) + error);
        }

        public string[] PayloadCalls() =>
            File.Exists(PayloadCallsFile) ? File.ReadAllLines(PayloadCallsFile) : [];

        public string[] ExtractedPackages() =>
            Directory.GetFiles(OutputDirectory, "*.msix");

        private void CreateUpload()
        {
            string bundle = Path.Combine(directory, "PodWin-unsigned.msixbundle");
            List<PackageSpec> packages = Mutation == "missing-arm64"
                ? [new("x64")]
                : Mutation == "third-package"
                    ? [new("x64"), new("arm64"), new("neutral")]
                    : [new("x64"), new("arm64")];

            using (ZipArchive archive = ZipFile.Open(bundle, ZipArchiveMode.Create))
            {
                WriteEntry(
                    archive,
                    "AppxMetadata/AppxBundleManifest.xml",
                    BundleManifest(packages));
                foreach (PackageSpec package in packages)
                {
                    WriteEntry(
                        archive,
                        package.FileName,
                        package.Architecture == "neutral"
                            ? "neutral-payload"
                            : $"payload-{package.Architecture}");
                }
                if (Mutation == "signed-bundle")
                    WriteEntry(archive, "AppxSignature.p7x", "signature");
            }

            if (Mutation == "missing-upload-entry")
            {
                using ZipArchive upload = ZipFile.Open(Upload, ZipArchiveMode.Create);
                return;
            }

            using (ZipArchive upload = ZipFile.Open(Upload, ZipArchiveMode.Create))
            {
                upload.CreateEntryFromFile(
                    bundle,
                    "PodWin-unsigned.msixbundle",
                    CompressionLevel.NoCompression);
                if (Mutation == "extra-upload-entry")
                    WriteEntry(upload, "unexpected.txt", "extra");
            }
        }

        private string BundleManifest(IReadOnlyCollection<PackageSpec> packages)
        {
            string actualIdentity = Mutation == "wrong-identity" ? "Other.PodWin" : identity;
            string actualVersion = Mutation == "wrong-version" ? "9.4.2.1" : version;
            string packageRows = string.Join(
                "\n",
                packages.Select(package =>
                    $"""<Package Type="application" Architecture="{package.Architecture}" FileName="{package.FileName}" />"""));
            return $"""
                <Bundle>
                  <Identity Name="{actualIdentity}" Publisher="{publisher}" Version="{actualVersion}" />
                  <Packages>
                    {packageRows}
                  </Packages>
                </Bundle>
                """;
        }

        private void CreateReleaseAssets(bool matching)
        {
            foreach (string architecture in new[] { "x64", "arm64" })
            {
                string content = matching
                    ? $"payload-{architecture}"
                    : $"different-{architecture}";
                File.WriteAllText(
                    Path.Combine(ReleaseAssetsDirectory, $"PodWin_{version}_{architecture}.msix"),
                    content);
            }
        }

        private static string Sha256(string path)
            => Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

        private static void WriteEntry(ZipArchive archive, string name, string text)
        {
            ZipArchiveEntry entry = archive.CreateEntry(name);
            using Stream stream = entry.Open();
            using var writer = new StreamWriter(stream);
            writer.Write(text);
        }

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        private sealed record PackageSpec(string Architecture)
        {
            public string FileName => $"{Architecture}.msix";
        }
    }

    private sealed record PowerShellResult(int ExitCode, string Output);
}
