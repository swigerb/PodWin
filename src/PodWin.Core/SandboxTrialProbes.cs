using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

/// <summary>The commands that a sandbox trial can run. A person chooses one of them by this name.</summary>
public enum SandboxTrialProbeId
{
    LinuxRelease,
    KernelAndArchitecture,
    CurrentUser,
    DiskSpace,
    TopLevelFolders
}

/// <summary>
/// One fixed command of a sandbox trial: a list of arguments, never a line of text. The program is the first argument. It is
/// passed on as arguments, so nothing parses it as shell text. Nothing that a person or an image supplies reaches the list, and
/// only Core can make one.
/// </summary>
public sealed class SandboxTrialProbe
{
    internal SandboxTrialProbe(SandboxTrialProbeId id, params string[] argv)
    {
        Id = id;
        Argv = [.. argv];
    }

    public SandboxTrialProbeId Id { get; }

    public ImmutableArray<string> Argv { get; }

    /// <summary>The program that the image has to have, such as <c>df</c>.</summary>
    public string Program => Argv[0];

    /// <summary>The command as the review shows it. This text is only for people to read; nothing ever runs it.</summary>
    public string Command => string.Join(' ', Argv);
}

/// <summary>
/// The fixed, read-only commands that a sandbox trial offers, and the limits that every one of them keeps. Each reads one fact
/// from the image and ends. None writes a file, installs anything or uses the network, and the sandbox has no network.
/// </summary>
public static class SandboxTrialProbes
{
    public const int LifetimeSeconds = 600;
    public const int CommandTimeoutSeconds = 60;
    public const int OutputLimitBytes = 16384;

    /// <summary>
    /// The exit code of a program that is not in the image. WSLc 3.1.0 reports a program that can't start as a process that
    /// already exited with the code that Docker recorded, never as a failed call (WSLCContainerImpl::Exec in
    /// src/windows/wslcsession/WSLCContainer.cpp). Docker records 127 when the program is not found, and a shell that runs
    /// the command does the same. 126 means that a program is there and can't run, which is another answer.
    /// </summary>
    public const int ProgramNotFoundExitCode = 127;

    public static ImmutableArray<SandboxTrialProbe> All { get; } =
    [
        new(SandboxTrialProbeId.LinuxRelease, "cat", "/etc/os-release"),
        new(SandboxTrialProbeId.KernelAndArchitecture, "uname", "-a"),
        new(SandboxTrialProbeId.CurrentUser, "id"),
        new(SandboxTrialProbeId.DiskSpace, "df", "-h"),
        new(SandboxTrialProbeId.TopLevelFolders, "ls", "-la", "/")
    ];

    /// <summary>The first probe. A trial runs it until a person chooses another.</summary>
    public static SandboxTrialProbe Default => All[0];

    public static SandboxTrialProbe? Find(SandboxTrialProbeId id) => All.FirstOrDefault(probe => probe.Id == id);

    /// <summary>The probe whose arguments these are, exactly, or null for any other list.</summary>
    public static SandboxTrialProbe? Find(ImmutableArray<string> argv) =>
        argv.IsDefault ? null : All.FirstOrDefault(probe => probe.Argv.SequenceEqual(argv, StringComparer.Ordinal));

    public static bool IsFixed(ImmutableArray<string> argv) => Find(argv) is not null;

    public static bool IsProgramMissing(ExecResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.ExitCode == ProgramNotFoundExitCode;
    }

    /// <summary>The limits of every trial: a lifetime, a time for one command and the bytes that one command may return.</summary>
    public static SandboxLimits CreateLimits() => new(
        runtimeTtlSeconds: LifetimeSeconds, commandTimeoutSeconds: CommandTimeoutSeconds,
        outputLimitBytes: OutputLimitBytes, cumulativeOutputBudgetBytes: OutputLimitBytes);
}
