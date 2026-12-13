using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Control;

public sealed partial class AnnualReportStatePanel : UserControl
{
    public AnnualReportStatePanel()
    {
        InitializeComponent();
    }

    public static readonly new DependencyProperty ContentProperty = DependencyProperty.Register(
        nameof(Content),
        typeof(UIElement),
        typeof(AnnualReportStatePanel),
        new PropertyMetadata(null));

    public new UIElement? Content
    {
        get => (UIElement?)GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading),
        typeof(bool),
        typeof(AnnualReportStatePanel),
        new PropertyMetadata(false, OnStateChanged));

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.Register(
        nameof(IsEmpty),
        typeof(bool),
        typeof(AnnualReportStatePanel),
        new PropertyMetadata(false, OnStateChanged));

    public bool IsEmpty
    {
        get => (bool)GetValue(IsEmptyProperty);
        set => SetValue(IsEmptyProperty, value);
    }

    private static void OnStateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((AnnualReportStatePanel)sender).UpdateState();
    }

    private void UpdateState()
    {
        if (ContentArea is not null)
            ContentArea.Visibility = IsReady ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool IsReady => !IsLoading && !IsEmpty;
}
