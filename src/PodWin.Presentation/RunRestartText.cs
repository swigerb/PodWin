using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>The names of the restart policies as a person reads them. The same words are in the form and in the review.</summary>
public static class RunRestartText
{
    public static string Label(IUiStrings strings, OrdinaryRestartPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return strings.GetString(policy switch
        {
            OrdinaryRestartPolicy.No => "ContainerRunRestartLabelNo",
            OrdinaryRestartPolicy.OnFailure => "ContainerRunRestartLabelOnFailure",
            OrdinaryRestartPolicy.Always => "ContainerRunRestartLabelAlways",
            OrdinaryRestartPolicy.UnlessStopped => "ContainerRunRestartLabelUnlessStopped",
            _ => throw new ArgumentOutOfRangeException(nameof(policy))
        });
    }
}
