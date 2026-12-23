using System.Collections.Immutable;

namespace PodWin.Presentation;

public sealed record ConsentField(string Label, string Value, bool Monospace = false);

public enum ConsentTone { Informational, Caution }

// Consequence is the one-line tag of the action, shown above the fields and read out with the primary button.
public sealed record ConsentContent(
    string Title, ImmutableArray<ConsentField> Fields, string Explanation, string PrimaryButton, string CloseButton,
    ConsentTone Tone = ConsentTone.Informational, string Consequence = "")
{
    // ImmutableArray compares by reference, so compare the fields element-wise.
    public bool Equals(ConsentContent? other) => other is not null && Title == other.Title &&
        Fields.SequenceEqual(other.Fields) && Explanation == other.Explanation &&
        PrimaryButton == other.PrimaryButton && CloseButton == other.CloseButton && Tone == other.Tone &&
        Consequence == other.Consequence;

    public override int GetHashCode() =>
        HashCode.Combine(Title, Fields.Length, Explanation, PrimaryButton, CloseButton, Tone, Consequence);
}
