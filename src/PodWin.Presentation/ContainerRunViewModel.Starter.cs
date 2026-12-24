using PodWin.Core;
using PodWin.Core.Catalog;

namespace PodWin.Presentation;

// What a starter adds to the Run form: its values, a note about each host port that PodWin moved, the step of "Pull & run" that
// the form belongs to, and the one web page that the Open in browser link follows.
public sealed partial class ContainerRunViewModel
{
    private PortMoveNote? mainPortMove;

    /// <summary>The starter that filled the form, or null for a form that the person filled in alone.</summary>
    public StarterImageItem? Starter { get; private set; }

    /// <summary>True for the form of step 2 of "Pull &amp; run": it says so in its title and in its review.</summary>
    public bool IsStarterLaunch => Starter is not null;

    /// <summary>The container port of the web page of the starter, or null when it has none. A plain Run follows its first port.</summary>
    public int? WebContainerPort { get; private set; }

    /// <summary>The title of the form while it is step 2 of "Pull &amp; run", or null.</summary>
    public string? StepTitle => IsStarterLaunch
        ? StarterLaunchText.WithStep(strings, 2, strings.GetString("StarterLaunchRunFormTitle"))
        : null;

    /// <summary>The name that assistive technology reads for the form while it is step 2 of "Pull &amp; run", or null.</summary>
    public string? StepAutomationName => IsStarterLaunch
        ? StarterLaunchText.WithStep(strings, 2, strings.GetString("StarterLaunchRunFormName"))
        : null;

    /// <summary>What PodWin did to the first host port that the starter suggested, or the empty text.</summary>
    public string HostPortNote => mainPortMove?.TextFor(HostPort) ?? "";

    /// <summary>Every note about a host port that PodWin moved, for one announcement when the form opens.</summary>
    public IReadOnlyList<string> StarterNotes =>
        [.. new[] { HostPortNote }.Concat(MorePorts.Select(row => row.HostPortNote)).Where(note => note.Length > 0)];

    /// <summary>
    /// Fills the form with the preset of a starter: its name, which becomes the next free number when a container has it, its
    /// arguments, its ports, each moved to a free host port, its environment values and its folders. Nothing is validated and
    /// nothing runs. A password and a license stay empty for the person, and each one that is missing is named beside its field at
    /// once. A form that can't take the values is left as it was.
    /// </summary>
    /// <param name="takenNames">The names of the containers that exist, from a list that was read after the pull.</param>
    public RunFormApplyResult ApplyStarter(StarterImageItem starter, IEnumerable<string> takenNames)
    {
        ArgumentNullException.ThrowIfNull(starter);
        ArgumentNullException.ThrowIfNull(takenNames);

        // One read of the ports in use serves the choice of every port. The form reads again when it has the values.
        ReadPorts();
        var fill = StarterRunFillBuilder.Build(starter, inUsePorts, takenNames);
        var result = Apply(fill.Values);
        if (!result.Applied)
            return result;

        Starter = starter;
        WebContainerPort = fill.WebContainerPort;
        mainPortMove = new(strings);
        for (var index = 0; index < fill.Ports.Length; index++)
        {
            var port = fill.Ports[index];
            if (!port.IsMoved)
                continue;
            if (index == 0)
                mainPortMove.Set(port.SuggestedHostPort, port.HostPort, port.SuggestedState);
            else
                MorePorts[index - 1].NoteMove(port.SuggestedHostPort, port.HostPort, port.SuggestedState);
        }

        // A value that the starter leaves for the person, and a license, are named beside their fields before the person has
        // touched anything. The Review hint names the first one as well.
        foreach (var row in EnvironmentValues)
        {
            if (row.Required && row.Value.Length == 0)
                row.ValueEdited = true;
            if (row.HasLicense && !row.LicenseAccepted)
                row.LicenseEdited = true;
        }

        Revalidate();
        OnPropertyChanged(nameof(Starter));
        OnPropertyChanged(nameof(IsStarterLaunch));
        OnPropertyChanged(nameof(WebContainerPort));
        OnPropertyChanged(nameof(StepTitle));
        OnPropertyChanged(nameof(StepAutomationName));
        OnPropertyChanged(nameof(HostPortNote));
        OnPropertyChanged(nameof(StarterNotes));
        return result;
    }

    /// <summary>
    /// The published port that the Open in browser link of a run follows. A plain Run follows its first port. A starter follows
    /// the web port of its preset, if the person kept it, and has no link when the preset has no web page: a database port is
    /// not a page to open.
    /// </summary>
    public OrdinaryRunPort? LinkPort(OrdinaryContainerRunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return !IsStarterLaunch
            ? plan.Port
            : WebContainerPort is { } web
                ? plan.Ports.FirstOrDefault(port => port.ContainerPort == web)
                : null;
    }
}
