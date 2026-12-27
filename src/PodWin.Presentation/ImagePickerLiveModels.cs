using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;

namespace PodWin.Presentation;

/// <summary>A repository that a registry found. Its text came from the registry, so it is one short line with hidden characters shown as codes.</summary>
public sealed class ImagePickerRepositoryRow
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";

    /// <summary>The name as the registry gave it, which is what a request for its tags sends. <see cref="Name"/> is only for display.</summary>
    internal string Repository { get; init; } = "";

    /// <summary>The name without characters that an automation identifier should not have.</summary>
    public required string IdSuffix { get; init; }

    public string AutomationId => "ImagePickerRepository_" + IdSuffix;

    /// <summary>The name, then the description, for assistive technology.</summary>
    public string AccessibleName => Description.Length == 0 ? Name : Name + ", " + Description;
}

/// <summary>
/// A tag of a repository with what the registry reports about it. A value that the registry does not report reads Not
/// reported. The order is the one assistive technology reads: the tag, its architectures, its size and its date.
/// </summary>
public sealed partial class ImagePickerTagRow : ObservableObject
{
    public required string Name { get; init; }

    /// <summary>The exact reference that choosing the row fills in.</summary>
    public required string Reference { get; init; }

    public required string ArchitecturesText { get; init; }
    public required string SizeText { get; init; }
    public required string UpdatedText { get; init; }
    public required string IdSuffix { get; init; }

    /// <summary>False for a tag whose reference PodWin's own pull validator would refuse. Such a row can't be chosen.</summary>
    public bool CanChoose { get; init; } = true;

    /// <summary>What the registry reported, for the notices about the chosen tag.</summary>
    internal RegistryTagResult? Tag { get; init; }

    public string AutomationId => "ImagePickerTag_" + IdSuffix;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    [ObservableProperty]
    public partial string AccessibleName { get; set; } = "";
}

/// <summary>
/// Everything that the live part of the dialog shows for the registry that is chosen in From. It is replaced as a whole
/// when anything of it changes, so a binding reads a consistent picture. The text boxes are not in it: they are two-way.
/// </summary>
public sealed record ImagePickerLiveView
{
    public static ImagePickerLiveView None { get; } = new();

    public string Intro { get; init; } = "";
    public string QueryName { get; init; } = "";
    public string QueryPlaceholder { get; init; } = "";
    public int QueryMaxLength { get; init; } = 100;

    /// <summary>The text of the button that starts the lookup: Search where the registry can search, and Look up where it cannot.</summary>
    public string ActionText { get; init; } = "";

    public bool CanSearch { get; init; }
    public bool IsBlocked { get; init; }
    public string BlockedText { get; init; } = "";

    public bool IsAllowed { get; init; }

    /// <summary>
    /// Whether the row with Take back shows. It shows while PodWin may contact the registry without asking, and while a take-back
    /// is not in the file yet, so the person can choose it again. Both are not the same as <see cref="IsAllowed"/>.
    /// </summary>
    public bool CanTakeBack { get; init; }

    /// <summary>What the row beside Take back says, and it says what is true of the file as well: not saved is not called saved.</summary>
    public string PermissionText { get; init; } = "";
    public string TakeBackText { get; init; } = "";
    public string TakeBackName { get; init; } = "";

    public bool IsFirstUseVisible { get; init; }
    public string FirstUseTitle { get; init; } = "";
    public string FirstUseBody { get; init; } = "";
    public string FirstUseSaveNote { get; init; } = "";
    public string AllowText { get; init; } = "";

    public bool IsWorking { get; init; }
    public string Status { get; init; } = "";
    public bool IsError { get; init; }
    public string AllowanceText { get; init; } = "";

    public bool ShowRepositories { get; init; }
    public IReadOnlyList<ImagePickerRepositoryRow> Repositories { get; init; } = [];
    public bool CanShowMoreRepositories { get; init; }

    public bool ShowTags { get; init; }
    public string TagsHeading { get; init; } = "";
    public bool CanGoBack { get; init; }
    public bool CanFilterTags { get; init; }
    public IReadOnlyList<ImagePickerTagRow> Tags { get; init; } = [];
    public bool CanShowMoreTags { get; init; }
    public string TagsNote { get; init; } = "";

    public bool HasStatus => Status.Length > 0;
    public bool HasAllowance => AllowanceText.Length > 0;
    public bool HasBlockedText => BlockedText.Length > 0;
    public bool HasFirstUseSaveNote => FirstUseSaveNote.Length > 0;
    public bool HasTagsNote => TagsNote.Length > 0;
    public bool IsQueryVisible => !IsBlocked && !IsFirstUseVisible;
}

internal enum LiveMode
{
    None,
    Repositories,
    Tags
}

/// <summary>What the dialog remembers about one registry while it is open. Nothing here is saved.</summary>
internal sealed class LiveRegistry(
    ImagePickerSource source, string host, string server, string name, IRegistryLookup lookup, IDockerHubRegistry? dockerHub)
{
    public ImagePickerSource Source { get; } = source;

    /// <summary>The key of the permission, and the host that the first-use notice names.</summary>
    public string Host { get; } = host;

    /// <summary>The registry as a reference and the policy of the person's organization name it.</summary>
    public string Server { get; } = server;

    public string Name { get; } = name;

    // Read only by the one method that gates and runs a lookup.
    public IRegistryLookup Lookup { get; } = lookup;
    public IDockerHubRegistry? DockerHub { get; } = dockerHub;

    public bool CanSearch => Lookup.Capabilities.CanSearch;
    public bool CanFilterTags => Lookup.Capabilities.CanFilterTags;

    public string Query { get; set; } = "";
    public string TagFilter { get; set; } = "";
    public string ExactTag { get; set; } = "";
    public bool AskingFirstUse { get; set; }

    /// <summary>What a running lookup says, or the empty text when none runs.</summary>
    public string Working { get; set; } = "";

    public string Status { get; set; } = "";
    public bool IsError { get; set; }

    /// <summary>The reference that was chosen when the lookup failed, so the line above the buttons can call it the earlier choice.</summary>
    public string ReferenceAtError { get; set; } = "";
    public string Allowance { get; set; } = "";

    public LiveMode Mode { get; set; }
    public string SearchedText { get; set; } = "";
    public IReadOnlyList<ImagePickerRepositoryRow> Repositories { get; set; } = [];
    public int RepositoryPage { get; set; }
    public bool RepositoriesHaveMore { get; set; }

    public string Repository { get; set; } = "";
    public string AppliedTagFilter { get; set; } = "";
    public IReadOnlyList<ImagePickerTagRow> Tags { get; set; } = [];
    public int TagPage { get; set; }
    public bool TagsHaveMore { get; set; }

    /// <summary>Forgets what was found and what was said, as when the person takes the permission back.</summary>
    public void Clear()
    {
        AskingFirstUse = false;
        Working = "";
        Status = "";
        IsError = false;
        Allowance = "";
        Mode = LiveMode.None;
        SearchedText = "";
        Repositories = [];
        RepositoryPage = 0;
        RepositoriesHaveMore = false;
        Repository = "";
        AppliedTagFilter = "";
        Tags = [];
        TagPage = 0;
        TagsHaveMore = false;
    }

    /// <summary>The exact reference of a tag of a repository of this registry. A name without a namespace is an official Docker Hub image.</summary>
    public string ReferenceFor(string repository, string tag) =>
        Server == RegistryServer.DockerHub && !repository.Contains('/')
            ? $"{Server}/library/{repository}:{tag}"
            : $"{Server}/{repository}:{tag}";
}
