using PodWin.Core.Catalog;

namespace PodWin.Presentation;

/// <summary>
/// The sentences of the shipped starters in the language of the app: what a starter is, and what each environment value is
/// for. The catalog stays in English and PodWin finds the translation by the identifier of the starter. Names of products,
/// image references, versions and the names of environment values are never translated.
/// </summary>
public static class StarterCatalogText
{
    public static string SummaryKey(string starterId) => $"StarterSummary_{KeyPart(starterId)}";

    public static string VariableKey(string starterId, string variable) => $"StarterVariable_{KeyPart(starterId)}_{variable}";

    /// <summary>A refused catalog has no texts and stays as it is.</summary>
    public static CatalogLoadResult Localize(CatalogLoadResult result, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(strings);
        return result.WithItems(item => Localize(item, strings));
    }

    private static StarterImageItem Localize(StarterImageItem item, IUiStrings strings) => item with
    {
        Summary = TextOr(strings, SummaryKey(item.Id), item.Summary),
        RunPreset = item.RunPreset with
        {
            Environment = [.. item.RunPreset.Environment.Select(value => value with
            {
                Description = TextOr(strings, VariableKey(item.Id, value.Name), value.Description)
            })]
        }
    };

    private static string TextOr(IUiStrings strings, string key, string english)
    {
        try
        {
            return strings.GetString(key);
        }
        catch (InvalidOperationException)
        {
            // A starter that a later catalog adds can come before its translation. Its own English text is still honest.
            return english;
        }
    }

    // The keys use the underscore, as those of the categories do. An identifier never has one, so two never meet.
    private static string KeyPart(string starterId) => starterId.Replace('-', '_');
}
