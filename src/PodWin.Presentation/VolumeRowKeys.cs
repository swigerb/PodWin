using System.Security.Cryptography;
using System.Text;
using PodWin.Core;

namespace PodWin.Presentation;

public static class VolumeRowKeys
{
    public const string RowPrefix = "VolumesRow_";
    public const string DetailsPrefix = "VolumesRowDetails_";
    public const string ActionsPrefix = "VolumesRowActions_";
    public const string MorePrefix = "VolumesRowMore_";
    public const string DeletePrefix = "VolumesRowDelete_";
    public const string ActionsCellPrefix = "VolumesRowActionsCell_";
    public const string NameCellPrefix = "VolumesNameCell_";
    public const string DriverCellPrefix = "VolumesDriverCell_";
    public const string ScopeCellPrefix = "VolumesScopeCell_";
    public const string MountpointCellPrefix = "VolumesMountpointCell_";
    public const string SizeCellPrefix = "VolumesSizeCell_";

    public static string Row(string key) => RowPrefix + key;

    public static string Details(string key) => DetailsPrefix + key;
    public static string More(string key) => MorePrefix + key;
    public static string NameCell(string key) => NameCellPrefix + key;
    public static string DriverCell(string key) => DriverCellPrefix + key;
    public static string ScopeCell(string key) => ScopeCellPrefix + key;
    public static string MountpointCell(string key) => MountpointCellPrefix + key;
    public static string SizeCell(string key) => SizeCellPrefix + key;

    public static string[] Assign(IReadOnlyList<VolumeSummary> rows)
    {
        var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var keys = new string[rows.Count];
        for (var index = 0; index < rows.Count; index++)
        {
            var name = rows[index].Name;
            if (!groups.TryGetValue(name, out var members))
                groups[name] = members = [];
            members.Add(index);
        }

        foreach (var (name, members) in groups)
        {
            var ranked = members
                .OrderBy(index => rows[index].Driver, StringComparer.Ordinal)
                .ThenBy(index => rows[index].Scope, StringComparer.Ordinal)
                .ThenBy(index => rows[index].Mountpoint, StringComparer.Ordinal)
                .ThenBy(index => rows[index].Size, StringComparer.Ordinal)
                .ThenBy(index => index)
                .ToArray();
            var key = Fallback(name);
            for (var rank = 0; rank < ranked.Length; rank++)
                keys[ranked[rank]] = rank == 0 ? key : $"{key}-{rank + 1}";
        }
        return keys;
    }

    internal static string Fallback(string? name) =>
        "name-" + Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(name ?? string.Empty)))[..16];
}
