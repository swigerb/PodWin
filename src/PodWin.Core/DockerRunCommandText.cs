using System.Collections.Immutable;
using System.Text;

namespace PodWin.Core;

/// <summary>
/// One word of a pasted command, without its quotes. <see cref="HasVariable"/> says that a shell would have replaced a part of
/// it, such as <c>$HOME</c> or <c>$(pwd)</c>. PodWin never does, so <see cref="Text"/> still has that part as it was written.
/// </summary>
internal readonly record struct DockerRunWord(string Text, bool HasVariable)
{
    // A word can be a password, so it never shows itself.
    public override string ToString() => nameof(DockerRunWord);
}

/// <summary>
/// Splits a pasted command into words the way Bash, PowerShell or the Windows command prompt would, and does nothing else: it
/// starts no shell, reads no variable and opens no file. The shell is told apart by how the lines are continued. Without such a
/// line, a backslash stays a backslash unless it stands before a character that only makes sense escaped, so that
/// <c>C:\data</c> is kept.
/// </summary>
internal sealed class DockerRunCommandText
{
    private enum Shell { Unknown, Bash, PowerShell, CommandPrompt }

    private readonly string text;
    private readonly Shell shell;
    private readonly ImmutableArray<DockerRunWord>.Builder words = ImmutableArray.CreateBuilder<DockerRunWord>();
    private readonly StringBuilder word = new();
    private int position;
    private bool inWord;
    private bool hasVariable;
    private bool inWindowsPath;
    private bool ended;

    private DockerRunCommandText(string text)
    {
        this.text = text;
        shell = Detect(text);
    }

    public static DockerRunCommandProblem Split(string text, out ImmutableArray<DockerRunWord> words)
    {
        // A text box gives a bare CR for a line break, and Windows text has CR LF.
        var reader = new DockerRunCommandText(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        var problem = reader.Read();
        words = problem == DockerRunCommandProblem.None ? reader.words.ToImmutable() : [];
        return problem;
    }

    private static Shell Detect(string text)
    {
        for (var index = 0; index < text.Length; index++)
            if (text[index] is '\\' or '`' or '^' && LineEndAfter(text, index) >= 0)
                return text[index] switch { '\\' => Shell.Bash, '`' => Shell.PowerShell, _ => Shell.CommandPrompt };
        return Shell.Unknown;
    }

    // Where the next line starts when only spaces follow this character on its line, or -1. Copied text often has such spaces.
    private static int LineEndAfter(string text, int index)
    {
        for (var next = index + 1; next < text.Length; next++)
        {
            if (text[next] == '\n')
                return next + 1;
            if (!char.IsWhiteSpace(text[next]))
                return -1;
        }
        return -1;
    }

    private char Next => position + 1 < text.Length ? text[position + 1] : '\0';

    private DockerRunCommandProblem Read()
    {
        while (position < text.Length)
        {
            var character = text[position];
            if (character == '\n')
            {
                EndWord();
                ended |= words.Count > 0;
                position++;
                continue;
            }
            if (char.IsWhiteSpace(character))
            {
                EndWord();
                position++;
                continue;
            }
            if (character is '\\' or '`' or '^' && LineEndAfter(text, position) is >= 0 and var line)
            {
                // The next line goes on with the command. Cmd and PowerShell need a space there, and people leave one everywhere.
                if (shell == Shell.CommandPrompt || position > 0 && char.IsWhiteSpace(text[position - 1]))
                    EndWord();
                position = line;
                continue;
            }
            if (character == '#' && !inWord && shell != Shell.CommandPrompt)
            {
                while (position < text.Length && text[position] != '\n')
                    position++;
                continue;
            }
            // A line that nothing continues ends the command, so more words are a second command.
            if (ended || character is ';' or '|' or '&' or '<' or '>' or '(' or ')')
                return DockerRunCommandProblem.MoreThanOneCommand;

            inWord = true;
            var problem = character switch
            {
                '\'' when shell != Shell.CommandPrompt => SingleQuoted(),
                '"' => DoubleQuoted(),
                // $'…' and $"…" are quotes of Bash that change what is in them, so the value is left for the person.
                '$' when shell is Shell.Bash or Shell.Unknown && Next is '\'' or '"' => ShellQuote(),
                '$' when shell != Shell.CommandPrompt => Variable(),
                '`' when shell is Shell.Bash or Shell.Unknown => Backticks(),
                _ => Plain(character)
            };
            if (problem != DockerRunCommandProblem.None)
                return problem;
        }
        EndWord();
        return words.Count == 0 ? DockerRunCommandProblem.Empty : DockerRunCommandProblem.None;
    }

    private DockerRunCommandProblem Plain(char character)
    {
        var escapes = character switch
        {
            '\\' => shell == Shell.Bash ? Next != '\0' : shell == Shell.Unknown && Next is '"' or '\'' or '$' or '`' or ' ' or '&' or ';' or '|' or '(' or ')' or '<' or '>' or '#' or '*',
            '`' => shell == Shell.PowerShell && Next != '\0',
            '^' => shell == Shell.CommandPrompt && Next != '\0',
            _ => false
        };
        if (character == '\\' && shell == Shell.Unknown && Next == '$' && IsPathBeforeVariable())
            escapes = false;
        // In the command prompt \" is a quote for the program, although the prompt itself knows nothing of it.
        if (character == '\\' && shell == Shell.CommandPrompt && Next == '"')
            escapes = true;
        hasVariable |= character == '~' && word.Length == 0 && shell != Shell.CommandPrompt && Next is '/' or '\\' or '\0' or ' ';
        hasVariable |= escapes && character == '`' && ChangesText(Next);
        NoteWindowsPath(character);
        word.Append(escapes ? Next : character);
        position += escapes ? 2 : 1;
        return DockerRunCommandProblem.None;
    }

    // C:\Users\$env:USERNAME is a path of Windows with a variable after its backslash. In Bash, \$ is only a dollar sign. Without
    // a line that tells the shell, a path or a variable of PowerShell decides.
    private bool IsPathBeforeVariable()
    {
        var after = text.AsSpan(position + 1);
        return inWindowsPath || word.Length > 0 && word[^1] == ':' ||
            after.StartsWith("$env:", StringComparison.OrdinalIgnoreCase) || after.StartsWith("${env:", StringComparison.OrdinalIgnoreCase);
    }

    // C:\ and C:/ begin a path of Windows. The // of an address follows more than one letter.
    private void NoteWindowsPath(char character) => inWindowsPath |= word.Length > 0 && word[^1] == ':' &&
        (character == '\\' || character == '/' && word.Length > 1 && char.IsAsciiLetter(word[^2]) &&
            (word.Length == 2 || !char.IsAsciiLetterOrDigit(word[^3])));

    // `n, `t and the like are a line break, a tab and so on in PowerShell, so the value is left for the person.
    private static bool ChangesText(char character) => character is '0' or 'a' or 'b' or 'e' or 'f' or 'n' or 'r' or 't' or 'u' or 'v';

    private DockerRunCommandProblem SingleQuoted()
    {
        for (position++; position < text.Length; position++)
        {
            if (text[position] != '\'')
            {
                NoteWindowsPath(text[position]);
                word.Append(text[position]);
            }
            else if (shell == Shell.PowerShell && Next == '\'')
            {
                word.Append('\'');
                position++;
            }
            else
            {
                position++;
                return DockerRunCommandProblem.None;
            }
        }
        return DockerRunCommandProblem.UnfinishedQuote;
    }

    private DockerRunCommandProblem DoubleQuoted()
    {
        position++;
        while (position < text.Length)
        {
            var character = text[position];
            if (character == '"')
            {
                if (shell is Shell.PowerShell or Shell.CommandPrompt && Next == '"')
                {
                    word.Append('"');
                    position += 2;
                    continue;
                }
                position++;
                return DockerRunCommandProblem.None;
            }
            var problem = DockerRunCommandProblem.None;
            if (character == '\\' && shell == Shell.Bash && Next == '\n')
                position += 2;
            else if (character == '\\' && shell == Shell.Unknown && Next == '$' && IsPathBeforeVariable())
            {
                word.Append(character);
                position++;
            }
            else if (character == '\\' && shell != Shell.PowerShell &&
                (Next == '"' || shell != Shell.CommandPrompt && Next is '$' or '`' || shell == Shell.Bash && Next == '\\') ||
                character == '`' && shell == Shell.PowerShell && Next != '\0')
            {
                hasVariable |= character == '`' && ChangesText(Next);
                word.Append(Next);
                position += 2;
            }
            else if (character == '$' && shell != Shell.CommandPrompt)
                problem = Variable();
            else if (character == '`' && shell is Shell.Bash or Shell.Unknown)
                problem = Backticks();
            else
            {
                NoteWindowsPath(character);
                word.Append(character);
                position++;
            }
            if (problem != DockerRunCommandProblem.None)
                return problem;
        }
        return DockerRunCommandProblem.UnfinishedQuote;
    }

    private DockerRunCommandProblem ShellQuote()
    {
        hasVariable = true;
        word.Append('$');
        position++;
        return DockerRunCommandProblem.None;
    }

    // Keeps $NAME, ${NAME} and $(command) as they are written, and remembers that a shell would have replaced them.
    private DockerRunCommandProblem Variable()
    {
        if (Next is '(' or '{')
        {
            var (open, close) = Next == '(' ? ('(', ')') : ('{', '}');
            var depth = 0;
            var start = position;
            for (position++; position < text.Length; position++)
            {
                if (text[position] == open)
                    depth++;
                else if (text[position] == close && --depth == 0)
                {
                    position++;
                    word.Append(text, start, position - start);
                    hasVariable = true;
                    return DockerRunCommandProblem.None;
                }
            }
            return DockerRunCommandProblem.UnfinishedQuote;
        }
        hasVariable |= char.IsAsciiLetterOrDigit(Next) || Next is '_' or '?' or '$' or '!' or '@' or '*' or '#';
        word.Append('$');
        position++;
        return DockerRunCommandProblem.None;
    }

    private DockerRunCommandProblem Backticks()
    {
        var end = text.IndexOf('`', position + 1);
        if (end < 0)
            return DockerRunCommandProblem.UnfinishedQuote;
        word.Append(text, position, end + 1 - position);
        position = end + 1;
        hasVariable = true;
        return DockerRunCommandProblem.None;
    }

    private void EndWord()
    {
        if (!inWord)
            return;
        var value = word.ToString();
        words.Add(new(value, hasVariable || shell is Shell.CommandPrompt or Shell.Unknown && HasPercentVariable(value)));
        word.Clear();
        inWord = hasVariable = inWindowsPath = false;
    }

    // %NAME%, which the command prompt replaces inside quotes too.
    private static bool HasPercentVariable(string value)
    {
        for (var start = value.IndexOf('%'); start >= 0; start = value.IndexOf('%', start + 1))
        {
            var end = value.IndexOf('%', start + 1);
            if (end < 0)
                return false;
            var name = value.AsSpan(start + 1, end - start - 1);
            if (name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.IndexOfAnyExcept(nameCharacters) < 0)
                return true;
        }
        return false;
    }

    private static readonly System.Buffers.SearchValues<char> nameCharacters =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");
}
