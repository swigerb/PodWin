using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

/// <summary>
/// WinUI applies its implicit ContentDialog style, the Windows 11 look, to ContentDialog and not to a class that derives from it.
/// Such a dialog kept the old template: square corners, one flat area and no footer. DialogTheme gives every dialog the style,
/// in the one place that every dialog passes (NoDialogIsShownOutsideThePresenter and PresenterAppliesTheXamlRootThemeToEveryDialog
/// pin that). A plain ContentDialog gets the template that its implicit style has, so there is no check of the kind of dialog, and
/// these pin that no class escapes the style, so a dialog that is added later gets the look without anyone remembering it.
/// </summary>
public sealed class DialogStyleContractTests
{
    private const string windowsStyle = "{StaticResource DefaultContentDialogStyle}";
    private const string windowStyle = "{StaticResource PodWinContentDialogStyle}";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static IEnumerable<string> AppFiles(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), pattern, SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    // The root of every XAML file that is a ContentDialog, by the name of its class.
    private static Dictionary<string, XElement> XamlDialogs() =>
        AppFiles("*.xaml")
            .Select(path => XDocument.Load(path).Root!)
            .Where(root => root.Name == presentation + "ContentDialog")
            .ToDictionary(root => ((string)root.Attribute(xaml + "Class")!).Split('.')[^1]);

    // Every class of the app, nested or not, that names ContentDialog as its base class, by its name. The parts of a partial class
    // that name it twice are one class.
    private static Dictionary<string, string> CodeDialogs() =>
        AppFiles("*.cs")
            .SelectMany(path => Regex.Matches(
                    SourceTree.ReadCode(Path.GetRelativePath(SourceTree.Root(), path)),
                    @"\bclass\s+(?<name>\w+)\s*:\s*ContentDialog\b")
                .Select(match => (Name: match.Groups["name"].Value, Path: path)))
            .GroupBy(found => found.Name)
            .ToDictionary(group => group.Key, group => group.First().Path);

    private static string Flat(string code) => Regex.Replace(code, @"\s+", " ").Trim();

    // The text of a member, from its signature to the closing brace that is indented like the signature.
    private static string Member(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} is gone.");
        var end = code.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        Assert.True(end > start, $"{signature} has no end.");
        return Flat(code[start..end]);
    }

    [Fact]
    public void TheScanFindsEveryDialogOfXamlAndTheOneThatIsBuiltInCode()
    {
        var inXaml = XamlDialogs();
        var inCode = CodeDialogs();

        // A scan that finds nothing would pass every test below, so it has to find what is known to be there.
        Assert.True(inXaml.Count >= 18, $"The scan found {inXaml.Count} dialogs of XAML.");
        Assert.Contains("ClashDialog", inCode.Keys);
        Assert.Contains("ImagePullDialog", inXaml.Keys);
        // The two scans agree: each dialog of XAML is also a class of code that derives from ContentDialog.
        Assert.Empty(inXaml.Keys.Except(inCode.Keys));
    }

    [Fact]
    public void ADialogOfXamlAsksForNoStyleOtherThanTheWindows11One()
    {
        // The style that DialogTheme gives is for a dialog that has none. A dialog with a style of its own would keep it, and
        // with it a template that is not the Windows 11 one.
        foreach (var (name, root) in XamlDialogs())
        {
            var style = (string?)root.Attribute("Style");
            Assert.True(style is null or windowsStyle or windowStyle, $"{name} sets Style=\"{style}\".");
        }
    }

    [Fact]
    public void TheWindowDeclaresTheStyleInTheResourcesOfItsContent()
    {
        var window = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml")).Root!;
        var style = Assert.Single(window.Descendants(presentation + "Style"),
            element => (string?)element.Attribute(xaml + "Key") == "PodWinContentDialogStyle");

        Assert.Equal("ContentDialog", (string?)style.Attribute("TargetType"));
        Assert.Equal(windowsStyle, (string?)style.Attribute("BasedOn"));
        // DialogTheme reads it from the resources of XamlRoot.Content, which is the one element under the Window.
        Assert.Equal(presentation + "Grid.Resources", style.Parent!.Name);
        Assert.Same(Assert.Single(window.Elements(), element => !element.Name.LocalName.Contains('.')), style.Parent.Parent);
    }

    [Fact]
    public void DialogThemeGivesTheStyleToEveryClassThatDerivesFromContentDialogBeforeAViewportSizesIt()
    {
        var theme = SourceTree.Read(@"src\PodWin.App\DialogTheme.cs").ReplaceLineEndings("\n");
        var apply = Member(theme, "public static void Apply(");
        var look = Member(theme, "private static void ApplyWindows11Look(");

        // A viewport removes the height that the look sets, so the look is given first.
        Assert.Contains("ApplyWindows11Look(dialog, xamlRoot); (dialog as IDialogViewport)?.Viewport.Fit(xamlRoot);", apply);
        // Every dialog gets the style, with no check of its type before it: the source of the app may not call GetType
        // (NetworkPolicyEnforcerTests), and a plain ContentDialog gets the template that its implicit style has. A style of its own wins.
        Assert.Contains("ApplyWindows11Look(ContentDialog dialog, XamlRoot xamlRoot) { if (dialog.Style is null &&", look);
        Assert.DoesNotContain("GetType", SourceTree.ReadCode(@"src\PodWin.App\DialogTheme.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("return;", look, StringComparison.Ordinal);
        Assert.Contains(
            "xamlRoot.Content is FrameworkElement { Resources: var resources } && " +
            "resources.TryGetValue(styleKey, out var style) && style is Style windows11) dialog.Style = windows11;",
            look);
        Assert.Contains("dialog.Resources[\"ContentDialogMaxHeight\"] = maxHeight;", look);
        // The key is the one that the window declares.
        Assert.Contains("private const string styleKey = \"PodWinContentDialogStyle\";", theme, StringComparison.Ordinal);
    }
}
