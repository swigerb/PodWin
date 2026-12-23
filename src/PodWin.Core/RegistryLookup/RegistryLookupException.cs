namespace PodWin.Core.RegistryLookup;

public enum RegistryFailure
{
    /// <summary>The registry could not be reached.</summary>
    Offline,
    TimedOut,
    RateLimited,
    NotFound,
    /// <summary>The registry or the connection refused the request.</summary>
    Refused,
    Redirected,
    TooLarge,
    Malformed
}

/// <summary>
/// A registry lookup failed. The message is fixed for each failure and never holds a word of the response, a name or the
/// search text. Cancellation is not a failure: it stays an <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class RegistryLookupException(RegistryFailure failure, TimeSpan? retryAfter = null)
    : Exception(MessageFor(failure))
{
    public RegistryFailure Failure { get; } = failure;

    /// <summary>When the registry said to try again, if it did.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    private static string MessageFor(RegistryFailure failure) => failure switch
    {
        RegistryFailure.Offline => "The registry could not be reached.",
        RegistryFailure.TimedOut => "The registry did not answer in time.",
        RegistryFailure.RateLimited => "The registry is limiting requests.",
        RegistryFailure.NotFound => "The registry has no such repository or tag.",
        RegistryFailure.Refused => "The registry refused the request.",
        RegistryFailure.Redirected => "The registry redirected the request.",
        RegistryFailure.TooLarge => "The registry response is larger than the limit.",
        RegistryFailure.Malformed => "The registry response could not be understood.",
        _ => throw new ArgumentOutOfRangeException(nameof(failure))
    };
}
