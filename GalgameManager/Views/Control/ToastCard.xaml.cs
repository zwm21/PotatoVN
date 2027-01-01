using System.Numerics;
using System.Windows.Input;
using DependencyPropertyGenerator;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace GalgameManager.Views.Control;

[DependencyProperty<string>("Title")]
[DependencyProperty<string>("Message")]
[DependencyProperty<InfoBarSeverity>("Severity", DefaultValue = InfoBarSeverity.Informational)]
[DependencyProperty<string>("ActionText")]
[DependencyProperty<ICommand>("ActionCommand")]
[DependencyProperty<ICommand>("CloseCommand")]
[DependencyProperty<bool>("IsClosable", DefaultValue = true)]
[DependencyProperty<Shadow>("CardShadow")]
public sealed partial class ToastCard : UserControl
{
    public ToastCard()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateSeverityVisualState();
        UpdateTextVisibility();
        UpdateButtonsVisibility();
        UpdateShadow();
        PlayEntranceAnimation();
    }

    partial void OnTitleChanged() => UpdateTextVisibility();
    partial void OnMessageChanged() => UpdateTextVisibility();
    partial void OnSeverityChanged() => UpdateSeverityVisualState();
    partial void OnActionTextChanged() => UpdateButtonsVisibility();
    partial void OnIsClosableChanged() => UpdateButtonsVisibility();
    partial void OnCardShadowChanged() => UpdateShadow();

    private void UpdateSeverityVisualState()
    {
        if (InfoBadge is null || SuccessBadge is null || WarningBadge is null || ErrorBadge is null) return;
        InfoBadge.Visibility = Severity == InfoBarSeverity.Informational ? Visibility.Visible : Visibility.Collapsed;
        SuccessBadge.Visibility = Severity == InfoBarSeverity.Success ? Visibility.Visible : Visibility.Collapsed;
        WarningBadge.Visibility = Severity == InfoBarSeverity.Warning ? Visibility.Visible : Visibility.Collapsed;
        ErrorBadge.Visibility = Severity == InfoBarSeverity.Error ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTextVisibility()
    {
        if (TitleTextBlock is not null)
            TitleTextBlock.Visibility = string.IsNullOrWhiteSpace(Title) ? Visibility.Collapsed : Visibility.Visible;
        if (MessageTextBlock is not null)
            MessageTextBlock.Visibility = string.IsNullOrWhiteSpace(Message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateButtonsVisibility()
    {
        if (ActionButton is not null)
            ActionButton.Visibility = string.IsNullOrWhiteSpace(ActionText) ? Visibility.Collapsed : Visibility.Visible;
        if (CloseButton is not null)
            CloseButton.Visibility = IsClosable ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateShadow()
    {
        if (CardRoot is not null)
            CardRoot.Shadow = CardShadow;
    }

    private void PlayEntranceAnimation()
    {
        if (CardRoot is null) return;
        try
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(CardRoot);
            ElementCompositionPreview.SetIsTranslationEnabled(CardRoot, true);
            Compositor compositor = visual.Compositor;

            CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.16f, 1.0f), new Vector2(0.3f, 1.0f));

            ScalarKeyFrameAnimation opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(0f, 0f);
            opacityAnim.InsertKeyFrame(1f, 1f, easeOut);
            opacityAnim.Duration = TimeSpan.FromMilliseconds(180);

            Vector3KeyFrameAnimation slideAnim = compositor.CreateVector3KeyFrameAnimation();
            slideAnim.InsertKeyFrame(0f, new Vector3(0f, -8f, 24f));
            slideAnim.InsertKeyFrame(1f, new Vector3(0f, 0f, 24f), easeOut);
            slideAnim.Duration = TimeSpan.FromMilliseconds(180);

            visual.StartAnimation("Opacity", opacityAnim);
            visual.StartAnimation("Translation", slideAnim);
        }
        catch
        {
            // 动画失败时保持静态可见，不影响通知展示。
        }
    }
}
