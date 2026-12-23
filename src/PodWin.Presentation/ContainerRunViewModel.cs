using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ContainerRunViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly RuntimeCapabilityContext capabilities;
    private OrdinaryContainerRunValidation validation = null!;
    private bool nameEdited;
    private bool hostPortEdited;
    private bool containerPortEdited;

    public ContainerRunViewModel(
        IUiStrings strings,
        ImageSummary image,
        RuntimeSession target,
        RuntimeCapabilityContext capabilities,
        bool isAvailable = true,
        string unavailableReason = "")
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(capabilities);

        this.strings = strings;
        this.capabilities = capabilities;
        Image = image;
        Target = target;
        IsAvailable = isAvailable;
        UnavailableReason = unavailableReason;
        Revalidate();
    }

    public ImageSummary Image { get; }
    public RuntimeSession Target { get; }
    public string ImageReference => $"{Image.Repository}:{Image.Tag}";
    public string FullImageId => Image.Id;
    public bool IsAvailable { get; }
    public bool Available => IsAvailable;
    public string UnavailableReason { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string ArgumentsText { get; set; } = "";

    [ObservableProperty]
    public partial bool PublishPort { get; set; }

    [ObservableProperty]
    public partial int? HostPort { get; set; }

    [ObservableProperty]
    public partial int? ContainerPort { get; set; }

    public OrdinaryContainerRunValidation Validation => validation;
    public OrdinaryContainerRunPlan? Plan => validation.Plan;
    public IReadOnlyList<RunConfigurationError> Errors => validation.Errors;

    // A field that is still untouched has no message of its own; ReviewHint already says that it is needed.
    [ObservableProperty]
    public partial RunFormMessages Messages { get; private set; } = new();

    /// <summary>Why Review is disabled. Empty when it is enabled.</summary>
    [ObservableProperty]
    public partial string ReviewHint { get; private set; } = "";

    /// <summary>
    /// Everything the form says right now about why it can't be reviewed: the Review hint, then the message beside each
    /// field. A person who can't see the form needs to hear each of them once.
    /// </summary>
    public IReadOnlyList<string> CurrentMessages =>
        [.. ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries), .. Messages.ToLines()];

    public bool IsInReviewHint(string message) =>
        ReviewHint.Split('\n', StringSplitOptions.RemoveEmptyEntries).Contains(message);

    public bool IsRunEnabled => IsAvailable && Plan is not null;
    public OrdinaryContainerRunPlan? ConfirmedPlan { get; private set; }
    public bool IsReviewConfirmed => ConfirmedPlan is not null;
    public ConsentContent? ReviewContent => Plan is { } plan
        ? ContainerRunConsentText.Review(strings, plan)
        : null;

    partial void OnNameChanged(string value)
    {
        nameEdited = true;
        Revalidate();
    }

    partial void OnArgumentsTextChanged(string value) => Revalidate();

    partial void OnPublishPortChanged(bool value)
    {
        hostPortEdited = containerPortEdited = false;
        Revalidate();
    }

    partial void OnHostPortChanged(int? value)
    {
        hostPortEdited = true;
        Revalidate();
    }

    partial void OnContainerPortChanged(int? value)
    {
        containerPortEdited = true;
        Revalidate();
    }

    public bool ConfirmReview()
    {
        if (!IsRunEnabled)
            return false;

        ConfirmedPlan = Plan;
        OnPropertyChanged(nameof(IsReviewConfirmed));
        OnPropertyChanged(nameof(ConfirmedPlan));
        return true;
    }

    public void CancelForm() => Cancel();

    public void CancelReview() => Cancel();

    public void Cancel()
    {
        ConfirmedPlan = null;
        OnPropertyChanged(nameof(IsReviewConfirmed));
        OnPropertyChanged(nameof(ConfirmedPlan));
    }

    public async Task<OrdinaryContainerRunResult?> ExecuteConfirmedAsync(
        Func<RuntimeSession, CancellationToken, Task<Inventory>> readInventory,
        Func<OrdinaryContainerRunPlan, CancellationToken, Task<OrdinaryContainerRunResult>> run,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(readInventory);
        ArgumentNullException.ThrowIfNull(run);
        var plan = ConfirmedPlan;
        if (plan is null)
            return null;

        var inventory = await readInventory(plan.Target, cancellationToken).ConfigureAwait(false);
        var current = inventory.Images.Any(image =>
            string.Equals(image.Id, plan.ImageId, StringComparison.Ordinal) &&
            string.Equals(
                $"{image.Repository}:{image.Tag}",
                plan.ImageReference,
                StringComparison.Ordinal));
        if (!current)
            return new(
                OrdinaryContainerRunOutcome.ImageChanged,
                OrdinaryContainerRunFailure.ImageChanged,
                null,
                null,
                null);

        return await run(plan, cancellationToken).ConfigureAwait(false);
    }

    public static ImmutableArray<string> ParseArguments(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
            return [];

        var arguments = ImmutableArray.CreateBuilder<string>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                arguments.Add(text[start..index]);
                index++;
                start = index + 1;
                continue;
            }

            // WinUI multiline TextBox values can use bare CR.
            if (text[index] is '\r' or '\n')
            {
                arguments.Add(text[start..index]);
                start = index + 1;
            }
        }

        if (start < text.Length)
            arguments.Add(text[start..]);
        return arguments.ToImmutable();
    }

    private void Revalidate()
    {
        ContainerPortMapping[] ports = PublishPort
            ? [
                new()
                {
                    HostAddress = "127.0.0.1",
                    HostPort = HostPort,
                    ContainerPort = ContainerPort ?? 0,
                    Protocol = ContainerPortProtocol.Tcp
                }
            ]
            : [];
        var command = ParseArguments(ArgumentsText);
        var configuration = new ContainerRunConfiguration
        {
            Image = ImageReference,
            Name = Name,
            Command = command,
            Ports = ports
        };

        validation = OrdinaryContainerRunPolicy.Validate(
            configuration, Image, Target, capabilities);
        ConfirmedPlan = null;
        OnPropertyChanged(nameof(Validation));
        OnPropertyChanged(nameof(Plan));
        OnPropertyChanged(nameof(Errors));
        var messages = RunFieldErrorText.ByField(strings, validation.Errors);
        ReviewHint = IsAvailable ? messages.First : UnavailableReason;
        Messages = messages with
        {
            Name = nameEdited ? messages.Name : "",
            HostPort = hostPortEdited ? messages.HostPort : "",
            ContainerPort = containerPortEdited ? messages.ContainerPort : ""
        };
        OnPropertyChanged(nameof(IsRunEnabled));
        OnPropertyChanged(nameof(ReviewContent));
        OnPropertyChanged(nameof(ConfirmedPlan));
        OnPropertyChanged(nameof(IsReviewConfirmed));
    }
}
