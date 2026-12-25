namespace PodWin.Core.Tests;

public sealed class ImageQualificationTests
{
    private static readonly QualifiedHost[] table =
    [
        new(RuntimeArchitecture.X64, 26300, "7.0.0"),
        new(RuntimeArchitecture.Arm64, 26400, "8.0.0")
    ];

    private static RuntimeCapabilityContext Context(
        RuntimeArchitecture architecture, int? build, string? sdk, RuntimeChannel channel = RuntimeChannel.Store,
        string wslc = "3.1.0") =>
        new(wslc, wslc, sdk, build, architecture, channel);

    [Theory]
    [InlineData(RuntimeArchitecture.X64, 26300, "7.0.0", true)]
    [InlineData(RuntimeArchitecture.X64, 26301, "7.0.0", true)]
    [InlineData(RuntimeArchitecture.X64, 28000, "7.0.0", true)]
    [InlineData(RuntimeArchitecture.Arm64, 26400, "8.0.0", true)]
    [InlineData(RuntimeArchitecture.Arm64, 28000, "8.0.0", true)]
    // An older build of Windows, or a part that only the row of the other type of PC has.
    [InlineData(RuntimeArchitecture.X64, 26299, "7.0.0", false)]
    [InlineData(RuntimeArchitecture.X64, 26300, "8.0.0", false)]
    [InlineData(RuntimeArchitecture.Arm64, 26300, "8.0.0", false)]
    [InlineData(RuntimeArchitecture.Arm64, 26399, "8.0.0", false)]
    [InlineData(RuntimeArchitecture.Arm64, 26400, "7.0.0", false)]
    [InlineData(RuntimeArchitecture.Unknown, 26300, "7.0.0", false)]
    [InlineData(RuntimeArchitecture.X64, null, "7.0.0", false)]
    [InlineData(RuntimeArchitecture.X64, 26300, null, false)]
    [InlineData(RuntimeArchitecture.X64, 26300, "7.0.1", false)]
    public void APcIsQualifiedFromTheBuildOfItsOwnRowOnWithTheSdkOfThatRow(
        RuntimeArchitecture architecture, int? build, string? sdk, bool expected)
    {
        Assert.Equal(expected,
            ImageLoadQualification.WhyHostIsNotQualified(RuntimeChannel.Store, architecture, build, sdk, table) ==
            ImageLoadUnavailableReason.None);
        Assert.Equal(expected, ImageTagQualification.IsHostQualified(architecture, build, sdk, table));
    }

    [Fact]
    public void LoadNamesTheFirstThingThatKeepsItOff()
    {
        Assert.Equal(ImageLoadUnavailableReason.None, Why(RuntimeArchitecture.X64, 26300, "7.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.NotTheStoreApp, Why(RuntimeArchitecture.X64, 26300, "7.0.0", RuntimeChannel.Direct));
        // The channel counts first, then the type of PC, then the build, then the SDK.
        Assert.Equal(ImageLoadUnavailableReason.NotTheStoreApp, Why(RuntimeArchitecture.Unknown, 1, "9.9.9", RuntimeChannel.Direct));
        Assert.Equal(ImageLoadUnavailableReason.PcTypeNotQualified, Why(RuntimeArchitecture.Unknown, 26300, "7.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.X64, 26299, "7.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.X64, null, "7.0.0"));
        // A build that is new enough for x64 can still be too old for the row of ARM64.
        Assert.Equal(ImageLoadUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.Arm64, 26300, "8.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, "8.0.0"));
        Assert.Equal(ImageLoadUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, null));
        // A PC that is a row is on only with a WSLc that is new enough.
        Assert.Equal(ImageLoadUnavailableReason.WslcTooOld, Why(RuntimeArchitecture.X64, 26300, "7.0.0", wslc: "3.0.9"));
        Assert.Equal(ImageLoadUnavailableReason.None, Why(RuntimeArchitecture.X64, 26300, "7.0.0", wslc: "4.2.0"));
    }

    private static ImageLoadUnavailableReason Why(
        RuntimeArchitecture architecture, int? build, string? sdk, RuntimeChannel channel = RuntimeChannel.Store,
        string wslc = "3.1.0") =>
        ImageLoadQualification.WhyUnavailable(Context(architecture, build, sdk, channel, wslc), true, table);

    [Fact]
    public void LoadIsOnForX64AndArm64FromWindowsBuild26100OnWithTheSdkThatWasChecked()
    {
        Assert.Equal(
            [
                new QualifiedHost(RuntimeArchitecture.X64, 26100, "3.1.0"),
                new QualifiedHost(RuntimeArchitecture.Arm64, 26100, "3.1.0")
            ],
            ImageLoadQualification.QualifiedHosts);
        foreach (var architecture in new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64 })
        {
            foreach (var build in new[] { 26100, 26200, 26300, 28000, 28100 })
                Assert.True(On(architecture, build, "3.1.0"), $"{architecture} {build}");
            foreach (var build in new int?[] { null, 22621, 26099 })
                Assert.False(On(architecture, build, "3.1.0"), $"{architecture} {build}");
            // Load is off with any other SDK, newer ones too, and in the direct build.
            Assert.False(On(architecture, 26300, "3.0.3"));
            Assert.False(On(architecture, 26300, "3.1.1"));
            Assert.False(On(architecture, 26300, "3.1.0", RuntimeChannel.Direct));
        }
        Assert.False(On(RuntimeArchitecture.Unknown, 26300, "3.1.0"));
        Assert.True(ImageLoadQualification.IsProvenWith("3.1.0"));
        Assert.False(ImageLoadQualification.IsProvenWith("3.0.3"));

        static bool On(RuntimeArchitecture architecture, int? build, string sdk, RuntimeChannel channel = RuntimeChannel.Store) =>
            ImageLoadQualification.IsHostQualified(channel, architecture, build, sdk);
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
            Context(RuntimeArchitecture.Unknown, 26300, "3.1.0"), Context(RuntimeArchitecture.X64, 26099, "3.1.0"),
            Context(RuntimeArchitecture.X64, 26300, "3.1.0", RuntimeChannel.Direct), Context(RuntimeArchitecture.X64, 26300, "3.1.0", wslc: "3.0.9")
        })
            Assert.Equal(
                "Loading saved images requires Store on x64 or ARM64, Windows build 26100 or later and WSLc client and runtime " +
                "3.1.0 or later.",
                ImageLoadQualification.UnavailableReason(other));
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
