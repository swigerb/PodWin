namespace PodWin.Presentation;

/// <summary>The Run form's messages, each shown beside its own field. Empty text means that field has no problem.</summary>
public sealed record RunFormMessages(
    string General = "", string Name = "", string Arguments = "", string HostPort = "", string ContainerPort = "")
{
    /// <summary>The first message in form order.</summary>
    public string First =>
        new[] { General, Name, Arguments, HostPort, ContainerPort }.FirstOrDefault(text => text.Length > 0) ?? "";

    /// <summary>Every message on its own, in form order. A field with several problems lists one per line.</summary>
    public IEnumerable<string> ToLines() => new[] { General, Name, Arguments, HostPort, ContainerPort }
        .SelectMany(text => text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
}
