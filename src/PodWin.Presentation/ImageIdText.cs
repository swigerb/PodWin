using PodWin.Core;

namespace PodWin.Presentation;

public static class ImageIdText
{
    private const int digestPrefixLength = 7;
    private const int displayLength = 12;

    public static string Shorten(string? id) =>
        ImageUsage.IsFullDigest(id) ? id![digestPrefixLength..(digestPrefixLength + displayLength)] : id ?? "";
}
