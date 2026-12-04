using System.Text.Json;

namespace PodWin.Presentation;

public static class CrashDialogAppearance
{
    private const long maximumSettingsBytes = 64 * 1024;

    public static Appearance Read(string? settingsDirectory)
    {
        if (string.IsNullOrWhiteSpace(settingsDirectory))
            return Appearance.System;

        try
        {
            var path = Path.Combine(settingsDirectory, "settings.json");
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maximumSettingsBytes)
                return Appearance.System;

            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (!root.TryGetProperty("SchemaVersion", out var schema) ||
                !schema.TryGetInt32(out var version) ||
                version < 0 ||
                version > JsonSettingsStore.CurrentSchemaVersion ||
                !root.TryGetProperty(version == 0 ? "Theme" : "Appearance", out var appearance) ||
                appearance.ValueKind != JsonValueKind.String)
            {
                return Appearance.System;
            }

            var value = appearance.GetString();
            return Enum.TryParse<Appearance>(value, out var parsed) &&
                Enum.IsDefined(parsed) &&
                string.Equals(value, parsed.ToString(), StringComparison.Ordinal)
                    ? parsed
                    : Appearance.System;
        }
        catch (Exception)
        {
            return Appearance.System;
        }
    }

    public static bool ShouldUseDark(
        Appearance appearance, bool windowsAppsUseDarkTheme, bool highContrast)
    {
        if (highContrast)
            return false;

        return appearance switch
        {
            Appearance.Dark => true,
            Appearance.Light => false,
            Appearance.System => windowsAppsUseDarkTheme,
            _ => false
        };
    }

    public static bool ShouldUseSystemColors(uint highContrastFlags) =>
        (highContrastFlags & 0x0001) != 0;
}
