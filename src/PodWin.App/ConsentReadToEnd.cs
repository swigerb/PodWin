using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App;

/// <summary>
/// Keeps the primary button of a consent dialog off until the person has seen the end of its text, or until the text fits
/// without scrolling. Cancel is never touched and keeps its default focus: this code moves no focus, sets no timer and
/// never closes the dialog. It reads where the last element of the text is inside every scroll viewer around it, so it
/// follows a wheel, the keyboard, touch, UI Automation and a focus change alike, and it does not depend on which of the
/// viewers (the consent view's own or the dialog's) is the one that scrolls. ConsentReadGate decides; this class only
/// measures and shows the result.
/// </summary>
internal sealed class ConsentReadToEnd : IDisposable
{
    private readonly ContentDialog dialog;
    private readonly ConsentLayoutView view;
    private readonly ConsentContent content;
    private readonly ConsentReadGate gate = new();
    private readonly List<ScrollViewer> viewers = [];
    private readonly List<Action> detach = [];
    private bool hinted;
    private bool opened;
    private bool disposed;
    private string? helpTextBeforeHint;
#if PODWIN_UI_SMOKE
    private string recorded = "";
#endif

    private ConsentReadToEnd(ContentDialog dialog, ConsentLayoutView view, ConsentContent content)
    {
        this.dialog = dialog;
        this.view = view;
        this.content = content;
        dialog.IsPrimaryButtonEnabled = false;
        dialog.Opened += Dialog_Opened;
        dialog.LayoutUpdated += Dialog_LayoutUpdated;
        dialog.Closing += Dialog_Closing;
        dialog.Closed += Dialog_Closed;
    }

    /// <summary>
    /// Gates the dialog when its content asks for it. Dispose the result when the dialog has closed. A content that asks to be
    /// read but whose end cannot be measured (it is not the consent view) keeps its primary button off and has nothing to
    /// dispose: the gate fails closed.
    /// </summary>
    public static ConsentReadToEnd? AttachIfRequired(ContentDialog dialog, ConsentContent content)
    {
        var view = dialog.Content as ConsentLayoutView;
        switch (ConsentReadGating.Decide(content, view is not null))
        {
            case ConsentReadGateMode.Measured:
                return new ConsentReadToEnd(dialog, view!, content);
            case ConsentReadGateMode.Closed:
                dialog.IsPrimaryButtonEnabled = false;
                return null;
            default:
                return null;
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        dialog.Opened -= Dialog_Opened;
        dialog.LayoutUpdated -= Dialog_LayoutUpdated;
        dialog.Closing -= Dialog_Closing;
        dialog.Closed -= Dialog_Closed;
        foreach (var undo in detach)
            undo();
        detach.Clear();
        viewers.Clear();
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        opened = true;
        Evaluate();
    }

    private void Dialog_LayoutUpdated(object? sender, object args) => Evaluate();

    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args) => Dispose();

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

    private void Evaluate()
    {
        // Nothing is measured before the dialog is shown, because its template and its viewers are not there yet.
        if (disposed || !opened)
            return;
        CollectViewers();

        // The viewer that hides the most decides, because the person must see the end in all of them. A text that has not
        // been laid out yet is never the end.
        double viewport = 0, extent = 0;
        var laidOut = viewers.Count > 0;
        if (laidOut)
        {
            viewport = extent = 1;
            foreach (var viewer in viewers)
            {
                var bottom = EndBottomIn(viewer);
                if (bottom is not { } end || !(viewer.ViewportHeight > 0))
                {
                    laidOut = false;
                    viewport = extent = 0;
                    break;
                }
                if (end - viewer.ViewportHeight > extent - viewport)
                {
                    viewport = viewer.ViewportHeight;
                    extent = end;
                }
            }
        }

        if (gate.Update(0, viewport, extent))
        {
            Open();
            return;
        }
        if (laidOut && !hinted)
            ShowHint();
#if PODWIN_UI_SMOKE
        Record();
#endif
    }

    // The viewers are the consent view's own and every one that the dialog puts around it.
    private void CollectViewers()
    {
        for (DependencyObject? parent = view.EndOfText; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer viewer || viewers.Contains(viewer))
                continue;
            viewers.Add(viewer);
            viewer.ViewChanged += Viewer_ViewChanged;
            viewer.SizeChanged += Viewer_SizeChanged;
            detach.Add(() =>
            {
                viewer.ViewChanged -= Viewer_ViewChanged;
                viewer.SizeChanged -= Viewer_SizeChanged;
            });
        }
    }

    private void Viewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs args) => Evaluate();

    private void Viewer_SizeChanged(object sender, SizeChangedEventArgs args) => Evaluate();

    // Where the bottom of the text is, in the coordinates of the viewer, which includes how far the viewer is scrolled.
    private double? EndBottomIn(ScrollViewer viewer)
    {
        var end = view.EndOfText;
        if (!(end.ActualHeight > 0) || !(end.ActualWidth > 0))
            return null;
        try
        {
            return end.TransformToVisual(viewer)
                .TransformBounds(new Rect(0, 0, end.ActualWidth, end.ActualHeight)).Bottom;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
            System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // The hint says why the primary button is off. It is shown only when the text turned out to need scrolling, and it is
    // also the description of the button, which a screen reader reads with the button's name.
    private void ShowHint()
    {
        hinted = true;
        view.ShowReadToEnd(content.ReadToEndHint);
        if (FindPrimaryButton() is { } primary)
        {
            helpTextBeforeHint = AutomationProperties.GetHelpText(primary);
            AutomationProperties.SetHelpText(primary, content.ReadToEndHint);
        }
    }

    private void Open()
    {
        dialog.IsPrimaryButtonEnabled = true;
        if (hinted)
        {
            if (FindPrimaryButton() is { } primary)
                AutomationProperties.SetHelpText(primary, helpTextBeforeHint ?? "");
            if (content.ReadToEndDone.Length > 0)
                view.ShowReadToEnd(content.ReadToEndDone, announce: true);
        }
#if PODWIN_UI_SMOKE
        Record();
#endif
        Dispose();
    }

#if PODWIN_UI_SMOKE
    // What the gate saw, all of it in one layout pass: the scenarios print it, because UI Automation reads each of these at a
    // different moment. It holds numbers and states only. The consent view's own viewer, the first one, carries it.
    private void Record()
    {
        if (viewers.Count == 0)
            return;
        var facts = FormattableString.Invariant(
            $"ConsentRead;Primary={dialog.IsPrimaryButtonEnabled};Hinted={hinted};Open={gate.IsOpen}");
        foreach (var viewer in viewers)
            facts += FormattableString.Invariant(
                $";{viewer.Name}:Viewport={viewer.ViewportHeight},Extent={viewer.ExtentHeight},Scrollable={viewer.ScrollableHeight},Offset={viewer.VerticalOffset},End={EndBottomIn(viewer)}");
        if (facts == recorded)
            return;
        recorded = facts;
        AutomationProperties.SetItemStatus(viewers[0], facts);
    }
#endif

    private Button? FindPrimaryButton()
    {
        foreach (var button in Buttons(dialog))
            if (button.Name == ConsentConsequence.PrimaryButton)
                return button;
        return null;
    }

    private static IEnumerable<Button> Buttons(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button)
                yield return button;
            foreach (var descendant in Buttons(child))
                yield return descendant;
        }
    }
}
