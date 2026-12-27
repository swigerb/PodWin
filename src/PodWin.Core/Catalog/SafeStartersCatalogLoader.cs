using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Catalog;

public enum CatalogRefusalReason
{
    Unreadable,
    TooLarge,
    /// <summary>Not JSON, or a member is unknown, missing, null where it may not be, mistyped or repeated.</summary>
    Malformed,
    /// <summary>
    /// A text holds a control, format, line separator or paragraph separator character. Such a character hides or reorders
    /// what the person reads.
    /// </summary>
    HiddenCharacters,
    UnsupportedSchemaVersion,
    InvalidRevision,
    NoCategories,
    InvalidCategory,
    DuplicateCategory,
    NoItems,
    /// <summary>An item text, identifier or container name breaks the length or character rules of the schema.</summary>
    InvalidItem,
    DuplicateItemId,
    UnknownCategory,
    UnsupportedRegistry,
    /// <summary>The repository or tag breaks the schema, or the reference fails the pull validator.</summary>
    InvalidReference,
    ReferenceMismatch,
    TrustBadgeMismatch,
    InvalidArchitectures,
    BlankArgument,
    InvalidPort,
    DuplicatePort,
    InvalidEnvironment,
    SecretHasDefault,
    LicenseUrlNotHttps,
    LicenseIncomplete,
    LicenseAcceptedByDefault,
    InvalidMount
}

/// <summary>
/// Why a catalog was refused as a whole. <see cref="ItemId"/> names the item that broke a rule, when there is one, as
/// visible text of limited length, because the identifier of a broken item is untrusted.
/// </summary>
public sealed record CatalogRefusal(CatalogRefusalReason Reason, string? ItemId = null);

/// <summary>A whole catalog or a refusal, never a part of a catalog.</summary>
public sealed class CatalogLoadResult
{
    private CatalogLoadResult(SafeStartersCatalog? catalog, CatalogRefusal? refusal)
    {
        Catalog = catalog;
        Refusal = refusal;
    }

    public SafeStartersCatalog? Catalog { get; }
    public CatalogRefusal? Refusal { get; }
    public bool IsLoaded => Catalog is not null;

    /// <summary>
    /// The same catalog with other texts for its items, for example in the language of the person. A refusal stays a refusal,
    /// so a catalog that broke a rule never comes back this way.
    /// </summary>
    public CatalogLoadResult WithItems(Func<StarterImageItem, StarterImageItem> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return Catalog is { } catalog ? Loaded(catalog with { Items = [.. catalog.Items.Select(change)] }) : this;
    }

    internal static CatalogLoadResult Loaded(SafeStartersCatalog catalog) => new(catalog, null);

    internal static CatalogLoadResult Refused(CatalogRefusalReason reason, string? itemId = null) =>
        new(null, new CatalogRefusal(reason, itemId));
}

/// <summary>
/// Reads the shipped Safe Starters catalog strictly: the schema's shape through the serializer, then the rules a schema
/// cannot express. A catalog that breaks any rule is refused as a whole.
/// </summary>
public static class SafeStartersCatalogLoader
{
    public const string SupportedSchemaVersion = "1.0";
    public const int MaximumBytes = 1024 * 1024;

    private const int maximumDepth = 16;
    private const int maximumRefusedIdRunes = 64;
    private const string mcr = "mcr.microsoft.com";
    private const string dockerHub = "docker.io";
    private const string quay = "quay.io";
    private const string linuxAmd64 = "linux/amd64";
    private const string linuxArm64 = "linux/arm64";

    private static readonly Regex revisionPattern = Pattern(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}\z");
    private static readonly Regex idPattern = Pattern(@"\A[a-z0-9-]+\z");
    private static readonly Regex labelKeyPattern = Pattern(@"\ACatalogCategory_[A-Za-z0-9]{1,48}\z");
    private static readonly Regex repositoryPattern = Pattern(@"\A[a-z0-9]+(?:[._/-][a-z0-9]+)*\z");
    private static readonly Regex tagPattern = Pattern(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z");
    private static readonly Regex containerNamePattern = Pattern(@"\A[a-z0-9][a-z0-9-]{0,62}\z");
    private static readonly Regex environmentNamePattern = Pattern(@"\A[A-Z_][A-Z0-9_]*\z");

    public static CatalogLoadResult Load(ReadOnlyMemory<byte> utf8Json)
    {
        if (utf8Json.Length > MaximumBytes)
            return CatalogLoadResult.Refused(CatalogRefusalReason.TooLarge);

        SafeStartersCatalog? catalog;
        CatalogRefusal? hidden;
        try
        {
            // The serializer lets the last of two equal member names win; a catalog never repeats a member.
            using var document = JsonDocument.Parse(utf8Json, new JsonDocumentOptions { MaxDepth = maximumDepth, AllowDuplicateProperties = false });
            catalog = JsonSerializer.Deserialize(utf8Json.Span, SafeStartersJsonContext.Default.SafeStartersCatalog);
            hidden = catalog is null ? null : FindHiddenCharacters(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return CatalogLoadResult.Refused(CatalogRefusalReason.Malformed);
        }

        if (catalog is null)
            return CatalogLoadResult.Refused(CatalogRefusalReason.Malformed);
        var refusal = hidden ?? Validate(catalog);
        return refusal is null ? CatalogLoadResult.Loaded(catalog) : CatalogLoadResult.Refused(refusal.Reason, refusal.ItemId);
    }

    public static async Task<CatalogLoadResult> LoadFileAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length > MaximumBytes)
                return CatalogLoadResult.Refused(CatalogRefusalReason.TooLarge);
            var buffer = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            return Load(buffer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return CatalogLoadResult.Refused(CatalogRefusalReason.Unreadable);
        }
    }

    private static CatalogRefusal? Validate(SafeStartersCatalog catalog)
    {
        if (catalog.SchemaVersion != SupportedSchemaVersion)
            return Refuse(CatalogRefusalReason.UnsupportedSchemaVersion);
        if (!revisionPattern.IsMatch(catalog.CatalogRevision) ||
            !DateOnly.TryParseExact(catalog.CatalogRevision, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return Refuse(CatalogRefusalReason.InvalidRevision);
        if (catalog.Categories.IsEmpty)
            return Refuse(CatalogRefusalReason.NoCategories);
        if (catalog.Items.IsEmpty)
            return Refuse(CatalogRefusalReason.NoItems);

        var categoryIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var category in catalog.Categories)
        {
            if (!idPattern.IsMatch(category.Id) || !labelKeyPattern.IsMatch(category.LabelKey) || IsBlank(category.DefaultLabel))
                return Refuse(CatalogRefusalReason.InvalidCategory);
            if (!categoryIds.Add(category.Id))
                return Refuse(CatalogRefusalReason.DuplicateCategory);
        }

        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in catalog.Items)
        {
            var refusal = ValidateItem(item, categoryIds);
            if (refusal is not null)
                return refusal;
            if (!itemIds.Add(item.Id))
                return Refuse(CatalogRefusalReason.DuplicateItemId, item.Id);
        }
        return null;
    }

    private static CatalogRefusal? ValidateItem(StarterImageItem item, HashSet<string> categoryIds)
    {
        if (!idPattern.IsMatch(item.Id))
            return Refuse(CatalogRefusalReason.InvalidItem, item.Id);
        if (!HasLength(item.DisplayName, 64) || !HasLength(item.Summary, 140) || !HasLength(item.Publisher, 64))
            return Refuse(CatalogRefusalReason.InvalidItem, item.Id);
        if (!idPattern.IsMatch(item.CategoryId) || !categoryIds.Contains(item.CategoryId))
            return Refuse(CatalogRefusalReason.UnknownCategory, item.Id);
        if (item.Registry is not (mcr or dockerHub or quay))
            return Refuse(CatalogRefusalReason.UnsupportedRegistry, item.Id);
        if (!repositoryPattern.IsMatch(item.Repository) || !tagPattern.IsMatch(item.DefaultTag))
            return Refuse(CatalogRefusalReason.InvalidReference, item.Id);

        var reference = $"{item.Registry}/{item.Repository}:{item.DefaultTag}";
        if (item.PullReference != reference)
            return Refuse(CatalogRefusalReason.ReferenceMismatch, item.Id);
        if (!ImageReferenceValidator.IsValid(reference))
            return Refuse(CatalogRefusalReason.InvalidReference, item.Id);
        if (!MatchesRegistry(item))
            return Refuse(CatalogRefusalReason.TrustBadgeMismatch, item.Id);
        if (!HasValidArchitectures(item.Architectures))
            return Refuse(CatalogRefusalReason.InvalidArchitectures, item.Id);
        return ValidatePreset(item);
    }

    private static bool MatchesRegistry(StarterImageItem item) => item.TrustBadge switch
    {
        StarterTrustBadge.MicrosoftOfficial => item.Registry == mcr,
        StarterTrustBadge.DockerOfficial => item.Registry == dockerHub && item.Repository.StartsWith("library/", StringComparison.Ordinal),
        StarterTrustBadge.DockerSponsored => item.Registry == dockerHub && !item.Repository.StartsWith("library/", StringComparison.Ordinal),
        StarterTrustBadge.Publisher => true,
        _ => false
    };

    private static bool HasValidArchitectures(ImmutableArray<string> architectures) =>
        !architectures.IsEmpty &&
        architectures.All(value => value is linuxAmd64 or linuxArm64) &&
        architectures.Distinct(StringComparer.Ordinal).Count() == architectures.Length;

    private static CatalogRefusal? ValidatePreset(StarterImageItem item)
    {
        var preset = item.RunPreset;
        if (!containerNamePattern.IsMatch(preset.DefaultContainerName))
            return Refuse(CatalogRefusalReason.InvalidItem, item.Id);
        if (preset.Args.Any(IsBlank))
            return Refuse(CatalogRefusalReason.BlankArgument, item.Id);

        var containerPorts = new HashSet<int>();
        var hostPorts = new HashSet<int>();
        foreach (var port in preset.Ports)
        {
            if (port.ContainerPort is < 1 or > 65535 || port.SuggestedHostPort is < 1024 or > 65535 ||
                port.Protocol != "tcp" || IsBlank(port.Label) || port.BrowserScheme is not (null or "http" or "https"))
                return Refuse(CatalogRefusalReason.InvalidPort, item.Id);
            if (!containerPorts.Add(port.ContainerPort) || !hostPorts.Add(port.SuggestedHostPort))
                return Refuse(CatalogRefusalReason.DuplicatePort, item.Id);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var variable in preset.Environment)
        {
            if (!environmentNamePattern.IsMatch(variable.Name) || IsBlank(variable.Description) || !names.Add(variable.Name))
                return Refuse(CatalogRefusalReason.InvalidEnvironment, item.Id);
            if (variable.IsSecret && variable.DefaultValue.Length > 0)
                return Refuse(CatalogRefusalReason.SecretHasDefault, item.Id);
            var license = ValidateLicense(variable);
            if (license is { } reason)
                return Refuse(reason, item.Id);
        }

        foreach (var mount in preset.Mounts)
        {
            if (!mount.ContainerPath.StartsWith('/') || IsBlank(mount.Purpose))
                return Refuse(CatalogRefusalReason.InvalidMount, item.Id);
        }
        return null;
    }

    private static CatalogRefusalReason? ValidateLicense(StarterEnvPreset variable)
    {
        if (variable.LicenseUrl is null && variable.AcceptedValue is null)
            return null;
        if (variable.LicenseUrl is null || IsBlank(variable.AcceptedValue))
            return CatalogRefusalReason.LicenseIncomplete;
        if (!Uri.TryCreate(variable.LicenseUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host.Length == 0 || uri.UserInfo.Length > 0)
            return CatalogRefusalReason.LicenseUrlNotHttps;
        // PodWin never accepts a license for the person.
        return variable.DefaultValue.Length > 0 ? CatalogRefusalReason.LicenseAcceptedByDefault : null;
    }

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);

    private static bool HasLength(string value, int maximum) =>
        !IsBlank(value) && value.EnumerateRunes().Count() <= maximum;

    // Every string of the document is checked, so a field that a later schema adds is covered too. Member names are not:
    // a name that is not one of the schema's own made the serializer refuse the catalog before this check.
    private static CatalogRefusal? FindHiddenCharacters(JsonElement root)
    {
        foreach (var member in root.EnumerateObject())
        {
            if (member.Name == "items" && member.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in member.Value.EnumerateArray())
                {
                    if (HasHiddenCharacters(item))
                        return Refuse(CatalogRefusalReason.HiddenCharacters, ItemIdOf(item));
                }
            }
            else if (HasHiddenCharacters(member.Value))
                return Refuse(CatalogRefusalReason.HiddenCharacters);
        }
        return null;
    }

    private static bool HasHiddenCharacters(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => UntrustedText.ContainsHiddenCharacters(element.GetString()!),
        JsonValueKind.Array => element.EnumerateArray().Any(HasHiddenCharacters),
        JsonValueKind.Object => element.EnumerateObject().Any(member => HasHiddenCharacters(member.Value)),
        _ => false
    };

    private static string? ItemIdOf(JsonElement item) =>
        item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;

    private static CatalogRefusal Refuse(CatalogRefusalReason reason, string? itemId = null) =>
        new(reason, itemId is null ? null : DescribeItemId(itemId));

    // The identifier of an item that broke a rule can be any text, so a refusal shows its first runes with visible codes.
    private static string DescribeItemId(string itemId)
    {
        var shown = new StringBuilder();
        var runes = 0;
        foreach (var rune in itemId.EnumerateRunes())
        {
            if (runes++ == maximumRefusedIdRunes)
                break;
            shown.Append(rune);
        }
        return UntrustedText.ShowHiddenCharacters(shown.ToString());
    }

    private static Regex Pattern(string pattern) =>
        new(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
}
