namespace PodWin.Presentation;

// A port is a whole number in 1..65535; anything else is invalid input, never silently truncated.
public static class RunPortInput
{
    public static int? FromNumberBox(double value) =>
        double.IsFinite(value) && value == Math.Floor(value) && value is >= 1 and <= 65535
            ? (int)value
            : null;

    /// <summary>The port in a text of digits only. Anything else is not a port, such as a sign, a space or a decimal point.</summary>
    public static int? FromText(string? text) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? FromNumberBox(value)
            : null;
}
