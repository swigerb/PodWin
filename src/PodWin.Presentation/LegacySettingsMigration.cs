using System.Runtime.CompilerServices;
using System.Text.Json;

namespace PodWin.Presentation;

public enum SettingsMigrationOutcome { NoLegacy, AlreadyPresent, Copied, Rejected, Busy, Failed }

public sealed record SettingsMigrationResult(SettingsMigrationOutcome Outcome, int? HResult = null);

// One-time, copy-only import of the legacy settings.json. The legacy directory belongs to the
// installer: this code only reads one exact file from it and never creates, renames or deletes
// anything there. The destination is authoritative and is never overwritten.
public static class LegacySettingsMigration
{
    public const string FileName = "settings.json";
    public const int MaxLegacyBytes = 64 * 1024;
    public const int MaxJsonDepth = 32;
    private const int lockAttempts = 5;

    public static async Task<SettingsMigrationResult> RunAsync(
        string legacyDirectory, string settingsDirectory, CancellationToken cancellationToken)
    {
        try
        {
            var destination = Path.Combine(settingsDirectory, FileName);
            if (Exists(destination))
                return new(SettingsMigrationOutcome.AlreadyPresent);
            if (Exists(settingsDirectory) && !IsRealDirectory(settingsDirectory))
                return new(SettingsMigrationOutcome.Rejected);
            Directory.CreateDirectory(settingsDirectory);

            await using var guard = await AcquireLockAsync(Path.Combine(settingsDirectory, FileName + ".lock"), cancellationToken);
            if (guard is null)
                return new(SettingsMigrationOutcome.Busy);
            if (Exists(destination))
                return new(SettingsMigrationOutcome.AlreadyPresent);

            if (!Exists(legacyDirectory))
                return new(SettingsMigrationOutcome.NoLegacy);
            if (!IsRealDirectory(legacyDirectory))
                return new(SettingsMigrationOutcome.Rejected);
            var source = Path.Combine(legacyDirectory, FileName);
            if (!Exists(source))
                return new(SettingsMigrationOutcome.NoLegacy);
            var info = new FileInfo(source);
            if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || info.LinkTarget is not null ||
                info.Length is 0 or > MaxLegacyBytes)
                return new(SettingsMigrationOutcome.Rejected);

            var bytes = new byte[MaxLegacyBytes + 1];
            var read = 0;
            // Share.Delete lets an older PodWin's File.Replace proceed while we read a snapshot.
            // A residual TOCTOU between the checks and the open stays inside the user's own profile.
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, true))
            {
                if ((new FileInfo(source).Attributes & FileAttributes.ReparsePoint) != 0)
                    return new(SettingsMigrationOutcome.Rejected);
                int n;
                while (read < bytes.Length && (n = await input.ReadAsync(bytes.AsMemory(read), cancellationToken)) > 0)
                    read += n;
            }
            if (read is 0 or > MaxLegacyBytes)
                return new(SettingsMigrationOutcome.Rejected);
            var content = bytes.AsMemory(0, read);
            if (!HasSchemaVersion(content))
                return new(SettingsMigrationOutcome.Rejected);

            var temp = Path.Combine(settingsDirectory, $"{FileName}.{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough | FileOptions.Asynchronous))
                    await output.WriteAsync(content, cancellationToken);
                File.Move(temp, destination, overwrite: false);
                return new(SettingsMigrationOutcome.Copied);
            }
            catch (IOException) when (Exists(destination))
            {
                return new(SettingsMigrationOutcome.AlreadyPresent);
            }
            finally
            {
                try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(SettingsMigrationOutcome.Failed, e.HResult);
        }
    }

    // FileSystemInfo.Attributes does not follow links and reports -1 only when nothing exists.
    private static bool Exists(string path) => (int)new FileInfo(path).Attributes != -1;

    private static bool IsRealDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        return (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory &&
            info.LinkTarget is null;
    }

    private static bool HasSchemaVersion(ReadOnlyMemory<byte> content)
    {
        try
        {
            using var document = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = MaxJsonDepth });
            return document.RootElement is { ValueKind: JsonValueKind.Object } root &&
                root.TryGetProperty("SchemaVersion", out var version) &&
                version.ValueKind == JsonValueKind.Number &&
                version.TryGetInt32(out var value) && value >= 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<FileStream?> AcquireLockAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.Asynchronous);
            }
            catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33)
            {
                if (attempt >= lockAttempts)
                    return null;
                await Task.Delay(50 * attempt, cancellationToken);
            }
        }
    }
}

// Runs the migration once before the first Load or Save, then delegates. A canceled run is
// not memoized, so the next call retries.
public sealed class MigratingSettingsStore(
    ISettingsStore inner,
    Func<CancellationToken, Task<SettingsMigrationResult>> migrate,
    Action<SettingsMigrationResult>? report = null) : ISettingsStore
{
    private readonly object gate = new();
    private Task? migration;

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        await EnsureMigratedAsync(cancellationToken);
        return await inner.LoadAsync(cancellationToken);
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        await EnsureMigratedAsync(cancellationToken);
        await inner.SaveAsync(settings, cancellationToken);
    }

    private async Task EnsureMigratedAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task task;
            lock (gate)
            {
                if (migration is null)
                {
                    var self = new StrongBox<Task?>();
                    migration = self.Value = MigrateAsync(self, cancellationToken);
                }
                task = migration;
            }
            try
            {
                await task.WaitAsync(cancellationToken);
                return;
            }
            catch (OperationCanceledException)
            {
                // Never keep a canceled migration, whatever the timing.
                Forget(task);
                cancellationToken.ThrowIfCancellationRequested();
                // Another caller's token canceled the shared run; wait for it to settle and retry.
                await Task.WhenAny(task);
            }
        }
    }

    private void Forget(Task task)
    {
        lock (gate)
            if (ReferenceEquals(migration, task) && task.IsCanceled)
                migration = null;
    }

    private async Task MigrateAsync(StrongBox<Task?> self, CancellationToken cancellationToken)
    {
        // Yield so the caller has stored the task in 'migration' before any clearing below.
        await Task.Yield();
        SettingsMigrationResult result;
        try
        {
            result = await migrate(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            lock (gate)
                if (ReferenceEquals(migration, self.Value))
                    migration = null;
            throw;
        }
        catch (Exception e)
        {
            result = new(SettingsMigrationOutcome.Failed, e.HResult);
        }
        if (result.Outcome is SettingsMigrationOutcome.Rejected or SettingsMigrationOutcome.Failed or SettingsMigrationOutcome.Busy)
        {
            try { report?.Invoke(result); } catch (Exception) { }
        }
    }
}
