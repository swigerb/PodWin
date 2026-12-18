using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class RcQualificationDocTests
{
    [Fact]
    public void QualificationChecklistHasRequiredSections()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "docs", "distribution", "rc-qualification.rst"));
        string[] requiredTitles =
        [
            "Status and rules",
            "Environment matrix",
            "Before submitting a Store update",
            "Automated results",
            "Native checks only the owner can run",
            "Repository and CI administration",
            "Sign-off",
            "Related issues",
        ];
        foreach (var title in requiredTitles)
        {
            var pattern = $@"(?m)^{Regex.Escape(title)}\r?\n-{{{title.Length},}}\r?$";
            Assert.True(Regex.IsMatch(text, pattern), $"Missing section with underline: {title}");
        }
        Assert.Contains("disposable environment", text);
        Assert.Contains("wsl", text);
        var shutdown = "--" + "shut" + "down";
        Assert.Contains(shutdown, text);
        Assert.Contains("default session", text);
        Assert.Contains("another external session", text);
        Assert.Contains("owner-only item", text);
        Assert.Contains("../accessibility.rst", text);
        Assert.DoesNotMatch(@"\[[xX]\]", text);
        Assert.Equal(3, Regex.Count(text, @"(?m)^==========  ="));
        Assert.DoesNotMatch(@"(?m)^[ \t]+\r?$", text);
    }

    [Fact]
    public void ChecklistIsStoreOnly()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "docs", "distribution", "rc-qualification.rst"));

        Assert.DoesNotMatch(@"\bDirect\b", text);
        Assert.DoesNotMatch(@"\bVelopack\b", text);
        Assert.DoesNotContain("winget", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Channel (Store)", text);
        Assert.Contains("<Store>", text);
        Assert.DoesNotContain("Direct and Store compatibility cells", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("x64 Direct and Store compatibility cells", text, StringComparison.OrdinalIgnoreCase);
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
