using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DistributionConsentTextTests
{
    private const string windowsAllowsStartup =
        "If Windows allows it, PodWin will start each time you sign in";

    private static ConsentContent DirectDownload() =>
        DistributionConsentText.DirectDownload(LocalizationTests.English, "1.2.3");

    private static ConsentContent DirectRestart(RuntimeSession? owned) =>
        DistributionConsentText.DirectRestart(LocalizationTests.English, "1.2.3", owned);

    private static ConsentContent DirectStartup() =>
        DistributionConsentText.DirectStartup(LocalizationTests.English, "\"C:\\PodWin.exe\" --startup");

    private static ConsentContent StoreStartup() =>
        DistributionConsentText.StoreStartup(LocalizationTests.English);

    private static IEnumerable<ConsentContent> AllContents()
    {
        yield return DirectDownload();
        yield return DirectRestart(null);
        yield return DirectRestart(new RuntimeSession(70, "PodWin"));
        yield return DirectStartup();
        yield return StoreStartup();
    }

    [Fact]
    public void DirectDownloadUsesExactEnglishWording()
    {
        var content = DirectDownload();

        Assert.Equal("Download PodWin 1.2.3?", content.Title);
        Assert.Equal(3, content.Fields.Length);
        Assert.Equal("Channel", content.Fields[0].Label);
        Assert.Equal("Direct", content.Fields[0].Value);
        Assert.Equal("Source / Effect", content.Fields[1].Label);
        Assert.Equal("GitHub Releases", content.Fields[1].Value);
        Assert.Equal("Impact", content.Fields[2].Label);
        Assert.Equal(
            "Downloads the update from GitHub Releases without installing it or restarting PodWin.",
            content.Fields[2].Value);
        Assert.Equal(
            "Download this stable release from GitHub Releases? GitHub receives the request and your network address. No account or token is sent. Downloading does not install or restart PodWin.",
            content.Explanation);
        Assert.Equal("Download", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void DirectRestartWithoutOwnedSessionUsesExactEnglishWording()
    {
        var content = DirectRestart(null);

        Assert.Equal("Restart and apply PodWin 1.2.3?", content.Title);
        Assert.Equal("Channel", content.Fields[0].Label);
        Assert.Equal("Direct", content.Fields[0].Value);
        Assert.Equal("Source / Effect", content.Fields[1].Label);
        Assert.Equal("Restarts PodWin", content.Fields[1].Value);
        Assert.Equal("Impact", content.Fields[2].Label);
        Assert.Equal(
            "Closes PodWin now, applies the downloaded update, and restarts PodWin.",
            content.Fields[2].Value);
        Assert.Equal(
            "No PodWin-owned session is held. External WSLc sessions will not be stopped." +
            "\n\nPodWin will close, apply the downloaded update, and restart. This is not a container-by-container graceful shutdown.",
            content.Explanation);
        Assert.Equal("Restart and apply", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void DirectRestartWithOwnedSessionUsesFormattedEnglishWording()
    {
        var content = DirectRestart(new RuntimeSession(70, "PodWin"));

        Assert.Equal("Restart and apply PodWin 1.2.3?", content.Title);
        Assert.Equal("Direct", content.Fields[0].Value);
        Assert.Equal(
            "Closes PodWin, terminates its owned session 'PodWin', applies the update, and restarts PodWin.",
            content.Fields[2].Value);
        Assert.Equal(
            "The PodWin-owned session 'PodWin' (ID 70) and its workloads will be terminated before exit. " +
            "Disks are retained. External sessions will not be stopped." +
            "\n\nPodWin will close, apply the downloaded update, and restart. This is not a container-by-container graceful shutdown.",
            content.Explanation);
        Assert.Equal("Restart and apply", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void DirectRestartExplanationAppendsTheSharedRestartMessage()
    {
        var restartMessage = LocalizationTests.English.GetString("ShellUpdateRestartMessage");

        Assert.Equal(
            LocalizationTests.English.GetString("ShellUpdateRestartNoOwned") + "\n\n" + restartMessage,
            DirectRestart(null).Explanation);
        Assert.EndsWith("\n\n" + restartMessage, DirectRestart(new RuntimeSession(70, "PodWin")).Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void DirectStartupUsesExactEnglishWordingAndConditionalExplanation()
    {
        var content = DirectStartup();

        Assert.Equal("Register PodWin to start at sign-in?", content.Title);
        Assert.Equal("Channel", content.Fields[0].Label);
        Assert.Equal("Direct", content.Fields[0].Value);
        Assert.Equal("Source / Effect", content.Fields[1].Label);
        Assert.Equal("Windows Run key", content.Fields[1].Value);
        Assert.Equal("Impact", content.Fields[2].Label);
        Assert.Equal(
            "Registers the displayed command in your Windows Run key if Windows allows startup.",
            content.Fields[2].Value);
        Assert.Equal("Command", content.Fields[3].Label);
        Assert.Equal("\"C:\\PodWin.exe\" --startup", content.Fields[3].Value);
        Assert.True(content.Fields[3].Monospace);
        Assert.Equal(
            "Allow PodWin to register the displayed command in your Windows Run key." +
            "\n\nIf Windows allows it, PodWin will start each time you sign in, just as if you opened it yourself. " +
            "This does not connect to a container environment. You can turn it off here or in Windows Settings > Apps > Startup or " +
            "Task Manager > Startup apps. Existing Windows restrictions will not be overridden.",
            content.Explanation);
        Assert.DoesNotContain("\"C:\\PodWin.exe\" --startup", content.Explanation);
        Assert.Equal("Start at sign-in", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void StoreStartupUsesExactEnglishWordingAndConditionalExplanation()
    {
        var content = StoreStartup();

        Assert.Equal("Start PodWin when you sign in to Windows?", content.Title);
        Assert.Equal("Channel", content.Fields[0].Label);
        Assert.Equal("Microsoft Store", content.Fields[0].Value);
        Assert.Equal("Source / Effect", content.Fields[1].Label);
        Assert.Equal("Windows startup task", content.Fields[1].Value);
        Assert.Equal("Impact", content.Fields[2].Label);
        Assert.Equal("Asks Windows to start PodWin when you sign in.", content.Fields[2].Value);
        Assert.Equal(
            "If Windows allows it, PodWin will start each time you sign in, just as if you had opened it yourself. " +
            "You can turn this off here, in Settings > Apps > Startup, or on the Startup apps tab in Task Manager.",
            content.Explanation);
        Assert.Equal("Start at sign-in", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
    }

    [Fact]
    public void StartupExplanationsUseTheConditionalWordingNotTheUnconditionalSentence()
    {
        foreach (var content in new[] { DirectStartup(), StoreStartup() })
        {
            Assert.Contains(windowsAllowsStartup, content.Explanation, StringComparison.Ordinal);
            Assert.False(content.Explanation.StartsWith("PodWin will start", StringComparison.Ordinal));
            Assert.DoesNotContain("\nPodWin will start each time", content.Explanation, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void StartupTitlesDifferBetweenChannels()
    {
        Assert.NotEqual(DirectStartup().Title, StoreStartup().Title);
    }

    [Fact]
    public void ChannelValuesIdentifyOnlyTheDistributionChannel()
    {
        var channels = new[]
        {
            DirectDownload().Fields[0].Value,
            DirectRestart(null).Fields[0].Value,
            DirectStartup().Fields[0].Value,
            StoreStartup().Fields[0].Value,
        };

        Assert.Equal(["Direct", "Direct", "Direct", "Microsoft Store"], channels);
        Assert.All(channels, channel => Assert.DoesNotContain("·", channel, StringComparison.Ordinal));
    }

    [Fact]
    public void NoExplanationLineHasLeadingOrTrailingWhitespace()
    {
        foreach (var content in AllContents())
        {
            foreach (var line in content.Explanation.Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                Assert.Equal(trimmed.Trim(), trimmed);
            }
        }
    }

    [Fact]
    public void EverySummaryIsOneSentenceAndDiffersFromTheExplanation()
    {
        foreach (var content in AllContents())
        {
            var summary = content.Fields[2].Value;

            Assert.False(string.IsNullOrWhiteSpace(summary));
            Assert.EndsWith(".", summary, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", summary, StringComparison.Ordinal);
            Assert.DoesNotContain(". ", summary, StringComparison.Ordinal);
            Assert.NotEqual(content.Explanation, summary);
        }
    }
}
