using System.Globalization;
using System.Numerics;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.Views.Dialog;
using GalgameManager.WinApp.Base.Models.Msgs;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.VisualBasic;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.ViewManagement;

namespace GalgameManager.Views;

public sealed partial class ShellPage : Page
{
    public ShellViewModel ViewModel
    {
        get;
    }

    private readonly ILocalSettingsService _localSettingsService;
    private readonly ISidebarService _sidebarService;
    private readonly Dictionary<string, NavigationViewItem> _builtInNavItems = new();
    private readonly List<NavigationViewItem> _pluginMenuItems = []; //所有放在menu的插件按钮
    private readonly List<NavigationViewItem> _pluginFooterItems = []; //所有放在footer的插件按钮
    private readonly bool _isSegoeFluentIconsInstalled = Utils.IsFontInstalled("Segoe Fluent Icons");
    private const double SelectionIndicatorHeight = 16;
    private const double SelectionIndicatorLeftInset = 4;
    private const int SelectionIndicatorMaxLayoutSyncAttempts = 16;
    private const int MaxBackgroundDecodeWidth = 2560;
    private const int MaxBackgroundDecodeHeight = 1440;
    private static readonly TimeSpan SelectionIndicatorDuration = TimeSpan.FromMilliseconds(160);
    private readonly UISettings _uiSettings = new();
    private Visual? _indicatorVisual;
    private CubicBezierEasingFunction? _indicatorEasing;
    private NavigationViewItem? _indicatorTargetItem;
    private Vector3 _indicatorTargetTranslation;
    private bool _indicatorHasPositioned;
    private bool _indicatorLayoutSyncSubscribed;
    private int _indicatorLayoutSyncAttempts;

    public ShellPage(ShellViewModel viewModel, ILocalSettingsService localSettingsService, ISidebarService sidebarService)
    {
        ViewModel = viewModel;
        _localSettingsService = localSettingsService;
        _sidebarService = sidebarService;
        InitializeComponent();
        InitializeSelectionIndicator();
        RegisterPropertyChangedCallback(VisibilityProperty, OnVisibilityChangedForSelectionIndicator);
        AutomationProperties.SetAutomationId(NavigationViewControl, "AppNavigation");
        AutomationProperties.SetAutomationId(HomeNavItem, "HomeNavItem");
        AutomationProperties.SetAutomationId(LibraryNavItem, "LibraryNavItem");
        AutomationProperties.SetAutomationId(CategoryNavItem, "CategoryNavItem");
        AutomationProperties.SetAutomationId(CharactersNavItem, "CharactersNavItem");

        ViewModel.NavigationService.Frame = NavigationFrame;
        // 先于 NavigationViewService 订阅，确保在 Frame 导航与页面布局前启动指示条动画。
        NavigationViewControl.ItemInvoked += NavigationViewControl_OnItemInvokedBeforeNavigate;
        ViewModel.NavigationViewService.Initialize(NavigationViewControl);
        NavigationViewControl.ItemInvoked += NavigationViewControl_OnItemInvoked;
        InitializeSidebarButtonMap();
        _sidebarService.ButtonsChanged += RefreshSidebarButtons;
        _localSettingsService.OnSettingChanged += BackgroundSettingChangedHandle;
        ViewModel.NavigationService.Navigated += OnNavigated;
        RefreshSidebarButtons();

        // A custom title bar is required for full window theme and Mica support.
        // https://docs.microsoft.com/windows/apps/develop/title-bar?tabs=winui3#full-customization
        App.MainWindow!.ExtendsContentIntoTitleBar = true;
        App.MainWindow.SetTitleBar(AppTitleBar);
        App.MainWindow.Activated += MainWindow_Activated;
        App.MainWindow.AppWindow.Closing += MainWindowOnClosed;
        App.MainWindow.AppWindow.Changed += MainWindowOnChanged;
        AppTitleBarText.Text = "AppDisplayName".GetLocalized();
        return;

        void InitializeSidebarButtonMap()
        {
            _builtInNavItems[SidebarButtonIds.MultiStream] = MultiStreamNavItem;
            _builtInNavItems[SidebarButtonIds.Home] = HomeNavItem;
            _builtInNavItems[SidebarButtonIds.Library] = LibraryNavItem;
            _builtInNavItems[SidebarButtonIds.Category] = CategoryNavItem;
            _builtInNavItems[SidebarButtonIds.Characters] = CharactersNavItem;
            _builtInNavItems[SidebarButtonIds.AnnualReport] = AnnualReportNavItem;
            _builtInNavItems[SidebarButtonIds.Info] = InfoNavItem;
            _builtInNavItems[SidebarButtonIds.Account] = AccountNavItem;
            _builtInNavItems[SidebarButtonIds.Plugin] = PluginNavItem;
            _builtInNavItems[SidebarButtonIds.Console] = ConsoleNavItem;
            _builtInNavItems[SidebarButtonIds.Settings] = SettingsNavItem;
        }
    }

    private void MainWindowOnClosed(AppWindow appWindow, AppWindowClosingEventArgs appWindowClosingEventArgs)
    {
        if (App.Status == WindowMode.Close) return;
        if (AppStoragePaths.IsUpgradeUiTest)
        {
            App.SetWindowMode(WindowMode.Close);
            return;
        }
        WindowMode closeMode = _localSettingsService.ReadSettingAsync<WindowMode>(KeyValues.CloseMode).Result;
        // 必须在 SetWindowMode 之前写盘：WindowMode.Close 分支会触发 OnAppClosing
        // 释放设置数据库，之后再写就落不进盘了。
        _ = App.SaveWindowPlacementAsync();
        if (closeMode == WindowMode.Normal)
        {
            appWindowClosingEventArgs.Cancel = true;
            _ = CloseConfirm();
        }
        else
        {
            appWindowClosingEventArgs.Cancel = true;
            App.SetWindowMode(closeMode);
        }
    }

    /// <summary>
    /// 跟踪普通（非最大化）窗口矩形。<br/>
    /// 只在 Restored 状态下更新：最大化会把普通尺寸冲掉，导致取消最大化后
    /// 回不到原来的大小。这里只存内存，真正写盘由关闭/进托盘两条路径负责。
    /// </summary>
    private void MainWindowOnChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange && !args.DidSizeChange) return;
        if (sender.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
        WindowPlacementHelper.Track(new WindowPlacement(sender.Position.X, sender.Position.Y,
            sender.Size.Width, sender.Size.Height, false));
    }

    private async Task CloseConfirm()
    {
        CloseConfirmDialog dialog = new();
        await dialog.ShowAsync();
        if (dialog.RememberMe)
            await _localSettingsService.SaveSettingAsync(KeyValues.CloseMode, dialog.Result);
        // 同 MainWindowOnClosed：必须在 SetWindowMode 之前写盘
        await App.SaveWindowPlacementAsync();
        App.SetWindowMode(dialog.Result);
    }

    private async void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        TitleBarHelper.UpdateTitleBar(RequestedTheme);

        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu));
        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.GoBack));

        NavigationViewControl.AddHandler(PointerPressedEvent,
            new PointerEventHandler(NavigationViewControl_OnPointerPressed), false);

        RequestSelectionIndicatorSync();
        await RefreshBackgroundAsync();
        //横幅图真，刷新加载横幅图
        WeakReferenceMessenger.Default.Register<GalgamePlayedMessage>
            (
            this, async (sender, e) =>
            {
                var isCustom = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.CustomBackgroundEnabled);
                if (!isCustom) { await RefreshBackgroundAsync(); }
            }
            );
    }

    //图片模式选择
    public static void ApplyStretchMode(BackgroundStretchMode mode)
    {
        var shell = App.MainWindow?.Content as ShellPage;
        if (shell == null) return;

        var stretch = mode switch
        {
            BackgroundStretchMode.UniformToFill => Stretch.UniformToFill,
            BackgroundStretchMode.Fill => Stretch.Fill,
            BackgroundStretchMode.None => Stretch.None,
            _ => Stretch.Uniform,
        };

        shell.CustomBackgroundBrush.Stretch = stretch;
        shell.CustomBackgroundBrush.AlignmentX = mode == BackgroundStretchMode.None ? AlignmentX.Center : AlignmentX.Left;
        shell.CustomBackgroundBrush.AlignmentY = mode == BackgroundStretchMode.None ? AlignmentY.Center : AlignmentY.Top;
    }

    private bool _wasHomeDetailPage;

    private async void OnNavigated(object sender, NavigationEventArgs e)
    {
        NavigationViewItem? selectedItem = ViewModel.NavigationViewService.GetSelectedItem(e.SourcePageType);
        if (MoveSelectionIndicatorTo(selectedItem, animate: _indicatorHasPositioned) == IndicatorSyncResult.Retry)
            RequestSelectionIndicatorSync();
        else
            StopSelectionIndicatorLayoutSync();
        var isHome = ViewModel.NavigationService.Frame?.Content is HomeDetailPage;
        if (isHome == _wasHomeDetailPage) return;
        _wasHomeDetailPage = isHome;
        await RefreshBackgroundAsync();
    }

    private async void BackgroundSettingChangedHandle(string key, object? value)
    {
        switch (key)
        {
            case KeyValues.UseBannerAsBackground:
            case KeyValues.CustomBackgroundEnabled:
                await RefreshBackgroundAsync();
                break;
            case KeyValues.BackgroundStretchMode:
                if (value is BackgroundStretchMode mode)
                    ApplyStretchMode(mode);
                break;
        }
    }

    /// <summary>
    /// 刷新图像,优先级：自定义 > 横幅 > 无
    /// </summary>
    /// <returns></returns>
    public async Task RefreshBackgroundAsync()
    {
        if (ViewModel.NavigationService.Frame?.Content is HomeDetailPage)
        {
            CustomBackgroundBrush.ImageSource = null;
            return;
        }

        var _backgroundStretchMode = _localSettingsService.ReadSettingAsync<BackgroundStretchMode>(KeyValues.BackgroundStretchMode).Result;
        var useBanner = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.UseBannerAsBackground);
        var isCustom = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.CustomBackgroundEnabled);
        if (isCustom)
        {
            await LoadCustomImageAsync();
            ApplyStretchMode(_backgroundStretchMode);
            return;
        }

        if (useBanner)
        {
            var galgameservice = App.GetService<IGalgameCollectionService>();
            if (galgameservice.Galgames.Count == 0)
            {
                WaitForGamesLoadedForBackground(galgameservice);
                return;
            }
            UnsubscribeGamesLoadedForBackground();
            await LoadBannerAsync();
            ApplyStretchMode(_backgroundStretchMode);
        }
        else { CustomBackgroundBrush.ImageSource = null; }
    }

    private string? _lastBannerPath;
    private Microsoft.UI.Xaml.Media.Imaging.BitmapImage? _cachedBannerBitmap;
    private int _bannerLoadVersion;
    private GalgameCollectionService? _gamesLoadedSubscriptionTarget;

    private void WaitForGamesLoadedForBackground(IGalgameCollectionService service)
    {
        if (_gamesLoadedSubscriptionTarget is not null || service is not GalgameCollectionService concreteService)
            return;
        _gamesLoadedSubscriptionTarget = concreteService;
        concreteService.GalgameLoadedEvent += OnGalgameLoadedForBackground;
    }

    private void UnsubscribeGamesLoadedForBackground()
    {
        if (_gamesLoadedSubscriptionTarget is not { } target) return;
        target.GalgameLoadedEvent -= OnGalgameLoadedForBackground;
        _gamesLoadedSubscriptionTarget = null;
    }

    private void OnGalgameLoadedForBackground()
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            UnsubscribeGamesLoadedForBackground();
            var galgameservice = App.GetService<IGalgameCollectionService>();
            if (galgameservice.Galgames.Count > 0)
                await RefreshBackgroundAsync();
        });
    }

    // 加载最后启动游戏的横幅图（仅横幅，不用封面，封面其实也可以实现，但是太糊了，还是算了吧）
    private async Task LoadBannerAsync()
    {
        int version = ++_bannerLoadVersion;
        try
        {
            var galgameservice = App.GetService<IGalgameCollectionService>();
            var LastGame = galgameservice.Galgames.Where(g => g.LastPlayTime > DateTime.MinValue).MaxBy(g => g.LastPlayTime);
            var bannerPath = LastGame?.HeaderImagePath.Value;
            if (string.IsNullOrEmpty(bannerPath))
            {
                ClearBannerIfCurrent(version);
                return;
            }

            if (bannerPath == _lastBannerPath && _cachedBannerBitmap != null)
            {
                CustomBackgroundBrush.ImageSource = _cachedBannerBitmap;
                return;
            }

            FileStream? bannerStream = await Task.Run(() =>
            {
                try
                {
                    return File.Exists(bannerPath) ? File.OpenRead(bannerPath) : null;
                }
                catch (Exception)
                {
                    return null;
                }
            });
            if (version != _bannerLoadVersion)
            {
                bannerStream?.Dispose();
                return;
            }
            if (bannerStream is null)
            {
                ClearBannerIfCurrent(version);
                return;
            }

            using FileStream fs = bannerStream;
            using IRandomAccessStream stream = fs.AsRandomAccessStream();
            Microsoft.UI.Xaml.Media.Imaging.BitmapImage bitmap = await DecodeBackgroundBitmapAsync(stream);
            if (version != _bannerLoadVersion) return;
            _cachedBannerBitmap = bitmap;
            _lastBannerPath = bannerPath;
            CustomBackgroundBrush.ImageSource = bitmap;
        }
        catch
        {
            if (version == _bannerLoadVersion)
            {
                _lastBannerPath = null;
                CustomBackgroundBrush.ImageSource = null;
            }
        }
    }

    private static async Task<Microsoft.UI.Xaml.Media.Imaging.BitmapImage> DecodeBackgroundBitmapAsync(
        IRandomAccessStream stream)
    {
        int? decodeWidth = null;
        try
        {
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
            decodeWidth = ImageDecodeHelper.ComputeBoundedDecodeWidth(
                decoder.PixelWidth, decoder.PixelHeight, MaxBackgroundDecodeWidth, MaxBackgroundDecodeHeight);
        }
        catch
        {
            // 部分格式元数据读取失败时直接回退原尺寸解码。
        }

        stream.Seek(0);
        Microsoft.UI.Xaml.Media.Imaging.BitmapImage bitmap = new();
        if (decodeWidth is > 0)
        {
            bitmap.DecodePixelType = Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Physical;
            bitmap.DecodePixelWidth = decodeWidth.Value;
        }
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    private void ClearBannerIfCurrent(int version)
    {
        if (version != _bannerLoadVersion) return;
        _lastBannerPath = null;
        CustomBackgroundBrush.ImageSource = null;
    }

    //图片选择器
    public static async Task SetCustomBackgroundAsync(string imagePath)
    {
        var shell = App.MainWindow?.Content as ShellPage;
        if (shell == null) return;

        try
        {
            var folder = await FileHelper.GetFolderAsync(FileHelper.FolderType.Background);
            var destFile = await folder.CreateFileAsync(FileHelper.CustomBackgroundFileName, CreationCollisionOption.ReplaceExisting);
            var srcFile = await StorageFile.GetFileFromPathAsync(imagePath);
            await srcFile.CopyAndReplaceAsync(destFile);

            using var stream = await destFile.OpenReadAsync();
            var bitmap = await DecodeBackgroundBitmapAsync(stream);
            shell.CustomBackgroundBrush.ImageSource = bitmap;

            await shell._localSettingsService.SaveSettingAsync(KeyValues.CustomBackgroundEnabled, true);
        }
        catch { }
    }

    //加载图像
    private async Task LoadCustomImageAsync()
    {
        try
        {
            var folder = await FileHelper.GetFolderAsync(FileHelper.FolderType.Background);
            var file = await folder.GetFileAsync(FileHelper.CustomBackgroundFileName);
            if (file != null)
            {
                using var stream = await file.OpenReadAsync();
                var bitmap = await DecodeBackgroundBitmapAsync(stream);
                CustomBackgroundBrush.ImageSource = bitmap;
            }
        }
        catch { }
    }

    //清理图片
    public static async Task ClearCustomBackgroundAsync()
    {
        var shell = App.MainWindow?.Content as ShellPage;
        if (shell == null)
        {
            return;
        }
        try
        {
            var folder = await FileHelper.GetFolderAsync(FileHelper.FolderType.Background);
            var file = await folder.TryGetItemAsync(FileHelper.CustomBackgroundFileName);
            if (file != null)
            {
                await file.DeleteAsync();
            }
        }
        catch { }

        await shell._localSettingsService.SaveSettingAsync(KeyValues.CustomBackgroundEnabled, false);
        await shell.RefreshBackgroundAsync();

    }


    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        TitleBarHelper.UpdateTitleBar(RequestedTheme);
        string? paletteId = _localSettingsService.ReadSettingAsync<string>(KeyValues.ColorPalette).Result;
        ThemePaletteHelper.Apply(RequestedTheme, ThemePaletteCatalog.NormalizeId(paletteId));
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            AppTitleBarText.Opacity = 0.6;
            AppTitleBarIcon.Opacity = 0.6;
        }
        else
        {
            AppTitleBarText.Opacity = 1.0;
            AppTitleBarIcon.Opacity = 1.0;
        }
        App.OnMainWindowActivated(args.WindowActivationState != WindowActivationState.Deactivated);
    }

    private void NavigationViewControl_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        AppTitleBar.Margin = new Thickness()
        {
            Left = sender.CompactPaneLength * (sender.DisplayMode == NavigationViewDisplayMode.Minimal ? 2 : 1),
            Top = AppTitleBar.Margin.Top,
            Right = AppTitleBar.Margin.Right,
            Bottom = AppTitleBar.Margin.Bottom
        };
        RequestSelectionIndicatorSync();
    }

    private void NavigationViewControl_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RequestSelectionIndicatorSync();
    }

    private void NavigationViewControl_OnItemInvokedBeforeNavigate(NavigationView sender,
        NavigationViewItemInvokedEventArgs args)
    {
        NavigationViewItem? target = args.IsSettingsInvoked
            ? SettingsNavItem
            : args.InvokedItemContainer as NavigationViewItem;
        if (target is null) return;
        if (!args.IsSettingsInvoked && target.GetValue(NavigationHelper.NavigateToProperty) is not string) return;
        if (MoveSelectionIndicatorTo(target, animate: true) == IndicatorSyncResult.Retry)
            RequestSelectionIndicatorSync();
        else
            StopSelectionIndicatorLayoutSync();
    }

    private void InitializeSelectionIndicator()
    {
        // 使用 Composition Translation 而非 Visual.Offset，避免 XAML 布局阶段覆盖动画坐标。
        ElementCompositionPreview.SetIsTranslationEnabled(SelectionIndicatorOverlay, true);
        _indicatorVisual = ElementCompositionPreview.GetElementVisual(SelectionIndicatorOverlay);
        _indicatorEasing = _indicatorVisual.Compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1.0f));
    }

    private enum IndicatorSyncResult
    {
        Settled,
        Retry,
    }

    private void OnVisibilityChangedForSelectionIndicator(DependencyObject sender, DependencyProperty dp)
    {
        if (Visibility != Visibility.Visible)
        {
            StopSelectionIndicatorLayoutSync();
            HideSelectionIndicator();
            return;
        }
        RequestSelectionIndicatorSync();
    }

    /// <summary>
    /// 仅在需要校正时订阅 LayoutUpdated，布局稳定拿到结果后立即退订，避免常驻每帧空转。
    /// </summary>
    private void RequestSelectionIndicatorSync()
    {
        if (Visibility != Visibility.Visible)
        {
            StopSelectionIndicatorLayoutSync();
            HideSelectionIndicator();
            return;
        }

        if (_indicatorLayoutSyncSubscribed) return;
        _indicatorLayoutSyncSubscribed = true;
        _indicatorLayoutSyncAttempts = 0;
        LayoutUpdated += ShellPage_LayoutUpdated;
        // Loaded 时可能已经错过本轮布局，补一次排队校正；若 LayoutUpdated 先完成会自动跳过。
        DispatcherQueue.TryEnqueue(ConsumeSelectionIndicatorSyncAttempt);
    }

    private void StopSelectionIndicatorLayoutSync()
    {
        if (!_indicatorLayoutSyncSubscribed) return;
        _indicatorLayoutSyncSubscribed = false;
        _indicatorLayoutSyncAttempts = 0;
        LayoutUpdated -= ShellPage_LayoutUpdated;
    }

    private void ShellPage_LayoutUpdated(object? sender, object e)
    {
        ConsumeSelectionIndicatorSyncAttempt();
    }

    private void ConsumeSelectionIndicatorSyncAttempt()
    {
        if (!_indicatorLayoutSyncSubscribed) return;
        if (TrySyncSelectionIndicatorToCurrentSelection())
        {
            StopSelectionIndicatorLayoutSync();
            return;
        }
        if (++_indicatorLayoutSyncAttempts < SelectionIndicatorMaxLayoutSyncAttempts) return;
        HideSelectionIndicator();
        StopSelectionIndicatorLayoutSync();
    }

    private bool TrySyncSelectionIndicatorToCurrentSelection()
    {
        NavigationViewItem? target = NavigationViewControl.SelectedItem as NavigationViewItem;
        if (target is null && NavigationFrame.Content is { } content)
            target = ViewModel.NavigationViewService.GetSelectedItem(content.GetType());
        return MoveSelectionIndicatorTo(target, animate: false) == IndicatorSyncResult.Settled;
    }

    private IndicatorSyncResult MoveSelectionIndicatorTo(NavigationViewItem? target, bool animate)
    {
        if (_indicatorVisual is null || _indicatorEasing is null) return IndicatorSyncResult.Settled;
        if (Visibility != Visibility.Visible)
        {
            HideSelectionIndicator();
            return IndicatorSyncResult.Settled;
        }

        bool paneHidden = NavigationViewControl.DisplayMode == NavigationViewDisplayMode.Minimal &&
                          !NavigationViewControl.IsPaneOpen;
        if (paneHidden || target is null || target.Visibility != Visibility.Visible)
        {
            HideSelectionIndicator();
            return IndicatorSyncResult.Settled;
        }
        if (!target.IsLoaded || !RootGrid.IsLoaded || target.ActualWidth <= 0 || target.ActualHeight <= 0)
        {
            HideSelectionIndicator();
            return IndicatorSyncResult.Retry;
        }

        Rect bounds;
        try
        {
            bounds = target.TransformToVisual(RootGrid)
                .TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
        }
        catch (ArgumentException)
        {
            HideSelectionIndicator();
            return IndicatorSyncResult.Retry;
        }

        if (!IsSelectionIndicatorBoundsValid(bounds))
        {
            // 布局尚未稳定（如 SplitView 仍为默认 320 宽度），保持隐藏，等后续布局重试。
            HideSelectionIndicator();
            return IndicatorSyncResult.Retry;
        }

        Vector3 translation = new(
            (float)(bounds.X + SelectionIndicatorLeftInset),
            (float)(bounds.Y + (bounds.Height - SelectionIndicatorHeight) / 2.0),
            0f);

        if (_indicatorHasPositioned && ReferenceEquals(_indicatorTargetItem, target) &&
            Vector3.DistanceSquared(_indicatorTargetTranslation, translation) < 0.25f)
            return IndicatorSyncResult.Settled;

        SetIndicatorTargetItem(target);
        _indicatorTargetTranslation = translation;

        if (!_indicatorHasPositioned || !animate || !_uiSettings.AnimationsEnabled)
        {
            _indicatorVisual.StopAnimation("Translation");
            _indicatorVisual.Properties.InsertVector3("Translation", translation);
            SelectionIndicatorOverlay.Opacity = 1;
            _indicatorHasPositioned = true;
            return IndicatorSyncResult.Settled;
        }

        // 仅设置终点关键帧，Composition 会自动从当前在途值接续，连点不会跳回或瞬切。
        Vector3KeyFrameAnimation animation = _indicatorVisual.Compositor.CreateVector3KeyFrameAnimation();
        animation.Duration = SelectionIndicatorDuration;
        animation.InsertKeyFrame(1.0f, translation, _indicatorEasing);
        _indicatorVisual.StartAnimation("Translation", animation);
        SelectionIndicatorOverlay.Opacity = 1;
        return IndicatorSyncResult.Settled;
    }

    private bool IsSelectionIndicatorBoundsValid(Rect bounds)
    {
        if (NavigationViewControl.PaneDisplayMode != NavigationViewPaneDisplayMode.Left) return true;
        double paneWidth = NavigationViewControl.DisplayMode == NavigationViewDisplayMode.Compact
            ? NavigationViewControl.CompactPaneLength
            : NavigationViewControl.OpenPaneLength;
        return SelectionIndicatorLayoutHelper.IsBoundsWithinPane(bounds.X, bounds.Right, paneWidth, bounds.Width);
    }

    private void SetIndicatorTargetItem(NavigationViewItem? target)
    {
        if (ReferenceEquals(_indicatorTargetItem, target)) return;
        if (_indicatorTargetItem is not null)
            _indicatorTargetItem.EffectiveViewportChanged -= IndicatorTargetItem_EffectiveViewportChanged;
        _indicatorTargetItem = target;
        if (_indicatorTargetItem is not null)
            _indicatorTargetItem.EffectiveViewportChanged += IndicatorTargetItem_EffectiveViewportChanged;
    }

    private void IndicatorTargetItem_EffectiveViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _indicatorTargetItem) || _indicatorTargetItem is null) return;
        if (MoveSelectionIndicatorTo(_indicatorTargetItem, animate: false) == IndicatorSyncResult.Retry)
            RequestSelectionIndicatorSync();
    }

    private void HideSelectionIndicator()
    {
        if (_indicatorVisual is not null)
            _indicatorVisual.StopAnimation("Translation");
        SetIndicatorTargetItem(null);
        _indicatorHasPositioned = false;
        SelectionIndicatorOverlay.Opacity = 0;
    }

    private KeyboardAccelerator BuildKeyboardAccelerator(VirtualKey key, VirtualKeyModifiers? modifiers = null)
    {
        var keyboardAccelerator = new KeyboardAccelerator() { Key = key };

        if (modifiers.HasValue)
        {
            keyboardAccelerator.Modifiers = modifiers.Value;
        }

        keyboardAccelerator.Invoked += OnKeyboardAcceleratorInvoked;

        return keyboardAccelerator;
    }

    private void OnKeyboardAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = ViewModel.GoBack();
    }

    private void NavigationViewControl_OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPointProperties? properties = e.GetCurrentPoint(sender as UIElement).Properties;
        if (properties.IsXButton1Pressed && ViewModel.GoBack())
            e.Handled = true;
    }

    private async void NavigationViewControl_OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is not string uniqueId) return; //对于内置按钮没有设置tag，这个tag是插件按钮用的
        if (_sidebarService.IsPluginButton(uniqueId) == false) return;
        await _sidebarService.InvokeButtonAsync(uniqueId);
    }

    private void RefreshSidebarButtons()
    {
        Dictionary<string, SidebarButton> buttonMap =
            _sidebarService.GetButtons().ToDictionary(button => button.UniqueId);

        // 先把「即将被隐藏的内置项」收集出来：若当前选中项就在其中（例如停在插件页卸载了
        // 最后一个插件），必须先真正跳回主页再置 Collapsed。
        // 只改 NavigationViewControl.SelectedItem 是不够的——它只影响导航视图的选中态，
        // 不会导航 Frame，结果是左侧高亮在主页、右侧内容还留在插件页的撕裂状态。
        List<NavigationViewItem> collapsing = [];
        foreach ((var uniqueId, NavigationViewItem navItem) in _builtInNavItems)
        {
            var visible = buttonMap.GetValueOrDefault(uniqueId)?.IsVisible ?? true;
            if (!visible) collapsing.Add(navItem);
        }
        if (collapsing.Count > 0 && NavigationViewControl.SelectedItem is NavigationViewItem selected &&
            collapsing.Contains(selected))
        {
            ViewModel.NavigationService.NavigateTo(typeof(HomeViewModel).FullName!);
        }

        foreach ((var uniqueId, NavigationViewItem navItem) in _builtInNavItems)
        {
            var visible = buttonMap.GetValueOrDefault(uniqueId)?.IsVisible ?? true;
            navItem.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        ClearPluginItems();
        foreach (SidebarButton button in _sidebarService.GetButtons()
                     .Where(button => button is { IsPlugin: true, IsVisible: true, Placement: WinApp.Base.Models.Plugin.SidebarButtonPlacement.Menu })
                     .OrderBy(button => button.Order))
            AddPluginButton(button, NavigationViewControl.MenuItems, 5 + _pluginMenuItems.Count, _pluginMenuItems);

        foreach (SidebarButton button in _sidebarService.GetButtons()
                     .Where(button => button is { IsPlugin: true, IsVisible: true, Placement: WinApp.Base.Models.Plugin.SidebarButtonPlacement.Footer })
                     .OrderBy(button => button.Order))
            AddPluginButton(button, NavigationViewControl.FooterMenuItems,
                NavigationViewControl.FooterMenuItems.IndexOf(SettingsNavItem), _pluginFooterItems);

        RequestSelectionIndicatorSync();
    }

    private void ClearPluginItems()
    {
        foreach (NavigationViewItem item in _pluginMenuItems)
            NavigationViewControl.MenuItems.Remove(item);
        foreach (NavigationViewItem item in _pluginFooterItems)
            NavigationViewControl.FooterMenuItems.Remove(item);
        _pluginMenuItems.Clear();
        _pluginFooterItems.Clear();
    }

    private void AddPluginButton(SidebarButton button, IList<object> collection, int index,
        ICollection<NavigationViewItem> trackingCollection)
    {
        NavigationViewItem item = new()
        {
            Width = 70,
            Tag = button.UniqueId,
            Content = BuildSidebarButtonContent(),
        };
        collection.Insert(index, item);
        trackingCollection.Add(item);
        return;

        Grid BuildSidebarButtonContent()
        {
            Grid grid = new()
            {
                Width = 60,
                Height = 65,
                Margin = new Thickness(-12, 0, -20, 0),
            };

            grid.Children.Add(new FontIcon
            {
                FontFamily = new FontFamily(_isSegoeFluentIconsInstalled && string.IsNullOrWhiteSpace(button.FluentGlyph) == false
                    ? "Segoe Fluent Icons"
                    : "Segoe MDL2 Assets"),
                Glyph = NormalizeGlyph(_isSegoeFluentIconsInstalled && string.IsNullOrWhiteSpace(button.FluentGlyph) == false
                    ? button.FluentGlyph
                    : button.FallbackGlyph),
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 18, 0, 0),
            });

            grid.Children.Add(new TextBlock
            {
                Text = button.Title,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0, 0, 0, 16),
            });

            return grid;
        }

        static string NormalizeGlyph(string? glyph)
        {
            if (string.IsNullOrWhiteSpace(glyph))
                return "\uE10F";
            if (glyph.StartsWith("&#x", StringComparison.OrdinalIgnoreCase) && glyph.EndsWith(';'))
            {
                var hex = glyph[3..^1];
                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codePoint))
                    return char.ConvertFromUtf32(codePoint);
            }
            return glyph;
        }
    }
}
