using System.Runtime.InteropServices;

namespace PodWin.Qualification.EgressProbe;

internal static class ProbeGuard
{
    internal const string Refusal = "EgressProbe refused: run only on a disposable qualification VM.";
    internal const string AzureAssetTag = "7783-7084-3265-9085-8269-3286-77";

    public static bool Allows(
        IEnumerable<string> arguments,
        string? disposableEnvironment,
        int osBuild,
        Architecture osArchitecture,
        ProbeVmIdentity identity) =>
        arguments.Any(argument => string.Equals(argument, "--confirm-disposable-vm", StringComparison.Ordinal)) &&
        string.Equals(disposableEnvironment, "1", StringComparison.Ordinal) &&
        osBuild == 26300 &&
        osArchitecture == Architecture.X64 &&
        string.Equals(identity.BiosManufacturer, "Microsoft Corporation", StringComparison.Ordinal) &&
        string.Equals(identity.BiosProduct, "Virtual Machine", StringComparison.Ordinal) &&
        string.Equals(identity.ComputerManufacturer, "Microsoft Corporation", StringComparison.Ordinal) &&
        string.Equals(identity.ComputerModel, "Virtual Machine", StringComparison.Ordinal) &&
        string.Equals(identity.ChassisAssetTag, AzureAssetTag, StringComparison.Ordinal);
}
