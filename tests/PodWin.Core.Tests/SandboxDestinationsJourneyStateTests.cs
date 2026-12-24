using System.Globalization;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using Xunit;

namespace PodWin.Core.Tests;

// The journey -SandboxDestinations (tools\Test-Startup.SandboxDestinations.ps1) says how many destinations the list holds, which
// hosts a dialog lists and what the smoke trace records, step by step. Its last version was wrong by one host, and only a hosted
// run could have found that. These tests run the same steps on the real view model over the real settings of the smoke runtime
// (its seed and its trace), and hold the numbers in the script to what the view model shows, so that the two cannot drift apart.
public sealed class SandboxDestinationsJourneyStateTests
{
    private static readonly string[] registries = SandboxDestinationPresets.PackageRegistries.Hosts.ToArray();

    private sealed class Answers : IDestinationConfirmation
    {
        public List<ConsentContent> Calls { get; } = [];
        public bool Answer { get; set; } = true;

        public Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token)
        {
            Calls.Add(content);
            return Task.FromResult(Answer);
        }
    }

    // What the journey reads at one step: the count under the list, the hosts in the list, what the smoke trace holds, the dialog
    // that was open (if one was), and the rows of the presets.
    private sealed record Step(
        string Name, string CountText, string[] Hosts, string Trace, ConsentContent? Dialog, string[] Actions, string[] Current,
        SandboxDestinationChange? Ended);

    // The steps of the journey, in its order, from the seed that the scenario starts with.
    private static async Task<List<Step>> RunTheJourneyAsync()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.SandboxDestinationsArgument]);
        var strings = LocalizationTests.English;
        var settings = new SettingsViewModel(runtime, strings);
        await settings.LoadAsync(CancellationToken.None);
        var answers = new Answers();
        var vm = new SandboxDestinationsViewModel(settings, strings);
        vm.AttachConfirmation(answers);
        var ended = new List<SandboxDestinationChange>();
        vm.ChangeEnded += (_, change) => ended.Add(change);
        vm.Refresh();

        var steps = new List<Step>();
        void Record(string name, ConsentContent? dialog = null)
        {
            steps.Add(new Step(
                name, vm.CountText, [.. vm.Items.Select(item => item.Entry)], runtime.Trace, dialog,
                [.. vm.Presets.Where(row => row.HasAction).Select(row => row.Key)],
                [.. vm.Presets.Where(row => row.IsCurrent).Select(row => row.Key)],
                ended.Count > 0 ? ended[^1] : null));
        }

        SandboxDestinationPresetRowViewModel Row(string key) => vm.Presets.Single(row => row.Key == key);
        async Task<ConsentContent> Choose(string key, bool answer)
        {
            answers.Answer = answer;
            answers.Calls.Clear();
            await Row(key).ChooseCommand.ExecuteAsync(null);
            return answers.Calls.Single();
        }

        Record("seed");

        // The notice that the saved list changed, reviewed and canceled (in both themes): nothing is saved.
        answers.Answer = false;
        await vm.ReviewUpdateCommand.ExecuteAsync(null);
        var review = answers.Calls.Single();
        Record("the changed-list review was canceled", review);

        // Rejected and canceled entries save nothing. The host that is added and removed again is registry.npmjs.org.
        ended.Clear();
        answers.Answer = true;
        vm.Input = "registry.npmjs.org";
        await vm.AddAsync(CancellationToken.None);
        Record("registry.npmjs.org was added");
        await vm.RemoveAsync("registry.npmjs.org", CancellationToken.None);
        Record("registry.npmjs.org was removed");

        // The presets after the add and remove journey, which made the saved choice Custom Approved Hosts.
        var plain = await Choose(SandboxDestinationPresets.PackageRegistriesName, false);
        Record("Package Registries Only was canceled", plain);
        await Choose(SandboxDestinationPresets.PackageRegistriesName, true);
        Record("Package Registries Only was allowed");
        vm.Input = "example.com";
        await vm.AddAsync(CancellationToken.None);
        Record("example.com was added");
        answers.Calls.Clear();
        await Row(SandboxDestinationPresets.DenyAllName).ChooseCommand.ExecuteAsync(null);
        Assert.Empty(answers.Calls);
        Record("Deny all was chosen");
        var kept = await Choose(SandboxDestinationText.CustomKey, false);
        Record("the review of the kept list was canceled", kept);
        await Choose(SandboxDestinationText.CustomKey, true);
        Record("the kept list was allowed");
        return steps;
    }

    private static string[] Rows(IEnumerable<string> hosts) => [.. hosts];

    [Fact]
    public async Task EachStepOfTheJourneyHoldsTheHostsThatTheScriptCounts()
    {
        var steps = await RunTheJourneyAsync();
        string Count(int count) => string.Format(
            CultureInfo.CurrentCulture, LocalizationTests.English.GetString("SandboxDestinationCount"), count, 64);
        string[] kept = [.. registries, "example.com", "*.githubusercontent.com"];

        Assert.Equal(
            [
                ("seed", 2), ("the changed-list review was canceled", 2), ("registry.npmjs.org was added", 3),
                ("registry.npmjs.org was removed", 2), ("Package Registries Only was canceled", 2),
                ("Package Registries Only was allowed", 7), ("example.com was added", 8), ("Deny all was chosen", 0),
                ("the review of the kept list was canceled", 0), ("the kept list was allowed", 9)
            ],
            steps.Select(step => (step.Name, step.Hosts.Length)));
        Assert.All(steps, step => Assert.Equal(Count(step.Hosts.Length), step.CountText));
        Assert.Equal(["pypi.org", "*.githubusercontent.com"], steps[0].Hosts);
        Assert.Equal(["pypi.org", "*.githubusercontent.com", "registry.npmjs.org"], steps[2].Hosts);
        Assert.Equal(registries, steps[5].Hosts);
        Assert.Equal([.. registries, "example.com"], steps[6].Hosts);
        Assert.Equal(kept, steps[9].Hosts);
    }

    // The trace holds only the number of hosts after each confirmed change, and a canceled review adds nothing to it.
    [Fact]
    public async Task TheSmokeTraceRecordsTheCountsThatTheScriptExpects()
    {
        var steps = await RunTheJourneyAsync();
        string Trace(params int[] counts) => string.Join(',', counts.Select(count => $"settings:destinations:{count}"));

        Assert.Equal(
            [
                "", "", Trace(3), Trace(3, 2), Trace(3, 2), Trace(3, 2, 7), Trace(3, 2, 7, 8), Trace(3, 2, 7, 8, 0),
                Trace(3, 2, 7, 8, 0), Trace(3, 2, 7, 8, 0, 9)
            ],
            steps.Select(step => step.Trace));
    }

    // The review of the list that Deny all kept shows nine hosts: the eight that were in force, then the wildcard that was saved
    // before Package Registries Only was chosen. The last version of the script listed eight, and the dialog says what a
    // wildcard allows, which the plain dialog of the preset does not.
    [Fact]
    public async Task TheKeptListThatTheJourneyReviewsHasNineHostsAndSaysWhatAWildcardAllows()
    {
        var steps = await RunTheJourneyAsync();
        var plain = steps[4].Dialog!;
        var keptReview = steps[8].Dialog!;
        var wildcardNote = LocalizationTests.English.GetString("SandboxCustomWildcardNote");

        Assert.Equal(
            [.. registries, "example.com", "*.githubusercontent.com"],
            Rows(keptReview.HostList!.Hosts.Select(host => host.Host)));
        Assert.Equal(9, keptReview.HostList.Hosts.Length);
        Assert.Contains(wildcardNote, keptReview.Explanation, StringComparison.Ordinal);
        Assert.Equal(registries, Rows(plain.HostList!.Hosts.Select(host => host.Host)));
        Assert.DoesNotContain(wildcardNote, plain.Explanation, StringComparison.Ordinal);
        Assert.True(keptReview.RequiresReadingToEnd);
        Assert.True(plain.RequiresReadingToEnd);
    }

    [Fact]
    public async Task TheChangedListShowsOnlyPypiWithoutAMarkAndNamesTheWildcardThatIsNoLongerListed()
    {
        var steps = await RunTheJourneyAsync();
        var review = steps[1].Dialog!;
        var strings = LocalizationTests.English;

        Assert.Equal(registries, Rows(review.HostList!.Hosts.Select(host => host.Host)));
        Assert.Equal(["pypi.org"], review.HostList.Hosts.Where(host => host.Mark == ConsentHostMark.None).Select(host => host.Host));
        Assert.All(
            review.HostList.Hosts.Where(host => host.Host != "pypi.org"),
            host => Assert.Equal(ConsentHostMark.New, host.Mark));
        Assert.Equal(
            [
                strings.GetString("SandboxPresetNamePackageRegistries"),
                string.Format(CultureInfo.CurrentCulture, strings.GetString("SandboxPresetValueSaved"), 2),
                "*.githubusercontent.com"
            ],
            review.Fields.Take(3).Select(field => field.Value));
        var replaces = steps[4].Dialog!.Fields;
        Assert.Equal(
            [
                strings.GetString("SandboxPresetNamePackageRegistries"),
                string.Format(CultureInfo.CurrentCulture, strings.GetString("SandboxPresetValueReplaces"), 2)
            ],
            replaces.Take(2).Select(field => field.Value));
    }

    // After each choice the focus goes to the button that was pressed if it is still there, else to the first action that is
    // left, in the order of the rows. The journey asserts these buttons, so the rows must have them.
    [Fact]
    public async Task TheButtonsThatTheJourneyExpectsToHaveTheFocusAreThereAfterEachChoice()
    {
        var steps = await RunTheJourneyAsync();
        var denyAll = SandboxDestinationPresets.DenyAllName;
        var packageRegistries = SandboxDestinationPresets.PackageRegistriesName;
        var custom = SandboxDestinationText.CustomKey;

        Assert.Equal([denyAll], steps[0].Actions);
        Assert.Equal([packageRegistries], steps[0].Current);
        Assert.Equal([denyAll, packageRegistries], steps[4].Actions);
        Assert.Equal([custom], steps[4].Current);
        // Package Registries Only was allowed: its own button is gone, the first one that is left is Deny all, and the typed
        // list that it replaced is kept, so the Custom row offers to review it.
        Assert.Equal([denyAll, custom], steps[5].Actions);
        Assert.Equal([packageRegistries], steps[5].Current);
        Assert.Equal([denyAll, packageRegistries], steps[6].Actions);
        Assert.Equal([custom], steps[6].Current);
        // Deny all was chosen: the first button that is left is the one of Package Registries Only, and Custom offers the review.
        Assert.Equal([packageRegistries, custom], steps[7].Actions);
        Assert.Equal([denyAll], steps[7].Current);
        Assert.Equal([packageRegistries, custom], steps[8].Actions);
        // The kept list was allowed: Custom is current without a review, and the first button is Deny all.
        Assert.Equal([denyAll, packageRegistries], steps[9].Actions);
        Assert.Equal([custom], steps[9].Current);
    }

    // The focus after a host was added and after one was removed, which the journey asserts in its first part.
    [Fact]
    public async Task TheJourneyFindsTheFocusInTheBoxAfterAnAddAndOnTheHostBeforeAfterTheRemovalOfTheLastHost()
    {
        var steps = await RunTheJourneyAsync();

        Assert.Equal(
            new SandboxDestinationChange(SandboxDestinationChangeKind.HostAdded, "registry.npmjs.org", true), steps[2].Ended);
        Assert.Equal(
            new SandboxDestinationChange(
                SandboxDestinationChangeKind.HostRemoved, "registry.npmjs.org", true, "*.githubusercontent.com"),
            steps[3].Ended);
        Assert.Equal(
            "SettingsSandboxDestinationRemove_wildcard_githubusercontent_com",
            SandboxDestinationItemViewModel.RemoveAutomationId("*.githubusercontent.com"));
    }

    // The journey says the same numbers as the view model: the counts that it waits for in the order that it waits for them, the
    // trace that it builds, the hosts that it expects in the review of the kept list, and the numbers in its field values.
    [Fact]
    public async Task TheScriptExpectsWhatTheViewModelShowsAtEachStep()
    {
        var steps = await RunTheJourneyAsync();
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var destinations = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        var presets = FunctionBody(script, "function Assert-SandboxPresetsJourney {");

        // The counts, one after the other, without repeating the count that the step before it waited for.
        var waited = Regex.Matches(
                destinations + presets, @"(?:Wait-SandboxDestinationCount|Assert-SandboxPresetsIdle) (?<count>\d+)")
            .Select(match => int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture))
            .Aggregate(new List<int>(), (all, count) =>
            {
                if (all.Count == 0 || all[^1] != count)
                    all.Add(count);
                return all;
            });
        var shown = steps.Select(step => step.Hosts.Length)
            .Aggregate(new List<int>(), (all, count) =>
            {
                if (all.Count == 0 || all[^1] != count)
                    all.Add(count);
                return all;
            });
        Assert.Equal(shown, waited);

        // The trace that the presets journey builds is the trace of the smoke runtime after the last step.
        var built = Regex.Matches(presets, @"settings:destinations:(?<count>\d+)")
            .Select(match => $"settings:destinations:{match.Groups["count"].Value}");
        Assert.Equal(steps[^1].Trace, string.Join(',', built));

        // The hosts that the review of the kept list shows.
        var expression = Regex.Match(
            presets, @"\$keptHosts = @\(\(Get-SandboxRegistryHosts\)(?<more>(?: \+ '[^']+')*)\)");
        Assert.True(expression.Success, "The script does not say which hosts the review of the kept list shows.");
        var more = Regex.Matches(expression.Groups["more"].Value, @"'([^']+)'").Select(match => match.Groups[1].Value);
        Assert.Equal(steps[8].Dialog!.HostList!.Hosts.Select(host => host.Host), [.. registries, .. more]);

        // The numbers in the field values of the changed list and of the plain dialog.
        Assert.Matches(@"\(Get-ResourceValue 'SandboxPresetValueSaved'\) -f 2\)", FunctionBody(script, "function Assert-SandboxPresetUpdateNotice("));
        Assert.Matches(@"\(Get-ResourceValue 'SandboxPresetValueReplaces'\) -f 2\)", presets);

        // The button that has the focus after each choice: the one that was pressed if it is still there, else the first action
        // that is left. The page does that, and the rows decide which buttons exist.
        (int Step, string Pressed)[] choices =
        [
            (4, SandboxDestinationPresets.PackageRegistriesName), (5, SandboxDestinationPresets.PackageRegistriesName),
            (7, SandboxDestinationPresets.DenyAllName), (8, SandboxDestinationText.CustomKey),
            (9, SandboxDestinationText.CustomKey)
        ];
        var expectedFocus = choices.Select(choice =>
            steps[choice.Step].Actions.Contains(choice.Pressed) ? choice.Pressed : steps[choice.Step].Actions[0]);
        var scriptFocus = Regex.Matches(presets, @"Assert-FocusedId 'SettingsSandboxPresetChoose_(?<key>\w+)'")
            .Select(match => match.Groups["key"].Value);
        Assert.Equal(expectedFocus, scriptFocus);
    }

    private static string FunctionBody(string script, string signature)
    {
        var start = script.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " was not found.");
        var end = script.IndexOf("\nfunction ", start + 1, StringComparison.Ordinal);
        return end < 0 ? script[start..] : script[start..end];
    }
}
