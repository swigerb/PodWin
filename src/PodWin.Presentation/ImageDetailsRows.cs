using PodWin.Core;

namespace PodWin.Presentation;

public sealed record ImageDetailsLayerRow(int Index, string Digest)
{
    public string IndexText => Index.ToString(System.Globalization.CultureInfo.CurrentCulture);
}

public sealed record ImageDetailsUsedByItem(
    ContainerSummary Container,
    string Name,
    string ShortId,
    bool IsAvailable)
{
    public string ViewAutomationId => ContainersViewModel.ImageUsedByAutomationId(Container.Id);
}
