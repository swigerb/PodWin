namespace PodWin.Presentation;

/// <summary>
/// The message of one field of a row in a group of the form, such as the name of the second environment value.
/// <see cref="Text"/> sits beside the field. <see cref="Line"/> adds which row it belongs to, for the Review hint and for
/// whoever can't see the form.
/// </summary>
public sealed record RunRowMessage(string Group, int Index, string Part, string Text, string Line);

/// <summary>The Run form's messages, each shown beside its own field. Empty text means that field has no problem.</summary>
public sealed record RunFormMessages(
    string General = "", string Name = "", string Arguments = "", string HostPort = "", string ContainerPort = "",
    string WorkingDirectory = "", string Restart = "")
{
    /// <summary>The messages of the rows in the groups, in form order.</summary>
    public System.Collections.Immutable.ImmutableArray<RunRowMessage> Rows { get; init; } = [];

    private string[] InFormOrder =>
        [General, Name, Arguments, HostPort, ContainerPort, .. Rows.Select(row => row.Line), WorkingDirectory, Restart];

    /// <summary>The first message in form order.</summary>
    public string First => InFormOrder.FirstOrDefault(text => text.Length > 0) ?? "";

    /// <summary>Every message on its own, in form order. A field with several problems lists one per line.</summary>
    public IEnumerable<string> ToLines() =>
        InFormOrder.SelectMany(text => text.Split('\n', StringSplitOptions.RemoveEmptyEntries));

    public string RowText(string group, int index, string part) =>
        Rows.FirstOrDefault(row => row.Group == group && row.Index == index && row.Part == part)?.Text ?? "";

    // ImmutableArray compares by reference, so compare the rows element-wise.
    public bool Equals(RunFormMessages? other) =>
        other is not null && General == other.General && Name == other.Name && Arguments == other.Arguments &&
        HostPort == other.HostPort && ContainerPort == other.ContainerPort &&
        WorkingDirectory == other.WorkingDirectory && Restart == other.Restart && Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() =>
        HashCode.Combine(General, Name, Arguments, HostPort, ContainerPort, WorkingDirectory, Restart);
}
