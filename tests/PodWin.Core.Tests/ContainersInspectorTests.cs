using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainersInspectorTests
{
    private const string targetId = "synthetic-container";
    private static readonly ContainerSummary target = new(targetId,  "synthetic", "sha256:synthetic-image", "running", "Up 2 minutes", "8080->80/tcp");
    private static readonly ContainerSummary sibling = new("other-container", "database", "postgres", "exited", "Exited (0)", "");

    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));

    [Fact]
    public void SingleSelectionShowsSnapshotFieldsAndWaitsForAnExplicitInspect()
    {
        var model = Selected(target);

        Assert.Equal("synthetic", model.InspectorName);
        Assert.Equal("synthetic-co", model.InspectorId);
        Assert.Equal(targetId, model.InspectorFullId);
        Assert.Equal("sha256:synthetic-image", model.InspectorImage);
        Assert.Equal("8080->80/tcp", model.InspectorPorts);
        Assert.Equal("Running", model.InspectorStateLabel);
        Assert.Equal("Up 2 minutes", model.InspectorStateStatus);
        Assert.True(model.IsInspectorStateRunning);
        Assert.False(model.IsInspectorStateAttention);
        Assert.False(model.IsInspectorStateNeutral);
        Assert.False(model.HasInspectorDetails);
        Assert.Equal("", model.SelectionCountText);
        Assert.Equal("", model.InspectorCommand);
        Assert.Equal("", model.InspectorMounts);
        Assert.True(model.IsInspectorLoadHintVisible);
        Assert.False(model.IsMultiSelection);
    }

    [Fact]
    public void InspectorStateStatusTracksAndNotifiesSelectionChanges()
    {
        var model = Selected(target);
        var statuses = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.InspectorStateStatus))
                statuses.Add(model.InspectorStateStatus);
        };

        model.SelectedContainer = sibling;
        Assert.Equal("Exited (0)", model.InspectorStateStatus);
        model.SetSelection([]);
        Assert.Equal("", model.InspectorStateStatus);
        Assert.Equal(["Exited (0)", ""], statuses);
    }

    [Fact]
    public void ValidTicketFillsCommandAndMountsForTheSameRow()
    {
        var model = Selected(target);
        var ticket = model.BeginInspect(target);

        Assert.True(model.ApplyInspect(ticket, Inspect()));

        Assert.True(model.HasInspectorDetails);
        Assert.False(model.IsInspectorLoadHintVisible);
        Assert.Equal("fixture", model.InspectorCommand);
        Assert.Contains("/synthetic", model.InspectorMounts, StringComparison.Ordinal);
        Assert.Contains("/fixture", model.InspectorMounts, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectReporterFromTheRowAppliesTheResultLikeAValidTicket()
    {
        var model = Selected(target);
        var report = model.CreateInspectReporter(target);

        report(Inspect());

        Assert.True(model.HasInspectorDetails);
        Assert.Equal("fixture", model.InspectorCommand);
    }

    [Fact]
    public void CommandJoinsEntrypointAndCmdAsOneSanitizedLine()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item =>
        {
            item["Config"]!["Entrypoint"] = new JsonArray("/bin/sh", "-c");
            item["Config"]!["Cmd"] = new JsonArray("echo\nhi", "there");
        })));

        Assert.Equal("/bin/sh -c echo hi there", model.InspectorCommand);
    }

    [Fact]
    public void EmptyCommandReadsAsNotReportedInsteadOfBlank()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item =>
        {
            item["Config"]!["Entrypoint"] = null;
            item["Config"]!["Cmd"] = new JsonArray();
        })));

        Assert.Equal(LocalizationTests.English.GetString("ContainersNotReported"), model.InspectorCommand);
    }

    [Fact]
    public void CommandLongerThan400CharactersIsTruncatedWithAnEllipsis()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item =>
            item["Config"]!["Cmd"] = new JsonArray(new string('x', 500)))));

        Assert.Equal(new string('x', 400) + "…", model.InspectorCommand);
    }

    [Fact]
    public void CommandOfExactly400CharactersIsNotTruncated()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item =>
            item["Config"]!["Cmd"] = new JsonArray(new string('y', 400)))));

        Assert.Equal(new string('y', 400), model.InspectorCommand);
    }

    [Fact]
    public void MountsShowSevenLinesAsSixAndAnOverflowCount()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item => item["Mounts"] = Mounts(7))));

        var lines = model.InspectorMounts.Split('\n');
        Assert.Equal(7, lines.Length);
        Assert.Contains("/mount-6", lines[5], StringComparison.Ordinal);
        Assert.DoesNotContain("/mount-7", model.InspectorMounts, StringComparison.Ordinal);
        Assert.StartsWith("+1 ", lines[6], StringComparison.Ordinal);
    }

    [Fact]
    public void SixMountsAreShownWithoutAnOverflowLine()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item => item["Mounts"] = Mounts(6))));

        var lines = model.InspectorMounts.Split('\n');
        Assert.Equal(6, lines.Length);
        Assert.Contains("/mount-6", lines[5], StringComparison.Ordinal);
    }

    [Fact]
    public void NoMountsReadsAsNoMountsInsteadOfBlank()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item => item["Mounts"] = new JsonArray())));

        Assert.Equal(LocalizationTests.English.GetString("ContainersInspectorMountsNone"), model.InspectorMounts);
    }

    [Fact]
    public void TicketIsRejectedAfterSelectionMovesToAnotherRow()
    {
        var model = Selected(target);
        var ticket = model.BeginInspect(target);

        model.SetSelection([sibling]);

        Assert.False(model.ApplyInspect(ticket, Inspect()));
        Assert.False(model.HasInspectorDetails);
    }

    [Fact]
    public void TicketIsRejectedWhenTheSameRowIsDeselectedAndSelectedAgain()
    {
        var model = Selected(target);
        var ticket = model.BeginInspect(target);

        model.SetSelection([]);
        model.SetSelection([target]);

        Assert.Same(target, model.SelectedContainer);
        Assert.False(model.ApplyInspect(ticket, Inspect()));
    }

    [Fact]
    public void TicketIsRejectedAfterARefreshEvenWhenTheRowIsKept()
    {
        var model = Selected(target);
        var ticket = model.BeginInspect(target);

        model.Apply([target, sibling]);

        Assert.Same(target, model.SelectedContainer);
        Assert.False(model.ApplyInspect(ticket, Inspect()));
        Assert.False(model.HasInspectorDetails);
    }

    [Fact]
    public void TicketIsRejectedAfterTheSnapshotIsInvalidatedAndTheRowIsSelectedAgain()
    {
        var model = Selected(target);
        var ticket = model.BeginInspect(target);

        model.Invalidate();
        model.SetSelection([target]);

        Assert.Same(target, model.SelectedContainer);
        Assert.False(model.ApplyInspect(ticket, Inspect()));
    }

    [Fact]
    public void InspectWithADifferentContainerIdIsIgnored()
    {
        var model = Selected(target);
        var ticket = model.BeginInspect(target);

        Assert.False(model.ApplyInspect(ticket, Inspect(item => item["Id"] = "some-other-container")));

        Assert.False(model.HasInspectorDetails);
        Assert.Equal("", model.InspectorCommand);
        Assert.Equal("", model.InspectorMounts);
    }

    [Fact]
    public void LoadedDetailsAreClearedWhenTheSelectionChanges()
    {
        var model = Selected(target);
        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect()));

        model.SetSelection([sibling]);

        Assert.False(model.HasInspectorDetails);
        Assert.Equal("", model.InspectorCommand);
        Assert.Equal("", model.InspectorMounts);
        Assert.True(model.IsInspectorLoadHintVisible);
    }

    [Fact]
    public void MultiSelectionSwitchesToCountModeAndDropsSingleRowDetails()
    {
        var model = Selected(target);
        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect()));

        model.SetSelection([target, sibling]);

        Assert.True(model.IsMultiSelection);
        Assert.False(model.HasSingleSelection);
        Assert.False(model.HasInspectorDetails);
        Assert.False(model.IsInspectorLoadHintVisible);
        Assert.Equal("", model.InspectorId);
        Assert.Equal("", model.InspectorName);
        Assert.Equal("2 selected", model.SelectionCountText);
    }

    [Theory]
    [InlineData("0123456789abcdef", "0123456789ab")]
    [InlineData("0123456789ab", "0123456789ab")]
    [InlineData("short", "short")]
    [InlineData("", "")]
    public void ShortIdKeepsTwelveCharactersOrTheWholeShorterId(string id, string expected) =>
        Assert.Equal(expected, ContainersViewModel.ShortId(id));

    [Fact]
    public void PerRowAutomationIdsUseStablePrefixesAndTheFullIdWhileShortIdStaysVisible()
    {
        const string id = sharedPrefixIdOne;

        Assert.Equal("ContainerRow_" + id, ContainersViewModel.RowItemAutomationId(id));
        Assert.Equal("ContainerDetails_" + id, ContainersViewModel.RowDetailsAutomationId(id));
        Assert.Equal("ContainerActions_" + id, ContainersViewModel.RowActionsAutomationId(id));
        Assert.Equal("ContainerCopyIdAction_" + id, ContainersViewModel.RowCopyIdAutomationId(id));
        Assert.Equal("ContainerLogsAction_" + id, ContainersViewModel.RowLogsAutomationId(id));
        Assert.Equal("abcdef012345", ContainersViewModel.ShortId(id));
    }

    [Fact]
    public void DifferentContainersGetDifferentAutomationIdsEvenWhenTheirShortIdsMatch()
    {
        Assert.Equal(ContainersViewModel.ShortId(sharedPrefixIdOne), ContainersViewModel.ShortId(sharedPrefixIdTwo));

        var first = RowAutomationIds(sharedPrefixIdOne);
        var second = RowAutomationIds(sharedPrefixIdTwo);

        for (var index = 0; index < first.Length; index++)
            Assert.NotEqual(first[index], second[index]);
        Assert.Equal(first.Length, first.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MissingIdsUseTheNoneSuffixForEveryRowControl(string? id) =>
        Assert.Equal(noneAutomationIds, RowAutomationIds(id));

    [Fact]
    public void UppercaseFullIdPassesThroughUnchanged()
    {
        var id = sharedPrefixIdOne.ToUpperInvariant();

        Assert.Equal("ContainerDetails_" + id, ContainersViewModel.RowDetailsAutomationId(id));
    }

    [Fact]
    public void OversizedIdUsesAStableHashedSuffix()
    {
        var id = new string('a', 65);

        var first = ContainersViewModel.RowDetailsAutomationId(id);

        Assert.Equal("ContainerDetails_" + ExpectedHashedSuffix(id), first);
        Assert.Equal(first, ContainersViewModel.RowDetailsAutomationId(id));
    }

    [Fact]
    public void NonHexIdUsesAStableHashedSuffixThatDiffersFromOtherNonHexIds()
    {
        const string nonHex = "not-a-container-id";
        const string otherNonHex = "not-a-container-iD";

        var first = ContainersViewModel.RowLogsAutomationId(nonHex);

        Assert.Equal("ContainerLogsAction_" + ExpectedHashedSuffix(nonHex), first);
        Assert.Equal(first, ContainersViewModel.RowLogsAutomationId(nonHex));
        Assert.NotEqual(first, ContainersViewModel.RowLogsAutomationId(otherNonHex));
    }

    private const string sharedPrefixIdOne = "abcdef012345" + "0123456789abcdef0123456789abcdef0123456789abcdef0123";
    private const string sharedPrefixIdTwo = "abcdef012345" + "fedcba9876543210fedcba9876543210fedcba9876543210fedc";
    private static readonly string[] noneAutomationIds =
        ["ContainerRow_none", "ContainerDetails_none", "ContainerActions_none",
            "ContainerCopyIdAction_none", "ContainerLogsAction_none"];

    private static string[] RowAutomationIds(string? id) =>
    [
        ContainersViewModel.RowItemAutomationId(id),
        ContainersViewModel.RowDetailsAutomationId(id),
        ContainersViewModel.RowActionsAutomationId(id),
        ContainersViewModel.RowCopyIdAutomationId(id),
        ContainersViewModel.RowLogsAutomationId(id)
    ];

    private static string ExpectedHashedSuffix(string id) =>
        "id-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];

    [Fact]
    public void BidiOverridesAndZeroWidthCharactersAreReplacedInTheDisplayedCommand()
    {
        var model = Selected(target);

        Assert.True(model.ApplyInspect(model.BeginInspect(target), Inspect(item =>
        {
            item["Config"]!["Entrypoint"] = null;
            item["Config"]!["Cmd"] = new JsonArray("a\u202Eb\u200Bc", "d");
        })));

        Assert.Equal("a b c d", model.InspectorCommand);
    }

    [Theory]
    [InlineData("created", "Created", true)]
    [InlineData("exited", "Exited (0) 2 hours ago", true)]
    [InlineData("running", "Up 3 minutes", false)]
    [InlineData("", "Exited (0)", false)]
    [InlineData("running", "", false)]
    [InlineData(null, "Up 3 minutes", false)]
    public void StatusRepeatsStateOnlyWhenTheStatusContainsTheStateWord(string? state, string? status, bool expected) =>
        Assert.Equal(expected, ContainersViewModel.StatusRepeatsState(state, status));

    [Fact]
    public void RowSummaryShowsOnlyTheStatusWhenItAlreadyNamesTheState()
    {
        Assert.Equal("Created", ContainersViewModel.RowSummary("created", "Created", LocalizationTests.English));
        Assert.Equal("Exited (0) 2 hours ago", ContainersViewModel.RowSummary("exited", "Exited (0) 2 hours ago", LocalizationTests.English));
        Assert.Equal("Running · Up 3 minutes", ContainersViewModel.RowSummary("running", "Up 3 minutes", LocalizationTests.English));
    }

    [Fact]
    public void InspectorStateUsesTheSameStatusRuleAsTheRowSummary()
    {
        var exited = new ContainerSummary("other-container", "database", "postgres", "exited", "Exited (0) 2 hours ago", "");
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([exited]);
        model.SetSelection([exited]);

        Assert.Equal("Exited (0) 2 hours ago", model.InspectorState);
    }

    [Theory]
    [InlineData("Created", "Created", false)]
    [InlineData("Created", "created", false)]
    [InlineData("Running", "Up 2 minutes", true)]
    public void SecondaryStatusIsSuppressedWhenItDuplicatesTheStateLabel(
        string stateLabel, string statusText, bool expected) =>
        Assert.Equal(expected,
            ContainersViewModel.IsSecondaryStatusDistinct(stateLabel, statusText));

    [Theory]
    [InlineData("running", "Running")]
    [InlineData("EXITED", "Exited")]
    [InlineData(" paused ", "Paused")]
    [InlineData("restarting", "Restarting")]
    [InlineData("created", "Created")]
    [InlineData("dead", "Dead")]
    [InlineData("removing", "Removing")]
    [InlineData("custom\u202Estate", "custom state")]
    [InlineData("", "Not reported")]
    [InlineData(null, "Not reported")]
    public void StateLabelsAreLocalizedAndUnknownRuntimeTextIsSanitized(string? state, string expected) =>
        Assert.Equal(expected, ContainersViewModel.StateLabel(state, LocalizationTests.English));

    private static ContainersViewModel Selected(ContainerSummary selected)
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([target, sibling]);
        model.SetSelection([selected]);
        return model;
    }

    // Parses the synthetic inspect fixture after an optional edit, so every variant goes through the real parser.
    private static ContainerInspect Inspect(Action<JsonObject>? edit = null)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        edit?.Invoke(array[0]!.AsObject());
        return WslcJson.ParseContainerInspect(array.ToJsonString());
    }

    private static JsonArray Mounts(int count) => new(Enumerable.Range(1, count).Select(index => (JsonNode)new JsonObject
    {
        ["Type"] = "bind",
        ["Name"] = "",
        ["Source"] = $"/host/{index}",
        ["Destination"] = $"/mount-{index}",
        ["ReadWrite"] = index % 2 == 0
    }).ToArray());
}
