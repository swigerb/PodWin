namespace PodWin.Core.Tests;

internal static class SourceTree
{
    public static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("PodWin.slnx was not found above the test output.");
    }

    public static string Read(string relativePath) => File.ReadAllText(Path.Combine(Root(), relativePath));

    public static string ReadCode(string relativePath) => StripCommentsAndLiterals(Read(relativePath));

    // keepInterpolatedCode retains the executable expressions inside interpolation holes
    // ($"{expr}"), which are code and must stay visible to source guards.
    public static string StripCommentsAndLiterals(string source, bool keepInterpolatedCode = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        var code = source.ToCharArray();
        var index = 0;
        while (index < source.Length)
        {
            if (IsPreprocessorDirectiveStart(source, index))
            {
                while (index < source.Length && source[index] is not ('\r' or '\n'))
                    index++;
                continue;
            }
            if (index + 1 < source.Length &&
                source[index] == '/' && source[index + 1] == '/')
            {
                var end = index + 2;
                while (end < source.Length && source[end] is not ('\r' or '\n'))
                    end++;
                Blank(code, index, end);
                index = end;
                continue;
            }
            if (index + 1 < source.Length &&
                source[index] == '/' && source[index + 1] == '*')
            {
                var end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                end = end < 0 ? source.Length : end + 2;
                Blank(code, index, end);
                index = end;
                continue;
            }
            List<(int Start, int End)>? holes = keepInterpolatedCode ? [] : null;
            if (TryScanString(source, index, out var stringEnd, holes))
            {
                Blank(code, index, stringEnd);
                foreach (var (holeStart, holeEnd) in holes ?? [])
                {
                    string inner = StripCommentsAndLiterals(
                        source[holeStart..holeEnd], keepInterpolatedCode: true);
                    for (var offset = 0; offset < inner.Length; offset++)
                        code[holeStart + offset] = inner[offset];
                }
                index = stringEnd;
                continue;
            }
            if (source[index] == '\'')
            {
                var end = ScanCharacter(source, index);
                Blank(code, index, end);
                index = end;
                continue;
            }
            index++;
        }
        return new(code);
    }

    private static bool TryScanString(
        string source, int start, out int end, List<(int Start, int End)>? holes = null)
    {
        var cursor = start;
        var interpolated = false;
        var verbatim = false;
        var dollars = 0;

        if (source[cursor] == '@')
        {
            cursor++;
            if (cursor < source.Length && source[cursor] == '$')
            {
                interpolated = true;
                dollars = 1;
                cursor++;
            }
        }
        else if (source[cursor] == '$')
        {
            interpolated = true;
            while (cursor < source.Length && source[cursor] == '$')
            {
                dollars++;
                cursor++;
            }
            if (cursor < source.Length && source[cursor] == '@')
            {
                verbatim = true;
                cursor++;
            }
        }

        if (cursor >= source.Length || source[cursor] != '"')
        {
            end = start;
            return false;
        }

        verbatim |= start < cursor && source[start] == '@';
        var delimiterLength = 0;
        while (cursor + delimiterLength < source.Length &&
               source[cursor + delimiterLength] == '"')
            delimiterLength++;
        if (!verbatim && delimiterLength >= 3)
        {
            end = ScanRawString(
                source, cursor + delimiterLength, delimiterLength, interpolated ? dollars : 0, holes);
            return true;
        }

        var index = cursor + 1;
        while (index < source.Length)
        {
            if (!verbatim && source[index] == '\\')
            {
                index = Math.Min(source.Length, index + 2);
                continue;
            }
            if (source[index] == '"')
            {
                if (verbatim && index + 1 < source.Length && source[index + 1] == '"')
                {
                    index += 2;
                    continue;
                }
                end = index + 1;
                return true;
            }
            if (interpolated && source[index] == '{')
            {
                if (index + 1 < source.Length && source[index + 1] == '{')
                {
                    index += 2;
                    continue;
                }
                var holeEnd = ScanInterpolationHole(source, index + 1);
                holes?.Add((index + 1, Math.Max(index + 1, holeEnd - 1)));
                index = holeEnd;
                continue;
            }
            if (interpolated && source[index] == '}' &&
                index + 1 < source.Length && source[index + 1] == '}')
            {
                index += 2;
                continue;
            }
            index++;
        }
        end = source.Length;
        return true;
    }

    private static int ScanInterpolationHole(string source, int start)
    {
        var depth = 1;
        var index = start;
        while (index < source.Length)
        {
            if (index + 1 < source.Length &&
                source[index] == '/' && source[index + 1] == '/')
            {
                index += 2;
                while (index < source.Length && source[index] is not ('\r' or '\n'))
                    index++;
                continue;
            }
            if (index + 1 < source.Length &&
                source[index] == '/' && source[index + 1] == '*')
            {
                var end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? source.Length : end + 2;
                continue;
            }
            if (TryScanString(source, index, out var stringEnd))
            {
                index = stringEnd;
                continue;
            }
            if (source[index] == '\'')
            {
                index = ScanCharacter(source, index);
                continue;
            }
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return index + 1;
            index++;
        }
        return source.Length;
    }

    private static int ScanCharacter(string source, int start)
    {
        var index = start + 1;
        while (index < source.Length)
        {
            if (source[index] == '\\')
            {
                index = Math.Min(source.Length, index + 2);
                continue;
            }
            if (source[index] == '\'')
                return index + 1;
            index++;
        }
        return source.Length;
    }

    private static int ScanRawString(
        string source, int start, int delimiterLength, int interpolationDepth,
        List<(int Start, int End)>? holes)
    {
        var index = start;
        while (index < source.Length)
        {
            if (interpolationDepth > 0 && source[index] == '{')
            {
                var braces = 0;
                while (index + braces < source.Length && source[index + braces] == '{')
                    braces++;
                index += braces;
                if (braces >= interpolationDepth)
                {
                    var holeEnd = ScanInterpolationHole(source, index);
                    holes?.Add((index, Math.Max(index, holeEnd - 1)));
                    index = holeEnd;
                }
                continue;
            }
            if (source[index] != '"')
            {
                index++;
                continue;
            }
            var run = 0;
            while (index + run < source.Length && source[index + run] == '"')
                run++;
            if (run >= delimiterLength)
                return index + run;
            index += run;
        }
        return source.Length;
    }

    private static bool IsPreprocessorDirectiveStart(string source, int index)
    {
        if (source[index] != '#')
            return false;
        for (var cursor = index - 1; cursor >= 0 && source[cursor] is not ('\r' or '\n'); cursor--)
            if (!char.IsWhiteSpace(source[cursor]))
                return false;
        return true;
    }

    private static void Blank(char[] destination, int start, int end)
    {
        for (var index = start; index < end; index++)
            if (destination[index] is not ('\r' or '\n'))
                destination[index] = ' ';
    }
}
