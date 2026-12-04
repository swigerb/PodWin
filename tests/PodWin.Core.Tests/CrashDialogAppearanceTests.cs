using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class CrashDialogAppearanceTests : IDisposable
{
    private readonly string directory = Path.Combine(
        Path.GetTempPath(), "crash-dialog-appearance-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("Dark", Appearance.Dark)]
    [InlineData("Light", Appearance.Light)]
    [InlineData("System", Appearance.System)]
    public void ReadsCurrentAppearanceWithoutThrowing(string saved, Appearance expected)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "settings.json"),
            $$"""{"SchemaVersion":2,"Appearance":"{{saved}}"}""");

        Assert.Equal(expected, CrashDialogAppearance.Read(directory));
    }

    [Fact]
    public void ReadsVersionZeroTheme()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "settings.json"),
            """{"SchemaVersion":0,"Theme":"Dark"}""");

        Assert.Equal(Appearance.Dark, CrashDialogAppearance.Read(directory));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not-json")]
    [InlineData("""{"SchemaVersion":999,"Appearance":"Dark"}""")]
    [InlineData("""{"SchemaVersion":2,"Appearance":"dark"}""")]
    [InlineData("""{"SchemaVersion":2}""")]
    public void MissingOrInvalidSettingsFallBackToSystem(string? json)
    {
        if (json is not null)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "settings.json"), json);
        }

        Assert.Equal(Appearance.System, CrashDialogAppearance.Read(
            json is null ? null : directory));
    }

    [Fact]
    public void UnreadableSettingsPathFallsBackToSystem()
    {
        Directory.CreateDirectory(Path.Combine(directory, "settings.json"));

        Assert.Equal(Appearance.System, CrashDialogAppearance.Read(directory));
    }

    [Theory]
    [MemberData(nameof(ThemeDecisionCases))]
    public void ThemeDecisionUsesHighContrastAsAnOverride(
        Appearance appearance, bool windowsDark, bool highContrast, bool expected)
    {
        Assert.Equal(
            expected,
            CrashDialogAppearance.ShouldUseDark(appearance, windowsDark, highContrast));
    }

    public static TheoryData<Appearance, bool, bool, bool> ThemeDecisionCases() =>
        new()
        {
            { Appearance.Dark, false, false, true },
            { Appearance.Dark, true, false, true },
            { Appearance.Dark, false, true, false },
            { Appearance.Dark, true, true, false },
            { Appearance.Light, false, false, false },
            { Appearance.Light, true, false, false },
            { Appearance.Light, false, true, false },
            { Appearance.Light, true, true, false },
            { Appearance.System, false, false, false },
            { Appearance.System, true, false, true },
            { Appearance.System, false, true, false },
            { Appearance.System, true, true, false }
        };

    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, true)]
    [InlineData(2u, false)]
    [InlineData(3u, true)]
    public void SystemColorSelectionUsesTheHighContrastOnFlag(
        uint highContrastFlags, bool expected)
    {
        Assert.Equal(
            expected,
            CrashDialogAppearance.ShouldUseSystemColors(highContrastFlags));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
