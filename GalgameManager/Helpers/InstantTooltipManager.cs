using System.Runtime.CompilerServices;
using Windows.Foundation;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace GalgameManager.Helpers;

/// <summary>
/// 全局零延迟、跟随鼠标移动的 Tai 风格悬浮提示管理器。
/// 挂载到页面、弹窗或弹出层根元素后，既支持显式 <see cref="SetContent"/>/<see cref="SetText"/>，
/// 也会在首次悬停时自动接管并清除原生 <see cref="ToolTipService.ToolTip"/>（含 x:Uid 注入与数据绑定），
/// 避免原生 ToolTip 的延迟弹出与重复显示。
/// </summary>
public static class InstantTooltipManager
{
    private const double CursorOffsetX = 14;
    private const double CursorOffsetY = 18;
    private const double FlipGapX = 12;
    private const double FlipGapY = 12;
    private const double ViewportMargin = 8;
    private const double MaxTooltipWidth = 380;
    private const double MaxTooltipHeight = 420;

    public static DependencyProperty ContentProperty => Props.Content;

    private static readonly ConditionalWeakTable<XamlRoot, TooltipOverlay> Overlays = new();
    private static readonly ConditionalWeakTable<FrameworkElement, AttachedHost> AttachedHosts = new();

    private static class Props
    {
        public static readonly DependencyProperty Content = DependencyProperty.RegisterAttached(
            "Content",
            typeof(object),
            typeof(InstantTooltipManager),
            new PropertyMetadata(null));

        public static readonly DependencyProperty StolenContent = DependencyProperty.RegisterAttached(
            "StolenContent",
            typeof(object),
            typeof(InstantTooltipManager),
            new PropertyMetadata(null));
    }

    public static object? GetContent(DependencyObject element) => element.GetValue(Props.Content);

    public static void SetContent(DependencyObject element, object? value) => element.SetValue(Props.Content, value);

    public static void SetText(DependencyObject element, string? text) =>
        element.SetValue(Props.Content, string.IsNullOrWhiteSpace(text) ? null : text);

    public static void Attach(FrameworkElement root)
    {
        if (AttachedHosts.TryGetValue(root, out _)) return;
        AttachedHost host = new(root);
        AttachedHosts.Add(root, host);
    }

    public static void HideFor(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return;
        if (Overlays.TryGetValue(xamlRoot, out TooltipOverlay? overlay))
            overlay.Hide();
    }

    internal static Point ComputeTooltipPosition(Point pointer, Size tooltipSize, Size viewportSize)
    {
        double width = Math.Max(0, tooltipSize.Width);
        double height = Math.Max(0, tooltipSize.Height);
        double viewportWidth = Math.Max(0, viewportSize.Width);
        double viewportHeight = Math.Max(0, viewportSize.Height);

        double x = pointer.X + CursorOffsetX;
        if (viewportWidth > 0 && x + width > viewportWidth - ViewportMargin)
        {
            double flippedX = pointer.X - width - FlipGapX;
            x = flippedX >= ViewportMargin
                ? flippedX
                : Math.Max(ViewportMargin, viewportWidth - width - ViewportMargin);
        }
        else if (x < ViewportMargin)
        {
            x = ViewportMargin;
        }

        double y = pointer.Y + CursorOffsetY;
        if (viewportHeight > 0 && y + height > viewportHeight - ViewportMargin)
        {
            double flippedY = pointer.Y - height - FlipGapY;
            y = flippedY >= ViewportMargin
                ? flippedY
                : Math.Max(ViewportMargin, viewportHeight - height - ViewportMargin);
        }
        else if (y < ViewportMargin)
        {
            y = ViewportMargin;
        }

        return new Point(x, y);
    }

    internal static object? NormalizeTooltipContent(object? raw)
    {
        if (raw is null) return null;
        if (raw is string str)
            return string.IsNullOrWhiteSpace(str) ? null : str;
        if (raw is ToolTip nativeTip)
        {
            object? inner = nativeTip.Content;
            // 解除原生 ToolTip 对 UIElement 子内容的父级占有，避免移入自绘 Popup 时触发重复挂载异常
            if (inner is UIElement)
                nativeTip.Content = null;
            return NormalizeTooltipContent(inner);
        }
        return raw;
    }

    private static TooltipOverlay? GetOrCreateOverlay(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return null;
        if (Overlays.TryGetValue(xamlRoot, out TooltipOverlay? existing))
            return existing;

        TooltipOverlay created = new(xamlRoot);
        Overlays.Add(xamlRoot, created);
        return created;
    }

    private static (DependencyObject? Owner, object? Content) FindTooltipTarget(DependencyObject? source, DependencyObject stopAt)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            // 1. 优先读取原生 ToolTipService（含 x:Bind 刷新后的新值与 x:Uid 资源值），立即接管并清零原生值
            object? nativeRaw = ToolTipService.GetToolTip(current);
            if (nativeRaw is not null)
            {
                object? stored;
                object? resolved;
                if (nativeRaw is ToolTip nativeTip && nativeTip.Content is not UIElement)
                {
                    // 保留非 UIElement 的原生 ToolTip 引用，便于容器复用时持续读取绑定更新后的 Content
                    stored = nativeTip;
                    resolved = NormalizeTooltipContent(nativeTip.Content);
                }
                else
                {
                    resolved = NormalizeTooltipContent(nativeRaw);
                    stored = resolved;
                }

                current.SetValue(Props.StolenContent, stored);
                ToolTipService.SetToolTip(current, null);
                if (resolved is not null)
                    return (current, resolved);
            }

            // 2. 显式设置的 InstantTooltipManager.Content
            object? explicitContent = NormalizeTooltipContent(current.GetValue(Props.Content));
            if (explicitContent is not null)
                return (current, explicitContent);

            // 3. 此前已接管缓存的原生 ToolTip 内容
            object? stolenRaw = current.GetValue(Props.StolenContent);
            if (stolenRaw is not null)
            {
                object? resolved = stolenRaw is ToolTip cachedTip
                    ? NormalizeTooltipContent(cachedTip.Content)
                    : stolenRaw;
                if (resolved is not null)
                    return (current, resolved);
            }

            if (ReferenceEquals(current, stopAt))
                break;

            current = VisualTreeHelper.GetParent(current);
        }

        return (null, null);
    }

    private static void AttachOpenPopups(XamlRoot xamlRoot)
    {
        Overlays.TryGetValue(xamlRoot, out TooltipOverlay? overlay);
        IReadOnlyList<Popup> popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
        // WinRT 投影集合禁用 LINQ/foreach（portable trimming 会剥掉 IEnumerable），改用索引遍历
        for (int i = 0; i < popups.Count; i++)
        {
            Popup popup = popups[i];
            if (overlay is not null && overlay.OwnsPopup(popup))
                continue;
            if (popup.Child is FrameworkElement popupChild)
                Attach(popupChild);
        }
    }

    private sealed class AttachedHost
    {
        private readonly FrameworkElement _root;
        private readonly PointerEventHandler _pointerEnteredHandler;
        private readonly PointerEventHandler _pointerMovedHandler;
        private readonly PointerEventHandler _pointerExitedHandler;
        private readonly PointerEventHandler _pointerPressedHandler;
        private readonly PointerEventHandler _pointerWheelHandler;
        private XamlRoot? _lastXamlRoot;
        private bool _popupScanPending;

        public AttachedHost(FrameworkElement root)
        {
            _root = root;
            _pointerEnteredHandler = OnPointerActivity;
            _pointerMovedHandler = OnPointerActivity;
            _pointerExitedHandler = OnPointerExited;
            _pointerPressedHandler = OnPointerPressed;
            _pointerWheelHandler = OnPointerWheel;

            root.AddHandler(UIElement.PointerEnteredEvent, _pointerEnteredHandler, true);
            root.AddHandler(UIElement.PointerMovedEvent, _pointerMovedHandler, true);
            root.AddHandler(UIElement.PointerExitedEvent, _pointerExitedHandler, true);
            root.AddHandler(UIElement.PointerPressedEvent, _pointerPressedHandler, true);
            root.AddHandler(UIElement.PointerWheelChangedEvent, _pointerWheelHandler, true);
            root.Unloaded += OnUnloaded;
        }

        private void OnPointerActivity(object sender, PointerRoutedEventArgs e)
        {
            XamlRoot? xamlRoot = _root.XamlRoot;
            if (xamlRoot is null) return;
            _lastXamlRoot = xamlRoot;

            (DependencyObject? owner, object? content) = FindTooltipTarget(e.OriginalSource as DependencyObject, _root);
            TooltipOverlay? overlay = GetOrCreateOverlay(xamlRoot);
            if (overlay is null) return;

            if (owner is null || content is null)
            {
                overlay.Hide();
                return;
            }

            Point pointer = e.GetCurrentPoint(null).Position;
            overlay.ShowOrMove(this, owner, content, pointer, _root.ActualTheme);
        }

        private void OnPointerExited(object sender, PointerRoutedEventArgs e)
        {
            XamlRoot? xamlRoot = _root.XamlRoot ?? _lastXamlRoot;
            HideFor(xamlRoot);
            ScheduleAttachOpenPopups(xamlRoot);
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            XamlRoot? xamlRoot = _root.XamlRoot ?? _lastXamlRoot;
            HideFor(xamlRoot);
            ScheduleAttachOpenPopups(xamlRoot);
        }

        private void OnPointerWheel(object sender, PointerRoutedEventArgs e)
        {
            HideFor(_root.XamlRoot ?? _lastXamlRoot);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            HideFor(_root.XamlRoot ?? _lastXamlRoot);
        }

        private void ScheduleAttachOpenPopups(XamlRoot? xamlRoot)
        {
            if (xamlRoot is null || _popupScanPending || _root.DispatcherQueue is null) return;
            _popupScanPending = true;
            _root.DispatcherQueue.TryEnqueue(() =>
            {
                _popupScanPending = false;
                try
                {
                    AttachOpenPopups(xamlRoot);
                }
                catch
                {
                    // 弹出层扫描属最佳努力路径，窗口关闭或 XamlRoot 失效时静默忽略
                }
            });
        }
    }

    private sealed class TooltipOverlay
    {
        private static readonly SolidColorBrush LightFallbackCardBrush = new(Color.FromArgb(255, 255, 255, 255));
        private static readonly SolidColorBrush DarkFallbackCardBrush = new(Color.FromArgb(255, 19, 19, 22));
        private static readonly SolidColorBrush LightFallbackBorderBrush = new(Color.FromArgb(255, 230, 230, 233));
        private static readonly SolidColorBrush DarkFallbackBorderBrush = new(Color.FromArgb(255, 38, 38, 43));
        private static readonly SolidColorBrush LightFallbackTextBrush = new(Color.FromArgb(255, 24, 24, 27));
        private static readonly SolidColorBrush DarkFallbackTextBrush = new(Color.FromArgb(255, 244, 244, 245));

        private readonly XamlRoot _xamlRoot;
        private readonly Popup _popup;
        private readonly Grid _rootGrid;
        private readonly Border _cardBorder;
        private readonly TextBlock _textBlock;
        private readonly ContentPresenter _contentPresenter;
        private AttachedHost? _currentHost;
        private DependencyObject? _currentOwner;
        private object? _currentContent;
        private Size _measuredSize;

        public TooltipOverlay(XamlRoot xamlRoot)
        {
            _xamlRoot = xamlRoot;

            _textBlock = new TextBlock
            {
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = MaxTooltipWidth - 20,
            };

            _contentPresenter = new ContentPresenter
            {
                Visibility = Visibility.Collapsed,
                MaxWidth = MaxTooltipWidth - 20,
            };

            Grid contentHost = new();
            contentHost.Children.Add(_textBlock);
            contentHost.Children.Add(_contentPresenter);

            _cardBorder = new Border
            {
                Padding = new Thickness(10, 6, 10, 6),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                MaxWidth = MaxTooltipWidth,
                Child = contentHost,
            };

            // 轻量双层柔边投影，避免 WinUI ThemeShadow.Receivers 在 CsWinRT 下的崩溃风险
            Border outerShadow = new()
            {
                Margin = new Thickness(-2, 3, -2, -4),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0)),
                IsHitTestVisible = false,
            };
            Border innerShadow = new()
            {
                Margin = new Thickness(-1, 1, -1, -2),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)),
                IsHitTestVisible = false,
            };

            _rootGrid = new Grid { IsHitTestVisible = false };
            _rootGrid.Children.Add(outerShadow);
            _rootGrid.Children.Add(innerShadow);
            _rootGrid.Children.Add(_cardBorder);

            _popup = new Popup
            {
                XamlRoot = xamlRoot,
                IsLightDismissEnabled = false,
                ShouldConstrainToRootBounds = true,
                Child = _rootGrid,
            };
        }

        public bool OwnsPopup(Popup popup) => ReferenceEquals(_popup, popup);

        public void ShowOrMove(AttachedHost host, DependencyObject owner, object content, Point pointer, ElementTheme theme)
        {
            if (_rootGrid.RequestedTheme != theme)
            {
                _rootGrid.RequestedTheme = theme;
                ApplyThemeBrushes();
            }

            bool hostChanged = !ReferenceEquals(_currentHost, host);
            bool contentChanged = !ReferenceEquals(_currentOwner, owner) || !Equals(_currentContent, content);
            Size effectiveSize;

            if (contentChanged)
            {
                _currentOwner = owner;
                _currentContent = content;
                ApplyThemeBrushes();

                // 切换前先清空 ContentPresenter，避免同一个 UIElement 被重复挂载
                _contentPresenter.Content = null;

                if (content is string text)
                {
                    _textBlock.Text = text;
                    _textBlock.Visibility = Visibility.Visible;
                    _contentPresenter.Visibility = Visibility.Collapsed;
                }
                else
                {
                    _textBlock.Visibility = Visibility.Collapsed;
                    _contentPresenter.Content = content;
                    _contentPresenter.Visibility = Visibility.Visible;
                }

                _rootGrid.Measure(new Size(MaxTooltipWidth, MaxTooltipHeight));
                _measuredSize = _rootGrid.DesiredSize;
                effectiveSize = _measuredSize;
            }
            else
            {
                effectiveSize = _popup.IsOpen && _rootGrid.ActualWidth > 0 && _rootGrid.ActualHeight > 0
                    ? new Size(_rootGrid.ActualWidth, _rootGrid.ActualHeight)
                    : _measuredSize;
            }

            _currentHost = host;
            Point pos = ComputeTooltipPosition(pointer, effectiveSize, _xamlRoot.Size);
            _popup.HorizontalOffset = pos.X;
            _popup.VerticalOffset = pos.Y;

            // 跨宿主（如进入新打开的 ContentDialog/Flyout）时重开一次，保证置顶于 PopupRoot
            if (hostChanged && _popup.IsOpen)
                _popup.IsOpen = false;
            if (!_popup.IsOpen)
                _popup.IsOpen = true;
        }

        public void Hide()
        {
            if (_popup.IsOpen)
                _popup.IsOpen = false;
            _contentPresenter.Content = null;
            _currentHost = null;
            _currentOwner = null;
            _currentContent = null;
        }

        private void ApplyThemeBrushes()
        {
            bool isDark = _rootGrid.RequestedTheme == ElementTheme.Dark;
            string themeKey = isDark ? "Dark" : "Light";

            _cardBorder.Background = TryLookupBrush(themeKey, "TaiCardBrush", out Brush? cardBrush)
                ? cardBrush
                : isDark ? DarkFallbackCardBrush : LightFallbackCardBrush;

            _cardBorder.BorderBrush = TryLookupBrush(themeKey, "TaiCardBorderBrush", out Brush? borderBrush)
                ? borderBrush
                : isDark ? DarkFallbackBorderBrush : LightFallbackBorderBrush;

            _textBlock.Foreground = TryLookupBrush(themeKey, "TaiTextBrush", out Brush? textBrush)
                ? textBrush
                : isDark ? DarkFallbackTextBrush : LightFallbackTextBrush;
        }

        private static bool TryLookupBrush(string themeKey, string key, out Brush? brush)
        {
            brush = null;
            ResourceDictionary? root = Application.Current?.Resources;
            if (root is null) return false;
            return TryLookupBrushInDictionary(root, themeKey, key, out brush);
        }

        private static bool TryLookupBrushInDictionary(ResourceDictionary dict, string themeKey, string key, out Brush? brush)
        {
            if (dict.ThemeDictionaries.TryGetValue(themeKey, out object? dictObj) &&
                dictObj is ResourceDictionary themeDict &&
                themeDict.TryGetValue(key, out object? themedValue) &&
                themedValue is Brush themedBrush)
            {
                brush = themedBrush;
                return true;
            }

            // WinRT 投影集合禁用 LINQ/foreach，使用索引遍历递归查找 DesignTokens.xaml 等 MergedDictionaries
            for (int i = 0; i < dict.MergedDictionaries.Count; i++)
            {
                if (TryLookupBrushInDictionary(dict.MergedDictionaries[i], themeKey, key, out brush))
                    return true;
            }

            if (dict.TryGetValue(key, out object? fallbackValue) &&
                fallbackValue is Brush fallbackBrush)
            {
                brush = fallbackBrush;
                return true;
            }

            brush = null;
            return false;
        }
    }
}
