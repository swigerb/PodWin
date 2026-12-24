using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellBrokerHostTests
{
    private static readonly string token = new string('a', 64);

    [Fact]
    public void OnlyTheFlagAsFirstArgumentSelectsTheBrokerMode()
    {
        Assert.True(ShellBrokerHost.IsBrokerInvocation(["--shell-broker"]));
        Assert.True(ShellBrokerHost.IsBrokerInvocation(["--shell-broker", token]));
        Assert.False(ShellBrokerHost.IsBrokerInvocation([]));
        Assert.False(ShellBrokerHost.IsBrokerInvocation(["--SHELL-BROKER", token]));
        Assert.False(ShellBrokerHost.IsBrokerInvocation(["--pipe", "x", "--app-executable", "y"]));
        Assert.False(ShellBrokerHost.IsBrokerInvocation([token, "--shell-broker"]));
    }

    public static TheoryData<string[]> InvalidArguments() => new()
    {
        { [] },
        { ["--shell-broker"] },
        { ["--shell-broker", "not-a-token"] },
        { ["--shell-broker", new string('A', 64)] },
        { ["--shell-broker", new string('a', 64), "extra"] },
        { [new string('a', 64), "--shell-broker"] }
    };

    [Theory]
    [MemberData(nameof(InvalidArguments))]
    public async Task WithoutAValidArgumentItPrintsOnePlainSentenceAndEndsWithANonzeroExitCode(string[] arguments)
    {
        var output = new StringWriter();
        var ran = false;

        var exit = await ShellBrokerHost.RunAsync(arguments, output, _ =>
        {
            ran = true;
            return Task.FromResult(0);
        }, culture: ShellTestData.English);

        Assert.False(ran);
        Assert.Equal(ShellBrokerExitCodes.Usage, exit);
        Assert.NotEqual(0, exit);
        Assert.Equal(ShellBrokerHost.UsageSentence + Environment.NewLine, output.ToString());
    }

    [Fact]
    public void TheSentenceIsOneLineOfPlainText()
    {
        var sentence = ShellBrokerHost.UsageSentence;

        Assert.True(ShellInput.IsValidText(sentence));
        Assert.EndsWith(".", sentence, StringComparison.Ordinal);
        Assert.Equal(1, sentence.Count(character => character == '.'));
    }

    [Fact]
    public async Task AValidTokenRunsTheBrokerAndTheBrokersExitCodeIsTheExitCode()
    {
        var output = new StringWriter();
        ShellLaunchToken? seen = null;

        var exit = await ShellBrokerHost.RunAsync(["--shell-broker", token], output, received =>
        {
            seen = received;
            return Task.FromResult(127);
        }, culture: ShellTestData.English);

        Assert.Equal(127, exit);
        Assert.Equal(token, seen!.Value);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public async Task AnUnexpectedFailureShowsOneSentenceAndNeverAStackTrace()
    {
        var output = new StringWriter();

        var exit = await ShellBrokerHost.RunAsync(
            ["--shell-broker", token], output, _ => throw new InvalidOperationException(@"secret detail at C:\private\path"),
            culture: ShellTestData.English);

        Assert.Equal(ShellBrokerExitCodes.Unexpected, exit);
        Assert.Equal(ShellBrokerSession.NotStartedSentence + Environment.NewLine, output.ToString());
    }

    [Fact]
    public async Task AnUnexpectedFailureInAWindowWithAKeyboardWaitsForEnterAndThenEndsWithZero()
    {
        var console = new FakeBrokerConsole();
        var output = new StringWriter();

        var exit = await ShellBrokerHost.RunAsync(
            ["--shell-broker", token], output,
            _ => throw new InvalidOperationException(@"secret detail at C:\private\path"), console, ShellTestData.English);

        // The sentence tells the person to press Enter. A nonzero exit would make Windows Terminal offer a restart instead.
        Assert.Equal(0, exit);
        Assert.Equal([ShellBrokerSession.NotStartedSentence], console.Lines);
        Assert.Equal(1, console.EnterWaits);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public async Task AnUnexpectedFailureInAWindowWithoutAKeyboardKeepsItsExitCode()
    {
        var console = new FakeBrokerConsole { IsInteractive = false };

        var exit = await ShellBrokerHost.RunAsync(
            ["--shell-broker", token], new StringWriter(), _ => throw new InvalidOperationException(), console,
            ShellTestData.English);

        Assert.Equal(ShellBrokerExitCodes.Unexpected, exit);
        Assert.Equal([ShellBrokerSession.NotStartedSentence], console.Lines);
        Assert.Equal(0, console.EnterWaits);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public async Task TheSentenceOfAHandStartIsInTheLanguageOfTheCurrentUiLanguage(string language)
    {
        var output = new StringWriter();
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);

        await ShellBrokerHost.RunAsync([], output, _ => Task.FromResult(0), culture: culture);

        var said = output.ToString().TrimEnd();
        Assert.Equal(ShellBrokerSentences.Get(ShellBrokerSentence.Usage, culture), said);
        Assert.NotEqual(ShellBrokerHost.UsageSentence, said);
    }
}
