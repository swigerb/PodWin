using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A message appears because a person typed, so the keys of typing go on with the reveal, and the keys that move the focus or the
// view end it. The codes are the Windows virtual-key codes, the values of Windows.System.VirtualKey.
public sealed class RevealKeysTests
{
    [Theory]
    [InlineData(0x09, "Tab, also with Shift")]
    [InlineData(0x1B, "Escape")]
    [InlineData(0x21, "Page Up")]
    [InlineData(0x22, "Page Down")]
    [InlineData(0x23, "End")]
    [InlineData(0x24, "Home")]
    [InlineData(0x25, "Left")]
    [InlineData(0x26, "Up")]
    [InlineData(0x27, "Right")]
    [InlineData(0x28, "Down")]
    public void AKeyThatMovesTheFocusOrTheViewEndsTheReveal(int key, string name)
    {
        Assert.True(RevealKeys.EndsReveal(key), name);
    }

    [Fact]
    public void TheCodesAreTheWindowsVirtualKeyCodes()
    {
        Assert.Equal(9, RevealKeys.Tab);
        Assert.Equal(27, RevealKeys.Escape);
        Assert.Equal(33, RevealKeys.PageUp);
        Assert.Equal(34, RevealKeys.PageDown);
        Assert.Equal(35, RevealKeys.End);
        Assert.Equal(36, RevealKeys.Home);
        Assert.Equal(37, RevealKeys.Left);
        Assert.Equal(38, RevealKeys.Up);
        Assert.Equal(39, RevealKeys.Right);
        Assert.Equal(40, RevealKeys.Down);
    }

    [Theory]
    [InlineData(0x08, "Backspace")]
    [InlineData(0x0D, "Enter")]
    [InlineData(0x10, "Shift alone")]
    [InlineData(0x11, "Ctrl alone")]
    [InlineData(0x12, "Alt alone")]
    [InlineData(0x14, "Caps Lock")]
    [InlineData(0x20, "Space")]
    [InlineData(0x2D, "Insert")]
    [InlineData(0x2E, "Delete")]
    [InlineData(0xE5, "a key that an input method processes")]
    public void AKeyOfTypingOrAModifierGoesOnWithTheReveal(int key, string name)
    {
        Assert.False(RevealKeys.EndsReveal(key), name);
    }

    [Fact]
    public void EveryLetterDigitNumberPadKeyAndFunctionKeyGoesOnWithTheReveal()
    {
        // 0 to 9 and A to Z, the number pad (0x60 to 0x6F, with its operators), F1 to F24 and the punctuation keys.
        var typing = Enumerable.Range(0x30, 10)
            .Concat(Enumerable.Range(0x41, 26))
            .Concat(Enumerable.Range(0x60, 16))
            .Concat(Enumerable.Range(0x70, 24))
            .Concat(Enumerable.Range(0xBA, 7))
            .Concat(Enumerable.Range(0xDB, 4));

        Assert.All(typing, key => Assert.False(RevealKeys.EndsReveal(key), $"0x{key:X2}"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0xFFFF)]
    public void ACodeThatIsNoKeyEndsNothing(int key)
    {
        Assert.False(RevealKeys.EndsReveal(key));
    }
}
