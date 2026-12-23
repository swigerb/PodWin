using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace PodWin.Core.Shells;

/// <summary>
/// The one-time token of a shell launch: 32 random bytes as hex. It is part of the pipe name. It is not a secret
/// (other programs of the same user can read a command line), so the pipe also checks who connects.
/// </summary>
public sealed class ShellLaunchToken : IEquatable<ShellLaunchToken>
{
    public const int ByteLength = 32;
    public const string PipeNamePrefix = "PodWin.Shell.";

    private ShellLaunchToken(string value) => Value = value;

    public string Value { get; }

    public string PipeName => PipeNamePrefix + Value;

    public static ShellLaunchToken Create() => new(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(ByteLength)));

    public static bool TryParse(string? text, [NotNullWhen(true)] out ShellLaunchToken? token)
    {
        token = null;
        if (text is not { Length: ByteLength * 2 } || !text.All(IsLowerHex))
            return false;
        token = new(text);
        return true;
    }

    public bool Equals(ShellLaunchToken? other) =>
        other is not null && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(Value), System.Text.Encoding.ASCII.GetBytes(other.Value));

    public override bool Equals(object? obj) => Equals(obj as ShellLaunchToken);

    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);

    // Never print the value: a log line or an exception message must not carry it.
    public override string ToString() => "ShellLaunchToken";

    private static bool IsLowerHex(char character) => character is (>= '0' and <= '9') or (>= 'a' and <= 'f');
}
