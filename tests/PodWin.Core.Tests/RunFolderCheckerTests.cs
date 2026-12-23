using System.Diagnostics;
using PodWin.Core;

namespace PodWin.Core.Tests;

// Paths are classified before anything is read, so the refusal of a UNC path, a device path, a reserved name or a drive root
// doesn't depend on the PC. The checks that read the disk run on a throwaway folder under the temp directory, which holds
// nothing of PodWin's. No test changes WSLc, WSL or anything outside that folder.
public sealed class RunFolderCheckerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "podwin-folders-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> junctions = [];

    public RunFolderCheckerTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        // A junction is removed on its own, so that deleting the tree never follows it.
        foreach (var junction in junctions.Where(Directory.Exists))
            Directory.Delete(junction);
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData(@"\\server\share", RunFolderProblem.NotLocal)]
    [InlineData(@"\\server\share\folder", RunFolderProblem.NotLocal)]
    [InlineData(@"//server/share", RunFolderProblem.NotLocal)]
    [InlineData(@"\\?\C:\work", RunFolderProblem.NotLocal)]
    [InlineData(@"\\?\UNC\server\share", RunFolderProblem.NotLocal)]
    [InlineData(@"\\.\PhysicalDrive0", RunFolderProblem.NotLocal)]
    [InlineData(@"\\.\C:\work", RunFolderProblem.NotLocal)]
    [InlineData(@"C:\", RunFolderProblem.DriveRoot)]
    [InlineData("C:/", RunFolderProblem.DriveRoot)]
    [InlineData(@"d:\", RunFolderProblem.DriveRoot)]
    [InlineData("", RunFolderProblem.Invalid)]
    [InlineData("   ", RunFolderProblem.Invalid)]
    [InlineData("app", RunFolderProblem.Invalid)]
    [InlineData(@".\app", RunFolderProblem.Invalid)]
    [InlineData("/app", RunFolderProblem.Invalid)]
    [InlineData(@"\app", RunFolderProblem.Invalid)]
    [InlineData("C:app", RunFolderProblem.Invalid)]
    [InlineData("C:", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\..\other", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\.\other", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\\other", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\app ", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\ app", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\app.", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\a<b", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\a>b", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\a|b", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\a?b", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\a*b", RunFolderProblem.Invalid)]
    [InlineData("C:\\work\\a\"b", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\a:b", RunFolderProblem.Invalid)]
    [InlineData("C:\\work\\a\tb", RunFolderProblem.Invalid)]
    [InlineData(@"C:\CON", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\NUL", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\aux", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\Prn.txt", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\com1", RunFolderProblem.Invalid)]
    [InlineData(@"C:\work\LPT9", RunFolderProblem.Invalid)]
    public void APathThatCanNotBeAPlainLocalFolderIsRefusedBeforeAnythingIsRead(string path, RunFolderProblem expected) =>
        Assert.Equal(expected, Checker().Check(path));

    [Fact]
    public void APathLongerThanTheLimitIsInvalid() =>
        Assert.Equal(RunFolderProblem.Invalid, Checker().Check(@"C:\" + new string('a', RunInputRules.MaximumPathLength)));

    [Fact]
    public void ANullPathIsInvalidAndNeverThrows() =>
        Assert.Equal(RunFolderProblem.Invalid, Checker().Check(null!));

    [Fact]
    public void AnExistingReadableFolderIsFine()
    {
        var folder = Make("project");

        Assert.Equal(RunFolderProblem.None, Checker().Check(folder));
        Assert.Equal(RunFolderProblem.None, Checker().Check(folder + @"\"));
        Assert.Equal(RunFolderProblem.None, Checker().Check(folder.Replace('\\', '/')));
        Assert.Equal(RunFolderProblem.Invalid, Checker().Check(folder + @"\\"));
    }

    [Fact]
    public void AFolderThatDoesNotExistAndAFileAreMissing()
    {
        var file = Path.Combine(Make("project"), "notes.txt");
        File.WriteAllText(file, "x");

        Assert.Equal(RunFolderProblem.Missing, Checker().Check(Path.Combine(root, "nope")));
        Assert.Equal(RunFolderProblem.Missing, Checker().Check(file));
    }

    [Fact]
    public void ADriveLetterThatIsNotInUseIsMissing()
    {
        var unused = Enumerable.Range('A', 26).Select(letter => (char)letter)
            .First(letter => !Directory.Exists(letter + @":\"));

        Assert.Equal(RunFolderProblem.Missing, Checker().Check(unused + @":\folder"));
    }

    [Fact]
    public void TheWindowsFolderAndEverythingBelowItAreProtected()
    {
        var windows = Make("windows");
        var below = Make(@"windows\system32\drivers");
        var neighbor = Make("windows-apps");
        var checker = CheckerWith(windows);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(windows));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(windows.ToUpperInvariant()));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(below));
        Assert.Equal(RunFolderProblem.None, checker.Check(neighbor));
    }

    [Fact]
    public void PodWinStorageItsSubfoldersAndTheFoldersThatHoldItAreProtected()
    {
        var storage = Make(@"profile\AppData\Local\PodWin");
        var sessions = Make(@"profile\.podwin\PodWin.Sessions.Store");
        var unrelated = Make(@"profile\projects\app");
        var neighbor = Make(@"profile\AppData\Local\PodWin-notes");
        var checker = Checker(storage, sessions);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(storage));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Make(@"profile\AppData\Local\PodWin\logs")));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(sessions));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Path.Combine(root, "profile", "AppData")));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Path.Combine(root, "profile")));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(root));
        Assert.Equal(RunFolderProblem.None, checker.Check(unrelated));
        Assert.Equal(RunFolderProblem.None, checker.Check(neighbor));
    }

    [Fact]
    public void AStorageFolderThatIsEmptyOrNotFullyQualifiedIsIgnoredAndNeverProtectsEverything()
    {
        var folder = Make("project");
        var checker = new WindowsRunFolderChecker(["", "  ", null, "relative"], root + "-no-windows");

        Assert.Equal(RunFolderProblem.None, checker.Check(folder));
    }

    [Fact]
    public void AFolderBehindAJunctionAndAFolderBelowOneAreLinks()
    {
        var real = Make("real");
        Make(@"real\child");
        var link = Path.Combine(root, "link");
        CreateJunction(link, real);
        var checker = Checker();

        Assert.Equal(RunFolderProblem.Link, checker.Check(link));
        Assert.Equal(RunFolderProblem.Link, checker.Check(Path.Combine(link, "child")));
        Assert.Equal(RunFolderProblem.None, checker.Check(real));
        Assert.Equal(RunFolderProblem.None, checker.Check(Path.Combine(real, "child")));
    }

    [Fact]
    public void ACheckNeverCreatesChangesOrOpensAnythingInTheFolder()
    {
        var folder = Make("project");
        var file = Path.Combine(folder, "keep.txt");
        File.WriteAllText(file, "unchanged");
        var written = File.GetLastWriteTimeUtc(file);
        var entries = Directory.GetFileSystemEntries(folder);

        Checker().Check(folder);
        Checker().Check(Path.Combine(root, "nope"));

        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
        Assert.Equal(entries, Directory.GetFileSystemEntries(folder));
        Assert.False(Directory.Exists(Path.Combine(root, "nope")));
        Assert.Equal("unchanged", File.ReadAllText(file));
    }

    private WindowsRunFolderChecker Checker(params string[] storage) =>
        CheckerWith(root + "-no-windows", storage);

    private static WindowsRunFolderChecker CheckerWith(string windowsFolder, params string[] storage) =>
        new(storage, windowsFolder);

    private string Make(string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(path);
        return path;
    }

    private void CreateJunction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("mklink");
        start.ArgumentList.Add("/J");
        start.ArgumentList.Add(link);
        start.ArgumentList.Add(target);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0 && Directory.Exists(link), "The test junction could not be created.");
        junctions.Add(link);
    }
}
