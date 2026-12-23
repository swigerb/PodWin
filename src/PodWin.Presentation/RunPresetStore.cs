using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>A named set of values for the Run form. Applying one fills in the form and runs nothing.</summary>
/// <param name="IncludesHiddenValues">True when the saved file holds the values that the person marked as hidden.</param>
public sealed record RunPreset(string Name, RunFormValues Values, bool IncludesHiddenValues = false);

/// <summary>The limits that keep the presets file small and its names usable.</summary>
public static class RunPresetLimits
{
    public const int MaximumPresets = 50;
    public const int MaximumNameLength = 64;
    public const int MaximumFileBytes = 4 * 1024 * 1024;
    public const int MaximumTextLength = 4096;
    public const int MaximumArguments = 1000;

    /// <summary>The name without the space around it, or null when it can't be a preset name.</summary>
    public static string? Normalize(string? name)
    {
        var trimmed = name?.Trim();
        return trimmed is { Length: >= 1 and <= MaximumNameLength } && !trimmed.Any(char.IsControl) ? trimmed : null;
    }
}

public enum RunPresetLoadNotice
{
    None,
    /// <summary>The file was written by a newer PodWin. It is kept as it is.</summary>
    UnsupportedSchema,
    /// <summary>The file is damaged, too large or not what PodWin wrote. It is kept as it is.</summary>
    Invalid,
    /// <summary>The file could not be read now. It is kept as it is.</summary>
    Unreadable
}

/// <summary>
/// What a read of the presets file found. When <see cref="CanSave"/> is false the file holds something that PodWin didn't
/// read, and it is never overwritten: only <see cref="IRunPresetStore.StartNewAsync"/> moves it aside, and only when asked.
/// </summary>
public sealed record RunPresetLoadResult(
    ImmutableArray<RunPreset> Presets, RunPresetLoadNotice Notice = RunPresetLoadNotice.None, bool CanSave = true);

public sealed class RunPresetsTooLargeException() : IOException("The presets are beyond the limits of the presets file.");

public interface IRunPresetStore
{
    Task<RunPresetLoadResult> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Replaces all presets in one atomic step. It refuses a file that it did not read in full.</summary>
    Task SaveAsync(ImmutableArray<RunPreset> presets, CancellationToken cancellationToken);

    /// <summary>Moves a file that can't be read, or is newer, aside under a new name, so that a new list can be saved.</summary>
    Task StartNewAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One JSON file beside <c>settings.json</c>, with its own schema version. A save writes a staging file and replaces the
/// file in one step, under a lock, so a failure leaves the old file whole. A hidden value is left out unless the preset asks
/// for it, and then the file holds it as plain text, which the form says.
/// </summary>
public sealed class JsonRunPresetStore(string directoryPath) : IRunPresetStore
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "run-presets.json";
    private readonly string path = Path.Combine(directoryPath, FileName);

    private static readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<RunPresetLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return new([]);
            if (info.Length > RunPresetLimits.MaximumFileBytes)
                return Kept(RunPresetLoadNotice.Invalid);

            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("SchemaVersion", out var field) ||
                !field.TryGetInt32(out var version))
                return Kept(RunPresetLoadNotice.Invalid);
            if (version > CurrentSchemaVersion)
                return Kept(RunPresetLoadNotice.UnsupportedSchema);
            if (version < 1)
                return Kept(RunPresetLoadNotice.Invalid);

            var file = document.RootElement.Deserialize<FileDto>(options);
            return file is null ? Kept(RunPresetLoadNotice.Invalid) : new(Parse(file));
        }
        catch (FileNotFoundException)
        {
            return new([]);
        }
        catch (DirectoryNotFoundException)
        {
            return new([]);
        }
        catch (Exception exception) when (
            exception is JsonException or InvalidDataException or InvalidOperationException or FormatException or ArgumentException)
        {
            return Kept(RunPresetLoadNotice.Invalid);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Kept(RunPresetLoadNotice.Unreadable);
        }
    }

    public async Task SaveAsync(ImmutableArray<RunPreset> presets, CancellationToken cancellationToken)
    {
        if (presets.IsDefault)
            throw new ArgumentException("Use a materialized list of presets.", nameof(presets));
        Validate(presets);
        var file = ToFile(presets);
        // The file that is written must be one that this store reads back, so a preset that the limits would refuse on the
        // next start is refused now.
        try
        {
            Parse(file);
        }
        catch (InvalidDataException)
        {
            throw new RunPresetsTooLargeException();
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(file, options);
        if (bytes.Length > RunPresetLimits.MaximumFileBytes)
            throw new RunPresetsTooLargeException();

        Directory.CreateDirectory(directoryPath);
        // One writer at a time, including the check of what the file holds and the atomic replace.
        await using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!(await LoadAsync(cancellationToken).ConfigureAwait(false)).CanSave)
            throw new IOException("The presets file holds something that this PodWin version did not read.");

        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await JsonSettingsStore.CommitAsync(staging, path, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    public async Task StartNewAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directoryPath);
        await using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!File.Exists(path) || (await LoadAsync(cancellationToken).ConfigureAwait(false)).CanSave)
            return;

        // The old file is never deleted. It keeps its content under a name that says when it was set aside.
        var aside = path + ".kept-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
        File.Move(path, File.Exists(aside) ? aside + "-" + Guid.NewGuid().ToString("N")[..8] : aside);
    }

    private static RunPresetLoadResult Kept(RunPresetLoadNotice notice) => new([], notice, CanSave: false);

    private static void Validate(ImmutableArray<RunPreset> presets)
    {
        if (presets.Length > RunPresetLimits.MaximumPresets)
            throw new ArgumentException("Too many presets.", nameof(presets));
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets)
            if (RunPresetLimits.Normalize(preset.Name) != preset.Name || !names.Add(preset.Name))
                throw new ArgumentException("Use a distinct name of 1 to 64 characters for each preset.", nameof(presets));
    }

    private static FileDto ToFile(ImmutableArray<RunPreset> presets) => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        Presets = [.. presets.Select(preset => new PresetDto
        {
            Name = preset.Name,
            IncludesHiddenValues = preset.IncludesHiddenValues,
            Values = new ValuesDto
            {
                Name = preset.Values.Name,
                Arguments = [.. preset.Values.Arguments],
                Ports = [.. preset.Values.Ports.Select(port => new PortDto { HostPort = port.HostPort, ContainerPort = port.ContainerPort })],
                WorkingDirectory = preset.Values.WorkingDirectory,
                Restart = OrdinaryRestartPolicyNames.ToName(preset.Values.Restart),
                Environment = [.. preset.Values.Environment.Select(variable => new EnvironmentDto
                {
                    Name = variable.Name,
                    Hidden = variable.Hidden,
                    // A hidden value is left out unless the person chose to save it. Required values and licenses belong to a
                    // starter and are not saved.
                    Value = variable.Hidden && !preset.IncludesHiddenValues ? null : variable.Value?.Reveal()
                })],
                Mounts = [.. preset.Values.Mounts.Select(mount => new MountDto
                {
                    Kind = mount.Kind.ToString(),
                    Source = mount.Source,
                    ContainerPath = mount.ContainerPath,
                    ReadOnly = mount.ReadOnly
                })]
            }
        })]
    };

    // Any structural problem makes the whole file "damaged". Dropping one preset quietly would lose data on the next save.
    private static ImmutableArray<RunPreset> Parse(FileDto file)
    {
        var dtos = file.Presets ?? [];
        if (dtos.Count > RunPresetLimits.MaximumPresets)
            throw new InvalidDataException();

        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        var presets = ImmutableArray.CreateBuilder<RunPreset>(dtos.Count);
        foreach (var dto in dtos)
        {
            var name = RunPresetLimits.Normalize(dto?.Name);
            if (dto?.Values is not { } values || name != dto.Name || !names.Add(name!))
                throw new InvalidDataException();
            presets.Add(new(name!, ParseValues(values), dto.IncludesHiddenValues));
        }

        return presets.ToImmutable();
    }

    private static RunFormValues ParseValues(ValuesDto values)
    {
        if (!OrdinaryRestartPolicyNames.TryParse(values.Restart ?? "no", out var restart) ||
            (values.Arguments?.Count ?? 0) > RunPresetLimits.MaximumArguments ||
            (values.Ports?.Count ?? 0) > OrdinaryContainerRunPlan.MaximumPorts ||
            (values.Environment?.Count ?? 0) > OrdinaryContainerRunPlan.MaximumEnvironmentValues ||
            (values.Mounts?.Count ?? 0) > OrdinaryContainerRunPlan.MaximumMounts)
            throw new InvalidDataException();

        return new RunFormValues
        {
            Name = Text(values.Name),
            Arguments = [.. (values.Arguments ?? []).Select(argument => Text(argument))],
            Ports = [.. (values.Ports ?? []).Select(port =>
                port is null ? throw new InvalidDataException() : new RunFormPort(Text(port.HostPort), Text(port.ContainerPort)))],
            WorkingDirectory = Text(values.WorkingDirectory),
            Restart = restart,
            Environment = [.. (values.Environment ?? []).Select(variable => variable is null
                ? throw new InvalidDataException()
                : new RunFormEnvironmentValue(
                    Text(variable.Name, RunInputRules.MaximumEnvironmentNameLength),
                    variable.Value is null ? null : new RunSecretText(Text(variable.Value, RunInputRules.MaximumEnvironmentValueLength)),
                    variable.Hidden))],
            Mounts = [.. (values.Mounts ?? []).Select(mount => mount is null || !Enum.TryParse<OrdinaryRunMountKind>(mount.Kind, out var kind) ||
                !Enum.IsDefined(kind) || kind.ToString() != mount.Kind
                    ? throw new InvalidDataException()
                    : new RunFormMount(kind, Text(mount.Source), Text(mount.ContainerPath), mount.ReadOnly))]
        };
    }

    private static string Text(string? value, int maximum = RunPresetLimits.MaximumTextLength) =>
        value is not null && value.Length <= maximum && RunInputRules.IsWellFormed(value) ? value : throw new InvalidDataException();

    private sealed class FileDto
    {
        public int? SchemaVersion { get; set; }
        public List<PresetDto?>? Presets { get; set; }
    }

    private sealed class PresetDto
    {
        public string? Name { get; set; }
        public bool IncludesHiddenValues { get; set; }
        public ValuesDto? Values { get; set; }
    }

    private sealed class ValuesDto
    {
        public string? Name { get; set; }
        public List<string?>? Arguments { get; set; }
        public List<PortDto?>? Ports { get; set; }
        public string? WorkingDirectory { get; set; }
        public string? Restart { get; set; }
        public List<EnvironmentDto?>? Environment { get; set; }
        public List<MountDto?>? Mounts { get; set; }
    }

    private sealed class PortDto
    {
        public string? HostPort { get; set; }
        public string? ContainerPort { get; set; }
    }

    private sealed class EnvironmentDto
    {
        public string? Name { get; set; }
        public string? Value { get; set; }
        public bool Hidden { get; set; }
    }

    private sealed class MountDto
    {
        public string? Kind { get; set; }
        public string? Source { get; set; }
        public string? ContainerPath { get; set; }
        public bool ReadOnly { get; set; }
    }
}
