using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

// Fills in the form from a pasted "docker run" command. Nothing runs: the person still reviews and confirms.
public sealed partial class ContainerRunViewModel
{
    /// <summary>A form that a starter filled in has licenses and passwords of its own, so it takes no command.</summary>
    public bool CanUseCommand => !IsStarterLaunch;

    public string CommandHeader => strings.GetString("ContainerRunGroupCommand");

    [ObservableProperty]
    public partial bool IsCommandExpanded { get; set; }

    /// <summary>
    /// The pasted command. It can hold secrets, so it is never logged or saved, and it is emptied as soon as the form has its values.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFillFromCommand))]
    public partial string CommandText { get; set; } = "";

    /// <summary>What came of the command, one sentence on a line. It names options and never their values.</summary>
    [ObservableProperty]
    public partial string CommandMessage { get; private set; } = "";

    public bool CanFillFromCommand => !string.IsNullOrWhiteSpace(CommandText);

    /// <summary>Forgets a command that was never used, because the form closes.</summary>
    public void ForgetCommand() => CommandText = "";

    public RunFormApplyResult FillFromCommand()
    {
        // The same answer twice in a row is said twice, and what a preset did before is over.
        CommandMessage = "";
        PresetMessage = "";
        var command = DockerRunCommand.Parse(CommandText ?? "");
        if (Problem(command) is { } problem)
        {
            CommandMessage = problem;
            return new(false, problem);
        }

        // The form needs a name and Docker makes one up, so a name that is there already stays.
        var values = command.Values.Name.Length > 0 ? command.Values : command.Values with { Name = Name };
        var result = Apply(values);
        if (!result.Applied)
        {
            CommandMessage = strings.GetString("ContainerRunCommandTooMany");
            return new(false, CommandMessage);
        }

        // A value that the person has to enter is named beside its field at once.
        foreach (var row in EnvironmentValues.Where(row => row.Required))
            row.ValueEdited = true;
        foreach (var row in Mounts.Where(row => row.Source.Length == 0))
            row.SourceEdited = true;
        foreach (var row in Mounts.Where(row => row.ContainerPath.Length == 0))
            row.TargetEdited = true;
        hostPortEdited |= PublishPort;
        foreach (var row in MorePorts)
            row.HostPortEdited = true;
        Revalidate();

        CommandText = "";
        CommandMessage = string.Join('\n', Results(command));
        return result;
    }

    private string? Problem(DockerRunCommand command)
    {
        var key = command.Problem switch
        {
            DockerRunCommandProblem.None => null,
            DockerRunCommandProblem.TooLong => "ContainerRunCommandTooLong",
            DockerRunCommandProblem.UnfinishedQuote => "ContainerRunCommandUnfinishedQuote",
            DockerRunCommandProblem.MoreThanOneCommand => "ContainerRunCommandMoreThanOne",
            DockerRunCommandProblem.UnknownOption => "ContainerRunCommandUnknownOption",
            DockerRunCommandProblem.OptionValue => "ContainerRunCommandOptionValue",
            DockerRunCommandProblem.ImageMissing or DockerRunCommandProblem.ImageInvalid => "ContainerRunCommandImage",
            _ => "ContainerRunCommandNotDockerRun"
        };
        if (key is not null)
            return string.Format(CultureInfo.CurrentCulture, strings.GetString(key), command.Option);

        // The form has one argument on a line, so it would change these without a word.
        var arguments = command.Values.Arguments;
        return arguments.SequenceEqual(ParseArguments(string.Join('\n', arguments)))
            ? null
            : strings.GetString("ContainerRunCommandArgument");
    }

    private IEnumerable<string> Results(DockerRunCommand command)
    {
        yield return strings.GetString("ContainerRunCommandFilled");
        if (!IsSameImage(command.Image))
            yield return string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerRunCommandOtherImage"), command.Image, ImageReference);
        foreach (var (kind, key) in new[]
        {
            (DockerRunNoteKind.AccessLeftOut, "ContainerRunCommandAccessLeftOut"),
            (DockerRunNoteKind.LeftOut, "ContainerRunCommandLeftOut"),
            (DockerRunNoteKind.PartLeftOut, "ContainerRunCommandPartLeftOut"),
            (DockerRunNoteKind.ValueNeeded, "ContainerRunCommandValueNeeded")
        })
        {
            var options = command.Notes.Where(note => note.Kind == kind).Select(note => note.Option).ToArray();
            if (options.Length > 0)
                yield return string.Format(CultureInfo.CurrentCulture, strings.GetString(key), string.Join(", ", options));
        }
        if (command.ArgumentHasVariable)
            yield return strings.GetString("ContainerRunCommandArgumentVariable");
        if (command.PortsWereWider)
            yield return strings.GetString("ContainerRunCommandPorts");
    }

    // An image with a digest never matches, because the list has no digest to compare it with.
    private bool IsSameImage(string reference)
    {
        var hasTag = reference.LastIndexOf(':') > reference.LastIndexOf('/');
        return string.Equals(
            ImageReferenceName.Full(hasTag ? reference : reference + ":latest"), ImageReferenceName.Full(ImageReference),
            StringComparison.Ordinal);
    }
}
