using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.App.StoreStartup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The test-only NativeSmoke build compiles the Store channel, unpackaged, so UI tests drive the screens Store users see.
// The Direct NativeSmoke build stays only for the legacy Direct updater checks. These tests pin what each build can do.
public sealed class NativeSmokeStoreChannelTests
{
    private const string direct = "Direct";
    private const string store = "Store";
    private const string smokeFake = @"StoreStartup\NativeSmokeStartupTask.cs";
    private const string productionStartupAdapter = @"StoreStartup\WindowsStartupTask.cs";

    private static readonly string[] packagingProperties =
    [
        "GenerateAppxPackageOnBuild", "AppxPackageSigningEnabled", "GenerateTemporaryStoreCertificate",
        "PublishMcpSidecar", "PackageCertificateKeyFile", "PackageCertificateThumbprint", "Platform",
        "AppxPackageDir", "UapAppxPackageBuildMode", "AppxBundle"
    ];

    [Theory]
    [InlineData(store)]
    [InlineData(direct)]
    public void NativeSmokeStaysUnpackagedAndUnsignedInEveryChannel(string channel)
    {
        var project = new AppProject();
        var smoke = project.Evaluate("NativeSmoke", channel);

        Assert.Equal("None", smoke["WindowsPackageType"]);
        var defines = AppProject.Defines(smoke);
        Assert.Contains("PODWIN_UI_SMOKE", defines);
        Assert.Contains(channel == store ? "PODWIN_STORE" : "PODWIN_DIRECT", defines);
        Assert.DoesNotContain(channel == store ? "PODWIN_DIRECT" : "PODWIN_STORE", defines);
        foreach (var name in packagingProperties)
        {
            Assert.False(
                smoke.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value),
                $"NativeSmoke {channel} must not set {name}.");
        }
        Assert.Empty(project.ChannelErrors(smoke));
    }

    [Theory]
    [InlineData(store, "WindowsPackageType", "MSIX")]
    [InlineData(store, "GenerateAppxPackageOnBuild", "true")]
    [InlineData(store, "AppxPackageSigningEnabled", "true")]
    [InlineData(store, "GenerateTemporaryStoreCertificate", "true")]
    [InlineData(store, "PublishMcpSidecar", "true")]
    [InlineData(store, "PackageCertificateKeyFile", "podwin.pfx")]
    [InlineData(store, "PackageCertificateThumbprint", "0123456789ABCDEF")]
    [InlineData(direct, "GenerateAppxPackageOnBuild", "true")]
    [InlineData(direct, "PackageCertificateKeyFile", "podwin.pfx")]
    public void NativeSmokeBuildFailsWhenAnythingAsksItToPackageOrSign(string channel, string property, string value)
    {
        var project = new AppProject();
        var asked = project.Evaluate("NativeSmoke", channel, (property, value));

        Assert.Contains(
            project.ChannelErrors(asked),
            text => text.Contains("cannot package or sign anything", StringComparison.Ordinal));
    }

    [Fact]
    public void ProductionBuildsKeepTheirChannelAndPackagingSettings()
    {
        var project = new AppProject();

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var directBuild = project.Evaluate(configuration, direct);
            Assert.Equal("None", directBuild["WindowsPackageType"]);
            Assert.Contains("PODWIN_DIRECT", AppProject.Defines(directBuild));
            Assert.DoesNotContain("PODWIN_UI_SMOKE", AppProject.Defines(directBuild));
            Assert.False(directBuild.ContainsKey("GenerateAppxPackageOnBuild"));
            Assert.Empty(project.ChannelErrors(directBuild));

            var packaged = project.Evaluate(configuration, store);
            Assert.Equal("MSIX", packaged["WindowsPackageType"]);
            Assert.Equal("true", packaged["GenerateAppxPackageOnBuild"]);
            Assert.Equal("true", packaged["PublishMcpSidecar"]);
            Assert.Equal("false", packaged["AppxPackageSigningEnabled"]);
            Assert.Equal("x64", packaged["Platform"]);
            Assert.Contains("PODWIN_STORE", AppProject.Defines(packaged));
            Assert.DoesNotContain("PODWIN_UI_SMOKE", AppProject.Defines(packaged));
            Assert.Empty(project.ChannelErrors(packaged));
        }

        // The packaged Store build still rejects a signing request, as it did before the smoke build became a Store build.
        var signed = project.Evaluate("Release", store, ("AppxPackageSigningEnabled", "true"));
        Assert.Contains(project.ChannelErrors(signed), text => text.Contains("unsigned packages only", StringComparison.Ordinal));
    }

    [Fact]
    public void SmokeStartupFakeIsCompiledOnlyIntoTheStoreSmokeBuild()
    {
        var project = new AppProject();

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            foreach (var channel in new[] { direct, store })
            {
                var removed = project.RemovedCompileItems(project.Evaluate(configuration, channel));
                Assert.True(
                    removed.Any(pattern => AppProject.Matches(pattern, smokeFake)),
                    $"{configuration} {channel} must not compile the smoke startup fake.");
            }
        }

        var directSmoke = project.RemovedCompileItems(project.Evaluate("NativeSmoke", direct));
        Assert.Contains(directSmoke, pattern => AppProject.Matches(pattern, smokeFake));

        var storeSmoke = project.RemovedCompileItems(project.Evaluate("NativeSmoke", store));
        Assert.DoesNotContain(storeSmoke, pattern => AppProject.Matches(pattern, smokeFake));
        Assert.Contains(storeSmoke, pattern => AppProject.Matches(pattern, productionStartupAdapter));
        Assert.Contains(storeSmoke, pattern => AppProject.Matches(pattern, @"DirectUpdates\UpdatesSection.xaml.cs"));
        Assert.Contains(storeSmoke, pattern => AppProject.Matches(pattern, @"DirectStartup\Views\StartupSection.xaml.cs"));
        Assert.DoesNotContain(storeSmoke, pattern => AppProject.Matches(pattern, @"StoreStartup\LaunchAtSignInSection.xaml.cs"));
        Assert.DoesNotContain(storeSmoke, pattern => AppProject.Matches(pattern, @"StoreUpdates\StoreUpdatesCard.xaml.cs"));

        // The shipped Store build keeps the Windows adapter that the smoke build leaves out.
        var storeRelease = project.RemovedCompileItems(project.Evaluate("Release", store));
        Assert.DoesNotContain(storeRelease, pattern => AppProject.Matches(pattern, productionStartupAdapter));
    }

    [Fact]
    public async Task SmokeStartupTaskStartsDisabledAndAReadChangesNothing()
    {
        var source = new NativeSmokeStartupTaskSource();
        var service = new StartupTaskService(source);

        Assert.Equal(LaunchAtSignInState.Disabled, await service.GetStateAsync(CancellationToken.None));
        Assert.Equal(LaunchAtSignInState.Disabled, await service.GetStateAsync(CancellationToken.None));

        Assert.All(source.Requests, request => Assert.Equal($"open:{StartupTaskService.TaskId}", request));
    }

    [Fact]
    public async Task SmokeStartupTaskRecordsEnableAndDisableAndAnswersLikeWindows()
    {
        var source = new NativeSmokeStartupTaskSource();
        var service = new StartupTaskService(source);

        Assert.Equal(LaunchAtSignInState.Enabled, await service.EnableAsync(CancellationToken.None));
        Assert.Equal(LaunchAtSignInState.Enabled, await service.GetStateAsync(CancellationToken.None));
        Assert.Equal(LaunchAtSignInState.Disabled, await service.DisableAsync(CancellationToken.None));
        Assert.Equal(LaunchAtSignInState.Disabled, await service.GetStateAsync(CancellationToken.None));

        Assert.Equal(
            ["enable", "disable"],
            source.Requests.Where(request => !request.StartsWith("open:", StringComparison.Ordinal)).ToArray());
        await Assert.ThrowsAsync<ArgumentException>(() => source.OpenAsync("OtherStartup", CancellationToken.None));
    }

    // Create session opens the setup dialog and the UI harness keeps what it offers. Whatever name that request carries is
    // the name the fixture must create, start, list and answer owned reads for, in every channel.
    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public async Task SmokeOwnerAcceptsTheRequestAFreshSessionSetupDialogSends(RuntimeChannel channel)
    {
        var setup = new SessionSetupViewModel(LocalizationTests.English, new SessionResourceLimits(8, 16384), []);
        Assert.True(setup.TryCreateRequest(out var request));
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument], channel: channel);

        using var lease = runtime.CreateNew(request);
        using var owner = runtime.Create(request, lease.StoragePath);
        owner.Start();

        var discovery = await runtime.RunAsync(["info", "--format", "json"], CancellationToken.None);
        Assert.Contains($"\"Name\":\"{request.Name}\"", discovery.StandardOutput, StringComparison.Ordinal);
        var containers = await runtime.RunAsync(
            ["--session", request.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            CancellationToken.None);
        Assert.Equal(0, containers.ExitCode);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.UpdateRestartArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartFailureArgument)]
    public void LegacyDirectUpdaterScenariosRefuseTheStoreChannelInTheRuntimeToo(string argument)
    {
        var refused = Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments([argument], channel: RuntimeChannel.Store));

        Assert.Contains("Direct", refused.Message, StringComparison.Ordinal);
        Assert.True(NativeSmokeRuntime.FromArguments([argument]).ConsentPreview);
    }

    // Evaluates the app project's own property groups, item groups, and ValidatePodWinChannel errors for one
    // configuration and channel. It needs no restore or SDK and understands only the condition forms the project uses.
    private sealed class AppProject
    {
        private readonly XElement root = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj")).Root!;

        internal Dictionary<string, string> Evaluate(
            string configuration, string channel, params (string Name, string Value)[] globals)
        {
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Configuration"] = configuration,
                ["PodWinChannel"] = channel,
                ["RuntimeIdentifier"] = "win-x64"
            };
            var fixedNames = new HashSet<string>(properties.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in globals)
            {
                properties[name] = value;
                fixedNames.Add(name);
            }

            foreach (var group in root.Elements("PropertyGroup").Where(group => Holds(group, properties)))
            {
                foreach (var property in group.Elements().Where(property => Holds(property, properties)))
                {
                    if (!fixedNames.Contains(property.Name.LocalName))
                        properties[property.Name.LocalName] = Expand(property.Value.Trim(), properties);
                }
            }

            return properties;
        }

        internal static string[] Defines(Dictionary<string, string> properties) =>
            properties["DefineConstants"].Split(';', StringSplitOptions.RemoveEmptyEntries);

        internal IReadOnlyList<string> RemovedCompileItems(Dictionary<string, string> properties) =>
        [
            .. root.Elements("ItemGroup")
                .Where(group => Holds(group, properties))
                .SelectMany(group => group.Elements("Compile").Where(item => Holds(item, properties)))
                .Select(item => (string?)item.Attribute("Remove"))
                .OfType<string>()
                .SelectMany(remove => remove.Split(';', StringSplitOptions.RemoveEmptyEntries))
        ];

        // The texts of the ValidatePodWinChannel errors that fire. Errors that need MSBuild's regular-expression property
        // functions (the Direct update settings) are not evaluated here.
        internal IReadOnlyList<string> ChannelErrors(Dictionary<string, string> properties) =>
        [
            .. root.Elements("Target")
                .Single(target => (string?)target.Attribute("Name") == "ValidatePodWinChannel")
                .Elements("Error")
                .Where(error => !((string?)error.Attribute("Condition") ?? "").Contains("IsValid", StringComparison.Ordinal))
                .Where(error => Holds(error, properties))
                .Select(error => (string)error.Attribute("Text")!)
        ];

        internal static bool Matches(string pattern, string relativePath)
        {
            var expression = "^" + Regex.Escape(pattern.Replace('/', '\\'))
                .Replace(@"\*\*\\", @"(?:.*\\)?", StringComparison.Ordinal)
                .Replace(@"\*\*", ".*", StringComparison.Ordinal)
                .Replace(@"\*", @"[^\\]*", StringComparison.Ordinal) + "$";
            return Regex.IsMatch(relativePath, expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static bool Holds(XElement element, Dictionary<string, string> properties) =>
            Holds((string?)element.Attribute("Condition"), properties);

        private static bool Holds(string? condition, Dictionary<string, string> properties)
        {
            if (string.IsNullOrWhiteSpace(condition))
                return true;
            var tokens = Tokenize(condition, properties);
            var position = 0;
            var result = ParseOr(tokens, ref position);
            if (position != tokens.Count)
                throw new FormatException($"Unsupported project condition: {condition}");
            return result;
        }

        private static List<(bool IsLiteral, string Text)> Tokenize(
            string condition, Dictionary<string, string> properties)
        {
            var tokens = new List<(bool IsLiteral, string Text)>();
            var index = 0;
            while (index < condition.Length)
            {
                var character = condition[index];
                if (char.IsWhiteSpace(character))
                {
                    index++;
                }
                else if (character == '\'')
                {
                    var end = condition.IndexOf('\'', index + 1);
                    if (end < 0)
                        throw new FormatException($"Unterminated literal in: {condition}");
                    tokens.Add((true, Expand(condition[(index + 1)..end], properties)));
                    index = end + 1;
                }
                else if (character is '(' or ')')
                {
                    tokens.Add((false, character.ToString()));
                    index++;
                }
                else if (condition.AsSpan(index).StartsWith("==", StringComparison.Ordinal) ||
                    condition.AsSpan(index).StartsWith("!=", StringComparison.Ordinal))
                {
                    tokens.Add((false, condition.Substring(index, 2)));
                    index += 2;
                }
                else
                {
                    var word = Regex.Match(condition[index..], "^(?:and|or)\\b").Value;
                    if (word.Length == 0)
                        throw new FormatException($"Unsupported project condition: {condition}");
                    tokens.Add((false, word));
                    index += word.Length;
                }
            }

            return tokens;
        }

        private static bool ParseOr(List<(bool IsLiteral, string Text)> tokens, ref int position)
        {
            var result = ParseAnd(tokens, ref position);
            while (position < tokens.Count && tokens[position] == (false, "or"))
            {
                position++;
                result |= ParseAnd(tokens, ref position);
            }

            return result;
        }

        private static bool ParseAnd(List<(bool IsLiteral, string Text)> tokens, ref int position)
        {
            var result = ParseComparison(tokens, ref position);
            while (position < tokens.Count && tokens[position] == (false, "and"))
            {
                position++;
                result &= ParseComparison(tokens, ref position);
            }

            return result;
        }

        private static bool ParseComparison(List<(bool IsLiteral, string Text)> tokens, ref int position)
        {
            if (tokens[position] == (false, "("))
            {
                position++;
                var inner = ParseOr(tokens, ref position);
                if (tokens[position] != (false, ")"))
                    throw new FormatException("Missing ) in a project condition.");
                position++;
                return inner;
            }

            var (leftIsLiteral, left) = tokens[position++];
            var (operatorIsLiteral, comparison) = tokens[position++];
            var (rightIsLiteral, right) = tokens[position++];
            if (!leftIsLiteral || !rightIsLiteral || operatorIsLiteral)
                throw new FormatException("Unsupported comparison in a project condition.");
            var equal = string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
            return comparison == "==" ? equal : !equal;
        }

        private static string Expand(string text, Dictionary<string, string> properties) =>
            Regex.Replace(
                text,
                @"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)",
                match => properties.TryGetValue(match.Groups["name"].Value, out var value) ? value : "");
    }
}
