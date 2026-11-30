using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class McpTransportSourceContractTests
{
    [Fact]
    public void SourceTreeStripsCommentsAndEveryCSharpLiteralForm()
    {
        var source = """"
            // line marker
            /* block marker */
            var regular = "regular marker";
            var escaped = "escaped \" marker";
            var verbatim = @"verbatim "" marker";
            var interpolated = $"interpolated {Method("nested marker")} marker";
            var verbatimInterpolated = $@"interpolated {Method(@"nested verbatim marker")} marker";
            var character = 'm';
            var raw = """raw marker""";
            var live = 42;
            """";

        var code = SourceTree.StripCommentsAndLiterals(source);

        Assert.DoesNotContain("marker", code, StringComparison.Ordinal);
        Assert.DoesNotContain("'m'", code, StringComparison.Ordinal);
        Assert.Contains("var live = 42;", code, StringComparison.Ordinal);
        Assert.Equal(
            source.Count(character => character is '\r' or '\n'),
            code.Count(character => character is '\r' or '\n'));
    }

    [Fact]
    public void SourceTreeDoesNotReadAnAllQuoteVerbatimStringAsRaw()
    {
        var source = "var quote = @\"\"\"\";\nvar live = 42;";

        var code = SourceTree.StripCommentsAndLiterals(source);

        Assert.Contains("var live = 42;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceTreeDoesNotScanPreprocessorDirectivesAsCharacterLiterals()
    {
        var source = "#region O'Brien\nvar live = 42;\n#endregion";

        var code = SourceTree.StripCommentsAndLiterals(source);

        Assert.Contains("#region O'Brien", code, StringComparison.Ordinal);
        Assert.Contains("var live = 42;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ListenerPassesTheTokensDefaultOwnerToItsSecurityDescriptor()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.McpServer\NamedPipeMcpTransport.cs");
        var method = MethodBody(source, "public static NamedPipeServerStream CreateListener");
        var assignments = Regex.Matches(
            method,
            @"\bowner\s*(?:\?\?=|\+=|-=|\*=|/=|%=|&=|\|=|\^=|<<=|>>=|=(?!=|>))",
            RegexOptions.CultureInvariant);

        Assert.Matches(@"\bvar\s+owner\s*=\s*identity\.Owner\b", method);
        Assert.Matches(@"\bvar\s+user\s*=\s*identity\.User\b", method);
        Assert.Single(assignments);
        Assert.Equal(2, Regex.Count(method, @"\bowner\b", RegexOptions.CultureInvariant));
        Assert.Equal(["owner", "user"], InvocationArguments(method, "ListenerSecurityDescriptor"));
    }

    [Fact]
    public void HostValidatesTheConnectedClientAsAnUnconditionalLoopStatement()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.App\AgentSandboxes\AgentMcpHost.cs");
        var method = MethodBody(source, "private async Task ServeAsync");
        var loop = BlockBody(method, "while");
        var statements = DirectStatements(loop);
        var wait = statements.FindIndex(statement =>
            Normalize(statement).StartsWith("awaitpipe.WaitForConnectionAsync(", StringComparison.Ordinal));
        var validate = statements.FindIndex(statement =>
            Normalize(statement) == "NamedPipeMcpTransport.ValidateClient(pipe);");
        var run = statements.FindIndex(statement =>
            Normalize(statement).StartsWith("awaitSandboxMcpServer.RunAsync(", StringComparison.Ordinal));

        Assert.True(wait >= 0, "ServeAsync must wait for a connection as a direct loop statement.");
        Assert.True(validate > wait, "ServeAsync must unconditionally validate the connected peer after waiting.");
        Assert.True(run > validate, "ServeAsync must validate the peer before starting MCP.");
    }

    [Fact]
    public void DemandPeerBuildsTheExpectedIdentityFromCurrentAndConfiguredValues()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.McpServer\NamedPipeMcpTransport.cs");
        var method = MethodBody(source, "private static void DemandPeer");

        Assert.Equal(
        [
            "ownIdentity.User?.Value",
            "Elevation(ownToken)",
            "endpoint?.AppProcessId",
            "endpointisnull?null:Path.GetFullPath(endpoint.AppExecutable)"
        ], InvocationArguments(method, "McpPeerIdentity.Expected").Select(Normalize));
    }

    [Fact]
    public void DemandPeerBuildsTheActualIdentityFromClientProcessFacts()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.McpServer\NamedPipeMcpTransport.cs");
        var method = MethodBody(source, "private static void DemandPeer");

        Assert.Equal(
        [
            "endpointisnull?null:peer.Id",
            "peerIdentity.User?.Value",
            "Elevation(peerToken)",
            "endpointisnull?null:peer.MainModule?.FileName"
        ], InvocationArguments(method, "McpPeerIdentity.FromClient").Select(Normalize));
    }

    [Fact]
    public void DemandPeerPassesTheExpectedAndActualIdentitiesUnmodifiedToTheMatcher()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.McpServer\NamedPipeMcpTransport.cs");
        var method = MethodBody(source, "private static void DemandPeer");

        Assert.Equal(
            ["expected", "actual"],
            InvocationArguments(method, "PeerMatches").Select(Normalize));
        Assert.Equal(2, Regex.Count(method, @"\bexpected\b", RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(method, @"\bactual\b", RegexOptions.CultureInvariant));
        Assert.Contains("throw new McpPeerMismatchException(match);", method);
        var statements = DirectStatements(method);
        Assert.True(statements.Any(statement =>
            Normalize(statement) ==
            "if(match!=McpPeerMatchReason.Match)thrownewMcpPeerMismatchException(match);"),
            "DemandPeer must throw unconditionally for every peer identity mismatch.");
    }

    private static string MethodBody(string source, string signatureStart)
    {
        var start = source.IndexOf(signatureStart, StringComparison.Ordinal);
        Assert.True(start >= 0, signatureStart);
        return BlockBody(source[start..], signatureStart);
    }

    private static string BlockBody(string source, string label)
    {
        var header = source.IndexOf(label, StringComparison.Ordinal);
        Assert.True(header >= 0, label);
        var brace = source.IndexOf('{', header + label.Length);
        Assert.True(brace >= 0, label);
        var depth = 0;
        for (var index = brace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[(brace + 1)..index];
        }
        throw new InvalidOperationException($"Unterminated block: {label}");
    }

    private static List<string> DirectStatements(string body)
    {
        var statements = new List<string>();
        var start = 0;
        var parentheses = 0;
        var brackets = 0;
        var braces = 0;
        for (var index = 0; index < body.Length; index++)
        {
            switch (body[index])
            {
                case '(':
                    parentheses++;
                    break;
                case ')':
                    parentheses--;
                    break;
                case '[':
                    brackets++;
                    break;
                case ']':
                    brackets--;
                    break;
                case '{':
                    braces++;
                    break;
                case '}':
                    braces--;
                    break;
                case ';' when parentheses == 0 && brackets == 0 && braces == 0:
                    var statement = body[start..(index + 1)].Trim();
                    if (statement.Length > 0)
                        statements.Add(statement);
                    start = index + 1;
                    break;
            }
        }
        return statements;
    }

    private static string[] InvocationArguments(string source, string invocation)
    {
        var matches = Regex.Matches(
            source,
            $@"\b{Regex.Escape(invocation)}\s*\(",
            RegexOptions.CultureInvariant);
        Assert.Single(matches);
        var open = source.IndexOf('(', matches[0].Index);
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '(')
                depth++;
            else if (source[index] == ')' && --depth == 0)
                return SplitArguments(source[(open + 1)..index]);
        }
        throw new InvalidOperationException($"Unterminated invocation: {invocation}");
    }

    private static string[] SplitArguments(string arguments)
    {
        var result = new List<string>();
        var start = 0;
        var parentheses = 0;
        var brackets = 0;
        var braces = 0;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case '(':
                    parentheses++;
                    break;
                case ')':
                    parentheses--;
                    break;
                case '[':
                    brackets++;
                    break;
                case ']':
                    brackets--;
                    break;
                case '{':
                    braces++;
                    break;
                case '}':
                    braces--;
                    break;
                case ',' when parentheses == 0 && brackets == 0 && braces == 0:
                    result.Add(arguments[start..index].Trim());
                    start = index + 1;
                    break;
            }
        }
        result.Add(arguments[start..].Trim());
        return [.. result];
    }

    private static string Normalize(string value) =>
        Regex.Replace(value, @"\s+", string.Empty, RegexOptions.CultureInvariant);
}
