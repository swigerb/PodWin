namespace PodWin.Core;

/// <summary>
/// What the validation of a Run needs to know about this PC. The caller reads it; the validation never reads the PC itself.
/// A fact that is not given is unknown, and unknown is never the same as fine.
/// </summary>
public sealed class OrdinaryRunHostFacts
{
    public static OrdinaryRunHostFacts Unknown { get; } = new();

    /// <summary>The TCP ports in use. A host port in this list is flagged beside its field.</summary>
    public HostPortSnapshot Ports { get; init; } = HostPortSnapshot.Unknown;
}
