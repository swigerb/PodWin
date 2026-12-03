using PodWin.Core;

namespace PodWin.Presentation;

public sealed record ImageDetailsLayerRow(int Index, string Digest, string CopyName)
{
    public string IndexText => Index.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public string ShortDigest => Digest.StartsWith("sha256:", StringComparison.Ordinal) && Digest.Length > 19
        ? Digest[..19]
        : Digest;
    public string CopyAutomationId => $"ImageDetailsLayerCopy_{Index}";
}

public sealed record ImageDetailsUsedByItem(
    ContainerSummary Container,
    string Name,
    string ShortId,
    bool IsAvailable)
{
    public string ViewAutomationId => ContainersViewModel.ImageUsedByAutomationId(Container.Id);
}
