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
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.VisualBasic;
using Windows.Foundation;
using Windows.Graphics;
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
    private readonly Dictionary<string, Button> _builtInNavButtons = new();
    private readonly bool _isSegoeFluentIconsInstalled = Utils.IsFontInstalled("Segoe Fluent Icons");
    private const int MaxBackgroundDecodeWidth = 2560;
    private const int MaxBackgroundDecodeHeight = 1440;
    private static readonly TimeSpan CapsuleIndicatorDuration = TimeSpan.FromMilliseconds(110);
    private readonly UISettings _uiSettings = new();
    private Visual? _capsuleIndicatorVisual;
    private CubicBezierEasingFunction? _capsuleEasing;
    private Button? _capsuleTargetButton;
    private Vector3 _capsuleTranslation;
    private double _capsuleWidth;
    private double _capsuleHeight;
    private bool _capsuleHasPositioned;
    private bool _oneTimeLoadedInitialized;
    private bool _rootGridPointerHandlerAttached;
    private PointerEventHandler? _rootGridPointerPressedHandler;
    private bool _xamlRootChangedSubscribed;
    private XamlRoot? _subscribedXamlRoot;
    private bool _topBarDensityCompact;
    private bool _capsuleSyncPending;
    private bool _pendingCapsuleAnimate;

    public ShellPage(ShellViewModel viewModel, ILocalSettingsService localSettingsService, ISidebarService sidebarService)
    {
        ViewModel = viewModel;
        _localSettingsService = localSettingsService;
        _sidebarService = sidebarService;
        InitializeComponent();
        InitializeCapsuleIndicator();
        AutomationProperties.SetAutomationId(this, "AppNavigation");

        ViewModel.NavigationService.Frame = NavigationFrame;
        ViewModel.NavigationViewService.Initialize(NavigationViewControl);
        ViewModel.PropertyChanged += ViewModel_OnPropertyChanged;
        InitializeSidebarButtonMap();
        _sidebarService.ButtonsChanged += RefreshSidebarButtons;
        _localSettingsService.OnSettingChanged += BackgroundSettingChangedHandle;
        ViewModel.NavigationService.Navigated += OnNavigated;
        RefreshSidebarButtons();

        // SetTitleBar 仍指向背景拖放层；交互控件通过 InputNonClientPointerSource 的
        // Passthrough 区域显式放行点击，否则非客户区命中测试仍会把点击当成拖窗口。
        App.MainWindow!.ExtendsContentIntoTitleBar = true;
        try
        {
            // Tall 标题栏高 48px，与 TopBar 行高一致，系统控制钮垂直居中。
            App.MainWindow.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        }
        catch
        {
            // 旧系统或标题栏尚未就绪时保持默认高度。
        }
        App.MainWindow.SetTitleBar(TitleBarDragRegion);
        App.MainWindow.Activated += MainWindow_Activated;
        App.MainWindow.AppWindow.Closing += MainWindowOnClosed;
        App.MainWindow.AppWindow.Changed += MainWindowOnChanged;
        AppTitleBarText.Text = "AppDisplayName".GetLocalized();
        ToolTipService.SetToolTip(BackButton, "Back/Label".GetLocalized());
        ToolTipService.SetToolTip(ThemeToggleButton, "Shell_ThemeToggle_ToolTip".GetLocalized());
        ToolTipService.SetToolTip(PluginOverflowButton, "Shell_More_ToolTip".GetLocalized());
        ToolTipService.SetToolTip(PlayingStatusButton, "Shell_PlayingStatus_ToolTip".GetLocalized());
        UpdateThemeToggleGlyph();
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

            _builtInNavButtons[SidebarButtonIds.MultiStream] = MultiStreamNavButton;
            _builtInNavButtons[SidebarButtonIds.Home] = HomeNavButton;
            _builtInNavButtons[SidebarButtonIds.Library] = LibraryNavButton;
            _builtInNavButtons[SidebarButtonIds.Category] = CategoryNavButton;
            _builtInNavButtons[SidebarButtonIds.Characters] = CharactersNavButton;
            _builtInNavButtons[SidebarButtonIds.AnnualReport] = AnnualReportNavButton;
            _builtInNavButtons[SidebarButtonIds.Info] = InfoNavButton;
            _builtInNavButtons[SidebarButtonIds.Account] = AccountNavButton;
            _builtInNavButtons[SidebarButtonIds.Plugin] = PluginNavButton;
            _builtInNavButtons[SidebarButtonIds.Console] = ConsoleNavButton;
            _builtInNavButtons[SidebarButtonIds.Settings] = SettingsNavButton;

            AutomationProperties.SetAutomationId(MultiStreamNavButton, "MultiStreamNavItem");
            AutomationProperties.SetAutomationId(HomeNavButton, "HomeNavItem");
            AutomationProperties.SetAutomationId(LibraryNavButton, "LibraryNavItem");
            AutomationProperties.SetAutomationId(CategoryNavButton, "CategoryNavItem");
            AutomationProperties.SetAutomationId(CharactersNavButton, "CharactersNavItem");
            AutomationProperties.SetAutomationId(AnnualReportNavButton, "AnnualReportNavItem");
            AutomationProperties.SetAutomationId(InfoNavButton, "InfoNavItem");
            AutomationProperties.SetAutomationId(AccountNavButton, "AccountNavItem");
            AutomationProperties.SetAutomationId(PluginNavButton, "PluginNavItem");
            AutomationProperties.SetAutomationId(ConsoleNavButton, "ConsoleNavItem");
            AutomationProperties.SetAutomationId(SettingsNavButton, "SettingsNavItem");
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

        if (!_oneTimeLoadedInitialized)
        {
            _oneTimeLoadedInitialized = true;
            KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu));
            KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.GoBack));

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

        if (!_rootGridPointerHandlerAttached)
        {
            _rootGridPointerPressedHandler ??= new PointerEventHandler(RootGrid_OnPointerPressed);
            RootGrid.AddHandler(PointerPressedEvent, _rootGridPointerPressedHandler, true);
            _rootGridPointerHandlerAttached = true;
        }

        if (!_xamlRootChangedSubscribed && XamlRoot is not null)
        {
            _subscribedXamlRoot = XamlRoot;
            _subscribedXamlRoot.Changed += XamlRoot_OnChanged;
            _xamlRootChangedSubscribed = true;
        }

        UpdateThemeToggleGlyph();
        if (Resources["ToastShadow"] is ThemeShadow toastShadow &&
            toastShadow.Receivers.Count == 0 &&
            ContentHostGrid is not null)
        {
            toastShadow.Receivers.Add(ContentHostGrid);
        }
        ViewModel.StartPlayingStatusTimer();
        RequestCapsuleIndicatorSync(animate: false);
        RequestTopBarLayoutUpdate();
        await RefreshBackgroundAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.StopPlayingStatusTimer();
        if (_rootGridPointerHandlerAttached && _rootGridPointerPressedHandler is not null)
        {
            RootGrid.RemoveHandler(PointerPressedEvent, _rootGridPointerPressedHandler);
            _rootGridPointerHandlerAttached = false;
        }
        if (_xamlRootChangedSubscribed && _subscribedXamlRoot is not null)
        {
            _subscribedXamlRoot.Changed -= XamlRoot_OnChanged;
            _subscribedXamlRoot = null;
            _xamlRootChangedSubscribed = false;
        }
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
        RequestCapsuleIndicatorSync(animate: true);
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
    private bool _backgroundReleasedForTray;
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

    internal void PauseForTray()
    {
        ViewModel.StopPlayingStatusTimer();
    }

    internal void ResumeFromTray()
    {
        ViewModel.StartPlayingStatusTimer();
        RestoreBackgroundAfterTrayIfNeeded();
    }

    internal void ReleaseCachedBackgroundForTray()
    {
        if (CustomBackgroundBrush.ImageSource is null && _cachedBannerBitmap is null) return;
        _bannerLoadVersion++;
        _cachedBannerBitmap = null;
        _lastBannerPath = null;
        CustomBackgroundBrush.ImageSource = null;
        _backgroundReleasedForTray = true;
    }

    internal void RestoreBackgroundAfterTrayIfNeeded()
    {
        if (!_backgroundReleasedForTray) return;
        _backgroundReleasedForTray = false;
        _ = RefreshBackgroundAsync();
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
        UpdateThemeToggleGlyph();
        RequestCapsuleIndicatorSync(animate: false);
        if (ThemeSelectorService.IsApplyingRequestedTheme) return;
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

    private void InitializeCapsuleIndicator()
    {
        // 使用 Composition Translation 而非 Visual.Offset，避免 XAML 布局阶段覆盖动画坐标。
        ElementCompositionPreview.SetIsTranslationEnabled(PrimaryCapsuleIndicator, true);
        _capsuleIndicatorVisual = ElementCompositionPreview.GetElementVisual(PrimaryCapsuleIndicator);
        _capsuleEasing = _capsuleIndicatorVisual.Compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1.0f));
    }

    private void ViewModel_OnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.Selected))
            RequestCapsuleIndicatorSync(animate: true);
        if (e.PropertyName == nameof(ShellViewModel.PlayingStatusVisibility))
            RequestTopBarLayoutUpdate();
    }

    private void RequestCapsuleIndicatorSync(bool animate)
    {
        UpdateNavSelectionVisuals(animate);
        _pendingCapsuleAnimate |= animate;
        if (_capsuleSyncPending) return;
        _capsuleSyncPending = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _capsuleSyncPending = false;
            bool pendingAnimate = _pendingCapsuleAnimate;
            _pendingCapsuleAnimate = false;
            UpdateNavSelectionVisuals(pendingAnimate);
        });
    }

    private void CapsuleContentHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateNavSelectionVisuals(animate: false);
        RequestTopBarLayoutUpdate();
    }

    private void TopBar_OnSizeChanged(object sender, SizeChangedEventArgs e) => RequestTopBarLayoutUpdate();

    private void PlayingStatusButton_OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        RequestTopBarLayoutUpdate();

    private void XamlRoot_OnChanged(XamlRoot sender, XamlRootChangedEventArgs args) => RequestTopBarLayoutUpdate();

    private void RequestTopBarLayoutUpdate()
    {
        UpdateTopBarCompactLayout();
        UpdateTitleBarPassthroughRegions();
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateTopBarCompactLayout();
            UpdateTitleBarPassthroughRegions();
        });
    }

    /// <summary>
    /// 窄屏（960 / 1149px）或游玩态胶囊出现时收起主胶囊文字，只保留图标与 ToolTip，
    /// 同时随宽度收敛游玩状态标题宽度，避免胶囊被左右区域裁切。
    /// </summary>
    private void UpdateTopBarCompactLayout()
    {
        double width = TopBar.ActualWidth;
        if (width <= 0) return;

        bool playingVisible = PlayingStatusButton.Visibility == Visibility.Visible;
        bool compact = width < 1040 || (playingVisible && width < 1200);
        Visibility textVisibility = compact ? Visibility.Collapsed : Visibility.Visible;
        TextBlock[] texts =
        [
            MultiStreamNavText, HomeNavText, LibraryNavText, CategoryNavText, CharactersNavText,
        ];
        var changed = false;
        foreach (TextBlock text in texts)
        {
            if (text.Visibility == textVisibility) continue;
            text.Visibility = textVisibility;
            changed = true;
        }

        double maxTextWidth = width < 1200 ? 96 : 140;
        if (Math.Abs(PlayingStatusTextBlock.MaxWidth - maxTextWidth) > 0.5)
            PlayingStatusTextBlock.MaxWidth = maxTextWidth;

        if (changed) RequestCapsuleIndicatorSync(animate: false);
    }

    /// <summary>
    /// 非客户区点击穿透：把顶栏所有可见交互区域按物理像素写进
    /// <see cref="NonClientRegionKind.Passthrough"/>，同时按系统标题栏 RightInset 更新右侧留白。
    /// </summary>
    private void UpdateTitleBarPassthroughRegions()
    {
        if (App.MainWindow?.AppWindow is not { } appWindow) return;
        double scale = XamlRoot?.RasterizationScale ?? 1.0;
        if (scale <= 0) scale = 1.0;

        try
        {
            double titleBarHeight = appWindow.TitleBar.Height;
            if (titleBarHeight > 0 && scale > 0)
            {
                double captionHeightDip = Math.Clamp(titleBarHeight / scale, 32, 64);
                bool rowChanged = false;
                if (TopBarRow is not null && Math.Abs(TopBarRow.Height.Value - captionHeightDip) > 0.5)
                {
                    TopBarRow.Height = new GridLength(captionHeightDip);
                    rowChanged = true;
                }
                bool densityChanged = ApplyTopBarDensity(captionHeightDip);
                if (rowChanged || densityChanged)
                {
                    RequestCapsuleIndicatorSync(animate: false);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        RequestCapsuleIndicatorSync(animate: false);
                        UpdateTopBarCompactLayout();
                        UpdateTitleBarPassthroughRegions();
                    });
                    return;
                }
            }
        }
        catch
        {
            // 标题栏高度尚未就绪时保持默认 48px 顶栏。
        }

        try
        {
            double rightInset = appWindow.TitleBar.RightInset;
            double rightMargin = rightInset > 0 && scale > 0
                ? Math.Ceiling(rightInset / scale)
                : 138;
            Thickness target = new(0, 0, rightMargin, 0);
            if (RightContentPanel.Margin != target)
                RightContentPanel.Margin = target;
        }
        catch
        {
            // 标题栏按钮尚未就绪时保持默认右侧留白。
        }

        try
        {
            InputNonClientPointerSource source = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
            List<RectInt32> rects = [];
            FrameworkElement[] elements =
            [
                BackButton, PrimaryCapsuleTrack, PlayingStatusButton, ThemeToggleButton, SettingsNavButton,
            ];
            foreach (FrameworkElement element in elements)
            {
                if (element.Visibility != Visibility.Visible || !element.IsLoaded) continue;
                if (element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;

                Rect bounds;
                try
                {
                    bounds = element.TransformToVisual(null)
                        .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                }
                catch (ArgumentException)
                {
                    continue;
                }
                if (double.IsNaN(bounds.X) || double.IsNaN(bounds.Y) ||
                    bounds.Width <= 0 || bounds.Height <= 0)
                    continue;

                int left = (int)Math.Floor(bounds.X * scale) - 1;
                int top = (int)Math.Floor(bounds.Y * scale) - 1;
                int right = (int)Math.Ceiling((bounds.X + bounds.Width) * scale) + 1;
                int bottom = (int)Math.Ceiling((bounds.Y + bounds.Height) * scale) + 1;
                if (right <= left || bottom <= top) continue;
                rects.Add(new RectInt32(left, top, right - left, bottom - top));
            }
            source.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch
        {
            // 窗口关闭或非客户区源不可用时忽略，避免影响壳层生命周期。
        }
    }

    /// <summary>
    /// 高 DPI 下系统标题栏实际高度可能低于 42 DIP，同步收紧顶栏胶囊尺寸避免裁切，
    /// 同时保持轨道 16 - 边框 1 - 内边距 2 = 按钮圆角 13 的严格同心关系。
    /// </summary>
    private bool ApplyTopBarDensity(double captionHeightDip)
    {
        bool compact = captionHeightDip < 42;
        if (_topBarDensityCompact == compact) return false;
        _topBarDensityCompact = compact;

        PrimaryCapsuleTrack.Height = compact ? 32 : 34;
        PrimaryCapsuleTrack.CornerRadius = new CornerRadius(compact ? 16 : 17);
        PrimaryCapsuleIndicator.CornerRadius = new CornerRadius(compact ? 13 : 14);

        Button[] capsuleButtons =
        [
            MultiStreamNavButton, HomeNavButton, LibraryNavButton, CategoryNavButton, CharactersNavButton,
        ];
        foreach (Button button in capsuleButtons)
        {
            button.Height = compact ? 26 : 28;
            button.CornerRadius = new CornerRadius(compact ? 13 : 14);
        }

        Button[] compactNavButtons =
        [
            AnnualReportNavButton, InfoNavButton, AccountNavButton, PluginNavButton, ConsoleNavButton,
            PluginOverflowButton,
        ];
        foreach (Button button in compactNavButtons)
        {
            button.Width = compact ? 26 : 28;
            button.Height = compact ? 26 : 28;
            button.CornerRadius = new CornerRadius(compact ? 13 : 14);
        }
        return true;
    }

    private void UpdateNavSelectionVisuals(bool animate) =>
        UpdateNavSelectionVisualsForButton(GetSelectedNavButton(), animate);

    private void UpdateNavSelectionVisualsForButton(Button? selectedButton, bool animate)
    {
        bool settingsSelected = ReferenceEquals(selectedButton, SettingsNavButton);
        SettingsSelectedBackdrop.Visibility = settingsSelected ? Visibility.Visible : Visibility.Collapsed;

        foreach ((string _, Button button) in _builtInNavButtons)
            button.Opacity = ReferenceEquals(button, selectedButton) ? 1.0 : 0.68;

        MoveCapsuleIndicator(settingsSelected ? null : selectedButton, animate);
    }

    private Button? GetSelectedNavButton()
    {
        if (ViewModel.Selected is not NavigationViewItem selected) return null;
        foreach ((string uniqueId, NavigationViewItem navItem) in _builtInNavItems)
        {
            if (ReferenceEquals(navItem, selected))
                return _builtInNavButtons.GetValueOrDefault(uniqueId);
        }
        return null;
    }

    private void MoveCapsuleIndicator(Button? target, bool animate)
    {
        if (_capsuleIndicatorVisual is null || _capsuleEasing is null)
            return;
        if (target is null || target.Visibility != Visibility.Visible || !target.IsLoaded ||
            target.ActualWidth <= 0 || target.ActualHeight <= 0)
        {
            HideCapsuleIndicator();
            return;
        }

        Rect bounds;
        try
        {
            bounds = target.TransformToVisual(CapsuleContentHost)
                .TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
        }
        catch (ArgumentException)
        {
            HideCapsuleIndicator();
            return;
        }
        if (double.IsNaN(bounds.X) || double.IsNaN(bounds.Y) || bounds.Width <= 0 || bounds.Height <= 0)
        {
            HideCapsuleIndicator();
            return;
        }

        Vector3 translation = new((float)bounds.X, (float)bounds.Y, 0f);
        bool sizeChanged = Math.Abs(_capsuleWidth - bounds.Width) > 0.25 ||
                           Math.Abs(_capsuleHeight - bounds.Height) > 0.25;
        if (sizeChanged)
        {
            PrimaryCapsuleIndicator.Width = bounds.Width;
            PrimaryCapsuleIndicator.Height = bounds.Height;
            _capsuleWidth = bounds.Width;
            _capsuleHeight = bounds.Height;
        }

        if (_capsuleHasPositioned && ReferenceEquals(_capsuleTargetButton, target) &&
            !sizeChanged && Vector3.DistanceSquared(_capsuleTranslation, translation) < 0.25f)
            return;

        _capsuleTargetButton = target;
        _capsuleTranslation = translation;

        if (!_capsuleHasPositioned || !animate || !_uiSettings.AnimationsEnabled)
        {
            _capsuleIndicatorVisual.StopAnimation("Translation");
            _capsuleIndicatorVisual.Properties.InsertVector3("Translation", translation);
            PrimaryCapsuleIndicator.Opacity = 1;
            _capsuleHasPositioned = true;
            return;
        }

        // 仅设置终点关键帧，Composition 会自动从当前在途值接续，连点不会跳回或瞬切。
        Vector3KeyFrameAnimation animation = _capsuleIndicatorVisual.Compositor.CreateVector3KeyFrameAnimation();
        animation.Duration = CapsuleIndicatorDuration;
        animation.InsertKeyFrame(1.0f, translation, _capsuleEasing);
        _capsuleIndicatorVisual.StartAnimation("Translation", animation);
        PrimaryCapsuleIndicator.Opacity = 1;
    }

    private void HideCapsuleIndicator()
    {
        if (_capsuleIndicatorVisual is not null)
            _capsuleIndicatorVisual.StopAnimation("Translation");
        _capsuleTargetButton = null;
        _capsuleHasPositioned = false;
        _capsuleWidth = 0;
        _capsuleHeight = 0;
        PrimaryCapsuleIndicator.Opacity = 0;
    }

    private void UpdateThemeToggleGlyph()
    {
        ThemeToggleIcon.Glyph = ActualTheme == ElementTheme.Dark ? "\uE706" : "\uE708";
    }

    private void BackButton_OnClick(object sender, RoutedEventArgs e)
    {
        ViewModel.GoBack();
    }

    private async void ThemeToggleButton_OnClick(object sender, RoutedEventArgs e)
    {
        ElementTheme next = ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        await App.GetService<IThemeSelectorService>().SetThemeAsync(next);
    }

    private void NavButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string uniqueId } targetButton) return;
        if (!_builtInNavItems.TryGetValue(uniqueId, out NavigationViewItem? navItem)) return;
        if (navItem.GetValue(NavigationHelper.NavigateToProperty) is not string pageKey) return;

        UpdateNavSelectionVisualsForButton(targetButton, animate: true);
        bool navigated = NavigateTopLevel(pageKey);
        if (!navigated)
        {
            Button? selectedButton = GetSelectedNavButton();
            if (!ReferenceEquals(selectedButton, targetButton))
                UpdateNavSelectionVisualsForButton(selectedButton, animate: true);
        }
    }

    private bool NavigateTopLevel(string pageKey)
    {
        if (ViewModel.NavigationService is NavigationService navigationService)
            return navigationService.NavigateTo(pageKey, null, false, string.Empty,
                new SuppressNavigationTransitionInfo());
        return ViewModel.NavigationService.NavigateTo(pageKey);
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

    private void RootGrid_OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPointProperties? properties = e.GetCurrentPoint(sender as UIElement).Properties;
        if (properties.IsXButton1Pressed && ViewModel.GoBack())
            e.Handled = true;
    }

    private void RefreshSidebarButtons()
    {
        Dictionary<string, SidebarButton> buttonMap =
            _sidebarService.GetButtons().ToDictionary(button => button.UniqueId);

        // 若当前选中项被隐藏（例如停在插件页卸载了最后一个插件），先真正跳回主页再隐藏按钮，
        // 避免出现「高亮已消失、内容还留在原页面」的撕裂状态。
        NavigationViewItem? selectedNavItem = ViewModel.Selected as NavigationViewItem;
        bool selectedHidden = false;
        if (selectedNavItem is not null)
        {
            foreach ((string uniqueId, NavigationViewItem navItem) in _builtInNavItems)
            {
                if (!ReferenceEquals(navItem, selectedNavItem)) continue;
                selectedHidden = !(buttonMap.GetValueOrDefault(uniqueId)?.IsVisible ?? true);
                break;
            }
        }
        if (selectedHidden)
            ViewModel.NavigationService.NavigateTo(typeof(HomeViewModel).FullName!);

        foreach ((string uniqueId, NavigationViewItem navItem) in _builtInNavItems)
        {
            bool visible = buttonMap.GetValueOrDefault(uniqueId)?.IsVisible ?? true;
            navItem.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!_builtInNavButtons.TryGetValue(uniqueId, out Button? button)) continue;
            button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (buttonMap.GetValueOrDefault(uniqueId)?.Title is { Length: > 0 } title)
                ToolTipService.SetToolTip(button, title);
        }

        RefreshPluginOverflow(buttonMap.Values);
        RequestCapsuleIndicatorSync(animate: false);
        RequestTopBarLayoutUpdate();
    }

    private void RefreshPluginOverflow(IEnumerable<SidebarButton> buttons)
    {
        PluginOverflowFlyout.Items.Clear();
        List<SidebarButton> pluginButtons = buttons
            .Where(button => button is { IsPlugin: true, IsVisible: true })
            .OrderBy(button => button.Placement)
            .ThenBy(button => button.Order)
            .ThenBy(button => button.Title, StringComparer.CurrentCulture)
            .ToList();

        foreach (SidebarButton button in pluginButtons)
        {
            MenuFlyoutItem item = new() { Text = button.Title };
            bool useFluent = _isSegoeFluentIconsInstalled && !string.IsNullOrWhiteSpace(button.FluentGlyph);
            item.Icon = new FontIcon
            {
                FontFamily = new FontFamily(useFluent ? "Segoe Fluent Icons" : "Segoe MDL2 Assets"),
                Glyph = NormalizeGlyph(useFluent ? button.FluentGlyph : button.FallbackGlyph),
            };
            item.Click += async (_, _) => await _sidebarService.InvokeButtonAsync(button.UniqueId);
            PluginOverflowFlyout.Items.Add(item);
        }

        PluginOverflowButton.Visibility = pluginButtons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string NormalizeGlyph(string? glyph)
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
