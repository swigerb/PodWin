namespace PodWin.Presentation;

public sealed record ImageMutationPrompt(ConsentContent Content, bool ShowForce);

public sealed record ImageMutationConsent(bool Confirmed, bool Force = false);

public static class ImageMutationResultMapping
{
    public static bool ForceSelected(bool? isChecked) => isChecked == true;
}
