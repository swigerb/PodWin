using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;

namespace PodWin.App.DirectUpdates;

internal static class UpdateManifestJson
{
    public static JsonSerializerOptions StrictOptions { get; } = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
}

internal sealed class UpdateManifestEnvelope
{
    public required string KeyId { get; init; }
    public required string Payload { get; init; }
    public required string Signature { get; init; }
}

internal sealed class UpdateManifestPayload
{
    public required string Type { get; init; }
    public required int Schema { get; init; }
    public required string AppId { get; init; }
    public required string Channel { get; init; }
    public required string Version { get; init; }
    public required string FileName { get; init; }
    public required long Size { get; init; }
    public required string Sha256 { get; init; }
    public required string IssuedAt { get; init; }
    public required string ExpiresAt { get; init; }
}

internal sealed class UpdateVerificationException(string message, Exception? innerException = null)
    : IOException(message, innerException);

internal sealed class UpdateManifestVerifier
{
    public const int MaximumEnvelopeBytes = 64 * 1024;
    public const long MaximumPackageBytes = 1024L * 1024 * 1024;
    private static readonly byte[] messagePrefix =
        Encoding.ASCII.GetBytes("PodWin update manifest v1\n");
    private readonly UpdateTrustRoot trustRoot;
    private readonly TimeProvider timeProvider;
    private readonly Architecture architecture;

    public UpdateManifestVerifier(
        UpdateTrustRoot trustRoot,
        TimeProvider? timeProvider = null,
        Architecture? architecture = null)
    {
        this.trustRoot = trustRoot;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.architecture = architecture ?? RuntimeInformation.ProcessArchitecture;
    }

    public UpdateManifestPayload Verify(ReadOnlyMemory<byte> envelopeBytes, string? requestedChannel)
    {
        if (envelopeBytes.Length > MaximumEnvelopeBytes)
            throw new UpdateVerificationException("The update manifest envelope exceeds the size limit.");

        UpdateManifestEnvelope envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<UpdateManifestEnvelope>(
                envelopeBytes.Span, UpdateManifestJson.StrictOptions)
                ?? throw new UpdateVerificationException("The update manifest envelope is missing.");
        }
        catch (UpdateVerificationException) { throw; }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
        {
            throw new UpdateVerificationException("The update manifest envelope is invalid.", ex);
        }

        if (string.IsNullOrEmpty(envelope.KeyId) ||
            !trustRoot.TryGet(envelope.KeyId, out ECDsa? publicKey))
            throw new UpdateVerificationException("The update manifest key is not trusted.");

        byte[] payload;
        byte[] signature;
        try
        {
            payload = Convert.FromBase64String(envelope.Payload);
            signature = Convert.FromBase64String(envelope.Signature);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new UpdateVerificationException("The update manifest encoding is invalid.", ex);
        }

        if (signature.Length != 64)
            throw new UpdateVerificationException("The update manifest signature has an invalid length.");

        byte[] message = new byte[messagePrefix.Length + payload.Length];
        messagePrefix.CopyTo(message, 0);
        payload.CopyTo(message, messagePrefix.Length);
        try
        {
            if (!publicKey!.VerifyData(message, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new UpdateVerificationException("The update manifest signature is invalid.");
        }
        catch (UpdateVerificationException) { throw; }
        catch (CryptographicException ex)
        {
            throw new UpdateVerificationException("The update manifest signature could not be verified.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(message);
        }

        UpdateManifestPayload manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<UpdateManifestPayload>(
                payload, UpdateManifestJson.StrictOptions)
                ?? throw new UpdateVerificationException("The update manifest payload is missing.");
        }
        catch (UpdateVerificationException) { throw; }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
        {
            throw new UpdateVerificationException("The update manifest payload is invalid.", ex);
        }

        ValidateBindings(manifest, requestedChannel);
        ValidateTime(manifest);
        return manifest;
    }

    private void ValidateBindings(UpdateManifestPayload manifest, string? requestedChannel)
    {
        if (!string.Equals(manifest.Type, "podwin-direct-update-manifest", StringComparison.Ordinal) ||
            manifest.Schema != 1 ||
            !string.Equals(manifest.AppId, "PodWin", StringComparison.Ordinal))
            throw new UpdateVerificationException("The update manifest identity is invalid.");

        string architectureChannel = architecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.Arm64 => "win-arm64",
            _ => throw new UpdateVerificationException("The update manifest architecture is unsupported."),
        };
        if (!string.Equals(manifest.Channel, architectureChannel, StringComparison.Ordinal) ||
            (requestedChannel is not null &&
             !string.Equals(manifest.Channel, requestedChannel, StringComparison.Ordinal)))
            throw new UpdateVerificationException("The update manifest channel does not match the requested channel.");

        if (!IsStrictSemVer(manifest.Version))
            throw new UpdateVerificationException("The update manifest version is invalid.");

        string expectedFileName = $"PodWin-{manifest.Version}-{manifest.Channel}-full.nupkg";
        if (!string.Equals(manifest.FileName, expectedFileName, StringComparison.Ordinal))
            throw new UpdateVerificationException("The update manifest file name is invalid.");

        if (manifest.Size <= 0 || manifest.Size > MaximumPackageBytes)
            throw new UpdateVerificationException("The update manifest package size is invalid.");

        if (manifest.Sha256 is null || manifest.Sha256.Length != 64 ||
            manifest.Sha256.Any(character =>
                (character is < '0' or > '9') && (character is < 'a' or > 'f')))
            throw new UpdateVerificationException("The update manifest SHA-256 is invalid.");
    }

    private void ValidateTime(UpdateManifestPayload manifest)
    {
        DateTimeOffset issuedAt = ParseUtc(manifest.IssuedAt, "issuedAt");
        DateTimeOffset expiresAt = ParseUtc(manifest.ExpiresAt, "expiresAt");
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (issuedAt > now.AddMinutes(5))
            throw new UpdateVerificationException("The update manifest issue time is in the future.");
        if (expiresAt <= now)
            throw new UpdateVerificationException("The update manifest has expired.");

        TimeSpan validity = expiresAt - issuedAt;
        if (validity <= TimeSpan.Zero || validity > TimeSpan.FromDays(400))
            throw new UpdateVerificationException("The update manifest validity interval is invalid.");
    }

    private static DateTimeOffset ParseUtc(string value, string name)
    {
        string[] formats =
        [
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        ];
        if (string.IsNullOrEmpty(value) || !value.EndsWith('Z') ||
            value.Any(char.IsWhiteSpace) ||
            !DateTimeOffset.TryParseExact(
                value,
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out DateTimeOffset timestamp) ||
            timestamp.Offset != TimeSpan.Zero)
            throw new UpdateVerificationException($"The update manifest {name} timestamp is invalid.");
        return timestamp;
    }

    private static bool IsStrictSemVer(string version)
    {
        if (string.IsNullOrEmpty(version) || version.Length > 256 || version[0] == 'v')
            return false;

        int plus = version.IndexOf('+');
        string main = plus < 0 ? version : version[..plus];
        string? build = plus < 0 ? null : version[(plus + 1)..];
        if (plus >= 0 && (build is not { Length: > 0 } ||
                          build.Split('.').Any(identifier =>
                              !identifier.All(character =>
                                  char.IsAsciiLetterOrDigit(character) || character == '-'))))
            return false;

        int dash = main.IndexOf('-');
        string numbers = dash < 0 ? main : main[..dash];
        string? prerelease = dash < 0 ? null : main[(dash + 1)..];
        string[] numeric = numbers.Split('.');
        if (numeric.Length != 3 ||
            numeric.Any(part => part.Length == 0 ||
                                (part.Length > 1 && part[0] == '0') ||
                                !part.All(char.IsAsciiDigit)))
            return false;

        if (prerelease is null)
            return true;
        if (prerelease.Length == 0)
            return false;
        foreach (string identifier in prerelease.Split('.'))
        {
            if (identifier.Length == 0 ||
                !identifier.All(character =>
                    char.IsAsciiLetterOrDigit(character) || character == '-'))
                return false;
            if (identifier.All(char.IsAsciiDigit) &&
                identifier.Length > 1 && identifier[0] == '0')
                return false;
        }
        return true;
    }
}
