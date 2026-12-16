namespace PodWin.Presentation;

// A port is a whole number in 1..65535; anything else is invalid input, never silently truncated.
public static class RunPortInput
{
    public static int? FromNumberBox(double value) =>
        double.IsFinite(value) && value == Math.Floor(value) && value is >= 1 and <= 65535
            ? (int)value
            : null;
}
