using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Net;

namespace PodWin.Core;

/// <summary>Reads the words of a <c>docker run</c> command into values for the Run form, and notes everything that has no place there.</summary>
internal sealed class DockerRunCommandReader(ImmutableArray<DockerRunWord> words)
{
    // The options of "docker run" without a value, from Docker's own reference of 2026-12-28, with older spellings that it still takes.
    private static readonly FrozenSet<string> switches = FrozenSet.Create(StringComparer.Ordinal,
        "--detach", "--disable-content-trust", "--help", "--init", "--interactive", "--no-healthcheck", "--oom-kill-disable",
        "--privileged", "--publish-all", "--quiet", "--read-only", "--rm", "--sig-proxy", "--tty", "--use-api-socket");

    private static readonly FrozenSet<string> withValue = FrozenSet.Create(StringComparer.Ordinal,
        "--add-host", "--annotation", "--attach", "--blkio-weight", "--blkio-weight-device", "--cap-add", "--cap-drop",
        "--cgroup-parent", "--cgroupns", "--cidfile", "--cpu-count", "--cpu-percent", "--cpu-period", "--cpu-quota",
        "--cpu-rt-period", "--cpu-rt-runtime", "--cpu-shares", "--cpus", "--cpuset-cpus", "--cpuset-mems", "--detach-keys",
        "--device", "--device-cgroup-rule", "--device-read-bps", "--device-read-iops", "--device-write-bps",
        "--device-write-iops", "--dns", "--dns-opt", "--dns-option", "--dns-search", "--domainname", "--entrypoint", "--env",
        "--env-file", "--expose", "--gpus", "--group-add", "--health-cmd", "--health-interval", "--health-retries",
        "--health-start-interval", "--health-start-period", "--health-timeout", "--hostname", "--io-maxbandwidth",
        "--io-maxiops", "--ip", "--ip6", "--ipc", "--isolation", "--kernel-memory", "--label", "--label-file", "--link",
        "--link-local-ip", "--log-driver", "--log-opt", "--mac-address", "--memory", "--memory-reservation", "--memory-swap",
        "--memory-swappiness", "--mount", "--name", "--net", "--net-alias", "--network", "--network-alias", "--oom-score-adj",
        "--pid", "--pids-limit", "--platform", "--publish", "--pull", "--restart", "--runtime", "--security-opt", "--shm-size",
        "--stop-signal", "--stop-timeout", "--storage-opt", "--sysctl", "--tmpfs", "--ulimit", "--umask", "--user", "--userns",
        "--uts", "--volume", "--volume-driver", "--volumes-from", "--workdir");

    private static readonly FrozenDictionary<char, string> shortNames = new Dictionary<char, string>
    {
        ['a'] = "--attach", ['c'] = "--cpu-shares", ['d'] = "--detach", ['e'] = "--env", ['h'] = "--hostname",
        ['i'] = "--interactive", ['l'] = "--label", ['m'] = "--memory", ['p'] = "--publish", ['P'] = "--publish-all",
        ['q'] = "--quiet", ['t'] = "--tty", ['u'] = "--user", ['v'] = "--volume", ['w'] = "--workdir"
    }.ToFrozenDictionary();

    // What gives the container more access, and what takes access away. Leaving either out makes another container than the
    // command describes, so these are named first.
    private static readonly FrozenSet<string> access = FrozenSet.Create(StringComparer.Ordinal,
        "--cap-add", "--cap-drop", "--cgroup-parent", "--cgroupns", "--device", "--device-cgroup-rule", "--gpus", "--group-add",
        "--ipc", "--isolation", "--net", "--network", "--pid", "--pids-limit", "--privileged", "--publish-all", "--read-only",
        "--runtime", "--security-opt", "--sysctl", "--ulimit", "--umask", "--use-api-socket", "--user", "--userns", "--uts",
        "--volumes-from");

    private readonly List<DockerRunNote> notes = [];
    private readonly List<RunFormPort> ports = [];
    private readonly List<RunFormEnvironmentValue> environment = [];
    private readonly Dictionary<string, int> environmentRows = new(StringComparer.Ordinal);
    private readonly List<RunFormMount> mounts = [];
    private string name = "";
    private string workingDirectory = "";
    private OrdinaryRestartPolicy restart;
    private bool portsWereWider;
    private int position;

    public DockerRunCommand Read()
    {
        if (!SkipCommandName())
            return new(DockerRunCommandProblem.NotDockerRun);

        while (position < words.Length && words[position].Text is ['-', _, ..] option)
        {
            if (option == "--")
            {
                position++;
                break;
            }
            if ((option.StartsWith("--", StringComparison.Ordinal) ? Long() : Short()) is { } problem)
                return problem;
        }

        if (position == words.Length)
            return new(DockerRunCommandProblem.ImageMissing);
        var image = words[position++];
        if (image.HasVariable || !ImageReferenceValidator.IsValid(image.Text))
            return new(DockerRunCommandProblem.ImageInvalid);
        var arguments = words[position..];
        return new(DockerRunCommandProblem.None)
        {
            Image = image.Text,
            Values = new()
            {
                Name = name,
                Arguments = [.. arguments.Select(word => word.Text)],
                Ports = [.. ports],
                WorkingDirectory = workingDirectory,
                Restart = restart,
                Environment = [.. environment],
                Mounts = [.. mounts]
            },
            Notes = [.. notes.Distinct()],
            ArgumentHasVariable = arguments.Any(word => word.HasVariable),
            PortsWereWider = portsWereWider
        };
    }

    // "docker run", "docker container run" and the same after sudo or after the $ of a prompt.
    private bool SkipCommandName()
    {
        foreach (var prefix in new[] { "$", "sudo" })
            if (Is(prefix))
                position++;
        if (!Is("docker") && !Is("docker.exe"))
            return false;
        position++;
        if (Is("container"))
            position++;
        if (!Is("run"))
            return false;
        position++;
        return true;
    }

    private bool Is(string text) =>
        position < words.Length && string.Equals(words[position].Text, text, StringComparison.OrdinalIgnoreCase);

    private DockerRunCommand? Long()
    {
        var word = words[position++];
        var equals = word.Text.IndexOf('=');
        var option = equals < 0 ? word.Text : word.Text[..equals];
        DockerRunWord? value = equals < 0 ? null : word with { Text = word.Text[(equals + 1)..] };
        if (switches.Contains(option))
            return Switch(option, option, value?.Text);
        if (!withValue.Contains(option))
        {
            // With its value attached, an unknown option can be left out by name and the rest still reads the same.
            if (value is null)
                return new(DockerRunCommandProblem.UnknownOption, Shown(option));
            notes.Add(new(DockerRunNoteKind.AccessLeftOut, Shown(option)));
            return null;
        }
        return Value(option, option, value);
    }

    // -it, -p8080:80 and -p=8080:80 are all fine for Docker.
    private DockerRunCommand? Short()
    {
        var word = words[position++];
        for (var index = 1; index < word.Text.Length; index++)
        {
            var shown = "-" + word.Text[index];
            if (!shortNames.TryGetValue(word.Text[index], out var option))
                return new(DockerRunCommandProblem.UnknownOption, Shown(shown));
            if (switches.Contains(option))
            {
                var attached = index + 1 < word.Text.Length && word.Text[index + 1] == '=';
                if (Switch(option, shown, attached ? word.Text[(index + 2)..] : null) is { } problem)
                    return problem;
                if (attached)
                    return null;
                continue;
            }
            var rest = word.Text[(index + 1)..];
            if (rest.StartsWith('='))
                rest = rest[1..];
            return Value(option, shown, rest.Length == 0 ? null : word with { Text = rest });
        }
        return null;
    }

    private DockerRunCommand? Switch(string option, string shown, string? value)
    {
        if (IsOn(value) is not { } on)
            return new(DockerRunCommandProblem.OptionValue, shown);
        // A container of PodWin always runs in the background. An option that is turned off changes nothing, but for the two that
        // are on by themselves.
        var isDefault = option is "--sig-proxy" or "--disable-content-trust" ? on : !on;
        if (option != "--detach" && !isDefault)
            LeaveOut(option, shown);
        return null;
    }

    // What Docker takes for yes and no. Null is a word that is neither.
    private static bool? IsOn(string? value) => value switch
    {
        null or "1" or "t" or "T" or "true" or "TRUE" or "True" => true,
        "0" or "f" or "F" or "false" or "FALSE" or "False" => false,
        _ => null
    };

    private DockerRunCommand? Value(string option, string shown, DockerRunWord? attached)
    {
        if (attached is not { } value)
        {
            if (position == words.Length)
                return new(DockerRunCommandProblem.OptionValue, shown);
            value = words[position++];
        }
        switch (option)
        {
            case "--name":
                name = Text(value, shown);
                break;
            case "--workdir":
                workingDirectory = Text(value, shown);
                break;
            case "--restart":
                Restart(value, shown);
                break;
            case "--env":
                Environment(value, shown);
                break;
            case "--publish":
                Port(value, shown);
                break;
            case "--volume":
                Volume(value, shown);
                break;
            case "--mount":
                Mount(value, shown);
                break;
            default:
                LeaveOut(option, shown);
                break;
        }
        return null;
    }

    private void LeaveOut(string option, string shown) =>
        notes.Add(new(access.Contains(option) ? DockerRunNoteKind.AccessLeftOut : DockerRunNoteKind.LeftOut, shown));

    private string Text(DockerRunWord value, string shown)
    {
        if (!value.HasVariable)
            return value.Text;
        notes.Add(new(DockerRunNoteKind.ValueNeeded, shown));
        return "";
    }

    private void Restart(DockerRunWord value, string shown)
    {
        var (policy, count) = Cut(value.Text, ':');
        if (value.HasVariable || !OrdinaryRestartPolicyNames.TryParse(policy, out var parsed) ||
            count is not null && parsed != OrdinaryRestartPolicy.OnFailure)
        {
            restart = OrdinaryRestartPolicy.No;
            notes.Add(new(DockerRunNoteKind.LeftOut, shown));
            return;
        }
        restart = parsed;
        if (count is not null)
            notes.Add(new(DockerRunNoteKind.PartLeftOut, shown));
    }

    private void Environment(DockerRunWord value, string shown)
    {
        var (key, text) = Cut(value.Text, '=');
        // "-e NAME" takes the value from the PC, which PodWin doesn't read. A variable in the value is the same.
        var isNeeded = text is null || value.HasVariable;
        if (isNeeded)
            notes.Add(new(DockerRunNoteKind.ValueNeeded, shown));
        var entry = new RunFormEnvironmentValue(
            key, isNeeded ? null : new RunSecretText(text!),
            Hidden: RunEnvironmentNames.SuggestsSecret(key) || HasPasswordInAddress(text), Required: isNeeded);
        // Docker takes the last value of a name.
        if (environmentRows.TryAdd(key, environment.Count))
            environment.Add(entry);
        else
            environment[environmentRows[key]] = entry;
    }

    // postgres://user:password@host is a secret under any name.
    private static bool HasPasswordInAddress(string? text)
    {
        var start = text?.IndexOf("://", StringComparison.Ordinal) ?? -1;
        if (start < 0)
            return false;
        var address = text.AsSpan(start + 3);
        var at = address.IndexOf('@');
        return at > 0 && address[..at].Contains(':');
    }

    // [address:][host port:]container port[/protocol]
    private void Port(DockerRunWord value, string shown)
    {
        var (mapping, protocol) = Cut(value.Text, '/');
        var containerAt = mapping.LastIndexOf(':');
        var container = mapping[(containerAt + 1)..];
        var before = containerAt < 0 ? "" : mapping[..containerAt];
        var hostAt = before.EndsWith(']') ? before.Length : before.LastIndexOf(':');
        var address = hostAt < 0 ? "" : before[..hostAt];
        var host = hostAt < 0 ? before : before[Math.Min(hostAt + 1, before.Length)..];
        if (value.HasVariable || protocol is not (null or "tcp") || !IsPort(container) || host.Length > 0 && !IsPort(host) ||
            address.Length > 0 && !IPAddress.TryParse(address.Trim('[', ']'), out _))
        {
            // UDP, a range of ports, or something that is no port. The form has one TCP port in a row.
            notes.Add(new(DockerRunNoteKind.PartLeftOut, shown));
            return;
        }
        portsWereWider |= address != "127.0.0.1";
        // Without a host port Docker picks one. PodWin asks for it, because the review names the exact port.
        if (host.Length == 0)
            notes.Add(new(DockerRunNoteKind.ValueNeeded, shown));
        ports.Add(new(host, container));
    }

    private static bool IsPort(string text) =>
        text.Length is > 0 and <= 5 && text.All(char.IsAsciiDigit) && int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) is > 0 and <= 65535;

    // source:target[:settings]. A Windows drive has a colon of its own.
    private void Volume(DockerRunWord value, string shown)
    {
        var text = value.Text;
        var skip = IsDrive(text) ? 2 : 0;
        var colon = ColonAt(value, text, skip);
        if (colon < 0)
        {
            // A path alone makes a volume without a name, which the form can't.
            notes.Add(new(DockerRunNoteKind.PartLeftOut, shown));
            return;
        }
        var source = text[..colon];
        var rest = text[(colon + 1)..];
        var end = ColonAt(value, rest, IsDrive(rest) ? 2 : 0);
        var (target, settings) = end < 0 ? (rest, null) : (rest[..end], rest[(end + 1)..]);
        var readOnly = AsksForReadOnly(text);
        foreach (var setting in (settings ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            // A variable there can say "ro", so the folder isn't writable before the person says so.
            readOnly |= string.Equals(setting, "ro", StringComparison.OrdinalIgnoreCase) || value.HasVariable && MayHoldVariable(setting);
            if (setting is not ("ro" or "rw"))
                notes.Add(new(DockerRunNoteKind.PartLeftOut, shown));
        }
        Add(IsPath(source) || value.HasVariable && MayHoldVariable(source), source, target, readOnly, value.HasVariable, shown);
    }

    private void Mount(DockerRunWord value, string shown)
    {
        string type = "volume", source = "", target = "";
        var readOnly = false;
        var mayBeReadOnly = false;
        // A quoted part can hold a comma. It is rare, and half a path would be wrong, so the whole mount is left out.
        var isKnown = !value.Text.Contains('"');
        var hasMore = false;
        foreach (var part in value.Text.Split(','))
        {
            var (key, text) = Cut(part, '=');
            switch (key.ToLowerInvariant())
            {
                case "type": type = text ?? ""; break;
                case "source" or "src": source = text ?? ""; break;
                case "target" or "dst" or "destination": target = text ?? ""; break;
                case "readonly" or "ro":
                    // A word that says neither yes nor no, or a variable, never makes the folder writable.
                    hasMore |= IsOn(text) is null;
                    readOnly = IsOn(text) ?? true;
                    break;
                default:
                    hasMore = true;
                    // A part that is a variable, or the end of ${NAME:+,readonly}, can say "readonly".
                    mayBeReadOnly |= value.HasVariable && (MayHoldVariable(part) || part.EndsWith('}') || part.EndsWith(')'));
                    break;
            }
        }
        if (!isKnown || type is not ("bind" or "volume") || type == "volume" && source.Length == 0)
        {
            notes.Add(new(DockerRunNoteKind.PartLeftOut, shown));
            return;
        }
        if (hasMore)
            notes.Add(new(DockerRunNoteKind.PartLeftOut, shown));
        Add(type == "bind", source, target, readOnly || mayBeReadOnly, value.HasVariable, shown);
    }

    private void Add(bool isFolder, string source, string target, bool readOnly, bool hasVariable, string shown)
    {
        if (hasVariable)
        {
            notes.Add(new(DockerRunNoteKind.ValueNeeded, shown));
            if (MayHoldVariable(source))
                source = "";
            if (MayHoldVariable(target))
                target = "";
        }
        mounts.Add(new(isFolder ? OrdinaryRunMountKind.WindowsFolder : OrdinaryRunMountKind.Volume, source, target, readOnly));
    }

    // A word says only that it has a variable somewhere, so any part with one of these characters counts.
    private static bool MayHoldVariable(string text) => text.StartsWith('~') || text.AsSpan().IndexOfAny('$', '`', '%') >= 0;

    // However the parts of a mount are told apart, a setting "ro" anywhere in it, also in ${NAME:+:ro}, never makes the folder
    // writable. "ro" at the start of a longer name, as in :root, is no setting.
    private static bool AsksForReadOnly(string text)
    {
        for (var index = 0; index + 2 < text.Length; index++)
            if (text[index] is ':' or ',' && text.AsSpan(index + 1, 2).Equals("ro", StringComparison.OrdinalIgnoreCase) &&
                (index + 3 == text.Length || !char.IsLetterOrDigit(text[index + 3]) && text[index + 3] is not ('_' or '-' or '.' or '/' or '\\')))
                return true;
        return false;
    }

    // $env:NAME is a variable of PowerShell. In Bash, $ENV:/data and $ENV:ro are a variable named ENV and the next part.
    private static bool IsPowerShellVariable(string text, int colon)
    {
        var rest = text.AsSpan(colon + 1);
        return text.AsSpan(0, colon).EndsWith("$env", StringComparison.OrdinalIgnoreCase) &&
            rest.Length > 0 && (char.IsAsciiLetterOrDigit(rest[0]) || rest[0] == '_') &&
            (rest.Contains(':') || !rest.Contains(',') && rest is not ("ro" or "rw"));
    }

    // The next colon that parts a mount. The ones in ${NAME:-default}, $(command) and $env:NAME belong to the variable.
    private static int ColonAt(DockerRunWord word, string text, int from)
    {
        if (!word.HasVariable)
            return text.IndexOf(':', from);
        var depth = 0;
        for (var index = from; index < text.Length; index++)
        {
            if (text[index] is '{' or '(')
                depth++;
            else if (text[index] is '}' or ')')
                depth--;
            else if (text[index] == ':' && depth <= 0 && !IsPowerShellVariable(text, index))
                return index;
        }
        return -1;
    }

    private static bool IsDrive(string text) => text is [_, ':', '\\' or '/', ..] && char.IsAsciiLetter(text[0]);

    // Docker reads a source as a volume name unless it looks like a path.
    private static bool IsPath(string source) => source.AsSpan().IndexOfAny('/', '\\') >= 0 || source is "." or ".." or "~";

    private static (string Before, string? After) Cut(string text, char separator, int from = 0)
    {
        var index = text.IndexOf(separator, from);
        return index < 0 ? (text, null) : (text[..index], text[(index + 1)..]);
    }

    // An option name comes from the pasted text, so it is kept short and without characters that could garble a message.
    private static string Shown(string option)
    {
        var clean = string.Concat(option.Where(character => character is >= '!' and <= '~'));
        return clean.Length <= 40 ? clean : clean[..40] + "…";
    }
}
