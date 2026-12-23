using System.Formats.Tar;
using System.Text.Json.Nodes;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

public sealed class ImageArchiveFormatsTests
{
    public static TheoryData<string> Layouts => ArchiveLayouts.Names();

    private static readonly TinyImage image = new();

    [Theory]
    [MemberData(nameof(Layouts))]
    public void EveryLayoutGivesTheSameOutputFileByteForByte(string layout)
    {
        var output = ArchiveRun.Output(ArchiveLayouts.Build(layout, image));
        AssertSameBytes(ArchiveRun.Expected(image), output);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void TheCheckNamesTheImage(string layout)
    {
        var facts = ArchiveRun.Plan(ArchiveLayouts.Build(layout, image)).Facts;

        // The tags come in a fixed order, whatever order the archive lists them in.
        Assert.Equal(["example.invalid/base:local", "example.invalid/base:v2"], facts.Tags);
        Assert.Equal(("linux", "amd64", null), (facts.System, facts.Architecture, facts.Variant));
        Assert.Equal(ArchitectureSupport.Supported, facts.ThisPc);
        Assert.Equal(3, facts.LayerCount);
        Assert.Equal(image.Layers.Sum(layer => (long)layer.Length), facts.UnpackedBytes);
        Assert.Equal(ArchiveLayouts.FormatOf(layout), facts.Format);
        Assert.Equal(ArchiveLayouts.CompressionOf(layout), facts.Compression);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void TheOutputIsAPlainUstarArchiveInAFixedOrderWithFixedTimes(string layout)
    {
        var output = ArchiveRun.Output(ArchiveLayouts.Build(layout, image));
        using var stream = new MemoryStream(output);
        using var reader = new TarReader(stream);
        var names = new List<string>();
        while (reader.GetNextEntry() is { } entry)
        {
            Assert.Equal(TarEntryFormat.Ustar, entry.Format);
            Assert.Equal(TarEntryType.RegularFile, entry.EntryType);
            Assert.Equal(DateTimeOffset.UnixEpoch, entry.ModificationTime);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead, entry.Mode);
            Assert.Equal((0, 0), (entry.Uid, entry.Gid));
            names.Add(entry.Name);
        }

        var configHash = TestArchive.Sha256(image.Config);
        Assert.Equal(
            ["sha256:" + configHash, .. image.Layers.Select(layer => TestArchive.Sha256(layer) + ".tar"), "manifest.json"],
            names);
        // Two empty blocks end the archive, and nothing follows them.
        Assert.True(output.AsSpan(^1024..).ToArray().All(value => value == 0));
        Assert.Equal(0, output.Length % 512);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void TheConfigAndTheLayersAreCopiedUnchanged(string layout)
    {
        var output = ArchiveRun.Output(ArchiveLayouts.Build(layout, image));
        using var reader = new TarReader(new MemoryStream(output));
        var contents = new Dictionary<string, byte[]>();
        while (reader.GetNextEntry() is { } entry)
        {
            using var data = new MemoryStream();
            entry.DataStream!.CopyTo(data);
            contents[entry.Name] = data.ToArray();
        }

        Assert.Equal(image.Config, contents["sha256:" + TestArchive.Sha256(image.Config)]);
        foreach (var layerBytes in image.Layers)
            Assert.Equal(layerBytes, contents[TestArchive.Sha256(layerBytes) + ".tar"]);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void TheOrderOfTheMembersInTheInputDoesNotChangeTheOutput(string layout)
    {
        var model = ArchiveLayouts.Model(layout, image);
        model.Members.Reverse();
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void ALayerThatAppearsTwiceIsWrittenOnce(string layout)
    {
        var layers = image.Layers;
        var repeated = new TinyImage { Layers = [layers[0], layers[1], layers[0]] };
        var archive = ArchiveLayouts.Build(layout, repeated);
        var output = ArchiveRun.Output(archive);

        AssertSameBytes(ArchiveRun.Expected(repeated), output);
        using var reader = new TarReader(new MemoryStream(output));
        var names = new List<string>();
        while (reader.GetNextEntry() is { } entry)
            names.Add(entry.Name);
        Assert.Equal(4, names.Count);
        Assert.Equal(3, ArchiveRun.Plan(archive).Facts.LayerCount);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void AnEmptyLayerIsAValidLayer(string layout)
    {
        var empty = new byte[1024];
        var plain = new TinyImage { Layers = [image.Layers[0], empty] };
        AssertSameBytes(ArchiveRun.Expected(plain), ArchiveRun.Output(ArchiveLayouts.Build(layout, plain)));
    }

    [Theory]
    [InlineData(RuntimeArchitecture.X64, "amd64", null, ArchitectureSupport.Supported)]
    [InlineData(RuntimeArchitecture.X64, "arm64", "v8", ArchitectureSupport.NotSupported)]
    [InlineData(RuntimeArchitecture.Arm64, "arm64", "v8", ArchitectureSupport.Supported)]
    [InlineData(RuntimeArchitecture.Arm64, "arm64", null, ArchitectureSupport.Supported)]
    [InlineData(RuntimeArchitecture.Arm64, "amd64", null, ArchitectureSupport.NotSupported)]
    [InlineData(RuntimeArchitecture.X64, "s390x", null, ArchitectureSupport.NotSupported)]
    [InlineData(RuntimeArchitecture.Unknown, "amd64", null, ArchitectureSupport.Unknown)]
    public void AnImageForAnotherArchitectureIsAcceptedAndSaysSo(
        RuntimeArchitecture host, string architecture, string? variant, ArchitectureSupport expected)
    {
        var other = new TinyImage { Architecture = architecture, Variant = variant };
        var facts = ArchiveRun.Plan(ImageArchiveBuilder.Flat(other).ToTar(), host: host).Facts;
        Assert.Equal((architecture, variant, expected), (facts.Architecture, facts.Variant, facts.ThisPc));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void MembersThatTheManifestDoesNotUseAreIgnored(string layout)
    {
        var model = ArchiveLayouts.Model(layout, image);
        model.Members.Insert(0, Member.Dir("docs"));
        model.Members.Insert(1, Member.File("docs/README", [1, 2, 3]));
        // Nothing reads this link, so where it points does not matter.
        model.Members.Insert(2, Member.Symlink("shortcut", "../../etc/passwd"));
        model.Members.Add(Member.File("notes.txt", TestArchive.Utf8("{}")));
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Theory]
    [InlineData("symbolic")]
    [InlineData("hard")]
    [InlineData("dots-in-the-target")]
    [InlineData("link-before-its-target")]
    public void ALayerThatIsALinkToAnotherLayerFileIsFollowed(string kind)
    {
        // Docker before 25 saves a layer that the image has twice as a link to the file of the first folder.
        var repeated = new TinyImage { Layers = [image.Layers[0], image.Layers[1], image.Layers[0]] };
        var model = ImageArchiveBuilder.DockerLegacy(repeated);
        var link = model.Layers[2];
        Assert.Equal('2', link.Type);
        switch (kind)
        {
            case "hard":
                link.Type = '1';
                link.Link = model.Layers[0].Name;
                break;
            case "dots-in-the-target":
                link.Link = "../" + model.Layers[0].Name.Replace("/", "/./", StringComparison.Ordinal);
                break;
            case "link-before-its-target":
                model.Members.Remove(link);
                model.Members.Insert(0, link);
                break;
        }

        AssertSameBytes(ArchiveRun.Expected(repeated), ArchiveRun.Output(model.ToTar()));
        Assert.Equal(3, ArchiveRun.Plan(model.ToTar()).Facts.LayerCount);
    }

    [Fact]
    public void WhatDockerWritesNextToTheBlobsIsNotRead()
    {
        // index.json, oci-layout and repositories are for other readers: Docker's own loader reads manifest.json.
        var model = ImageArchiveBuilder.DockerBlobs(image);
        model.Find("index.json").Data = TestArchive.Utf8("{\"manifests\": this is not even json");
        model.Find("oci-layout").Data = [0xFF, 0xFE];
        model.Members.Remove(model.Find("repositories"));
        model.Members.Remove(model.Find("blobs/"));
        model.Members.Remove(model.Find("blobs/sha256/"));
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Fact]
    public void ABlobThatNothingUsesIsNotJudgedEvenWhenItIsADamagedLayer()
    {
        var model = ImageArchiveBuilder.DockerBlobs(image);
        // A layer of another platform that was cut short, and a blob that is not a layer at all.
        var cut = image.Layers[1][..2000];
        model.Members.Insert(2, Member.File("blobs/sha256/" + TestArchive.Sha256(cut), cut));
        var junk = new byte[3000];
        junk[0] = 7;
        model.Members.Insert(3, Member.File("blobs/sha256/" + TestArchive.Sha256(junk), junk));
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Fact]
    public void ALayerSourcesEntryWithoutUrlsDoesNotMakeALayerForeign()
    {
        // Docker lists every layer in LayerSources, with an empty list of URLs when it has none.
        var model = ImageArchiveBuilder.DockerBlobs(image);
        var manifest = JsonNode.Parse(model.Manifest.Data)!.AsArray();
        foreach (var source in manifest[0]!["LayerSources"]!.AsObject())
            source.Value!["urls"] = new JsonArray();
        model.Manifest.Data = TestArchive.Utf8(manifest.ToJsonString());
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    internal static void AssertSameBytes(byte[] expected, byte[] actual)
    {
        var length = Math.Min(expected.Length, actual.Length);
        var difference = expected.AsSpan(0, length).CommonPrefixLength(actual.AsSpan(0, length));
        Assert.True(
            expected.Length == actual.Length && difference == length,
            $"The files differ: first at byte {difference}, lengths {expected.Length} and {actual.Length}.");
    }
}
