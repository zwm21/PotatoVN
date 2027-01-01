using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Activation;
using GalgameManager.Contracts.Services;
using GalgameManager.Core.Contracts.Services;
using GalgameManager.Core.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.Views;
using H.NotifyIcon;
using H.NotifyIcon.EfficiencyMode;
using LaunchActivatedEventArgs = Microsoft.UI.Xaml.LaunchActivatedEventArgs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using UnhandledExceptionEventArgs = Microsoft.UI.Xaml.UnhandledExceptionEventArgs;
using WindowExtensions = H.NotifyIcon.WindowExtensions;
using AppInstance = Microsoft.Windows.AppLifecycle.AppInstance;

namespace GalgameManager;

// To learn more about WinUI 3, see https://docs.microsoft.com/windows/apps/winui/winui3/.
public partial class App : Application
{
    // The .NET Generic Host provides dependency injection, configuration, logging, and other services.
    // https://docs.microsoft.com/dotnet/core/extensions/generic-host
    // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
    // https://docs.microsoft.com/dotnet/core/extensions/configuration
    // https://docs.microsoft.com/dotnet/core/extensions/logging
    public IServiceProvider Services
    {
        get;
    }

    public static T GetService<T>() where T : class
    {
        if ((Current as App)!.Services.GetService(typeof(T)) is not T service)
            throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
        return service;
    }

    public static T GetResource<T>(string key)
    {
        if (Current.Resources[key] is not T resource)
            throw new ArgumentException($"{key} needs to be registered in Resource.xaml.");
        return resource;
    }

    private static Application _instance = null!;
    public static WindowEx? MainWindow { get; set; }
    public static TaskbarIcon? SystemTray { get; set; }

    /// <summary>
    /// 进入系统托盘前窗口是否处于最大化。<br/>
    /// WindowExtensions.Show 底层用的是 SW_NORMAL(1)，会把最大化打回普通尺寸，
    /// 所以改走 SW_SHOW(5) 并在这里记录/补回最大化状态。
    /// </summary>
    private static bool _wasMaximizedBeforeTray;
    private static readonly WindowRevealState WindowReveal = new();
    private static CancellationTokenSource? _windowRevealCts;
    private static nint _cloakedWindowHandle;
    private static readonly TrayMemoryReclaimer TrayReclaimer = new(TimeSpan.FromSeconds(2), TrimUiForSystemTrayAsync);

    private static readonly TrayForegroundTracker ForegroundTracker = new();
    private static nint _foregroundWinEventHook;
    private static WinEventDelegate? _foregroundWinEventDelegate;

    public static UIElement? AppTitlebar { get; set; }
    public static WindowMode Status = WindowMode.Booting;
    public static event Action? OnAppClosing;
    public static DispatcherQueue DispatcherQueue { get; } = DispatcherQueue.GetForCurrentThread();
    /// <summary>安全模式（崩溃后自动重启）启动后在这段时间内再次崩溃，视为崩溃循环，不再自动重启</summary>
    private static readonly TimeSpan CrashLoopThreshold = TimeSpan.FromSeconds(60);
    private static bool _isHandlingUnhandledException;

    public App()
    {
        StartupProfiler.Mark("App.ctor.enter");
        InitializeComponent();
        StartupProfiler.Mark("App.ctor.afterInitializeComponent");
        PluginXamlHost.Initialize(this);
        StartupProfiler.Mark("App.ctor.afterPluginXamlHost");

        ServiceCollection services = new();
        // 启动跳转处理
        // 从前往后依次处理，直到找到能处理的处理器
        // Launch Activation Handlers
        services.AddTransient<IActivationHandler, JumpListActivationHandler>();     // JumpList
        // Protocol Activation Handlers
        services.AddTransient<IActivationHandler, BgmOAuthActivationHandler>();     // BgmOAuth
        // Default Handler
        services.AddTransient<IActivationHandler, DefaultActivationHandler>();      // 启动页

        // Services
        services.AddTransient<INavigationViewService, NavigationViewService>();
        services.AddSingleton<IThemeSelectorService, ThemeSelectorService>();
        services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
        services.AddSingleton(TimeProvider.System);
        services.AddTransient<IJumpListService, JumpListService>();
        services.AddSingleton<IActivationService, ActivationService>();
        services.AddSingleton<IPageService, PageService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IGalgameCollectionService, GalgameCollectionService>();
        services.AddSingleton<IGalgameSourceCollectionService, GalgameSourceCollectionService>();
        services.AddSingleton<IGameLaunchService, GameLaunchService>();
        services.AddSingleton<TrayMenuService>();
        // Source Services
        services.AddSingleton<LocalFolderSourceService>();
        services.AddSingleton<VirtualSourceService>();
        services.AddSingleton<SteamSourceService>();
        services.AddSingleton<ZipSourceService>();
        //
        services.AddSingleton<IFilterService, FilterService>();
        services.AddSingleton<ICategoryService, CategoryService>();
        services.AddSingleton<AnnualReportSnapshotService>();
        services.AddSingleton<IStaffService, StaffService>();
        services.AddSingleton<IAuthenticationService, AuthenticationService>();
        services.AddSingleton<IBgmOAuthService, BgmOAuthService>();
        services.AddSingleton<IInfoService, InfoService>();
        // 控制台页的实时日志流。必须是 Singleton：InfoService 构造 Serilog 时要挂同一个实例，
        // 控制台页才能拿到从冷启动那一刻起的全部日志。
        services.AddSingleton<InMemoryLogSink>();
        services.AddSingleton<ISidebarService, SidebarService>();
        services.AddSingleton<IBgTaskService, BgTaskService>();
        services.AddSingleton<IVndbAuthService, VndbAuthService>();
        services.AddSingleton<ISteamService, SteamService>();
        services.AddSingleton<ISourceScanResultService, SourceScanResultService>();
        services.AddSingleton<IPluginService, PluginService>();
        // Main Bus
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);

        // Core Services
        services.AddSingleton<IFileService, FileService>();

        // Views and ViewModels
        services.AddTransient<AnnualReportViewModel>();
        services.AddTransient<AnnualReportPage>();
        services.AddTransient<MultiStreamViewModel>();
        services.AddTransient<Views.MultiStreamPage>();
        services.AddTransient<InfoViewModel>();
        services.AddTransient<InfoPage>();
        services.AddTransient<AccountViewModel>();
        services.AddTransient<AccountPage>();
        services.AddTransient<CategoryViewModel>();
        services.AddTransient<CategoryPage>();
        services.AddSingleton<CharactersViewModel>();
        services.AddTransient<CharactersPage>();
        services.AddTransient<CategorySettingViewModel>();
        services.AddTransient<CategorySettingPage>();
        services.AddTransient<GalgameSettingViewModel>();
        services.AddTransient<GalgameSettingPage>();
        services.AddTransient<PlayedTimePage>();
        services.AddTransient<PlayedTimeViewModel>();
        services.AddTransient<PluginStoreViewModel>();
        services.AddTransient<PluginStorePage>();
        services.AddTransient<LibraryViewModel>();
        services.AddTransient<LibraryPage>();
        services.AddTransient<GalgameSourceViewModel>();
        services.AddTransient<GalgameSourcePage>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<SettingsPage>();
        services.AddTransient<GalgameViewModel>();
        services.AddTransient<HomeDetailPage>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<HomePage>();
        services.AddTransient<ShellPage>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<GalgameCharacterPage>();
        services.AddTransient<GalgameCharacterViewModel>();
        services.AddTransient<StaffViewModel>();
        services.AddTransient<StaffPage>();
        services.AddTransient<ProducerViewModel>();
        services.AddTransient<ProducerPage>();
        services.AddTransient<ScanResultViewModel>();
        services.AddTransient<ScanResultPage>();
        services.AddTransient<PluginViewModel>();
        services.AddTransient<PluginPage>();
        services.AddTransient<PluginHostPage>();
        services.AddTransient<PluginHostPageViewModel>();
        services.AddTransient<ConsoleViewModel>();
        services.AddTransient<ConsolePage>();

        // 仅加载 appsettings.json（关闭热重载），避开 Host.CreateDefaultBuilder 的日志/环境变量/监控开销。
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .Build();
        services.AddSingleton<IConfiguration>(configuration);

        // Configuration
        services.AddOptions<LocalSettingsOptions>()
            .Configure(options =>
            {
                IConfigurationSection section = configuration.GetSection(nameof(LocalSettingsOptions));
                options.ApplicationDataFolder =
                    section[nameof(LocalSettingsOptions.ApplicationDataFolder)];
                options.LocalSettingsFile =
                    section[nameof(LocalSettingsOptions.LocalSettingsFile)];
                options.BackUpSettingsFile =
                    section[nameof(LocalSettingsOptions.BackUpSettingsFile)];
            });
        Services = services.BuildServiceProvider();
        StartupProfiler.Mark("App.ctor.afterHostBuild");

        UnhandledException += App_UnhandledException;
        AppInstance.GetCurrent().Activated += OnActivated;
    }

    private void App_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // https://docs.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.application.unhandledexception.
        e.Handled = true;
        if (_isHandlingUnhandledException) return; // 崩溃诊断探测过程中再次触发的异常，不重复处理
        _isHandlingUnhandledException = true;
        try
        {
            ILocalSettingsService? localSettingsService = null;
            try
            {
                localSettingsService = GetService<ILocalSettingsService>();
                var errMsg = localSettingsService.ReadSettingAsync<string>(KeyValues.LastError).Result ?? string.Empty;
                errMsg += (errMsg.Length > 0 ? "\n\n" : string.Empty) + e.Message + "\n" + e.Exception;
                localSettingsService.SaveSettingAsync(KeyValues.LastError, errMsg);
            }
            catch
            {
                // 设置服务本身可能就是异常来源（如启动时设置数据库被占用），此时只能放弃记录
            }
            WriteCrashReport(e);
            if (Status == WindowMode.Booting) return;
            if (ActivationService.IsSafeMode() && CrashDiagnostics.Uptime < CrashLoopThreshold)
            {
                // 安全模式重启后很快又崩溃，说明重启解决不了问题：停止自动重启，避免无限重启循环（issue #742）
                // 同时清掉崩溃记录，否则下次启动时弹出的崩溃通知可能再次触发同样的崩溃
                localSettingsService?.RemoveSettingAsync(KeyValues.LastError);
                ExitAfterCrashLoop(Path.Combine(AppStoragePaths.LocalDataPath, "Logs"));
                return;
            }
            AppInstance.Restart("/safemode");
        }
        catch
        {
            // 不能让异常逃出本函数：WinUI 会把它再次交给本函数，无限递归直至栈溢出
        }
        finally
        {
            _isHandlingUnhandledException = false;
        }
    }

    private static void WriteCrashReport(UnhandledExceptionEventArgs e)
    {
        try
        {
            CrashDiagnostics.WriteCrashReport(GetService<IInfoService>(), e.Exception, e.Message, MainWindow?.Content);
        }
        catch (Exception)
        {
            // 诊断信息尽力而为，不能影响后续的崩溃处理
        }
    }

    private static void ExitAfterCrashLoop(string logFolder)
    {
        CrashDiagnostics.ShowCrashLoopMessage(logFolder);
        try
        {
            SystemTray?.Dispose();
            Serilog.Log.CloseAndFlush();
        }
        catch (Exception)
        {
            // ignored
        }
        Process.GetCurrentProcess().Kill();
    }

    /// <summary>
    /// 应用启动入口
    /// </summary>
    protected async override void OnLaunched(LaunchActivatedEventArgs args)
    {
        StartupProfiler.Mark("App.OnLaunched.enter");
        base.OnLaunched(args);
        if (await RedirectToMainInstanceAsync())
        {
            Exit();
            return;
        }
        StartupProfiler.Mark("App.OnLaunched.afterSingleInstance");

        // 完整备份/恢复：必须在解析任何服务之前执行。
        // 运行中的实例独占 pvn_data.db 与 pvn_settings.db，替换这两个文件夹只能在"没有实例在跑"时进行；
        // 而免安装版的 LocalSettingsService 一构造就会打开设置数据库（见 RedirectToMainInstanceAsync 注释）。
        // 进度窗口要一直留到启动流程结束再关闭：主窗口此时才被创建，提前关掉最后一个窗口会让应用直接退出。
        FullBackupService startupBackupService = FullBackupService.CreateForStartup();
        FullBackupWindow? fullBackupWindow = null;
        FullBackupResult? fullBackupResult = null;
        if (FullBackupService.HasDefaultPendingRequest())
        {
            try
            {
                if (startupBackupService.TryReadValidPendingRequest(out FullBackupRequest? pendingRequest))
                {
                    fullBackupWindow = new FullBackupWindow();
                    fullBackupWindow.Activate();
                    fullBackupResult = await startupBackupService.RunPendingRequestAsync(pendingRequest,
                        (key, arg) => fullBackupWindow.DispatcherQueue.TryEnqueue(
                            () => fullBackupWindow.SetStatus(key, arg)));
                }
                else
                {
                    fullBackupResult = await startupBackupService.RunPendingAsync();
                }
            }
            catch (Exception e)
            {
                fullBackupResult = FullBackupResult.Fail("FullBackup_Fail", e.Message);
            }
        }

        var isFirstRun = !RuntimeHelper.IsMSIX &&
                         FirstRunStorageProbe.IsFirstRun(AppStoragePaths.LocalDataPathProbe);

        FirstLaunchWindow? firstLaunchWindow = null;
        if (isFirstRun && fullBackupResult?.Success != true)
        {
            firstLaunchWindow = new FirstLaunchWindow();
            Task<FirstLaunchResult> choiceTask = firstLaunchWindow.ShowAsync(
                (backupPath, report) => startupBackupService.RestoreAsync(backupPath, report));
            fullBackupWindow?.Close();
            fullBackupWindow = null;
            FirstLaunchResult choice = await choiceTask;
            if (choice == FirstLaunchResult.Cancelled)
            {
                Exit();
                return;
            }

            if (choice == FirstLaunchResult.ImportSucceeded)
                fullBackupResult = null;

            firstLaunchWindow.SetStarting();
        }

        // 恢复用户保存的语言。WinRT 版 Windows.Globalization.ApplicationLanguages 的覆盖值
        // 在免安装/便携版下既写不进去也带不到下次启动，所以每次启动都从设置数据库读回，
        // 写入 WinAppSDK 版 Microsoft.Windows.Globalization.ApplicationLanguages（它面向
        // 免安装场景，写入本地应用数据）。必须放在完整备份之后、解析其它服务之前，
        // 保证后续所有 GetLocalized() 与 XAML 绑定都拿到正确语言。
        try
        {
            ILocalSettingsService settings = GetService<ILocalSettingsService>();
            StartupProfiler.Mark("App.OnLaunched.afterSettingsService");
            LanguageEnum language = await settings.ReadSettingAsync<LanguageEnum>(KeyValues.Language);
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride =
                SettingsViewModel.GetLanguageTag(language);
            StartupProfiler.Mark("App.OnLaunched.afterLanguageOverride");
        }
        catch (Exception e)
        {
            // 语言恢复失败不能阻断启动：保持默认语言继续跑
            try
            {
                GetService<IInfoService>().DeveloperEvent(e: e);
            }
            catch (Exception)
            {
                // ignored
            }
        }

        _instance = this;
#pragma warning disable CS0618 // 计划的一部分
        WinApp.Base.Helpers.UiThreadInvokeHelper.Init(DispatcherQueue);
#pragma warning restore CS0618 //
        Status = WindowMode.Booting;
        try
        {
            // IActivationService 的所有依赖构造均无 UI 线程亲和性，与 MainWindow 创建并行可隐藏约 100ms 串行等待。
            Task<IActivationService> activationTask = Task.Run(GetService<IActivationService>);
            if (ActivationService.IsRestart() == false)
                MainWindow ??= new MainWindow();
            StartupProfiler.Mark("App.OnLaunched.afterMainWindowParallel");
            IActivationService activationService = await activationTask;
            StartupProfiler.Mark("App.OnLaunched.afterGetActivationService");
            await activationService.LaunchedAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
        }
        finally
        {
            firstLaunchWindow?.CloseAfterStartup();
            fullBackupWindow?.Close();
        }

        if (fullBackupResult is not null)
            GetService<IInfoService>().Info(fullBackupResult.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error,
                fullBackupResult.GetLocalizedMessage());
    }

    /// <summary>
    /// 多实例启动时，把激活转交给第一实例（由其 <see cref="OnActivated"/> 响应）<br/>
    /// 必须在解析任何服务之前调用：免安装版的 LocalSettingsService 构造时就会打开设置数据库，
    /// 而该数据库正被第一实例独占
    /// </summary>
    /// <returns>是否已转交，若是则当前实例应直接退出</returns>
    private static async Task<bool> RedirectToMainInstanceAsync()
    {
        AppInstance current = AppInstance.GetCurrent();
        IList<AppInstance> instances = AppInstance.GetInstances();
        if (instances.Count <= 1 || instances[0].ProcessId == current.ProcessId) return false;
        await instances[0].RedirectActivationToAsync(current.GetActivatedEventArgs());
        return true;
    }

    private async void OnActivated(object?_, AppActivationArguments arguments)
    {
        if (Status == WindowMode.Booting) return; // 应用启动时不响应激活，避免启动软件时启动多次
        // 正在退出的实例不再响应激活：此时设置库已被 OnAppClosing 释放，再走一遍
        // SetWindowMode(Normal) 只会抛 ObjectDisposedException，升级成崩溃重启循环。
        if (Status == WindowMode.Close) return;
        await GetService<IActivationService>().HandleActivationAsync(arguments);
        await UiThreadInvokeHelper.InvokeAsync(() =>
        {
            SetWindowMode(WindowMode.Normal);
        });
    }

    /// <summary>
    /// 设置窗口模式<br/>
    /// <para>
    /// 系统托盘模式只隐藏窗口、不重启进程：托盘图标随进程生灭，重启会让图标先消失、
    /// 等新进程走完启动流程才重建。历史上曾改为重启以规避关闭窗口后内存无法释放的问题
    /// （https://github.com/microsoft/microsoft-ui-xaml/issues/9063 、
    /// https://github.com/microsoft/microsoft-ui-xaml/issues/7282），
    /// 现已回退为隐藏，并显式补齐 <see cref="Status"/> 置位以切断 Closing 的重入链。
    /// </para>
    /// </summary>
    /// <param name="mode"></param>
    public static void SetWindowMode(WindowMode mode)
    {
        CrashDiagnostics.AddBreadcrumb($"WindowMode -> {mode}");
        switch (mode)
        {
            case WindowMode.Normal:
                TrayReclaimer.Cancel();
                GetService<IPageService>().InitAsync();
                nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow!);
                bool wasContentHidden = MainWindow?.Content is { Visibility: Visibility.Collapsed };
                bool wasMinimized = IsWindowMinimized(MainWindow!);
                bool wasVisibleOnScreen = IsWindowVisibleOnScreen(hwnd);
                bool hasPendingCloak = hwnd != 0 && _cloakedWindowHandle == hwnd;
                bool shouldCloak = WindowRevealState.ShouldCloakOnRestore(
                    wasVisibleOnScreen, wasMinimized, wasContentHidden, hasPendingCloak);

                EfficiencyModeUtilities.SetEfficiencyMode(false);
                if (MainWindow?.Content is { } content)
                {
                    content.Visibility = Visibility.Visible;
                    if (content is ShellPage shellPage)
                        shellPage.ResumeFromTray();
                }

                CancellationTokenSource? revealCts = null;
                long revealGeneration = 0;
                bool cloakActive = false;
                bool revealScheduled = false;
                if (shouldCloak)
                {
                    _windowRevealCts?.Cancel();
                    revealGeneration = WindowReveal.Begin();
                    revealCts = new CancellationTokenSource();
                    _windowRevealCts = revealCts;
                    bool cloaked = TrySetWindowCloaked(hwnd, true);
                    if (cloaked) _cloakedWindowHandle = hwnd;
                    cloakActive = cloaked || _cloakedWindowHandle == hwnd;
                }
                try
                {
                    // 不用 WindowExtensions.Show：它的底层是 ShowWindow(hwnd, SW_NORMAL=1)，
                    // 而 SW_NORMAL 会把「最小化/最大化/排列中」的窗口还原成原始尺寸——
                    // 从托盘恢复时最大化会在一瞬间被打回普通窗口。未最小化时走 SW_SHOW(5) 保留最大化，
                    // 已最小化时必须走 SW_RESTORE(9) 才能解除最小化（SW_SHOW 不会取消最小化）。
                    if (IsWindowMinimized(MainWindow!))
                        ShowWindowSwRestore(MainWindow!);
                    else
                        ShowWindowSwShow(MainWindow!);
                    // Hide 之前记下的最大化状态在这里补回来：SW_SHOW 不改变窗口状态，
                    // 但隐藏/显示一轮后 presenter 状态可能已被重置，按记录值兜底最稳。
                    if (_wasMaximizedBeforeTray)
                    {
                        _wasMaximizedBeforeTray = false;
                        if (MainWindow?.AppWindow.Presenter is OverlappedPresenter restorePresenter)
                            restorePresenter.Maximize();
                    }
                    ForceBringToFront(MainWindow!);
                    // 窗口位置恢复：必须放在这里——Activate/BringToFront/Visibility 之后，
                    // 窗口已确定激活并显示，MoveAndResize 才有 HWND 可作用。
                    // RestoreWindowPlacementOnce 内部有 _placementRestored 一次性守卫，
                    // 所以从托盘反复恢复不会把用户拖好的窗口重置回存档值。
                    PageService.RestoreWindowPlacementOnce();
                    try
                    {
                        if (GetService<ILocalSettingsService>().ReadSettingAsync<string>(KeyValues.LastError)
                                .Result is { } error)
                        {
                            GetService<IInfoService>().Event(EventType.AppError, InfoBarSeverity.Error,
                                "App_Error".GetLocalized(), msg: error);
                        }
                    }
                    catch (Exception)
                    {
                        // 设置库可能已被 OnAppClosing 释放（异常路径下残留的实例）。
                        // 崩溃通知是尽力而为，不能让它把恢复流程带崩。
                    }
                    Status = WindowMode.Normal;
                    ForegroundTracker.Reset(IsMainWindowOrOwned(GetForegroundWindow(), MainWindow));
                    if (cloakActive && revealCts is not null)
                    {
                        RevealWindowAfterRenderAsync(revealGeneration, hwnd, revealCts);
                        revealScheduled = true;
                    }
                }
                finally
                {
                    if (!revealScheduled && revealCts is not null)
                    {
                        if (ReferenceEquals(_windowRevealCts, revealCts)) _windowRevealCts = null;
                        revealCts.Dispose();
                        if (cloakActive) UncloakWindow(hwnd);
                    }
                }
                break;
            case WindowMode.Minimize:
                Status = WindowMode.Minimize;
                MainWindow!.Minimize();
                ForegroundTracker.OnMainWindowHiddenToTray();
                break;
            case WindowMode.SystemTray:
                CancelWindowReveal();
                // 只隐藏窗口，不再重启进程。托盘图标是随进程生灭的：旧实现走
                // MainWindow.Close() + AppInstance.Restart("/r")，旧进程退出时图标随之消失，
                // 新进程要等整个启动流程跑完才 ForceCreate 出新图标，用户看到的就是一次闪烁。
                // 此处也不能调用 OnAppClosing——它的订阅者（LocalSettingsService 释放设置/数据
                // 数据库、LocalFolderSourceService 销毁所有 FileSystemWatcher）都是进程退出级的
                // 不可逆清理；隐藏后若从托盘恢复，设置写入与文件夹监听都会失效。
                GetService<IBgTaskService>().SaveBgTasksString();
                // 必须在 Hide 之前把窗口位置写盘：Hide 之后窗口进入隐藏态，
                // 之后再也没有合适的事件能拿到可靠的普通窗口矩形。
                _ = SaveWindowPlacementAsync();
                // 记下当前是否最大化。Normal 分支的 SW_SHOW 不改窗口状态，但隐藏/显示
                // 一轮后 presenter 状态可能被重置，按这里的记录值补 Maximize 最稳。
                _wasMaximizedBeforeTray = MainWindow?.AppWindow.Presenter is OverlappedPresenter trayPresenter
                                          && trayPresenter.State == OverlappedPresenterState.Maximized;
                // 必须置位 Status：ShellPage 的 Closing 处理器只靠 Status == Close 做重入守卫，
                // 少了这一行，Close() -> Closing -> SetWindowMode -> Close() 会无限递归。
                Status = WindowMode.SystemTray;
                ForegroundTracker.OnMainWindowHiddenToTray();
                if (MainWindow?.Content is ShellPage trayShell)
                    trayShell.PauseForTray();
                WindowExtensions.Hide(MainWindow!);
                EfficiencyModeUtilities.SetEfficiencyMode(true);
                if (IsMemoryImproveEnabled())
                    _ = TrayReclaimer.Schedule();
                break;
            case WindowMode.Close:
                TrayReclaimer.Cancel();
                CancelWindowReveal();
                Status = WindowMode.Close;
                ShutdownTrayWindowTracking();
                // 必须在 OnAppClosing 之前写盘。托盘右键退出走的是 CloseAppCommand ->
                // SetWindowMode(Close)，完全绕过 ShellPage.MainWindowOnClosed 里的保存，
                // 少了这一行，那条路径永远存不下窗口位置。OnAppClosing 会释放设置数据库，
                // 之后再写就落不进盘了。
                _ = SaveWindowPlacementAsync();
                OnAppClosing?.Invoke();
                SystemTray?.Dispose();
                // 先关窗再 Exit：托盘模式下窗口是被 SW_HIDE 藏起来的，仅靠 Exit()
                // 拆不掉这种窗口，进程会残留成僵尸，之后每次启动都会被单实例重定向
                // 到这个已释放设置库的僵尸上，表现为「退出后打不开」。
                // ShellPage.MainWindowOnClosed 有 Status == Close 的重入守卫，不会再次 Cancel。
                MainWindow?.Close();
                _instance.Exit();
                // 兜底计时：正常退出与文件落盘优先，所以这里只做延时观察而非同步
                // Environment.Exit——那会打断 LocalSettingsService.OnAppClosing 里的
                // WaitForWriteFinishAsync()。1.5 秒后进程仍在，说明 Exit() 没兜住，
                // 此时强制结束，保证绝不会变成永久僵尸。
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1500);
                    Environment.Exit(0);
                });
                break;
            case WindowMode.None:
                break;
        }
    }

    /// <summary>
    /// 把当前窗口的位置/尺寸/最大化状态写进设置。<br/>
    /// 必须在 <see cref="SetWindowMode"/> 之前调用：WindowMode.Close 分支会触发
    /// OnAppClosing 释放设置数据库，之后再写就落不进盘了。
    /// </summary>
    public static async Task SaveWindowPlacementAsync()
    {
        WindowPlacement placement;
        if (WindowPlacementHelper.LastRestored is { } tracked)
        {
            placement = tracked;
        }
        else
        {
            // LastRestored 为 null 说明 AppWindow.Changed 从未上报过普通窗口矩形
            // （例如用户全程没动过窗口）。此时直接读当前窗口几何兜底，
            // 不能静默 return——那会让窗口位置永远存不下来。
            if (App.MainWindow?.AppWindow.Presenter is not OverlappedPresenter presenter
                || presenter.State != OverlappedPresenterState.Restored) return;
            AppWindow appWindow = App.MainWindow.AppWindow;
            placement = new WindowPlacement(appWindow.Position.X, appWindow.Position.Y,
                appWindow.Size.Width, appWindow.Size.Height, false);
            WindowPlacementHelper.Track(placement);
        }

        OverlappedPresenterState state = App.MainWindow?.AppWindow.Presenter is OverlappedPresenter current
            ? current.State
            : OverlappedPresenterState.Restored;
        WindowPlacement toSave = placement with { IsMaximized = state == OverlappedPresenterState.Maximized };

        await GetService<ILocalSettingsService>().SaveSettingAsync(KeyValues.WindowPlacement, toSave);
    }

    private static bool IsMemoryImproveEnabled()
    {
        try
        {
            Task<bool> task = GetService<ILocalSettingsService>().ReadSettingAsync<bool>(KeyValues.MemoryImprove);
            return task.IsCompletedSuccessfully && task.Result;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> TrimUiForSystemTrayAsync(CancellationToken token)
    {
        if (token.IsCancellationRequested || Status != WindowMode.SystemTray) return false;
        bool trimmed = false;
        await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
        {
            if (token.IsCancellationRequested || Status != WindowMode.SystemTray) return;
            if (GetService<INavigationService>() is NavigationService navService)
                navService.EvictCachedPages();
            if (MainWindow?.Content is ShellPage shellPage)
                shellPage.ReleaseCachedBackgroundForTray();
            Helpers.Converter.ImagePathBitmapCache.Instance.Trim();
            trimmed = true;
        });
        return trimmed;
    }

    public static void InitTrayWindowTracking()
    {
        ForegroundTracker.Reset(IsMainWindowOrOwned(GetForegroundWindow(), MainWindow));
        if (_foregroundWinEventHook != 0) return;
        _foregroundWinEventDelegate ??= OnForegroundWinEvent;
        _foregroundWinEventHook = SetWinEventHook(
            EventSystemForeground, EventSystemForeground, 0,
            _foregroundWinEventDelegate, 0, 0, WineventOutofcontext);
    }

    private static void ShutdownTrayWindowTracking()
    {
        if (_foregroundWinEventHook == 0) return;
        _ = UnhookWinEvent(_foregroundWinEventHook);
        _foregroundWinEventHook = 0;
    }

    public static void OnMainWindowActivated(bool isActivated)
    {
        nint fgHwnd = GetForegroundWindow();
        ForegroundTracker.OnMainWindowActivated(
            isActivated: isActivated,
            isForegroundMainOrOwned: IsMainWindowOrOwned(fgHwnd, MainWindow),
            isForegroundTaskbarOrTrayOrEmpty: IsTaskbarOrTrayOrOwnToolWindow(fgHwnd, MainWindow));
    }

    public static void ToggleMainWindowFromTray()
    {
        nint mainHwnd = MainWindow is null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(MainWindow);
        nint fgHwnd = GetForegroundWindow();
        TrayLeftClickAction action = TrayWindowToggleHelper.DecideLeftClickAction(
            status: Status,
            hasMainWindow: MainWindow is not null && mainHwnd != 0,
            isVisible: IsWindowVisibleOnScreen(mainHwnd),
            isMinimized: MainWindow is not null && IsWindowMinimized(MainWindow),
            isForegroundMainOrOwned: IsMainWindowOrOwned(fgHwnd, MainWindow),
            isForegroundTaskbarOrEmpty: IsTaskbarOrTrayOrOwnToolWindow(fgHwnd, MainWindow),
            wasMainWindowLastAppForeground: ForegroundTracker.WasMainWindowLastAppForeground,
            canHideMainWindow: mainHwnd != 0 && IsWindowEnabled(mainHwnd));

        switch (action)
        {
            case TrayLeftClickAction.BringToFront:
                SetWindowMode(WindowMode.Normal);
                break;
            case TrayLeftClickAction.MinimizeToTray:
                SetWindowMode(WindowMode.SystemTray);
                break;
        }
    }

    private static void OnForegroundWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint idEventThread,
        uint dwmsEventTime)
    {
        try
        {
            if (eventType != EventSystemForeground || Status == WindowMode.Close) return;
            ForegroundTracker.OnForegroundWindowChanged(
                isMainOrOwned: IsMainWindowOrOwned(hwnd, MainWindow),
                isTaskbarOrTrayOrEmpty: IsTaskbarOrTrayOrOwnToolWindow(hwnd, MainWindow));
        }
        catch (Exception)
        {
            // 绝不能让异常逃出 Win32 回调边界
        }
    }

    private static void ForceBringToFront(WindowEx window)
    {
        nint mainHwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (mainHwnd == 0)
        {
            window.Activate();
            return;
        }

        nint targetHwnd = IsWindowEnabled(mainHwnd) ? mainHwnd : GetLastActivePopup(mainHwnd);
        if (targetHwnd == 0) targetHwnd = mainHwnd;

        if (targetHwnd == mainHwnd)
        {
            window.Activate();
            if (window.BringToFront() && GetForegroundWindow() == targetHwnd)
                return;
        }
        else if (SetForegroundWindow(targetHwnd) && GetForegroundWindow() == targetHwnd)
        {
            return;
        }

        // 从后台或系统托盘溢出面板切回时，Explorer/原前台进程可能持有前景锁定权，
        // 仅调 SetForegroundWindow 只会闪烁任务栏图标；临时附加线程输入队列可完成置前。
        nint foregroundHwnd = GetForegroundWindow();
        var currentThreadId = GetCurrentThreadId();
        var foregroundThreadId = foregroundHwnd != 0
            ? GetWindowThreadProcessId(foregroundHwnd, out _)
            : 0;

        var attached = false;
        if (foregroundThreadId != 0 && foregroundThreadId != currentThreadId)
            attached = AttachThreadInput(currentThreadId, foregroundThreadId, true);

        try
        {
            _ = SetForegroundWindow(targetHwnd);
            _ = BringWindowToTop(targetHwnd);
        }
        finally
        {
            if (attached)
                _ = AttachThreadInput(currentThreadId, foregroundThreadId, false);
        }
    }

    private static bool TrySetWindowCloaked(nint hwnd, bool cloaked)
    {
        if (hwnd == 0) return false;
        int value = cloaked ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DwmwaCloak, ref value, sizeof(int)) == 0;
    }

    private static void UncloakWindow(nint hwnd)
    {
        if (hwnd == 0) return;
        if (TrySetWindowCloaked(hwnd, false) && _cloakedWindowHandle == hwnd)
            _cloakedWindowHandle = 0;
    }

    private static void CancelWindowReveal()
    {
        WindowReveal.Cancel();
        _windowRevealCts?.Cancel();
        _windowRevealCts = null;
        if (_cloakedWindowHandle != 0)
            UncloakWindow(_cloakedWindowHandle);
    }

    private static async void RevealWindowAfterRenderAsync(long generation, nint hwnd, CancellationTokenSource cts)
    {
        TaskCompletionSource<bool> rendered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var renderCount = 0;
        EventHandler<object> handler = (_, _) =>
        {
            if (++renderCount < 2) return;
            rendered.TrySetResult(true);
        };
        bool subscribed = false;
        try
        {
            CompositionTarget.Rendering += handler;
            subscribed = true;
            await Task.WhenAny(rendered.Task, Task.Delay(250, cts.Token));
            if (WindowReveal.IsCurrent(generation))
                UncloakWindow(hwnd);
        }
        catch (Exception)
        {
            if (WindowReveal.IsCurrent(generation))
                UncloakWindow(hwnd);
        }
        finally
        {
            if (subscribed) CompositionTarget.Rendering -= handler;
            if (ReferenceEquals(_windowRevealCts, cts)) _windowRevealCts = null;
            cts.Dispose();
        }
    }

    private static bool IsWindowMinimized(WindowEx window)
    {
        if (window.AppWindow.Presenter is OverlappedPresenter presenter
            && presenter.State == OverlappedPresenterState.Minimized)
            return true;

        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        return hwnd != 0 && IsIconic(hwnd);
    }

    private static bool IsWindowVisibleOnScreen(nint hwnd)
    {
        if (hwnd == 0 || !IsWindowVisible(hwnd)) return false;
        var hr = DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var cloaked, sizeof(int));
        return hr != 0 || cloaked == 0;
    }

    private static bool IsMainWindowOrOwned(nint hwnd, WindowEx? mainWindow)
    {
        if (hwnd == 0 || mainWindow is null) return false;
        nint mainHwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
        if (mainHwnd == 0) return false;
        return hwnd == mainHwnd || GetAncestor(hwnd, GaRootOwner) == mainHwnd;
    }

    private static bool IsTaskbarOrTrayOrOwnToolWindow(nint hwnd, WindowEx? mainWindow)
    {
        if (hwnd == 0) return true;
        if (IsTaskbarOrTrayWindowHandle(hwnd)) return true;

        nint rootOwner = GetAncestor(hwnd, GaRootOwner);
        if (rootOwner != 0 && rootOwner != hwnd && IsTaskbarOrTrayWindowHandle(rootOwner))
            return true;

        // H.NotifyIcon 右键菜单使用同进程独立 ToolWindow，右键后紧接左键点击不应误判主窗口已切入后台。
        return !IsMainWindowOrOwned(hwnd, mainWindow) && IsOwnToolWindow(hwnd);
    }

    private static unsafe bool IsTaskbarOrTrayWindowHandle(nint hwnd)
    {
        char* buffer = stackalloc char[256];
        var len = GetClassName(hwnd, buffer, 256);
        if (len <= 0) return false;
        return TrayWindowToggleHelper.IsTaskbarOrTrayWindowClass(new ReadOnlySpan<char>(buffer, len));
    }

    private static bool IsOwnToolWindow(nint hwnd)
    {
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        if (pid != (uint)Environment.ProcessId) return false;
        return (GetWindowLong(hwnd, GwlExStyle) & WsExToolWindow) != 0;
    }

    /// <summary>
    /// 以 SW_SHOW(5) 显示窗口。<br/>
    /// 不用 <see cref="WindowExtensions.Show(Microsoft.UI.Xaml.Window,bool)"/>：它底层是
    /// ShowWindow(hwnd, SW_NORMAL=1)，会把最大化窗口还原成普通尺寸（已反编译 + Win32 实测确认）。
    /// </summary>
    private static void ShowWindowSwShow(WindowEx window)
    {
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _ = ShowWindow(hwnd, SwShow);
    }

    private static void ShowWindowSwRestore(WindowEx window)
    {
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _ = ShowWindow(hwnd, SwRestore);
    }

    private const int SwShow = 5; // SW_SHOW：激活并按当前尺寸位置显示，不改窗口状态
    private const int SwRestore = 9; // SW_RESTORE：从最小化恢复并还原原状态（含最大化）
    private const uint EventSystemForeground = 0x0003;
    private const uint WineventOutofcontext = 0x0000;
    private const uint GaRootOwner = 3;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int DwmwaCloak = 13;
    private const int DwmwaCloaked = 14;

    private delegate void WinEventDelegate(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint idEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowEnabled(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetLastActivePopup(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetAncestor(nint hWnd, uint gaFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW", ExactSpelling = true)]
    private static extern unsafe int GetClassName(nint hWnd, char* lpClassName, int nMaxCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetWinEventHook(
        uint eventMin,
        uint eventMax,
        nint hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool UnhookWinEvent(nint hWinEventHook);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    /// <summary>
    /// 当前版本是否为微软应用商店版
    /// </summary>
    /// <returns></returns>
    public static bool IsStoreVersion()
    {
        const string storeVersionPackageName = "37126GoldenPotato137.PotatoVN";
        if (!RuntimeHelper.IsMSIX) return false;
        var packageName = Package.Current.Id.Name;
        // 商店版的包名是固定的，其他都是侧载版
        return packageName == storeVersionPackageName;
    }

}
