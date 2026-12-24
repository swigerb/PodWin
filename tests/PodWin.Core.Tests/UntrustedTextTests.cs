using System.Text;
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

    [Theory]
    [InlineData(0x0000)] // control
    [InlineData(0x009F)] // control
    [InlineData(0x00AD)] // format
    [InlineData(0x200B)] // format
    [InlineData(0x202E)] // format
    [InlineData(0xFEFF)] // format
    [InlineData(0xE0001)] // format, outside the Basic Multilingual Plane
    [InlineData(0x2028)] // line separator
    [InlineData(0x2029)] // paragraph separator
    public void ACharacterOfAHiddenCategoryIsHiddenWhereverItStands(int codePoint)
    {
        var rune = new Rune(codePoint);

        Assert.True(UntrustedText.IsHidden(rune));
        Assert.True(UntrustedText.ContainsHiddenCharacters("a" + rune + "b"));
        Assert.True(UntrustedText.ContainsHiddenCharacters(rune.ToString()));
    }

    // The category decides, so letters of any script, marks, symbols and spaces stay visible.
    [Theory]
    [InlineData(0x0061)] // Latin
    [InlineData(0x042F)] // Cyrillic
    [InlineData(0x05D0)] // Hebrew, written right to left
    [InlineData(0x0634)] // Arabic, written right to left
    [InlineData(0x0939)] // Devanagari
    [InlineData(0x0301)] // combining mark
    [InlineData(0x6F22)] // CJK
    [InlineData(0x20BB7)] // CJK, outside the Basic Multilingual Plane
    [InlineData(0x1F680)] // emoji
    [InlineData(0x0020)] // space
    [InlineData(0x00A0)] // no-break space
    [InlineData(0x3000)] // ideographic space
    public void ALetterMarkSymbolOrSpaceIsNotHidden(int codePoint)
    {
        var rune = new Rune(codePoint);

        Assert.False(UntrustedText.IsHidden(rune));
        Assert.False(UntrustedText.ContainsHiddenCharacters("a" + rune + "b"));
    }

    [Fact]
    public void AnEmptyTextAndALoneSurrogateHoldNoHiddenCharacter()
    {
        Assert.False(UntrustedText.ContainsHiddenCharacters(""));
        Assert.False(UntrustedText.ContainsHiddenCharacters("a\uD800b"));
    }

    [Fact]
    public void NullIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => UntrustedText.ShowHiddenCharacters(null!));
        Assert.Throws<ArgumentNullException>(() => UntrustedText.ContainsHiddenCharacters(null!));
    }

    [Fact]
    public void TheConsentTextShowsHiddenCharactersTheSameWay()
    {
        const string text = "x\u202ey\n";

        Assert.Equal(UntrustedText.ShowHiddenCharacters(text), AgentMcpText.DisplayText(text));
        Assert.Equal(@"x\u202ey\u000a", AgentMcpText.DisplayText(text));
    }
}
