using System.Diagnostics;
using PodWin.Core;
using static PodWin.Core.Tests.WindowsPathNames;

namespace PodWin.Core.Tests;

// Paths are classified before anything is read, so the refusal of a UNC path, a device path, a reserved name or a drive root
// doesn't depend on the PC. The checks that read the disk run on a throwaway folder under the temp directory, which holds
// nothing of PodWin's. No test changes WSLc, WSL or anything outside that folder.
//
// Windows names one folder in more than one way: the long name, a short 8.3 name, another letter case, a drive from subst.
// The checker asks Windows for the name that Windows itself uses, so these tests use real folders and the real short names
// of the volume. A volume without short names can't show that fault: the tests that need one write SKIPPED and return, and
// the tests with an injected resolver still cover the same decisions.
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
        Assert.Equal(expected, Checker().Check(path).Problem);

    [Fact]
    public void APathLongerThanTheLimitIsInvalid() =>
        Assert.Equal(RunFolderProblem.Invalid, Checker().Check(@"C:\" + new string('a', RunInputRules.MaximumPathLength)).Problem);

    [Fact]
    public void ANullPathIsInvalidAndNeverThrows() =>
        Assert.Equal(RunFolderProblem.Invalid, Checker().Check(null!).Problem);

    [Fact]
    public void AnExistingReadableFolderIsFine()
    {
        var folder = Make("project");

        Assert.Equal(RunFolderProblem.None, Checker().Check(folder).Problem);
        Assert.Equal(RunFolderProblem.None, Checker().Check(folder + @"\").Problem);
        Assert.Equal(RunFolderProblem.None, Checker().Check(folder.Replace('\\', '/')).Problem);
        Assert.Equal(RunFolderProblem.Invalid, Checker().Check(folder + @"\\").Problem);
    }

    [Fact]
    public void AFolderThatDoesNotExistAndAFileAreMissing()
    {
        var file = Path.Combine(Make("project"), "notes.txt");
        File.WriteAllText(file, "x");

        Assert.Equal(RunFolderProblem.Missing, Checker().Check(Path.Combine(root, "nope")).Problem);
        Assert.Equal(RunFolderProblem.Missing, Checker().Check(file).Problem);
    }

    [Fact]
    public void ADriveLetterThatIsNotInUseIsMissing()
    {
        var unused = Enumerable.Range('A', 26).Select(letter => (char)letter)
            .First(letter => !Directory.Exists(letter + @":\"));

        Assert.Equal(RunFolderProblem.Missing, Checker().Check(unused + @":\folder").Problem);
    }

    [Fact]
    public void TheWindowsFolderAndEverythingBelowItAreProtected()
    {
        var windows = Make("windows");
        var below = Make(@"windows\system32\drivers");
        var neighbor = Make("windows-apps");
        var checker = CheckerWith(windows);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(windows).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(windows.ToUpperInvariant()).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(below).Problem);
        Assert.Equal(RunFolderProblem.None, checker.Check(neighbor).Problem);
    }

    [Fact]
    public void PodWinStorageItsSubfoldersAndTheFoldersThatHoldItAreProtected()
    {
        var storage = Make(@"profile\AppData\Local\PodWin");
        var sessions = Make(@"profile\.podwin\PodWin.Sessions.Store");
        var unrelated = Make(@"profile\projects\app");
        var neighbor = Make(@"profile\AppData\Local\PodWin-notes");
        var checker = Checker(storage, sessions);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(storage).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Make(@"profile\AppData\Local\PodWin\logs")).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(sessions).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Path.Combine(root, "profile", "AppData")).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Path.Combine(root, "profile")).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(root).Problem);
        Assert.Equal(RunFolderProblem.None, checker.Check(unrelated).Problem);
        Assert.Equal(RunFolderProblem.None, checker.Check(neighbor).Problem);
    }

    [Fact]
    public void AStorageFolderThatIsEmptyOrNotFullyQualifiedIsIgnoredAndNeverProtectsEverything()
    {
        var folder = Make("project");
        var checker = new WindowsRunFolderChecker(["", "  ", null, "relative"], root + "-no-windows");

        Assert.Equal(RunFolderProblem.None, checker.Check(folder).Problem);
    }

    [Fact]
    public void AFolderBehindAJunctionAndAFolderBelowOneAreLinks()
    {
        var real = Make("real");
        Make(@"real\child");
        var link = Path.Combine(root, "link");
        CreateJunction(link, real);
        var checker = Checker();

        Assert.Equal(RunFolderProblem.Link, checker.Check(link).Problem);
        Assert.Equal(RunFolderProblem.Link, checker.Check(Path.Combine(link, "child")).Problem);
        Assert.Equal(RunFolderProblem.None, checker.Check(real).Problem);
        Assert.Equal(RunFolderProblem.None, checker.Check(Path.Combine(real, "child")).Problem);
    }

    // ---- the real path ---------------------------------------------------------------------------------------------------

    [Fact]
    public void AFolderIsSharedUnderTheNameThatWindowsGivesItHoweverItWasTyped()
    {
        var folder = Make(@"profile\Projects With Spaces\Application Folder");
        var expected = LongPath(folder);

        foreach (var typed in new[] { folder, folder + @"\", folder.Replace('\\', '/'), folder.ToUpperInvariant(), folder.ToLowerInvariant() })
        {
            var check = Checker().Check(typed);

            Assert.True(check.IsShareable, typed);
            Assert.Equal(expected, check.RealPath);
        }
    }

    [Fact]
    public void AShortNameOfAFolderIsSharedUnderItsLongNameAndNeverAsTyped()
    {
        var folder = Make(@"profile\Projects With Spaces\Application Folder");
        if (!TryShortPath(folder, out var typed))
            return;

        var check = Checker().Check(typed);

        Assert.True(check.IsShareable);
        Assert.Equal(LongPath(folder), check.RealPath);
        Assert.NotEqual(typed, check.RealPath);
    }

    [Fact]
    public void PodWinStorageIsProtectedUnderItsShortNameAndSoIsEverythingAroundIt()
    {
        // The fault that a review found: C:\Users\name\.podwin is also C:\Users\name\PODWIN~2.
        var storage = Make(@"profile\.podwin\PodWin.Sessions.Store");
        var below = Make(@"profile\.podwin\PodWin.Sessions.Store\disks and logs");
        var holder = Path.Combine(root, "profile", ".podwin");
        var profile = Path.Combine(root, "profile");
        var neighbor = Make(@"profile\.podwin-notes\PodWin.Sessions.Store.copy");
        if (!TryShortPath(storage, out var shortStorage))
            return;
        var checker = Checker(storage);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(shortStorage).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(shortStorage + @"\").Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(ShortPath(below)).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(ShortPath(holder)).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(ShortPath(profile)).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(storage.ToUpperInvariant()).Problem);
        // A folder that only starts with the same letters is no part of it, by any of its names.
        Assert.True(checker.Check(neighbor).IsShareable);
        Assert.True(checker.Check(ShortPath(neighbor)).IsShareable);
    }

    [Fact]
    public void StorageThatIsConfiguredByItsShortNameProtectsTheLongNameToo()
    {
        var storage = Make(@"profile\.podwin\PodWin.Sessions.Store");
        var below = Make(@"profile\.podwin\PodWin.Sessions.Store\disks and logs");
        if (!TryShortPath(storage, out var shortStorage))
            return;
        var checker = Checker(shortStorage);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(storage).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(below).Problem);
        Assert.Equal(RunFolderProblem.Protected, checker.Check(Path.Combine(root, "profile", ".podwin")).Problem);
    }

    [Fact]
    public void TheWindowsFolderIsProtectedUnderItsShortNameToo()
    {
        var windows = Make("Windows Test Folder");
        var below = Make(@"Windows Test Folder\System Drivers");
        var neighbor = Make("Windows Test Folder Two");
        if (!TryShortPath(windows, out var shortWindows))
            return;

        Assert.Equal(RunFolderProblem.Protected, CheckerWith(windows).Check(ShortPath(below)).Problem);
        Assert.Equal(RunFolderProblem.Protected, CheckerWith(shortWindows).Check(below).Problem);
        Assert.True(CheckerWith(windows).Check(ShortPath(neighbor)).IsShareable);
    }

    [Fact]
    public void AFolderThatHoldsStorageThatIsNotThereYetIsProtectedUnderItsShortName()
    {
        var holder = Make(@"profile\Holder Of Storage");
        var storage = Path.Combine(holder, "PodWin.RunFiles.Store");
        var other = Make(@"profile\Holder Of Storage\notes");
        if (!TryShortPath(holder, out var shortHolder))
            return;
        var checker = Checker(storage);

        Assert.False(Directory.Exists(storage));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(shortHolder).Problem);
        Assert.True(checker.Check(other).IsShareable);
    }

    [Fact]
    public void StorageThatIsNotThereYetIsPlacedThroughTheNearestFolderAboveItThatExists()
    {
        // The storage is configured behind a drive from subst, and its own folder does not exist yet. Only the part that
        // exists can be placed, and the name below it is carried over as it is.
        var holder = Make(@"profile\Holder Of Storage");
        var viaSubst = Make("alias-holder");
        var storage = Path.Combine(viaSubst, "PodWin.RunFiles.Store");
        var answer = @"\\?\" + LongPath(holder);
        var checker = Checker(new MappedResolver { [viaSubst] = answer, [LongPath(viaSubst)] = answer }, storage);

        Assert.False(Directory.Exists(storage));
        Assert.Equal(RunFolderProblem.Protected, checker.Check(holder).Problem);
        Assert.True(checker.Check(Make(@"profile\Holder Of Storage\notes")).IsShareable);
    }

    [Fact]
    public void ADriveFromSubstIsFollowedToTheFolderItReallyIsAndThatPathIsShared()
    {
        var sessions = Make(@"profile\.podwin\PodWin.Sessions.Store");
        var toStorage = Make("alias-one");
        var toProject = Make("alias-two");
        var project = Make("project");
        var resolver = new MappedResolver { [toStorage] = @"\\?\" + LongPath(sessions), [toProject] = @"\\?\" + LongPath(project) };
        var checker = Checker(resolver, sessions);

        Assert.Equal(RunFolderProblem.Protected, checker.Check(toStorage).Problem);
        var check = checker.Check(toProject);
        Assert.True(check.IsShareable);
        Assert.Equal(LongPath(project), check.RealPath);
    }

    [Theory]
    [InlineData(null, RunFolderProblem.RealPathUnknown)]
    [InlineData("", RunFolderProblem.RealPathUnknown)]
    [InlineData(@"\\?\UNC\server\share\x", RunFolderProblem.NotLocal)]
    [InlineData(@"\\server\share\x", RunFolderProblem.NotLocal)]
    [InlineData(@"\\?\C:\", RunFolderProblem.DriveRoot)]
    [InlineData(@"\\?\Volume{0f1e2d3c-0000-0000-0000-100000000000}\x", RunFolderProblem.RealPathUnknown)]
    [InlineData(@"\\?\C:\bad<name", RunFolderProblem.RealPathUnknown)]
    public void AnAnswerThatIsNoPlainLocalFolderIsRefusedWithItsOwnReasonAndNeverSharedAsTyped(string? answer, RunFolderProblem expected)
    {
        var folder = Make("project");

        var check = Checker(new MappedResolver { [folder] = answer }).Check(folder);

        Assert.Equal(expected, check.Problem);
        Assert.Null(check.RealPath);
        Assert.False(check.IsShareable);
    }

    [Theory]
    [InlineData(@"\\?\C:\Users\name\app", @"C:\Users\name\app")]
    [InlineData(@"\\?\c:\work", @"c:\work")]
    [InlineData(@"C:\Users\name\app", @"C:\Users\name\app")]
    [InlineData(@"\\?\C:\work\", @"C:\work")]
    public void TheAnswerOfWindowsBecomesThePlainPathThatIsShared(string answer, string expected)
    {
        Assert.Equal(RunFolderProblem.None, RunFolderRules.FromFinalPath(answer, out var path));
        Assert.Equal(expected, path);
    }

    [Fact]
    public void WindowsGivesTheLongNameWithTheDosPrefixForAnotherCaseAndForAShortName()
    {
        var folder = Make(@"profile\Projects With Spaces\Application Folder");
        var resolver = new WindowsRunFolderPathResolver();
        var expected = @"\\?\" + LongPath(folder);

        Assert.Equal(expected, resolver.Resolve(folder));
        Assert.Equal(expected, resolver.Resolve(folder.ToUpperInvariant()));
        Assert.Equal(expected, resolver.Resolve(folder.ToLowerInvariant()));
        if (TryShortPath(folder, out var typed))
            Assert.Equal(expected, resolver.Resolve(typed));
    }

    [Fact]
    public void AFolderThatIsNotThereAndAnEmptyPathHaveNoRealPath()
    {
        var resolver = new WindowsRunFolderPathResolver();

        Assert.Null(resolver.Resolve(Path.Combine(root, "nope")));
        Assert.Null(resolver.Resolve(""));
    }

    [Fact]
    public void APathBeyondTheClassicLimitIsResolvedInFull()
    {
        var deep = root;
        for (var level = 0; level < 4; level++)
            deep = Path.Combine(deep, new string((char)('a' + level), 100));
        Directory.CreateDirectory(deep);
        Assert.True(deep.Length > 400);

        var resolved = new WindowsRunFolderPathResolver().Resolve(deep);

        Assert.Equal(@"\\?\" + LongPath(root) + deep[root.Length..], resolved);
        Assert.True(Checker().Check(deep).IsShareable);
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

    private WindowsRunFolderChecker Checker(IRunFolderPathResolver resolver, params string[] storage) =>
        new(storage, root + "-no-windows", resolver);

    private static WindowsRunFolderChecker CheckerWith(string windowsFolder, params string[] storage) =>
        new(storage, windowsFolder);

    // Stands in for subst and for any other way that Windows could place a typed folder elsewhere. A folder that has no
    // answer of its own goes to Windows, so the protected folders are still placed for real.
    private sealed class MappedResolver : IRunFolderPathResolver
    {
        private readonly Dictionary<string, string?> answers = new(StringComparer.OrdinalIgnoreCase);
        private readonly WindowsRunFolderPathResolver windows = new();

        public string? this[string folder]
        {
            set => answers[folder] = value;
        }

        public string? Resolve(string folder) => answers.TryGetValue(folder, out var answer) ? answer : windows.Resolve(folder);
    }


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
