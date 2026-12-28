using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>The Create volume form's messages, each shown beside its own field. Empty text means no problem.</summary>
public sealed record VolumeCreateMessages(string General = "", string Name = "", string Size = "")
{
    /// <summary>Every message on its own, in form order.</summary>
    public IEnumerable<string> ToLines() => new[] { General, Name, Size }
        .SelectMany(text => text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>A size that is a whole number of gigabytes in range, or nothing. Never truncated silently.</summary>
public static class VolumeSizeInput
{
    public static int? FromNumberBox(double value) =>
        double.IsFinite(value) && value == Math.Floor(value) &&
        value is >= VolumeCreateRequest.MinimumSizeGigabytes and <= VolumeCreateRequest.MaximumSizeGigabytes
            ? (int)value
            : null;
}

public sealed partial class VolumeCreateViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly VolumeInventory inventory;
    private readonly RuntimeCapabilityContext capabilities;
    private readonly long? freeBytes;
    private bool nameEdited;
    private bool sizeEdited;
    private VolumeCreatePlan plan = null!;

    public VolumeCreateViewModel(
        IUiStrings strings, VolumeInventory inventory, RuntimeCapabilityContext capabilities, long? freeBytes = null)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(capabilities);
        this.strings = strings;
        this.inventory = inventory;
        this.capabilities = capabilities;
        this.freeBytes = freeBytes;
        Revalidate();
    }

    public RuntimeSession Session => inventory.Session;

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>0 is a guest volume and 1 is a VHD volume, in the order of the type choice.</summary>
    [ObservableProperty]
    public partial int TypeIndex { get; set; }

    /// <summary>The size in whole gigabytes, or null while the box holds nothing valid.</summary>
    [ObservableProperty]
    public partial int? SizeGigabytes { get; set; } = 10;

    [ObservableProperty]
    public partial VolumeCreateMessages Messages { get; private set; } = new();

    /// <summary>Why Review is disabled, and the field that the link beside it leads to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewHint))]
    public partial FormReviewHint Review { get; private set; } = FormReviewHint.Clear;

    /// <summary>Why Review is disabled. Empty when it is enabled.</summary>
    public string ReviewHint => Review.Text;

    public bool IsVhd => TypeIndex == 1;
    public string TypeExplanation => strings.GetString(IsVhd ? "VolumeCreateTypeVhdExplanation" : "VolumeCreateTypeGuestExplanation");
    public VolumeCreatePlan Plan => plan;
    public bool IsReviewEnabled => plan.IsExecutable;

    public VolumeCreateRequest Request => new(
        Name, IsVhd ? VolumeType.Vhd : VolumeType.Guest, IsVhd ? SizeGigabytes ?? 0 : 0);

    /// <summary>
    /// Everything the form says right now about why it can't be reviewed: the Review hint, then the message beside
    /// each field. A person who can't see the form needs to hear each of them once.
    /// </summary>
    public IReadOnlyList<string> CurrentMessages =>
        [.. ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries), .. Messages.ToLines()];

    public bool IsInReviewHint(string message) =>
        ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries).Contains(message);

    public ConsentContent? ReviewContent => plan.IsExecutable
        ? VolumeConsentText.Create(strings, plan, freeBytes)
        : null;

    partial void OnNameChanged(string value)
    {
        nameEdited = true;
        Revalidate();
    }

    partial void OnTypeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsVhd));
        OnPropertyChanged(nameof(TypeExplanation));
        Revalidate();
    }

    partial void OnSizeGigabytesChanged(int? value)
    {
        sizeEdited = true;
        Revalidate();
    }

    private void Revalidate()
    {
        plan = VolumeMutationPlanner.PlanCreate(inventory, Request, capabilities);
        // A field that is still untouched has no message of its own, and a reason about the whole form has no field.
        // ReviewHint says those two. Every other reason is said beside its field, and ReviewHint names the field.
        var messages = BuildMessages(plan);
        Review = FormReviewHint.For(strings, messages.General,
            new(FormField.Name, strings.GetString("FormLabelVolumeName"), messages.Name, nameEdited),
            new(FormField.Size, strings.GetString("FormLabelVolumeSize"), messages.Size, sizeEdited));
        Messages = messages with
        {
            General = "",
            Name = nameEdited ? messages.Name : "",
            Size = sizeEdited ? messages.Size : ""
        };
        OnPropertyChanged(nameof(Plan));
        OnPropertyChanged(nameof(IsReviewEnabled));
        OnPropertyChanged(nameof(ReviewContent));
    }

    private VolumeCreateMessages BuildMessages(VolumeCreatePlan current)
    {
        var general = current.Capability.IsAvailable
            ? ""
            : strings.GetString(current.Capability.ClientTooOld
                ? "VolumesCreateUnavailableVersion"
                : "VolumesCreateUnavailableCapability");
        var name = Join(current.Errors.Where(error => IsNameError(error.Code)).Select(NameText));
        var size = Join(current.Errors.Where(error => error.Code is ResourceCreateErrorCode.SizeRequired or
            ResourceCreateErrorCode.SizeOutOfRange or ResourceCreateErrorCode.TypeInvalid).Select(SizeText));
        return new(general, name, size);
    }

    private static bool IsNameError(ResourceCreateErrorCode code) => code is
        ResourceCreateErrorCode.NameRequired or ResourceCreateErrorCode.NameTooLong or
        ResourceCreateErrorCode.NameInvalidStart or ResourceCreateErrorCode.NameInvalidCharacter or
        ResourceCreateErrorCode.NameReserved or ResourceCreateErrorCode.NameExists or
        ResourceCreateErrorCode.NameExistsDifferingCase;

    private string NameText(ResourceCreateError error) => error.Code switch
    {
        ResourceCreateErrorCode.NameRequired => strings.GetString("VolumeCreateErrorNameRequired"),
        ResourceCreateErrorCode.NameTooLong => strings.GetString("VolumeCreateErrorNameTooLong"),
        ResourceCreateErrorCode.NameInvalidStart or ResourceCreateErrorCode.NameInvalidCharacter =>
            strings.GetString("VolumeCreateErrorNameInvalid"),
        ResourceCreateErrorCode.NameExists => string.Format(
            CultureInfo.CurrentCulture, strings.GetString("VolumeCreateErrorNameExists"), Name),
        ResourceCreateErrorCode.NameExistsDifferingCase => string.Format(
            CultureInfo.CurrentCulture, strings.GetString("VolumeCreateErrorNameExistsCase"), Name),
        _ => strings.GetString("VolumeCreateErrorGeneric")
    };

    private string SizeText(ResourceCreateError error) => error.Code is
        ResourceCreateErrorCode.SizeRequired or ResourceCreateErrorCode.SizeOutOfRange
        ? strings.GetString("VolumeCreateErrorSize")
        : strings.GetString("VolumeCreateErrorGeneric");

    private static string Join(IEnumerable<string> lines) =>
        string.Join('\n', lines.Distinct(StringComparer.Ordinal));
}
