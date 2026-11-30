namespace PodWin.Presentation;

public interface IUiStrings
{
    string GetString(string key);
}

public sealed class ResourceStrings(Func<string, string> lookup) : IUiStrings
{
    public string GetString(string key)
    {
        var value = lookup(key);
        return string.IsNullOrEmpty(value)
            ? throw new InvalidOperationException($"Missing UI resource: {key}")
            : value;
    }
}
