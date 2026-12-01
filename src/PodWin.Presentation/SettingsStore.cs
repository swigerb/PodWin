using System.Text.Json;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public enum Appearance { System, Light, Dark }
public sealed record AppSettings(
    Appearance Appearance = Appearance.System,
    WindowPlacement? Placement = null,
    AgentSandboxSettings? AgentSandboxes = null,
    SessionCreationRequest? OwnedSession = null);
// The store reports what went wrong, not display text, so the view model can localize it.
// UnsupportedSchema, Invalid and Unreadable each replace the whole file with defaults;
// PlacementIgnored and AgentSandboxesIgnored can occur together.
[Flags]
public enum SettingsLoadNotice
{
    None = 0,
    UnsupportedSchema = 1,
    Invalid = 2,
    Unreadable = 4,
    PlacementIgnored = 8,
    AgentSandboxesIgnored = 16,
    OwnedSessionIgnored = 32,
}

// RequiresExplicitSave marks a load whose next write would repair, migrate, or replace
// content that was not read; only an explicit user save may do that, never background
// state such as placement.
public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadNotice Notice = SettingsLoadNotice.None, bool CanSave = true, bool RequiresExplicitSave = false);

public interface ISettingsStore
{
    Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
}

public sealed class JsonSettingsStore(string directoryPath) : ISettingsStore
{
    public const int CurrentSchemaVersion = 2;
    private readonly string path = Path.Combine(directoryPath, "settings.json");
    // NetworkPolicy pairs an IReadOnlyList constructor with an ImmutableArray
    // property, which the default serializer cannot bind; this converter round-trips it.
    private static readonly JsonSerializerOptions options = new()
    {
        Converters = { new NetworkPolicyJsonConverter() }
    };

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
            var root = document.RootElement;
            if (!root.GetProperty("SchemaVersion").TryGetInt32(out var version) || version > CurrentSchemaVersion)
                return new(new(), SettingsLoadNotice.UnsupportedSchema, CanSave: false, RequiresExplicitSave: true);
            if (version < 0)
                throw new JsonException();
            // Version 0 used Theme; migration is in memory until the next explicit save.
            var value = root.GetProperty(version == 0 ? "Theme" : "Appearance").GetString();
            if (!Enum.TryParse<Appearance>(value, out var appearance) || !Enum.IsDefined(appearance) ||
                value != appearance.ToString())
                throw new JsonException();
            WindowPlacement? placement = null;
            var notice = SettingsLoadNotice.None;
            if (root.TryGetProperty("Placement", out var field) && field.ValueKind != JsonValueKind.Null)
            {
                WindowPlacement? parsed = null;
                try { parsed = field.Deserialize<WindowPlacement>(); }
                catch (JsonException) { }
                if (parsed is { IsValid: true })
                    placement = parsed;
                else
                    notice |= SettingsLoadNotice.PlacementIgnored;
            }
            // Sandbox settings have existed since schema 2. Older schemas migrate
            // to disabled defaults without parsing unknown fields.
            AgentSandboxSettings? agentSandboxes = null;
            var sandboxIgnored = false;
            if (version >= 2)
                (agentSandboxes, sandboxIgnored) = TryParseAgentSandboxes(root);
            if (sandboxIgnored)
                notice |= SettingsLoadNotice.AgentSandboxesIgnored;
            SessionCreationRequest? ownedSession = null;
            var ownedSessionIgnored = false;
            if (version >= 2)
                (ownedSession, ownedSessionIgnored) = TryParseOwnedSession(root);
            if (ownedSessionIgnored)
                notice |= SettingsLoadNotice.OwnedSessionIgnored;
            return new(new(appearance, placement, agentSandboxes, ownedSession), notice,
                RequiresExplicitSave:
                    version < CurrentSchemaVersion || sandboxIgnored || ownedSessionIgnored);
        }
        catch (FileNotFoundException) { return new(new()); }
        catch (DirectoryNotFoundException) { return new(new()); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(new(), SettingsLoadNotice.Invalid, RequiresExplicitSave: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(new(), SettingsLoadNotice.Unreadable, CanSave: false, RequiresExplicitSave: true);
        }
    }

    // A saved sandbox block is optional. Any parse or validation failure falls
    // back to disabled defaults with a visible notice, preserving the valid
    // appearance and placement already loaded.
    private static (AgentSandboxSettings? Settings, bool Ignored) TryParseAgentSandboxes(JsonElement root)
    {
        if (!root.TryGetProperty("AgentSandboxes", out var field) || field.ValueKind == JsonValueKind.Null)
            return (null, false);
        try
        {
            return (field.Deserialize<AgentSandboxSettings>(options), false);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return (null, true);
        }
    }

    private static (SessionCreationRequest? Request, bool Ignored) TryParseOwnedSession(
        JsonElement root)
    {
        if (!root.TryGetProperty(nameof(AppSettings.OwnedSession), out var field) ||
            field.ValueKind == JsonValueKind.Null)
            return (null, false);
        try
        {
            var request = field.Deserialize<SessionCreationRequest>();
            return SessionSetupValidator.IsPersistable(request, SessionResourceLimits.Current)
                ? (request, false)
                : (null, true);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return (null, true);
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.Appearance))
            throw new ArgumentOutOfRangeException(nameof(settings));
        if (settings.Placement is { IsValid: false })
            throw new ArgumentOutOfRangeException(nameof(settings));
        if (!SessionSetupValidator.IsPersistable(
                settings.OwnedSession, SessionResourceLimits.Current) &&
            settings.OwnedSession is not null)
            throw new ArgumentOutOfRangeException(nameof(settings));
        Directory.CreateDirectory(directoryPath);
        // Serialize cooperating app instances, including the version check and atomic commit.
        await using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!(await LoadAsync(cancellationToken)).CanSave)
            throw new IOException("The settings file is not writable by this PodWin version.");
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, new
                {
                    SchemaVersion = CurrentSchemaVersion,
                    Appearance = settings.Appearance.ToString(),
                    settings.Placement,
                    AgentSandboxes = settings.AgentSandboxes ?? AgentSandboxSettings.DisabledDefaults,
                    settings.OwnedSession
                }, options, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            await CommitAsync(staging, path, cancellationToken);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    private const int commitAttempts = 5;

    // Antivirus and indexer handles can briefly block replacing a just-written file;
    // these Win32 errors leave both files under their original names, so retrying is safe.
    internal static async Task CommitAsync(string staging, string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                    File.Replace(staging, path, null);
                else
                    File.Move(staging, path);
                return;
            }
            catch (IOException ex) when (attempt < commitAttempts && (ex.HResult & 0xFFFF) is 32 or 33 or 1175)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempt), cancellationToken);
            }
        }
    }
}
