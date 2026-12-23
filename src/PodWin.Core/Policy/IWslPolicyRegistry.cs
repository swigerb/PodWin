namespace PodWin.Core.Policy;

public enum PolicyValueKind
{
    DWord,
    Text,
    /// <summary>Text that WSL expands with environment variables.</summary>
    ExpandableText,
    Other
}

/// <summary>One value of a policy key, as the registry stores it. A string of an expandable value is not expanded.</summary>
public sealed record PolicyRegistryValue(string Name, PolicyValueKind Kind, uint DWord = 0, string? Text = null);

/// <summary>
/// Read-only access to <c>HKLM\Software\Policies\WSL</c>. The reader and the tests see the registry only through this
/// seam; no test reads or writes the real registry.
/// </summary>
public interface IWslPolicyRegistry
{
    /// <summary>
    /// Every value of the key, or null when the key does not exist. <paramref name="subKey"/> is empty for the policy key
    /// itself. Throws <see cref="UnauthorizedAccessException"/> or <see cref="System.Security.SecurityException"/> when
    /// access is denied, and <see cref="IOException"/> when the key cannot be read.
    /// </summary>
    IReadOnlyList<PolicyRegistryValue>? ReadKey(string subKey);
}
