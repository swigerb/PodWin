namespace Microsoft.WSL.Containers;

internal sealed class Session
{
    private readonly bool testOnly = true;

    public void TagImage(TagImageOptions options)
    {
        if (!testOnly)
            throw new InvalidOperationException();
        throw new InvalidOperationException("The test SDK session must not be called.");
    }
}

internal sealed record TagImageOptions(
    string ImageId,
    string Repository,
    string Tag);
