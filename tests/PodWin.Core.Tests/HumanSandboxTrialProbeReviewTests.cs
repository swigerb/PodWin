using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The review of the sandbox trial offers the fixed commands. These tests hold the part that is not a window: what the review
// shows, which choice it confirms, and the words of the choices in every language.
public sealed class HumanSandboxTrialProbeReviewTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    public static TheoryData<string> Locales()
    {
        var data = new TheoryData<string>();
        foreach (var locale in locales)
            data.Add(locale);
        return data;
    }

    [Fact]
    public void TheReviewStartsOnTheProposalItWasGivenAndOnlyEverShowsAnOfferedOne()
    {
        var made = Proposal(SandboxTrialProbes.Find(SandboxTrialProbeId.CurrentUser)!);
        var review = new HumanSandboxTrialReviewChoice(made);

        Assert.Same(made, review.Current);
        Assert.Equal(2, review.CurrentIndex);
        Assert.Equal(SandboxTrialProbes.All.Select(probe => probe.Id).ToArray(),
            review.Options.Select(option => option.Probe!.Id).ToArray());
        Assert.Contains(review.Options, option => ReferenceEquals(option, made));

        for (var index = 0; index < review.Options.Length; index++)
        {
            Assert.True(review.TrySelect(index));
            Assert.Same(review.Options[index], review.Current);
            Assert.Equal(index, review.CurrentIndex);
            Assert.Equal(SandboxTrialProbes.All[index].Argv.ToArray(), review.Current.Argv.ToArray());
        }
        // A list that was cleared reports -1. Nothing changes, so what is shown is still one of the offered proposals.
        review.TrySelect(3);
        foreach (var outside in new[] { -1, review.Options.Length, int.MinValue, int.MaxValue })
        {
            Assert.False(review.TrySelect(outside));
            Assert.Same(review.Options[3], review.Current);
        }
    }

    [Fact]
    public void WhateverTheReviewShowsWhenThePersonAcceptsIsAProposalThatTheTrialAccepts()
    {
        var made = Proposal(SandboxTrialProbes.Default);
        var review = new HumanSandboxTrialReviewChoice(made);

        foreach (var index in new[] { 4, 1, 0, 3, 2, 2, 4 })
        {
            Assert.True(review.TrySelect(index));
            Assert.Contains(made.Choices, option => ReferenceEquals(option, review.Current));
            Assert.Equal(SandboxTrialProbes.All[index].Command,
                review.Current.Confirmation.Fields.Single(field => field.Label == "Fixed command").Value);
        }
    }

    [Fact]
    public void EveryChoiceThePersonMakesIsToldToTheTrialAndTheStartAndAnEmptyListAreNot()
    {
        var chosen = new List<SandboxTrialProbeId>();
        var config = new SandboxConfig("registry.example/pod:latest", new NetworkPolicy([]), SandboxTrialProbes.CreateLimits());
        var made = HumanSandboxTrialText.Proposal(
            LocalizationTests.English, config, SandboxTrialProbes.Default, probe => chosen.Add(probe.Id));
        var review = new HumanSandboxTrialReviewChoice(made);

        Assert.Empty(chosen);
        review.TrySelect(3);
        review.TrySelect(-1);
        review.TrySelect(99);
        review.TrySelect(1);

        Assert.Equal([SandboxTrialProbeId.DiskSpace, SandboxTrialProbeId.KernelAndArchitecture], chosen.ToArray());
        Assert.All(made.Choices, choice => Assert.NotNull(choice.OnProbeChosen));
    }

    [Fact]
    public void TheReviewHasNoFreeTextControlAndPutsTheChoiceFirstWithACancelFocus()
    {
        var source = SourceTree.Read(@"src\PodWin.App\HumanSandboxTrialReview.cs").ReplaceLineEndings("\n");

        // The list is the control above the first field, and a new choice replaces only the fields below it.
        Assert.Contains("ConsentLayout.Around(choice.Current.Confirmation, above: probes);", source, StringComparison.Ordinal);
        foreach (var expected in new[]
                 {
                     "new ComboBox", "IsTabStop = false,", "dialog.Opened += (_, _) => probes.IsTabStop = true;",
                     "AutomationProperties.SetAutomationId(probes, ProbeAutomationId);",
                     "AutomationProperties.SetName(probes, header);", "\"HumanSandboxTrialProbe\"",
                     "HumanSandboxTrialText.ProbeChoice(strings, option.Probe!)",
                     // A choice is long at 200 percent text, so it wraps: neither the choice on screen nor one in the list is cut off.
                     // The template is markup of the design resources, which the build checks. The app never reaches for the
                     // application-wide resources, so the review loads that file for it.
                     "ItemTemplate = WrappedChoiceTemplate(),",
                     "private const string wrappedChoiceTemplateKey = \"PodWinWrappedChoiceItemTemplate\";",
                     "new(\"ms-appx:///Styles/DesignResources.xaml\")",
                     "(DataTemplate)new ResourceDictionary { Source = designResources }[wrappedChoiceTemplateKey];",
                     "if (choice.TrySelect(probes.SelectedIndex))",
                     "panel.Show(choice.Current.Confirmation);", "dialog.Content = panel;"
                 })
            Assert.Contains(expected, source, StringComparison.Ordinal);
        // Nothing that a person types can reach the command: the control only picks one of the offered proposals. And no markup is
        // parsed when the review opens: it would fail only when somebody opens it.
        foreach (var forbidden in new[]
                 {
                     "TextBox", "IsEditable", "AutoSuggestBox", "TextChanged", "RichEditBox", "PasswordBox", "XamlReader", "Markup;",
                     "Application.Current"
                 })
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
    }

    // The list's template is markup in the design resources, so a missing or changed template fails the build or this test and
    // not a person who opens the review.
    [Fact]
    public void TheListOfTheReviewWrapsItsChoicesWithATemplateOfTheDesignResources()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var resources = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\Styles\DesignResources.xaml"));

        var template = Assert.Single(resources.Descendants(presentation + "DataTemplate"),
            element => (string?)element.Attribute(xaml + "Key") == "PodWinWrappedChoiceItemTemplate");
        var text = Assert.Single(template.Elements());

        Assert.Equal(presentation + "TextBlock", text.Name);
        Assert.Equal("{Binding}", (string?)text.Attribute("Text"));
        Assert.Equal("Wrap", (string?)text.Attribute("TextWrapping"));
        // The review loads that very file by its package path.
        Assert.Contains("\"ms-appx:///Styles/DesignResources.xaml\"",
            SourceTree.Read(@"src\PodWin.App\HumanSandboxTrialReview.cs"), StringComparison.Ordinal);
        Assert.Contains("\"PodWinWrappedChoiceItemTemplate\"",
            SourceTree.Read(@"src\PodWin.App\HumanSandboxTrialReview.cs"), StringComparison.Ordinal);
    }

    [Theory, MemberData(nameof(Locales))]
    public void EveryChoiceShowsItsNameAndItsExactCommandInEveryLanguage(string locale)
    {
        var strings = Strings(locale);
        var english = Strings("en-US");

        foreach (var probe in SandboxTrialProbes.All)
        {
            var name = HumanSandboxTrialText.ProbeName(strings, probe);
            var choice = HumanSandboxTrialText.ProbeChoice(strings, probe);
            Assert.False(string.IsNullOrWhiteSpace(name), $"{locale} {probe.Id}");
            Assert.Contains(probe.Command, choice, StringComparison.Ordinal);
            Assert.Contains(name, choice, StringComparison.Ordinal);
            if (locale != "en-US")
                Assert.NotEqual(HumanSandboxTrialText.ProbeName(english, probe), name);
        }
        Assert.False(string.IsNullOrWhiteSpace(HumanSandboxTrialText.ProbeHeader(strings)));
        Assert.Equal(SandboxTrialProbes.All.Length,
            SandboxTrialProbes.All.Select(probe => HumanSandboxTrialText.ProbeName(strings, probe)).Distinct().Count());
    }

    [Theory, MemberData(nameof(Locales))]
    public void AProgramThatIsMissingOrCouldNotStartNamesTheProgramInEveryLanguageAndIsNoErrorText(string locale)
    {
        var strings = Strings(locale);

        foreach (var probe in SandboxTrialProbes.All)
        {
            var missing = HumanSandboxTrialText.Result(
                strings, new(SandboxTrialProbes.ProgramNotFoundExitCode, "", "", false), probe);
            var couldNotStart = HumanSandboxTrialText.Result(
                strings, new(SandboxTrialProbes.ProgramCouldNotStartExitCode, "", "", false), probe);
            foreach (var text in new[] { missing, couldNotStart })
            {
                Assert.Contains(probe.Program, text, StringComparison.Ordinal);
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
                Assert.NotEqual(HumanSandboxTrialText.Result(strings, new(2, "", "", false), probe), text);
            }
            // The two answers are two sentences: one says what the image lacks, the other what the engine could not do.
            Assert.NotEqual(missing, couldNotStart);
        }
        var english = Strings("en-US");
        var disk = SandboxTrialProbes.Find(SandboxTrialProbeId.DiskSpace);
        Assert.Equal("This image doesn't have df.", HumanSandboxTrialText.Result(english, new(127, "", "", false), disk));
        Assert.Equal("This image couldn't start df. It may not have it.",
            HumanSandboxTrialText.Result(english, new(126, "", "", false), disk));
    }

    // The words that name a PC are the same in every language: the processor and the build. The text can't lose them.
    [Theory, MemberData(nameof(Locales))]
    public void TheReasonThatNamesAPcKeepsItsProcessorAndBuildInEveryLanguage(string locale)
    {
        var provider = new FixedPcProvider(new(RuntimeArchitecture.Arm64, 28000));

        var text = HumanSandboxTrialQualification.UnavailableText(Strings(locale), provider);

        Assert.NotNull(text);
        Assert.Contains("ARM64", text, StringComparison.Ordinal);
        Assert.Contains("28000", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", text, StringComparison.Ordinal);
        // The sentence is about the trial. PodWin and its other features have been checked on that PC, so it must not blame PodWin.
        Assert.DoesNotContain("PodWin", text, StringComparison.Ordinal);
    }

    private static HumanSandboxTrialProposal Proposal(SandboxTrialProbe initial)
    {
        var config = new SandboxConfig("registry.example/pod:latest", new NetworkPolicy([]), SandboxTrialProbes.CreateLimits());
        return HumanSandboxTrialText.Proposal(LocalizationTests.English, config, initial);
    }

    private static IUiStrings Strings(string locale)
    {
        if (locale == "en-US")
            return LocalizationTests.English;
        var path = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw");
        var values = XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(item => (string)item.Attribute("name")!, item => (string)item.Element("value")!);
        return new ResourceStrings(key => values.TryGetValue(key, out var value) ? value : "");
    }

    private sealed class FixedPcProvider(HumanSandboxTrialPc pc) : IHumanSandboxTrialAvailability
    {
        public HumanSandboxTrialPc? Pc => pc;

        public EnvironmentCapabilitySummary? Evaluate() => new(
            EnvironmentCapabilityAction.AgentSandboxCreation, EnvironmentCapabilityStatus.NotQualified,
            EnvironmentCapabilityReason.HostNotQualified);
    }
}
