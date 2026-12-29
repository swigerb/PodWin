using System.Collections.Immutable;

namespace PodWin.Core;

/// <summary>Why a pasted text can't fill in the Run form.</summary>
public enum DockerRunCommandProblem
{
    None,
    Empty,
    TooLong,
    UnfinishedQuote,
    /// <summary>A second line without a line break sign before it, a pipe, a redirection or another command.</summary>
    MoreThanOneCommand,
    NotDockerRun,
    /// <summary>PodWin doesn't know the option, so it can't tell whether the next word is its value or the image.</summary>
    UnknownOption,
    /// <summary>The option needs a value, or its value can't be read.</summary>
    OptionValue,
    ImageMissing,
    ImageInvalid
}

/// <summary>What PodWin did with an option that it did not take over as it is.</summary>
public enum DockerRunNoteKind
{
    /// <summary>Left out, and it changes what the container may do or reach, such as <c>--privileged</c> or <c>--read-only</c>.</summary>
    AccessLeftOut,
    LeftOut,
    /// <summary>Taken over, but a part of its value is left out, such as the retry count of <c>--restart on-failure:3</c>.</summary>
    PartLeftOut,
    /// <summary>The value comes from a variable or from the PC, so the person has to enter it.</summary>
    ValueNeeded
}

public sealed record DockerRunNote(DockerRunNoteKind Kind, string Option);

/// <summary>
/// What a pasted <c>docker run</c> command says, as values for the Run form. It is only data: nothing was run, expanded or read
/// from the PC. The values can hold secrets, so the text of this object has none.
/// </summary>
public sealed class DockerRunCommand
{
    /// <summary>The longest text that is read. It is far above any real command, and keeps a wrong paste from being work.</summary>
    public const int MaximumLength = 65536;

    internal DockerRunCommand(DockerRunCommandProblem problem, string option = "")
    {
        Problem = problem;
        Option = option;
    }

    public DockerRunCommandProblem Problem { get; }

    /// <summary>The name of the option that <see cref="Problem"/> is about, never its value.</summary>
    public string Option { get; }

    /// <summary>The image as the command names it.</summary>
    public string Image { get; internal init; } = "";

    /// <summary>The name is empty when the command has none.</summary>
    public RunFormValues Values { get; internal init; } = new();

    /// <summary>Every option that the form can't use as it is, each once, in the order of the command.</summary>
    public ImmutableArray<DockerRunNote> Notes { get; internal init; } = [];

    /// <summary>An argument for the container has a variable, and it goes to the container as it is written.</summary>
    public bool ArgumentHasVariable { get; internal init; }

    /// <summary>The command publishes a port to more than this PC. PodWin publishes to 127.0.0.1 only.</summary>
    public bool PortsWereWider { get; internal init; }

    public override string ToString() => $"{nameof(DockerRunCommand)} {{ Problem = {Problem} }}";

    public static DockerRunCommand Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaximumLength)
            return new(DockerRunCommandProblem.TooLong);
        var problem = DockerRunCommandText.Split(text, out var words);
        return problem == DockerRunCommandProblem.None ? new DockerRunCommandReader(words).Read() : new(problem);
    }
}
