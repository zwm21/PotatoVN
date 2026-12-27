using System.Diagnostics;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using GalgameManager.Activation;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Views;
using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.AppLifecycle;

namespace GalgameManager.Services;

public class ActivationService : IActivationService
{
    public static object? ActivationArgs { get; private set; }
    private readonly IEnumerable<IActivationHandler> _activationHandlers;//
    private readonly IThemeSelectorService _themeSelectorService; //
    private readonly IGalgameSourceCollectionService _galgameFolderCollectionService;
    private readonly IGalgameCollectionService _galgameCollectionService;
    private readonly ICategoryService _categoryService;
    private readonly IStaffService _staffService;
    private readonly IAuthenticationService _authenticationService;
    private readonly IBgmOAuthService _bgmOAuthService;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IFilterService _filterService;
    private readonly IPageService _pageService;
    private readonly IBgTaskService _bgTaskService;
    private readonly IPluginService _pluginService;
    private readonly IInfoService _infoService;

    public ActivationService(
        IEnumerable<IActivationHandler> activationHandlers, IThemeSelectorService themeSelectorService,
        IGalgameSourceCollectionService galgameFolderCollectionService,
        IGalgameCollectionService galgameCollectionService,
        ICategoryService categoryService,IBgmOAuthService bgmOAuthService,
        IAuthenticationService authenticationService, ILocalSettingsService localSettingsService,
        IFilterService filterService, IPageService pageService, IBgTaskService bgTaskService,
        IInfoService infoService, IStaffService staffService, IPluginService pluginService)
    {
        _activationHandlers = activationHandlers;
        _themeSelectorService = themeSelectorService;
        _galgameFolderCollectionService = galgameFolderCollectionService;
        _galgameCollectionService = galgameCollectionService;
        _categoryService = categoryService;
        _bgmOAuthService = bgmOAuthService;
        _authenticationService = authenticationService;
        _localSettingsService = localSettingsService;
        _filterService = filterService;
        _pageService = pageService;
        _bgTaskService = bgTaskService;
        _infoService = infoService;
        _staffService = staffService;
        _pluginService = pluginService;
    }

    public async Task LaunchedAsync(object activationArgs)
    {
        await _themeSelectorService.InitializeAsync().ConfigureAwait(false);
        StartupProfiler.Mark("Init.afterThemeInit");
        UiDefaultValues.Init();

        // 无身份验证且非重启时，让 pvn_data.db 加载与 MainWindow/ShellPage 构建并行，
        // 避免磁盘/反序列化与 XAML 解析串行叠加在首帧之前。
        Task? dataLoadTask = null;
        bool authPassedEarly = false;
        if (IsRestart() == false)
        {
            AuthenticationType authnType = await _localSettingsService
                .ReadSettingAsync<AuthenticationType>(KeyValues.AuthenticationType);
            if (authnType == AuthenticationType.NoAuthentication)
            {
                authPassedEarly = true;
                dataLoadTask = StartDataLoadAsync();
            }
        }

        // 初始化窗口
        if (IsRestart() == false)
        {
            await _pageService.InitAsync();
            //防止有人手快按到页面内容
            App.MainWindow!.Content.Visibility = Visibility.Collapsed;
        }
        StartupProfiler.Mark("Init.afterPageServiceInit");

        if (!AppStoragePaths.IsUpgradeUiTest)
        {
            bool isStartupTask = activationArgs is AppActivationArguments { Kind: ExtendedActivationKind.StartupTask };
            bool minToTrayWhenAutoStart = isStartupTask &&
                await _localSettingsService.ReadSettingAsync<bool>(KeyValues.MinToTrayWhenAutoStart);
            if (!ShouldActivateWindow(IsRestart(), isStartupTask, minToTrayWhenAutoStart))
                EnsureSystemTrayInitialized(rebuild: false);
        }

        if (IsRestart() == false && !authPassedEarly)
        {
            var result = await _authenticationService.StartAuthentication();
            if (!result)
            {
                Application.Current.Exit();
                return;
            }
        }

        try
        {
            await (dataLoadTask ?? StartDataLoadAsync());

            // TrayMenuService 含 XAML 控件线程亲和性，必须在 UI 线程调用；
            // 若托盘尚未创建，会在主窗口显现后再统一创建并重建菜单。
            if (App.SystemTray is not null)
                App.GetService<TrayMenuService>().Rebuild();
        }
        catch (IOException) //数据库正在被占用
        {
            Application.Current.Exit();
            return;
        }
        catch (Exception e)
        {
            var backup = string.Empty;
            try
            {
                await _localSettingsService.BackupFailedDataAsync(removeAfterBackup: IsSafeMode());
            }
            catch (Exception exception)
            {
                _infoService.DeveloperEvent(e: exception);
            }
            _localSettingsService.Database.Rebuild();
            _localSettingsService.Database.Dispose();
            if (IsSafeMode())
                _infoService.Event(EventType.AppError, InfoBarSeverity.Error, title: "Oops",
                    msg: $"{"ActivationService_LoadDataError".GetLocalized(backup)} {e.Message}");
            AppInstance.Restart(IsSafeMode() ? string.Empty : "/safemode");
            return;
        }

        // Handle activation via ActivationHandlers.
        StartupProfiler.Mark("Activation.beforeHandleActivation");
        await HandleActivationAsync(activationArgs);
        StartupProfiler.Mark("Activation.afterHandleActivation");

        if (IsRestart())
        {
            await _bgTaskService.ResolvedBgTasksAsync();
        }

        App.Status = WindowMode.SystemTray;

        // Execute tasks after activation.
        await StartupAsync(activationArgs);
        StartupProfiler.Mark("Activation.afterStartupAsync");
        StartupProfiler.Flush("StartupComplete");

    }

    private Task StartDataLoadAsync() => Task.Run(async () =>
    {
        StartupProfiler.Mark("Data.begin");
        _localSettingsService.InitDatabase();
        // 托管资源路径迁移：必须在任何 Service 把数据读进内存之前执行。
        // 便携包移动/重命名/跨版本升级、或从其他机器恢复备份后，DB 里持久化的
        // 旧绝对路径会全部失联；此处统一规范化为相对于 UserData 的路径。
        string dataRoot = AppStoragePaths.LocalDataPath;
        ImagePathRelocationState? relocationState = await _localSettingsService
            .ReadSettingAsync<ImagePathRelocationState>(KeyValues.ImagePathRelocationState);
        bool restoreMarkerPending = FullBackupService.HasPendingImagePathRelocationMarker();
        bool relocated = await ImagePathRelocator.RelocateIfNeededAsync(
            dataRoot, relocationState, restoreMarkerPending,
            () => Task.FromResult(ImagePathRelocator.Relocate(_localSettingsService.Database, dataRoot)),
            completedState => _localSettingsService.SaveSettingAsync(
                KeyValues.ImagePathRelocationState, completedState));
        if (relocated && restoreMarkerPending)
            FullBackupService.ClearPendingImagePathRelocationMarker();
        await _galgameCollectionService.InitAsync();
        StartupProfiler.Mark("Data.afterGalgameCollectionInit");
        await _galgameFolderCollectionService.InitAsync();
        StartupProfiler.Mark("Data.afterSourceCollectionInit");
        await _categoryService.Init();
        StartupProfiler.Mark("Data.afterCategoryInit");
        await _staffService.InitAsync();
        StartupProfiler.Mark("Data.afterStaffInit");
        await _filterService.InitAsync();
        StartupProfiler.Mark("Data.afterFilterInit");
        await _localSettingsService.ImportPageSettingsAsync();
        StartupProfiler.Mark("Data.afterImportPageSettings");
    });

    public async Task HandleActivationAsync(object activationArgs)
    {
        ActivationArgs = activationArgs;
        IActivationHandler? activationHandler = _activationHandlers.FirstOrDefault(h => h.CanHandle(activationArgs));

        if (activationHandler != null)
        {
            await UiThreadInvokeHelper.InvokeAsync(async Task() =>
            {
                await activationHandler.HandleAsync(activationArgs);
            });
        }
    }

    private async Task StartupAsync(object activationArgs)
    {
        var isUpgradeUiTest = AppStoragePaths.IsUpgradeUiTest;
        await _galgameCollectionService.StartAsync();
        StartupProfiler.Mark("Startup.afterGalgameCollectionStart");
        bool isStartupTask = activationArgs is AppActivationArguments { Kind: ExtendedActivationKind.StartupTask };
        bool minToTrayWhenAutoStart = isStartupTask &&
            await _localSettingsService.ReadSettingAsync<bool>(KeyValues.MinToTrayWhenAutoStart);
        bool activateWindow = ShouldActivateWindow(IsRestart(), isStartupTask, minToTrayWhenAutoStart);
        await ShowWindowBeforeSourceStartAsync(activateWindow,
            () =>
            {
                App.SetWindowMode(WindowMode.Normal);
                StartupProfiler.Mark("Startup.afterShowWindow");
            },
            async () =>
            {
                EnsureSystemTrayInitialized(rebuild: true);
                StartupProfiler.Mark("Startup.afterDeferredTrayInit");
                await _galgameFolderCollectionService.StartAsync();
            });
        StartupProfiler.Mark("Startup.afterSourceStart");
        await _pluginService.InitAsync();
        StartupProfiler.Mark("Startup.afterPluginInit");
        if (IsRestart() == false && !isUpgradeUiTest &&
            await _localSettingsService.ReadSettingAsync<bool>(KeyValues.FingerprintPlanEnabled) &&
            _bgTaskService.GetBgTask<FingerprintUploadTask>(string.Empty) is null)
        {
            _ = _bgTaskService.AddBgTask(new FingerprintUploadTask());
        }
        if (!isUpgradeUiTest)
        {
            if (IsRestart() == false) await _bgmOAuthService.Init();
            await CheckFont();
        }
    }

    private bool _trayInitialized;

    private void EnsureSystemTrayInitialized(bool rebuild)
    {
        if (AppStoragePaths.IsUpgradeUiTest) return;
        if (!_trayInitialized)
        {
            _trayInitialized = true;
            App.GetResource<XamlUICommand>("SetWindowNormalCommand").ExecuteRequested += (_, _) =>
            {
                App.SetWindowMode(WindowMode.Normal);
            };
            App.GetResource<XamlUICommand>("ToggleWindowCommand").ExecuteRequested += (_, _) =>
            {
                App.ToggleMainWindowFromTray();
            };
            App.GetResource<XamlUICommand>("CloseAppCommand").ExecuteRequested += (_, _) =>
            {
                App.SetWindowMode(WindowMode.Close);
            };
            App.InitTrayWindowTracking();
            App.SystemTray = App.GetResource<TaskbarIcon>("TrayIcon");
            App.SystemTray.ForceCreate(false);
            App.GetService<TrayMenuService>().ApplyTheme(_themeSelectorService.Theme);
        }
        if (rebuild)
            App.GetService<TrayMenuService>().Rebuild();
    }

    internal static bool ShouldActivateWindow(bool isRestart, bool isStartupTask, bool minToTrayWhenAutoStart)
    {
        bool activateWindow = !isRestart;
        if (isStartupTask) activateWindow = !minToTrayWhenAutoStart;
        return activateWindow;
    }

    internal static async Task ShowWindowBeforeSourceStartAsync(bool activateWindow, Action showWindow,
        Func<Task> startSourceCollectionAsync)
    {
        if (activateWindow) showWindow();
        await startSourceCollectionAsync();
    }

    /// <summary>
    /// 检查字体是否安装，如果没有安装，弹出提示框
    /// </summary>
    private async Task CheckFont()
    {
        if (IsRestart()) return;
        if(await _localSettingsService.ReadSettingAsync<bool>(KeyValues.FontInstalled) == false)
        {
            if (Utils.IsFontInstalled("Segoe Fluent Icons") == false)
            {
                ContentDialog dialog = new()
                {
                    XamlRoot = App.MainWindow!.Content.XamlRoot,
                    RequestedTheme = App.MainWindow?.Content is Microsoft.UI.Xaml.FrameworkElement element ? element.RequestedTheme : Microsoft.UI.Xaml.ElementTheme.Default,
                    Title = "ActivationService_FontPopup_Title".GetLocalized(),
                    PrimaryButtonText = "Yes".GetLocalized(),
                    CloseButtonText = "Cancel".GetLocalized(),
                    DefaultButton = ContentDialogButton.Primary
                };
                StackPanel stackPanel = new()
                {
                    Spacing = 20
                };
                TextBlock textBlock = new()
                {
                    Text = "ActivationService_FontPopup_Msg".GetLocalized()
                };
                CheckBox checkBox = new()
                {
                    Content = "ActivationService_FontPopup_NoLongerDisplay".GetLocalized()
                };
                stackPanel.Children.Add(textBlock);
                stackPanel.Children.Add(checkBox);
                dialog.Content = stackPanel;
                dialog.PrimaryButtonClick += async (_, _) =>
                {
                    StorageFile? file = await StorageFile.GetFileFromApplicationUriAsync
                        (new Uri("ms-appx:///Assets/Fonts/Segoe Fluent Icons.ttf"));
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = file.Path,
                        UseShellExecute = true,
                    });
                };
                dialog.CloseButtonClick += async (_, _) =>
                {
                    await _localSettingsService.SaveSettingAsync(KeyValues.FontInstalled, checkBox.IsChecked);
                };

                await dialog.ShowAsync();
            }

            if (Utils.IsFontInstalled("Segoe Fluent Icons"))
                await _localSettingsService.SaveSettingAsync(KeyValues.FontInstalled, true);
        }
    }

    /// <summary>
    /// 判断是否是重启（aka进入系统托盘模式）<br/>
    /// 关于为什么要以重启进入系统托盘模式，见：<see cref="App.SetWindowMode"/>
    /// </summary>
    public static bool IsRestart()
    {
        AppActivationArguments activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        ExtendedActivationKind kind = activatedArgs.Kind;

        if (kind == ExtendedActivationKind.Launch)
        {
            if (activatedArgs.Data is ILaunchActivatedEventArgs launchArgs)
            {
                var argStrings = launchArgs.Arguments.Split();
                if (argStrings.Length > 1)
                    argStrings = argStrings.Skip(1).ToArray();

                return Array.Exists(argStrings, str => str == "/r");
            }
        }
        return false;
    }

    /// <summary>
    /// 判断是否是崩溃后以安全模式自动重启的
    /// </summary>
    public static bool IsSafeMode()
    {
        AppActivationArguments activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        ExtendedActivationKind kind = activatedArgs.Kind;

        if (kind == ExtendedActivationKind.Launch)
        {
            if (activatedArgs.Data is ILaunchActivatedEventArgs launchArgs)
            {
                var argStrings = launchArgs.Arguments.Split();
                if (argStrings.Length > 1)
                    argStrings = argStrings.Skip(1).ToArray();

                return Array.Exists(argStrings, str => str.Contains("safemode"));
            }
        }
        return false;
    }
}
