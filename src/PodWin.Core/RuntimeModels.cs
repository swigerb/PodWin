namespace PodWin.Core;

public sealed record RuntimeSession(long Id, string Name);

public sealed record RuntimeEnvironment(
    string ClientVersion,
    string ManagerVersion,
    IReadOnlyList<RuntimeSession> Sessions)
{
    public bool MeetsBaseline =>
        RuntimeCapabilities.IsReviewedCliReadClientVersion(ClientVersion) &&
        RuntimeCapabilities.IsReviewedImagePullClientVersion(ClientVersion);
}

public sealed record ContainerSummary(string Id, string Name, string Image, string State, string Status, string Ports);

public sealed record ImageSummary(
    string Id,
    string Repository,
    string Tag,
    string Size,
    DateTimeOffset? CreatedAt = null)
{
    public bool IsDangling =>
        (Repository is "" or "<none>") && (Tag is "" or "<none>");
}

public sealed record Inventory(
    IReadOnlyList<ContainerSummary> Containers,
    IReadOnlyList<ImageSummary> Images,
    DateTimeOffset CapturedAt);

public sealed record ContainerLogs(string StandardOutput, string StandardError);
