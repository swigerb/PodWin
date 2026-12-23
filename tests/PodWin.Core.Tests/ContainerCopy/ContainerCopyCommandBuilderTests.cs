using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

public sealed class ContainerCopyCommandBuilderTests
{
    private static readonly RuntimeSession session = new(4, "podwin-test");
    private static readonly string id = new('a', 64);

    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.1.0", "3.1.0", "3.1.0", 26100, RuntimeArchitecture.X64, RuntimeChannel.Store);

    [Theory]
    [InlineData("/home/user/report.txt", "/home/user/report.txt")]
    [InlineData("/home/user/my folder/a file.txt", "/home/user/my folder/a file.txt")]
    [InlineData("/home/üser/日本語 ファイル.txt", "/home/üser/日本語 ファイル.txt")]
    [InlineData("/data/a:b/c:d", "/data/a:b/c:d")]
    [InlineData("/tmp/-rf", "/tmp/-rf")]
    [InlineData("/tmp/--session", "/tmp/--session")]
    [InlineData("/var/log/", "/var/log")]
    [InlineData("/var/log///", "/var/log")]
    [InlineData("/a", "/a")]
    [InlineData("/home/user/trailing space ", "/home/user/trailing space ")]
    [InlineData("/home/user/back\\slash", "/home/user/back\\slash")]
    public void FromTheContainerTheArgumentsAreTheSessionThenTheFullIdAndThePathThenAStreamDash(string path, string sent)
    {
        var arguments = ContainerCopyCommandBuilder.BuildFromContainer(session, id, path, capabilities);

        Assert.Equal(["--session", "podwin-test", "container", "cp", id + ":" + sent, "-"], arguments);
    }

    [Theory]
    [InlineData("/home/user", "/home/user")]
    [InlineData("/home/user with space/日本語", "/home/user with space/日本語")]
    [InlineData("/data/a:b", "/data/a:b")]
    [InlineData("/tmp/-rf/", "/tmp/-rf")]
    [InlineData("/", "/")]
    [InlineData("///", "/")]
    public void ToTheContainerTheArgumentsAreAStreamDashThenTheFullIdAndTheFolder(string folder, string sent)
    {
        var arguments = ContainerCopyCommandBuilder.BuildToContainer(session, id, folder, capabilities);

        Assert.Equal(["--session", "podwin-test", "container", "cp", "-", id + ":" + sent], arguments);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/path")]
    [InlineData(" /leading-space")]
    [InlineData("C:\\windows\\path")]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("/a/./b")]
    [InlineData("/a/.")]
    [InlineData("/a/../b")]
    [InlineData("/a/..")]
    [InlineData("/a//b")]
    [InlineData("/a\0b")]
    [InlineData("/a\nb")]
    [InlineData("/a\tb")]
    [InlineData("/a\u007Fb")]
    public void APathFromTheContainerThatIsNotAbsoluteAndPlainIsRefused(string? path)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            ContainerCopyCommandBuilder.BuildFromContainer(session, id, path!, capabilities));
    }

    [Theory]
    [InlineData("")]
    [InlineData("folder")]
    [InlineData("/a/..")]
    [InlineData("/a/./b")]
    [InlineData("/a//b")]
    [InlineData("/a\nb")]
    public void AFolderInTheContainerThatIsNotAbsoluteAndPlainIsRefused(string folder)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            ContainerCopyCommandBuilder.BuildToContainer(session, id, folder, capabilities));
    }

    [Fact]
    public void ALoneSurrogateAndAPathOverFourThousandAndNinetySixBytesAreRefused()
    {
        Assert.Throws<ArgumentException>(() =>
            ContainerCopyCommandBuilder.NormalizeLinuxPath("/a\uD800b", allowRoot: false));
        Assert.Equal("/" + new string('a', ContainerCopyCommandBuilder.MaxLinuxPathBytes - 1),
            ContainerCopyCommandBuilder.NormalizeLinuxPath("/" + new string('a', ContainerCopyCommandBuilder.MaxLinuxPathBytes - 1), false));
        Assert.Throws<ArgumentException>(() =>
            ContainerCopyCommandBuilder.NormalizeLinuxPath("/" + new string('a', ContainerCopyCommandBuilder.MaxLinuxPathBytes), false));
        // The limit counts bytes of UTF-8, not characters.
        Assert.Throws<ArgumentException>(() =>
            ContainerCopyCommandBuilder.NormalizeLinuxPath("/" + new string('é', ContainerCopyCommandBuilder.MaxLinuxPathBytes / 2), false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("name-of-the-container")]
    public void OnlyAFullContainerIdIsAccepted(string containerId)
    {
        Assert.Throws<ArgumentException>(() =>
            ContainerCopyCommandBuilder.BuildFromContainer(session, containerId, "/a", capabilities));
        Assert.Throws<ArgumentException>(() =>
            ContainerCopyCommandBuilder.BuildToContainer(session, containerId, "/a", capabilities));
    }

    [Fact]
    public void OnlyAnExactNamedSessionIsAccepted()
    {
        foreach (var bad in new RuntimeSession[] { new(-1, "podwin-test"), new(4, "--format"), new(4, ""), new(4, " ") })
        {
            Assert.Throws<ArgumentException>(() =>
                ContainerCopyCommandBuilder.BuildFromContainer(bad, id, "/a", capabilities));
        }
    }

    [Fact]
    public void AClientThatCannotCopyIsRefusedByTheCapabilityMatrix()
    {
        var old = capabilities with { ClientVersion = "3.0.2" };

        Assert.Throws<NotSupportedException>(() => ContainerCopyCommandBuilder.BuildFromContainer(session, id, "/a", old));
        Assert.Throws<NotSupportedException>(() => ContainerCopyCommandBuilder.BuildToContainer(session, id, "/a", old));
        Assert.True(RuntimeCapabilities.Evaluate(capabilities with { ClientVersion = "3.0.3" }, RuntimeOperation.ContainerCopy).IsAvailable);
        Assert.Equal(RuntimeRoute.Cli, RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.ContainerCopy).Route);
    }

    // WSLc 3.0.3 doesn't mount the volumes of a container that isn't running for UploadArchive and DownloadArchive; 3.0.4 does.
    [Theory]
    [InlineData("3.0.3", false)]
    [InlineData("3.0.2", false)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.10", true)]
    [InlineData("3.1.0", true)]
    [InlineData("4.0.0", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("three", false)]
    public void ACopyWithAContainerThatIsNotRunningNeedsWslc304OrLater(string? clientVersion, bool expected)
    {
        Assert.Equal(expected, ContainerCopyCommandBuilder.CanCopyWhileStopped(capabilities with { ClientVersion = clientVersion }));
    }

    [Theory]
    [InlineData("/home/user/report.txt", "report.txt")]
    [InlineData("/data/a:b", "a:b")]
    [InlineData("/x", "x")]
    public void TheTopLevelNameIsTheLastPartOfThePath(string path, string expected)
    {
        Assert.Equal(expected, ContainerCopyCommandBuilder.TopLevelName(path));
    }
}
