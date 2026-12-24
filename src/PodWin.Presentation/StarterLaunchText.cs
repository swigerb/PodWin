using System.Globalization;

namespace PodWin.Presentation;

/// <summary>
/// The words that say which of the two steps of "Pull &amp; run" a dialog belongs to: step 1 pulls the image and step 2 runs it.
/// Every dialog of the flow carries its step in its title, so a person always knows where they are. The status of the pull on the
/// toolbar does not: it is the status of any pull, and it names no step.
/// </summary>
public static class StarterLaunchText
{
    /// <summary>The flow has two steps, and each one has its own confirmation.</summary>
    public const int StepCount = 2;

    /// <summary>"Step 1 of 2".</summary>
    public static string Step(IUiStrings strings, int step)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("StarterLaunchStep"), step, StepCount);
    }

    /// <summary>"Step 2 of 2: Run image".</summary>
    public static string WithStep(IUiStrings strings, int step, string title)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(title);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("StarterLaunchStepTitle"), step, StepCount, title);
    }
}
