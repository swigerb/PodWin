using System.ComponentModel;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ChannelDetectionTests
{
    private const string packageIdentityMessage = "Windows could not determine the process package identity.";

    [Fact]
    public void InsufficientBufferWithPackageNameLengthReportsPackageIdentity()
    {
        Assert.True(PackageIdentityResult.HasPackageIdentity(122, 37));
    }

    [Fact]
    public void InsufficientBufferWithoutPackageNameLengthIsAnError()
    {
        var exception = Assert.Throws<Win32Exception>(() => PackageIdentityResult.HasPackageIdentity(122, 0));

        Assert.Equal(122, exception.NativeErrorCode);
        Assert.Equal(packageIdentityMessage, exception.Message);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(5u)]
    public void NoPackageReportsUnpackagedProcess(uint packageFullNameLength)
    {
        Assert.False(PackageIdentityResult.HasPackageIdentity(15700, packageFullNameLength));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(87)]
    [InlineData(5)]
    [InlineData(-2147024891)]
    public void UnexpectedResultIsReportedAsWin32ErrorWithTheSameCode(int result)
    {
        var exception = Assert.Throws<Win32Exception>(() => PackageIdentityResult.HasPackageIdentity(result, 0));

        Assert.Equal(result, exception.NativeErrorCode);
        Assert.Equal(packageIdentityMessage, exception.Message);
    }

    [Fact]
    public void DistributionChannelSelectsDirectOnlyForDirectBuilds()
    {
        var source = Normalize(ReadStartupSource("AppServices.cs"));
        var start = source.IndexOf("internal static RuntimeChannel DistributionChannel =>", StringComparison.Ordinal);
        Assert.True(start >= 0, "DistributionChannel");
        var end = source.IndexOf("#endif", start, StringComparison.Ordinal) + "#endif".Length;

        Assert.Equal(
            "internal static RuntimeChannel DistributionChannel =>\n" +
            "#if PODWIN_DIRECT\n" +
            "RuntimeChannel.Direct;\n" +
            "#else\n" +
            "RuntimeChannel.Store;\n" +
            "#endif",
            source[start..end]);
    }

    [Fact]
    public void ProgramRejectsConflictingDistributionChannelSymbols()
    {
        var source = Normalize(ReadStartupSource("Program.cs"));

        Assert.Contains(
            "#if PODWIN_DIRECT && PODWIN_STORE\n" +
            "#error PodWin distribution channels must be mutually exclusive.\n" +
            "#elif !PODWIN_DIRECT && !PODWIN_STORE\n" +
            "#error A PodWin distribution channel must be selected.\n" +
            "#endif",
            source);
        var guard = source.IndexOf("#if PODWIN_DIRECT && PODWIN_STORE", StringComparison.Ordinal);
        Assert.True(guard < source.IndexOf("namespace PodWin.App", StringComparison.Ordinal));
        Assert.True(guard < source.IndexOf("AppServices.ResolveStoragePaths()", StringComparison.Ordinal));
    }

    [Fact]
    public void HasPackageIdentityDelegatesToPresentationMapping()
    {
        var body = MethodBody(ReadStartupSource("AppServices.cs"), "private static bool HasPackageIdentity()");

        Assert.Contains("GetCurrentPackageFullName(ref length, IntPtr.Zero)", body);
        Assert.Contains("return PackageIdentityResult.HasPackageIdentity(", body);
        Assert.DoesNotContain("15700", body);
        Assert.DoesNotContain("=> true", body);
    }

    [Fact]
    public void StorageResolutionRejectsChannelAndPackageIdentityMismatch()
    {
        var source = ReadStartupSource("AppServices.cs");
        var check = source.IndexOf("if ((channel == RuntimeChannel.Store) != hasPackageIdentity)", StringComparison.Ordinal);

        Assert.True(check >= 0, "channel/package identity check");
        Assert.True(
            source.IndexOf("The build channel does not match the process package identity.", check, StringComparison.Ordinal) > check);
    }

    [Fact]
    public void StoreStorageResolutionSuppliesUserProfileSeparatelyFromLocalFolder()
    {
        var source = ReadStartupSource("AppServices.cs");
        Assert.Contains(
            "Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "Windows.Storage.ApplicationData.Current.LocalFolder.Path",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "channel == RuntimeChannel.Store\n                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)",
            source.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    private static string ReadStartupSource(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", name));

    private static string Normalize(string source) =>
        string.Join("\n", source.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.True(end > start, signature);
        return source[start..end];
    }
}
