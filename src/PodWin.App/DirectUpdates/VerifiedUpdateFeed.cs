using System.Security.Cryptography;

namespace PodWin.App.DirectUpdates;

internal sealed class VerifiedUpdateFeed
{
    private readonly HttpClient httpClient;
    private readonly Uri repositoryUri;
    private readonly UpdateManifestVerifier verifier;
    private readonly TimeSpan manifestTimeout;

    public VerifiedUpdateFeed(
        HttpClient httpClient,
        Uri repositoryUri,
        UpdateTrustRoot trustRoot,
        TimeProvider? timeProvider = null,
        System.Runtime.InteropServices.Architecture? architecture = null,
        TimeSpan? manifestTimeout = null)
    {
        if (manifestTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(manifestTimeout));
        this.httpClient = httpClient;
        this.repositoryUri = repositoryUri;
        this.manifestTimeout = manifestTimeout ?? TimeSpan.FromSeconds(30);
        verifier = new(trustRoot, timeProvider, architecture);
    }

    public async Task<UpdateManifestPayload> FetchManifestAsync(
        string channel, CancellationToken cancellationToken)
    {
        Uri requestUri = BuildUri(
            $"releases/latest/download/podwin-update.{Uri.EscapeDataString(channel)}.json");
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(manifestTimeout);
        using HttpResponseMessage response = await httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        EnsureHttps(response, requestUri);
        if (response.Content.Headers.ContentLength is > UpdateManifestVerifier.MaximumEnvelopeBytes)
            throw new UpdateVerificationException("The update manifest response exceeds the size limit.");

        await using Stream input = await response.Content.ReadAsStreamAsync(
            timeout.Token).ConfigureAwait(false);
        await using var output = new MemoryStream(UpdateManifestVerifier.MaximumEnvelopeBytes);
        byte[] buffer = new byte[4096];
        int read;
        do
        {
            read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > UpdateManifestVerifier.MaximumEnvelopeBytes)
                throw new UpdateVerificationException("The update manifest response exceeds the size limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
        } while (true);
        return verifier.Verify(output.GetBuffer().AsMemory(0, checked((int)output.Length)), channel);
    }

    public async Task DownloadPackageAsync(
        UpdateManifestPayload manifest,
        string destinationPath,
        Action<int> progress,
        CancellationToken cancellationToken)
    {
        Uri requestUri = BuildUri(
            $"releases/download/v{Uri.EscapeDataString(manifest.Version)}/" +
            Uri.EscapeDataString(manifest.FileName));
        progress(0);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            using HttpResponseMessage response = await httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            EnsureHttps(response, requestUri);
            if (response.Content.Headers.ContentLength is long declaredLength &&
                declaredLength != manifest.Size)
                throw new UpdateVerificationException("The update package content length is invalid.");

            string fullPath = Path.GetFullPath(destinationPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            await using Stream input = await response.Content.ReadAsStreamAsync(
                cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(
                fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            long total = 0;
            int lastProgress = 0;
            while (true)
            {
                int read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (total > manifest.Size - read)
                    throw new UpdateVerificationException("The update package exceeds its signed size.");
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                total += read;
                int current = Math.Clamp((int)(total * 100 / manifest.Size), 0, 99);
                if (current != lastProgress)
                    progress(lastProgress = current);
            }
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (total != manifest.Size)
                throw new UpdateVerificationException("The update package is shorter than its signed size.");

            byte[] actualHash = hash.GetHashAndReset();
            if (!CryptographicOperations.FixedTimeEquals(
                    actualHash, Convert.FromHexString(manifest.Sha256)))
                throw new UpdateVerificationException("The update package SHA-256 is invalid.");
            progress(100);
        }
        catch (UpdateVerificationException)
        {
            TryDelete(destinationPath);
            throw;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            TryDelete(destinationPath);
            throw new UpdateVerificationException(
                "The update package integrity check could not be completed.", ex);
        }
        catch
        {
            TryDelete(destinationPath);
            throw;
        }
    }

    public static void VerifyFile(string path, UpdateManifestPayload manifest)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != manifest.Size)
                throw new UpdateVerificationException("The cached update package has an invalid size.");
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
            byte[] actual = SHA256.HashData(stream);
            if (!CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(manifest.Sha256)))
                throw new UpdateVerificationException("The cached update package SHA-256 is invalid.");
        }
        catch (UpdateVerificationException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or FormatException)
        {
            throw new UpdateVerificationException("The cached update package could not be verified.", ex);
        }
    }

    private Uri BuildUri(string relativePath)
    {
        string value = repositoryUri.AbsoluteUri.TrimEnd('/') + "/" + relativePath;
        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            ? uri
            : throw new UpdateVerificationException("The update download URI is invalid.");
    }

    private static void EnsureHttps(HttpResponseMessage response, Uri requestUri)
    {
        Uri finalUri = response.RequestMessage?.RequestUri ?? requestUri;
        if (!string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            throw new UpdateVerificationException("The update response did not use HTTPS.");
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original verification or download failure is the useful result.
        }
    }
}
