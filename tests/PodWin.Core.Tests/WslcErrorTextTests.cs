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
        "Conflict. The container name \"[path]\" is already in use by container \"[id]\".")]
    [InlineData("The container name 'run-360' is already in use.\r\nError code: ERROR_ALREADY_EXISTS",
        "The container name 'run-360' is already in use. Error code: ERROR_ALREADY_EXISTS")]
    [InlineData("driver failed: Bind for 127.0.0.1:8080 failed: port is already allocated",
        "driver failed: Bind for 127.0.0.1:8080 failed: port is already allocated")]
    [InlineData("manifest for registry.example:5000/team/app:1.2 not found: 0x80070002",
        "manifest for registry.example:5000/team/app:1.2 not found: 0x80070002")]
    public void TheReasonStays(string text, string expected) => Assert.Equal(expected, WslcErrorText.For(Spec()).Clean(text));

    [Theory]
    [InlineData(@"bind source path does not exist: C:\Users\Dana Lee\My project", "bind source path does not exist: [folder]")]
    [InlineData(@"c:\\users\\dana lee\\my project is missing", "[folder] is missing")]
    [InlineData("no such file: /mnt/c/Users/Dana Lee/My project", "no such file: [folder]")]
    [InlineData("invalid line: DB=" + secret, "invalid line: DB=[hidden]")]
    [InlineData("exec: \"hunter2\": not found in $PATH, mode 1, code 125", "exec: \"[argument]\": not found in $PATH, mode [hidden], code 125")]
    [InlineData("cannot mount at /temp", "cannot mount at [path]")]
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
    [InlineData("jwt eyJhbGciOi.eyJzdWIi.c2ln end", "jwt [hidden] end")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY----- bad", "[hidden] bad")]
    [InlineData(@"open C:\Users\Dana Lee\a b.txt: denied", "open [path]: denied")]
    [InlineData(@"open ""\\server\share\a b"" failed", "open \"[path]\" failed")]
    [InlineData(@"folder D:\one two does not exist", "folder [path] does not exist")]
    [InlineData("open /var/lib/x/config.json: no such file", "open [path]: no such file")]
    [InlineData("session 0f8fad5b-d9cb-469f-a165-70867728950e ended", "session [id] ended")]
    public void WhatLooksPrivateGoesWithoutKnowingTheRequest(string text, string expected)
    {
        var clean = WslcErrorText.General.Clean(text);
        Assert.Equal(expected, clean);
        // The log filter cleans the text a second time, which must change nothing.
        Assert.Equal(expected, WslcErrorText.General.Clean(clean));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\0")]
    public void NoTextIsNothing(string? text) => Assert.Null(WslcErrorText.General.Clean(text));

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
