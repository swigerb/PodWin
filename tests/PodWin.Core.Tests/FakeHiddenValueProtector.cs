using System.Security.Cryptography;
using System.Text;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Stands in for Windows data protection. Each user has a key of their own, and a value from another user or a damaged one is
// refused, as Windows does.
internal sealed class FakeHiddenValueProtector(int user = 1) : IHiddenValueProtector
{
    private const int nonceLength = 12;
    private const int tagLength = 16;
    private readonly byte[] key = SHA256.HashData(Encoding.UTF8.GetBytes("test user " + user));

    public bool FailToProtect { get; init; }

    public byte[] Protect(byte[] value)
    {
        if (FailToProtect)
            throw new CryptographicException("Synthetic failure.");
        var result = new byte[nonceLength + tagLength + value.Length];
        RandomNumberGenerator.Fill(result.AsSpan(0, nonceLength));
        using var aes = new AesGcm(key, tagLength);
        aes.Encrypt(result.AsSpan(0, nonceLength), value, result.AsSpan(nonceLength + tagLength), result.AsSpan(nonceLength, tagLength));
        return result;
    }

    public byte[]? Unprotect(byte[] encrypted)
    {
        if (encrypted.Length < nonceLength + tagLength)
            return null;
        var value = new byte[encrypted.Length - nonceLength - tagLength];
        using var aes = new AesGcm(key, tagLength);
        try
        {
            aes.Decrypt(encrypted.AsSpan(0, nonceLength), encrypted.AsSpan(nonceLength + tagLength), encrypted.AsSpan(nonceLength, tagLength), value);
            return value;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }
}
