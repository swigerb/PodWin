using PodWin.Core;
using PodWin.Presentation;
using static PodWin.Core.Tests.RunFormFixtures;

namespace PodWin.Core.Tests;

// Filling in the Run form from a pasted "docker run" command (#407).
public sealed class ContainerRunCommandFillTests
{
    private const string marker = "S3cr3t-Marker-9f2c";
    private static readonly IUiStrings strings = LocalizationTests.English;

    private static ContainerRunViewModel Create() => RunFormFixtures.Create(new()
    {
        Ports = new FakePorts([]),
        Folders = new FakeFolders(_ => RunFolderProblem.None),
        CurrentVolumeNames = () => ["cache"]
    }, "3.1.1");

    private static ContainerRunViewModel Fill(string text, out RunFormApplyResult result)
    {
        var model = Create();
        model.CommandText = text;
        result = model.FillFromCommand();
        return model;
    }

    private static string[] Lines(ContainerRunViewModel model) => model.CommandMessage.Split('\n');

    [Fact]
    public void ACommandFillsInTheFormAndIsThenForgotten()
    {
        var model = Create();
        var command = $"docker run --name web -p 127.0.0.1:8080:80 -v cache:/c -e DB_PASSWORD={marker} {model.ImageReference} serve";
        model.CommandText = command;

        Assert.True(model.CanFillFromCommand);
        Assert.True(model.FillFromCommand().Applied);

        Assert.Equal("", model.CommandText);
        Assert.False(model.CanFillFromCommand);
        Assert.Equal([strings.GetString("ContainerRunCommandFilled")], Lines(model));
        Assert.Equal("web", model.Name);
        Assert.Equal("serve", model.ArgumentsText);
        Assert.Equal((8080, 80), (model.HostPort!.Value, model.ContainerPort!.Value));
        Assert.True(Assert.Single(model.EnvironmentValues).IsHidden);
        Assert.True(model.IsRunEnabled);
        Assert.False(model.IsReviewConfirmed);
    }

    [Theory]
    [InlineData("-v cache:/data/")]
    [InlineData("--mount type=volume,source=cache,target=/data/")]
    public void APastedMountTargetIsNormalizedBeforeTheFormAndReview(string option)
    {
        var model = Fill($"docker run --name web {option} {Create().ImageReference}", out var result);

        Assert.True(result.Applied);
        Assert.Equal("/data", Assert.Single(model.Mounts).ContainerPath);
        Assert.Equal("/data", Assert.Single(model.Plan!.Mounts).ContainerPath);
        Assert.Equal("Volume “cache” → /data (read-write)",
            model.ReviewContent!.Fields.Single(field => field.Label == "Folders and volumes").Value);
    }

    [Fact]
    public async Task NothingRunsBeforeThePersonConfirmsTheReview()
    {
        var model = Fill($"docker run --name web {Create().ImageReference}", out _);
        var calls = new List<string>();
        var ports = new ContainerRunFlowPorts(
            () => true,
            (_, _) => { calls.Add("review"); return Task.FromResult(false); },
            (_, _) => throw new InvalidOperationException("read"),
            (_, _, _, _) => throw new InvalidOperationException("run"),
            _ => throw new InvalidOperationException("result"),
            _ => throw new InvalidOperationException("refresh"),
            (_, _) => throw new InvalidOperationException("inspect"));

        Assert.Empty(calls);
        var flow = await new ContainerRunFlow().RunAsync(model, ports, default);

        Assert.Equal(ContainerRunFlowStatus.ConsentCanceled, flow.Status);
        Assert.Equal(["review"], calls);
    }

    // The reader has no way to start anything: no type of it names a process, a file, a variable of the PC or a log.
    [Fact]
    public void TheReaderHasNoWayToThePcOrTheLog()
    {
        foreach (var file in new[]
        {
            "src/PodWin.Core/DockerRunCommand.cs", "src/PodWin.Core/DockerRunCommandText.cs",
            "src/PodWin.Core/DockerRunCommandReader.cs", "src/PodWin.Presentation/ContainerRunViewModel.Command.cs"
        })
        {
            var source = File.ReadAllText(Path.Combine([SourceTree.Root(), .. file.Split('/')]));
            foreach (var word in new[] { "Process", "File.", "Directory.", "GetEnvironmentVariable", "ExpandEnvironment", "ILogger", "PodWinLog", "Serilog", "Trace.", "Debug." })
                Assert.DoesNotContain(word, source, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("docker run -e DB_PASSWORD={0} --privileged -p 1:1/udp other:1 --password {0}", true)]
    [InlineData("docker run --surprise={0} -e A={0} other:1", true)]
    [InlineData("docker run -e 'DB_PASSWORD={0} other:1", false)]
    [InlineData("docker run -e DB_PASSWORD={0} --surprise {0} other:1", false)]
    [InlineData("docker run -e DB_PASSWORD={0} --rm={0} other:1", false)]
    [InlineData("docker run -e DB_PASSWORD={0} other:1; echo {0}", false)]
    [InlineData("docker run -e DB_PASSWORD={0} ={0}", false)]
    [InlineData("docker run -e DB_PASSWORD={0} other:1 ''", false)]
    [InlineData("docker login -p {0}", false)]
    public void NoMessageHoldsAValueOfTheCommand(string text, bool applied)
    {
        text = text.Replace("{0}", marker, StringComparison.Ordinal);
        var model = Fill(text, out var result);

        Assert.Equal(applied, result.Applied);
        Assert.NotEqual("", model.CommandMessage);
        Assert.DoesNotContain(marker, model.CommandMessage + result + model.ReviewHint, StringComparison.Ordinal);
        Assert.DoesNotContain(model.CurrentMessages, line => line.Contains(marker, StringComparison.Ordinal));
        Assert.DoesNotContain(marker, DockerRunCommand.Parse(text).ToString(), StringComparison.Ordinal);
        // A text that was refused stays, so that the person can correct it.
        Assert.Equal(applied ? "" : text, model.CommandText);
    }

    [Fact]
    public void ARefusedTextLeavesTheFormAsItWas()
    {
        var model = Create();
        model.Name = "mine";
        model.ArgumentsText = "keep";
        model.CommandText = "docker run --name other nginx 'two\nlines'";

        Assert.False(model.FillFromCommand().Applied);

        Assert.Equal(strings.GetString("ContainerRunCommandArgument"), model.CommandMessage);
        Assert.Equal(("mine", "keep"), (model.Name, model.ArgumentsText));

        model.CommandText = "docker run " + string.Concat(Enumerable.Range(1, 11).Select(port => $"-p {port}:{port} ")) + "nginx";
        Assert.False(model.FillFromCommand().Applied);
        Assert.Equal(strings.GetString("ContainerRunCommandTooMany"), model.CommandMessage);
        Assert.Equal(("mine", "keep"), (model.Name, model.ArgumentsText));
    }

    [Fact]
    public void EveryOptionThatIsLeftOutIsNamedWithAccessFirst()
    {
        var model = Fill("docker run -it --privileged -p 80 -p 5:5/udp --cap-drop ALL other:1 echo $HOME", out _);

        Assert.Equal(
            [
                strings.GetString("ContainerRunCommandFilled"),
                string.Format(null, strings.GetString("ContainerRunCommandOtherImage"), "other:1", model.ImageReference),
                string.Format(null, strings.GetString("ContainerRunCommandAccessLeftOut"), "--privileged, --cap-drop"),
                string.Format(null, strings.GetString("ContainerRunCommandLeftOut"), "-i, -t"),
                string.Format(null, strings.GetString("ContainerRunCommandPartLeftOut"), "-p"),
                string.Format(null, strings.GetString("ContainerRunCommandValueNeeded"), "-p"),
                strings.GetString("ContainerRunCommandArgumentVariable"),
                strings.GetString("ContainerRunCommandPorts")
            ],
            Lines(model));
    }

    [Fact]
    public void AValueThatThePersonHasToEnterKeepsReviewOffAndIsNamedBesideItsField()
    {
        var model = Fill($"docker run --name web -p 80 -e TOKEN -v $PWD:/x {Create().ImageReference}", out _);

        Assert.False(model.IsRunEnabled);
        Assert.NotEqual("", model.Messages.HostPort);
        Assert.NotEqual("", Assert.Single(model.EnvironmentValues).ValueMessage);
        Assert.NotEqual("", Assert.Single(model.Mounts).SourceMessage);

        model.HostPort = 8080;
        model.EnvironmentValues[0].Value = "x";
        model.Mounts[0].Source = @"C:\Data";
        Assert.True(model.IsRunEnabled);
    }

    [Fact]
    public void TheSameRefusalIsSaidAgainAndAnUnusedTextIsForgotten()
    {
        var model = Create();
        List<string> said = [];
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ContainerRunViewModel.CommandMessage) && model.CommandMessage.Length > 0)
                said.Add(model.CommandMessage);
        };
        model.CommandText = "docker login -p " + marker;

        model.FillFromCommand();
        model.FillFromCommand();
        Assert.Equal(2, said.Count);

        model.ForgetCommand();
        Assert.Equal("", model.CommandText);
        Assert.Contains("ViewModel.ForgetCommand();",
            SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "ContainerRunDialog.xaml.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void ANameThatIsThereStaysWhenTheCommandHasNone()
    {
        var model = Create();
        model.Name = "mine";
        model.CommandText = "docker run nginx";

        model.FillFromCommand();

        Assert.Equal("mine", model.Name);
    }
}
