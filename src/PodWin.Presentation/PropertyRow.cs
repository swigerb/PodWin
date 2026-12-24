namespace PodWin.Presentation;

/// <summary>Which theme color an icon beside a value uses. The icon and the word carry the meaning, never the color alone.</summary>
public enum PropertyRowTone { None, Success, Caution, Critical }

public sealed record PropertyRow(
    string Key,
    string Label,
    string Value,
    bool IsMonospace = false,
    string? CopyName = null)
{
    public const int LongValueThreshold = 120;

    public string? ValueTooltip { get; init; }

    /// <summary>A Segoe Fluent Icons glyph shown before the value, or null for none.</summary>
    public string? Glyph { get; init; }

    public PropertyRowTone GlyphTone { get; init; }
}
