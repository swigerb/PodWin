namespace PodWin.Presentation;

public interface IUiStrings
{
    string GetString(string key);
}

public sealed class ResourceStrings(Func<string, string> lookup) : IUiStrings
{
    // ERROR_MRM_NAMED_RESOURCE_NOT_FOUND. The loader of the Windows App SDK throws it for a name that no language has.
    private const int namedResourceNotFound = unchecked((int)0x80073B17);

    /// <exception cref="InvalidOperationException">The text is missing, whether the lookup returned nothing or threw.</exception>
    public string GetString(string key)
    {
        string value;
        try
        {
            value = lookup(key);
        }
        catch (Exception exception) when (exception.HResult == namedResourceNotFound)
        {
            value = "";
        }
        return string.IsNullOrEmpty(value)
            ? throw new InvalidOperationException($"Missing UI resource: {key}")
            : value;
    }
}
