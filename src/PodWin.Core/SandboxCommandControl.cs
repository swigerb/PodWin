using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace PodWin.Core;

internal enum SandboxCommandWrapperMode
{
    Unavailable,
    PidOnly,
    ProcessGroup
}

internal sealed class SandboxCommandPlan
{
    internal const string ControlDirectory = "/tmp/.podwin-command-pids";
    internal const int ProcessGroupProbeExitCode = 10;

    internal static string ProbeScript { get; } = NormalizeScript(
        """
        umask 077
        control_directory=$1
        mkdir -p "$control_directory" >/dev/null 2>/dev/null || exit 71
        [ -d "$control_directory" ] &&
        [ ! -L "$control_directory" ] &&
        [ -O "$control_directory" ] || exit 72
        chmod 700 "$control_directory" >/dev/null 2>/dev/null || exit 72
        command -v mv >/dev/null 2>/dev/null || exit 73
        command -v rm >/dev/null 2>/dev/null || exit 74
        IFS= read -r stat_line < "/proc/$$/stat" || exit 75
        if command -v setsid >/dev/null 2>/dev/null
        then
            setsid sh -c '
                IFS= read -r stat_line < "/proc/$$/stat" || exit 1
                stat_rest=${stat_line##*) }
                set -f
                IFS=" "
                set -- $stat_rest
                [ "$#" -ge 3 ] || exit 1
                [ "$3" = "$$" ] || exit 1
                exit 42
            ' >/dev/null 2>/dev/null
            probe_status=$?
            if [ "$probe_status" -eq 42 ]
            then
                exit 10
            fi
        fi
        exit 0
        """);

    internal static string OuterScript { get; } = NormalizeScript(
        """
        inner_script=$1
        pid_file=$2
        shift 2
        setsid sh -c "$inner_script" podwin-command "$pid_file" 1 "$@"
        status=$?
        rm -f -- "$pid_file" "$pid_file".tmp-*
        exit "$status"
        """);

    internal static string PidOnlyOuterScript { get; } = NormalizeScript(
        """
        inner_script=$1
        pid_file=$2
        shift 2
        sh -c "$inner_script" podwin-command "$pid_file" 0 "$@"
        status=$?
        rm -f -- "$pid_file" "$pid_file".tmp-*
        exit "$status"
        """);

    internal static string WrapperScript { get; } = NormalizeScript(
        """
        pid_file=$1
        grouped=$2
        shift 2
        case "$grouped" in
            0|1) ;;
            *) exit 70 ;;
        esac
        record_pid()
        {
            tracked_pid=$1
            IFS= read -r stat_line < "/proc/$tracked_pid/stat" || return 1
            stat_rest=${stat_line##*) }
            set -f
            IFS=' '
            set -- $stat_rest
            [ "$#" -ge 20 ] || return 1
            shift 19
            start_time=$1
            case "$start_time" in
                ''|*[!0-9]*) return 1 ;;
            esac
            temporary_file="$pid_file.tmp-$tracked_pid"
            (
                umask 077
                set -C
                printf '%s %s %s\n' "$tracked_pid" "$start_time" "$grouped" > "$temporary_file"
            ) || return 1
            mv -f "$temporary_file" "$pid_file" || {
                rm -f "$temporary_file"
                return 1
            }
        }
        record_pid "$$" || :
        exec "$@"
        """);

    internal static string KillScript { get; } = NormalizeScript(
        """
        pid_file=$1
        attempt=0
        while [ "$attempt" -lt 5 ] && [ ! -s "$pid_file" ]
        do
            attempt=$((attempt + 1))
            sleep 0.2 2>/dev/null || sleep 1
        done
        [ -s "$pid_file" ] || exit 70
        IFS=' ' read -r pid start_time grouped < "$pid_file" || exit 71
        case "$pid" in
            ''|*[!0-9]*) exit 72 ;;
        esac
        [ "$pid" -gt 1 ] || exit 79
        case "$start_time" in
            ''|*[!0-9]*) exit 73 ;;
        esac
        case "$grouped" in
            0|1) ;;
            *) exit 74 ;;
        esac
        IFS= read -r stat_line < "/proc/$pid/stat" || exit 75
        stat_rest=${stat_line##*) }
        set -f
        IFS=' '
        set -- $stat_rest
        [ "$#" -ge 20 ] || exit 76
        process_group=$3
        shift 19
        [ "$start_time" = "$1" ] || exit 77
        if [ "$grouped" -eq 1 ]
        then
            [ "$process_group" = "$pid" ] || exit 78
            kill -9 "-$pid" 2>/dev/null || kill -9 "$pid"
        else
            kill -9 "$pid"
        fi
        """);

    internal static string RecordPidScript { get; } = NormalizeScript(
        """
        pid_file=$1; pid=$2; selected_grouped=$3
        case "$pid" in ''|*[!0-9]*) exit 70 ;; esac
        [ "$pid" -gt 1 ] || exit 79
        case "$selected_grouped" in 0|1) ;; *) exit 71 ;; esac
        control_directory=${pid_file%/*}
        [ -d "$control_directory" ] &&
        [ ! -L "$control_directory" ] &&
        [ -O "$control_directory" ] || exit 72
        IFS= read -r stat_line < "/proc/$pid/stat" || exit 73
        stat_rest=${stat_line##*) }; set -f; IFS=' '; set -- $stat_rest
        [ "$#" -ge 20 ] || exit 74; process_group=$3; shift 19; start_time=$1
        case "$start_time" in ''|*[!0-9]*) exit 75 ;; esac
        grouped=0
        if [ "$selected_grouped" -eq 1 ] && [ "$process_group" = "$pid" ]; then grouped=1; fi
        temporary_file="$pid_file.tmp-$pid"
        (
            umask 077; set -C
            printf '%s %s %s\n' "$pid" "$start_time" "$grouped" > "$temporary_file"
        ) || exit 76
        mv -f "$temporary_file" "$pid_file" || { rm -f "$temporary_file"; exit 77; }
        """);

    internal static string CleanupScript { get; } = NormalizeScript(
        """
        rm -f "$1" "$1".tmp-*
        """);

    internal SandboxCommandPlan(string commandId)
    {
        if (commandId.Length != 32 || commandId.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("The command identifier must be 32 hexadecimal characters.", nameof(commandId));
        CommandId = commandId;
        PidFile = $"{ControlDirectory}/{commandId}.pid";
    }

    internal string CommandId { get; }
    internal string PidFile { get; }

    internal static SandboxCommandPlan Create() => new(Guid.NewGuid().ToString("N"));

    internal ImmutableArray<string> ProbeArgv { get; } =
        ["sh", "-c", ProbeScript, "podwin-command-probe", ControlDirectory];

    internal ImmutableArray<string> BuildWrapperArgv(
        ImmutableArray<string> argv, SandboxCommandWrapperMode mode)
    {
        if (argv.IsDefaultOrEmpty)
            throw new ArgumentException("argv must not be empty.", nameof(argv));
        if (argv[0].StartsWith('-'))
            throw new ArgumentException("An argv whose executable starts with '-' cannot be wrapped.", nameof(argv));
        if (mode is not SandboxCommandWrapperMode.PidOnly
            and not SandboxCommandWrapperMode.ProcessGroup)
            throw new ArgumentOutOfRangeException(nameof(mode));

        ImmutableArray<string> prefix = mode switch
        {
            SandboxCommandWrapperMode.ProcessGroup =>
                ["sh", "-c", OuterScript, "podwin-command-outer",
                    WrapperScript, PidFile],
            _ => ["sh", "-c", PidOnlyOuterScript, "podwin-command-outer",
                WrapperScript, PidFile]
        };
        return prefix.AddRange(argv);
    }

    internal ImmutableArray<string> KillArgv =>
        ["sh", "-c", KillScript, "podwin-command-kill", PidFile];

    internal ImmutableArray<string> RecordPidArgv(uint pid,SandboxCommandWrapperMode mode)=>
        mode==SandboxCommandWrapperMode.Unavailable?throw new SandboxCapabilityUnavailableException(
            "In-container PID control is unavailable for this image."):
            ["sh","-c",RecordPidScript,"podwin-command-record",PidFile,
                pid.ToString(CultureInfo.InvariantCulture),mode==SandboxCommandWrapperMode.ProcessGroup?"1":"0"];

    internal ImmutableArray<string> CleanupArgv =>
        ["sh", "-c", CleanupScript, "podwin-command-cleanup", PidFile];

    internal static SandboxCommandWrapperMode ModeFromProbeExitCode(int exitCode) => exitCode switch
    {
        0 => SandboxCommandWrapperMode.PidOnly,
        ProcessGroupProbeExitCode => SandboxCommandWrapperMode.ProcessGroup,
        _ => SandboxCommandWrapperMode.Unavailable
    };

    private static string NormalizeScript(string script)
    {
        var normalized = new StringBuilder(script.Length);
        foreach (char character in script)
            if (character != '\r')
                normalized.Append(character);
        return normalized.ToString();
    }
}
