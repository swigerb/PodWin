using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using PodWin.Core;

namespace PodWin.Core.Tests;

// The private folder for environment files, on a throwaway folder under the temp directory. Nothing here touches WSLc, WSL
// or anything outside that folder.
[SupportedOSPlatform("windows")]
public sealed class PrivateRunEnvironmentFilesTests : IDisposable
{
    private const string secret = "pw-marker-5d1e7a90-never-print";
    private readonly string root = Path.Combine(Path.GetTempPath(), "podwin-runfiles-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> junctions = [];
    private string Folder => Path.Combine(root, "run-files");

    public void Dispose()
    {
        foreach (var junction in junctions.Where(Directory.Exists))
            Directory.Delete(junction);
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void ValuesAreWrittenAsUtf8LinesWithoutAByteOrderMarkInTheOrderOfTheForm()
    {
        using var file = Store().Create(
        [
            new("POSTGRES_USER", new("app"), false),
            new("POSTGRES_PASSWORD", new("p@ss w=rd # not a comment"), true),
            new("EMPTY", new(""), false),
            new("GREETING", new("héllo 日本語 😀"), false)
        ]);

        var bytes = File.ReadAllBytes(file.Path);
        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.Equal(
            "POSTGRES_USER=app\nPOSTGRES_PASSWORD=p@ss w=rd # not a comment\nEMPTY=\nGREETING=héllo 日本語 😀\n",
            new UTF8Encoding(false, true).GetString(bytes));
        Assert.Equal(Folder, Path.GetDirectoryName(file.Path));
        Assert.Matches(@"\Arun-[0-9a-f]{32}\.env\z", Path.GetFileName(file.Path));
    }

    [Fact]
    public void TheFileAndItsFolderBelongToTheCurrentUserAloneWithAProtectedAcl()
    {
        using var file = Store().Create([new("A", new("1"), false)]);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;

        foreach (var security in new FileSystemSecurity[]
                 {
                     new FileInfo(file.Path).GetAccessControl(), new DirectoryInfo(Folder).GetAccessControl()
                 })
        {
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
            Assert.True(security.AreAccessRulesProtected);
            Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
            var rule = Assert.Single(rules);
            Assert.Equal(user, rule.IdentityReference);
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
        }
    }

    [Fact]
    public void DisposingTheFileDeletesItAndDoingSoAgainIsHarmless()
    {
        var file = Store().Create([new("A", new(secret), true)]);
        Assert.True(File.Exists(file.Path));

        file.Dispose();
        file.Dispose();

        Assert.False(File.Exists(file.Path));
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
    }

    [Fact]
    public void EveryCommandGetsItsOwnFileThatNeverReplacesAnother()
    {
        using var first = Store().Create([new("A", new("1"), false)]);
        using var second = Store().Create([new("A", new("2"), false)]);

        Assert.NotEqual(first.Path, second.Path);
        Assert.Equal("A=1\n", File.ReadAllText(first.Path));
        Assert.Equal("A=2\n", File.ReadAllText(second.Path));
    }

    [Fact]
    public void AFileThatAlreadyHasTheNameIsNeverOpenedOrReplaced()
    {
        using (var first = new PrivateRunEnvironmentFiles(Folder, () => "run-" + new string('a', 32) + ".env").Create([new("A", new("1"), false)]))
        {
            Assert.Throws<IOException>(() =>
                new PrivateRunEnvironmentFiles(Folder, () => "run-" + new string('a', 32) + ".env").Create([new("A", new(secret), false)]));

            Assert.Equal("A=1\n", File.ReadAllText(first.Path));
        }
    }

    [Fact]
    public void LeftoversAreDeletedAtStartAndNothingElseIs()
    {
        var store = Store();
        using var anchor = store.Create([new("A", new("1"), false)]);
        var leftover = Path.Combine(Folder, "run-" + new string('b', 32) + ".env");
        File.WriteAllText(leftover, "B=" + secret + "\n");
        var keep = new[]
        {
            Path.Combine(Folder, "notes.txt"),
            Path.Combine(Folder, "run-" + new string('c', 31) + ".env"),
            Path.Combine(Folder, "run-" + new string('d', 32) + ".env.bak"),
            Path.Combine(Folder, "RUN-" + new string('e', 32) + ".ENV"),
            Path.Combine(Folder, "run-" + new string('F', 32) + ".env")
        };
        foreach (var path in keep)
            File.WriteAllText(path, "x");
        Directory.CreateDirectory(Path.Combine(Folder, "run-" + new string('9', 32) + ".env.d"));

        store.DeleteLeftovers();

        Assert.False(File.Exists(leftover));
        Assert.False(File.Exists(anchor.Path));
        Assert.All(keep, path => Assert.True(File.Exists(path), path));
        Assert.True(Directory.Exists(Path.Combine(Folder, "run-" + new string('9', 32) + ".env.d")));
    }

    // A copy into a container packs a TAR into this folder. A power failure can leave one, and it can be many gigabytes.
    [Fact]
    public void ALeftoverTarOfACopyIsDeletedAtStartAndNothingElseIs()
    {
        var store = Store();
        using var anchor = store.Create([new("A", new("1"), false)]);
        var leftover = Path.Combine(Folder, "copy-" + new string('b', 32) + ".tar");
        var another = Path.Combine(Folder, "copy-0123456789abcdef0123456789abcdef.tar");
        File.WriteAllText(leftover, "tar");
        File.WriteAllText(another, "tar");
        var keep = new[]
        {
            Path.Combine(Folder, "copy-" + new string('c', 31) + ".tar"),
            Path.Combine(Folder, "copy-" + new string('d', 32) + ".tar.bak"),
            Path.Combine(Folder, "COPY-" + new string('e', 32) + ".TAR"),
            Path.Combine(Folder, "copy-" + new string('F', 32) + ".tar"),
            Path.Combine(Folder, "x-copy-" + new string('a', 32) + ".tar"),
            Path.Combine(Folder, "notes.tar")
        };
        foreach (var path in keep)
            File.WriteAllText(path, "x");
        Directory.CreateDirectory(Path.Combine(Folder, "copy-" + new string('9', 32) + ".tar"));

        store.DeleteLeftovers();

        Assert.False(File.Exists(leftover));
        Assert.False(File.Exists(another));
        Assert.All(keep, path => Assert.True(File.Exists(path), path));
        Assert.True(Directory.Exists(Path.Combine(Folder, "copy-" + new string('9', 32) + ".tar")));
    }

    // The file of an environment value is written over before it is deleted. A TAR is not: that would take as long as writing it
    // again. A reader that allows deletion holds the file open here, which an overwrite (it needs the file to itself) can't be
    // done through, and the content that the reader sees is not changed.
    [Fact]
    public void ALeftoverTarIsDeletedAsItIsAndNotWrittenOverFirst()
    {
        var store = Store();
        using var anchor = store.Create([new("A", new("1"), false)]);
        var tar = Path.Combine(Folder, "copy-" + new string('b', 32) + ".tar");
        var content = Encoding.ASCII.GetBytes("not a secret, and not zeros");
        File.WriteAllBytes(tar, content);
        using var reader = new FileStream(tar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        store.DeleteLeftovers();

        using var seen = new MemoryStream();
        reader.CopyTo(seen);
        Assert.Equal(content, seen.ToArray());
        reader.Dispose();
        Assert.False(File.Exists(tar));
    }

    [Fact]
    public void SweepingAFolderThatDoesNotExistOrIsNotSetNeverThrows()
    {
        Store().DeleteLeftovers();
        new PrivateRunEnvironmentFiles("").DeleteLeftovers();

        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void AFolderThatIsNotPrivateIsRefusedAndNothingIsWritten()
    {
        Directory.CreateDirectory(Folder);

        var error = Assert.Throws<IOException>(() => Store().Create([new("A", new(secret), true)]));

        Assert.DoesNotContain(secret, error.ToString(), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
    }

    [Fact]
    public void AFolderThatIsALinkIsRefused()
    {
        var real = Path.Combine(root, "real");
        Directory.CreateDirectory(real);
        CreateJunction(Folder, real);

        Assert.Throws<IOException>(() => Store().Create([new("A", new(secret), true)]));

        Assert.Empty(Directory.GetFileSystemEntries(real));
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\0b")]
    [InlineData("a\u001Ab")]
    [InlineData("\u001A")]
    public void AValueThatTheFileCanNotCarryIsRefusedWithoutEchoingIt(string value)
    {
        var error = Assert.Throws<ArgumentException>(() => Store().Create([new("A", new(secret + value), true)]));

        Assert.DoesNotContain(secret, error.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void ANameThatTheFileCanNotCarryIsRefused() =>
        Assert.Throws<ArgumentException>(() => Store().Create([new("A=B", new("1"), false)]));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative")]
    public void NoFolderMeansNoFile(string folder) =>
        Assert.Throws<IOException>(() => new PrivateRunEnvironmentFiles(folder).Create([new("A", new("1"), false)]));

    private PrivateRunEnvironmentFiles Store() => new(Folder);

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
