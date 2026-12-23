using System.Collections.Immutable;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record RecentImage(string Reference, DateTimeOffset PulledAt);

/// <summary>
/// The last pulled references, newest first, and the references that the person pinned, in the person's order. Only a
/// reference that passes PodWin's own pull validator is ever in a list.
/// </summary>
public sealed record ImageShortLists(ImmutableArray<RecentImage> Recent, ImmutableArray<string> Pinned)
{
    public const int MaximumRecent = 20;
    public const int MaximumPinned = 50;

    public static ImageShortLists Empty { get; } = new([], []);

    public bool CanPin => Pinned.Length < MaximumPinned;

    /// <summary>Puts a pulled reference first. A reference that is in the list already moves to the front.</summary>
    public ImageShortLists AddRecent(string reference, DateTimeOffset pulledAt)
    {
        Require(reference);
        return this with
        {
            Recent = [.. Recent.Where(item => item.Reference != reference).Prepend(new RecentImage(reference, pulledAt)).Take(MaximumRecent)]
        };
    }

    /// <summary>Adds a reference to the end of the pins. Pinning a pinned reference changes nothing.</summary>
    public ImageShortLists Pin(string reference)
    {
        Require(reference);
        if (Pinned.Contains(reference, StringComparer.Ordinal))
            return this;
        return CanPin ? this with { Pinned = Pinned.Add(reference) } : throw new InvalidOperationException("The pinned list is full.");
    }

    public ImageShortLists Unpin(string reference) =>
        this with { Pinned = [.. Pinned.Where(pinned => pinned != reference)] };

    private static void Require(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!ImageReferenceValidator.IsValid(reference))
            throw new ArgumentException("The reference is not a valid image reference.", nameof(reference));
    }
}
