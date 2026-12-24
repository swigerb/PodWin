namespace PodWin.Core.Tests;

// The hosted journey of the image picker is what proves, on a real window, the link under a starter. This pin keeps the phase that
// does it from being shortened without a test noticing: the link under the one starter whose image is on this PC and under no other,
// the click that closes the dialog, the review of the trial that is declined, and calls that grew by reads only.
public sealed class ImagePickerHarnessPinTests
{
    [Fact]
    public void TheImagePickerJourneyClicksTheLinkUnderTheOneStarterWhoseImageIsHereAndRequiresReadsOnly()
    {
        var script = HarnessSource.StripComments(HarnessSource.ReadSource());
        var start = script.IndexOf("$script:phase = 'the trial of a starter whose image is on this PC'", StringComparison.Ordinal);
        var end = script.IndexOf("$pullTrace = \"$liveTrace,owned:image-pull\"", StringComparison.Ordinal);
        Assert.InRange(start, 1, end - 1);
        var phase = script[start..end];

        string[] inOrder =
        [
            "Open-ImagePickerDialog",
            "ImagePickerTrial_$($alpine.id)",
            "$candidate.Current.Name -ceq $trialName",
            "ImagePickerTrial_$($_.id)",
            "$link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()",
            "Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation'",
            "Invoke-Button 'CloseButton'",
            "'^(,(gate:Inspect|info|owned:image-inspect))+$'",
            "$liveTrace = $afterTrial"
        ];
        var position = 0;
        foreach (var expected in inOrder)
        {
            var found = phase.IndexOf(expected, position, StringComparison.Ordinal);
            Assert.True(found >= 0, $"The phase no longer has '{expected}' after the step before it.");
            position = found + expected.Length;
        }
        Assert.DoesNotContain("owned:image-pull", phase, StringComparison.Ordinal);
    }
}
