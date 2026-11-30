using PodWin.Core;

namespace PodWin.Presentation;

public sealed record PrerequisiteChecklistItem(PrerequisiteFailure Failure, string Title, string Status,
    string Detail, Uri? HelpUri, string? HelpLabel, bool IsReportedMissing, int Occurrence = 1)
{
    public string Glyph => IsReportedMissing ? "\uE783" : "\uE9CE";
    public bool HasHelpLink => HelpUri is not null;

    public string HelpAutomationId => Occurrence > 1
        ? $"PrerequisiteHelp{Failure}{Occurrence}"
        : $"PrerequisiteHelp{Failure}";
}
