using System.Formats.Tar;
using System.IO.Compression;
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
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(ArchiveLayouts.Pack(layout, model)));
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
    [MemberData(nameof(Layouts))]
    public void ALayerThatEndsWithOneEmptyBlockIsAValidLayer(string layout)
    {
        // Go takes one empty block and the end of the file as the end of a tar archive, and so do some tools that write one.
        var oneBlock = new TinyImage { Layers = [image.Layers[0], image.Layers[1][..^512], image.Layers[2]] };
        AssertSameBytes(ArchiveRun.Expected(oneBlock), ArchiveRun.Output(ArchiveLayouts.Build(layout, oneBlock)));
    }

    [Fact]
    public void TheConfigThatJibWritesIsNamedConfigJson()
    {
        // Jib writes manifest.json, config.json and a <hash>.tar.gz for each layer.
        var packed = image with { StoreLayer = (_, bytes) => TestArchive.Gzip(bytes) };
        var model = ImageArchiveBuilder.Flat(packed);
        model.Manifest.Data = TestArchive.Utf8(
            System.Text.Encoding.UTF8.GetString(model.Manifest.Data).Replace(model.Config.Name, "config.json", StringComparison.Ordinal));
        model.Config.Name = "config.json";

        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Fact]
    public void ALayerWithATarZstNameThatIsAPlainTarIsReadByItsBytes()
    {
        // The name of a layer does not decide how it is read, so a plain tar is a plain tar whatever the name says.
        var model = ImageArchiveBuilder.Flat(image);
        var layer = model.Layers[1];
        var old = layer.Name;
        layer.Name += ".zst";
        model.Manifest.Data = TestArchive.Utf8(
            System.Text.Encoding.UTF8.GetString(model.Manifest.Data).Replace(old, layer.Name, StringComparison.Ordinal));

        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void ATarOfAFolderWithDotSlashNamesIsTheSameImageInEveryLayout(string layout)
    {
        // `tar -C folder .` writes the folder itself first and starts every name with "./". The names in the manifest do not.
        var model = ArchiveLayouts.Model(layout, image);
        foreach (var member in model.Members)
            member.Name = "./" + member.Name;
        model.Members.Insert(0, Member.Dir("."));

        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(ArchiveLayouts.Pack(layout, model)));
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
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(ArchiveLayouts.Pack(layout, model)));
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

    [Theory]
    [InlineData(4096, true)]
    [InlineData(4097, false)]
    public void ALayerLinkWhoseTargetIsAsLongAsTheReaderKeepsIsFollowedAndALongerOneIsNot(int length, bool followed)
    {
        var repeated = new TinyImage { Layers = [image.Layers[0], image.Layers[1], image.Layers[0]] };
        var model = ImageArchiveBuilder.DockerLegacy(repeated);
        var link = model.Layers[2];

        // Parts that are a dot, and one that goes down and up again, make the text as long as wanted and lead to the same place.
        var padding = length - ("../" + model.Layers[0].Name).Length;
        var parts = padding % 2 == 0 ? "" : "x/../";
        parts += string.Concat(Enumerable.Repeat("./", (padding - parts.Length) / 2));
        var target = "../" + parts + model.Layers[0].Name;
        Assert.Equal(length, target.Length);
        // A target of more than 100 bytes needs a PAX record, which comes before the entry that it is for.
        link.Link = "";
        model.Members.Insert(
            model.Members.IndexOf(link), Member.Bytes(new RawTar().Pax(("linkpath", target)).ToArray(endBlocks: 0)));

        if (followed)
            AssertSameBytes(ArchiveRun.Expected(repeated), ArchiveRun.Output(model.ToTar()));
        else
        {
            var refusal = ArchiveRun.Refusal(model.ToTar());
            Assert.Equal((ImageArchiveRefusal.LinkOutsideArchive, 3), (refusal.Reason, refusal.Layer));
        }
    }

    [Theory]
    [InlineData("z", true)]
    [InlineData("\u007F", true)]
    [InlineData("\u0080", false)]
    [InlineData("\u00E9", false)]
    public void APropertyNameInTheConfigIsAcceptedUpToTheLastCharacterOfAsciiAndNotBeyondIt(string name, bool accepted)
    {
        var text = System.Text.Encoding.UTF8.GetString(image.Config).Replace("\"os\":\"linux\"", $"\"os\":\"linux\",\"{name}\":1", StringComparison.Ordinal);
        var archive = ArchiveLayouts.Build("flat", image with { ConfigOverride = TestArchive.Utf8(text) });

        if (accepted)
            AssertSameBytes(ArchiveRun.Expected(image with { ConfigOverride = TestArchive.Utf8(text) }), ArchiveRun.Output(archive));
        else
            Assert.Equal(ImageArchiveRefusal.ConfigInvalid, ArchiveRun.Refusal(archive).Reason);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void ANameOutsideAsciiInAMapThatPodWinDoesNotReadAsAnObjectIsAccepted(string layout)
    {
        // Go reads a map by the exact name, and PodWin reads no name of a map but two. Labels may hold any text.
        var withLabel = System.Text.Encoding.UTF8.GetString(image.Config)
            .Replace("\"config\":{", "\"config\":{\"Labels\":{\"caf\u00E9\":\"\u00FC\"},", StringComparison.Ordinal);
        var labeled = image with { ConfigOverride = TestArchive.Utf8(withLabel) };

        AssertSameBytes(ArchiveRun.Expected(labeled), ArchiveRun.Output(ArchiveLayouts.Build(layout, labeled)));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void GzipLayersAtEveryLevelAreRead(string layout)
    {
        var levels = new[] { CompressionLevel.Optimal, CompressionLevel.NoCompression, CompressionLevel.Fastest };
        var packed = image with { StoreLayer = (index, bytes) => TestArchive.Gzip(bytes, levels[index % levels.Length]) };
        var archive = ArchiveLayouts.Build(layout, packed);
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(archive));
        Assert.True(ArchiveRun.Plan(archive).Facts.Compression.HasFlag(ImageArchiveCompression.Layers));
    }

    [Theory]
    [InlineData("oci-podman", true)]
    [InlineData("oci-buildx", true)]
    [InlineData("oci-podman", false)]
    [InlineData("oci-buildx", false)]
    public void TheMediaTypeOfAnOciLayerDoesNotDecideHowItIsRead(string layout, bool gzipBlob)
    {
        // The descriptor says the other kind than what the blob is. What counts is the bytes, as for Docker's own loader.
        var packed = image with { StoreLayer = gzipBlob ? new Func<int, byte[], byte[]>((_, bytes) => TestArchive.Gzip(bytes)) : null };
        var model = ArchiveLayouts.Model(layout, packed);
        OciEdit.EditBlob(model, model.ImageManifest!, root =>
        {
            foreach (var descriptor in root["layers"]!.AsArray())
            {
                descriptor!["mediaType"] = gzipBlob
                    ? "application/vnd.oci.image.layer.v1.tar"
                    : "application/vnd.oci.image.layer.v1.tar+gzip";
            }
        });
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    private static JsonObject PlatformEntry(string architecture, string? variant = null, string fill = "c")
    {
        var platform = new JsonObject { ["architecture"] = architecture, ["os"] = "linux" };
        if (variant is not null)
            platform["variant"] = variant;
        return new()
        {
            ["mediaType"] = "application/vnd.oci.image.manifest.v1+json",
            ["digest"] = "sha256:" + new string(fill[0], 64),
            ["size"] = 100,
            ["platform"] = platform
        };
    }

    [Theory]
    [InlineData(RuntimeArchitecture.X64, "amd64")]
    [InlineData(RuntimeArchitecture.Arm64, "arm64")]
    public void TheImageForThisPcIsTakenFromAnIndexOfSeveralPlatforms(RuntimeArchitecture host, string wanted)
    {
        var amd64 = new TinyImage { Layers = [image.Layers[0], image.Layers[2]] };
        var arm64 = new TinyImage { Architecture = "arm64", Variant = "v8", Layers = [image.Layers[1]] };
        var model = ImageArchiveBuilder.OciBuildx(amd64);
        var other = ImageArchiveBuilder.OciBuildx(arm64);
        // The blobs of the second image are in the archive too, and its manifest is listed in the index of platforms.
        foreach (var blob in other.Members.Where(member => member.Type == '0' && member.Name.StartsWith("blobs/", StringComparison.Ordinal)))
        {
            if (model.Members.All(member => member.Name != blob.Name))
                model.Members.Add(blob);
        }
        var entry = PlatformEntry("arm64", "v8");
        entry["digest"] = "sha256:" + TestArchive.Sha256(other.ImageManifest!.Data);
        entry["size"] = other.ImageManifest.Data.Length;
        OciEdit.EditBlob(model, model.ImageIndex!, root => root["manifests"]!.AsArray().Add(entry));

        var archive = model.ToTar();
        var expected = wanted == "amd64" ? amd64 : arm64;
        AssertSameBytes(ArchiveRun.Expected(expected), ArchiveRun.Output(archive, host: host));
        Assert.Equal(wanted, ArchiveRun.Plan(archive, host: host).Facts.Architecture);
    }

    // Each row names the PC, so the machine that runs the test does not decide. The image of the archive is for s390x, and the
    // index lists one more platform whose blobs are not in the archive. When that platform is the other PC's, this PC has no
    // image and the index is refused. When it is this PC's, its blobs are missing, so one archive is refused one way on a PC
    // and the other way on the other PC.
    [Theory]
    [InlineData(RuntimeArchitecture.X64, "arm64", ImageArchiveRefusal.NoPlatformForThisPc, "linux/arm64, linux/s390x")]
    [InlineData(RuntimeArchitecture.Arm64, "amd64", ImageArchiveRefusal.NoPlatformForThisPc, "linux/amd64, linux/s390x")]
    [InlineData(RuntimeArchitecture.X64, "amd64", ImageArchiveRefusal.MissingMember, null)]
    [InlineData(RuntimeArchitecture.Arm64, "arm64", ImageArchiveRefusal.MissingMember, null)]
    public void ThePcThatIsNamedDecidesWhetherAnIndexOfPlatformsHasAnImageForIt(
        RuntimeArchitecture host, string listed, ImageArchiveRefusal expected, string? detail)
    {
        var model = ImageArchiveBuilder.OciBuildx(image);
        OciEdit.EditBlob(model, model.ImageIndex!, root =>
        {
            var entries = root["manifests"]!.AsArray();
            entries[0]!["platform"]!["architecture"] = "s390x";
            entries.Add(PlatformEntry(listed));
        });

        var refusal = ArchiveRun.Refusal(model.ToTar(), host: host);

        Assert.Equal((expected, detail), (refusal.Reason, refusal.Detail));
    }

    [Fact]
    public void AnImageForAnotherPlatformThatIsNotInTheArchiveIsNotNeeded()
    {
        // A store that holds one platform exports an index with more, and only this PC's image is in the archive.
        var model = ImageArchiveBuilder.OciBuildx(image);
        OciEdit.EditBlob(model, model.ImageIndex!, root => root["manifests"]!.AsArray().Add(PlatformEntry("arm64", "v8")));
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Fact]
    public void AnIndexThatListsAnotherPlatformWithoutItsBlobsIsNotSeveralPlatformsWhenTheImageIsTooLarge()
    {
        var model = ImageArchiveBuilder.OciBuildx(image);
        OciEdit.EditBlob(model, model.ImageIndex!, root => root["manifests"]!.AsArray().Add(PlatformEntry("arm64", "v8")));
        var limits = ImageArchiveLimits.Default with { MaxLayerEntries = 5 };

        Assert.Equal(ImageArchiveRefusal.TooManyEntries, ArchiveRun.Refusal(model.ToTar(), limits).Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeveralPlatformsThatAreTooLargeTogetherAreToldWhateverTheOrderOfTheMembers(bool reversed)
    {
        // The first image has 11 entries and the second 3. The limit lets each pass, and not both. The index may come before
        // or after the layers that go over.
        var model = ImageArchiveBuilder.OciBuildx(new TinyImage { Layers = [image.Layers[0], image.Layers[2]] });
        OciEdit.AddPlatform(model, new TinyImage { Architecture = "arm64", Variant = "v8", Layers = [image.Layers[1]] });
        if (reversed)
            model.Members.Reverse();
        var limits = ImageArchiveLimits.Default with { MaxLayerEntries = 12 };

        Assert.Equal(ImageArchiveRefusal.SeveralPlatformsTooLarge, ArchiveRun.Refusal(model.ToTar(), limits).Reason);
        // Under the limit the same archive is read, and the image for this PC is the one that comes out.
        AssertSameBytes(
            ArchiveRun.Expected(new TinyImage { Layers = [image.Layers[0], image.Layers[2]] }),
            ArchiveRun.Output(model.ToTar(), ImageArchiveLimits.Default with { MaxLayerEntries = 14 }));
    }

    [Fact]
    public void ASinglePlatformThatIsNotThisPcIsAcceptedAndSaysSo()
    {
        var arm = new TinyImage { Architecture = "arm64", Variant = "v8" };
        var facts = ArchiveRun.Plan(ImageArchiveBuilder.OciBuildx(arm).ToTar()).Facts;
        Assert.Equal(("arm64", "v8", ArchitectureSupport.NotSupported), (facts.Architecture, facts.Variant, facts.ThisPc));
    }

    [Fact]
    public void TheNameOfContainerdWinsOverTheReferenceName()
    {
        var model = ImageArchiveBuilder.OciBuildx(image);
        var index = JsonNode.Parse(model.Manifest.Data)!.AsObject();
        foreach (var descriptor in index["manifests"]!.AsArray())
            descriptor!["annotations"]!["org.opencontainers.image.ref.name"] = "other.invalid/elsewhere:v9";
        model.Manifest.Data = TestArchive.Json(index);
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
    }

    [Fact]
    public void ADescriptorThatNamesADigestAddsNoTagAndAnotherUnnamedImageIsIgnored()
    {
        var model = ImageArchiveBuilder.OciPodman(image);
        var index = JsonNode.Parse(model.Manifest.Data)!.AsObject();
        var manifests = index["manifests"]!.AsArray();
        manifests.Add(new JsonObject
        {
            ["mediaType"] = "application/vnd.oci.image.manifest.v1+json",
            ["digest"] = "sha256:" + TestArchive.Sha256(model.ImageManifest!.Data),
            ["size"] = model.ImageManifest.Data.Length,
            ["annotations"] = new JsonObject { ["io.containerd.image.name"] = "example.invalid/base@sha256:" + new string('c', 64) }
        });
        manifests.Add(new JsonObject
        {
            ["mediaType"] = "application/vnd.oci.image.manifest.v1+json",
            ["digest"] = "sha256:" + new string('9', 64),
            ["size"] = 10
        });
        model.Manifest.Data = TestArchive.Json(index);
        AssertSameBytes(ArchiveRun.Expected(image), ArchiveRun.Output(model.ToTar()));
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
