using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

internal static class LiveRegionSource
{
    public static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    public static readonly XNamespace Controls = "using:PodWin.App.Controls";

    // "Polite" or "Assertive" when the line uses the shared helper.
    public static string? Announces(XElement element) => (string?)element.Attribute(Controls + "LiveText.Announces");

    public static string? Phase(XElement element) => (string?)element.Attribute(Controls + "LiveText.Phase");
}

// Source contracts only: they read the XAML and C# as text and cannot hear anything.
public sealed class LiveRegionContractTests
{
    private static readonly string[] announcements = ["Polite", "Assertive"];

    // A status line that sets LiveSetting says how a change should be announced, but WinUI never raises the event for a
    // TextBlock. Each line below raises it from code instead of using the helper, because it does one of these:
    // repeats the announcement when the same text is set again, scrolls the line into view first, or follows its own
    // conditions. Name is the x:Name in the XAML, Method raises the event, and CodeName is what that file calls the line.
    private static readonly (string Xaml, string Name, string Code, string Method, string CodeName)[] raisedByCode =
    [
        ("ContainerDetailsDialog.xaml", "OverviewCopyStatus", "ContainerDetailsDialog.xaml.cs",
            "AnnounceOverviewCopyStatus", "OverviewCopyStatus"),
        ("ContainerLogsView.xaml", "OptionsStatus", "ContainerLogsView.xaml.cs", "SetStatus", "OptionsStatus"),
        ("ContainerLogsView.xaml", "ActionStatus", "ContainerLogsView.xaml.cs", "SetStatus", "ActionStatus"),
        ("ContainerRunDialog.xaml", "ReviewHint", "ContainerRunDialog.xaml.cs", "AnnounceTimer_Tick", "ReviewHint"),
        ("ContainersPage.xaml", "InventoryStatus", "ContainersPage.xaml.cs", "ScheduleStatusAnnouncement",
            "InventoryStatus"),
        ("ContainersPage.xaml", "ActionStatus", "ContainersPage.xaml.cs", "ScheduleStatusAnnouncement",
            "ActionStatus"),
        ("MainWindow.xaml", "OwnedSessionStatusText", @"Shell\SessionFlyoutPresenter.cs",
            "SessionFlow_PropertyChanged", "OwnedStatusText"),
        ("MainWindow.xaml", "OwnedSessionRecoveryText", @"Shell\SessionFlyoutPresenter.cs",
            "SessionFlow_PropertyChanged", "OwnedRecoveryText"),
        ("MainWindow.xaml", "SnapshotText", "MainWindow.xaml.cs", "ScheduleSnapshotAnnouncement", "SnapshotText"),
        ("SettingsPage.xaml", "SandboxDestinationCount", "SettingsPage.xaml.cs", "Destinations_PropertyChanged",
            "SandboxDestinationCount"),
    ];

    [Fact]
    public void EveryTextBlockWithALiveSettingUsesTheHelperOrRaisesTheEventItself()
    {
        var offenders = TextBlocks()
            .Where(line => line.Element.Attribute("AutomationProperties.LiveSetting") is not null)
            .Where(line => !raisedByCode.Any(entry => entry.Xaml == line.File && entry.Name == line.Name))
            .Select(line => $"{line.File}: {line.Name ?? "(unnamed)"}")
            .ToArray();

        Assert.True(offenders.Length == 0,
            "A TextBlock never raises LiveRegionChanged, so LiveSetting alone is silent. " +
            "Use controls:LiveText.Announces instead, or remove LiveSetting from a line that changes by itself: " +
            string.Join(", ", offenders));
    }

    [Fact]
    public void ALineThatUsesTheHelperDoesNotAlsoSetALiveSettingOrRaiseTheEventItself()
    {
        var lines = TextBlocks().Where(line => LiveRegionSource.Announces(line.Element) is not null).ToArray();

        Assert.NotEmpty(lines);
        Assert.All(lines, line =>
        {
            Assert.Contains(LiveRegionSource.Announces(line.Element), announcements);
            Assert.Null(line.Element.Attribute("AutomationProperties.LiveSetting"));
            Assert.DoesNotContain(raisedByCode, entry => entry.Xaml == line.File && entry.Name == line.Name);
        });
    }

    [Fact]
    public void ALineThatNamesItsPhaseAlsoUsesTheHelper()
    {
        var phased = TextBlocks().Where(line => LiveRegionSource.Phase(line.Element) is not null).ToArray();

        Assert.NotEmpty(phased);
        Assert.All(phased, line => Assert.NotNull(LiveRegionSource.Announces(line.Element)));
    }

    // A screen reader reads the accessible name when a live region changes. A fixed name, such as the label that an
    // x:Uid resource gives, would be read in place of the new text. This holds for a line that raises the event itself too.
    [Fact]
    public void ALineThatIsReadHasNoFixedAccessibleName()
    {
        var resources = EnglishResources();
        var offenders = TextBlocks()
            .Where(line => LiveRegionSource.Announces(line.Element) is not null ||
                raisedByCode.Any(entry => entry.Xaml == line.File && entry.Name == line.Name))
            .Where(line => line.Element.Attribute("AutomationProperties.Name") is not null ||
                resources.ContainsKey((string?)line.Element.Attribute(LiveRegionSource.Xaml + "Uid") +
                    ".AutomationProperties.Name"))
            .Select(line => $"{line.File}: {line.Name ?? (string?)line.Element.Attribute(LiveRegionSource.Xaml + "Uid")}")
            .ToArray();

        Assert.True(offenders.Length == 0,
            "These lines are read, so their text must be their name: " + string.Join(", ", offenders));
    }

    [Fact]
    public void EveryLineThatRaisesTheEventItselfExistsAndItsMethodRaisesIt()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        foreach (var (xamlFile, name, codeFile, method, codeName) in raisedByCode)
        {
            var line = Assert.Single(TextBlocks(), candidate => candidate.File == xamlFile && candidate.Name == name);
            Assert.NotNull(line.Element.Attribute("AutomationProperties.LiveSetting"));

            var code = File.ReadAllText(Path.Combine(root, codeFile));
            Assert.Contains(codeName, code, StringComparison.Ordinal);
            var body = MethodText(code, method);
            Assert.True(body.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", StringComparison.Ordinal),
                $"{codeFile}: {method} does not raise LiveRegionChanged for {name}.");
        }
    }

    [Fact]
    public void TheHelperSetsTheLiveSettingRaisesTheEventThroughThePeerAndLetsGoWhenTheLineUnloads()
    {
        var helper = SourceTree.ReadCode(@"src\PodWin.App\Controls\LiveText.cs");

        Assert.Contains("AutomationProperties.SetLiveSetting(text, setting)", helper, StringComparison.Ordinal);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", helper, StringComparison.Ordinal);
        Assert.Contains("text.Unloaded += Text_Unloaded;", helper, StringComparison.Ordinal);
        Assert.Contains("text.UnregisterPropertyChangedCallback(TextBlock.TextProperty, textToken);", helper,
            StringComparison.Ordinal);
        Assert.Contains("timer.Stop();", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly List<", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly HashSet<", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly Dictionary<", helper, StringComparison.Ordinal);
    }

    // Members of these classes start at four spaces, so a member ends where the next line at that indent begins. The
    // braces of the member itself are at that indent too.
    private static string MethodText(string code, string method)
    {
        var declaration = Regex.Match(code, $@"(?m)^    (?=\S)[^\r\n]*\b{Regex.Escape(method)}\s*\(");
        Assert.True(declaration.Success, $"The method {method} was not found.");
        var start = declaration.Index + declaration.Length;
        var next = Regex.Match(code[start..], @"(?m)^    (?![\s{}])");
        return code[declaration.Index..(next.Success ? start + next.Index : code.Length)];
    }

    private static IEnumerable<(string File, string? Name, XElement Element)> TextBlocks()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        foreach (var path in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
                continue;
            var file = Path.GetFileName(path);
            foreach (var element in XDocument.Load(path).Descendants(LiveRegionSource.Presentation + "TextBlock"))
                yield return (file, (string?)element.Attribute(LiveRegionSource.Xaml + "Name"), element);
        }
    }

    private static Dictionary<string, string> EnglishResources() =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!,
                StringComparer.Ordinal);
}
