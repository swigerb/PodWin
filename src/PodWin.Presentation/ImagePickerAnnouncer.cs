namespace PodWin.Presentation;

/// <summary>
/// Decides what the line above the buttons says out loud. Each change is said once: what the dialog found for the last action
/// first, then what the review will do. Something that is the same as what was said, and something empty, is not said again.
/// </summary>
public sealed class ImagePickerAnnouncer(string spokenResult, string spokenReview)
{
    private string result = spokenResult;
    private string review = spokenReview;

    /// <summary>The words to say for the current texts, or null when there is nothing new. The current texts count as said afterwards.</summary>
    public string? Take(string currentResult, string currentReview)
    {
        var parts = new List<string>(2);
        if (!string.Equals(currentResult, result, StringComparison.Ordinal))
        {
            result = currentResult;
            if (result.Length > 0)
                parts.Add(result);
        }
        if (!string.Equals(currentReview, review, StringComparison.Ordinal))
        {
            review = currentReview;
            if (review.Length > 0)
                parts.Add(review);
        }
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }
}
