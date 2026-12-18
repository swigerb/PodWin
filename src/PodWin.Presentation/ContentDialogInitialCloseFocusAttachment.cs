namespace PodWin.Presentation;

public enum ContentDialogPresentationKind
{
    Standard,
    Consent,
    ContainerMutation,
    ImageMutation,
    SessionSetup
}

public static class ContentDialogInitialCloseFocusAttachment
{
    public static bool ShouldAttach(
        ContentDialogPresentationKind kind, bool closeIsDefault) =>
        closeIsDefault &&
        kind is ContentDialogPresentationKind.Consent or
        ContentDialogPresentationKind.ContainerMutation or
        ContentDialogPresentationKind.ImageMutation;

    public static IDisposable? Attach(
        ContentDialogPresentationKind kind, bool closeIsDefault, Func<IDisposable> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return ShouldAttach(kind, closeIsDefault) ? factory() : null;
    }
}
