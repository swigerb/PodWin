using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>One container that the Connect or Disconnect dialog lists, with the reason when it can't be chosen.</summary>
public sealed record NetworkAttachCandidate(
    string Id, string Name, string State, bool CanChoose, string Reason)
{
    private const int shortIdLength = 12;

    public string ShortId => Id.Length <= shortIdLength ? Id : Id[..shortIdLength];
    public string AccessibleName { get; init; } = "";
    public string AutomationId { get; init; } = "";
    public bool HasReason => Reason.Length > 0;
}

/// <summary>The dialog's messages. Empty text means no problem.</summary>
public sealed record NetworkAttachMessages(string General = "", string Alias = "")
{
    public IEnumerable<string> ToLines() => Fields.SelectMany(text => text.Split('\n', StringSplitOptions.RemoveEmptyEntries));

    private string[] Fields => [General, Alias];
}

/// <summary>
/// The dialog that lists the containers of the session for one network: those that aren't on it for Connect, those that
/// are for Disconnect. A container that can't be chosen stays in the list with its reason, so that nobody wonders where
/// it went. It builds the request that the review and the command use; it runs nothing.
/// </summary>
public sealed partial class NetworkAttachmentPickerViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly NetworkMutationInventory inventory;
    private readonly RuntimeCapabilityContext capabilities;
    private readonly string networkId;
    private NetworkAttachmentPlan plan = null!;

    public NetworkAttachmentPickerViewModel(
        IUiStrings strings, NetworkMutationInventory inventory, RuntimeCapabilityContext capabilities,
        NetworkAttachmentAction action, string networkId)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(capabilities);
        this.strings = strings;
        this.inventory = inventory;
        this.capabilities = capabilities;
        this.networkId = networkId;
        Action = action;
        var network = inventory.Items.Select(item => item.Network)
            .SingleOrDefault(candidate => string.Equals(candidate.Id, networkId, StringComparison.Ordinal)) ??
            throw new ArgumentException("The network is not in the list.", nameof(networkId));
        NetworkName = network.Name;
        var containers = inventory.Containers ?? throw new ArgumentException("The containers are not known.", nameof(inventory));
        Candidates = BuildCandidates(network, containers);
        Revalidate();
    }

    public NetworkAttachmentAction Action { get; }
    public string NetworkName { get; }
    public IReadOnlyList<NetworkAttachCandidate> Candidates { get; }
    public RuntimeSession Session => inventory.Session;

    /// <summary>
    /// The same title for every network. The name of the network is in the first line of the body instead, where a long
    /// name scrolls, because a title that wraps takes room from the buttons and the reason that Review is off.
    /// </summary>
    public string Title => strings.GetString(
        Action == NetworkAttachmentAction.Connect ? "NetworksConnectDialogTitle" : "NetworksDisconnectDialogTitle");

    /// <summary>What a person who hears the dialog open is told. Unlike the title, it names the network.</summary>
    public string AccessibleName => string.Format(CultureInfo.CurrentCulture, strings.GetString(
        Action == NetworkAttachmentAction.Connect ? "NetworksConnectDialogName" : "NetworksDisconnectDialogName"), NetworkName);

    /// <summary>The first line of the body: the network that the dialog changes.</summary>
    public string NetworkLine => string.Format(
        CultureInfo.CurrentCulture, strings.GetString("NetworkAttachNetworkLine"), NetworkName);

    public string Instruction => strings.GetString(
        Action == NetworkAttachmentAction.Connect ? "NetworksConnectInstruction" : "NetworksDisconnectInstruction");

    /// <summary>The default bridge takes no alias, and a disconnect has none, so neither shows the field.</summary>
    public bool IsAliasVisible => Action == NetworkAttachmentAction.Connect && NetworkName != "bridge";

    public bool IsAliasNoteVisible => Action == NetworkAttachmentAction.Connect && NetworkName == "bridge";

    [ObservableProperty]
    public partial NetworkAttachCandidate? SelectedCandidate { get; set; }

    [ObservableProperty]
    public partial string Alias { get; set; } = "";

    [ObservableProperty]
    public partial NetworkAttachMessages Messages { get; private set; } = new();

    /// <summary>Why Review is disabled, and the field that the link beside it leads to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewHint))]
    public partial FormReviewHint Review { get; private set; } = FormReviewHint.Clear;

    /// <summary>Why Review is disabled. Empty when it is enabled.</summary>
    public string ReviewHint => Review.Text;

    public NetworkAttachmentPlan Plan => plan;
    public bool IsReviewEnabled => SelectedCandidate is { CanChoose: true } && plan.IsExecutable;

    /// <summary>What the dialog would send: the chosen container's full ID and the alias without its outer spaces.</summary>
    public NetworkAttachmentRequest Request => new(
        Action, networkId, SelectedCandidate?.Id ?? "", IsAliasVisible ? Alias.Trim() : "");

    public ConsentContent? ReviewContent => IsReviewEnabled ? NetworkConsentText.Attachment(strings, plan) : null;

    /// <summary>Everything the dialog says right now about why it can't be reviewed. A person who can't see it needs to hear each once.</summary>
    public IReadOnlyList<string> CurrentMessages =>
        [.. ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries), .. Messages.ToLines()];

    public bool IsInReviewHint(string message) =>
        ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries).Contains(message);

    partial void OnSelectedCandidateChanged(NetworkAttachCandidate? value) => Revalidate();
    partial void OnAliasChanged(string value) => Revalidate();

    private NetworkAttachCandidate[] BuildCandidates(NetworkInspect network, IReadOnlyList<NetworkContainerFact> containers)
    {
        var connect = Action == NetworkAttachmentAction.Connect;
        var used = new HashSet<string>(StringComparer.Ordinal);
        return [.. containers
            .Where(container => NetworkAttachments.IsAttached(network, container) != connect)
            .OrderBy(container => container.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(container => container.Id, StringComparer.Ordinal)
            .Select(container =>
            {
                var reason = connect ? RefusalReason(container) : "";
                var candidate = new NetworkAttachCandidate(container.Id, container.Name, container.State, reason.Length == 0, reason);
                var suffix = candidate.ShortId;
                for (var number = 2; !used.Add(suffix); number++)
                    suffix = $"{candidate.ShortId}_{number}";
                return candidate with
                {
                    AutomationId = "NetworkAttachCandidate_" + suffix,
                    AccessibleName = reason.Length == 0
                        ? string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksAttachCandidateName"),
                            candidate.Name, candidate.ShortId, candidate.State)
                        : string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksAttachCandidateNameRefused"),
                            candidate.Name, candidate.ShortId, candidate.State, reason)
                };
            })];
    }

    // Only a container with a network of its own can join another one.
    private string RefusalReason(NetworkContainerFact container) => container.NetworkMode switch
    {
        _ when NetworkAttachments.UsesOwnNetwork(container.NetworkMode) => "",
        "host" => strings.GetString("NetworksConnectRefusedHost"),
        "none" => strings.GetString("NetworksConnectRefusedNone"),
        _ => strings.GetString("NetworksConnectRefusedShared")
    };

    private void Revalidate()
    {
        plan = NetworkAttachmentPlanner.Plan(inventory, Request, capabilities);
        var messages = BuildMessages();
        Review = FormReviewHint.For(strings, messages.General,
            new FormFieldState(FormField.Alias, strings.GetString("FormLabelNetworkAlias"), messages.Alias, true));
        Messages = messages with { General = "" };
        OnPropertyChanged(nameof(Plan));
        OnPropertyChanged(nameof(IsReviewEnabled));
        OnPropertyChanged(nameof(ReviewContent));
        OnPropertyChanged(nameof(Request));
    }

    private NetworkAttachMessages BuildMessages()
    {
        var capability = ResourceCreationCapability.Evaluate(capabilities);
        var alias = plan.Blocks.Select(block => block.Code).FirstOrDefault(code =>
            code is NetworkAttachmentBlockCode.AliasInvalid or NetworkAttachmentBlockCode.AliasTooLong or
                NetworkAttachmentBlockCode.AliasNotAllowed) switch
        {
            NetworkAttachmentBlockCode.AliasTooLong => strings.GetString("NetworkAttachErrorAliasTooLong"),
            NetworkAttachmentBlockCode.AliasInvalid or NetworkAttachmentBlockCode.AliasNotAllowed =>
                strings.GetString("NetworkAttachErrorAliasInvalid"),
            _ => ""
        };
        string general;
        if (!capability.IsAvailable)
            general = strings.GetString(capability.ClientTooOld
                ? "NetworksAttachUnavailableVersion"
                : "NetworksAttachUnavailableCapability");
        else if (SelectedCandidate is null)
            general = strings.GetString("NetworkAttachHintChoose");
        else if (!SelectedCandidate.CanChoose)
            general = SelectedCandidate.Reason;
        else if (!plan.IsExecutable && alias.Length == 0)
            general = strings.GetString("NetworkAttachErrorGeneric");
        else
            general = "";
        return new(general, alias);
    }
}
