using PodWin.Core;

namespace PodWin.Core.Tests;

// What a pasted "docker run" command means (#407). The command is only text here: nothing runs, and nothing is read from the PC.
public sealed class DockerRunCommandTests
{
    private static DockerRunCommand Read(string text)
    {
        var command = DockerRunCommand.Parse(text);
        Assert.Equal(DockerRunCommandProblem.None, command.Problem);
        return command;
    }

    private static string[] Options(DockerRunCommand command, DockerRunNoteKind kind) =>
        [.. command.Notes.Where(note => note.Kind == kind).Select(note => note.Option)];

    [Fact]
    public void EveryFieldOfTheFormIsRead()
    {
        var command = Read(
            "docker run -d --name web --restart=unless-stopped -p 127.0.0.1:8080:80 -p 9090:90/tcp -e MODE=dev " +
            @"--env ""DB_PASSWORD=a b"" -v C:\site:/usr/share/nginx/html:ro -v cache:/cache --workdir /srv nginx:1.29 sh -c 'echo hi'");

        var values = command.Values;
        Assert.Equal("nginx:1.29", command.Image);
        Assert.Equal("web", values.Name);
        Assert.Equal(OrdinaryRestartPolicy.UnlessStopped, values.Restart);
        Assert.Equal([new("8080", "80"), new("9090", "90")], values.Ports.ToArray());
        Assert.Equal([("MODE", "dev", false), ("DB_PASSWORD", "a b", true)],
            values.Environment.Select(value => (value.Name, value.Value!.Reveal(), value.Hidden)));
        Assert.Equal(
            [
                new(OrdinaryRunMountKind.WindowsFolder, @"C:\site", "/usr/share/nginx/html", true),
                new(OrdinaryRunMountKind.Volume, "cache", "/cache", false)
            ],
            values.Mounts.ToArray());
        Assert.Equal("/srv", values.WorkingDirectory);
        Assert.Equal(["sh", "-c", "echo hi"], values.Arguments.ToArray());
        Assert.Empty(command.Notes);
        Assert.False(command.ArgumentHasVariable);
    }

    [Theory]
    [InlineData("docker run \\\n  --name web \\\n  -v C:/a:/b \\\n  nginx sh")]
    [InlineData("docker run \\\r\n  --name web \\\r\n  -v C:/a:/b \\\r\n  nginx sh\r\n")]
    [InlineData("docker run \\\r  --name web \\\r  -v C:/a:/b \\\r  nginx sh")]
    [InlineData("docker run `\n  --name web `\n  -v C:/a:/b `\n  nginx sh")]
    [InlineData("docker run ^\n  --name web ^\n  -v C:/a:/b ^\n  nginx sh")]
    [InlineData("docker run \\  \n--name web \\\t\n-v C:/a:/b \\\nnginx sh")]
    [InlineData("\n$ sudo docker container run --name web -v C:/a:/b nginx sh # a comment\n\n")]
    [InlineData("docker.exe run --name 'web' -v \"C:/a\":/b nginx \"s\"h")]
    public void TheLineBreaksAndQuotesOfEachShellGiveTheSameWords(string text)
    {
        var command = Read(text);

        Assert.Equal("nginx", command.Image);
        Assert.Equal("web", command.Values.Name);
        Assert.Equal("C:/a", Assert.Single(command.Values.Mounts).Source);
        Assert.Equal(["sh"], command.Values.Arguments.ToArray());
    }

    [Theory]
    [InlineData(@"docker run nginx C:\data\new", @"C:\data\new")]
    [InlineData(@"docker run nginx a\ b", "a b")]
    [InlineData(@"docker run nginx ""say \""hi\""""", "say \"hi\"")]
    [InlineData(@"docker run nginx 'C:\data'", @"C:\data")]
    [InlineData("docker run nginx 'it'\\''s'", "it's")]
    [InlineData("docker run `\n nginx 'it''s'", "it's")]
    [InlineData("docker run `\n nginx \"a`\"b\"", "a\"b")]
    [InlineData("docker run `\n nginx C:\\data\\", @"C:\data\")]
    [InlineData("docker run ^\n nginx \"C:\\my data\"", @"C:\my data")]
    [InlineData("docker run ^\n nginx a^&b", "a&b")]
    [InlineData("docker run \\\n nginx \\\\\\\\server", @"\\server")]
    [InlineData("docker run nginx a#b", "a#b")]
    [InlineData("docker run nginx 'a;b|c>d'", "a;b|c>d")]
    public void QuotesAndEscapesAreTakenAwayTheWayTheShellDoes(string text, string argument) =>
        Assert.Equal([argument], Read(text).Values.Arguments.ToArray());

    [Theory]
    [InlineData("", DockerRunCommandProblem.Empty)]
    [InlineData(" \n\t# only a comment\n", DockerRunCommandProblem.Empty)]
    [InlineData("nginx", DockerRunCommandProblem.NotDockerRun)]
    [InlineData("docker pull nginx", DockerRunCommandProblem.NotDockerRun)]
    [InlineData("docker compose run web", DockerRunCommandProblem.NotDockerRun)]
    [InlineData("docker", DockerRunCommandProblem.NotDockerRun)]
    [InlineData("docker run -e 'A=b nginx", DockerRunCommandProblem.UnfinishedQuote)]
    [InlineData("docker run -e \"A=b nginx", DockerRunCommandProblem.UnfinishedQuote)]
    [InlineData("docker run -v $(pwd:/x nginx", DockerRunCommandProblem.UnfinishedQuote)]
    [InlineData("docker run -v `pwd:/x nginx", DockerRunCommandProblem.UnfinishedQuote)]
    [InlineData("docker pull nginx\ndocker run nginx", DockerRunCommandProblem.MoreThanOneCommand)]
    [InlineData("docker run -d\n nginx", DockerRunCommandProblem.MoreThanOneCommand)]
    [InlineData("docker run nginx && docker ps", DockerRunCommandProblem.MoreThanOneCommand)]
    [InlineData("docker run nginx; rm x", DockerRunCommandProblem.MoreThanOneCommand)]
    [InlineData("docker run nginx | cat", DockerRunCommandProblem.MoreThanOneCommand)]
    [InlineData("docker run nginx > log", DockerRunCommandProblem.MoreThanOneCommand)]
    [InlineData("docker run", DockerRunCommandProblem.ImageMissing)]
    [InlineData("docker run -d --", DockerRunCommandProblem.ImageMissing)]
    [InlineData("docker run –name web nginx", DockerRunCommandProblem.ImageInvalid)]
    [InlineData("docker run $IMAGE", DockerRunCommandProblem.ImageInvalid)]
    [InlineData("docker run --name", DockerRunCommandProblem.OptionValue)]
    [InlineData("docker run --rm=maybe nginx", DockerRunCommandProblem.OptionValue)]
    [InlineData("docker run --surprise nginx", DockerRunCommandProblem.UnknownOption)]
    [InlineData("docker run -dZ nginx", DockerRunCommandProblem.UnknownOption)]
    public void ATextThatIsNotOneCompleteCommandIsRefusedAsAWhole(string text, DockerRunCommandProblem problem)
    {
        var command = DockerRunCommand.Parse(text);

        Assert.Equal(problem, command.Problem);
        Assert.Empty(command.Values.Environment);
        Assert.Equal("", command.Image);
    }

    [Fact]
    public void AVeryLongTextIsRefusedAndALongOneIsRead()
    {
        Assert.Equal(DockerRunCommandProblem.TooLong,
            DockerRunCommand.Parse("docker run nginx " + new string('a', DockerRunCommand.MaximumLength)).Problem);
        Assert.Equal(20000, Read("docker run nginx " + string.Join(' ', Enumerable.Repeat("a", 20000))).Values.Arguments.Length);
        // The worst texts for a reader that would look ahead again and again.
        foreach (var part in new[] { "\\ ", "`", "%a", "$(", "'", "^\n" })
            DockerRunCommand.Parse("docker run nginx " + string.Concat(Enumerable.Repeat(part, 30000 / part.Length)));
    }

    [Fact]
    public void EveryOptionThatTheFormLacksIsNamedAndTheOnesThatChangeAccessAreApart()
    {
        var command = Read(
            "docker run -it --rm --privileged --cap-add=NET_ADMIN --cap-add SYS_TIME --security-opt no-new-privileges --read-only " +
            "-u 1000:1000 --network host --entrypoint sh -m 1g --env-file .env --umask 0022 --gpus all nginx");

        Assert.Equal(["--privileged", "--cap-add", "--security-opt", "--read-only", "-u", "--network", "--umask", "--gpus"],
            Options(command, DockerRunNoteKind.AccessLeftOut));
        Assert.Equal(["-i", "-t", "--rm", "--entrypoint", "-m", "--env-file"], Options(command, DockerRunNoteKind.LeftOut));
        Assert.Equal("nginx", command.Image);
        Assert.Empty(command.Values.Arguments);
    }

    [Fact]
    public void AnUnknownOptionWithItsValueIsNamedWithoutTheValue()
    {
        var command = Read("docker run --surprise=marker-9f2c nginx");

        Assert.Equal(["--surprise"], Options(command, DockerRunNoteKind.AccessLeftOut));
        Assert.Equal("--surprise", DockerRunCommand.Parse("docker run --surprise marker-9f2c nginx").Option);
    }

    [Theory]
    [InlineData("docker run --privileged=false -d=true --sig-proxy=true nginx")]
    [InlineData("docker run --detach=false --rm=0 nginx")]
    public void AnOptionThatIsSetToWhatItIsAnywayNeedsNoNote(string text) => Assert.Empty(Read(text).Notes);

    [Fact]
    public void ShortOptionsCanBeJoinedWithEachOtherAndWithTheirValue()
    {
        var command = Read("docker run -dp8080:80 -itp=9090:90 -eA=b -w/srv nginx -d");

        Assert.Equal([new("8080", "80"), new("9090", "90")], command.Values.Ports.ToArray());
        Assert.Equal("A", Assert.Single(command.Values.Environment).Name);
        Assert.Equal("/srv", command.Values.WorkingDirectory);
        Assert.Equal(["-d"], command.Values.Arguments.ToArray());
    }

    [Fact]
    public void ARepeatedOptionCountsTheWayDockerCountsIt()
    {
        var command = Read("docker run --name a --name b -e A=1 -e B=2 -e A=3 --restart always --restart no nginx");

        Assert.Equal("b", command.Values.Name);
        Assert.Equal([("A", "3"), ("B", "2")], command.Values.Environment.Select(value => (value.Name, value.Value!.Reveal())));
        Assert.Equal(OrdinaryRestartPolicy.No, command.Values.Restart);
    }

    [Theory]
    [InlineData("80", "", "80", false)]
    [InlineData("8080:80", "8080", "80", true)]
    [InlineData("0.0.0.0:8080:80", "8080", "80", true)]
    [InlineData("127.0.0.1::80", "", "80", false)]
    [InlineData("127.0.0.1:8080:80", "8080", "80", false)]
    [InlineData("[::]:8080:80", "8080", "80", true)]
    public void APortIsReadWithoutItsAddress(string value, string host, string container, bool wider)
    {
        var command = Read($"docker run -p {value} nginx");

        Assert.Equal(new RunFormPort(host, container), Assert.Single(command.Values.Ports));
        Assert.Equal(wider || value == "80", command.PortsWereWider);
        Assert.Equal(host.Length == 0 ? ["-p"] : [], Options(command, DockerRunNoteKind.ValueNeeded));
    }

    [Theory]
    [InlineData("-p 53:53/udp")]
    [InlineData("-p 8000-8010:8000-8010")]
    [InlineData("-p 70000:80")]
    [InlineData("-p name:8080:80")]
    [InlineData("-p $PORT:80")]
    [InlineData("-v /data")]
    [InlineData("--mount type=tmpfs,target=/x")]
    [InlineData("--mount 'type=bind,\"source=C:/a,b\",target=/x'")]
    public void APortOrMountThatTheFormCantShowIsLeftOutAndNamed(string option)
    {
        var command = Read($"docker run {option} nginx");

        Assert.Empty(command.Values.Ports);
        Assert.Empty(command.Values.Mounts);
        Assert.Equal([option[..option.IndexOf(' ')]], Options(command, DockerRunNoteKind.PartLeftOut));
    }

    [Theory]
    [InlineData(@"-v C:\a:/b:ro,z", true, @"C:\a", "/b", true, true)]
    [InlineData("-v ./a:/b", true, "./a", "/b", false, false)]
    [InlineData("-v data:/b:rw", false, "data", "/b", false, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly", true, "C:/a", "/b", true, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=TRUE", true, "C:/a", "/b", true, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,ro=True", true, "C:/a", "/b", true, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,ro=t", true, "C:/a", "/b", true, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=1", true, "C:/a", "/b", true, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=False", true, "C:/a", "/b", false, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=0", true, "C:/a", "/b", false, false)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=", true, "C:/a", "/b", true, true)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=maybe", true, "C:/a", "/b", true, true)]
    [InlineData("--mount type=bind,src=C:/a,dst=/b,readonly=$RO", true, "C:/a", "/b", true, true)]
    [InlineData("--mount source=data,target=/b,volume-nocopy", false, "data", "/b", false, true)]
    public void AFolderAndAVolumeAreToldApart(string option, bool folder, string source, string target, bool readOnly, bool noted)
    {
        var command = Read($"docker run {option} nginx");

        Assert.Equal(
            new RunFormMount(folder ? OrdinaryRunMountKind.WindowsFolder : OrdinaryRunMountKind.Volume, source, target, readOnly),
            Assert.Single(command.Values.Mounts));
        Assert.Equal(noted, command.Notes.Any(note => note.Kind == DockerRunNoteKind.PartLeftOut));
    }

    [Theory]
    [InlineData("$PWD/a")]
    [InlineData("\"$PWD\"")]
    [InlineData("${PWD}")]
    [InlineData("$(pwd)")]
    [InlineData("`pwd`")]
    [InlineData("%cd%")]
    [InlineData("~/a")]
    [InlineData("${DIR:-/x}")]
    public void AVariableIsNeverExpandedAndItsFolderIsLeftForThePerson(string source)
    {
        var command = Read($"docker run -v {source}:/b nginx");

        Assert.Equal(new RunFormMount(OrdinaryRunMountKind.WindowsFolder, "", "/b", false), Assert.Single(command.Values.Mounts));
        Assert.Equal(["-v"], Options(command, DockerRunNoteKind.ValueNeeded));
    }

    [Theory]
    [InlineData("-v data:/app/$NAME", false, "data", "", false)]
    [InlineData("-v data:/app/$NAME:ro", false, "data", "", true)]
    [InlineData("-v ${A:-C:/x}:/b:ro", true, "", "/b", true)]
    [InlineData("-v C:/a:/b/${X:-y}:ro", true, "C:/a", "", true)]
    [InlineData("-v $env:TEMP:/b:ro", true, "", "/b", true)]
    [InlineData("-v $PWD:/b:ro", true, "", "/b", true)]
    [InlineData(@"-v C:\Users\$env:USERNAME\data:/b:ro", true, "", "/b", true)]
    [InlineData(@"-v ""C:\Users\$env:USERNAME\my data:/b:ro""", true, "", "/b", true)]
    [InlineData(@"-v C:\Users\${env:USERNAME}:/b:ro", true, "", "/b", true)]
    [InlineData(@"-v C:\$NAME\x:/b:ro", true, "", "/b", true)]
    [InlineData(@"-v C:/Users\$NAME:/b:ro", true, "", "/b", true)]
    [InlineData(@"-v 'C:\Users'\$NAME:/b:ro", true, "", "/b", true)]
    [InlineData(@"-v .\$env:NAME:/b:ro", true, "", "/b", true)]
    [InlineData("--mount type=volume,src=data,dst=/b/$NAME,ro", false, "data", "", true)]
    [InlineData("-v C:/a:/b/$ENV:ro", true, "C:/a", "", true)]
    [InlineData("-v C:/a:/b/$ENV:rw", true, "C:/a", "", false)]
    [InlineData("-v /data/$ENV:/b:ro", true, "", "/b", true)]
    [InlineData("-v \"$ENV\":/b:ro", true, "", "/b", true)]
    [InlineData("-v $ENV:/b", true, "", "/b", false)]
    [InlineData("-v $env:TEMP:/b", true, "", "/b", false)]
    [InlineData("-v C:/a:/b/$env:NAME:ro", true, "C:/a", "", true)]
    [InlineData("-v C:/a:/b${RO:+:ro}", true, "C:/a", "", true)]
    [InlineData("-v C:/a:/b${RO:+:z,ro}", true, "C:/a", "", true)]
    [InlineData("-v C:/a:/b$(echo :ro)", true, "C:/a", "", true)]
    [InlineData("-v C:/a:/b/$ENV:ro$X", true, "C:/a", "", true)]
    [InlineData("-v $PWD:/root", true, "", "/root", false)]
    public void OnlyThePartWithAVariableIsLeftForThePersonAndReadOnlyStays(
        string option, bool folder, string source, string target, bool readOnly)
    {
        var command = Read($"docker run {option} nginx");

        Assert.Equal(
            new RunFormMount(folder ? OrdinaryRunMountKind.WindowsFolder : OrdinaryRunMountKind.Volume, source, target, readOnly),
            Assert.Single(command.Values.Mounts));
        Assert.Equal([option.Split(' ')[0]], Options(command, DockerRunNoteKind.ValueNeeded));
        Assert.Empty(Options(command, DockerRunNoteKind.PartLeftOut));
    }

    [Fact]
    public void AVariableNamedEnvIsNoPowerShellVariableInALineOfBash()
    {
        var mount = Assert.Single(Read("docker run \\\n -v C:/a:/b/$ENV:ro \\\n nginx").Values.Mounts);

        Assert.Equal(new RunFormMount(OrdinaryRunMountKind.WindowsFolder, "C:/a", "", true), mount);
    }

    [Theory]
    [InlineData("type=bind,src=C:/a,dst=/b,$MODE")]
    [InlineData("type=bind,$MODE,src=C:/a,dst=/b,readonly=false")]
    [InlineData("type=bind,src=C:/a,dst=/b,${RO:+readonly}")]
    [InlineData("type=bind,src=C:/a,dst=/b${RO:+,readonly}")]
    public void AVariablePartOfAMountThatCanSayReadOnlyNeverMakesTheFolderWritable(string value)
    {
        var command = Read($"docker run --mount {value} nginx");

        Assert.True(Assert.Single(command.Values.Mounts).ReadOnly);
        Assert.Equal(["--mount"], Options(command, DockerRunNoteKind.PartLeftOut));
        Assert.Equal(["--mount"], Options(command, DockerRunNoteKind.ValueNeeded));
    }

    [Fact]
    public void AnotherPartOfAMountWithAVariableDoesNotMakeItReadOnly() =>
        Assert.False(Assert.Single(Read(
            "docker run --mount type=bind,src=$PWD,dst=/b,bind-propagation=rslave nginx").Values.Mounts).ReadOnly);

    [Theory]
    [InlineData("C:/a:/b:RO")]
    [InlineData("C:/a:/b/$ENV:z,$MODE")]
    [InlineData(@"'\\?\C:\a:/b:ro'")]
    public void AMountThatIsHardToReadIsNeverMadeWritableByItself(string value)
    {
        var command = Read($"docker run -v {value} nginx");

        Assert.True(Assert.Single(command.Values.Mounts).ReadOnly);
        Assert.Equal(["-v"], Options(command, DockerRunNoteKind.PartLeftOut));
    }

    [Theory]
    [InlineData("-e TOKEN=$'a\\nb'")]
    [InlineData("-e TOKEN=$\"ab\"")]
    public void AQuoteOfBashThatChangesItsTextLeavesTheValueForThePerson(string option)
    {
        var value = Assert.Single(Read($"docker run {option} nginx").Values.Environment);

        Assert.True(value.Required);
        Assert.Null(value.Value);
        Assert.Equal("cost$", Assert.Single(Read("docker run -e PRICE=\"cost$\" nginx").Values.Environment).Value!.Reveal());
    }

    [Theory]
    [InlineData(@"docker run -e HOMEDIR=C:\Users\$env:USERNAME nginx")]
    [InlineData(@"docker run -e ""HOMEDIR=C:\Users\$env:USERNAME"" nginx")]
    [InlineData("docker run `\n -e \"TEXT=a`tb\" nginx")]
    [InlineData("docker run `\n -e TEXT=a`nb nginx")]
    public void AValueThatPowerShellWouldChangeIsLeftForThePerson(string text)
    {
        var command = Read(text);

        Assert.True(Assert.Single(command.Values.Environment).Required);
        Assert.Equal(["-e"], Options(command, DockerRunNoteKind.ValueNeeded));
    }

    [Theory]
    [InlineData(@"docker run -e A=pa\$\$word nginx")]
    [InlineData(@"docker run -e ""A=pa\$\$word"" nginx")]
    public void ADollarSignThatBashEscapesIsOnlyADollarSign(string text)
    {
        Assert.Equal("http://h/$x", Assert.Single(Read(@"docker run -e A=http://h/\$x nginx").Values.Environment).Value!.Reveal());
        Assert.Equal("pa$$word", Assert.Single(Read(text).Values.Environment).Value!.Reveal());
    }

    [Theory]
    [InlineData("$MODE")]
    [InlineData("${MODE:-ro}")]
    [InlineData("ro$X")]
    public void AVariableInTheModeOfAVolumeNeverMakesItWritable(string mode) =>
        Assert.True(Assert.Single(Read($"docker run -v C:/a:/b:{mode} nginx").Values.Mounts).ReadOnly);

    [Fact]
    public void AValueFromTheEnvironmentIsLeftForThePersonAndNotRead()
    {
        Environment.SetEnvironmentVariable("PODWIN_DOCKER_RUN_TEST", "from-this-pc");
        var command = Read("docker run -e PODWIN_DOCKER_RUN_TEST -e TOKEN=$PODWIN_DOCKER_RUN_TEST -e PRICE='$5' nginx \"$HOME\"");

        Assert.Equal([true, true, false], command.Values.Environment.Select(value => value.Required));
        Assert.Equal([null, null, "$5"], command.Values.Environment.Select(value => value.Value?.Reveal()));
        Assert.Equal(["$HOME"], command.Values.Arguments.ToArray());
        Assert.True(command.ArgumentHasVariable);
    }

    [Theory]
    [InlineData("API_KEY=x", true)]
    [InlineData("DATABASE_URL=postgres://me:pw@db/x", true)]
    [InlineData("HOMEPAGE=https://example.com/a:b", false)]
    public void AValueThatLooksLikeASecretStartsHidden(string value, bool hidden) =>
        Assert.Equal(hidden, Assert.Single(Read($"docker run -e {value} nginx").Values.Environment).Hidden);

    [Fact]
    public void ARetryCountIsLeftOutAndNamed()
    {
        var command = Read("docker run --restart on-failure:3 nginx");

        Assert.Equal(OrdinaryRestartPolicy.OnFailure, command.Values.Restart);
        Assert.Equal(["--restart"], Options(command, DockerRunNoteKind.PartLeftOut));
    }
}
