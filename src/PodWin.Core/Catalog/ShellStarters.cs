namespace PodWin.Core.Catalog;

/// <summary>Which images are known to start a shell, so that a Run without arguments stops at once.</summary>
public static class ShellStarters
{
    /// <summary>
    /// Whether the catalog marks exactly this image as one that starts a shell. The registry, the repository and the tag have to
    /// match, with Docker Hub written however Docker writes it. An image that the catalog doesn't name is unknown, and that is
    /// never a guess.
    /// </summary>
    public static bool Contains(SafeStartersCatalog catalog, string? reference)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return SandboxTrialStarters.Canonical(reference) is { } key && catalog.Items.Any(item =>
            item.LaunchKind == StarterLaunchKind.Shell &&
            string.Equals(SandboxTrialStarters.Canonical(item.PullReference), key, StringComparison.Ordinal));
    }
}
