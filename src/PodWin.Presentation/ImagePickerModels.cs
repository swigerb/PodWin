using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core.Catalog;

namespace PodWin.Presentation;

/// <summary>Where the person chooses the image from.</summary>
public enum ImagePickerSource
{
    SafeStarters,
    MicrosoftArtifactRegistry,
    DockerHub,
    Quay,
    DirectReference
}

/// <summary>One choice of the From list. The name is what the person reads.</summary>
public sealed class ImagePickerSourceOption(ImagePickerSource source, string name)
{
    public ImagePickerSource Source { get; } = source;
    public string Name { get; } = name;
}

/// <summary>
/// What the picker needs to offer the sandbox trial of a starter: the images that are on this PC, as the Images page lists them,
/// and whether a trial is on for this PC. Without it the picker offers no trial.
/// </summary>
public sealed record ImagePickerTrial(Func<IReadOnlyList<ImageListItem>> LocalImages, Func<bool> IsAvailable);

/// <summary>One filter pill: All, Pinned, Recent or a category of the catalog. Exactly one pill is selected.</summary>
public sealed partial class ImagePickerPill(string id, string label) : ObservableObject
{
    public string Id { get; } = id;
    public string Label { get; } = label;
    public string AutomationId { get; } = "ImagePickerPill_" + string.Join('_', id.Split(':'));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Where the pill is in the group, counted from one, for assistive technology to read as "3 of 8".</summary>
    [ObservableProperty]
    public partial int PositionInSet { get; set; }

    [ObservableProperty]
    public partial int SizeOfSet { get; set; }
}

public enum ImagePickerRowKind
{
    /// <summary>An image of the Safe starters catalog, with what the catalog says about it.</summary>
    Starter,
    /// <summary>A recent or pinned reference that the catalog does not list. PodWin knows nothing more about it.</summary>
    Reference
}

/// <summary>
/// One image in the list. The text is fixed when the row is made. The state, which changes while the dialog is open, is
/// the pin, the choice and the policy of the person's organization.
/// </summary>
public sealed partial class ImagePickerRow : ObservableObject
{
    public required string Key { get; init; }
    public required ImagePickerRowKind Kind { get; init; }
    public required string Name { get; init; }
    public required string Reference { get; init; }
    public string BadgeText { get; init; } = "";
    public string BadgeGlyph { get; init; } = "";
    public string Summary { get; init; } = "";
    public string ArchitecturesText { get; init; } = "";
    public string Note { get; init; } = "";
    public string BlockedText { get; init; } = "";

    /// <summary>What the filter looks at: the name, the badge, the summary and the reference.</summary>
    public string SearchText { get; init; } = "";

    /// <summary>The summary and the note, for assistive technology to read on request.</summary>
    public string Description => Note.Length == 0 ? Summary : Summary.Length == 0 ? Note : Summary + " " + Note;

    /// <summary>The key without characters that an automation identifier should not have.</summary>
    public required string IdSuffix { get; init; }

    public string AutomationId => "ImagePickerRow_" + IdSuffix;
    public string PinAutomationId => "ImagePickerPin_" + IdSuffix;
    public string TrialAutomationId => "ImagePickerTrial_" + IdSuffix;
    public bool ShowsReference => Kind == ImagePickerRowKind.Starter;

    [ObservableProperty]
    public partial bool IsPinned { get; set; }

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    [ObservableProperty]
    public partial bool IsBlocked { get; set; }

    [ObservableProperty]
    public partial bool CanPin { get; set; }

    /// <summary>
    /// What the row shows for the sandbox trial of its image: the link, the notice that the image has no build for this PC, or
    /// nothing. Only a starter that the catalog marks for the trial can show either, and only once its image is on this PC and
    /// a trial is on for this PC.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTrial))]
    [NotifyPropertyChangedFor(nameof(ShowsTrialNotice))]
    public partial SandboxTrialOffer TrialOffer { get; set; }

    public bool ShowsTrial => TrialOffer == SandboxTrialOffer.Offered;

    public bool ShowsTrialNotice => TrialOffer == SandboxTrialOffer.ArchitectureNotice;

    /// <summary>The name of the link for assistive technology: it says which image the trial is for.</summary>
    [ObservableProperty]
    public partial string TrialName { get; set; } = "";

    /// <summary>The sentence under an image that has no build for this PC, which says that PodWin offers no trial for it.</summary>
    [ObservableProperty]
    public partial string TrialNotice { get; set; } = "";

    /// <summary>Name, publisher, architectures and reference, in that order, then what is true of the row right now.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = "";

    [ObservableProperty]
    public partial string PinName { get; set; } = "";

    /// <summary>Why the pin button is off, or the empty text.</summary>
    [ObservableProperty]
    public partial string PinHint { get; set; } = "";

    public bool CanChoose => !IsBlocked;

    partial void OnIsBlockedChanged(bool value) => OnPropertyChanged(nameof(CanChoose));
}
