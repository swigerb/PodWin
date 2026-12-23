namespace PodWin.Core.ContainerCopy;

/// <summary>
/// The rules for a name that a container sends. A name is only kept when Windows can store it as it is, so that what
/// lands on disk is exactly what the container named, and so that no name reaches anything but its own place.
/// </summary>
internal static class ContainerCopyNames
{
    private static readonly HashSet<string> reservedStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$"
    };

    // The characters that Windows refuses in a name, plus the backslash, which would start a new folder.
    private const string illegalCharacters = "<>:\"/\\|?*";

    // These can disguise the end of a name. A name that uses them can't be read as it is written.
    private static bool IsBidirectionalControl(char value) => value is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    /// <summary>Splits a name from a TAR into the components of a path below the copy's root, or says why it can't.</summary>
    public static ContainerCopyRefusal? TrySplit(
        string name, bool isDirectory, int maxComponentLength, out string[] components)
    {
        components = [];
        if (name.Length == 0)
            return ContainerCopyRefusal.InvalidName;
        if (name[0] == '/')
            return ContainerCopyRefusal.AbsoluteName;
        if (isDirectory && name.EndsWith('/'))
            name = name[..^1];
        else if (name.EndsWith('/'))
            return ContainerCopyRefusal.InvalidName;

        var parts = name.Split('/');
        if (parts.Contains(".."))
            return ContainerCopyRefusal.ParentFolder;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part == ".")
                return ContainerCopyRefusal.InvalidName;
            if (CheckComponent(part, maxComponentLength) is { } refusal)
                return refusal;
        }

        components = parts;
        return null;
    }

    /// <summary>Checks one name between two slashes. Null means that Windows can store it as it is.</summary>
    public static ContainerCopyRefusal? CheckComponent(string component, int maxComponentLength)
    {
        if (component.Length > maxComponentLength)
            return ContainerCopyRefusal.NameTooLong;
        foreach (var value in component)
        {
            if (illegalCharacters.Contains(value) || char.IsControl(value) || IsBidirectionalControl(value))
                return ContainerCopyRefusal.UnstorableName;
        }

        if (IsReservedDevice(component))
            return ContainerCopyRefusal.ReservedName;
        // Windows cuts a trailing dot or space off, so the name on disk would not be the name that was sent.
        return component[^1] is '.' or ' ' ? ContainerCopyRefusal.UnstorableName : null;
    }

    /// <summary>Two names that Windows treats as one name compare equal here.</summary>
    public static string Fold(string component) => component.ToUpperInvariant();

    private static bool IsReservedDevice(string component)
    {
        // The device name counts up to the first dot, so CON.txt and con.tar.gz are devices too.
        var dot = component.IndexOf('.', StringComparison.Ordinal);
        var stem = (dot < 0 ? component : component[..dot]).TrimEnd(' ');
        if (reservedStems.Contains(stem))
            return true;
        return stem.Length == 4 &&
            (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
            (char.IsAsciiDigit(stem[3]) || stem[3] is '\u00B9' or '\u00B2' or '\u00B3');
    }

    /// <summary>The full path of a staged item, to check that Windows tools can still open it.</summary>
    public static int StagedPathLength(string stagingRoot, IReadOnlyList<string> components)
    {
        var length = stagingRoot.Length;
        foreach (var component in components)
            length += 1 + component.Length;
        return length;
    }
}
