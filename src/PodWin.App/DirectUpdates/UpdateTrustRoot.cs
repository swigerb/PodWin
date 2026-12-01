using System.Security.Cryptography;

namespace PodWin.App.DirectUpdates;

internal sealed class UpdateTrustRoot : IDisposable
{
    private readonly Dictionary<string, ECDsa> keys;
    private bool disposed;

    private UpdateTrustRoot(Dictionary<string, ECDsa> keys) => this.keys = keys;

    public static UpdateTrustRoot FromBase64(string? encodedKeys)
    {
        if (string.IsNullOrWhiteSpace(encodedKeys))
            throw new UpdateVerificationException("The update trust root is not configured.");

        string[] values = encodedKeys.Split(',', StringSplitOptions.TrimEntries);
        if (values.Length is < 1 or > 4 || values.Any(string.IsNullOrEmpty))
            throw new UpdateVerificationException("The update trust root is invalid.");

        var keys = new Dictionary<string, ECDsa>(StringComparer.Ordinal);
        try
        {
            foreach (string encoded in values)
            {
                byte[] spki = Convert.FromBase64String(encoded);
                ECDsa candidate = ECDsa.Create();
                try
                {
                    candidate.ImportSubjectPublicKeyInfo(spki, out int consumed);
                    string? curveOid = candidate.ExportParameters(false).Curve.Oid?.Value;
                    if (consumed != spki.Length ||
                        !string.Equals(curveOid, "1.2.840.10045.3.1.7", StringComparison.Ordinal))
                        throw new UpdateVerificationException("The update trust root key is not P-256.");

                    string keyId = Convert.ToHexStringLower(SHA256.HashData(spki));
                    if (keys.ContainsKey(keyId))
                        throw new UpdateVerificationException("The update trust root contains a duplicate key.");
                    keys.Add(keyId, candidate);
                }
                catch
                {
                    candidate.Dispose();
                    throw;
                }
            }
            return new(keys);
        }
        catch (UpdateVerificationException)
        {
            foreach (ECDsa key in keys.Values)
                key.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            foreach (ECDsa key in keys.Values)
                key.Dispose();
            throw new UpdateVerificationException("The update trust root is invalid.", ex);
        }
    }

    public bool TryGet(string keyId, out ECDsa? key)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return keys.TryGetValue(keyId, out key);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        foreach (ECDsa key in keys.Values)
            key.Dispose();
        keys.Clear();
        disposed = true;
    }
}
