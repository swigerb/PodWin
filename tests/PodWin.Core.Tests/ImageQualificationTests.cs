namespace PodWin.Core.Tests;

public sealed class ImageQualificationTests
{
    private static readonly QualifiedHost[] table =
    [
        new(RuntimeArchitecture.X64, 26300, "1.0.0"),
        new(RuntimeArchitecture.Arm64, 26400, "2.0.0")
    ];

    private static RuntimeCapabilityContext Context(
        RuntimeArchitecture architecture, int? build, string? sdk, RuntimeChannel channel = RuntimeChannel.Store,
        string wslc = "3.1.0") =>
        new(wslc, wslc, sdk, build, architecture, channel);

    [Theory]
    [InlineData(RuntimeArchitecture.X64, 26300, "1.0.0", true)]
    [InlineData(RuntimeArchitecture.Arm64, 26400, "2.0.0", true)]
    // Every part is in a row, and the combination is not.
    [InlineData(RuntimeArchitecture.X64, 26400, "1.0.0", false)]
    [InlineData(RuntimeArchitecture.X64, 26300, "2.0.0", false)]
    [InlineData(RuntimeArchitecture.Arm64, 26300, "2.0.0", false)]
    [InlineData(RuntimeArchitecture.Arm64, 26400, "1.0.0", false)]
    [InlineData(RuntimeArchitecture.Unknown, 26300, "1.0.0", false)]
    [InlineData(RuntimeArchitecture.X64, null, "1.0.0", false)]
    [InlineData(RuntimeArchitecture.X64, 26300, null, false)]
    [InlineData(RuntimeArchitecture.X64, 26300, "1.0.1", false)]
    public void APcIsQualifiedOnlyWhenItIsExactlyOneRow(RuntimeArchitecture architecture, int? build, string? sdk, bool expected)
    {
        Assert.Equal(expected,
            ImageLoadQualification.WhyHostIsNotQualified(RuntimeChannel.Store, architecture, build, sdk, table) ==
            ImageLoadUnavailableReason.None);
        Assert.Equal(expected, ImageTagQualification.IsHostQualified(architecture, build, sdk, table));
    }

    [Fact]
    public void LoadNamesTheFirstThingThatKeepsItOff()
    {
        Assert.Equal(ImageLoadUnavailableReason.None, Why(RuntimeArchitecture.X64, 26300, "1.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.NotTheStoreApp, Why(RuntimeArchitecture.X64, 26300, "1.0.0", RuntimeChannel.Direct));
        // The channel counts first, then the type of PC, then the build, then the SDK.
        Assert.Equal(ImageLoadUnavailableReason.NotTheStoreApp, Why(RuntimeArchitecture.Unknown, 1, "9.9.9", RuntimeChannel.Direct));
        Assert.Equal(ImageLoadUnavailableReason.PcTypeNotQualified, Why(RuntimeArchitecture.Unknown, 26300, "1.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.X64, 26400, "1.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.X64, null, "1.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, "2.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, null));
        // A PC that is a row is on only with a WSLc that is new enough.
        Assert.Equal(ImageLoadUnavailableReason.WslcTooOld, Why(RuntimeArchitecture.X64, 26300, "1.0.0", wslc: "3.0.9"));
        Assert.Equal(ImageLoadUnavailableReason.None, Why(RuntimeArchitecture.X64, 26300, "1.0.0", wslc: "4.2.0"));
    }

    private static ImageLoadUnavailableReason Why(
        RuntimeArchitecture architecture, int? build, string? sdk, RuntimeChannel channel = RuntimeChannel.Store,
        string wslc = "3.1.0") =>
        ImageLoadQualification.WhyUnavailable(Context(architecture, build, sdk, channel, wslc), true, table);

    [Fact]
    public void TodaysTableHasOneRowSoLoadIsOnForOneKindOfPcWithTheSdkThatWasChecked()
    {
        // The row records where Load passed on a real host. Load is off with any other SDK, newer ones too, and the row before
        // this one (3.0.3) went away with the SDK that it was for.
        var row = Assert.Single(ImageLoadQualification.QualifiedHosts);
        Assert.Equal(new QualifiedHost(RuntimeArchitecture.X64, 26300, "3.1.0"), row);
        Assert.True(ImageLoadQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.X64, 26300, "3.1.0"));
        Assert.False(ImageLoadQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.X64, 26300, "3.0.3"));
        Assert.False(ImageLoadQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.X64, 26300, "3.1.1"));
        Assert.False(ImageLoadQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.X64, 26200, "3.1.0"));
        Assert.False(ImageLoadQualification.IsHostQualified(RuntimeChannel.Direct, RuntimeArchitecture.X64, 26300, "3.1.0"));
        Assert.False(ImageLoadQualification.IsHostQualified(RuntimeChannel.Store, RuntimeArchitecture.Arm64, 26300, "3.1.0"));
        Assert.True(ImageLoadQualification.IsProvenWith("3.1.0"));
        Assert.False(ImageLoadQualification.IsProvenWith("3.0.3"));
    }

    [Fact]
    public void WhatTheDialogsSayStaysTheWordsOfToday()
    {
        var store = Context(RuntimeArchitecture.X64, 26300, "9.9.9");
        Assert.Equal(
            $"Loading saved images is off until it is qualified with WSLc SDK {WslcSdk.PackageVersion}.",
            ImageLoadQualification.UnavailableReason(store));
        foreach (var other in new[]
        {
            Context(RuntimeArchitecture.Arm64, 26300, "3.1.0"), Context(RuntimeArchitecture.X64, 26200, "3.1.0"),
            Context(RuntimeArchitecture.X64, 26300, "3.1.0", RuntimeChannel.Direct), Context(RuntimeArchitecture.X64, 26300, "3.1.0", wslc: "3.0.9")
        })
            Assert.Contains("requires Store on native x64", ImageLoadQualification.UnavailableReason(other), StringComparison.Ordinal);
    }

    [Fact]
    public void TaggingHasNotPassedOnAnyPcSoItsTableIsEmptyAndTheMenuStaysHidden()
    {
        Assert.Empty(ImageTagQualification.QualifiedHosts);
        foreach (var architecture in Enum.GetValues<RuntimeArchitecture>())
        {
            Assert.False(ImageTagQualification.IsHostQualified(architecture, 26300, WslcSdk.PackageVersion));
            Assert.False(ImageTagQualification.IsHostQualified(architecture, null, null));
        }
    }

    [Fact]
    public void OneRowOfTheTableIsTheOnlyChangeThatTurnsLocalTagsOn()
    {
        // A row turns the menu entry on, and the same row decides whether the PodWin session has an owner of the SDK route. There is
        // no second switch, so a row never leads to an entry whose action cannot finish.
        Assert.Null(typeof(WslcImageMutationPort).Assembly.GetType("PodWin.Core.WslcImageTagQualification"));
        var factory = SourceTree.Read(@"src\PodWin.App\SdkSessionOwnerFactory.cs");
        Assert.Contains("channelCapabilities.SupportsImageTag ? new SdkImageTagOwner(target, session) : null", factory,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheWindowMakesThePortWithTheOwnerOfTheConnectedSession()
    {
        var window = System.Text.RegularExpressions.Regex.Replace(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"), @"\s+", " ");
        Assert.Contains(
            "new WslcImageMutationPort( mutationRunner, model.TargetSession, ContainerCapabilityContext(), " +
            "ownedSession.ImageTagOwnerFor(model.TargetSession))",
            window, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMenuAsksTheSameQuestionAsTheAction()
    {
        // An entry that is on is an action that has an owner: both read the owner of the connection that is open.
        var window = System.Text.RegularExpressions.Regex.Replace(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"), @"\s+", " ");
        Assert.Contains("ImageTagOwnerAvailable(connectedSession) ? null : strings.GetString(\"ImageTagUnavailableReason\")",
            window, StringComparison.Ordinal);
        Assert.Contains("var available = inventory is not null && ImageTagOwnerAvailable(connectedSession) &&",
            window, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageDecidesTheEntryFromTheTableTheRowAndTheReasonOfTheConnection()
    {
        var page = System.Text.RegularExpressions.Regex.Replace(
            SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs"), @"\s+", " ");
        Assert.Contains("ImageTagMenuState.For( pages.ChannelCapabilities.ShowsImageTag, ViewModel.CanUseIdentity(row), " +
            "pages.ImageTagUnavailableReason())", page, StringComparison.Ordinal);
    }
}
