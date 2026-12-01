using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionSetupViewModelTests
{
    private static readonly SessionResourceLimits limits = new(8, 16384);

    [Theory]
    [InlineData("", SessionSetupValidationFailure.NameRequired)]
    [InlineData("a b", SessionSetupValidationFailure.NameInvalid)]
    [InlineData(" alpha ", SessionSetupValidationFailure.NameInvalid)]
    [InlineData("-alpha", SessionSetupValidationFailure.NameInvalid)]
    [InlineData("a/b", SessionSetupValidationFailure.NameInvalid)]
    [InlineData("Default", SessionSetupValidationFailure.NameReserved)]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz0123456789abcde",
        SessionSetupValidationFailure.NameTooLong)]
    public void SessionNameValidatorRejectsUnsafeNames(
        string name, SessionSetupValidationFailure expected) =>
        Assert.Equal(expected, SessionSetupValidator.ValidateName(name));

    [Theory]
    [InlineData("a")]
    [InlineData("7.alpha-test_1")]
    [InlineData("PodWinStore")]
    public void SessionNameValidatorAcceptsSupportedNames(string name) =>
        Assert.Equal(SessionSetupValidationFailure.None,
            SessionSetupValidator.ValidateName(name));

    [Fact]
    public void SessionNameValidatorRejectsCaseInsensitiveDiscoveryCollisions() =>
        Assert.Equal(SessionSetupValidationFailure.NameInUse,
            SessionSetupValidator.ValidateName("ALPHA", ["alpha"]));

    [Fact]
    public void SetupViewModelDefaultsToSafeResourcesAndPublishesInlineFailure()
    {
        var model = new SessionSetupViewModel(
            LocalizationTests.English, limits, []);

        Assert.Equal("PodWin", model.Name);
        Assert.Equal(2, model.CpuCount);
        Assert.Equal(2048, model.MemorySizeInMB);
        Assert.True(model.IsValid);
        model.Name = "existing";
        Assert.True(model.IsValid);

        model.Name = "EXISTING";
        var collision = new SessionSetupViewModel(
            LocalizationTests.English, limits, ["existing"])
        {
            Name = "EXISTING"
        };
        Assert.False(collision.IsValid);
        Assert.Equal(
            LocalizationTests.English.GetString("SessionSetupNameInUse"),
            collision.ValidationMessage);
    }

    [Fact]
    public void SetupViewModelRejectsFractionalAndExcessResources()
    {
        var model = new SessionSetupViewModel(
            LocalizationTests.English, limits, []);

        model.CpuCount = 1.5;
        Assert.False(model.IsValid);
        model.CpuCount = 8;
        model.MemorySizeInMB = 16385;
        Assert.False(model.IsValid);
        model.MemorySizeInMB = 16384;
        Assert.True(model.TryCreateRequest(out var request));
        Assert.Equal(new SessionCreationRequest("PodWin", 8, 16384), request);
    }
}
