using System.Collections.Immutable;
using System.Security;

namespace PodWin.Core.Policy;

/// <summary>
/// Reads the three WSL container policies: <c>AllowWSLContainer</c> and <c>AllowWSLContainerPrivileged</c>, which are DWORD
/// values of 1 (allowed) or 0 (blocked), and the registry allowlist, which is every string value under the
/// <c>WSLContainerRegistryAllowlist</c> sub-key, each read up to its first NUL. The value names of the allowlist
/// (<c>AllowedRegistry1</c> and so on) do not matter to WSL, so they do not matter here.
/// Sources in microsoft/WSL: intune/WSL.admx (the policy template) and src/windows/inc/wslpolicies.h (how the service reads
/// the values and the allowlist).
/// </summary>
public sealed class WslPolicyReader(IWslPolicyRegistry registry)
{
    public const string ContainersName = "AllowWSLContainer";
    public const string PrivilegedContainersName = "AllowWSLContainerPrivileged";
    public const string RegistryAllowlistKeyName = "WSLContainerRegistryAllowlist";

    public WslPolicySnapshot Read()
    {
        var (values, failure) = TryRead("");
        var (allowlist, allowlistFailure) = TryRead(RegistryAllowlistKeyName);
        return new(
            ReadSwitch(values, failure, ContainersName),
            ReadSwitch(values, failure, PrivilegedContainersName),
            ReadAllowlist(allowlist, allowlistFailure));
    }

    private (IReadOnlyList<PolicyRegistryValue>? Values, WslPolicyReadFailure Failure) TryRead(string subKey)
    {
        try
        {
            return (registry.ReadKey(subKey), WslPolicyReadFailure.None);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or SecurityException)
        {
            return (null, WslPolicyReadFailure.AccessDenied);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException
            or PlatformNotSupportedException or ArgumentException)
        {
            return (null, WslPolicyReadFailure.Failed);
        }
    }

    // WSL reads only a DWORD and treats any other value as set to nothing. PodWin says it could not read the value.
    private static WslPolicyValue ReadSwitch(IReadOnlyList<PolicyRegistryValue>? values, WslPolicyReadFailure failure, string name)
    {
        if (failure != WslPolicyReadFailure.None)
            return new(WslPolicyState.CouldNotRead, failure);
        var value = values?.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (value is null)
            return new(WslPolicyState.NotConfigured);
        if (value.Kind != PolicyValueKind.DWord)
            return new(WslPolicyState.CouldNotRead, WslPolicyReadFailure.WrongType);
        return value.DWord switch
        {
            1 => new(WslPolicyState.Allowed),
            0 => new(WslPolicyState.Blocked),
            _ => new(WslPolicyState.CouldNotRead, WslPolicyReadFailure.InvalidValue)
        };
    }

    // WSL takes the data of every string value up to its first NUL, skips the values that are empty then and ignores every
    // other kind of value (ReadOptionalString in src/windows/common/registry.cpp resizes the text to wcsnlen). An empty list
    // restricts nothing.
    private static RegistryAllowlist ReadAllowlist(IReadOnlyList<PolicyRegistryValue>? values, WslPolicyReadFailure failure)
    {
        if (failure != WslPolicyReadFailure.None)
            return RegistryAllowlist.CouldNotRead(failure);
        if (values is null)
            return RegistryAllowlist.NotConfigured;
        var entries = values
            .Where(value => value.Kind is PolicyValueKind.Text or PolicyValueKind.ExpandableText)
            .Select(value => (value.Name, value.Kind, Text: CutAtFirstNul(value.Text)))
            .Where(value => value.Text.Length > 0)
            .OrderBy(value => value.Name, StringComparer.Ordinal)
            .Select(value => new RegistryAllowlistEntry(value.Text, value.Kind == PolicyValueKind.ExpandableText && value.Text.Contains('%')))
            .ToImmutableArray();
        return entries.IsEmpty ? RegistryAllowlist.NotConfigured : new(RegistryAllowlistState.Configured, entries);
    }

    private static string CutAtFirstNul(string? text)
    {
        if (text is null)
            return "";
        var nul = text.IndexOf('\0');
        return nul < 0 ? text : text[..nul];
    }
}
