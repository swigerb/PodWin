using YamlDotNet.Serialization;

namespace PodWin.Core.Tests;

public sealed class DependabotContractTests
{
    // Development lands on dev, and only dev is promoted to main. An update without a target branch would go to main.
    [Fact]
    public void EveryVersionUpdateGoesToDevOnceAWeekWithFewPullRequests()
    {
        var file = new DeserializerBuilder().Build().Deserialize<Dictionary<string, object>>(File.ReadAllText(Find()));
        var updates = ((List<object>)file["updates"]).Cast<Dictionary<object, object>>().ToArray();

        Assert.Equal(["nuget", "dotnet-sdk", "github-actions"], updates.Select(update => (string)update["package-ecosystem"]));
        Assert.All(updates, update =>
        {
            Assert.Equal("dev", update["target-branch"]);
            Assert.Equal("weekly", ((Dictionary<object, object>)update["schedule"])["interval"]);
            Assert.InRange(int.Parse((string)update["open-pull-requests-limit"], System.Globalization.CultureInfo.InvariantCulture), 1, 3);
        });
    }

    private static string Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return Path.Combine(directory.FullName, ".github", "dependabot.yml");
        throw new DirectoryNotFoundException("The repository was not found.");
    }
}
