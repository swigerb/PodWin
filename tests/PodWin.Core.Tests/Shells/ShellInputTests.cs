using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellInputTests
{
    [Theory]
    [InlineData("PodWin")]
    [InlineData("my session")]
    [InlineData("a;b")]
    [InlineData("100%")]
    [InlineData("x\"y")]
    [InlineData("name\\")]
    [InlineData("日本語セッション")]
    [InlineData("a-b")]
    public void SessionNamesWithShellCharactersAreValidBecauseNoShellEverParsesThem(string name) =>
        Assert.True(ShellInput.IsValidSessionName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-session")]
    [InlineData("a\nb")]
    [InlineData("a\u001bb")]
    [InlineData("a\u0085b")]
    [InlineData("a\u2028b")]
    public void SessionNamesThatCouldBeOptionsOrTerminalInputAreRefused(string? name) =>
        Assert.False(ShellInput.IsValidSessionName(name));

    [Fact]
    public void BrokenSurrogatePairsAreRefusedEverywhereBecauseTheWireIsUtf8()
    {
        var lone = ((char)0xD800).ToString();
        var loneLow = ((char)0xDC00).ToString();
        Assert.False(ShellInput.IsValidSessionName("a" + lone + "b"));
        Assert.False(ShellInput.IsValidSessionName("a" + loneLow));
        Assert.False(ShellInput.IsValidShellPath("/bin/" + lone));
        Assert.False(ShellInput.IsValidText("text " + lone));
        Assert.True(ShellInput.IsValidSessionName("pair " + char.ConvertFromUtf32(0x1F600)));
    }

    [Fact]
    public void SessionNamesHaveALengthLimit()
    {
        Assert.True(ShellInput.IsValidSessionName(new string('a', ShellLimits.MaxSessionNameLength)));
        Assert.False(ShellInput.IsValidSessionName(new string('a', ShellLimits.MaxSessionNameLength + 1)));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0", false)]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde ", false)]
    [InlineData("web1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ContainerIdsAreExactly64HexDigits(string? id, bool valid) =>
        Assert.Equal(valid, ShellInput.IsValidContainerId(id));

    [Theory]
    [InlineData("/bin/sh")]
    [InlineData("/bin/bash")]
    [InlineData("/opt/my shell/sh")]
    [InlineData("/x;y")]
    [InlineData("/bin/sh\\")]
    [InlineData("/-weird")]
    [InlineData("/日本/sh")]
    public void ShellPathsStartWithASlashAndMayHoldAnythingPrintable(string path) =>
        Assert.True(ShellInput.IsValidShellPath(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bin/sh")]
    [InlineData("sh")]
    [InlineData("-c")]
    [InlineData("/bin/sh\n")]
    [InlineData("/bin/\u001b[31m")]
    [InlineData("/bin/\u009b")]
    public void ShellPathsThatAreRelativeOrHoldControlCharactersAreRefused(string? path) =>
        Assert.False(ShellInput.IsValidShellPath(path));

    [Fact]
    public void ShellPathsHaveALengthLimit()
    {
        Assert.True(ShellInput.IsValidShellPath("/" + new string('a', ShellLimits.MaxShellPathLength - 1)));
        Assert.False(ShellInput.IsValidShellPath("/" + new string('a', ShellLimits.MaxShellPathLength)));
    }

    [Fact]
    public void TextsAreLimitedInBytesNotCharacters()
    {
        Assert.True(ShellInput.IsValidText(new string('é', ShellLimits.MaxTextBytes / 2)));
        Assert.False(ShellInput.IsValidText(new string('é', ShellLimits.MaxTextBytes / 2 + 1)));
        Assert.True(ShellInput.IsValidText(new string('a', ShellLimits.MaxTextBytes)));
        Assert.False(ShellInput.IsValidText(new string('a', ShellLimits.MaxTextBytes + 1)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two\nlines")]
    [InlineData("colored \u001b[31mtext")]
    [InlineData("clipboard \u001b]52;c;Zm9v\u0007")]
    [InlineData("c1 \u009b31m")]
    [InlineData("tab\there")]
    public void TextsThatAreEmptyOrCouldDriveTheTerminalAreRefused(string? text) =>
        Assert.False(ShellInput.IsValidText(text));

    [Fact]
    public void RequestsAreValidOnlyWhenEveryFieldIs()
    {
        var request = ShellTestData.Request();
        Assert.True(ShellInput.IsValid(request));
        Assert.False(ShellInput.IsValid(request with { SessionName = "-x" }));
        Assert.False(ShellInput.IsValid(request with { ContainerId = "web1" }));
        Assert.False(ShellInput.IsValid(request with { ShellPath = "sh" }));
        Assert.False(ShellInput.IsValid(request with { DeclinedText = "" }));
        Assert.False(ShellInput.IsValid(request with { Texts = request.Texts with { Banner = "a\nb" } }));
        Assert.False(ShellInput.IsValid(request with { Texts = request.Texts with { StartFailed = "" } }));
        Assert.False(ShellInput.IsValid(request with { Texts = request.Texts with { ShellNotFound = "\u001b" } }));
        Assert.False(ShellInput.IsValid(request with { Texts = request.Texts with { EarlyExit = " " } }));
        Assert.False(ShellInput.IsValid(request with { Texts = request.Texts with { PressEnter = new string('x', 1025) } }));
        Assert.False(ShellInput.IsValid((ShellLaunchRequest?)null));
    }
}
