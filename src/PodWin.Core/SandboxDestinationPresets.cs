using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

/// <summary>
/// A visible list of exact host names that a person can allow for agent sandboxes in one step. The name is a fixed
/// identifier and is never translated. The version rises whenever the hosts change, so a person who allowed version 1
/// is asked again before version 2 is used. A preset holds no wildcard and only HTTPS on port 443 is ever allowed.
/// </summary>
public sealed class SandboxDestinationPreset
{
    public SandboxDestinationPreset(string name, int version, ImmutableArray<string> hosts)
    {
        SandboxDestinationSelection.ValidateName(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        var listed = hosts.IsDefault ? ImmutableArray<string>.Empty : hosts;
        var policy = new NetworkPolicy(listed);
        if (policy.AllowedHosts.Any(NetworkPolicy.IsWildcard) ||
            !policy.AllowedHosts.SequenceEqual(listed, StringComparer.Ordinal))
            throw new ArgumentException("A preset lists exact host names in their canonical form.", nameof(hosts));
        Name = name;
        Version = version;
        Hosts = policy.AllowedHosts;
    }

    public string Name { get; }
    public int Version { get; }
    public ImmutableArray<string> Hosts { get; }
    public NetworkPolicy Policy => new(Hosts);
}

/// <summary>
/// What a person chose, as it is saved: the preset's name and version. The hosts are saved beside it. The name
/// <see cref="SandboxDestinationPresets.CustomName"/> marks hosts that the person added one by one.
/// </summary>
public sealed record SandboxDestinationSelection
{
    public SandboxDestinationSelection(string name, int version)
    {
        ValidateName(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        Name = name;
        Version = version;
    }

    /// <summary>The saved choice for hosts that the person added one by one.</summary>
    public static SandboxDestinationSelection Custom { get; } = new(SandboxDestinationPresets.CustomName, 1);

    public string Name { get; }
    public int Version { get; }

    internal static void ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 32 || !name.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("A preset name is 1 to 32 ASCII letters and digits.", nameof(name));
    }
}

public static class SandboxDestinationPresets
{
    public const string DenyAllName = "DenyAll";
    public const string PackageRegistriesName = "PackageRegistries";
    public const string GitHubDocsName = "GitHubDocs";

    /// <summary>The saved name of Custom Approved Hosts. It marks hosts that the person added one by one. It is not a preset.</summary>
    public const string CustomName = "Custom";

    /// <summary>
    /// GitHub + Docs is built and tested but stays out of the list that people see until the owner agrees to its
    /// hosts. It would open the GitHub hosts that git, the GitHub API and release downloads use, and six
    /// documentation sites. Set this constant to true to show it.
    /// </summary>
    public const bool ShowGitHubDocs = false;

    public static SandboxDestinationPreset DenyAll { get; } = new(DenyAllName, 1, []);

    // Version 1 never shipped, because the switch has always been off, so removing hosts from it does not raise the version.
    // The Go mirror (proxy.golang.org and sum.golang.org) is not in this list: it fetches an unknown module from the origin
    // that the module path names, so a program could make it send an HTTPS GET with a chosen host and path to any public
    // server, and exact-host rules cannot close that channel. A person who wants Go adds those hosts one by one.
    public static SandboxDestinationPreset PackageRegistries { get; } = new(
        PackageRegistriesName, 1,
        [
            "registry.npmjs.org",
            "pypi.org", "files.pythonhosted.org",
            "api.nuget.org",
            "crates.io", "index.crates.io", "static.crates.io"
        ]);

    // pkg.go.dev is not in this list for the reason that the Go mirror is not in the list above: it fetches a module from the
    // origin that the requested module path names. This version never shipped (the preset is hidden and the switch is off), so
    // taking the host out does not raise the version.
    public static SandboxDestinationPreset GitHubDocs { get; } = new(
        GitHubDocsName, 1,
        [
            "github.com", "api.github.com", "codeload.github.com",
            "objects.githubusercontent.com", "raw.githubusercontent.com",
            "docs.github.com", "learn.microsoft.com", "docs.python.org", "developer.mozilla.org",
            "nodejs.org", "docs.rs"
        ]);

    /// <summary>The presets that people can choose from, in the order they are shown. Deny All comes first.</summary>
    public static ImmutableArray<SandboxDestinationPreset> Listed { get; } = ListedFor(ShowGitHubDocs);

    internal static ImmutableArray<SandboxDestinationPreset> ListedFor(bool showGitHubDocs) =>
        showGitHubDocs ? [DenyAll, PackageRegistries, GitHubDocs] : [DenyAll, PackageRegistries];

    /// <summary>
    /// The listed preset whose hosts are exactly these hosts, in any order. A sandbox keeps only its hosts, so its card names
    /// the preset by comparing them. Deny All and a list that matches no preset have no match.
    /// </summary>
    public static SandboxDestinationPreset? Match(IEnumerable<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        var set = new HashSet<string>(hosts, StringComparer.Ordinal);
        return Listed.FirstOrDefault(preset => !preset.Hosts.IsEmpty && preset.Hosts.Length == set.Count &&
            set.SetEquals(preset.Hosts));
    }

    /// <summary>
    /// The one listed preset that has every one of these hosts, so that a card can name the network of a sandbox by the preset
    /// that it narrows: an agent may ask for only some of a preset's hosts, and the person did not choose Custom Approved Hosts
    /// for that. Null for no host, for a host that no listed preset has, for hosts that belong to different presets, and for
    /// a host that more than one listed preset has.
    /// </summary>
    public static SandboxDestinationPreset? Containing(IEnumerable<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        var set = new HashSet<string>(hosts, StringComparer.Ordinal);
        if (set.Count == 0)
            return null;
        var containing = Listed.Where(preset => !preset.Hosts.IsEmpty && set.IsSubsetOf(preset.Hosts)).Take(2).ToArray();
        return containing.Length == 1 ? containing[0] : null;
    }

    /// <summary>Finds a built preset by its saved name, listed or not. Custom Approved Hosts is not a preset.</summary>
    public static SandboxDestinationPreset? Find(string? name) => name switch
    {
        DenyAllName => DenyAll,
        PackageRegistriesName => PackageRegistries,
        GitHubDocsName => GitHubDocs,
        _ => null
    };
}

public enum SandboxDestinationChoiceKind
{
    /// <summary>No host is in force. Saved hosts that no saved choice explains are kept, not in force.</summary>
    DenyAll,

    /// <summary>The saved hosts are the hosts of a preset in this version of PodWin.</summary>
    Preset,

    /// <summary>A preset was chosen, and this version of PodWin lists other hosts for it. The saved hosts stay in force.</summary>
    PresetChanged,

    /// <summary>Hosts that the person added one by one.</summary>
    Custom
}

/// <param name="Preset">The preset as this version of PodWin lists it. Null for Deny All and Custom.</param>
/// <param name="Added">Hosts that this version lists and the person has not allowed. Empty unless PresetChanged.</param>
/// <param name="Removed">Hosts that the person allowed and this version no longer lists. Empty unless PresetChanged.</param>
public sealed record SandboxDestinationChoice(
    SandboxDestinationChoiceKind Kind,
    SandboxDestinationPreset? Preset,
    ImmutableArray<string> Added,
    ImmutableArray<string> Removed)
{
    /// <summary>
    /// Reads the saved hosts and the saved choice. No host is Deny All. Hosts are Custom only when the saved choice says that
    /// the person added them one by one, and a preset only when the saved choice names a preset that PodWin builds. Hosts
    /// that no saved choice explains (no choice, Deny All, a name that this version does not know) are Deny All: they are
    /// not in force. A saved preset whose current hosts differ from the saved hosts can only come from an update of
    /// PodWin, because any change by hand makes the choice Custom.
    /// </summary>
    public static SandboxDestinationChoice Evaluate(
        SandboxDestinationSelection? saved, ImmutableArray<string> savedHosts)
    {
        var hosts = savedHosts.IsDefault ? [] : savedHosts;
        if (hosts.IsEmpty)
            return new(SandboxDestinationChoiceKind.DenyAll, null, [], []);
        if (saved?.Name == SandboxDestinationPresets.CustomName)
            return new(SandboxDestinationChoiceKind.Custom, null, [], []);
        var preset = saved is null ? null : SandboxDestinationPresets.Find(saved.Name);
        if (preset is null || preset.Hosts.IsEmpty)
            return new(SandboxDestinationChoiceKind.DenyAll, null, [], []);

        var current = preset.Hosts;
        var added = current.Except(hosts, StringComparer.Ordinal).ToImmutableArray();
        var removed = hosts.Except(current, StringComparer.Ordinal).ToImmutableArray();
        return added.IsEmpty && removed.IsEmpty
            ? new(SandboxDestinationChoiceKind.Preset, preset, [], [])
            : new(SandboxDestinationChoiceKind.PresetChanged, preset, added, removed);
    }
}

/// <summary>
/// What the saved settings mean for agents, read in one place: the choice, the hosts in force, and the hosts that the person
/// typed and that are saved but not in force. Every consumer of "which hosts may an agent get" reads this and nothing else.
/// A preset that this version of PodWin does not list keeps its hosts in force and reads as Custom. Hosts that no saved
/// choice explains are not in force, and they are kept beside the typed list so that the person can review and allow them.
/// </summary>
/// <param name="InForce">The hosts that new sandboxes can be given. Empty for Deny All.</param>
/// <param name="Kept">Saved hosts that are not in force. They come back only through a review and an approval.</param>
public sealed record SandboxDestinationState(
    SandboxDestinationChoice Choice, ImmutableArray<string> InForce, ImmutableArray<string> Kept)
{
    public static SandboxDestinationState Read(
        SandboxDestinationSelection? saved, ImmutableArray<string> savedHosts, ImmutableArray<string> keptHosts)
    {
        var hosts = savedHosts.IsDefault ? [] : savedHosts;
        var kept = keptHosts.IsDefault ? [] : keptHosts;
        var choice = SandboxDestinationChoice.Evaluate(saved, hosts);
        if (choice.Preset is { } preset && !SandboxDestinationPresets.Listed.Contains(preset))
            choice = new(SandboxDestinationChoiceKind.Custom, null, [], []);
        return choice.Kind == SandboxDestinationChoiceKind.DenyAll
            ? new(choice, [], Union(hosts, kept))
            : new(choice, hosts, kept);
    }

    /// <summary>
    /// The hosts of both lists, the first list first and each host once. A list can hold at most
    /// <see cref="NetworkPolicy.MaxAllowedHosts"/> hosts, and only a file that somebody wrote by hand can need more. Nothing
    /// in these lists is in force, so cutting such a list never widens what an agent can reach.
    /// </summary>
    public static ImmutableArray<string> Union(ImmutableArray<string> first, ImmutableArray<string> second)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var union = ImmutableArray.CreateBuilder<string>();
        foreach (var host in (first.IsDefault ? [] : first).Concat(second.IsDefault ? [] : second))
            if (union.Count < NetworkPolicy.MaxAllowedHosts && seen.Add(host))
                union.Add(host);
        return union.ToImmutable();
    }
}
