using System.Text.Json;
using System.Text.Json.Nodes;

namespace PodWin.Core.Tests;

/// <summary>
/// Changes a document of an OCI layout the way that one hostile fixture needs, and keeps the hash and the size in every
/// document above it right, so that the only thing that is wrong in the archive is the change itself.
/// </summary>
internal static class OciEdit
{
    /// <summary>Gives a blob other bytes. Its name follows, and so do the descriptors that name it, up to index.json.</summary>
    public static void Rewrite(ArchiveModel model, Member blob, byte[] bytes)
    {
        var parents = ParentsOf(model, "sha256:" + TestArchive.Sha256(blob.Data));
        blob.Data = bytes;
        if (blob.Name.StartsWith("blobs/sha256/", StringComparison.Ordinal))
            blob.Name = "blobs/sha256/" + TestArchive.Sha256(bytes);
        foreach (var (parent, root, descriptors) in parents)
        {
            foreach (var descriptor in descriptors)
            {
                descriptor["digest"] = "sha256:" + TestArchive.Sha256(bytes);
                descriptor["size"] = bytes.Length;
            }
            Rewrite(model, parent, TestArchive.Json(root));
        }
    }

    /// <summary>Changes a JSON document that is a blob.</summary>
    public static void EditBlob(ArchiveModel model, Member blob, Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(blob.Data)!.AsObject();
        edit(root);
        Rewrite(model, blob, TestArchive.Json(root));
    }

    /// <summary>
    /// Changes the descriptors that name a blob, in the documents that list it. The blob stays as it is, so the descriptor
    /// and the blob disagree, and the documents above the descriptor are right about the document that holds it.
    /// </summary>
    public static void EditDescriptors(ArchiveModel model, Member blob, Action<JsonObject> edit)
    {
        foreach (var (parent, root, descriptors) in ParentsOf(model, "sha256:" + TestArchive.Sha256(blob.Data)))
        {
            foreach (var descriptor in descriptors)
                edit(descriptor);
            Rewrite(model, parent, TestArchive.Json(root));
        }
    }

    /// <summary>
    /// Adds an image for another platform to the index of platforms of a buildx layout: its blobs come into the archive, and its
    /// manifest is listed in the index.
    /// </summary>
    public static void AddPlatform(ArchiveModel model, TinyImage other)
    {
        var second = ImageArchiveBuilder.OciBuildx(other);
        foreach (var blob in second.Members.Where(member => member.Type == '0' && member.Name.StartsWith("blobs/", StringComparison.Ordinal)))
        {
            if (model.Members.All(member => member.Name != blob.Name))
                model.Members.Add(blob);
        }
        var platform = new JsonObject { ["architecture"] = other.Architecture, ["os"] = other.Os };
        if (other.Variant is not null)
            platform["variant"] = other.Variant;
        var entry = new JsonObject
        {
            ["mediaType"] = "application/vnd.oci.image.manifest.v1+json",
            ["digest"] = "sha256:" + TestArchive.Sha256(second.ImageManifest!.Data),
            ["size"] = second.ImageManifest.Data.Length,
            ["platform"] = platform
        };
        EditBlob(model, model.ImageIndex!, root => root["manifests"]!.AsArray().Add(entry));
    }

    // The JSON documents of the archive that hold a descriptor with the digest, and those descriptors.
    private static List<(Member Parent, JsonNode Root, List<JsonObject> Descriptors)> ParentsOf(ArchiveModel model, string digest)
    {
        var result = new List<(Member, JsonNode, List<JsonObject>)>();
        foreach (var member in model.Members)
        {
            if (member.Type != '0' || member.Data.Length == 0 || member.Data[0] != (byte)'{')
                continue;
            JsonNode? root;
            try { root = JsonNode.Parse(member.Data); }
            catch (Exception exception) when (exception is JsonException or ArgumentException) { continue; }
            if (root is null)
                continue;
            var found = new List<JsonObject>();
            Walk(root, node =>
            {
                if (node["digest"] is JsonValue value && value.TryGetValue<string>(out var text) && text == digest &&
                    node.ContainsKey("size"))
                    found.Add(node);
            });
            if (found.Count > 0)
                result.Add((member, root, found));
        }
        return result;
    }

    private static void Walk(JsonNode? node, Action<JsonObject> visit)
    {
        switch (node)
        {
            case JsonObject obj:
                visit(obj);
                foreach (var pair in obj)
                    Walk(pair.Value, visit);
                break;
            case JsonArray array:
                foreach (var item in array)
                    Walk(item, visit);
                break;
        }
    }
}
