using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class ContainerRunConsentText
{
    /// <param name="afterPull">
    /// True for the review of step 2 of "Pull &amp; run": its title says so, and its explanation says that the image is the one that
    /// step 1 pulled.
    /// </param>
    public static ConsentContent Review(
        IUiStrings strings,
        OrdinaryContainerRunPlan plan,
        bool afterPull = false)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(plan);

        var command = plan.Command.Length == 0
            ? strings.GetString("ContainerRunCommandImageDefault")
            : string.Join(Environment.NewLine, plan.Command);
        var port = plan.Ports.Length == 0
            ? strings.GetString("ContainerRunPortNone")
            : string.Join(Environment.NewLine, plan.Ports.Select(published => string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ContainerRunPortExplicit"),
                published.HostPort,
                published.ContainerPort)));

        // A field that the person left empty is not in the review, so the review of a plain run is the one it always was.
        var fields = ImmutableArray.CreateBuilder<ConsentField>();
        fields.Add(new(strings.GetString("ConsentFieldSession"), plan.Target.Name));
        fields.Add(new(strings.GetString("ContainerRunFieldImage"), plan.ImageReference));
        fields.Add(new(strings.GetString("ContainerRunFieldImageId"), ImageIdText.Shorten(plan.ImageId), true));
        fields.Add(new(strings.GetString("ContainerRunFieldName"), plan.Name));
        fields.Add(new(strings.GetString("ContainerRunFieldCommand"), command, true));
        fields.Add(new(strings.GetString("ContainerRunFieldNetwork"), strings.GetString("ContainerRunNetworkBridged")));
        fields.Add(new(strings.GetString(plan.Ports.Length > 1 ? "ContainerRunFieldPorts" : "ContainerRunFieldPort"), port));
        if (plan.WorkingDirectory.Length > 0)
            fields.Add(new(strings.GetString("ContainerRunFieldWorkingDirectory"), plan.WorkingDirectory, true));
        if (plan.Environment.Length > 0)
            fields.Add(new(strings.GetString("ContainerRunFieldEnvironment"),
                string.Join(Environment.NewLine, plan.Environment.SelectMany(variable => EnvironmentLines(strings, variable))), true));
        if (plan.Mounts.Length > 0)
            fields.Add(new(strings.GetString("ContainerRunFieldMounts"),
                string.Join(Environment.NewLine, plan.Mounts.Select(mount => MountLine(strings, mount))), true));
        if (plan.Restart != OrdinaryRestartPolicy.No)
            fields.Add(new(strings.GetString("ContainerRunFieldRestart"), RunRestartText.Label(strings, plan.Restart)));

        var title = string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString("ContainerRunConsentTitle"),
            plan.Name);
        return new(
            afterPull ? StarterLaunchText.WithStep(strings, 2, title) : title,
            fields.ToImmutable(),
            Explanation(strings, plan, afterPull),
            strings.GetString("ContainerRunConsentPrimary"),
            strings.GetString("ShellDialogCancel"),
            ConsentTone.Caution);
    }

    public static ConsentContent Build(
        IUiStrings strings,
        OrdinaryContainerRunPlan plan) =>
        Review(strings, plan);

    // A hidden value is only a name and the word "hidden". A value that the person left visible is shown as it is.
    private static IEnumerable<string> EnvironmentLines(IUiStrings strings, OrdinaryRunEnvironmentValue variable)
    {
        yield return variable.Hidden
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunReviewEnvironmentHidden"), variable.Name)
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunReviewEnvironmentVisible"), variable.Name,
                variable.Value.Reveal());
        if (variable.AcceptedLicense is { Length: > 0 } license)
            yield return string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunReviewEnvironmentLicense"), variable.Name, license);
    }

    private static string MountLine(IUiStrings strings, OrdinaryRunMount mount) => string.Format(
        CultureInfo.CurrentCulture,
        strings.GetString(mount.Kind == OrdinaryRunMountKind.WindowsFolder
            ? "ContainerRunReviewMountFolder"
            : "ContainerRunReviewMountVolume"),
        mount.Source,
        mount.ContainerPath,
        strings.GetString(mount.ReadOnly ? "ContainerRunAccessReadOnly" : "ContainerRunAccessReadWrite"));

    // The warnings are in the explanation: what a shared folder lets the container do, and what the command line route shows.
    private static string Explanation(IUiStrings strings, OrdinaryContainerRunPlan plan, bool afterPull)
    {
        List<string> paragraphs = [strings.GetString("ContainerRunConsentExplanation")];
        if (afterPull)
            paragraphs.Add(strings.GetString("StarterLaunchReviewImage"));
        var folders = plan.Mounts.Where(mount => mount.Kind == OrdinaryRunMountKind.WindowsFolder).ToArray();
        if (folders.Any(mount => mount.ReadOnly))
            paragraphs.Add(strings.GetString("ContainerRunReviewWarnFolderRead"));
        if (folders.Any(mount => !mount.ReadOnly))
            paragraphs.Add(strings.GetString("ContainerRunReviewWarnFolderWrite"));
        if (plan.Restart != OrdinaryRestartPolicy.No)
            paragraphs.Add(strings.GetString("ContainerRunReviewRestartNote"));
        if (plan.Route == OrdinaryRunRoute.Cli)
            paragraphs.Add(strings.GetString("ContainerRunReviewCliRoute"));
        return string.Join(Environment.NewLine + Environment.NewLine, paragraphs);
    }
}
