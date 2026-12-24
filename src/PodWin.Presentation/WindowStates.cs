namespace PodWin.Presentation;

/// <summary>What the shell asks about the state of its window, without the types of the window system.</summary>
public static class WindowStates
{
    /// <summary>
    /// Whether the window system says that the window is minimized. Only a minimized window ends a live run: a maximized
    /// one still shows its dialog. The state is read by its name, so this assembly needs no reference to WinUI, whose
    /// presenter states are Restored, Minimized and Maximized.
    /// </summary>
    public static bool IsMinimized<TState>(TState state) where TState : struct, Enum =>
        string.Equals(state.ToString(), "Minimized", StringComparison.Ordinal);
}
