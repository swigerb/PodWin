namespace PodWin.Presentation;

public sealed record ImageMutationPrompt(ConsentContent Content, bool ShowForce);

public sealed record ImageMutationConsent(bool Confirmed, bool Force = false);
