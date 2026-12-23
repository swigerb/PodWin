using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class UntrustedTextTests
{
    [Theory]
    [InlineData("a\nb", @"a\u000ab")]
    [InlineData("a\0b", @"a\u0000b")]
    [InlineData("a\tb", @"a\u0009b")]
    [InlineData("a\u202eb", @"a\u202eb")]
    [InlineData("a\u200bb", @"a\u200bb")]
    [InlineData("a\u2028b\u2029c", @"a\u2028b\u2029c")]
    [InlineData("a\U000E0001b", @"a\udb40\udc01b")]
    public void HiddenCharactersBecomeVisibleCodes(string text, string expected) =>
        Assert.Equal(expected, UntrustedText.ShowHiddenCharacters(text));

    [Theory]
    [InlineData("")]
    [InlineData("Plain text, with punctuation: 100%.")]
    [InlineData("Accents é ü, Cyrillic Привет, CJK 漢字")]
    [InlineData("Emoji 🚀 and a pair 𐍈")]
    public void ReadableTextIsKeptAsItIs(string text) =>
        Assert.Equal(text, UntrustedText.ShowHiddenCharacters(text));

    [Fact]
    public void ALoneSurrogateBecomesTheReplacementCharacter() =>
        Assert.Equal("a\uFFFDb", UntrustedText.ShowHiddenCharacters("a\uD800b"));

    [Fact]
    public void NullIsRefused() =>
        Assert.Throws<ArgumentNullException>(() => UntrustedText.ShowHiddenCharacters(null!));

    [Fact]
    public void TheConsentTextShowsHiddenCharactersTheSameWay()
    {
        const string text = "x\u202ey\n";

        Assert.Equal(UntrustedText.ShowHiddenCharacters(text), AgentMcpText.DisplayText(text));
        Assert.Equal(@"x\u202ey\u000a", AgentMcpText.DisplayText(text));
    }
}
