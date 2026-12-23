using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// The tests that look for what the harness does must not find what a comment says: a check that is commented out with # does
// nothing, and a test that matches the raw text still passes.
public sealed class HarnessCommentStripperTests
{
    [Fact]
    public void ALineCommentIsBlankedAndTheLinesStayWhereTheyWere()
    {
        var script = "Do-Thing 'a' # not this\r\nNext-Thing\r\n# whole line\r\nLast";

        var code = HarnessSource.StripComments(script);

        Assert.Equal(script.Length, code.Length);
        var lines = code.Split("\r\n");
        Assert.Equal(["Do-Thing 'a'", "Next-Thing", "", "Last"], lines.Select(line => line.TrimEnd()));
        Assert.Equal(script.IndexOf('\n', StringComparison.Ordinal), code.IndexOf('\n', StringComparison.Ordinal));
    }

    [Fact]
    public void AHashInsideAStringIsTextAndNotAComment()
    {
        var script = "$a = '#32770' # gone\n$b = \"x # y\" # gone\n$c = ('#{0:X2}' -f 1) # gone\n";

        var code = HarnessSource.StripComments(script);

        Assert.Equal(["$a = '#32770'", "$b = \"x # y\"", "$c = ('#{0:X2}' -f 1)", ""], code.Split('\n').Select(line => line.TrimEnd()));
    }

    [Fact]
    public void AQuoteThatIsEscapedDoesNotEndItsString()
    {
        var script = "$a = 'it''s # kept' # gone\n$b = \"say `\" # kept\" # gone\n$c = \"a \"\" # kept\" # gone\nWrite-Host `# kept\n";

        var code = HarnessSource.StripComments(script);

        Assert.Equal(
            ["$a = 'it''s # kept'", "$b = \"say `\" # kept\"", "$c = \"a \"\" # kept\"", "Write-Host `# kept", ""],
            code.Split('\n').Select(line => line.TrimEnd()));
    }

    [Fact]
    public void ASubexpressionInAStringHoldsCodeWithStringsOfItsOwn()
    {
        var script = "$a = \"x $(Get-Y \"b # kept\" 'c # kept') z # kept\" # gone\n$d = 1 # gone\n";

        var code = HarnessSource.StripComments(script);

        Assert.Equal(
            ["$a = \"x $(Get-Y \"b # kept\" 'c # kept') z # kept\"", "$d = 1", ""],
            code.Split('\n').Select(line => line.TrimEnd()));
    }

    [Fact]
    public void AHereStringIsKeptWholeAndABlockCommentIsBlankedWithItsLineBreaks()
    {
        var script = "Add-Type @'\n// # kept\n# kept\n'@\nNext <# one\n two #> More # gone\nLast\n";

        var code = HarnessSource.StripComments(script);

        Assert.Equal(script.Length, code.Length);
        Assert.Equal(
            ["Add-Type @'", "// # kept", "# kept", "'@", "Next", "More", "Last", ""],
            code.Split('\n').Select(line => line.Trim()));
    }

    // The case that the review found: a check that is commented out stays in the text, and a test that searched the raw
    // text kept passing.
    [Fact]
    public void ACheckThatIsCommentedOutIsNotFound()
    {
        var script = "function Assert-VolumesJourney {\n" +
            "    # Assert-FilterCountAnnouncedOnce 'VolumesSearch' 'no-such-volume' 'VolumesInventoryCount'\n" +
            "    Assert-Other\n" +
            "    <# Assert-Third #>\n" +
            "    Assert-FilterCountAnnouncedOnce 'VolumesSearch' 'x' 'VolumesInventoryCount' # Assert-Fourth\n" +
            "}\n";

        var code = HarnessSource.StripComments(script);

        Assert.Single(Regex.Matches(code, "Assert-FilterCountAnnouncedOnce"));
        Assert.Contains("Assert-Other", code, StringComparison.Ordinal);
        Assert.DoesNotContain("no-such-volume", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-Third", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-Fourth", code, StringComparison.Ordinal);
    }

    // Nothing but comments changes in the harness. The block that opens it goes, and every other change starts at a # and
    // takes the rest of its line. Code that a string swallowed, or a # inside a string that was taken for a comment, would
    // show here as a change that doesn't start at a comment, or as a function line that changed.
    [Fact]
    public void StrippingTheHarnessChangesOnlyItsComments()
    {
        var raw = HarnessSource.ReadOutput();

        var code = HarnessSource.StripComments(raw);

        Assert.Equal(raw.Length, code.Length);
        var headerEnd = raw.IndexOf("#>", StringComparison.Ordinal) + 2;
        Assert.True(raw.StartsWith("<#", StringComparison.Ordinal) && headerEnd > 2);
        Assert.True(code[..headerEnd].All(character => character is ' ' or '\r' or '\n'));
        var changes = 0;
        for (var index = headerEnd; index < raw.Length; index++)
        {
            if (code[index] == raw[index])
                continue;
            if (raw[index] != '#')
                Assert.Fail($"Line {LineOf(raw, index)} lost something that is not a comment.");
            changes++;
            for (; index < raw.Length && raw[index] is not ('\r' or '\n'); index++)
                if (code[index] != ' ')
                    Assert.Fail($"Line {LineOf(raw, index)} kept a part of its comment.");
        }
        Assert.True(changes > 100, $"Only {changes} comments were found in the harness.");
        var rawLines = raw.Split('\n');
        var codeLines = code.Split('\n');
        for (var number = 0; number < rawLines.Length; number++)
            if (rawLines[number].StartsWith("function ", StringComparison.Ordinal))
                Assert.Equal(rawLines[number], codeLines[number]);
        Assert.DoesNotContain(".SYNOPSIS", code, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^function Assert-VolumesJourney \{", code);
    }

    // The tests of what the harness does read it through ReadOutputCode. A version of it that gave back the text with its
    // comments passed every test above, because they call StripComments themselves, and every check that matched raw text
    // went on finding a call that was commented out.
    [Fact]
    public void TheBuiltHarnessIsReadWithoutItsComments()
    {
        var raw = HarnessSource.ReadOutput();
        Assert.Contains(".SYNOPSIS", raw, StringComparison.Ordinal);

        var code = HarnessSource.ReadOutputCode();

        Assert.NotEqual(raw, code);
        Assert.Equal(HarnessSource.StripComments(raw), code);
        Assert.DoesNotContain(".SYNOPSIS", code, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^function Assert-VolumesJourney \{", code);
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;
}
