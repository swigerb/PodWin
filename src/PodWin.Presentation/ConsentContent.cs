using System.Collections.Immutable;

namespace PodWin.Presentation;

public sealed record ConsentField(string Label, string Value, bool Monospace = false);

public enum ConsentTone { Informational, Caution }

/// <summary>How a destination in a consent list is marked. The mark always comes with words, never with color alone.</summary>
public enum ConsentHostMark { None, Allowed, NotAllowed, New }

public sealed record ConsentHost(string Host, ConsentHostMark Mark, string MarkText, string AccessibleName = "");

/// <summary>
/// The destinations of a request, shown before every other detail. EmptyText is what a person reads when there are
/// none ("No network"). Note is one sentence under the list, for example that the sandbox starts without the hosts that
/// are not allowed.
/// </summary>
public sealed record ConsentHostList(string Heading, ImmutableArray<ConsentHost> Hosts, string EmptyText, string Note)
{
    // ImmutableArray compares by reference, so compare the hosts element-wise.
    public bool Equals(ConsentHostList? other) => other is not null && Heading == other.Heading &&
        Hosts.IsDefaultOrEmpty == other.Hosts.IsDefaultOrEmpty &&
        (Hosts.IsDefaultOrEmpty || Hosts.SequenceEqual(other.Hosts)) &&
        EmptyText == other.EmptyText && Note == other.Note;

    public override int GetHashCode() =>
        HashCode.Combine(Heading, Hosts.IsDefault ? 0 : Hosts.Length, EmptyText, Note);
}

// Consequence is the one-line tag of the action, shown above the fields and read out with the primary button.
// ReadToEndHint, when it is not empty, keeps the primary button off until the person has seen the end of the text, or the
// text fits without scrolling. Cancel always works. The hint says why the button is off, above the list where it is read
// first. ReadToEndDone replaces it, and is announced, when the end has been seen.
public sealed record ConsentContent(
    string Title, ImmutableArray<ConsentField> Fields, string Explanation, string PrimaryButton, string CloseButton,
    ConsentTone Tone = ConsentTone.Informational, string Consequence = "", ConsentHostList? HostList = null,
    string ReadToEndHint = "", string ReadToEndDone = "")
{
    public bool RequiresReadingToEnd => ReadToEndHint.Length > 0;

    // ImmutableArray compares by reference, so compare the fields element-wise.
    public bool Equals(ConsentContent? other) => other is not null && Title == other.Title &&
        Fields.SequenceEqual(other.Fields) && Explanation == other.Explanation &&
        PrimaryButton == other.PrimaryButton && CloseButton == other.CloseButton && Tone == other.Tone &&
        Consequence == other.Consequence && Equals(HostList, other.HostList) && ReadToEndHint == other.ReadToEndHint &&
        ReadToEndDone == other.ReadToEndDone;

    public override int GetHashCode() =>
        HashCode.Combine(Title, Fields.Length, Explanation, PrimaryButton, CloseButton, Tone, Consequence,
            HashCode.Combine(HostList, ReadToEndHint, ReadToEndDone));
}
