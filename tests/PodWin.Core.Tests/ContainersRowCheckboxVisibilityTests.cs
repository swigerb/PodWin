using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ContainersRowCheckboxVisibilityTests
{
    [Fact]
    public void ContainersRowCheckboxVisibilityUsesPinnedWinUiPresenterContract()
    {
        var baseline = LoadContainersPage();
        Assert.Empty(CheckContract(baseline));

        AssertMutationFails(
            baseline,
            "removed selection checkmark override",
            mutation: document =>
            {
                FindSelectionCheckMarkResource(document).Remove();
            });

        AssertMutationFails(
            baseline,
            "enabled selection checkmarks",
            mutation: document =>
            {
                FindSelectionCheckMarkResource(document).Value = "True";
            });

        AssertMutationFails(
            baseline,
            "left selection checkmark override empty",
            mutation: document =>
            {
                FindSelectionCheckMarkResource(document).Value = "";
            });

        AssertMutationFails(
            baseline,
            "added a template setter",
            mutation: document =>
            {
                var style = document.Descendants()
                    .Single(element => element.Name.LocalName is "ItemContainerStyle" ||
                                       element.Name.LocalName == "ListView.ItemContainerStyle")
                    .Descendants()
                    .Single(element => element.Name.LocalName == "Style");
                style.Add(new XElement(
                    style.Name.Namespace + "Setter",
                    new XAttribute("Property", "Template"),
                    new XAttribute("Value", "{StaticResource ContainerRowTestTemplate}")));
            });
    }

    private static XDocument LoadContainersPage() =>
        XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml"));

    private static void AssertMutationFails(
        XDocument baseline,
        string mutationName,
        Action<XDocument> mutation)
    {
        var copy = XDocument.Parse(baseline.ToString(SaveOptions.DisableFormatting));
        mutation(copy);

        var diagnostics = CheckContract(copy);
        Assert.True(
            diagnostics.Count > 0,
            $"Mutation '{mutationName}' did not fail the Containers row checkbox contract.");
    }

    private static List<string> CheckContract(XDocument document)
    {
        var errors = new List<string>();

        void Require(bool condition, string diagnostic)
        {
            if (!condition)
                errors.Add(diagnostic);
        }

        var inventory = FindContainerList(document);
        Require((string?)inventory.Attribute("SelectionMode") == "Multiple",
            "ContainerList: SelectionMode must remain Multiple");

        var resource = inventory.Descendants()
            .SingleOrDefault(element =>
                element.Name.LocalName == "Boolean" &&
                (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) ==
                "ListViewItemSelectionCheckMarkVisualEnabled");
        Require(resource is not null,
            "ContainerList: scoped ListViewItemSelectionCheckMarkVisualEnabled resource");
        if (resource is not null)
        {
            var value = resource.Value.Trim();
            Require(value == "False",
                "ContainerList: ListViewItemSelectionCheckMarkVisualEnabled must be False");
        }

        var itemContainerStyle = document.Descendants()
            .SingleOrDefault(element => element.Name.LocalName is "ItemContainerStyle" ||
                                        element.Name.LocalName == "ListView.ItemContainerStyle");
        Require(itemContainerStyle is not null,
            "ContainerList: ItemContainerStyle must remain present");
        if (itemContainerStyle is not null)
        {
            var templateSetters = itemContainerStyle.Descendants()
                .Where(element => element.Name.LocalName == "Setter")
                .Where(element => (string?)element.Attribute("Property") is
                    "Template" or "TemplateRoot" or "ListViewItemPresenter")
                .ToArray();
            Require(templateSetters.Length == 0,
                "ContainerList: ItemContainerStyle must not set a Template or presenter");
        }

        Require(!document.Descendants().Attributes().Any(attribute =>
                    attribute.Name.LocalName.Contains("CheckMode", StringComparison.OrdinalIgnoreCase)),
            "ContainerList: no ListViewItemCheckMode override");
        Require(!document.Descendants()
                .Where(element => element.Name.LocalName == "Setter")
                .Select(element => (string?)element.Attribute("Property"))
                .Any(property => property?.Contains("CheckMode", StringComparison.OrdinalIgnoreCase) == true),
            "ContainerList: no CheckMode style override");

        var dotElements = document.Descendants()
            .Where(element => (string?)element.Attribute("Tag") == "ContainerStateDot")
            .ToArray();
        Require(dotElements.Length == 3,
            "Containers row: expected running, attention, and neutral state dots");
        Require(dotElements.All(element => element.Attribute("Background") is null),
            "Container state dots: dot Ellipses must not have Background");

        var dotGrid = dotElements.FirstOrDefault()?.Ancestors()
            .FirstOrDefault(ancestor => ancestor.Name.LocalName == "Grid");
        Require(dotGrid is not null,
            "Containers row: state dot Grid must remain present");
        if (dotGrid is not null)
        {
            Require(dotGrid.Attribute("Background") is null,
                "Containers row: dot Grid must not have Background");
        }

        if (!TryResolveWinUiGenericXaml(out var genericPath, out var resolutionError))
        {
            errors.Add(resolutionError);
        }
        else
        {
            try
            {
                var generic = XDocument.Load(genericPath);
                var presenters = generic.Descendants()
                    .Where(element => element.Name.LocalName == "ListViewItemPresenter")
                    .ToArray();
                Require(presenters.Length > 0,
                    "Pinned WinUI generic.xaml: default ListViewItemPresenter not found");
                Require(presenters.Any(presenter =>
                        (string?)presenter.Attribute("SelectionCheckMarkVisualEnabled") ==
                        "{ThemeResource ListViewItemSelectionCheckMarkVisualEnabled}"),
                    "Pinned WinUI generic.xaml: default presenter must bind SelectionCheckMarkVisualEnabled to ThemeResource");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                errors.Add(
                    $"Pinned WinUI generic.xaml could not be read at '{genericPath}': {exception.Message}");
            }
        }

        return errors;
    }

    private static XElement FindContainerList(XDocument document) =>
        document.Descendants()
            .Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerInventory");

    private static XElement FindSelectionCheckMarkResource(XDocument document)
    {
        var inventory = FindContainerList(document);
        return inventory.Descendants()
            .Single(element =>
                element.Name.LocalName == "Boolean" &&
                (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) ==
                "ListViewItemSelectionCheckMarkVisualEnabled");
    }

    private static bool TryResolveWinUiGenericXaml(
        out string genericPath,
        out string resolutionError)
    {
        var root = SourceTree.Root();
        var packagesProps = XDocument.Load(Path.Combine(root, "Directory.Packages.props"));
        var packageVersion = packagesProps.Descendants()
            .Where(element => element.Name.LocalName == "PackageVersion")
            .Select(element => new
            {
                Id = (string?)element.Attribute("Include"),
                Version = (string?)element.Attribute("Version")
            })
            .SingleOrDefault(package =>
                package.Id?.Equals("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase) == true)
            ?.Version;

        if (string.IsNullOrWhiteSpace(packageVersion))
        {
            var appProject = XDocument.Load(Path.Combine(root, "src", "PodWin.App", "PodWin.App.csproj"));
            packageVersion = appProject.Descendants()
                .Where(element => element.Name.LocalName == "PackageReference")
                .Where(element => (string?)element.Attribute("Include") ==
                                  "Microsoft.WindowsAppSDK")
                .Select(element => (string?)element.Attribute("Version"))
                .FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(packageVersion))
        {
            genericPath = "";
            resolutionError =
                "Pinned WinUI generic.xaml: could not resolve Microsoft.WindowsAppSDK version from Directory.Packages.props or PodWin.App.csproj.";
            return false;
        }

        var packagesRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (string.IsNullOrWhiteSpace(packagesRoot))
        {
            packagesRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages");
        }

        genericPath = Path.Combine(
            packagesRoot,
            "microsoft.windowsappsdk.winui",
            packageVersion,
            "lib",
            "native",
            "Microsoft.UI",
            "Themes",
            "generic.xaml");

        if (!File.Exists(genericPath))
        {
            resolutionError =
                $"Pinned WinUI generic.xaml not found. Package: microsoft.windowsappsdk.winui/{packageVersion}; expected path: '{genericPath}'.";
            return false;
        }

        resolutionError = "";
        return true;
    }
}
