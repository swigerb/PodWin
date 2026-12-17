namespace PodWin.Core.Tests;

public sealed class UpdateAuthenticityDocTests
{
    [Fact]
    public void DecisionRecordPinsApprovedDirectionAndOpenTrustDecisions()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "docs", "distribution", "update-authenticity.rst"));
        Assert.Contains("Status: APPROVED DIRECTION.", text);
        Assert.Contains("VelopackUpdateBackend", text);
        Assert.Contains("Option A: signed whole-package metadata with a pinned trust root", text);
        Assert.Contains("signed whole-package manifest", text);
        Assert.Contains("Authenticode signing of Direct executables is out of scope", text);
        Assert.Contains("The signed", text);
        Assert.Contains("package authorization and authenticity control", text);
        Assert.Contains("for Direct updates", text);
        Assert.DoesNotContain("Authenticode is defense in depth", text);
        Assert.Contains("Deltas are disabled initially", text);
        Assert.Contains("MaximumDeltasBeforeFallback = -1", text);
        Assert.Contains("``--delta None``", text);
        Assert.Contains("No public feed before authentication", text);
        Assert.Contains("D5a", text);
        Assert.Contains("D5b", text);
        Assert.Contains("A. Signed whole-package metadata with a pinned trust root", text);
        Assert.Contains("E. Defer the public self-updater", text);
        Assert.DoesNotContain("Status: PROPOSED.", text);
        Assert.DoesNotContain("Paste the completed block", text);
    }

    private static string Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }
}
