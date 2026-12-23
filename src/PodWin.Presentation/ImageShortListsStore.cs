using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PodWin.Core;

namespace PodWin.Presentation;

[Flags]
public enum ImageShortListsLoadNotice
{
    None = 0,
    /// <summary>The file could not be read. It is left as it is.</summary>
    Unreadable = 1,
    /// <summary>The file is not a valid list file. It is left as it is.</summary>
    Damaged = 2,
    /// <summary>A newer PodWin wrote the file. It is left as it is.</summary>
    NewerVersion = 4,
    /// <summary>
    /// A reference in the file no longer passes the pull validator, or an allowed lookup names no known registry host. The
    /// entry was left out.
    /// </summary>
    ReferencesIgnored = 8
}

/// <summary>
/// CanSave is false for a file that was not read; saving is refused until the person asks to start a new list.
/// </summary>
public sealed record ImageShortListsLoadResult(
    ImageShortLists Lists, ImageShortListsLoadNotice Notice = ImageShortListsLoadNotice.None, bool CanSave = true);

/// <summary>
/// Another save of the lists holds the file lock, in this PodWin or in another one. Nothing was written and the file is as
/// it was, so the save can be tried again after the other one ended. A file that is damaged, unreadable or newer is not
/// this: it is a plain <see cref="IOException"/>.
/// </summary>
public sealed class ImageShortListsBusyException() : IOException("Another save of the image lists is running.");

public interface IImageShortListsStore
{
    Task<ImageShortListsLoadResult> LoadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Throws <see cref="ImageShortListsBusyException"/> while another save is running, and <see cref="IOException"/> while the
    /// file is damaged, unreadable or newer than this PodWin. Callers run their saves one at a time.
    /// </summary>
    Task SaveAsync(ImageShortLists lists, CancellationToken cancellationToken);

    /// <summary>
    /// The explicit request of the person to replace a file that is damaged, unreadable or newer with an empty list. The
    /// new list also allows no lookup, because nothing can be trusted of the file that it replaces. Throws
    /// <see cref="ImageShortListsBusyException"/> while another save is running.
    /// </summary>
    Task StartNewListAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The recent and pinned references and the allowed lookups, in a small file beside <c>settings.json</c> with a schema
/// version of its own. It is saved the way the settings are: to a staging file first, then committed in one step.
/// </summary>
public sealed class JsonImageShortListsStore : IImageShortListsStore
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "image-lists.json";
    internal const int MaximumBytes = 256 * 1024;

    private const int errorSharingViolation = 32;
    private const int errorLockViolation = 33;

    private readonly string directoryPath;
    private readonly string path;
    private readonly Func<string, string, CancellationToken, Task> commit;

    public JsonImageShortListsStore(string directoryPath) : this(directoryPath, JsonSettingsStore.CommitAsync)
    {
    }

    // Tests replace the last step of a save, to see what is on disk when it runs and to make it fail.
    internal JsonImageShortListsStore(string directoryPath, Func<string, string, CancellationToken, Task> commit)
    {
        this.directoryPath = directoryPath;
        this.commit = commit;
        path = Path.Combine(directoryPath, FileName);
    }

    public async Task<ImageShortListsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (new FileInfo(path) is { Exists: true, Length: > MaximumBytes })
                return new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false);
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            var versionElement = root.GetProperty("SchemaVersion");
            if (versionElement.ValueKind != JsonValueKind.Number)
                throw new JsonException();
            // A version that does not fit a number of this PodWin can only come from a newer one.
            if (!versionElement.TryGetInt32(out var version))
            {
                return versionElement.GetDouble() > CurrentSchemaVersion
                    ? new(ImageShortLists.Empty, ImageShortListsLoadNotice.NewerVersion, CanSave: false)
                    : throw new JsonException();
            }
            if (version < 1)
                throw new JsonException();
            if (version > CurrentSchemaVersion)
                return new(ImageShortLists.Empty, ImageShortListsLoadNotice.NewerVersion, CanSave: false);

            var notice = ImageShortListsLoadNotice.None;
            var recent = ReadRecent(root.GetProperty("Recent"), ref notice);
            var pinned = ReadPinned(root.GetProperty("Pinned"), ref notice);
            var allowedLookups = ReadAllowedLookups(root, ref notice);
            return new(new ImageShortLists(recent, pinned) { AllowedLookups = allowedLookups }, notice);
        }
        catch (FileNotFoundException)
        {
            return new(ImageShortLists.Empty);
        }
        catch (DirectoryNotFoundException)
        {
            return new(ImageShortLists.Empty);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(ImageShortLists.Empty, ImageShortListsLoadNotice.Unreadable, CanSave: false);
        }
    }

    public async Task SaveAsync(ImageShortLists lists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lists);
        if (lists.Recent.Length > ImageShortLists.MaximumRecent || lists.Pinned.Length > ImageShortLists.MaximumPinned ||
            lists.Recent.Any(item => !ImageReferenceValidator.IsValid(item.Reference)) ||
            lists.Pinned.Any(reference => !ImageReferenceValidator.IsValid(reference)) ||
            lists.AllowedLookups.Any(host => !LookupHosts.IsKnown(host)))
            throw new ArgumentOutOfRangeException(nameof(lists));
        await WriteAsync(lists, mustBeWritable: true, cancellationToken).ConfigureAwait(false);
    }

    public Task StartNewListAsync(CancellationToken cancellationToken) =>
        WriteAsync(ImageShortLists.Empty, mustBeWritable: false, cancellationToken);

    private async Task WriteAsync(ImageShortLists lists, bool mustBeWritable, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directoryPath);
        // Serialize cooperating app instances, including the check of the file that is there and the atomic commit.
        await using var guard = OpenGuard();
        if (mustBeWritable && !(await LoadAsync(cancellationToken).ConfigureAwait(false)).CanSave)
            throw new IOException("The image lists file is not writable by this PodWin version until a new list is started.");
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, new
                {
                    SchemaVersion = CurrentSchemaVersion,
                    Recent = lists.Recent.Select(item => new { item.Reference, item.PulledAt }),
                    lists.Pinned,
                    lists.AllowedLookups
                }, cancellationToken: cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            await commit(staging, path, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    // A save does not wait for another one: it fails at once, and only a lock that another save holds is called busy.
    private FileStream OpenGuard()
    {
        try
        {
            return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException exception) when ((exception.HResult & 0xFFFF) is errorSharingViolation or errorLockViolation)
        {
            throw new ImageShortListsBusyException();
        }
    }

    // A reference that no longer passes the validator is left out. A value of the wrong type damages the whole file.
    private static ImmutableArray<RecentImage> ReadRecent(JsonElement element, ref ImageShortListsLoadNotice notice)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var items = new List<RecentImage>();
        foreach (var entry in element.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            var reference = entry.GetProperty("Reference").GetString() ?? throw new JsonException();
            var pulledAt = ParseTime(entry.GetProperty("PulledAt"));
            if (ImageReferenceValidator.IsValid(reference))
                items.Add(new RecentImage(reference, pulledAt));
            else
                notice |= ImageShortListsLoadNotice.ReferencesIgnored;
        }
        // Newest first and no duplicates, whatever order the file is in.
        return [.. items
            .OrderByDescending(item => item.PulledAt)
            .DistinctBy(item => item.Reference, StringComparer.Ordinal)
            .Take(ImageShortLists.MaximumRecent)];
    }

    private static ImmutableArray<string> ReadPinned(JsonElement element, ref ImageShortListsLoadNotice notice)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var references = new List<string>();
        foreach (var entry in element.EnumerateArray())
        {
            var reference = entry.ValueKind == JsonValueKind.String ? entry.GetString()! : throw new JsonException();
            if (ImageReferenceValidator.IsValid(reference))
                references.Add(reference);
            else
                notice |= ImageShortListsLoadNotice.ReferencesIgnored;
        }
        return [.. references.Distinct(StringComparer.Ordinal).Take(ImageShortLists.MaximumPinned)];
    }

    // A host that names no known registry is left out, and so is a repeat. A value of the wrong type damages the whole file.
    // A file without the member allows nothing, which is the safe answer for a file that was saved before it existed.
    private static ImmutableArray<string> ReadAllowedLookups(JsonElement root, ref ImageShortListsLoadNotice notice)
    {
        if (!root.TryGetProperty("AllowedLookups", out var element))
            return [];
        if (element.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var hosts = new List<string>();
        foreach (var entry in element.EnumerateArray())
        {
            var host = entry.ValueKind == JsonValueKind.String ? entry.GetString()! : throw new JsonException();
            if (LookupHosts.IsKnown(host))
                hosts.Add(host);
            else
                notice |= ImageShortListsLoadNotice.ReferencesIgnored;
        }
        return [.. hosts.Distinct(StringComparer.Ordinal)];
    }

    private static DateTimeOffset ParseTime(JsonElement element) =>
        element.ValueKind == JsonValueKind.String &&
        DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? time
            : throw new JsonException();
}
