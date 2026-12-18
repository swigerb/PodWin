using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    public static TheoryData<string, string, string, bool> FailureRecordRedactionResidualRows =>
        new()
        {
            { @"C:\Users\alice", @"C:\Users\alice smith\x", @"<USERS>\<redacted>\x", true },
            { @"C:\Users\alice", @"\\fileserver\home\Users\brian\x", @"<UNC>\<redacted>\x", true },
            { @"C:\Users\alice", @"\\?\UNC\branch\share\Users\dana\x", @"<UNC>\<redacted>\x", true },
            { @"D:\Profiles\alice", @"D:\Profiles\carol\AppData\x.log", @"<PROFILE_ROOT>\<redacted>\AppData\x.log", true },
            { @"D:\Profiles\alice", "D:\\Profiles\\carol\r\nnext", "<PROFILE_ROOT>\\<redacted>\r\nnext", true },
            { @"D:\Profiles\alice", "'D:\\Profiles\\carol'.\r\nAt line 3", "'<PROFILE_ROOT>\\<redacted>\r\nAt line 3", true },
            { @"D:\Profiles\alice", @"D:\Profiles\carol", @"<PROFILE_ROOT>\<redacted>", true },
            { @"D:\Profiles\alice", @"D:\Profiles\alice.CORP\x", @"<PROFILE_ROOT>\<redacted>\x", true },
            { @"D:\Profiles\alice", @"PATH=D:\Profiles\carol;D:\tools", @"PATH=<PROFILE_ROOT>\<redacted>;D:\tools", true },
            { @"D:\Profiles\alice", @"D:\Profiles\aliceb\x.log", @"<PROFILE_ROOT>\<redacted>\x.log", true },
            { @"D:\Profiles\alice", @"D:/Profiles/aliceb/x.log", @"<PROFILE_ROOT>\<redacted>\x.log", true },
            { @"C:\Users\alice", @"\\.\UNC\fileserver\share\Users\bob\x", @"<UNC>\<redacted>\x", true },
            { @"C:\Users\alice", @"//./UNC/fileserver/share/Users/bob/x", @"<UNC>\<redacted>\x", true },
            { @"C:\Users\alice", @"\\.\C:\Users\bob\x", @"\\.\<USERS>\<redacted>\x", true },
            { @"C:\Users\alice", @"//./C:/Users/bob/x", @"//./<USERS>\<redacted>\x", true },
            { @"C:\Users\alice", "prefix C:\\Users\\dana\r\nsuffix", "prefix <USERS>\\<redacted>\r\nsuffix", true },
            { @"C:\Users\alice", @"C:\Program Files\PodWin\logs\x.log", @"C:\Program Files\PodWin\logs\x.log", false },
            { @"C:\Users\alice", @"C:\Users", @"C:\Users", false },
            { @"D:\Profiles\alice", @"D:\ProfilesBackup\carol\x", @"D:\ProfilesBackup\carol\x", false },
            { @"D:\Profiles\alice", @"D:/ProfilesBackup/aliceb/x", @"D:/ProfilesBackup/aliceb/x", false },
            { @"C:\Users\alice", @"\\.\UNC\fileserver\share\Documents\bob\x", @"\\.\UNC\fileserver\share\Documents\bob\x", false },
        };

    [Theory]
    [MemberData(nameof(FailureRecordRedactionResidualRows))]
    public async Task LocalFailureRecordRedactsResidualPathShapesWithoutOverRedacting(
        string userProfile, string message, string expected, bool shouldRedact)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $env:USERPROFILE = '{{userProfile.Replace("'", "''")}}'
            $failure = New-SyntheticFailure '{{message.Replace("'", "''")}}'
            """);

        var actual = FirstRecordedMessage(raw);
        Assert.Equal(expected, actual);
        if (shouldRedact)
        {
            var identity = Regex.Match(message, @"(?:Users|Profiles)[\\/]+([^\\/\\\r\n]+)", RegexOptions.IgnoreCase)
                .Groups[1].Value;
            Assert.DoesNotContain(identity, raw, StringComparison.OrdinalIgnoreCase);
        }
    }
}
