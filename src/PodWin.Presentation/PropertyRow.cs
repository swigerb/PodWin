namespace PodWin.Presentation;

public sealed record PropertyRow(
    string Key,
    string Label,
    string Value,
    bool IsMonospace = false,
    string? CopyName = null)
{
    public const int LongValueThreshold = 120;

    public string? ValueTooltip { get; init; }
}
