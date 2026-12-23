using System.Text.RegularExpressions;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// The order in which PodWin lists the tags of a Microsoft Artifact Registry repository. MCR lists them alphabetically, so
/// the first hundred of a large repository are old and rare names and <c>latest</c> comes last. PodWin has the whole list.
/// It puts <c>latest</c> first, then the plain version tags (digits and dots only) from newest to oldest, then every other
/// tag in the order that MCR gave.
/// </summary>
internal static class McrTagOrder
{
    private static readonly Regex versionPattern = new(
        @"\A[0-9]+(?:\.[0-9]+)*\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly IComparer<string[]> versionOrder = Comparer<string[]>.Create(CompareVersions);

    public static List<string> Arrange(IEnumerable<string> names)
    {
        var latest = new List<string>();
        var versions = new List<(string Name, string[] Numbers)>();
        var others = new List<string>();
        foreach (var name in names)
        {
            if (name == "latest")
                latest.Add(name);
            else if (versionPattern.IsMatch(name))
                versions.Add((name, name.Split('.')));
            else
                others.Add(name);
        }
        // Versions that are equal, such as 10.0 and 10.0.0, keep the order of the registry.
        return [.. latest, .. versions.OrderByDescending(version => version.Numbers, versionOrder).Select(version => version.Name), .. others];
    }

    // A missing number counts as zero. The numbers are compared as text, so a number of any length is safe.
    private static int CompareVersions(string[]? left, string[]? right)
    {
        for (var index = 0; index < Math.Max(left!.Length, right!.Length); index++)
        {
            var result = CompareNumbers(index < left.Length ? left[index] : "0", index < right.Length ? right[index] : "0");
            if (result != 0)
                return result;
        }
        return 0;
    }

    private static int CompareNumbers(string left, string right)
    {
        var first = left.AsSpan().TrimStart('0');
        var second = right.AsSpan().TrimStart('0');
        return first.Length != second.Length ? first.Length.CompareTo(second.Length) : first.SequenceCompareTo(second);
    }
}
