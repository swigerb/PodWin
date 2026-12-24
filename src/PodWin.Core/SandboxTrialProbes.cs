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
    /// The exit code that a shell gives a program that is not there. PodWin runs a command through the shell of the image when
    /// the image has a usable one, so an image with a shell answers a missing program with 127 and the message of the shell.
    /// </summary>
    public const int ProgramNotFoundExitCode = 127;

    /// <summary>
    /// The exit code of a program that can't start when the command runs directly, as it does in an image without a usable
    /// shell. WSLc 3.1.0 reports a program that can't start as a process that already exited with the code that its engine
    /// recorded, never as a failed call (WSLCContainerImpl::Exec in src/windows/wslcsession/WSLCContainer.cpp). That engine is
    /// Docker 25.0.3 (src/windows/inc/docker_schema.h). Its ContainerExecStart records 127 for a program that is not found
    /// and then, because the start failed, sets 126 for every process that could not start (daemon/exec.go), so a missing
    /// program answers 126 on this path, with the message of the engine in the output. A later Docker keeps the 127.
    /// </summary>
    public const int ProgramCouldNotStartExitCode = 126;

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

    /// <summary>True when the image answered that the program is not there: the code that a shell gives for it.</summary>
    public static bool IsProgramMissing(ExecResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.ExitCode == ProgramNotFoundExitCode;
    }

    /// <summary>
    /// True when the engine answered that the program could not start: how an image without a shell says that it does not have
    /// the program.
    /// </summary>
    public static bool CouldNotStartProgram(ExecResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.ExitCode == ProgramCouldNotStartExitCode;
    }

    /// <summary>
    /// True for either answer. Each probe is a fixed command of a common program that an image may not have, so both answers
    /// are about the image and not a failure of PodWin.
    /// </summary>
    public static bool IsProgramUnavailable(ExecResult result) => IsProgramMissing(result) || CouldNotStartProgram(result);

    /// <summary>The limits of every trial: a lifetime, a time for one command and the bytes that one command may return.</summary>
    public static SandboxLimits CreateLimits() => new(
        runtimeTtlSeconds: LifetimeSeconds, commandTimeoutSeconds: CommandTimeoutSeconds,
        outputLimitBytes: OutputLimitBytes, cumulativeOutputBudgetBytes: OutputLimitBytes);
}
