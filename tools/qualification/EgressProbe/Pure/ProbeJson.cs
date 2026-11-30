using System.Text.Json;

namespace PodWin.Qualification.EgressProbe;

internal static class ProbeJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };
}

internal sealed record ProbeRunRecord(string SessionName, string RunId, string StoragePath, string State);

internal sealed record ProbeCrashRecord(
    string SessionName,
    string RunId,
    string StoragePath,
    string ContainerId,
    string HelperMarker,
    uint? HelperPid);

internal sealed record ProbeVmIdentity(
    string? BiosManufacturer,
    string? BiosProduct,
    string? ComputerManufacturer,
    string? ComputerModel,
    string? ChassisAssetTag);
