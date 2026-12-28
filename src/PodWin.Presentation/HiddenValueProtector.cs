using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PodWin.Presentation;

/// <summary>Encrypts a hidden value before it is written to a file. A failure never says anything about the value.</summary>
public interface IHiddenValueProtector
{
    /// <exception cref="CryptographicException">The value could not be encrypted. It must not be saved in another form.</exception>
    byte[] Protect(byte[] value);

    /// <summary>The value, or null when it can't be decrypted, for example because another user or PC encrypted it.</summary>
    byte[]? Unprotect(byte[] encrypted);
}

/// <summary>
/// Windows data protection (DPAPI) for the current user. It keeps the value from other users and from a copy of the file on
/// another PC. A program that runs as the same user can decrypt it.
/// </summary>
public sealed class WindowsHiddenValueProtector : IHiddenValueProtector
{
    // Windows must fail instead of showing a prompt of its own.
    private const uint uiForbidden = 0x1;

    public byte[] Protect(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Transform(value, protect: true, out var error) ??
            throw new CryptographicException("Windows could not encrypt a hidden value.", new Win32Exception(error));
    }

    public byte[]? Unprotect(byte[] encrypted)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        return Transform(encrypted, protect: false, out _);
    }

    private static byte[]? Transform(byte[] input, bool protect, out int error)
    {
        // Windows refuses a null pointer, and an empty array has no address, so an empty value gets a buffer of one byte that
        // its length leaves out.
        var pinned = GCHandle.Alloc(input.Length == 0 ? new byte[1] : input, GCHandleType.Pinned);
        var output = default(DataBlob);
        try
        {
            var source = new DataBlob { Length = input.Length, Data = pinned.AddrOfPinnedObject() };
            var done = protect
                ? CryptProtectData(ref source, null, 0, 0, 0, uiForbidden, ref output)
                : CryptUnprotectData(ref source, 0, 0, 0, 0, uiForbidden, ref output);
            error = done ? 0 : Marshal.GetLastPInvokeError();
            if (!done)
                return null;

            var result = new byte[output.Length];
            if (output.Length > 0)
                Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            pinned.Free();
            if (output.Data != 0)
            {
                // The buffer of Windows can hold the plain value, so it is cleared before it is given back.
                Marshal.Copy(new byte[output.Length], 0, output.Data, output.Length);
                Marshal.FreeHGlobal(output.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public nint Data;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, nint entropy, nint reserved, nint prompt, uint flags, ref DataBlob dataOut);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, nint description, nint entropy, nint reserved, nint prompt, uint flags, ref DataBlob dataOut);
}
