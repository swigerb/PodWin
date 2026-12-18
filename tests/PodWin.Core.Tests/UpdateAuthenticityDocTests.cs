using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class UpdateAuthenticityDocTests
{
    [Fact]
    public void SignedControlMutantsAreRejectedAcrossLineWrapping()
    {
        var raw = File.ReadAllText(Path.Combine(Root(), "docs", "distribution", "update-authenticity.rst"));
        AssertSignedControl(raw);

        AssertMutantRejected(
            "unsigned control",
            raw.Replace(
                "The signed\r\n  whole-package manifest is the package authorization and authenticity control",
                "The unsigned\r\n  whole-package manifest is the package authorization and authenticity control",
                StringComparison.Ordinal));
        AssertMutantRejected(
            "missing control",
            raw.Replace(
                "The signed\r\n  whole-package manifest is the package authorization and authenticity control",
                "The package is downloaded without an authenticity control",
                StringComparison.Ordinal));
        AssertMutantRejected(
            "gate claim",
            raw.Replace(
                "Authenticode signing of Direct executables is out of scope.",
                "Authenticode signing of Direct executables is a release gate.",
                StringComparison.Ordinal));
    }

    [Fact]
    public void DecisionRecordPinsApprovedDirectionAndOpenTrustDecisions()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "docs", "distribution", "update-authenticity.rst"));
        AssertSignedControl(text);
        Assert.Contains("Status: APPROVED DIRECTION.", text);
        Assert.Contains("VelopackUpdateBackend", text);
        Assert.Contains("Option A: signed whole-package metadata with a pinned trust root", text);
        Assert.Contains("signed whole-package manifest", text);
        Assert.Contains("Authenticode signing of Direct executables is out of scope", text);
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

    private static void AssertSignedControl(string text)
    {
        string flat = Regex.Replace(text, @"\s+", " ");
        Assert.Contains(
            "The signed whole-package manifest is the package authorization and authenticity control for Direct updates.",
            flat,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Authenticode signing of Direct executables is a release gate",
            flat,
            StringComparison.Ordinal);
    }

    private static void AssertMutantRejected(string name, string mutant)
    {
        try
        {
            AssertSignedControl(mutant);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return;
        }
        Assert.Fail($"{name} mutant was accepted.");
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
