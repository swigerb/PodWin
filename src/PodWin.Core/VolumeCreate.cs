namespace PodWin.Core;

/// <summary>The two volume types that WSLc 3.1.0 creates. Guest is the default driver.</summary>
public enum VolumeType
{
    /// <summary>Data lives inside the session's disk.</summary>
    Guest,

    /// <summary>A separate virtual disk on this PC with a fixed maximum size.</summary>
    Vhd
}

/// <summary>
/// One volume to create. <paramref name="SizeGigabytes"/> counts only for <see cref="VolumeType.Vhd"/>, whose
/// <c>SizeBytes</c> option must be greater than zero
/// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCVhdVolume.cpp#L30-L66">WSLCVhdVolume.cpp</see>).
/// A guest volume takes no options, and PodWin offers none of <c>Fixed</c>, <c>Uid</c> or <c>Gid</c>.
/// </summary>
public sealed record VolumeCreateRequest(string Name, VolumeType Type = VolumeType.Guest, int SizeGigabytes = 0)
{
    public const int MinimumSizeGigabytes = 1;
    public const int MaximumSizeGigabytes = 1024;
    public const long BytesPerGigabyte = 1L << 30;

    /// <summary>The WSLc driver name, as in <c>WSLCVolumeMetadata.h</c>.</summary>
    public string Driver => Type == VolumeType.Vhd ? "vhd" : "guest";

    /// <summary>Zero for a guest volume. A VHD volume's maximum size in bytes.</summary>
    public long SizeBytes => Type == VolumeType.Vhd ? SizeGigabytes * BytesPerGigabyte : 0;
}

public static class VolumeCreateValidator
{
    public static IReadOnlyList<ResourceCreateError> Validate(VolumeCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        List<ResourceCreateError> errors = [];
        if (ResourceNames.Check(request.Name, isNetwork: false) is { } name)
            errors.Add(new(name));
        if (!Enum.IsDefined(request.Type))
            errors.Add(new(ResourceCreateErrorCode.TypeInvalid));
        else if (request.Type == VolumeType.Vhd)
        {
            if (request.SizeGigabytes == 0)
                errors.Add(new(ResourceCreateErrorCode.SizeRequired));
            else if (request.SizeGigabytes is < VolumeCreateRequest.MinimumSizeGigabytes or
                > VolumeCreateRequest.MaximumSizeGigabytes)
                errors.Add(new(ResourceCreateErrorCode.SizeOutOfRange));
        }
        return errors.AsReadOnly();
    }
}

public sealed class VolumeCreatePlan
{
    internal VolumeCreatePlan(
        RuntimeSession session, VolumeCreateRequest request,
        IReadOnlyList<ResourceCreateError> errors, ResourceCreationCapability capability)
    {
        Session = session;
        Request = request;
        Errors = Array.AsReadOnly(errors.ToArray());
        Capability = capability;
    }

    public RuntimeSession Session { get; }
    public VolumeCreateRequest Request { get; }

    /// <summary>Invalid input, and a name that the fresh list already holds.</summary>
    public IReadOnlyList<ResourceCreateError> Errors { get; }

    public ResourceCreationCapability Capability { get; }
    public bool IsExecutable => Errors.Count == 0 && Capability.IsAvailable;
}

/// <summary>Consent names the exact session and every option that is sent.</summary>
public sealed class VolumeCreateConsent
{
    public VolumeCreateConsent(RuntimeSession session, VolumeCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        if (VolumeCreateValidator.Validate(request).Count != 0)
            throw new ArgumentException("Consent must name one valid volume.", nameof(request));

        Session = session;
        Request = request;
    }

    public RuntimeSession Session { get; }
    public VolumeCreateRequest Request { get; }
}
