namespace PodWin.Presentation;

public enum SessionFlowPropertyReaction
{
    ApplySessionStatus,
    UpdateControls
}

public static class SessionFlyoutPresenterPolicy
{
    public static SessionFlowPropertyReaction ReactionFor(string? propertyName) =>
        propertyName == "IsAwaitingConsent"
            ? SessionFlowPropertyReaction.ApplySessionStatus
            : SessionFlowPropertyReaction.UpdateControls;
}
