using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>The groups of rows in the Run form. Their names go into the field of an error, so a message finds its row.</summary>
public static class RunFormGroups
{
    /// <summary>The port at the top of the form. The ports below it are the rows of <see cref="MorePorts"/>.</summary>
    public const string MainPort = "MainPort";
    public const string MorePorts = "MorePorts";
    public const string Environment = "Environment";
    public const string Mounts = "Mounts";
}

/// <summary>The ids that the harness and UI Automation find a row's controls by. A row's number starts at 1.</summary>
public static class RunRowIds
{
    public static string Of(string part, int number) =>
        string.Create(CultureInfo.InvariantCulture, $"ContainerRun{part}{number}");
}

/// <summary>An extra published port. Its host address is always 127.0.0.1 and its protocol TCP.</summary>
public sealed partial class RunPortRow : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly PortMoveNote move;

    internal RunPortRow(IUiStrings strings)
    {
        this.strings = strings;
        move = new(strings);
    }

    internal bool HostPortEdited { get; set; }
    internal bool ContainerPortEdited { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(HostPortName), nameof(ContainerPortName), nameof(RemoveName))]
    public partial int Number { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HostPortValue))]
    public partial int? HostPort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContainerPortValue))]
    public partial int? ContainerPort { get; set; }

    [ObservableProperty]
    public partial string HostPortMessage { get; internal set; } = "";

    [ObservableProperty]
    public partial string ContainerPortMessage { get; internal set; } = "";

    /// <summary>What PodWin did to the host port that a starter suggested, while the port is the one that PodWin chose.</summary>
    [ObservableProperty]
    public partial string HostPortNote { get; private set; } = "";

    // A NumberBox gives and takes a double, and an empty box is NaN.
    public double HostPortValue
    {
        get => HostPort ?? double.NaN;
        set => HostPort = RunPortInput.FromNumberBox(value);
    }

    public double ContainerPortValue
    {
        get => ContainerPort ?? double.NaN;
        set => ContainerPort = RunPortInput.FromNumberBox(value);
    }

    public string Title => Format("ContainerRunRowLabelPort");
    public string HostPortName => Format("ContainerRunRowHostPortName");
    public string ContainerPortName => Format("ContainerRunRowContainerPortName");
    public string RemoveName => Format("ContainerRunRowPortRemoveName");

    // The words beside the fields. They are the same in every row.
    public string HostAddressName => strings.GetString("ContainerRunRowHostAddressName");
    public string HostPortHeader => strings.GetString("ContainerRunRowHostPortHeader");
    public string ContainerPortHeader => strings.GetString("ContainerRunRowContainerPortHeader");

    partial void OnHostPortChanged(int? value)
    {
        HostPortEdited = true;
        HostPortNote = move.TextFor(value);
    }

    partial void OnContainerPortChanged(int? value) => ContainerPortEdited = true;

    // A preset or a starter fills a row. A port that it holds is shown with its message at once, and a missing one is not.
    internal void Fill(RunFormPort port)
    {
        HostPort = RunPortInput.FromText(port.HostPort);
        ContainerPort = RunPortInput.FromText(port.ContainerPort);
        HostPortEdited = port.HostPort.Length > 0;
        ContainerPortEdited = port.ContainerPort.Length > 0;
        move.Clear();
        HostPortNote = "";
    }

    // The port that the row holds is the one that PodWin chose in place of the suggestion, so the note comes with it.
    internal void NoteMove(int suggested, int chosen, HostPortState state)
    {
        move.Set(suggested, chosen, state);
        HostPortNote = move.TextFor(HostPort);
    }

    private string Format(string key) => string.Format(CultureInfo.CurrentCulture, strings.GetString(key), Number);
}

/// <summary>
/// What PodWin tells a person about a host port that it chose in place of the one that a starter suggests: "Port 8080 is in use.
/// PodWin chose 8081." The note is true only while the port is the one that PodWin chose, so it goes as soon as the person
/// types another.
/// </summary>
internal sealed class PortMoveNote(IUiStrings strings)
{
    private (int Suggested, int Chosen, HostPortState State)? move;

    public bool HasMove => move is not null;

    public void Set(int suggested, int chosen, HostPortState state) => move = (suggested, chosen, state);

    public void Clear() => move = null;

    public string TextFor(int? hostPort) => move is { } known && hostPort == known.Chosen
        ? string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString(known.State == HostPortState.Reserved ? "ContainerRunPortMovedReserved" : "ContainerRunPortMovedInUse"),
            known.Suggested, known.Chosen)
        : "";
}

/// <summary>
/// One environment value. <see cref="Value"/> is what the person typed. It is never put into a message, a name, a hint or a
/// preset unless the person asked, and a hidden value is shown in a password box until <see cref="IsRevealed"/>.
/// </summary>
public sealed partial class RunEnvironmentRow : ObservableObject
{
    private readonly IUiStrings strings;
    private bool filling;
    private bool hiddenChosen;

    internal RunEnvironmentRow(IUiStrings strings) => this.strings = strings;

    internal bool NameEdited { get; set; }
    internal bool ValueEdited { get; set; }
    internal bool LicenseEdited { get; set; }

    /// <summary>Set for a value that a starter leaves for the person, such as a password. Review stays off until it has text.</summary>
    public bool Required { get; private set; }

    public RunFormLicense? License { get; private set; }

    /// <summary>What the value is for, in the words of the starter that brought it. Empty for a value that the person added.</summary>
    public string Description { get; private set; } = "";

    public bool HasDescription => Description.Length > 0;

    /// <summary>
    /// True for a value that a license sets: it holds the accepted value, such as Y, while the person has accepted the license
    /// and nothing otherwise. Nobody types it, so no field shows it. Ticking the license is the only way to set it.
    /// </summary>
    public bool ValueIsDerived => License?.AcceptedValue is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(NameLabel), nameof(ValueLabel), nameof(HiddenLabel),
        nameof(RevealLabel), nameof(RemoveLabel), nameof(LicenseLabel))]
    public partial int Number { get; internal set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPasswordBox), nameof(ShowsText))]
    public partial bool IsHidden { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPasswordBox), nameof(ShowsText))]
    public partial bool IsRevealed { get; set; }

    [ObservableProperty]
    public partial bool LicenseAccepted { get; set; }

    [ObservableProperty]
    public partial string NameMessage { get; internal set; } = "";

    [ObservableProperty]
    public partial string ValueMessage { get; internal set; } = "";

    [ObservableProperty]
    public partial string LicenseMessage { get; internal set; } = "";

    /// <summary>A hidden value is typed in a password box, which UI Automation never reads, until the person reveals it.</summary>
    public bool ShowsPasswordBox => !ValueIsDerived && IsHidden && !IsRevealed;

    public bool ShowsText => !ValueIsDerived && !ShowsPasswordBox;

    /// <summary>The "keep this value hidden" choice has nothing to do for a value that a license sets.</summary>
    public bool ShowsHiddenChoice => !ValueIsDerived;

    /// <summary>The line that stands where a derived value's field would be: it says what accepting the license does.</summary>
    public string DerivedValueNote => ValueIsDerived
        ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunRowEnvironmentDerivedNote"), Name, License!.AcceptedValue)
        : "";
    public bool HasLicense => License is not null;
    public string LicenseText => License?.Name ?? "";

    public Uri? LicenseUri =>
        Uri.TryCreate(License?.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    public bool HasLicenseLink => LicenseUri is not null;

    public string ValuePlaceholder => Required ? strings.GetString("ContainerRunRowValueRequired") : "";

    public string Title => Format("ContainerRunRowLabelEnvironment");
    public string NameLabel => Format("ContainerRunRowEnvironmentNameName");
    public string ValueLabel => Format("ContainerRunRowEnvironmentValueName");
    public string HiddenLabel => Format("ContainerRunRowEnvironmentHiddenName");
    public string RevealLabel => Format("ContainerRunRowEnvironmentRevealName");
    public string RemoveLabel => Format("ContainerRunRowEnvironmentRemoveName");

    public string LicenseLabel =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunRowEnvironmentLicenseName"), Number, LicenseText);

    public string LicenseLinkLabel =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunRowEnvironmentLicenseLinkName"), LicenseText);

    // The words beside the fields. They are the same in every row.
    public string NameHeader => strings.GetString("ContainerRunRowEnvironmentNameHeader");
    public string ValueHeader => strings.GetString("ContainerRunRowEnvironmentValueHeader");
    public string HiddenText => strings.GetString("ContainerRunRowEnvironmentHiddenText");
    public string RevealText => strings.GetString("ContainerRunRowEnvironmentRevealText");
    public string LicenseAcceptText =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunRowEnvironmentLicenseText"), LicenseText);
    public string LicenseLinkText => strings.GetString("ContainerRunRowEnvironmentLicenseLink");

    // A preset or a starter fills a row. That is not a choice of the person, so nothing here counts as an edit.
    internal void Fill(RunFormEnvironmentValue value)
    {
        filling = true;
        try
        {
            Name = value.Name;
            IsHidden = value.Hidden;
            IsRevealed = false;
            Required = value.Required;
            License = value.License;
            Description = value.Description;
            LicenseAccepted = value.LicenseAccepted;
            // A value that a license sets follows the license and never comes from the values: a form that was saved or filled
            // in with a value, but not with the acceptance, holds nothing.
            Value = ValueIsDerived ? AcceptedValueOrNothing() : value.Value?.Reveal() ?? "";
            hiddenChosen = true;
        }
        finally
        {
            filling = false;
        }

        NameEdited = Name.Length > 0;
        ValueEdited = Value.Length > 0;
        LicenseEdited = false;
        OnPropertyChanged(nameof(Required));
        OnPropertyChanged(nameof(ValuePlaceholder));
        OnPropertyChanged(nameof(HasLicense));
        OnPropertyChanged(nameof(LicenseText));
        OnPropertyChanged(nameof(LicenseUri));
        OnPropertyChanged(nameof(HasLicenseLink));
        OnPropertyChanged(nameof(LicenseLabel));
        OnPropertyChanged(nameof(LicenseLinkLabel));
        OnPropertyChanged(nameof(LicenseAcceptText));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(ValueIsDerived));
        OnPropertyChanged(nameof(ShowsHiddenChoice));
        OnPropertyChanged(nameof(DerivedValueNote));
        OnPropertyChanged(nameof(ShowsPasswordBox));
        OnPropertyChanged(nameof(ShowsText));
    }

    partial void OnNameChanged(string value)
    {
        if (filling)
            return;

        NameEdited = true;
        OnPropertyChanged(nameof(DerivedValueNote));
        // A name that suggests a secret starts hidden, until the person decides for this value.
        if (!hiddenChosen)
        {
            filling = true;
            IsHidden = RunEnvironmentNames.SuggestsSecret(value);
            filling = false;
        }
    }

    partial void OnValueChanged(string value) => ValueEdited |= !filling;

    partial void OnIsHiddenChanged(bool value)
    {
        if (!filling)
            hiddenChosen = true;
        if (!value)
            IsRevealed = false;
    }

    partial void OnLicenseAcceptedChanged(bool value)
    {
        LicenseEdited |= !filling;
        if (!filling && ValueIsDerived)
        {
            // Accepting is what sets the value, and withdrawing takes it back. Setting it here is not an edit of a field.
            filling = true;
            try
            {
                Value = AcceptedValueOrNothing();
            }
            finally
            {
                filling = false;
            }
        }
    }

    private string AcceptedValueOrNothing() => LicenseAccepted ? License?.AcceptedValue ?? "" : "";

    private string Format(string key) => string.Format(CultureInfo.CurrentCulture, strings.GetString(key), Number);
}

/// <summary>One folder or volume. A folder starts read-only, and the form says what the container can do with it.</summary>
public sealed partial class RunMountRow : ObservableObject
{
    private readonly IUiStrings strings;

    internal RunMountRow(IUiStrings strings, OrdinaryRunMountKind kind)
    {
        this.strings = strings;
        Kind = kind;
        ReadOnly = kind == OrdinaryRunMountKind.WindowsFolder;
    }

    internal bool SourceEdited { get; set; }
    internal bool TargetEdited { get; set; }

    public OrdinaryRunMountKind Kind { get; }
    public bool IsFolder => Kind == OrdinaryRunMountKind.WindowsFolder;
    public bool IsVolume => !IsFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(SourceLabel), nameof(TargetLabel), nameof(AccessLabel),
        nameof(RemoveLabel), nameof(BrowseLabel))]
    public partial int Number { get; internal set; }

    /// <summary>The Windows folder path, or the name of the volume.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedVolume))]
    public partial string Source { get; set; } = "";

    [ObservableProperty]
    public partial string ContainerPath { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessNote))]
    public partial bool ReadOnly { get; set; }

    [ObservableProperty]
    public partial string SourceMessage { get; internal set; } = "";

    [ObservableProperty]
    public partial string TargetMessage { get; internal set; } = "";

    /// <summary>Said when the folder picker could not open. The path can still be typed.</summary>
    [ObservableProperty]
    public partial string BrowseMessage { get; internal set; } = "";

    /// <summary>The names that a volume row can choose from, which include the current choice.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> VolumeChoices { get; internal set; } = [];

    // A ComboBox gives null when nothing is chosen.
    public string? SelectedVolume
    {
        get => Source.Length == 0 ? null : Source;
        set => Source = value ?? "";
    }

    /// <summary>
    /// True for a folder that a starter suggests and the person has not chosen yet. Such a row is not part of the Run while its
    /// folder is empty, so it never keeps Review off, and the review does not list it.
    /// </summary>
    public bool IsOptional { get; private set; }

    /// <summary>What the folder holds, in the words of the starter that suggests it. Empty for a row that the person added.</summary>
    public string Purpose { get; private set; } = "";

    /// <summary>True while the row is an optional suggestion that nothing has filled in.</summary>
    internal bool IsUnused => IsOptional && Source.Length == 0;

    /// <summary>The line under an optional row: that it is optional, and what it holds.</summary>
    public string OptionalNote => !IsOptional
        ? ""
        : Purpose.Length == 0
            ? strings.GetString("ContainerRunMountOptional")
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerRunMountOptionalPurpose"), Purpose.TrimEnd('.'));

    /// <summary>What the container can do with a folder. The review says the same.</summary>
    public string AccessNote => !IsFolder
        ? ""
        : strings.GetString(ReadOnly ? "ContainerRunMountReadsFolder" : "ContainerRunMountChangesFolder");

    public string Title => Format("ContainerRunRowLabelMount");
    public string SourceLabel => Format(IsFolder ? "ContainerRunRowMountFolderName" : "ContainerRunRowMountVolumeName");
    public string TargetLabel => Format("ContainerRunRowMountTargetName");
    public string AccessLabel => Format("ContainerRunRowMountAccessName");
    public string RemoveLabel => Format("ContainerRunRowMountRemoveName");
    public string BrowseLabel => Format("ContainerRunRowMountBrowseName");

    // The words beside the fields. They are the same in every row.
    public string SourceHeader =>
        strings.GetString(IsFolder ? "ContainerRunRowMountFolderHeader" : "ContainerRunRowMountVolumeHeader");
    public string TargetHeader => strings.GetString("ContainerRunRowMountTargetHeader");
    public string ReadOnlyText => strings.GetString("ContainerRunRowMountReadOnlyText");
    public string BrowseText => strings.GetString("ContainerRunRowMountBrowseText");

    partial void OnSourceChanged(string value)
    {
        SourceEdited = true;
        BrowseMessage = "";
    }

    partial void OnContainerPathChanged(string value) => TargetEdited = true;

    internal void Fill(RunFormMount mount)
    {
        Source = mount.Source;
        ContainerPath = mount.ContainerPath;
        ReadOnly = mount.ReadOnly;
        IsOptional = mount.Optional;
        Purpose = mount.Purpose;
        SourceEdited = Source.Length > 0;
        TargetEdited = ContainerPath.Length > 0;
        OnPropertyChanged(nameof(IsOptional));
        OnPropertyChanged(nameof(Purpose));
        OnPropertyChanged(nameof(OptionalNote));
    }

    private string Format(string key) => string.Format(CultureInfo.CurrentCulture, strings.GetString(key), Number);
}
