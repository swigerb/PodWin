using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;

namespace PodWin.Presentation;

public enum ImageUpdatesStep
{
    /// <summary>The dialog says which registries it would ask. Nothing was read or sent.</summary>
    Ask,
    Checking,
    Results
}

/// <summary>What the check found for one image of the list.</summary>
/// <param name="Image">The row of the list, which holds the reference that a pull would use.</param>
public sealed record ImageUpdateRow(
    ImageListItem Image, string Name, ImageUpdateState State, string StateText, string Detail, bool CanPull, string PullName, int Index)
{
    public bool IsUpdate => State == ImageUpdateState.UpdateAvailable;
    public bool IsUpToDate => State == ImageUpdateState.UpToDate;
    public bool IsUnknown => State == ImageUpdateState.CannotTell;
    public bool HasDetail => Detail.Length > 0;

    // The place in the results, so that each row has identifiers of its own whatever the image is called.
    public string StateAutomationId => "ImageUpdateState_" + Index.ToString(CultureInfo.InvariantCulture);
    public string NameAutomationId => "ImageUpdateName_" + Index.ToString(CultureInfo.InvariantCulture);
    public string DetailAutomationId => "ImageUpdateDetail_" + Index.ToString(CultureInfo.InvariantCulture);
    public string PullAutomationId => "ImageUpdatePull_" + Index.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Check for updates: it says which registries it would ask, asks them only when the person chooses Check, and shows an answer for
/// every image. Opening the dialog reads the policy of the PC and nothing else. It changes nothing: a pull has its own review.
/// </summary>
public sealed partial class ImageUpdatesViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly IReadOnlyList<ImageListItem> images;
    private readonly Func<ImageSummary, CancellationToken, Task<ImageInspect>> inspect;
    private readonly TimeProvider time;
    private readonly bool canPull;
    private readonly WslPolicySnapshot policy;
    private readonly Dictionary<string, (string Name, string Address, IRegistryLookup Lookup)> registries;

    /// <param name="images">Every image of the list, whatever its search hides.</param>
    /// <param name="registries">The registries to ask. Making them sends no request.</param>
    /// <param name="inspect">Reads one local image, which tells the digest that it was pulled with.</param>
    /// <param name="canPull">Whether the page offers a pull.</param>
    public ImageUpdatesViewModel(
        IUiStrings strings, IReadOnlyList<ImageListItem> images, ImageRegistries registries, WslPolicySnapshot policy,
        Func<ImageSummary, CancellationToken, Task<ImageInspect>> inspect, bool canPull, TimeProvider? timeProvider = null)
    {
        this.strings = strings;
        this.images = images;
        this.policy = policy;
        this.inspect = inspect;
        this.canPull = canPull;
        time = timeProvider ?? TimeProvider.System;
        this.registries = new(StringComparer.Ordinal)
        {
            [RegistryServer.DockerHub] = (strings.GetString("ImagePickerSourceDockerHub"), "hub.docker.com", registries.DockerHub),
            ["mcr.microsoft.com"] = (strings.GetString("ImagePickerSourceMcr"), "mcr.microsoft.com", registries.Mcr),
            ["quay.io"] = (strings.GetString("ImagePickerSourceQuay"), "quay.io", registries.Quay)
        };

        var asked = images
            .Select(image => ImageUpdateSource.From(image.Image))
            .Where(source => source is not null && Refusal(source) is null)
            .GroupBy(source => source!.Server, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        RegistryLines = [.. this.registries
            .Where(registry => asked.ContainsKey(registry.Key))
            .Select(registry => Format(asked[registry.Key] == 1 ? "ImageUpdatesRegistryOne" : "ImageUpdatesRegistry",
                registry.Value.Name, registry.Value.Address, asked[registry.Key]))];
        var skipped = images.Count - asked.Values.Sum();
        SkippedText = skipped switch
        {
            0 => "",
            1 => strings.GetString("ImageUpdatesSkippedOne"),
            _ => Format("ImageUpdatesSkipped", skipped)
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsk))]
    [NotifyPropertyChangedFor(nameof(IsChecking))]
    [NotifyPropertyChangedFor(nameof(IsResults))]
    [NotifyPropertyChangedFor(nameof(ShowsPullNote))]
    public partial ImageUpdatesStep Step { get; private set; }

    /// <summary>One answer for every image: the ones with an update first, then the ones without an answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPullNote))]
    public partial IReadOnlyList<ImageUpdateRow> Rows { get; private set; } = [];

    /// <summary>What the check does or found. It is read out when the step changes.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial double Progress { get; private set; }

    public double ProgressMaximum => Math.Max(1, images.Count);

    /// <summary>The registries that Check asks, with their address and the number of images.</summary>
    public IReadOnlyList<string> RegistryLines { get; }
    public string SkippedText { get; }
    public bool AsksRegistries => RegistryLines.Count > 0;
    public bool CanCheck => AsksRegistries;
    public bool IsAsk => Step == ImageUpdatesStep.Ask;
    public bool IsChecking => Step == ImageUpdatesStep.Checking;
    public bool IsResults => Step == ImageUpdatesStep.Results;

    /// <summary>Whether to say that a pull leaves running containers alone.</summary>
    public bool ShowsPullNote => IsResults && Rows.Any(row => row.IsUpdate);

    /// <summary>
    /// Asks the registries, one image after the other. The person chose it, so this is the one place that sends a request. A
    /// registry that can't be reached or limits requests isn't asked again, and its other images say the same reason.
    /// </summary>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (!IsAsk || !CanCheck)
            return;
        Status = strings.GetString("ImageUpdatesChecking");
        Step = ImageUpdatesStep.Checking;
        var stopped = new Dictionary<string, ImageUpdateResult>(StringComparer.Ordinal);
        var found = new List<(ImageListItem Image, ImageUpdateSource? Source, ImageUpdateResult Result)>();
        foreach (var image in images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = ImageUpdateSource.From(image.Image);
            found.Add((image, source, await CheckAsync(image, source, stopped, cancellationToken)));
            Progress = found.Count;
        }
        cancellationToken.ThrowIfCancellationRequested();
        Rows = [.. found
            .OrderBy(entry => entry.Result.State switch
            {
                ImageUpdateState.UpdateAvailable => 0,
                ImageUpdateState.CannotTell => 1,
                _ => 2
            })
            .Select((entry, index) => Row(entry.Image, entry.Source, entry.Result, index))];
        Status = Summary();
        Step = ImageUpdatesStep.Results;
    }

    private async Task<ImageUpdateResult> CheckAsync(
        ImageListItem image, ImageUpdateSource? source, Dictionary<string, ImageUpdateResult> stopped, CancellationToken cancellationToken)
    {
        if (source is null)
            return ImageUpdateResult.CannotTell(ImageUpdateReason.NoTag);
        if (Refusal(source) is { } refusal)
            return ImageUpdateResult.CannotTell(refusal);
        if (stopped.TryGetValue(source.Server, out var earlier))
            return earlier;

        ImageInspect local;
        try
        {
            local = await inspect(image.Image, cancellationToken);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The image may be gone, or the list may have changed. The registry isn't asked about an image that can't be read.
            return ImageUpdateResult.CannotTell(ImageUpdateReason.NotRead);
        }
        var digests = source.DigestsOf(local);
        // The registry never gave this image to the PC, so it isn't told about it either.
        if (digests.IsEmpty)
            return ImageUpdateResult.CannotTell(ImageUpdateReason.LocalImage);

        var lookup = registries[source.Server].Lookup;
        try
        {
            var offered = await lookup.GetTagAsync(source.Repository, source.Tag, cancellationToken);
            return await ImageUpdateCheck.CompareAsync(digests, local.Os, local.Architecture, offered,
                lookup.Capabilities.CanReadDigest
                    ? ReadEarlierAsync
                    : null,
                cancellationToken);
        }
        catch (RegistryLookupException failure)
        {
            return Stop(failure);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Whatever else goes wrong with one image, the others still get their answer, and this one never counts as current.
            return ImageUpdateResult.CannotTell(ImageUpdateReason.Failed);
        }

        // The comparison keeps its answer when an earlier digest can't be read, so the failure of the registry is noted here.
        async Task<ImmutableArray<RegistryPlatform>> ReadEarlierAsync(string digest, CancellationToken token)
        {
            try
            {
                return await lookup.GetPlatformsAsync(source.Repository, digest, token);
            }
            catch (RegistryLookupException failure)
            {
                Stop(failure);
                throw;
            }
        }

        ImageUpdateResult Stop(RegistryLookupException failure)
        {
            var result = ImageUpdateResult.From(failure);
            if (ImageUpdateResult.StopsRegistry(failure))
                stopped[source.Server] = result;
            return result;
        }
    }

    // Why a registry isn't asked at all, or null when it is.
    private ImageUpdateReason? Refusal(ImageUpdateSource source) =>
        policy.EvaluateRegistry(source.Server) == RegistryAccess.Blocked ? ImageUpdateReason.Blocked
        : registries.ContainsKey(source.Server) ? null
        : ImageUpdateReason.UnknownRegistry;

    private ImageUpdateRow Row(ImageListItem image, ImageUpdateSource? source, ImageUpdateResult result, int index)
    {
        var name = image.Reference.Length > 0 && source is not null ? image.Reference : image.ShortId;
        return new(image, name, result.State,
            strings.GetString(result.State switch
            {
                ImageUpdateState.UpToDate => "ImageUpdatesUpToDate",
                ImageUpdateState.UpdateAvailable => "ImageUpdatesAvailable",
                _ => "ImageUpdatesUnknown"
            }),
            Detail(source, result),
            canPull && result.State == ImageUpdateState.UpdateAvailable,
            Format("ImageUpdatesPullName", name), index);
    }

    private string Detail(ImageUpdateSource? source, ImageUpdateResult result)
    {
        var server = source?.Server ?? "";
        var registry = registries.TryGetValue(server, out var known) ? known.Name : server;
        return result.Reason switch
        {
            ImageUpdateReason.None => "",
            ImageUpdateReason.PlatformNotCompared => Format("ImageUpdatesReasonPlatformNotCompared", registry),
            ImageUpdateReason.NoTag => strings.GetString("ImageUpdatesReasonNoTag"),
            ImageUpdateReason.LocalImage => strings.GetString("ImageUpdatesReasonLocalImage"),
            ImageUpdateReason.UnknownRegistry => Format("ImageUpdatesReasonUnknownRegistry", registry),
            ImageUpdateReason.Blocked => Format("ImageUpdatesReasonBlocked", registry),
            ImageUpdateReason.NotRead => strings.GetString("ImageUpdatesReasonNotRead"),
            ImageUpdateReason.NoDigest => Format("ImageUpdatesReasonNoDigest", registry),
            ImageUpdateReason.NoPlatform => Format("ImageUpdatesReasonNoPlatform", registry),
            ImageUpdateReason.NotFound => Format("ImageUpdatesReasonNotFound", registry),
            ImageUpdateReason.Refused => Format("ImageUpdatesReasonRefused", registry),
            ImageUpdateReason.Offline => Format("ImagePickerFailOffline", registry),
            ImageUpdateReason.TimedOut => Format("ImagePickerFailTimedOut", registry),
            ImageUpdateReason.RateLimited when result.RetryAfter is { } wait =>
                Format("ImagePickerFailRateLimitedAt", registry, RetryTime(wait)),
            ImageUpdateReason.RateLimited => Format("ImagePickerFailRateLimited", registry),
            _ => Format("ImageUpdatesReasonFailed", registry)
        };
    }

    private string RetryTime(TimeSpan wait)
    {
        var now = time.GetLocalNow();
        var at = now + wait;
        return at.ToString(at.Date == now.Date ? "t" : "g", CultureInfo.CurrentCulture);
    }

    // The three numbers, so that a check without a single answer never reads as good news.
    private string Summary() => Format("ImageUpdatesSummary",
        Rows.Count(row => row.IsUpdate), Rows.Count(row => row.IsUpToDate), Rows.Count(row => row.IsUnknown));

    private string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), arguments);
}
