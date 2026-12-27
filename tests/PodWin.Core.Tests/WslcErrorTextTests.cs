using System.Collections.Immutable;

namespace PodWin.Core.Tests;

public sealed class WslcErrorTextTests
{
    private const string secret = "s3cr3t value; with, marks";

    private static OrdinaryNativeCreateSpec Spec() => new(
        "registry.example:5000/team/app:1.2", "run-360", ["sh", "--api", "hunter2"], ImmutableArray<OrdinaryRunPort>.Empty)
    {
        Environment = [new("DB", new(secret), true), new("MODE", new("1"), false), new("EMPTY", RunSecretText.Empty, false)],
        Mounts =
        [
            new(OrdinaryRunMountKind.WindowsFolder, @"C:\Users\Dana Lee\My project", "/temp", true),
            new(OrdinaryRunMountKind.Volume, "pgdata", "/data", false)
        ]
    };

    // What the person needs to understand the failure stays.
    [Theory]
    [InlineData("Conflict. The container name \"/run-360\" is already in use by container \"0123456789ab0123456789ab0123456789ab0123456789ab0123456789ab0123\".",
        "Conflict. The container name \"/run-360\" is already in use by container \"0123456789ab0123456789ab0123456789ab0123456789ab0123456789ab0123\".")]
    [InlineData("The container name 'run-360' is already in use.\r\nError code: ERROR_ALREADY_EXISTS",
        "The container name 'run-360' is already in use. Error code: ERROR_ALREADY_EXISTS")]
    [InlineData("driver failed: Bind for 127.0.0.1:8080 failed: port is already allocated",
        "driver failed: Bind for 127.0.0.1:8080 failed: port is already allocated")]
    [InlineData("manifest for registry.example:5000/team/app:1.2 not found: 0x80070002",
        "manifest for registry.example:5000/team/app:1.2 not found: 0x80070002")]
    [InlineData(@"bind source path does not exist: D:\My project\a b", @"bind source path does not exist: D:\My project\a b")]
    [InlineData("open /var/lib/x/config.json: no such file", "open /var/lib/x/config.json: no such file")]
    [InlineData("cannot mount /temp in session 0f8fad5b-d9cb-469f-a165-70867728950e: HRESULT=0x80070005",
        "cannot mount /temp in session 0f8fad5b-d9cb-469f-a165-70867728950e: HRESULT=0x80070005")]
    [InlineData("app@sha256:0123456789ab0123456789ab0123456789ab0123456789ab0123456789ab0123 is missing",
        "app@sha256:0123456789ab0123456789ab0123456789ab0123456789ab0123456789ab0123 is missing")]
    [InlineData("manifest for registry.example/team/token-service:1.2 not found", "manifest for registry.example/team/token-service:1.2 not found")]
    [InlineData("open /run/secrets/token: no such file", "open /run/secrets/token: no such file")]
    [InlineData("https://auth.docker.example/token: 401", "https://auth.docker.example/token: 401")]
    [InlineData(@"mkdir D:\secrets: Access is denied.", @"mkdir D:\secrets: Access is denied.")]
    [InlineData("pull docker://localhost:5000/app@sha256:0123456789ab failed", "pull docker://localhost:5000/app@sha256:0123456789ab failed")]
    [InlineData(@"open C:\Users\Public\x: denied", @"open C:\Users\Public\x: denied")]
    public void TheReasonStays(string text, string expected) => Assert.Equal(expected, WslcErrorText.For(Spec()).Clean(text));

    [Theory]
    [InlineData("invalid line: DB=" + secret, "invalid line: DB=[hidden]")]
    [InlineData("exec: \"hunter2\": not found in $PATH, mode 1, code 125", "exec: \"[argument]\": not found in $PATH, mode [hidden], code 125")]
    public void TheKnownPrivatePartsOfTheRequestGo(string text, string expected) =>
        Assert.Equal(expected, WslcErrorText.For(Spec()).Clean(text));

    [Theory]
    [InlineData("login to https://dana:pw@registry.example/v2 failed", "login to https://[hidden]@registry.example/v2 failed")]
    [InlineData("GET https://cdn.example/blob?sig=abc%2F&se=1 failed", "GET https://cdn.example/blob?[hidden] failed")]
    [InlineData("Authorization: Bearer abc.def-123", "Authorization: [hidden]")]
    [InlineData("sent bearer abc123def456 to host", "sent bearer [hidden] to host")]
    [InlineData("{\"password\":\"a b\",\"user\":\"x\"}", "{\"password\":[hidden],\"user\":\"x\"}")]
    [InlineData("identity-token=abc; retry", "identity-token=[hidden]; retry")]
    [InlineData("bad value FOO_BAR=\"x y\" given", "bad value FOO_BAR=[hidden] given")]
    [InlineData("{\"auths\":{\"r\":{\"auth\":\"dXNlcjpwdw==\"}}}", "{\"auths\":{\"r\":{\"auth\":[hidden]}}}")]
    [InlineData(@"msg=""failed\npassword: hunter2""", @"msg=""failed\npassword: [hidden]")]
    [InlineData("X-Registry-Auth: abcdef", "X-Registry-Auth: [hidden]")]
    [InlineData("{\"password\":\"ab\\\"cd ef\"}", "{\"password\":[hidden]}")]
    [InlineData("body {\\\"password\\\":\\\"ab cd\\\"} end", "body {\\\"password\\\":[hidden]} end")]
    [InlineData("postgres://u:p@ss/w@host/db down", "postgres://[hidden]@host/db down")]
    [InlineData("jwt eyJhbGciOi.eyJzdWIi.c2ln end", "jwt [hidden] end")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY----- bad", "[hidden] bad")]
    [InlineData("denied for ghp_0123456789abcdefABCDEF0123456789abcd", "denied for [hidden]")]
    [InlineData(@"open C:\Users\Dana Lee\a b.txt: denied", @"open C:\Users\[user]\a b.txt: denied")]
    [InlineData(@"c:\\users\\dana lee\\my project is missing", @"c:\\users\\[user]\\my project is missing")]
    [InlineData("no such file: /mnt/c/Users/Dana Lee/My project", "no such file: /mnt/c/Users/[user]/My project")]
    [InlineData("no such file: C:/Users/dana.lee/x", "no such file: C:/Users/[user]/x")]
    [InlineData(@"folder C:\Users\Dana Lee does not exist", @"folder C:\Users\[user] does not exist")]
    [InlineData(@"open C:\Users\Public Smith\x", @"open C:\Users\[user]\x")]
    [InlineData(@"C:\Users\dana already exists, code 0x80070005", @"C:\Users\[user] already exists, code 0x80070005")]
    [InlineData(@"open 'C:\Users\Dana Lee' failed", @"open 'C:\Users\[user]' failed")]
    [InlineData(@"open ""C:\Users\Dana Lee"" failed", @"open ""C:\Users\[user]"" failed")]
    [InlineData(@"missing: \\server\Users\dana", @"missing: \\server\Users\[user]")]
    [InlineData("denied for S-1-5-21-1111111111-222222222-333333333-1001", "denied for [user]")]
    [InlineData(@"Access to the path '\\.\pipe\PodWin.Mcp.abc' is denied.", @"Access to the path '\\.\pipe\[hidden]' is denied.")]
    [InlineData("no answer from PodWin.AgentMcp.store.abc.12.def", "no answer from PodWin.AgentMcp.[hidden]")]
    [InlineData("signed in as dana.lee@contoso.example, denied", "signed in as [email], denied")]
    public void WhatLooksPrivateGoesWithoutKnowingTheRequest(string text, string expected)
    {
        var clean = WslcErrorText.General.Clean(text);
        Assert.Equal(expected, clean);
        // The log filter cleans the text a second time, which must change nothing.
        Assert.Equal(expected, WslcErrorText.General.Clean(clean));
    }

    // Go and JSON escape a value, and a tool can print it without its spaces or only one line of it.
    [Theory]
    [InlineData("echo a \"b\"", "exec: \"echo a \\\"b\\\"\": not found", "exec: \"[hidden]\": not found")]
    [InlineData("pa\"ss\\word", "bad \"pa\\\"ss\\\\word\"", "bad \"[hidden]\"")]
    [InlineData("a<b>&c d", "bad \"a\\u003cb\\u003e\\u0026c d\"", "bad \"[hidden]\"")]
    [InlineData("a \"b\" c", "{\\\"m\\\":\\\"a \\\\\\\"b\\\\\\\" c\\\"}", "{\\\"m\\\":\\\"[hidden]\\\"}")]
    [InlineData("p&w+x", "bad value p\\u0026w+x", "bad value [hidden]")]
    [InlineData("echo \"😀 hi\"", "exec: \"echo \\\"😀 hi\\\"\"", "exec: \"[hidden]\"")]
    [InlineData("https", "Get \"https://user:hunter!2@reg.example/v2/\"", "Get \"[hidden]://[hidden]@reg.example/v2/\"")]
    [InlineData("/mnt/c", "open /mnt/c/Users/dana/x", "open [hidden]/Users/[user]/x")]
    [InlineData("hunter two  ", "bad line: hunter two: x", "bad line: [hidden]: x")]
    [InlineData("line one abc\nline two def", "bad: line one abc", "bad: [hidden]")]
    [InlineData("line one abc\nline two def", "bad: line one abc\r\nline two def.", "bad: [hidden] [hidden].")]
    [InlineData("--key=hunter2", "unknown value hunter2", "unknown value [hidden]")]
    [InlineData("8080", "Bind for 127.0.0.1:8080 failed, mode 8080, id ab8080cd", "Bind for 127.0.0.1:8080 failed, mode [hidden], id ab8080cd")]
    [InlineData("xyz", "invalid value:xyz", "invalid value:[hidden]")]
    public void AValueOfTheRunGoesInEveryFormInWhichItCanBeRepeated(string value, string text, string expected) =>
        Assert.Equal(expected, WslcErrorText.For(new OrdinaryNativeCreateSpec(
            "alpine", "run-360", [], ImmutableArray<OrdinaryRunPort>.Empty) { Environment = [new("E", new(value), false)] }).Clean(text));

    [Theory]
    [InlineData(@"CONTOSO\dana has no access to D:\Profiles\Dana\x", @"CONTOSO\[user] has no access to D:\Profiles\[user]\x")]
    [InlineData(@"container dana uses /dana and C:\danafiles", @"container dana uses /dana and C:\danafiles")]
    public void TheNameOfThePersonAtThisPcGoesFromAccountsAndFolders(string text, string expected) =>
        Assert.Equal(expected, WslcErrorText.ForUser("dana").Clean(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\0")]
    public void NoTextIsNothing(string? text) => Assert.Null(WslcErrorText.General.Clean(text));

    [Fact]
    public void AValueThatIsLongerThanTheTextThatIsReadLeavesNothingBehind()
    {
        var value = string.Join(' ', Enumerable.Range(0, 4000).Select(number => $"sec{number:0000}"));
        var spec = Spec() with { Environment = [new("LONG", new(value), true)] };
        Assert.Equal("bad value: [hidden] end", WslcErrorText.For(spec).Clean($"bad value: {value} end"));
    }

    // Each of these made a search slow enough to lose the whole text.
    [Theory]
    [InlineData("a")]
    [InlineData("a-")]
    [InlineData("token")]
    [InlineData("a.b@")]
    [InlineData("\\Users\\a ")]
    public void ALongTextWithoutBreaksIsStillRead(string part) =>
        Assert.NotEqual(WslcErrorText.Dropped, WslcErrorText.General.Clean(string.Concat(Enumerable.Repeat(part, 16384 / part.Length))));

    [Fact]
    public void ALongTextIsCutAfterThePrivatePartsAreGone()
    {
        var text = string.Concat(Enumerable.Repeat("failed ", 140)) + "password=" + new string('q', 100_000);
        var clean = WslcErrorText.General.Clean(text)!;
        Assert.InRange(clean.Length, 900, WslcErrorText.MaxLength + 1);
        Assert.DoesNotContain("qq", clean, StringComparison.Ordinal);
        Assert.EndsWith("…", clean, StringComparison.Ordinal);
    }
}
