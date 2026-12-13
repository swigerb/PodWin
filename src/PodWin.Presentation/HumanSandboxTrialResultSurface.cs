using System.Globalization;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public static class HumanSandboxTrialResultSurface
{
    public static string ExitCode(ExecResult? result) =>
        result?.ExitCode.ToString(CultureInfo.CurrentCulture) ?? "";

    public static string StandardOutput(ExecResult? result) =>
        result?.StandardOutput ?? "";

    public static string StandardError(ExecResult? result) =>
        result?.StandardError ?? "";

    public static bool IsTruncated(ExecResult? result) =>
        result?.OutputTruncated == true;
}
