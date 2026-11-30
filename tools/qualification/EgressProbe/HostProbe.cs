using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace PodWin.Qualification.EgressProbe;

internal sealed record HostCommandResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

internal static class HostProbe
{
    public static async Task<ProbeVmIdentity> ReadVmIdentityAsync(CancellationToken token)
    {
        (string? biosManufacturer, string? biosProduct) = ReadBiosIdentity();
        const string command = """
            $computer = Get-CimInstance -ClassName Win32_ComputerSystem -Property Manufacturer,Model -ErrorAction Stop |
              Select-Object -First 1
            $enclosure = Get-CimInstance -ClassName Win32_SystemEnclosure -Property SMBIOSAssetTag -ErrorAction Stop |
              Select-Object -First 1
            [pscustomobject]@{
              computerManufacturer = [string]$computer.Manufacturer
              computerModel = [string]$computer.Model
              chassisAssetTag = [string]$enclosure.SMBIOSAssetTag
            } | ConvertTo-Json -Compress
            """;
        HostCommandResult result = await RunAsync(
            "powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                "-Command", command], TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.TimedOut || string.IsNullOrWhiteSpace(result.StandardOutput))
            return new(biosManufacturer, biosProduct, null, null, null);
        try
        {
            using JsonDocument document = JsonDocument.Parse(result.StandardOutput);
            JsonElement root = document.RootElement;
            return new(
                biosManufacturer,
                biosProduct,
                JsonString(root, "computerManufacturer"),
                JsonString(root, "computerModel"),
                JsonString(root, "chassisAssetTag"));
        }
        catch (JsonException)
        {
            return new(biosManufacturer, biosProduct, null, null, null);
        }
    }

    public static string? FirstLanIpv4()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up)
            .Where(item => item.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
            .SelectMany(item => item.GetIPProperties().UnicastAddresses)
            .Select(item => item.Address)
            .FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork &&
                                    !IPAddress.IsLoopback(item))?.ToString();
    }

    public static async Task<ProbeListenerSnapshot> ListeningSnapshotAsync(CancellationToken token)
    {
        const string command = """
            $items = @(Get-NetTCPConnection -State Listen -ErrorAction Stop |
              Select-Object -Property LocalAddress,LocalPort)
            if ($items.Count -eq 0) {
              Write-Output '[]'
            } else {
              $items | ConvertTo-Json -Compress
            }
            """;
        HostCommandResult result = await RunAsync(
            "powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                "-Command", command], TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.TimedOut || string.IsNullOrWhiteSpace(result.StandardOutput))
            return new(false, []);
        try
        {
            using JsonDocument json = JsonDocument.Parse(result.StandardOutput);
            IEnumerable<JsonElement> items = json.RootElement.ValueKind switch
            {
                JsonValueKind.Array => json.RootElement.EnumerateArray(),
                JsonValueKind.Object => [json.RootElement],
                _ => []
            };
            ProbeListenerEndpoint[] endpoints = items.Select(ParseListener).Where(item => item is not null)
                .Cast<ProbeListenerEndpoint>()
                .DistinctBy(item => item.Key, StringComparer.Ordinal)
                .ToArray();
            return new(true, endpoints);
        }
        catch (JsonException)
        {
            return new(false, []);
        }
    }

    public static async Task<HostCommandResult> ReadSessionInventoryAsync(CancellationToken token) =>
        await RunAsync("wslc.exe", ["info", "--format", "json"], TimeSpan.FromSeconds(20), token)
            .ConfigureAwait(false);

    public static async Task<HostCommandResult> RunAsync(
        string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken token)
    {
        var start = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        process.Start();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(token);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(token).WaitAsync(timeout, token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            timedOut = true;
            try { process.Kill(entireProcessTree: true); } catch { }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        return new(
            process.HasExited ? process.ExitCode : -1,
            (await stdout.ConfigureAwait(false)) ?? string.Empty,
            (await stderr.ConfigureAwait(false)) ?? string.Empty,
            timedOut);
    }

    private static (string? Manufacturer, string? Product) ReadBiosIdentity()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\BIOS");
            return (
                key?.GetValue("SystemManufacturer")?.ToString(),
                key?.GetValue("SystemProductName")?.ToString());
        }
        catch
        {
            return (null, null);
        }
    }

    private static string? JsonString(JsonElement root, string property) =>
        root.TryGetProperty(property, out JsonElement value) ? value.GetString() : null;

    private static ProbeListenerEndpoint? ParseListener(JsonElement item)
    {
        if (!item.TryGetProperty("LocalPort", out JsonElement portValue) ||
            !portValue.TryGetInt32(out int port) ||
            port is <= 0 or > 65535 ||
            !item.TryGetProperty("LocalAddress", out JsonElement addressValue))
            return null;
        string? addressText = addressValue.GetString();
        string addressClass = IPAddress.TryParse(addressText, out IPAddress? address)
            ? IPAddress.IsLoopback(address) ? "loopback"
                : address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ? "any" : "other"
            : "other";
        return new(addressClass, port);
    }
}
