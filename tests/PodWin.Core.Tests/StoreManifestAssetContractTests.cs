using System.Buffers.Binary;
using System.Xml.Linq;
using PodWin.McpServer;

namespace PodWin.Core.Tests;

public sealed class StoreManifestAssetContractTests
{
    private const int maxPackageImageBytes = 204_800;
    private const string storePackagingCondition =
        "'$(PodWinChannel)' == 'Store' and '$(Configuration)' != 'NativeSmoke'";

    private static readonly XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    private static readonly XNamespace uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
    private static readonly XNamespace desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";

    private static readonly int[] scales = [100, 200, 400];

    private static XElement Manifest() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "Package.appxmanifest")).Root!;

    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "BrandingMsix", name);

    private static (int Width, int Height) PngSize(string path)
    {
        var header = File.ReadAllBytes(path).AsSpan(0, 24);
        Assert.True(header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), $"{path} is not a PNG.");
        Assert.True(header[12..16].SequenceEqual("IHDR"u8), $"{path} has no IHDR.");
        return (BinaryPrimitives.ReadInt32BigEndian(header[16..20]), BinaryPrimitives.ReadInt32BigEndian(header[20..24]));
    }

    [Fact]
    public void ManifestDeclaresExactlyTheShippedLogos()
    {
        var package = Manifest();
        var logos = LogoPaths(package);
        Assert.Equal(
            ["Assets\\SplashScreen.png", "Assets\\Square150x150Logo.png", "Assets\\Square310x310Logo.png",
             "Assets\\Square44x44Logo.png", "Assets\\Square71x71Logo.png", "Assets\\StoreLogo.png",
             "Assets\\Wide310x150Logo.png"],
            logos.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("StoreLogo", 50, 50)]
    [InlineData("Square44x44Logo", 44, 44)]
    [InlineData("Square71x71Logo", 71, 71)]
    [InlineData("Square150x150Logo", 150, 150)]
    [InlineData("Square310x310Logo", 310, 310)]
    [InlineData("Wide310x150Logo", 310, 150)]
    [InlineData("SplashScreen", 620, 300)]
    public void EveryManifestLogoHasScaleQualifiedAssetsOfTheExpectedSize(string baseName, int width, int height)
    {
        Assert.Contains(LogoPaths(Manifest()), path => path == $"Assets\\{baseName}.png");
        foreach (var scale in scales)
        {
            var file = Asset($"{baseName}.scale-{scale}.png");
            Assert.True(File.Exists(file), $"Missing {baseName}.scale-{scale}.png");
            Assert.Equal((width * scale / 100, height * scale / 100), PngSize(file));
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(256)]
    public void Square44TargetSizeVariantsExistWithPlatedAndUnplatedForms(int size)
    {
        foreach (var suffix in new[] { "", "_altform-unplated", "_altform-lightunplated" })
        {
            var file = Asset($"Square44x44Logo.targetsize-{size}{suffix}.png");
            Assert.True(File.Exists(file), $"Missing {Path.GetFileName(file)}");
            Assert.Equal((size, size), PngSize(file));
        }
    }

    [Fact]
    public void EveryPackagedMsixImageIsSmallerThan204800Bytes()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "BrandingMsix");
        var images = Directory.GetFiles(directory, "*.png");
        Assert.NotEmpty(images);

        var oversized = images
            .Select(path => new FileInfo(path))
            .Where(file => file.Length >= maxPackageImageBytes)
            .Select(file => $"{file.Name} ({file.Length:N0} bytes)")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            oversized.Length == 0,
            $"Packaged MSIX images must be smaller than {maxPackageImageBytes:N0} bytes: {string.Join(", ", oversized)}");
    }

    [Fact]
    public void ManifestUsesTheReservedPartnerCenterIdentityAndStoreWindowsBuild26100Minimum()
    {
        var package = Manifest();
        var identity = package.Element(foundation + "Identity")!;
        Assert.Equal("MightyB.PodWin", (string?)identity.Attribute("Name"));
        Assert.Equal("CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166", (string?)identity.Attribute("Publisher"));
        var properties = package.Element(foundation + "Properties")!;
        Assert.Equal("PodWin", properties.Element(foundation + "DisplayName")!.Value);
        Assert.Equal("MightyB", properties.Element(foundation + "PublisherDisplayName")!.Value);
        Assert.Equal("PodWin", (string?)MainApplication(package).Element(uap + "VisualElements")!.Attribute("DisplayName"));
        var family = package.Descendants(foundation + "TargetDeviceFamily").Single();
        Assert.Equal("Windows.Desktop", (string?)family.Attribute("Name"));
        Assert.Equal("10.0.26100.0", (string?)family.Attribute("MinVersion"));
        Assert.Equal("10.0.26300.0", (string?)family.Attribute("MaxVersionTested"));
        Assert.Equal("runFullTrust", (string?)package.Descendants().Single(e => e.Name.LocalName == "Capability").Attribute("Name"));
    }

    [Fact]
    public void StorePackagingUsesBuild26100WithoutChangingTheDirectTargetBaseline()
    {
        var project = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj")).Root!;
        var direct = Assert.Single(project.Elements("PropertyGroup"),
            group => group.Descendants("TargetPlatformMinVersion").Any() && group.Attribute("Condition") is null);
        Assert.Equal("10.0.22621.0", direct.Element("TargetPlatformMinVersion")!.Value);
        var store = Assert.Single(project.Elements("PropertyGroup"),
            group => (string?)group.Attribute("Condition") == storePackagingCondition);
        Assert.Equal("false", store.Element("AppxAddDefaultTargetDeviceFamilyItem")!.Value);
        var family = Assert.Single(project.Elements("ItemGroup"),
            group => (string?)group.Attribute("Condition") == storePackagingCondition &&
                group.Element("TargetDeviceFamily") is not null)
            .Element("TargetDeviceFamily")!;
        Assert.Equal("Windows.Desktop", (string?)family.Attribute("Include"));
        Assert.Equal("10.0.26100.0", family.Element("TargetPlatformMinVersion")!.Value);
        Assert.Equal("10.0.26300.0", family.Element("TargetPlatformVersion")!.Value);
    }

    [Theory]
    [InlineData("win-x64", "x64")]
    [InlineData("win-arm64", "arm64")]
    public void StorePackagingPinsTheMsixPlatformToTheRuntimeIdentifier(
        string runtimeIdentifier, string expectedPlatform)
    {
        var project = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj")).Root!;
        var store = Assert.Single(project.Elements("PropertyGroup"),
            group => (string?)group.Attribute("Condition") == storePackagingCondition &&
                group.Elements("Platform").Any());
        Assert.Equal(
            ["arm64", "x64"],
            store.Elements("Platform")
                .Select(element => element.Value)
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            expectedPlatform,
            store.Elements("Platform")
                .Where(element => (string?)element.Attribute("Condition") ==
                    $"'$(RuntimeIdentifier)' == '{runtimeIdentifier}'")
                .Single()
                .Value);
    }

    [Fact]
    public void ManifestVersionTracksTheProductVersionWithStoreRevisionZero()
    {
        var product = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Contracts", "Directory.Build.props"))
            .Descendants("Version").Single().Value;
        var numeric = product.Split('-', '+')[0];
        Assert.Equal("2.0.2", product);
        Assert.Equal("2.0.2.0", (string?)Manifest().Element(foundation + "Identity")!.Attribute("Version"));
        Assert.Equal($"{numeric}.0", (string?)Manifest().Element(foundation + "Identity")!.Attribute("Version"));
    }

    [Fact]
    public void McpSidecarBindsToTheReservedStorePackageFamily()
    {
        var identity = Manifest().Element(foundation + "Identity")!;

        Assert.Equal(StoreMcpIdentity.PackageName, (string?)identity.Attribute("Name"));
        Assert.Equal(StoreMcpIdentity.Publisher, (string?)identity.Attribute("Publisher"));
        Assert.Equal("d0y5j9g26c5nc", StoreMcpIdentity.PublisherId);
        Assert.Equal(
            $"{StoreMcpIdentity.PackageName}_{StoreMcpIdentity.PublisherId}",
            StoreMcpIdentity.PackageFamilyName);
    }

    [Fact]
    public void ManifestDeclaresTheBundledMcpSidecarAliasOnTheSinglePodWinApplication()
    {
        var package = Manifest();
        var applications = package.Element(foundation + "Applications")!.Elements(foundation + "Application").ToArray();
        var application = Assert.Single(applications);
        Assert.Same(MainApplication(package), application);
        Assert.Equal("App", (string?)application.Attribute("Id"));

        var extension = Assert.Single(
            application.Descendants(uap3 + "Extension"),
            element => (string?)element.Attribute("Category") == "windows.appExecutionAlias");
        Assert.Equal("windows.appExecutionAlias", (string?)extension.Attribute("Category"));
        Assert.Equal("PodWin.McpServer.exe", (string?)extension.Attribute("Executable"));
        Assert.Equal("Windows.FullTrustApplication", (string?)extension.Attribute("EntryPoint"));
        Assert.Equal(
            ["podwin-mcp.exe", "podwin.exe"],
            extension.Descendants(desktop + "ExecutionAlias").Select(alias => (string?)alias.Attribute("Alias")));
        Assert.Equal("podwin.exe", StoreMcpIdentity.CommandLineAlias);
    }

    // MakeAppx refuses a second windows.appExecutionAlias extension on one application ("error 80080204 ... must only be
    // declared once"), so the shell broker of #338 is a mode of the MCP program and has no alias or program of its own.
    [Fact]
    public void ManifestDeclaresOneAppExecutionAliasExtensionInTotal() =>
        Assert.Single(Manifest().Descendants(), element => (string?)element.Attribute("Category") == "windows.appExecutionAlias");

    [Fact]
    public void ManifestDeclaresTwoExecutionAliasesInTotal() =>
        Assert.Equal(2, Manifest().Descendants(desktop + "ExecutionAlias").Count());

    [Fact]
    public void ManifestNamesNoSeparateShellBroker() =>
        Assert.DoesNotContain(
            Manifest().DescendantsAndSelf().Attributes(),
            attribute => attribute.Value.Contains("ShellBroker", StringComparison.OrdinalIgnoreCase));

    private static XElement MainApplication(XElement package) =>
        package.Descendants(foundation + "Application").Single(application =>
            (string?)application.Attribute("Id") == "App");

    private static string[] LogoPaths(XElement package) =>
    [
        package.Element(foundation + "Properties")!.Element(foundation + "Logo")!.Value,
        .. MainApplication(package).Descendants(uap + "VisualElements").SelectMany(element => new[]
        {
            (string?)element.Attribute("Square150x150Logo"), (string?)element.Attribute("Square44x44Logo")
        }).OfType<string>(),
        .. MainApplication(package).Descendants(uap + "DefaultTile").SelectMany(element => new[]
        {
            (string?)element.Attribute("Wide310x150Logo"), (string?)element.Attribute("Square71x71Logo"),
            (string?)element.Attribute("Square310x310Logo")
        }).OfType<string>(),
        .. MainApplication(package).Descendants(uap + "SplashScreen").Select(element => (string?)element.Attribute("Image")).OfType<string>()
    ];
}
