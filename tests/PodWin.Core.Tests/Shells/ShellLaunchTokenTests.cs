using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellLaunchTokenTests
{
    [Fact]
    public void ATokenIs32RandomBytesAsLowercaseHexAndPartOfThePipeName()
    {
        var first = ShellLaunchToken.Create();
        var second = ShellLaunchToken.Create();

        Assert.Equal(64, first.Value.Length);
        Assert.All(first.Value, character => Assert.True(character is (>= '0' and <= '9') or (>= 'a' and <= 'f')));
        Assert.NotEqual(first.Value, second.Value);
        Assert.NotEqual(first, second);
        Assert.Equal("PodWin.Shell." + first.Value, first.PipeName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("--shell-broker")]
    public void OnlyTheExactShapeParsesAsAToken(string? text)
    {
        Assert.False(ShellLaunchToken.TryParse(text, out var token));
        Assert.Null(token);
    }

    [Fact]
    public void ManyTokensDifferInEveryByteBecauseTheyAreRandomAndNotTheClock()
    {
        const int count = 256;
        var tokens = Enumerable.Range(0, count)
            .Select(_ => Convert.FromHexString(ShellLaunchToken.Create().Value))
            .ToArray();

        Assert.Equal(count, tokens.Select(Convert.ToHexString).Distinct().Count());
        for (var position = 0; position < ShellLaunchToken.ByteLength; position++)
        {
            // 256 random bytes take about 160 of the 256 possible values. A clock or a counter leaves most positions fixed.
            var values = tokens.Select(bytes => bytes[position]).Distinct().Count();
            Assert.True(values >= 100, $"Byte {position} of {count} tokens took only {values} different values.");
        }
    }

    [Fact]
    public void ATokenParsedFromItsTextIsEqualToTheOriginal()
    {
        var original = ShellLaunchToken.Create();

        Assert.True(ShellLaunchToken.TryParse(original.Value, out var parsed));
        Assert.Equal(original, parsed);
        Assert.Equal(original.GetHashCode(), parsed!.GetHashCode());
    }

    [Fact]
    public void APrintedTokenNeverShowsItsValue()
    {
        var token = ShellLaunchToken.Create();

        Assert.DoesNotContain(token.Value, token.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(token.Value, $"{token}", StringComparison.Ordinal);
    }
}
