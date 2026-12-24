using System.Globalization;
using System.Xml.Linq;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// The broker's own sentences, in the languages of PodWin. Nothing here starts a broker, wslc or Windows Terminal.
public sealed class ShellBrokerSentencesTests
{
    private static string[] ApprovedLanguages()
    {
        var project = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"));
        return Assert.Single(project.Descendants("PodWinApprovedLocales")).Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(locale => CultureInfo.GetCultureInfo(locale).TwoLetterISOLanguageName)
            .ToArray();
    }

    public static TheoryData<string, ShellBrokerSentence> EveryLanguageAndSentence()
    {
        var data = new TheoryData<string, ShellBrokerSentence>();
        foreach (var language in new[] { "en", "de", "es", "fr", "ja" })
            foreach (var sentence in Enum.GetValues<ShellBrokerSentence>())
                data.Add(language, sentence);
        return data;
    }

    [Fact]
    public void TheTableHasExactlyTheLanguagesThatPodWinShips()
    {
        // A new approved locale needs its row, and a row without a locale is dead text.
        Assert.Equal(ApprovedLanguages().Order(), ShellBrokerSentences.Languages.Order());
        Assert.Contains(ShellBrokerSentences.English, ShellBrokerSentences.Languages);
    }

    [Theory]
    [MemberData(nameof(EveryLanguageAndSentence))]
    public void EveryLanguageHasEverySentenceAsOneLineOfPlainText(string language, ShellBrokerSentence sentence)
    {
        var text = ShellBrokerSentences.Find(language, sentence);

        Assert.False(string.IsNullOrWhiteSpace(text), $"{language} has no text for {sentence}.");
        Assert.True(ShellInput.IsValidText(text), $"{language} {sentence} is not one line of plain text.");
        var cells = ShellBrokerSentences.Cells(text!);
        Assert.True(cells <= ShellBrokerSentences.MaxCells, $"{language} {sentence} takes {cells} cells.");
    }

    [Fact]
    public void ThePublicEnglishSentencesAreTheEnglishRow()
    {
        Assert.Equal(ShellBrokerHost.UsageSentence, ShellBrokerSentences.Find("en", ShellBrokerSentence.Usage));
        Assert.Equal(ShellBrokerSession.NotStartedSentence, ShellBrokerSentences.Find("en", ShellBrokerSentence.NotStarted));
        Assert.Equal(ShellBrokerSession.EndedSentence, ShellBrokerSentences.Find("en", ShellBrokerSentence.Ended));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    public void NoLanguageCopiesEnglishAndTheSentencesDiffer(string language)
    {
        var texts = Enum.GetValues<ShellBrokerSentence>().Select(sentence => ShellBrokerSentences.Find(language, sentence)!).ToArray();

        Assert.Equal(texts.Length, texts.Distinct().Count());
        foreach (var sentence in Enum.GetValues<ShellBrokerSentence>())
            Assert.NotEqual(ShellBrokerSentences.Find("en", sentence), ShellBrokerSentences.Find(language, sentence));
    }

    [Theory]
    [InlineData("de-DE", "de")]
    [InlineData("de-AT", "de")]
    [InlineData("es-MX", "es")]
    [InlineData("fr-CA", "fr")]
    [InlineData("ja-JP", "ja")]
    [InlineData("en-GB", "en")]
    // A language without a row gets English, whatever the region.
    [InlineData("it-IT", "en")]
    [InlineData("pt-BR", "en")]
    [InlineData("zh-CN", "en")]
    [InlineData("", "en")]
    public void TheCurrentLanguagePicksTheRowAndEveryOtherLanguageGetsEnglish(string culture, string row)
    {
        var picked = CultureInfo.GetCultureInfo(culture);

        foreach (var sentence in Enum.GetValues<ShellBrokerSentence>())
            Assert.Equal(ShellBrokerSentences.Find(row, sentence), ShellBrokerSentences.Get(sentence, picked));
    }

    [Fact]
    public void WithoutACultureTheCurrentUiLanguageDecides()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal(ShellBrokerSentences.Find("fr", ShellBrokerSentence.Ended), ShellBrokerSentences.Get(ShellBrokerSentence.Ended));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ja-JP");
            Assert.Equal(ShellBrokerSentences.Find("ja", ShellBrokerSentence.Ended), ShellBrokerSentences.Get(ShellBrokerSentence.Ended));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void AWideCharacterTakesTwoCellsSoAJapaneseLineIsMeasuredAsItLooksInAConsole()
    {
        Assert.Equal(5, ShellBrokerSentences.Cells("PodWi"));
        Assert.Equal(4, ShellBrokerSentences.Cells("シェ"));
        Assert.Equal(6, ShellBrokerSentences.Cells("PodWin"));
        Assert.Equal(2, ShellBrokerSentences.Cells("é" + "e"));
        Assert.Equal(8, ShellBrokerSentences.Cells("終了しました"[..4]));
    }

    [Fact]
    public void AnUnknownSentenceOrLanguageIsRefusedInsteadOfAnEmptyLine()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ShellBrokerSentences.Get((ShellBrokerSentence)99));
        Assert.Null(ShellBrokerSentences.Find("xx", ShellBrokerSentence.Usage));
    }
}
