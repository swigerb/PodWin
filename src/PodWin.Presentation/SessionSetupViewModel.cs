using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed record SessionResourceLimits(uint MaxCpuCount, uint MaxMemorySizeInMB)
{
    public const uint MinimumCpuCount = 1;
    public const uint MinimumMemorySizeInMB = 1024;
    public const uint MemoryStepInMB = 512;
    public const uint AbsoluteMaximumCpuCount = 64;
    public const uint AbsoluteMaximumMemorySizeInMB = 64 * 1024;

    public static SessionResourceLimits Persistence => new(
        AbsoluteMaximumCpuCount, AbsoluteMaximumMemorySizeInMB);

    public static SessionResourceLimits Current
    {
        get
        {
            var halfMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 2 / (1024 * 1024);
            var maximumMemory = Math.Min((ulong)AbsoluteMaximumMemorySizeInMB, (ulong)halfMemory);
            maximumMemory = maximumMemory / MemoryStepInMB * MemoryStepInMB;
            return new(
                (uint)Math.Max(1, Math.Min(Environment.ProcessorCount, AbsoluteMaximumCpuCount)),
                (uint)Math.Max(MinimumMemorySizeInMB, maximumMemory));
        }
    }
}

public enum SessionSetupValidationFailure
{
    None,
    NameRequired,
    NameTooLong,
    NameInvalid,
    NameReserved,
    NameInUse,
    CpuOutOfRange,
    MemoryOutOfRange
}

public static partial class SessionSetupValidator
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidNamePattern();

    public static SessionSetupValidationFailure ValidateName(
        string? name, IEnumerable<string>? discoveredSessionNames = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return SessionSetupValidationFailure.NameRequired;
        if (name.Length > 64)
            return SessionSetupValidationFailure.NameTooLong;
        if (!ValidNamePattern().IsMatch(name))
            return SessionSetupValidationFailure.NameInvalid;
        if (name.Equals("default", StringComparison.OrdinalIgnoreCase))
            return SessionSetupValidationFailure.NameReserved;
        if (discoveredSessionNames?.Any(existing =>
            name.Equals(existing, StringComparison.OrdinalIgnoreCase)) == true)
            return SessionSetupValidationFailure.NameInUse;
        return SessionSetupValidationFailure.None;
    }

    public static SessionSetupValidationFailure Validate(
        SessionCreationRequest? request, SessionResourceLimits limits,
        IEnumerable<string>? discoveredSessionNames = null)
    {
        if (request is null)
            return SessionSetupValidationFailure.NameRequired;
        var nameFailure = ValidateName(request.Name, discoveredSessionNames);
        if (nameFailure != SessionSetupValidationFailure.None)
            return nameFailure;
        if (request.CpuCount is < SessionResourceLimits.MinimumCpuCount ||
            request.CpuCount > limits.MaxCpuCount)
            return SessionSetupValidationFailure.CpuOutOfRange;
        if (request.MemorySizeInMB < SessionResourceLimits.MinimumMemorySizeInMB ||
            request.MemorySizeInMB > limits.MaxMemorySizeInMB)
            return SessionSetupValidationFailure.MemoryOutOfRange;
        return SessionSetupValidationFailure.None;
    }

    public static bool IsPersistable(
        SessionCreationRequest? request, SessionResourceLimits limits) =>
        Validate(request, limits) == SessionSetupValidationFailure.None;

    public static bool IsStructurallyPersistable(SessionCreationRequest? request) =>
        IsPersistable(request, SessionResourceLimits.Persistence);
}

public sealed partial class SessionSetupViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly string[] discoveredSessionNames;

    public SessionSetupViewModel(
        IUiStrings strings, SessionResourceLimits limits, IEnumerable<string> discoveredSessionNames)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(discoveredSessionNames);
        ArgumentNullException.ThrowIfNull(limits);
        this.strings = strings;
        Limits = limits;
        this.discoveredSessionNames = discoveredSessionNames.ToArray();
        CpuCount = Math.Min(2, limits.MaxCpuCount);
        MemorySizeInMB = Math.Min(2048u, limits.MaxMemorySizeInMB);
    }

    public SessionResourceLimits Limits { get; }
    public uint MinimumCpuCount => Math.Min(
        SessionResourceLimits.MinimumCpuCount, Limits.MaxCpuCount);
    public uint MinimumMemorySizeInMB => Math.Min(
        SessionResourceLimits.MinimumMemorySizeInMB, Limits.MaxMemorySizeInMB);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial string Name { get; set; } = "PodWin";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial double CpuCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial double MemorySizeInMB { get; set; }

    public bool IsValid => TryCreateRequest(out _);
    public bool HasValidationError => !IsValid;

    public string ValidationMessage
    {
        get
        {
            var failure = ValidateValues();
            return failure switch
            {
                SessionSetupValidationFailure.None => string.Empty,
                SessionSetupValidationFailure.NameRequired =>
                    strings.GetString("SessionSetupNameRequired"),
                SessionSetupValidationFailure.NameTooLong =>
                    strings.GetString("SessionSetupNameTooLong"),
                SessionSetupValidationFailure.NameInvalid =>
                    strings.GetString("SessionSetupNameInvalid"),
                SessionSetupValidationFailure.NameReserved =>
                    strings.GetString("SessionSetupNameReserved"),
                SessionSetupValidationFailure.NameInUse =>
                    strings.GetString("SessionSetupNameInUse"),
                SessionSetupValidationFailure.CpuOutOfRange =>
                    string.Format(
                        System.Globalization.CultureInfo.CurrentCulture,
                        strings.GetString("SessionSetupCpuRange"),
                        Limits.MaxCpuCount),
                SessionSetupValidationFailure.MemoryOutOfRange =>
                    string.Format(
                        System.Globalization.CultureInfo.CurrentCulture,
                        strings.GetString("SessionSetupMemoryRange"),
                        Limits.MaxMemorySizeInMB),
                _ => throw new InvalidOperationException("Unknown session setup validation failure.")
            };
        }
    }

    public bool TryCreateRequest(out SessionCreationRequest request)
    {
        request = null!;
        if (!IsWholeNumber(CpuCount) || CpuCount > uint.MaxValue ||
            !IsWholeNumber(MemorySizeInMB) || MemorySizeInMB > uint.MaxValue)
            return false;
        var candidate = new SessionCreationRequest(
            Name ?? string.Empty, (uint)CpuCount, (uint)MemorySizeInMB);
        if (SessionSetupValidator.Validate(candidate, Limits, discoveredSessionNames) !=
            SessionSetupValidationFailure.None)
            return false;
        request = candidate;
        return true;
    }

    private SessionSetupValidationFailure ValidateValues()
    {
        if (!IsWholeNumber(CpuCount) || CpuCount > uint.MaxValue)
            return SessionSetupValidationFailure.CpuOutOfRange;
        if (!IsWholeNumber(MemorySizeInMB) || MemorySizeInMB > uint.MaxValue)
            return SessionSetupValidationFailure.MemoryOutOfRange;
        return SessionSetupValidator.Validate(
            new(Name ?? string.Empty, (uint)CpuCount, (uint)MemorySizeInMB),
            Limits,
            discoveredSessionNames);
    }

    private static bool IsWholeNumber(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) &&
        value == Math.Floor(value);
}
