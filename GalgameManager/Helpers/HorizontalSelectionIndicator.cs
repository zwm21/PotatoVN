using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace GalgameManager.Helpers;

/// <summary>
/// 横向二级菜单（SelectorBar / 顶部 NavigationView）的全宽细条 Composition 指示条。<br/>
/// 用 ShapeVisual + RoundedRectangleGeometry 同时动画 Offset/Size，快速连点时从当前在途值接续，
/// 圆角不变形；布局稳定性护栏与主侧栏一致（LayoutUpdated 有限重试、EffectiveViewportChanged、
/// 宿主可见性恢复、越界坐标拒绝）。
/// </summary>
internal sealed class HorizontalSelectionIndicator
{
    private const double PositionTolerance = 0.5;
    private const int MaxLayoutSyncAttempts = 16;
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(160);

    private readonly FrameworkElement _host;
    private readonly Func<FrameworkElement?> _targetResolver;
    private readonly Func<Brush?> _brushProvider;
    private readonly double _horizontalInset;
    private readonly double _bottomInset;
    private readonly float _pillHeight;
    private readonly UISettings _uiSettings = new();
    private ShapeVisual? _shapeVisual;
    private CompositionRoundedRectangleGeometry? _geometry;
    private CompositionColorBrush? _brush;
    private CubicBezierEasingFunction? _easing;
    private FrameworkElement? _target;
    private bool _hasPositioned;
    private double _currentX;
    private double _currentY;
    private double _currentWidth;
    private bool _layoutSyncSubscribed;
    private int _layoutSyncAttempts;

    public HorizontalSelectionIndicator(
        FrameworkElement host,
        Func<FrameworkElement?> targetResolver,
        Func<Brush?> brushProvider,
        double horizontalInset,
        double bottomInset,
        double pillHeight)
    {
        _host = host;
        _targetResolver = targetResolver;
        _brushProvider = brushProvider;
        _horizontalInset = horizontalInset;
        _bottomInset = bottomInset;
        _pillHeight = (float)pillHeight;

        _host.Loaded += OnHostLoaded;
        _host.SizeChanged += OnHostSizeChanged;
        _host.ActualThemeChanged += OnHostActualThemeChanged;
        _host.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, OnHostVisibilityChanged);
        if (_host.IsLoaded)
        {
            EnsureInitialized();
            Sync(animate: false);
        }
    }

    /// <summary>立即同步到目标解析器给出的项；失败时转交 <see cref="RequestSync"/> 等待布局落定。</summary>
    public void Sync(bool animate) => SyncCore(null, useExplicitTarget: false, animate);

    /// <summary>立即同步到指定项（用于 ItemInvoked 首帧起动）；失败时转交布局重试。</summary>
    public void SyncTo(FrameworkElement? target, bool animate) => SyncCore(target, useExplicitTarget: true, animate);

    /// <summary>在布局稳定后重新同步；仅在需要校正时订阅 LayoutUpdated，拿到结果后立即退订。</summary>
    public void RequestSync()
    {
        if (_host.Visibility != Visibility.Visible || !_host.IsLoaded)
        {
            StopLayoutSync();
            Hide();
            return;
        }

        if (_layoutSyncSubscribed) return;
        _layoutSyncSubscribed = true;
        _layoutSyncAttempts = 0;
        _host.LayoutUpdated += OnHostLayoutUpdated;
        // Loaded 时可能已经错过本轮布局，补一次排队校正；若 LayoutUpdated 先完成会自动跳过。
        _host.DispatcherQueue.TryEnqueue(ConsumeLayoutSyncAttempt);
    }

    public void RefreshTheme()
    {
        if (_brush is null) return;
        _brush.Color = GetThemeColor();
    }

    private void SyncCore(FrameworkElement? explicitTarget, bool useExplicitTarget, bool animate)
    {
        if (MoveToTarget(explicitTarget, useExplicitTarget, animate) == IndicatorSyncResult.Retry)
            RequestSync();
        else
            StopLayoutSync();
    }

    private void OnHostLoaded(object sender, RoutedEventArgs e)
    {
        EnsureInitialized();
        Sync(animate: false);
    }

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateShapeVisualSize();
        RequestSync();
    }

    private void OnHostActualThemeChanged(FrameworkElement sender, object args)
    {
        RefreshTheme();
        // ThemeResource 画刷可能在 ActualThemeChanged 之后才完成替换，补一次排队读取。
        _host.DispatcherQueue.TryEnqueue(RefreshTheme);
    }

    private void OnHostVisibilityChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (_host.Visibility != Visibility.Visible)
        {
            StopLayoutSync();
            Hide();
            return;
        }
        RequestSync();
    }

    private void OnHostLayoutUpdated(object? sender, object e) => ConsumeLayoutSyncAttempt();

    private void ConsumeLayoutSyncAttempt()
    {
        if (!_layoutSyncSubscribed) return;
        if (MoveToTarget(null, useExplicitTarget: false, animate: false) == IndicatorSyncResult.Settled)
        {
            StopLayoutSync();
            return;
        }
        if (++_layoutSyncAttempts < MaxLayoutSyncAttempts) return;
        Hide();
        StopLayoutSync();
    }

    private void StopLayoutSync()
    {
        if (!_layoutSyncSubscribed) return;
        _layoutSyncSubscribed = false;
        _layoutSyncAttempts = 0;
        _host.LayoutUpdated -= OnHostLayoutUpdated;
    }

    private IndicatorSyncResult MoveToTarget(FrameworkElement? explicitTarget, bool useExplicitTarget, bool animate)
    {
        if (_host.Visibility != Visibility.Visible)
        {
            Hide();
            return IndicatorSyncResult.Settled;
        }
        if (!_host.IsLoaded)
        {
            Hide();
            return IndicatorSyncResult.Retry;
        }
        EnsureInitialized();
        if (_shapeVisual is null || _geometry is null || _easing is null)
        {
            Hide();
            return IndicatorSyncResult.Retry;
        }

        FrameworkElement? target = useExplicitTarget ? explicitTarget : _targetResolver();
        if (target is null || target.Visibility != Visibility.Visible)
        {
            Hide();
            return IndicatorSyncResult.Settled;
        }
        if (!target.IsLoaded || target.ActualWidth <= 0 || target.ActualHeight <= 0)
        {
            Hide();
            return IndicatorSyncResult.Retry;
        }

        double hostWidth = _host.ActualWidth;
        double hostHeight = _host.ActualHeight;
        if (hostWidth <= 0 || hostHeight <= 0)
        {
            Hide();
            return IndicatorSyncResult.Retry;
        }

        Rect bounds;
        try
        {
            bounds = target.TransformToVisual(_host)
                .TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
        }
        catch (ArgumentException)
        {
            Hide();
            return IndicatorSyncResult.Retry;
        }

        if (!SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                bounds.Left, bounds.Right, bounds.Bottom,
                hostWidth, hostHeight,
                _horizontalInset, _bottomInset, _pillHeight,
                out double pillX, out double pillY, out double pillWidth))
        {
            Hide();
            return IndicatorSyncResult.Retry;
        }

        UpdateShapeVisualSize();

        if (_hasPositioned && ReferenceEquals(_target, target) &&
            Math.Abs(_currentX - pillX) < PositionTolerance &&
            Math.Abs(_currentY - pillY) < PositionTolerance &&
            Math.Abs(_currentWidth - pillWidth) < PositionTolerance)
            return IndicatorSyncResult.Settled;

        SetTarget(target);
        _currentX = pillX;
        _currentY = pillY;
        _currentWidth = pillWidth;

        Vector2 offset = new((float)pillX, (float)pillY);
        Vector2 size = new((float)pillWidth, _pillHeight);

        if (!_hasPositioned || !animate || !_uiSettings.AnimationsEnabled)
        {
            _geometry.StopAnimation("Offset");
            _geometry.StopAnimation("Size");
            _geometry.Offset = offset;
            _geometry.Size = size;
            _shapeVisual.Opacity = 1f;
            _hasPositioned = true;
            return IndicatorSyncResult.Settled;
        }

        // 仅设置终点关键帧：Composition 会从当前在途位置/宽度接续，连点不跳回且圆角不拉伸。
        Compositor compositor = _shapeVisual.Compositor;
        Vector2KeyFrameAnimation offsetAnimation = compositor.CreateVector2KeyFrameAnimation();
        offsetAnimation.Duration = Duration;
        offsetAnimation.InsertKeyFrame(1f, offset, _easing);
        _geometry.StartAnimation("Offset", offsetAnimation);

        Vector2KeyFrameAnimation sizeAnimation = compositor.CreateVector2KeyFrameAnimation();
        sizeAnimation.Duration = Duration;
        sizeAnimation.InsertKeyFrame(1f, size, _easing);
        _geometry.StartAnimation("Size", sizeAnimation);

        _shapeVisual.Opacity = 1f;
        return IndicatorSyncResult.Settled;
    }

    private void EnsureInitialized()
    {
        if (_shapeVisual is not null) return;
        Compositor compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
        ShapeVisual shapeVisual = compositor.CreateShapeVisual();
        shapeVisual.Opacity = 0f;

        CompositionRoundedRectangleGeometry geometry = compositor.CreateRoundedRectangleGeometry();
        float radius = _pillHeight / 2f;
        geometry.CornerRadius = new Vector2(radius, radius);
        geometry.Offset = Vector2.Zero;
        geometry.Size = new Vector2(0f, _pillHeight);

        CompositionColorBrush brush = compositor.CreateColorBrush(GetThemeColor());
        CompositionSpriteShape spriteShape = compositor.CreateSpriteShape(geometry);
        spriteShape.FillBrush = brush;
        shapeVisual.Shapes.Add(spriteShape);

        ElementCompositionPreview.SetElementChildVisual(_host, shapeVisual);
        _shapeVisual = shapeVisual;
        _geometry = geometry;
        _brush = brush;
        _easing = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
        UpdateShapeVisualSize();
    }

    private void UpdateShapeVisualSize()
    {
        if (_shapeVisual is null) return;
        double width = _host.ActualWidth;
        double height = _host.ActualHeight;
        if (width <= 0 || height <= 0) return;
        _shapeVisual.Size = new Vector2((float)width, (float)height);
    }

    private void SetTarget(FrameworkElement? target)
    {
        if (ReferenceEquals(_target, target)) return;
        if (_target is not null)
            _target.EffectiveViewportChanged -= OnTargetEffectiveViewportChanged;
        _target = target;
        if (_target is not null)
            _target.EffectiveViewportChanged += OnTargetEffectiveViewportChanged;
    }

    private void OnTargetEffectiveViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _target) || _target is null) return;
        if (MoveToTarget(null, useExplicitTarget: false, animate: false) == IndicatorSyncResult.Retry)
            RequestSync();
    }

    private void Hide()
    {
        if (_geometry is not null)
        {
            _geometry.StopAnimation("Offset");
            _geometry.StopAnimation("Size");
        }
        SetTarget(null);
        _hasPositioned = false;
        if (_shapeVisual is not null)
            _shapeVisual.Opacity = 0f;
    }

    private Color GetThemeColor()
    {
        return _brushProvider() is SolidColorBrush brush ? brush.Color : Colors.Transparent;
    }

    private enum IndicatorSyncResult
    {
        Settled,
        Retry,
    }
}
