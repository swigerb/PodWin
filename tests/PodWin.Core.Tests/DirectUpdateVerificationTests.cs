using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.App.DirectUpdates;

namespace PodWin.Core.Tests;

public sealed class DirectUpdateVerificationTests
{
    private static readonly DateTimeOffset now = new(2026, 12, 1, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ValidManifestVerifies()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);

        UpdateManifestPayload manifest = verifier.Verify(Envelope(Payload(), key), "win-x64");

        Assert.Equal("1.2.0", manifest.Version);
        Assert.Equal("win-x64", manifest.Channel);
    }

    [Fact]
    public void RecoveryKeyAlsoVerifies()
    {
        using var primary = P256();
        using var recovery = P256();
        using var trust = Root(primary, recovery);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);

        Assert.Equal("1.2.0", verifier.Verify(Envelope(Payload(), recovery), "win-x64").Version);
    }

    [Fact]
    public void InvalidSignaturesAreRejected()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        byte[] valid = Envelope(Payload(), key);

        JsonObject missing = ParseEnvelope(valid);
        missing.Remove("signature");
        JsonObject empty = ParseEnvelope(valid);
        empty["signature"] = string.Empty;
        JsonObject wrongLength = ParseEnvelope(valid);
        wrongLength["signature"] = Convert.ToBase64String(new byte[63]);
        JsonObject corrupted = ParseEnvelope(valid);
        byte[] signature = Convert.FromBase64String(corrupted["signature"]!.GetValue<string>());
        signature[17] ^= 0x01;
        corrupted["signature"] = Convert.ToBase64String(signature);

        foreach (JsonObject envelope in new[] { missing, empty, wrongLength, corrupted })
            Assert.Throws<UpdateVerificationException>(() =>
                verifier.Verify(EnvelopeBytes(envelope), "win-x64"));
    }

    [Fact]
    public void PayloadMutationAfterSigningIsRejected()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        JsonObject envelope = ParseEnvelope(Envelope(Payload(), key));
        byte[] payload = Convert.FromBase64String(envelope["payload"]!.GetValue<string>());
        payload[^2] ^= 0x01;
        envelope["payload"] = Convert.ToBase64String(payload);

        Assert.Throws<UpdateVerificationException>(() =>
            verifier.Verify(EnvelopeBytes(envelope), "win-x64"));
    }

    [Fact]
    public void UnknownKeyIdIsRejected()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        JsonObject envelope = ParseEnvelope(Envelope(Payload(), key));
        envelope["keyId"] = new string('0', 64);

        Assert.Throws<UpdateVerificationException>(() =>
            verifier.Verify(EnvelopeBytes(envelope), "win-x64"));
    }

    [Fact]
    public void EmptyTrustRootFailsClosed()
        => Assert.Throws<UpdateVerificationException>(() => UpdateTrustRoot.FromBase64(string.Empty));

    [Fact]
    public void DuplicateTrustKeysAreRejected()
    {
        using var key = P256();
        string encoded = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

        Assert.Throws<UpdateVerificationException>(() =>
            UpdateTrustRoot.FromBase64($"{encoded},{encoded}"));
    }

    [Fact]
    public void NonP256TrustKeyIsRejected()
    {
        using RSA key = RSA.Create(2048);
        string spki = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

        Assert.Throws<UpdateVerificationException>(() => UpdateTrustRoot.FromBase64(spki));
    }

    [Fact]
    public void StrictPayloadRejectsUnknownDuplicateAndMissingMembers()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        JsonObject payload = Payload();
        payload["unknown"] = true;
        byte[] unknown = Envelope(Encoding.UTF8.GetBytes(payload.ToJsonString()), key);
        payload.Remove("unknown");
        string json = payload.ToJsonString();
        byte[] duplicate = Envelope(
            Encoding.UTF8.GetBytes(json.Insert(json.Length - 1, ",\"schema\":1")), key);
        payload.Remove("appId");
        byte[] missing = Envelope(payload, key);

        Assert.Throws<UpdateVerificationException>(() => verifier.Verify(unknown, "win-x64"));
        Assert.Throws<UpdateVerificationException>(() => verifier.Verify(duplicate, "win-x64"));
        Assert.Throws<UpdateVerificationException>(() => verifier.Verify(missing, "win-x64"));
    }

    [Fact]
    public void StrictEnvelopeRejectsUnknownAndDuplicateMembers()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        JsonObject unknown = ParseEnvelope(Envelope(Payload(), key));
        unknown["extra"] = true;
        string json = unknown.ToJsonString();
        byte[] duplicate = Encoding.UTF8.GetBytes(json.Insert(json.Length - 1, ",\"keyId\":\"duplicate\""));

        Assert.Throws<UpdateVerificationException>(
            () => verifier.Verify(EnvelopeBytes(unknown), "win-x64"));
        Assert.Throws<UpdateVerificationException>(
            () => verifier.Verify(duplicate, "win-x64"));
    }

    [Fact]
    public void PayloadBindingsAreStrict()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        AssertInvalidBinding(verifier, key, "type", "other");
        AssertInvalidBinding(verifier, key, "schema", 2);
        AssertInvalidBinding(verifier, key, "appId", "Other");
        AssertInvalidBinding(verifier, key, "channel", "linux-x64");
        AssertInvalidBinding(verifier, key, "version", "v1.2.0");
        AssertInvalidBinding(verifier, key, "version", "01.2.0");
        AssertInvalidBinding(verifier, key, "fileName", "../PodWin-1.2.0-win-x64-full.nupkg");
        AssertInvalidBinding(verifier, key, "fileName", "PodWin-1.2.0-win-arm64-full.nupkg");
        AssertInvalidBinding(verifier, key, "size", 0);
        AssertInvalidBinding(verifier, key, "size", UpdateManifestVerifier.MaximumPackageBytes + 1);
        AssertInvalidBinding(verifier, key, "sha256", new string('A', 64));
        AssertInvalidBinding(verifier, key, "sha256", new string('a', 63));
    }

    [Fact]
    public void ChannelMustMatchRequestedAndProcessArchitecture()
    {
        using var key = P256();
        using var trust = Root(key);
        byte[] envelope = Envelope(Payload(), key);
        var requestedMismatch = new UpdateManifestVerifier(
            trust, new FixedTimeProvider(now), Architecture.X64);
        Assert.Throws<UpdateVerificationException>(
            () => requestedMismatch.Verify(envelope, "win-arm64"));

        JsonObject arm64 = Payload();
        arm64["channel"] = "win-arm64";
        arm64["fileName"] = "PodWin-1.2.0-win-arm64-full.nupkg";
        Assert.Throws<UpdateVerificationException>(
            () => requestedMismatch.Verify(Envelope(arm64, key), "win-arm64"));
    }

    [Fact]
    public void TimeAndFreshnessAreStrict()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);
        JsonObject future = Payload();
        future["issuedAt"] = now.AddMinutes(6).UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        JsonObject expired = Payload();
        expired["expiresAt"] = now.AddSeconds(-1).UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        JsonObject tooLong = Payload();
        tooLong["expiresAt"] = now.AddDays(401).UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

        Assert.Throws<UpdateVerificationException>(() => verifier.Verify(Envelope(future, key), "win-x64"));
        Assert.Throws<UpdateVerificationException>(() => verifier.Verify(Envelope(expired, key), "win-x64"));
        Assert.Throws<UpdateVerificationException>(() => verifier.Verify(Envelope(tooLong, key), "win-x64"));
    }

    [Fact]
    public void OversizeEnvelopeIsRejectedBeforeParsing()
    {
        using var key = P256();
        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, new FixedTimeProvider(now), Architecture.X64);

        Assert.Throws<UpdateVerificationException>(() =>
            verifier.Verify(new byte[UpdateManifestVerifier.MaximumEnvelopeBytes + 1], "win-x64"));
    }

    [Fact]
    public async Task CorrectPackageDownloadsAndReportsProgress()
    {
        byte[] package = Enumerable.Range(0, 1024).Select(value => (byte)value).ToArray();
        UpdateManifestPayload manifest = Manifest(package);
        using var workspace = NewWorkspace();
        using var feed = await FeedAsync(package);

        var progress = new List<int>();
        await feed.Instance.DownloadPackageAsync(
            manifest, workspace.PackagePath, progress.Add, CancellationToken.None);

        Assert.Equal(package, File.ReadAllBytes(workspace.PackagePath));
        Assert.Equal(0, progress[0]);
        Assert.Equal(100, progress[^1]);
    }

    [Fact]
    public async Task WrongHashDeletesDownloadedFile()
    {
        byte[] package = Encoding.UTF8.GetBytes("untrusted");
        UpdateManifestPayload manifest = Manifest(package, new string('0', 64));
        using var workspace = NewWorkspace();
        using var feed = await FeedAsync(package);

        await Assert.ThrowsAsync<UpdateVerificationException>(() =>
            feed.Instance.DownloadPackageAsync(
                manifest, workspace.PackagePath, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(workspace.PackagePath));
    }

    [Fact]
    public async Task ExtraAndShortPackageBytesAreRejectedAndDeleted()
    {
        byte[] expected = Encoding.UTF8.GetBytes("expected");
        UpdateManifestPayload manifest = Manifest(expected);
        using var workspace = NewWorkspace();
        using var extra = await FeedAsync([.. expected, 0], includeLength: false);
        await Assert.ThrowsAsync<UpdateVerificationException>(() =>
            extra.Instance.DownloadPackageAsync(manifest, workspace.PackagePath, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(workspace.PackagePath));

        using var shortFeed = await FeedAsync(expected[..^1], includeLength: false);
        await Assert.ThrowsAsync<UpdateVerificationException>(() =>
            shortFeed.Instance.DownloadPackageAsync(manifest, workspace.PackagePath, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(workspace.PackagePath));
    }

    [Fact]
    public async Task ContentLengthMismatchIsRejectedAndDeleted()
    {
        byte[] package = Encoding.UTF8.GetBytes("expected");
        UpdateManifestPayload manifest = Manifest(package);
        using var workspace = NewWorkspace();
        using var feed = await FeedAsync(package, declaredLength: package.Length + 1);

        await Assert.ThrowsAsync<UpdateVerificationException>(() =>
            feed.Instance.DownloadPackageAsync(
                manifest, workspace.PackagePath, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(workspace.PackagePath));
    }

    [Fact]
    public async Task CancellationDeletesDestination()
    {
        byte[] package = Encoding.UTF8.GetBytes("expected");
        UpdateManifestPayload manifest = Manifest(package);
        using var workspace = NewWorkspace();
        File.WriteAllText(workspace.PackagePath, "stale");
        using var feed = await FeedAsync(package);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            feed.Instance.DownloadPackageAsync(
                manifest, workspace.PackagePath, _ => { }, cancellation.Token));
        Assert.False(File.Exists(workspace.PackagePath));
    }

    [Fact]
    public async Task NonHttpsFinalUriIsRejectedAndDeleted()
    {
        byte[] package = Encoding.UTF8.GetBytes("expected");
        UpdateManifestPayload manifest = Manifest(package);
        using var workspace = NewWorkspace();
        File.WriteAllText(workspace.PackagePath, "stale");
        using var feed = await FeedAsync(
            package, finalUri: new Uri("http://github.com/swigerb/PodWin/package.nupkg"));

        await Assert.ThrowsAsync<UpdateVerificationException>(() =>
            feed.Instance.DownloadPackageAsync(
                manifest, workspace.PackagePath, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(workspace.PackagePath));
    }

    [Fact]
    public void VerifyFileDetectsTamperedCache()
    {
        using var workspace = NewWorkspace();
        byte[] package = Encoding.UTF8.GetBytes("signed");
        File.WriteAllBytes(workspace.PackagePath, package);
        UpdateManifestPayload manifest = Manifest(package);
        File.WriteAllText(workspace.PackagePath, "tamper");

        Assert.Throws<UpdateVerificationException>(
            () => VerifiedUpdateFeed.VerifyFile(workspace.PackagePath, manifest));
    }

    [Fact]
    public async Task PowerShellSignerRoundTripsThroughCSharpVerifier()
    {
        using var workspace = NewWorkspace();
        using ECDsa key = P256();
        byte[] package = Encoding.UTF8.GetBytes("cross implementation");
        File.WriteAllBytes(workspace.PackagePath, package);
        string manifestPath = Path.Combine(workspace.DirectoryPath, "podwin-update.win-x64.json");
        string propsPath = Path.Combine(workspace.DirectoryPath, "Directory.Build.props");
        File.WriteAllText(
            propsPath,
            "<Project><PropertyGroup><PodWinUpdatePublicKeys>" +
            Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()) +
            "</PodWinUpdatePublicKeys></PropertyGroup></Project>");

        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-File",
                     Path.Combine(SourceTree.Root(), "tools", "Sign-UpdateManifest.ps1"),
                     "-Package", workspace.PackagePath,
                     "-Version", "1.2.0",
                     "-Channel", "win-x64",
                     "-OutFile", manifestPath,
                     "-PublicKeysFrom", propsPath,
                 })
            start.ArgumentList.Add(argument);
        start.Environment["PODWIN_UPDATE_SIGNING_KEY"] =
            Convert.ToBase64String(key.ExportPkcs8PrivateKey());

        Process process;
        try
        {
            process = Process.Start(start) ??
                throw new InvalidOperationException("pwsh did not start.");
        }
        catch (Win32Exception)
        {
            return;
        }

        using (process)
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                throw;
            }
            string output = await stdout;
            string errors = await stderr;
            Assert.True(process.ExitCode == 0, $"Signer failed:\n{output}\n{errors}");
        }

        using var trust = Root(key);
        var verifier = new UpdateManifestVerifier(trust, TimeProvider.System, Architecture.X64);
        UpdateManifestPayload manifest = verifier.Verify(
            File.ReadAllBytes(manifestPath), "win-x64");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(package)), manifest.Sha256);
    }

    private static void AssertInvalidBinding(
        UpdateManifestVerifier verifier, ECDsa key, string property, JsonNode? value)
    {
        JsonObject payload = Payload();
        payload[property] = value;
        Assert.Throws<UpdateVerificationException>(
            () => verifier.Verify(Envelope(payload, key), "win-x64"));
    }

    private static JsonObject Payload() => new()
    {
        ["type"] = "podwin-direct-update-manifest",
        ["schema"] = 1,
        ["appId"] = "PodWin",
        ["channel"] = "win-x64",
        ["version"] = "1.2.0",
        ["fileName"] = "PodWin-1.2.0-win-x64-full.nupkg",
        ["size"] = 5,
        ["sha256"] = new string('a', 64),
        ["issuedAt"] = now.AddHours(-1).UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
        ["expiresAt"] = now.AddDays(365).UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
    };

    private static byte[] Envelope(JsonObject payload, ECDsa key) =>
        Envelope(Encoding.UTF8.GetBytes(payload.ToJsonString()), key);

    private static byte[] Envelope(byte[] payload, ECDsa key)
    {
        byte[] prefix = Encoding.ASCII.GetBytes("PodWin update manifest v1\n");
        byte[] message = [.. prefix, .. payload];
        byte[] signature = key.SignData(
            message, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        byte[] spki = key.ExportSubjectPublicKeyInfo();
        var envelope = new JsonObject
        {
            ["keyId"] = Convert.ToHexStringLower(SHA256.HashData(spki)),
            ["payload"] = Convert.ToBase64String(payload),
            ["signature"] = Convert.ToBase64String(signature),
        };
        return EnvelopeBytes(envelope);
    }

    private static byte[] EnvelopeBytes(JsonObject envelope) =>
        Encoding.UTF8.GetBytes(envelope.ToJsonString());

    private static JsonObject ParseEnvelope(byte[] bytes) =>
        JsonNode.Parse(bytes)!.AsObject();

    private static ECDsa P256() =>
        ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private static UpdateTrustRoot Root(params ECDsa[] keys) =>
        UpdateTrustRoot.FromBase64(string.Join(',',
            keys.Select(key => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()))));

    private static UpdateManifestPayload Manifest(byte[] package, string? sha256 = null) => new()
    {
        Type = "podwin-direct-update-manifest",
        Schema = 1,
        AppId = "PodWin",
        Channel = "win-x64",
        Version = "1.2.0",
        FileName = "PodWin-1.2.0-win-x64-full.nupkg",
        Size = package.Length,
        Sha256 = sha256 ?? Convert.ToHexStringLower(SHA256.HashData(package)),
        IssuedAt = now.AddHours(-1).UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        ExpiresAt = now.AddDays(365).UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
    };

    private static Task<FeedFixture> FeedAsync(
        byte[] package,
        bool includeLength = true,
        long? declaredLength = null,
        Uri? finalUri = null)
    {
        HttpContent content = includeLength
            ? new ByteArrayContent(package)
            : new UnknownLengthContent(package);
        if (declaredLength is not null)
            content.Headers.ContentLength = declaredLength;
        return Task.FromResult(new FeedFixture(content, finalUri));
    }

    private static Workspace NewWorkspace()
    {
        string directory = Path.Combine(
            SourceTree.Root(), "artifacts", "direct-update-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return new Workspace(directory);
    }

    private sealed class FixedTimeProvider(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }

    private sealed class CallbackHandler(
        Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(response(request));
    }

    private sealed class FeedFixture : IDisposable
    {
        private readonly UpdateTrustRoot trust;
        private readonly HttpClient client;

        public FeedFixture(HttpContent content, Uri? finalUri)
        {
            using var key = P256();
            trust = Root(key);
            client = new HttpClient(new CallbackHandler(request =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = content,
                    RequestMessage = finalUri is null
                        ? request
                        : new HttpRequestMessage(HttpMethod.Get, finalUri),
                };
                return response;
            }));
            Instance = new VerifiedUpdateFeed(
                client, new Uri("https://github.com/swigerb/PodWin"), trust);
        }

        public VerifiedUpdateFeed Instance { get; }

        public void Dispose()
        {
            client.Dispose();
            trust.Dispose();
        }
    }

    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class Workspace(string directory) : IDisposable
    {
        public string PackagePath { get; } =
            Path.Combine(directory, "PodWin-1.2.0-win-x64-full.nupkg");

        public string DirectoryPath => directory;

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
