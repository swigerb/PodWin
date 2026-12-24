using System.Runtime.Versioning;
using Microsoft.Win32;

namespace PodWin.Core.Policy;

/// <summary>
/// Reads <c>HKLM\Software\Policies\WSL</c> in the 64-bit view, read-only, so it needs no administrator rights. It never
/// writes, creates or deletes anything.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPolicyRegistry : IWslPolicyRegistry
{
    private const string policyKeyPath = @"Software\Policies\WSL";

    public IReadOnlyList<PolicyRegistryValue>? ReadKey(string subKey)
    {
        ArgumentNullException.ThrowIfNull(subKey);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(subKey.Length == 0 ? policyKeyPath : policyKeyPath + @"\" + subKey, writable: false);
        if (key is null)
            return null;

        var values = new List<PolicyRegistryValue>();
        foreach (var name in key.GetValueNames())
        {
            var kind = key.GetValueKind(name);
            var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            values.Add(kind switch
            {
                RegistryValueKind.DWord when data is int number => new(name, PolicyValueKind.DWord, unchecked((uint)number)),
                RegistryValueKind.String when data is string text => new(name, PolicyValueKind.Text, Text: text),
                RegistryValueKind.ExpandString when data is string text => new(name, PolicyValueKind.ExpandableText, Text: text),
                _ => new(name, PolicyValueKind.Other)
            });
        }
        return values;
    }
}
