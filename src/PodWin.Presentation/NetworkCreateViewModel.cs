using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>The Create network form's messages, each shown beside its own field. Empty text means no problem.</summary>
public sealed record NetworkCreateMessages(
    string General = "", string Name = "", string Subnet = "", string Gateway = "", string Options = "")
{
    /// <summary>True when a field inside the advanced group has something to say.</summary>
    public bool HasAdvanced => Subnet.Length > 0 || Gateway.Length > 0 || Options.Length > 0;

    /// <summary>Every message on its own, in form order.</summary>
    public IEnumerable<string> ToLines() => Fields.SelectMany(text => text.Split('\n', StringSplitOptions.RemoveEmptyEntries));

    private string[] Fields => [General, Name, Subnet, Gateway, Options];
}

/// <summary>One driver option of the box, with the number of its line so that a message can name it.</summary>
public sealed record NetworkOptionLine(int Line, string Text);

public static class NetworkOptionsInput
{
    /// <summary>
    /// The lines of the box that hold something, trimmed. Empty lines are skipped, and each line keeps its own number
    /// in the box, so that a message names the line that the person sees.
    /// </summary>
    public static IReadOnlyList<NetworkOptionLine> Parse(string? text)
    {
        List<NetworkOptionLine> lines = [];
        var number = 0;
        foreach (var line in (text ?? "").Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            number++;
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
                lines.Add(new(number, trimmed));
        }

        return lines.AsReadOnly();
    }
}

public sealed partial class NetworkCreateViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly NetworkMutationInventory inventory;
    private readonly RuntimeCapabilityContext capabilities;
    private bool nameEdited;
    private IReadOnlyList<NetworkOptionLine> optionLines = [];
    private NetworkCreatePlan plan = null!;

    public NetworkCreateViewModel(
        IUiStrings strings, NetworkMutationInventory inventory, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(capabilities);
        this.strings = strings;
        this.inventory = inventory;
        this.capabilities = capabilities;
        Revalidate();
    }

    public RuntimeSession Session => inventory.Session;

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Subnet { get; set; } = "";

    [ObservableProperty]
    public partial string Gateway { get; set; } = "";

    [ObservableProperty]
    public partial bool IsInternal { get; set; }

    [ObservableProperty]
    public partial bool IPv6 { get; set; }

    /// <summary>One driver option per line, as <c>key=value</c>.</summary>
    [ObservableProperty]
    public partial string OptionsText { get; set; } = "";

    [ObservableProperty]
    public partial NetworkCreateMessages Messages { get; private set; } = new();

    /// <summary>Why Review is disabled, and the field that the link beside it leads to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewHint))]
    public partial FormReviewHint Review { get; private set; } = FormReviewHint.Clear;

    /// <summary>Why Review is disabled. Empty when it is enabled.</summary>
    public string ReviewHint => Review.Text;

    public NetworkCreatePlan Plan => plan;
    public bool IsReviewEnabled => plan.IsExecutable;

    /// <summary>What the form would send: the fields as they are, with the outer spaces of the address fields removed.</summary>
    public NetworkCreateRequest Request => new(
        Name, Subnet.Trim(), Gateway.Trim(), IsInternal, IPv6, [.. optionLines.Select(option => option.Text)]);

    /// <summary>
    /// Everything the form says right now about why it can't be reviewed: the Review hint, then the message beside
    /// each field. A person who can't see the form needs to hear each of them once.
    /// </summary>
    public IReadOnlyList<string> CurrentMessages =>
        [.. ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries), .. Messages.ToLines()];

    public bool IsInReviewHint(string message) =>
        ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries).Contains(message);

    public ConsentContent? ReviewContent => plan.IsExecutable ? NetworkConsentText.Create(strings, plan) : null;

    partial void OnNameChanged(string value)
    {
        nameEdited = true;
        Revalidate();
    }

    partial void OnSubnetChanged(string value) => Revalidate();
    partial void OnGatewayChanged(string value) => Revalidate();
    partial void OnIsInternalChanged(bool value) => Revalidate();
    partial void OnIPv6Changed(bool value) => Revalidate();
    partial void OnOptionsTextChanged(string value) => Revalidate();

    private void Revalidate()
    {
        optionLines = NetworkOptionsInput.Parse(OptionsText);
        plan = NetworkMutationPlanner.PlanCreate(inventory, Request, capabilities);
        // A name that is still untouched has no message of its own, and a reason about the whole form has no field.
        // ReviewHint says those two. Every other reason is said beside its field, and ReviewHint names the field.
        var messages = BuildMessages(plan);
        Review = FormReviewHint.For(strings, messages.General,
            new(FormField.Name, strings.GetString("FormLabelNetworkName"), messages.Name, nameEdited),
            new(FormField.Subnet, strings.GetString("FormLabelSubnet"), messages.Subnet, true),
            new(FormField.Gateway, strings.GetString("FormLabelGateway"), messages.Gateway, true),
            new(FormField.Options, strings.GetString("FormLabelDriverOptions"), messages.Options, true));
        Messages = messages with { General = "", Name = nameEdited ? messages.Name : "" };
        OnPropertyChanged(nameof(Plan));
        OnPropertyChanged(nameof(IsReviewEnabled));
        OnPropertyChanged(nameof(ReviewContent));
    }

    private NetworkCreateMessages BuildMessages(NetworkCreatePlan current)
    {
        var general = current.Capability.IsAvailable
            ? ""
            : strings.GetString(current.Capability.ClientTooOld
                ? "NetworksCreateUnavailableVersion"
                : "NetworksCreateUnavailableCapability");
        return new(
            general,
            Join(current.Errors.Where(error => IsNameError(error.Code)).Select(NameText)),
            Join(current.Errors.Where(error => error.Code is ResourceCreateErrorCode.SubnetInvalid or
                ResourceCreateErrorCode.SubnetHostBits or ResourceCreateErrorCode.Ipv6Required).Select(SubnetText)),
            Join(current.Errors.Where(error => error.Code is ResourceCreateErrorCode.GatewayInvalid or
                ResourceCreateErrorCode.GatewayOutsideSubnet or ResourceCreateErrorCode.GatewayNeedsSubnet)
                .Select(GatewayText)),
            Join(current.Errors.Where(error => error.Code is ResourceCreateErrorCode.OptionInvalid or
                ResourceCreateErrorCode.OptionDuplicate or ResourceCreateErrorCode.TooManyOptions).Select(OptionText)));
    }

    private static bool IsNameError(ResourceCreateErrorCode code) => code is
        ResourceCreateErrorCode.NameRequired or ResourceCreateErrorCode.NameTooLong or
        ResourceCreateErrorCode.NameInvalidStart or ResourceCreateErrorCode.NameInvalidCharacter or
        ResourceCreateErrorCode.NameReserved or ResourceCreateErrorCode.NameExists;

    private string NameText(ResourceCreateError error) => error.Code switch
    {
        ResourceCreateErrorCode.NameRequired => strings.GetString("NetworkCreateErrorNameRequired"),
        ResourceCreateErrorCode.NameTooLong => strings.GetString("NetworkCreateErrorNameTooLong"),
        ResourceCreateErrorCode.NameInvalidStart or ResourceCreateErrorCode.NameInvalidCharacter =>
            strings.GetString("NetworkCreateErrorNameInvalid"),
        ResourceCreateErrorCode.NameReserved => string.Format(
            CultureInfo.CurrentCulture, strings.GetString("NetworkCreateErrorNameReserved"), Name),
        ResourceCreateErrorCode.NameExists => string.Format(
            CultureInfo.CurrentCulture, strings.GetString("NetworkCreateErrorNameExists"), Name),
        _ => strings.GetString("NetworkCreateErrorGeneric")
    };

    private string SubnetText(ResourceCreateError error) => error.Code switch
    {
        ResourceCreateErrorCode.SubnetInvalid => strings.GetString("NetworkCreateErrorSubnetInvalid"),
        ResourceCreateErrorCode.SubnetHostBits => strings.GetString("NetworkCreateErrorSubnetHostBits"),
        ResourceCreateErrorCode.Ipv6Required => strings.GetString("NetworkCreateErrorIpv6Required"),
        _ => strings.GetString("NetworkCreateErrorGeneric")
    };

    private string GatewayText(ResourceCreateError error) => error.Code switch
    {
        ResourceCreateErrorCode.GatewayInvalid => strings.GetString("NetworkCreateErrorGatewayInvalid"),
        ResourceCreateErrorCode.GatewayOutsideSubnet => string.Format(
            CultureInfo.CurrentCulture, strings.GetString("NetworkCreateErrorGatewayOutside"), Subnet.Trim()),
        ResourceCreateErrorCode.GatewayNeedsSubnet => strings.GetString("NetworkCreateErrorGatewayNeedsSubnet"),
        _ => strings.GetString("NetworkCreateErrorGeneric")
    };

    private string OptionText(ResourceCreateError error)
    {
        if (error.Code == ResourceCreateErrorCode.TooManyOptions)
            return string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworkCreateErrorOptionsTooMany"),
                NetworkCreateValidator.MaximumDriverOptions);
        if (error.Index is not { } index || index < 0 || index >= optionLines.Count)
            return strings.GetString("NetworkCreateErrorGeneric");
        var option = optionLines[index];
        return error.Code == ResourceCreateErrorCode.OptionDuplicate
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworkCreateErrorOptionDuplicate"),
                option.Line, option.Text[..option.Text.IndexOf('=')])
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworkCreateErrorOptionInvalid"), option.Line);
    }

    private static string Join(IEnumerable<string> lines) =>
        string.Join('\n', lines.Distinct(StringComparer.Ordinal));
}
