using System.Runtime.Versioning;
using Microsoft.Win32;

namespace PodWin.App.DirectStartup;

public static class WindowsStartupApprovalParser
{
    private const int valueLength = 12;

    public static WindowsStartupApprovalState Parse(ReadOnlySpan<byte> value)
    {
        if (value.Length != valueLength || value[1] != 0 || value[2] != 0 || value[3] != 0)
            return WindowsStartupApprovalState.Unknown;

        return value[0] switch
        {
            0x02 => WindowsStartupApprovalState.Enabled,
            0x03 => WindowsStartupApprovalState.Disabled,
            _ => WindowsStartupApprovalState.Unknown
        };
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsDirectStartupStore : IDirectStartupStore
{
    private const string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? ReadCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: false);
        if (key is null || !key.GetValueNames().Contains(DirectStartupRegistration.ValueName, StringComparer.OrdinalIgnoreCase))
            return null;

        if (key.GetValueKind(DirectStartupRegistration.ValueName) != RegistryValueKind.String ||
            key.GetValue(DirectStartupRegistration.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command)
        {
            throw new IOException("The startup registration value is invalid.");
        }

        return command;
    }

    public void WriteCommand(string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true)
            ?? throw new IOException("The startup registration key could not be opened.");
        key.SetValue(DirectStartupRegistration.ValueName, command, RegistryValueKind.String);
    }

    public void DeleteCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
        key?.DeleteValue(DirectStartupRegistration.ValueName, throwOnMissingValue: false);
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsStartupApprovalReader : IWindowsStartupApprovalReader
{
    private const string startupApprovedKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public WindowsStartupApprovalState ReadState()
    {
        using var key = Registry.CurrentUser.OpenSubKey(startupApprovedKeyPath, writable: false);
        if (key is null || !key.GetValueNames().Contains(DirectStartupRegistration.ValueName, StringComparer.OrdinalIgnoreCase))
            return WindowsStartupApprovalState.Unknown;

        if (key.GetValueKind(DirectStartupRegistration.ValueName) != RegistryValueKind.Binary ||
            key.GetValue(DirectStartupRegistration.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not byte[] value)
        {
            return WindowsStartupApprovalState.Unknown;
        }

        return WindowsStartupApprovalParser.Parse(value);
    }
}
