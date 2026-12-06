namespace PodWin.Presentation;

internal sealed class EnvironmentContentHeightGuard
{
    private bool hasConnectedHeight;
    private double connectedHeight;
    private double? width;

    public bool TryGetReservedMinHeight(
        double currentWidth, double currentHeight, bool connected, out double minHeight)
    {
        var widthChanged = width is { } previousWidth &&
            Math.Abs(previousWidth - currentWidth) > 0.1;
        width = currentWidth;
        if (widthChanged)
            ResetReservation();

        if (connected)
        {
            connectedHeight = currentHeight;
            hasConnectedHeight = true;
            minHeight = 0;
            return false;
        }

        minHeight = connectedHeight;
        return hasConnectedHeight;
    }

    public void OnSessionStateMeasured()
    {
        // Keep the last connected height armed for the next disconnect.
        if (!hasConnectedHeight)
            connectedHeight = 0;
    }

    public void Reset()
    {
        width = null;
        ResetReservation();
    }

    private void ResetReservation()
    {
        hasConnectedHeight = false;
        connectedHeight = 0;
    }
}
