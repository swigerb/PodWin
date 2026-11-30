using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace PodWin.App.Controls;

public sealed partial class EmptyStateView : UserControl
{
    public static readonly DependencyProperty GlyphProperty = Register<string>(nameof(Glyph), "",
        static (view, value) => view.EmptyStateIcon.Glyph = value);
    public static readonly DependencyProperty TitleProperty = Register<string>(nameof(Title), "",
        static (view, value) => view.EmptyStateTitle.Text = value);
    public static readonly DependencyProperty SubtitleProperty = Register<string>(nameof(Subtitle), "",
        static (view, value) =>
        {
            view.EmptyStateSubtitle.Text = value;
            view.EmptyStateSubtitle.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        });
    public static readonly DependencyProperty ActionTextProperty = Register<string>(nameof(ActionText), "",
        static (view, value) =>
        {
            view.EmptyStateAction.Content = value;
            AutomationProperties.SetName(view.EmptyStateAction, value);
            ToolTipService.SetToolTip(view.EmptyStateAction, value);
        });
    public static readonly DependencyProperty ActionAutomationIdProperty = Register<string>(nameof(ActionAutomationId), "",
        static (view, value) => AutomationProperties.SetAutomationId(view.EmptyStateAction, value));
    public static readonly DependencyProperty TitleAutomationIdProperty = Register<string>(nameof(TitleAutomationId), "",
        static (view, value) => AutomationProperties.SetAutomationId(view.EmptyStateTitle, value));
    public static readonly DependencyProperty IsActionVisibleProperty = Register<bool>(nameof(IsActionVisible), false,
        static (view, value) => view.EmptyStateAction.Visibility = value ? Visibility.Visible : Visibility.Collapsed);
    public static readonly DependencyProperty ActionCommandProperty = Register<ICommand?>(nameof(ActionCommand), null,
        static (view, value) => view.EmptyStateAction.Command = value);
    public static readonly DependencyProperty LinkTextProperty = Register<string>(nameof(LinkText), "",
        static (view, value) =>
        {
            view.EmptyStateLink.Content = value;
            view.EmptyStateLink.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(view.EmptyStateLink, value);
        });
    public static readonly DependencyProperty LinkAutomationIdProperty = Register<string>(nameof(LinkAutomationId), "",
        static (view, value) => AutomationProperties.SetAutomationId(view.EmptyStateLink, value));

    public EmptyStateView()
    {
        InitializeComponent();
        EmptyStateSubtitle.Visibility = Visibility.Collapsed;
    }

    public event RoutedEventHandler? ActionClick;
    public event RoutedEventHandler? LinkClick;

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public string ActionText { get => (string)GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public string ActionAutomationId
    {
        get => (string)GetValue(ActionAutomationIdProperty);
        set => SetValue(ActionAutomationIdProperty, value);
    }
    public string TitleAutomationId
    {
        get => (string)GetValue(TitleAutomationIdProperty);
        set => SetValue(TitleAutomationIdProperty, value);
    }
    public bool IsActionVisible { get => (bool)GetValue(IsActionVisibleProperty); set => SetValue(IsActionVisibleProperty, value); }
    public ICommand? ActionCommand { get => (ICommand?)GetValue(ActionCommandProperty); set => SetValue(ActionCommandProperty, value); }
    public string LinkText { get => (string)GetValue(LinkTextProperty); set => SetValue(LinkTextProperty, value); }
    public string LinkAutomationId
    {
        get => (string)GetValue(LinkAutomationIdProperty);
        set => SetValue(LinkAutomationIdProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Parent is not (Grid or Page) || double.IsPositiveInfinity(availableSize.Height))
            EmptyStateCanvas.ClearValue(FrameworkElement.MinHeightProperty);
        else
            EmptyStateCanvas.MinHeight = availableSize.Height;
        return base.MeasureOverride(availableSize);
    }

    private void Action_Click(object sender, RoutedEventArgs e) => ActionClick?.Invoke(this, e);
    private void Link_Click(object sender, RoutedEventArgs e) => LinkClick?.Invoke(sender, e);

    private static DependencyProperty Register<T>(string name, T? defaultValue, Action<EmptyStateView, T> apply) =>
        DependencyProperty.Register(name, typeof(T), typeof(EmptyStateView),
            new PropertyMetadata(defaultValue, (d, args) => apply((EmptyStateView)d, (T)args.NewValue)));
}
